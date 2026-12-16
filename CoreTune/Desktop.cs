using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Reflection;
using System.Diagnostics;
using Microsoft.Win32;
using Windows.Media.Control;
using NAudio.CoreAudioApi;

namespace CoreTune;
sealed partial class PanelForm {
 const string Family="SAMSUNGELECTRONICSCO.LTD.GalaxyBuds_3c1yjt4zspk6g";
 const string Startup=@"Software\Microsoft\Windows\CurrentVersion\Run";
 [DllImport("user32.dll")]static extern bool RegisterHotKey(nint h,int id,uint mod,uint key);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(nint h,int id);
 [DllImport("user32.dll")]static extern bool ReleaseCapture();
 [DllImport("user32.dll")]static extern nint SendMessage(nint hwnd,uint msg,nint wp,nint lp);
 bool exit,hotkey,autoStart,lowLeft,lowRight,lowBox,miniReady;
 int volume=-1;
 bool muted;
 string? package;
 DateTime? sleepUntil;
 DateTime fitUntil;
 long observed;
 Form? mini;
 WebView2? miniWeb;
 CoreWebView2Environment? webEnv;
 readonly Playback playback=new();
 void PollMedia(){
    if(miniReady&&mini?.Visible==true&&!closed)_=playback.Poll(json=>{
      if(!closed&&miniReady&&mini.Visible)miniWeb?.CoreWebView2?.PostWebMessageAsJson(json);
    });
 }
 MMDevice? output;
 MMDeviceEnumerator? outputs;
 string AutoCommand=>"\""+Application.ExecutablePath+"\" --tray";
 void InitExtras(){
    try{
       package=new Windows.Management.Deployment.PackageManager().FindPackagesForUser("",Family).FirstOrDefault()?.InstalledLocation.Path;
    } catch {}
    try{
       using var key=Registry.CurrentUser.OpenSubKey(Startup);
       autoStart=key?.GetValue("CoreTune") as string==AutoCommand;
    }catch{}
    try{outputs=new MMDeviceEnumerator();}catch{}
    StudioStart();
    if(prefs.hotkey)SetHotkey(true);
    if(Environment.GetCommandLineArgs().Contains("--tray"))Hide();
 }
 void StopExtras(){
    StopStudio();playback.Reset();
    if(hotkey)UnregisterHotKey(Handle,333);
    miniReady=false;
    try{mini?.Dispose();output?.Dispose();outputs?.Dispose();}catch{}
 }
 string Page(string page){
    using var file=Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreTune."+page+".html")!;
    using var rd=new StreamReader(file);
    var dark="";var light="";
    hasBlack=dark!="";hasWhite=light!="";
    return rd.ReadToEnd().Replace("<!--STUDIO-->",Resource("studio.html")+Resource("universal.html")+Resource("appearance.html")).Replace("/*DRAWING*/",Resource("drawing.js")).Replace("@@BLACK@@",dark).Replace("@@WHITE@@",light);
 }
 void SetHotkey(bool enable){
    if(hotkey)UnregisterHotKey(Handle,333);
    hotkey=enable&&RegisterHotKey(Handle,333,0x4003,0x42);
    if(enable&&!hotkey)Note("Ctrl + Alt + B уже занято");
    prefs.hotkey=hotkey;
 }
 void SetAutoStart(bool on){
    using var key=Registry.CurrentUser.CreateSubKey(Startup);
    if(on)key.SetValue("CoreTune",AutoCommand);
    else if(key.GetValue("CoreTune") as string==AutoCommand)key.DeleteValue("CoreTune",false);
    autoStart=key.GetValue("CoreTune") as string==AutoCommand;
 }
 object Extras(){
    bool known=!GenericMode&&prefs.lastCase is >=0 and <=100 && prefs.caseTime!=default && (Buds.identity==""||prefs.caseKey==Buds.identity);
    var dt=prefs.caseTime.ToLocalTime();
    return new{autoStart,hotkey,known,stamp=known?dt.ToString(dt.Date==DateTime.Today?"HH:mm":"dd.MM HH:mm"):"",
      busy=radio.Busy,paused=radio.Paused,package=package!=null,volume,muted,
      sleep=sleepUntil.HasValue?(int)Math.Ceiling((sleepUntil.Value-DateTime.UtcNow).TotalMinutes):0,
      widget=mini?.Visible==true};
 }
 void UpdateTimers(){
    if(closed)return;
    StudioTick();
    if(mini?.Visible==true&&timer%2==0)PollMedia();
    if(Buds.testing && DateTime.UtcNow>fitUntil){_=radio.TestFit(false);Note("Нет результата. Проверь посадку наушников.");}
    if(sleepUntil.HasValue&&DateTime.UtcNow>=sleepUntil.Value){
       sleepUntil=null;StopSound();_=PausePlayer();Push();
    }
    if(timer%2==0&&(Visible||mini?.Visible==true||mode!=0||Config.autoMix||speech!=null))VolumeRead();
    if(timer%30==0&&(sleepUntil.HasValue||prefs.lastCase>=0))Push();
 }
 void SetSleep(int minutes){
    sleepUntil=minutes>0?DateTime.UtcNow.AddMinutes(minutes):null;Push();
    Note(minutes>0?"Пауза через "+minutes+" мин":"Таймер выключен");
 }
 async Task PausePlayer(bool removed=false){
    void Result(string message){
       if(removed){pauseInfo=DateTime.Now.ToString("HH:mm:ss")+" · "+message;Push();}
       Note(message);
    }
    try{
       var mgr=await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
       bool Playing(GlobalSystemMediaTransportControlsSession? s)=>s!=null&&!s.SourceAppUserModelId.Contains("CoreTune",StringComparison.OrdinalIgnoreCase)&&s.GetPlaybackInfo().PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
       var current=mgr.GetCurrentSession();
       var dest=Playing(current)?current:mgr.GetSessions().FirstOrDefault(Playing);
       bool paused=false;
       if(dest!=null&&!closed&&Playing(dest)){
          var controls=dest.GetPlaybackInfo().Controls;
          if(controls.IsPauseEnabled)paused=await dest.TryPauseAsync();
          else if(controls.IsPlayPauseToggleEnabled&&Playing(dest))paused=await dest.TryTogglePlayPauseAsync();
          else paused=await dest.TryPauseAsync();
       }
       if(paused)Result("Воспроизведение приостановлено");
       else Result("Нет активного плеера с поддержкой паузы");
    }catch{Result("Плеер недоступен");}
 }
 void VolumeRead(bool renew=false){
    int prev=volume;bool mute=muted;
    try{
       if(renew||output==null||output.State!=DeviceState.Active){
          if(test!=null)CancelTest("Аудиовыход изменился");
          StopCapture();if(mode!=0)StopSound();output?.Dispose();output=null;
          if(outputs!=null)foreach(var d in outputs.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active)){
            string n=d.FriendlyName;
            if(altEndpoint!=""?d.ID==altEndpoint:Drivers.Candidate(n)==Buds.Driver&&Drivers.Stereo(n)){output=d;break;}
            d.Dispose();
          }
       }
       volume=output==null?-1:(int)Math.Round(output.AudioEndpointVolume.MasterVolumeLevelScalar*100);
       muted=output?.AudioEndpointVolume.Mute??false;
    }catch{StopCapture();if(mode!=0)StopSound();output?.Dispose();output=null;volume=-1;}
    if(volume!=prev||mute!=muted)Push();
 }
 void RadioChanged(){
   if(GenericMode&&(autoPaused||pinned||!Buds.online))return;
   StudioRadio();
   if(Buds.online){
     if(observed!=radio.ConnectionCount){
        observed=radio.ConnectionCount;pauseInfo="";removal.Reset();lowLeft=lowRight=lowBox=false;InitAudio();VolumeRead(true);
     }
     if(Buds.LiveCase){
       var now=DateTime.UtcNow;
       if(prefs.lastCase!=Buds.box || prefs.caseKey!=Buds.identity || (now-prefs.caseTime).TotalSeconds>30){
         prefs.lastCase=Buds.box;prefs.caseTime=now;prefs.caseKey=Buds.identity;
         try{prefs.Save();}catch{}
       }
     }
     removal.Observe(Buds.wearL,Buds.wearR,prefs.PauseSetting,Now);
     string Pct(int v)=>v is >=0 and <=100?v+"%":"—";
     tray.Text=HeadsetTitle+"   Л "+Pct(Buds.left)+"   П "+Pct(Buds.right)+(Buds.LiveCase?"   Кейс "+Pct(Buds.box):"");
     List<string> low=new();
     void Check(string label,int percent,ref bool shown,bool charging){
        if(percent is <0 or >100)return;
        if(percent>prefs.low+4||charging)shown=false;
        if(charging||shown||!prefs.alerts||percent>prefs.low)return;
        shown=true;low.Add(label+" "+percent+"%");
     }
     Check("Левый",Buds.left,ref lowLeft,Buds.chargeL);
     Check("Правый",Buds.right,ref lowRight,Buds.chargeR);
     if(Buds.LiveCase)Check("Кейс",Buds.box,ref lowBox,Buds.chargeCase);
     if(low.Count>0)tray.ShowBalloonTip(5000,displayName+" • Низкий заряд",string.Join(" · ",low),ToolTipIcon.Info);
   }else{removal.Reset();tray.Text="CoreTune • Нет связи с Galaxy Buds";}
 }
 void ToggleWidget(){
    if(closed||webEnv==null)return;
    if(mini!=null){
       if(mini.Visible)mini.Hide();else{mini.Show();mini.Activate();}Push();return;
    }
    mini=new Form{Text="CoreTune • Виджет",FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,BackColor=BackColor,StartPosition=FormStartPosition.Manual,TopMost=prefs.pin,Icon=Icon,AutoScaleMode=AutoScaleMode.None};
    miniWeb=new WebView2{Dock=DockStyle.Fill,DefaultBackgroundColor=BackColor};
    mini.Controls.Add(miniWeb);
    var area=Screen.FromControl(this).WorkingArea;
    FitWidget();
    mini.DpiChanged+=(_,_)=>BeginInvoke(new Action(FitWidget));
    mini.VisibleChanged+=(_,_)=>{if(!mini.Visible){playback.Reset();StopCapture();}else{FitWidget();PollMedia();}};
    var last=new Rectangle(prefs.wx,prefs.wy,mini.Width,mini.Height);
    mini.Location=prefs.wx!=int.MinValue&&Screen.AllScreens.Any(s=>s.WorkingArea.Contains(last))?last.Location:
      new Point(Math.Max(area.Left,area.Right-mini.Width-20),Math.Max(area.Top,area.Bottom-mini.Height-20));
    int rounded=2;
    DwmSetWindowAttribute(mini.Handle,33,ref rounded,4);
    mini.FormClosing+=(_,e)=>{if(!closed&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;mini.Hide();Push();}};
    mini.Shown+=async(_,_)=>{
       try{
         await miniWeb.EnsureCoreWebView2Async(webEnv);
         if(closed)return;
         var core=miniWeb.CoreWebView2;
         core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;core.Settings.IsZoomControlEnabled=false;
         core.Settings.IsStatusBarEnabled=false;core.Settings.AreBrowserAcceleratorKeysEnabled=false;
         core.NewWindowRequested+=(_,ev)=>ev.Handled=true;
         core.NavigationStarting+=(_,ev)=>{if(!ev.Uri.StartsWith("data:text/html")&&ev.Uri!="about:blank")ev.Cancel=true;};
         core.WebMessageReceived+=MessageFromPage;
         core.NavigationCompleted+=(_,ev)=>{if(ev.IsSuccess&&!closed){miniReady=true;SendDesigns(core,true);FitWidget();Push();PollMedia();}};
         core.NavigateToString(Page("widget"));
       }catch{if(!closed){mini?.Hide();Note("Виджет не открылся");}}
    };
    mini.Show();Push();
 }
 async Task More(string? type,JsonElement d){
    bool Yes()=>d.GetProperty("v").GetBoolean();
    switch(type){
      case "widget":ToggleWidget();break;
      case "main":Reveal();break;
      case "drag":
        if(mini?.Visible==true){ReleaseCapture();SendMessage(mini.Handle,0xA1,2,0);prefs.wx=mini.Left;prefs.wy=mini.Top;Save();}break;
      case "pin":prefs.pin=!prefs.pin;if(mini!=null)mini.TopMost=prefs.pin;Save();break;
      case "rememberTab":prefs.tab=Value(d,5);if(prefs.tab==5)RefreshJournal();try{prefs.Save();}catch{}break;
      case "sleep":SetSleep(Value(d,240));break;
      case "volume":if(output!=null){output.AudioEndpointVolume.MasterVolumeLevelScalar=Value(d,100)/100f;VolumeRead();}break;
      case "muteBuds":if(output!=null){output.AudioEndpointVolume.Mute=!output.AudioEndpointVolume.Mute;VolumeRead();}break;
      case "media":{
        var cmd=Value(d,4);
        if(cmd<=2){if(!await playback.Command(cmd))Note("Плеер не принял команду");PollMedia();}
        else await Perform(cmd==3?"bypass":"profile");
        break;}
      case "seek":if(!await playback.Command(3,Value(d,1000)))Note("Перемотка недоступна");PollMedia();break;
      case "cycle":{
         int l=d.GetProperty("left").GetInt32(),r=d.GetProperty("right").GetInt32();
         if(l is 3 or 5 or 6&&r is 3 or 5 or 6)await radio.Send(121,[..BudState.Cycle(l),..BudState.Cycle(r)]);
         break;
      }
      case "sideTone":await radio.Send(139,(byte)(Buds.sideTone?0:1));break;
      case "callPath":await radio.Send(110,(byte)(Buds.callPath?1:0));break;
      case "seamless":await radio.Send(175,(byte)(Buds.seamless?1:0));break;
      case "fit":fitUntil=DateTime.UtcNow.AddSeconds(15);await radio.TestFit(!Buds.testing);break;
      case "low":prefs.low=Math.Clamp(Value(d,30),5,30);Save();break;
      case "alerts":prefs.alerts=Yes();Save();break;
      case "pauseMode":pauseInfo="";prefs.pauseMode=Value(d,2);prefs.autoPause=prefs.pauseMode>0;removal.Reset();if(ShownBuds.online)removal.Observe(ShownBuds.wearL,ShownBuds.wearR,prefs.PauseSetting,Now);Save();break;
      case "closeToTray":prefs.closeToTray=Yes();Save();break;
      case "widgetOnStart":prefs.widgetOnStart=Yes();Save();break;
      case "autoStart":SetAutoStart(Yes());Push();break;
      case "hotkey":SetHotkey(Yes());Save();break;
      case "release":if(away)ReturnFromPhone();else radio.Pause(!radio.Paused);Push();break;
      case "official":
        if(package==null){Process.Start(new ProcessStartInfo("ms-windows-store://pdp/?ProductId=9NHTLWTKFZNB"){UseShellExecute=true});break;}
        radio.Pause(true);await Task.Delay(750);
        Process.Start(new ProcessStartInfo("explorer.exe",@"shell:AppsFolder\"+Family+"!App"){UseShellExecute=true});
        Note("После выхода из Galaxy Buds нажми «Подключить»");break;
      default:await LabCommand(type,d);break;
    }
 }
}
