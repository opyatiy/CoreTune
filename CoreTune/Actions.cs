using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Media.Control;
namespace CoreTune;

static class Actions {
 const string Alt="Alt",Ctrl="Ctrl",Shift="Shift";
 [StructLayout(LayoutKind.Explicit,Size=40)]
 struct KeyEvent {
   [FieldOffset(0)]public uint type;
   [FieldOffset(8)]public ushort code;
   [FieldOffset(12)]public uint flags;
 }
 [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,KeyEvent[] events,int size);
 static ushort Key(string v){
   if(v.Length==1 && ((v[0]>='A'&&v[0]<='Z')||char.IsAsciiDigit(v[0])))return v[0];
   if(v.StartsWith("F")&&int.TryParse(v.AsSpan(1),out var n)&&n>=1&&n<=24)return (ushort)(111+n);
   return (ushort)(v switch {Ctrl=>17,Alt=>18,Shift=>16,"Space"=>32,"Left"=>37,"Right"=>39,"Up"=>38,"Down"=>40,"Tab"=>9,"Enter"=>13,_=>0});
 }
 public static bool Valid(string value){
   if(value is "widget" or "timer" or "talk" or "mini" or "scene" or "ab" or "space" or "relax")return true;
   if(value.StartsWith("scene:")&&value.Length<=50)return true;
   if(value is "noise" or "volume" or "assistant" or "spotify" or "play" or "next" or "prev" or "up" or "down" or "mute" or "cycle" or "anc" or "ambient" or "profile" or "bypass" or "show" or "mixer" or "none")return true;
   if(!value.StartsWith("key:"))return false;
   var k=value[4..].Split('+');
   return k.Length is >=1 and <=4 && k.Distinct().Count()==k.Length && k.All(x=>Key(x)!=0) &&
     (k.Length>1||Key(k[^1])>=112) && k[..^1].All(x=>x is Ctrl or Alt or Shift) && k[^1] is not (Ctrl or Alt or Shift);
 }
 public static bool Press(string value){
   if(!Valid(value))return false;
   ushort[] keys=value.StartsWith("key:") ? value[4..].Split('+').Select(Key).ToArray()
     :[(ushort)(value switch {"play"=>179,"next"=>176,"prev"=>177,"mute"=>173,"down"=>174,"up"=>175,_=>0})];
   if(keys.Contains((ushort)0))return false;
   var batch=keys.Select(k=>new KeyEvent{type=1,code=k,flags=(uint)(k>=173||k is >=37 and <=40?1:0)}).ToList();
   batch.AddRange(batch.AsEnumerable().Reverse().Select(k=>{k.flags|=2;return k;}).ToArray());
   return SendInput((uint)batch.Count,batch.ToArray(),40)==batch.Count;
 }
}

// Explicit opt-in. No raw keyboard hook. Only the three transport keys are registered.
sealed class Transport(IntPtr hwnd,Action<int> onTap):IDisposable {
 [DllImport("user32.dll")]static extern bool RegisterHotKey(nint h,int id,uint mod,uint key);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(nint h,int id);
 readonly uint[] keys=[179,176,177];
 readonly bool[] registered=new bool[3];
 Windows.Media.Playback.MediaPlayer? player;
 GlobalSystemMediaTransportControlsSessionManager? manager;
 GlobalSystemMediaTransportControlsSession? target;
 string? own;
 public bool Active {get;private set;}
 long last;
 int previous=-1;
 public void Fired(int id){
    if(!Active||id is <0 or >2)return;
    long now=Environment.TickCount64;
    if(previous==id&&now-last<240)return;
    previous=id;last=now;onTap(id);
 }
 int serial;
 public async Task Set(bool active){
    if(active==Active)return;
    if(!active){Dispose();return;}
    int mark=++serial;Active=true;
    for(int i=0;i<3;i++)registered[i]=RegisterHotKey(hwnd,301+i,0x4000,keys[i]);
    try{
       var obj=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
       if(mark!=serial)return;
       manager=obj;target=obj.GetCurrentSession();
       player=new Windows.Media.Playback.MediaPlayer();player.CommandManager.IsEnabled=false;
       var c=player.SystemMediaTransportControls;
       c.ButtonPressed+=Pressed;c.IsEnabled=true;
       c.IsPlayEnabled=c.IsPauseEnabled=c.IsNextEnabled=c.IsPreviousEnabled=true;
       c.DisplayUpdater.Type=MediaPlaybackType.Music;
       c.DisplayUpdater.MusicProperties.Title="CoreTune • Касания";c.DisplayUpdater.Update();
       c.PlaybackStatus=MediaPlaybackStatus.Playing;
       await Task.Delay(350);
       if(mark!=serial)return;
       own=obj.GetSessions().FirstOrDefault(s=>s.SourceAppUserModelId.Contains("CoreTune",StringComparison.OrdinalIgnoreCase))?.SourceAppUserModelId;
    } catch {if(!registered.Any(v=>v))Dispose();}
 }
 void Pressed(SystemMediaTransportControls c,SystemMediaTransportControlsButtonPressedEventArgs e){
    int i=e.Button switch {SystemMediaTransportControlsButton.Play or SystemMediaTransportControlsButton.Pause=>0,SystemMediaTransportControlsButton.Next=>1,SystemMediaTransportControlsButton.Previous=>2,_=>-1};
    if(Active && Control.FromHandle(hwnd) is Control ui && !ui.IsDisposed)
        try{ui.BeginInvoke(new Action(()=>Fired(i)));}catch(InvalidOperationException){}
 }
 public async Task<bool> Forward(string a){
    try{
      var list=manager?.GetSessions().Where(s=>s.SourceAppUserModelId!=own&&!s.SourceAppUserModelId.Contains("CoreTune",StringComparison.OrdinalIgnoreCase)).ToList();
      var dest=list?.FirstOrDefault(s=>s.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)??list?.FirstOrDefault(s=>s.SourceAppUserModelId==target?.SourceAppUserModelId)??list?.FirstOrDefault();
      if(dest==null)return false;
      target=dest;
      return a switch{"play"=>await dest.TryTogglePlayPauseAsync(),"next"=>await dest.TrySkipNextAsync(),"prev"=>await dest.TrySkipPreviousAsync(),_=>false};
    }catch{return false;}
 }
 public void Dispose(){
    Active=false;serial++;
    for(int i=0;i<3;i++)if(registered[i]){UnregisterHotKey(hwnd,301+i);registered[i]=false;}
    if(player!=null){
      try{var c=player.SystemMediaTransportControls;c.ButtonPressed-=Pressed;c.PlaybackStatus=MediaPlaybackStatus.Closed;c.IsEnabled=false;}catch{}
      player.Dispose();player=null;
    }
    manager=null;target=null;own=null;
 }
}
