using Windows.Media.Control;
using Windows.Storage.Streams;
using System.Text.Json;
using System.Text.Json.Serialization;
using Session=Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using Status=Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace CoreTune;

// Track data remains in memory and is only requested while the mini player is visible.
sealed class Playback {
 GlobalSystemMediaTransportControlsSessionManager? manager;
 Session? current;
 string? key;
 bool reading;
 int epoch;
 long lastRead;
 public static bool Ours(Session s)=>s.SourceAppUserModelId.Contains("CoreTune",StringComparison.OrdinalIgnoreCase);
 public void Reset(){epoch++;key=null;current=null;manager=null;lastRead=0;}
 static async Task<string> Cover(IRandomAccessStreamReference? reference){
   if(reference==null)return "";
   try{
     using var stream=await reference.OpenReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(2));
     if(stream.Size is 0 or > 3145728)return "";
     using var r=new DataReader(stream.GetInputStreamAt(0));
     uint n=await r.LoadAsync((uint)stream.Size).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
     if(n<12)return "";
     var data=new byte[n];r.ReadBytes(data);
     string format=data[0] switch{255 when data[1]==216=>"jpeg",137 when data[1]==80=>"png",71 when data[1]==73=>"gif",82 when data[8]==87=>"webp",_=>""};
     return format==""?"":"data:image/"+format+";base64,"+Convert.ToBase64String(data);
   }catch{return "";}
 }
 public async Task Poll(Action<string> post){
   if(reading)return;
   reading=true;
   int mark=epoch;
   void Output(object data){
      if(epoch==mark)post(JsonSerializer.Serialize(data,new JsonSerializerOptions{DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull}));
   }
   try{
     manager??=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
     if(epoch!=mark)return;
     var preferred=manager.GetCurrentSession();
     bool Playable(Session? x)=>x!=null&&!Ours(x)&&x.GetPlaybackInfo().PlaybackStatus!=Status.Closed;
     bool Playing(Session? x)=>Playable(x)&&x!.GetPlaybackInfo().PlaybackStatus==Status.Playing;
     var list=manager.GetSessions();
     var s=Playing(preferred)?preferred:list.FirstOrDefault(Playing)??(Playable(preferred)?preferred:list.FirstOrDefault(Playable));
     if(s==null){
        if(key!=""){Output(new {track=true,title="",noPlayer=true});key="";}
        current=null;return;
     }
     var info=s.GetPlaybackInfo();
     bool playing=info.PlaybackStatus==Status.Playing;
     var time=s.GetTimelineProperties();
     double duration=(time.EndTime-time.StartTime).TotalSeconds;
     double seconds=(time.Position-time.StartTime).TotalSeconds;
     double elapsed=(DateTimeOffset.UtcNow-time.LastUpdatedTime).TotalSeconds;
     if(playing&&elapsed is >0 and <86400)seconds+=elapsed*(info.PlaybackRate??1);
     if(duration<1||duration>604800)duration=0;
     seconds=Math.Clamp(seconds,0,duration);
     bool seek=duration>0&&info.Controls.IsPlaybackPositionEnabled;
     var prev=info.Controls.IsPreviousEnabled;var next=info.Controls.IsNextEnabled;
     var canPlay=info.Controls.IsPlayPauseToggleEnabled||info.Controls.IsPlayEnabled||info.Controls.IsPauseEnabled;
     long now=Environment.TickCount64;
     if(now-lastRead>=1700||current==null||current.SourceAppUserModelId!=s.SourceAppUserModelId||string.IsNullOrEmpty(key)){
       var item=await s.TryGetMediaPropertiesAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
       if(mark!=epoch)return;
       lastRead=now;
       string title=string.IsNullOrWhiteSpace(item.Title)?"Без названия":item.Title;
       string artist=string.IsNullOrWhiteSpace(item.Artist)?item.AlbumArtist:item.Artist;
       if(string.IsNullOrWhiteSpace(artist))artist=item.Subtitle;
       var nextKey=s.SourceAppUserModelId+"\n"+title+"\n"+artist+"\n"+item.AlbumTitle+"\n"+(item.Thumbnail!=null);
       if(nextKey!=key){
         string cover=await Cover(item.Thumbnail);
         if(mark!=epoch)return;
         current=s;key=nextKey;
         Output(new {track=true,playing,prev,next,canPlay,duration,seconds,seek,title,artist,cover});
         return;
       }
     }
     current=s;
     Output(new {track=true,playing,prev,next,canPlay,duration,seconds,seek});
   }catch{
     if(mark==epoch){current=null;manager=null;key=null;Output(new{track=true,noPlayer=true,title="",error=true});}
   }finally{reading=false;}
 }
 public async Task<bool> Command(int cmd,int offset=0){
   var s=current;if(s==null)return false;
   try{
      lastRead=0;
      var i=s.GetPlaybackInfo();
      if(cmd==3){
        var t=s.GetTimelineProperties();
        if(t.EndTime<=t.StartTime||!i.Controls.IsPlaybackPositionEnabled)return false;
        long pos=t.StartTime.Ticks+(long)((t.EndTime-t.StartTime).Ticks*(Math.Clamp(offset,0,1000)/1000.0));
        return await s.TryChangePlaybackPositionAsync(pos);
      }
      return cmd switch{
        0=>await s.TrySkipPreviousAsync(),
        1 when i.Controls.IsPlayPauseToggleEnabled=>await s.TryTogglePlayPauseAsync(),
        1 when i.PlaybackStatus==Status.Playing=>await s.TryPauseAsync(),
        1=>await s.TryPlayAsync(),
        2=>await s.TrySkipNextAsync(),_=>false};
   }catch{return false;}
 }
}
