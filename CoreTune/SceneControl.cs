using System.Text.Json;
using System.Diagnostics;
using NAudio.CoreAudioApi.Interfaces;
namespace CoreTune;
sealed partial class PanelForm {
 void Manual(){
    if(Config.autoMix||MeetingId!="")blocked=matched;
    activeScene="";eq.Automatic=null;
 }
 void CheckApps(bool list=false,bool reset=false){
    HashSet<string> names=new(StringComparer.OrdinalIgnoreCase);
    if(output!=null&&(Config.autoMix||list)){
      try{
        var manager=output.AudioSessionManager;
        manager.RefreshSessions();var all=manager.Sessions;
        for(int i=0;i<all.Count;i++){
          try{
            using var s=all[i];
            if(s.State!=AudioSessionState.AudioSessionStateActive||s.GetProcessID==0||s.GetProcessID==Environment.ProcessId)continue;
            using var p=Process.GetProcessById((int)s.GetProcessID);
            names.Add(p.ProcessName.ToLowerInvariant());
          }catch{}
        }
      }catch{}
    }
    if(list){sources=names.Order().ToArray();Push();}
    string app=Config.autoMix?Config.rules.Keys.FirstOrDefault(x=>names.Contains(x)&&Config.scenes.ContainsKey(Config.rules[x]))??"":"";
    if(MeetingId!="")app=MeetingId;
    if(candidate!=app){stable=Now;candidate=app;}
    if(!reset&&MeetingId==""&&Config.autoMix&&Now-stable<(app==""?4000:1000))return;
    if(matched==app&&!reset)return;
    matched=app;blocked="";
    eq.Automatic=app==""?null:app==MeetingId?Config.scenes[Config.meetingScene]:Config.scenes[Config.rules[app]];
    eq.Apply(prefs);Push();
 }
 Scene Snapshot()=>new(){gains=(eq.Automatic?.gains??prefs.gains).ToArray(),enabled=eq.Automatic?.enabled??prefs.enabled,
    space=eq.Automatic?.space??Config.space,volume=volume,noise=!GenericMode&&Buds.online&&Buds.noiseSupported?Buds.noise:-1,native=!GenericMode&&Buds.online?Buds.eq:-1};
 async Task ApplyScene(Scene target,string id="",bool eqOnly=false){
    if(!target.Valid()||mode<0)return;
    if(!eqOnly){await LeaveTalk();undo=Snapshot();if(target.volume<0)undo.volume=-1;if(target.noise<0)undo.noise=-1;if(target.native<0)undo.native=-1;}
    Manual();activeScene=id;
    prefs.gains=target.gains.ToArray();prefs.enabled=target.enabled;Config.space=target.space;Save(true);
    if(!eqOnly){
       if(output!=null&&target.volume>=0){output.AudioEndpointVolume.MasterVolumeLevelScalar=target.volume/100f;VolumeRead();}
       if(!GenericMode&&Buds.online&&target.native>=0&&Buds.eq!=target.native)await radio.Send(134,(byte)target.native);
       if(!GenericMode&&Buds.online&&Buds.noiseSupported&&target.noise>=0&&Buds.noise!=target.noise)await radio.Send(120,(byte)target.noise);
    }
    Push();Note(!eq.Ready?"Для обработки звука нужен Equalizer APO":id.Length>0?"Сценарий • "+target.name:"Настройки применены");
 }
 async Task Compare(){
    if(mode<0)return;
    var other=Config.alternate;Config.alternate=Snapshot();
    if(other!=null)await ApplyScene(other,"",true);
    else{Save();Note("Эталон сохранён. Измени звук и снова нажми A/B");}
 }
 async Task NextScene(){
    var keys=Config.scenes.Keys.ToList();
    if(keys.Count==0)return;
    string id=keys[(keys.IndexOf(activeScene)+1)%keys.Count];await ApplyScene(Config.scenes[id],id);
 }
 void FitWidget(){
   if(mini==null||mini.IsDisposed)return;
   var area=Screen.FromControl(mini.Visible?mini:this).WorkingArea;
   var (w,h)=Config.layout switch{0=>(316,56),1=>(324,119),_=>(356,552)};
   double dpi=(mini.Visible?mini.DeviceDpi:DeviceDpi)/96d;
   double scale=Math.Min(dpi*Config.size/100d,Math.Min((area.Width-8d)/w,(area.Height-8d)/h));
   int right=mini.Right,bottom=mini.Bottom;
   bool anchorRight=mini.Left+mini.Width/2>area.Left+area.Width/2,anchorDown=mini.Top+mini.Height/2>area.Top+area.Height/2;
   mini.ClientSize=new Size((int)Math.Ceiling(w*scale),(int)Math.Ceiling(h*scale));
   if(mini.Visible)mini.Location=new Point(Math.Clamp(anchorRight?right-mini.Width:mini.Left,area.Left,area.Right-mini.Width),Math.Clamp(anchorDown?bottom-mini.Height:mini.Top,area.Top,area.Bottom-mini.Height));
   if(miniReady&&miniWeb!=null)miniWeb.ZoomFactor=scale/dpi;
   mini.Opacity=Config.opacity/100d;
 }
 void ShowLayout(int layout){
    Config.layout=layout;FitWidget();Save();if(mini?.Visible!=true)ToggleWidget();
 }
 async Task LabCommand(string? cmd,JsonElement d){
    string Id()=>d.GetProperty("v").GetString()??"";
    bool On()=>d.GetProperty("v").GetBoolean();
    switch(cmd){
     case "layout":Config.layout=Value(d,2);FitWidget();Save();break;
     case "showLayout":ShowLayout(Value(d,2));break;
     case "theme":Config.theme=Value(d,4);Save();break;
     case "opacity":Config.opacity=Math.Max(45,Value(d,100));FitWidget();Save();break;
     case "widgetSize":Config.size=Math.Max(75,Value(d,130));FitWidget();Save();break;
     case "visual":Config.visual=On();if(!Config.visual)StopCapture();Save();break;
     case "monoAuto":if(GenericMode)return;Config.mono=On();StudioRadio();Save();break;
     case "space":Manual();Config.space=Value(d,3);Save(true);break;
     case "history":RefreshJournal();break;
     case "recordHistory":checkedRev=-1;Config.history=On();if(Config.history)journal.Add(ShownBuds);Save();RefreshJournal();break;
     case "eraseHistory":if(journal.Erase(ShownBuds)){Config.history=false;Save();RefreshJournal();Note("История удалена. Запись отключена");}else Note("Не удалось удалить историю этой пары");break;
     case "listApps":CheckApps(true);break;
     case "setRule":{
       string app=d.GetProperty("app").GetString()!.Trim().ToLowerInvariant(),id=d.GetProperty("scene").GetString()!;
       if(app.EndsWith(".exe"))app=app[..^4];
       if(app.Length is 0 or >128||app.Any(char.IsControl)||app.IndexOfAny(Path.GetInvalidFileNameChars())>=0){Note("Укажи имя файла приложения, например music.exe");return;}
       if(id=="")Config.rules.Remove(app);
       else if(Config.scenes.ContainsKey(id))Config.rules[app]=id;
       CheckApps(false,true);Save();break;}
     case "automatic":Config.autoMix=On();CheckApps(false,true);Save();break;
     case "saveScene":{
       var scene=Snapshot();scene.name=d.GetProperty("name").GetString()!.Trim();
       if(scene.name.Length is 0 or >32||scene.name.Any(char.IsControl)){Note("Введи название до 32 символов");return;}
       if(!d.GetProperty("vol").GetBoolean())scene.volume=-1;
       if(!d.GetProperty("hardware").GetBoolean())scene.noise=scene.native=-1;
       Config.scenes[Guid.NewGuid().ToString("N")]=scene;Save();Note("Сценарий сохранён");break;}
     case "runScene":if(Config.scenes.TryGetValue(Id(),out var target))await ApplyScene(target,Id());break;
     case "undo":if(undo!=null){var back=undo;await ApplyScene(back);undo=null;Push();}break;
     case "dropScene":{
       var id=Id();
       if(id==Config.meetingScene){Note("Сначала выбери другой сценарий для встреч");return;}
       if(prefs.holds.Concat(prefs.taps).Contains("scene:"+id)||Config.rules.ContainsValue(id)){Note("Сначала убери сценарий из правил и касаний");return;}
       Config.scenes.Remove(id);Save();break;}
     case "ab":await Compare();break;
     case "snapshot":Config.alternate=Snapshot();Save();Note("Эталон A/B обновлён");break;
     case "talk":await Talk(true);break;
     case "micList":ListMics();break;
     case "voiceOn":{
       if(test!=null||!Buds.online||speech!=null||microphoneIds.Length==0)return;
       try{speech=new();speech.Start(microphoneIds[Value(d,microphoneIds.Length-1)]);Push();}
       catch{StopSpeech();Note("Проверь доступ к микрофону и выбранный вход");}break;}
     case "voiceOff":StopSpeech();break;
     case "hang":Config.hang=Math.Max(3,Value(d,30));Save();break;
     case "locate":await PlaySound(-Value(d,3));break;
     case "sound":await PlaySound(Value(d,3));break;
     case "ambience":ambience=Value(d,40);if(sound?.Source!=null)sound.Source.Level=ambience;Push();break;
     case "legal":SendAux(new{legal=Resource("LICENSE")+"\n\n"+Resource("NOTICES.txt")});break;
     default:await AssistantCommand(cmd,d);break;
    }
 }
}
