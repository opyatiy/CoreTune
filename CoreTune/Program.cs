using Microsoft.Web.WebView2.WinForms;
using Microsoft.Web.WebView2.Core;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Reflection;
using System.Diagnostics;

namespace CoreTune;
static class Program {
 [STAThread] static void Main(string[] args){
   if(args is ["--verify-bundle"]){
      try{ApoBundle.Verify();}catch{Environment.ExitCode=1;}
      return;
   }
   ApplicationConfiguration.Initialize();
   using var mutex=new Mutex(true,@"Local\CoreTuneBudsCore",out bool first);
   if(!first){if(EventWaitHandle.TryOpenExisting(@"Local\CoreTuneShow",out var ev)){using(ev)ev.Set();}return;}
   Application.Run(new PanelForm());
 }
}

sealed partial class PanelForm:Form {
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(nint hwnd,int attr,ref int value,int size);
 readonly EventWaitHandle activate=new(false,EventResetMode.AutoReset,@"Local\CoreTuneShow");
 readonly WebView2 web=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(16,19,24)};
 readonly NotifyIcon tray=new(){Text="CoreTune"};
 readonly System.Windows.Forms.Timer tick=new(){Interval=500};
 readonly Radio radio=new();
 readonly Equalizer eq=new();
 readonly Settings prefs=Settings.Load();
 Transport? bridge;
 bool ready,closed;
 int timer, taps;
 string log="Жду касания";
 long lastHold;
 int lastSide=-1;
 BudState Buds=>radio.State;
 public PanelForm(){
   Text="CoreTune";
   AutoScaleMode=AutoScaleMode.Dpi;
   BackColor=Color.FromArgb(16,19,24);
   StartPosition=FormStartPosition.CenterScreen;
   ClientSize=new Size(1040,712);
   MinimumSize=new Size(845,600);
   int dark=1,caption=0x181310;
   DwmSetWindowAttribute(Handle,20,ref dark,4);
   DwmSetWindowAttribute(Handle,35,ref caption,4);
   Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)??SystemIcons.Application;
   tray.Icon=Icon;tray.Visible=true;
   tray.MouseClick+=(_,ev)=>{if(ev.Button==MouseButtons.Left)ToggleWidget();};
   tray.DoubleClick+=(_,_)=>{mini?.Hide();Reveal();};
   var menu=new ContextMenuStrip();
   menu.Items.Add("Открыть CoreTune",null,(_,_)=>Reveal());
   menu.Items.Add("Виджет",null,(_,_)=>ToggleWidget());
   menu.Items.Add("Мини-плеер",null,(_,_)=>ShowLayout(1));
   menu.Items.Add("Разговор · 30 с",null,async(_,_)=>await Talk(true));
   menu.Items.Add("Следующий сценарий",null,async(_,_)=>await NextScene());
   menu.Items.Add("Выключить микрофон и звук поиска",null,(_,_)=>{StopSpeech();StopSound();});
   menu.Items.Add("Переподключить",null,(_,_)=>{if(GenericMode)SwitchOutput("","",false);else if(away)ReturnFromPhone();else radio.Reconnect(true);});
   menu.Items.Add(new ToolStripSeparator());
   menu.Items.Add("Шумоподавление",null,async(_,_)=>{await Noise(1);});
   menu.Items.Add("Звуковой фон",null,async(_,_)=>{await Noise(2);});
   menu.Items.Add("Выкл. шум и фон",null,async(_,_)=>{await Noise(0);});
   menu.Items.Add("Сменить режим шума",null,async(_,_)=>await Perform("cycle"));
   menu.Items.Add("Включить / выключить EQ",null,async(_,_)=>await Perform("bypass"));
   menu.Items.Add("Следующий профиль",null,async(_,_)=>await Perform("profile"));
   menu.Items.Add(new ToolStripSeparator());
   menu.Items.Add("Выйти",null,(_,_)=>{exit=true;Close();});
   tray.ContextMenuStrip=menu;
   Resize+=(_,_)=>{if(WindowState==FormWindowState.Minimized)Hide();};
   Controls.Add(web);
   tick.Tick+=(_,_)=>{if(activate.WaitOne(0))Reveal();if(++timer%30==0&&!apoBusy&&!eq.Ready){InitAudio();Push();}UpdateTimers();};
   Shown+=Boot;
   FormClosing+=async(_,e)=>{
     if(!exit&&prefs.closeToTray&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();return;}
     if(closed)return;
     if(InTalk&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;speech?.Dispose();speech=null;await LeaveTalk();if(!closed)BeginInvoke(new Action(Close));return;}
     closed=true;ready=false;tick.Stop();tray.Visible=false;
     StopExtras();bridge?.Dispose();radio.Dispose();tray.Dispose();activate.Dispose();
   };
 }
 protected override void WndProc(ref Message m){
   if(m.Msg==0x312 && (int)m.WParam==333){ToggleWidget();return;}
   if(m.Msg==0x218 && (int)m.WParam==18 && ready && !radio.Paused)BeginInvoke(new Action(()=>radio.Reconnect()));
   if(m.Msg==0x312 && (int)m.WParam is >=301 and <=303){bridge?.Fired((int)m.WParam-301);return;}
   base.WndProc(ref m);
 }
 void Reveal(){Show();if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;Activate();BringToFront();}
 void InitAudio(){
   var id=GenericMode||Buds.online||eq.ActivePair==Buds.identity?ShownBuds.identity:"";
   if(id.Length==16&&id!=eq.ActivePair&&(GenericMode||Buds.online)){
      var audio=SoundForPair(true);
      if(!audio.Restore(prefs)){
          // Migrate the first legacy Galaxy pair. New outputs start flat.
          if(GenericMode||prefs.outputs4.Count>1&&prefs.outputs4.Values.Any(x=>x!=audio&&x.manual?.Length==10)){
              prefs.gains=new int[10];prefs.enabled=true;Config.space=0;
          }
          audio.Capture(prefs);
      }
      activeScene="";undo=null;eq.Automatic=null;matched=blocked=candidate="";
      AutomaticCorrection();try{prefs.Save();}catch{}
   }
   eq.ActivePair=id;
   eq.Search(ShownBuds.Driver,altEndpoint);
   if(id!=""||prefs.outputs4.Count==0)eq.Apply(prefs);
 }
 async void Boot(object? sender,EventArgs e){
   try{
     Directory.CreateDirectory(Settings.Root);
     var area=Screen.FromControl(this).WorkingArea;
     double dpi=DeviceDpi/96.0;
     MinimumSize=new Size(Math.Min(area.Width,(int)(826*dpi)),Math.Min(area.Height,(int)(604*dpi)));
     Size=new Size(Math.Min(area.Width,(int)(1060*dpi)),Math.Min(area.Height,(int)(761*dpi)));
     Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
     bridge=new(Handle,i=>Gesture(false,i));
     InitAudio();InitExtras();tick.Start();
     var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(Settings.Root,"WebView"));
     webEnv=env;
     if(closed)return;
     await web.EnsureCoreWebView2Async(env);
     var core=web.CoreWebView2;
     core.Settings.AreDevToolsEnabled=false;core.Settings.AreDefaultContextMenusEnabled=false;
     core.Settings.AreBrowserAcceleratorKeysEnabled=false;core.Settings.IsZoomControlEnabled=false;
     core.Settings.IsStatusBarEnabled=false;core.Settings.IsGeneralAutofillEnabled=false;
     core.NewWindowRequested+=(_,ev)=>ev.Handled=true;
     core.NavigationStarting+=(_,ev)=>{if(!ev.Uri.StartsWith("data:text/html")&&ev.Uri!="about:blank")ev.Cancel=true;};
     core.WebMessageReceived+=MessageFromPage;
     core.NavigationCompleted+=(_,ev)=>{if(ev.IsSuccess){ready=true;SendDesigns(core,false);Push();}};
     core.NavigateToString(Page("ui"));
     radio.Notify=Note;radio.Held=i=>Gesture(true,i);
     radio.Changed=()=>{if(closed)return;RadioChanged();_ = bridge.Set(!GenericMode&&prefs.capture&&Buds.online&&Buds.flags[0]);Push();};
     if(prefs.widgetOnStart)ToggleWidget();
     await radio.Run();
   }catch(Exception ex){if(!closed)MessageBox.Show(this,ex.Message,"Не удалось запустить CoreTune");}
 }
 void Push(){
   if(!ready||closed)return;
   var label=HeadsetTitle;
   var title="CoreTune   •   "+label;if(title!=Text)Text=title;
   if(GenericMode){
      string summary="CoreTune • "+label[..Math.Min(45,label.Length)];
      if(tray.Text!=summary)tray.Text=summary;
   }
   var msg=new {lab=StudioInfo(),bud=ShownBuds,prefs,available=eq.Ready,apo=eq.Status,
      setup=new{included=ApoBundle.Included,action=eq.Action,device=eq.Device,busy=apoBusy},
      capturing=bridge?.Active??false,log,taps,extra=Extras()};
   var data=JsonSerializer.Serialize(msg,Settings.Json);
   ShareArt();
   web.CoreWebView2.PostWebMessageAsJson(data);
   if(miniReady&&mini?.Visible==true)miniWeb?.CoreWebView2?.PostWebMessageAsJson(data);
 }
 void Note(string note){
   if(ready&&!closed)web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{note}));
   if(!closed&&miniReady&&mini?.Visible==true)miniWeb?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new{note}));
 }
 void Save(bool apply=false){
   try{
      if(eq.ActivePair.Length==16&&eq.ActivePair==ShownBuds.identity)SoundForPair(true).Capture(prefs);
      prefs.Save();if(apply)eq.Apply(prefs);
   }catch{Note("Ошибка сохранения профиля");}
   Push();
 }
 async void Gesture(bool hold,int i){
   if(closed||GenericMode||!Buds.online||!Buds.flags[0])return;
   if(hold){
      if((i==lastSide&&Environment.TickCount64-lastHold<550)||!Buds.flags[4])return;
      lastSide=i;lastHold=Environment.TickCount64;
   } else if(!prefs.capture||!Buds.flags[i+1])return;
   string a=hold?prefs.holds[i]:prefs.taps[i];taps++;
   log=DateTime.Now.ToString("HH:mm:ss")+"   "+(hold?(i==0?"Левый • удержание":"Правый • удержание"):$"Медиакнопка • {i+1}×");
   Push();Note(log);
   try{await Perform(a);}catch{Note("Не удалось выполнить действие");}
 }
 async Task Perform(string action){
   if(!Actions.Valid(action))return;
   if(GenericMode&&action is "cycle" or "anc" or "ambient"){
      int target=action switch{"cycle"=>(foreign.noise+1)%remoteModes,"anc"=>foreign.noise==1?0:1,_=>foreign.noise==2?0:2};
      await Noise(target);return;
   }
   if(action.StartsWith("scene:")){if(Config.scenes.TryGetValue(action[6..],out var scene))await ApplyScene(scene,action[6..]);return;}
   if(action is "cycle" or "anc" or "ambient")await LeaveTalk(false);
   switch(action){
    case "talk":await Talk(true);break;
    case "mini":ShowLayout(1);break;
    case "scene":await NextScene();break;
    case "ab":await Compare();break;
    case "space":Manual();Config.space=(Config.space+1)%4;Save(true);break;
    case "relax":await PlaySound(mode==2?0:2);break;
    case "cycle":if(Buds.online)await radio.Send(120,(byte)((Buds.noise+1)%3));else Note("Нет связи с наушниками");break;
    case "anc":await radio.Send(120,(byte)(Buds.noise==1?0:1));break;
    case "ambient":await radio.Send(120,(byte)(Buds.noise==2?0:2));break;
    case "bypass":Manual();prefs.enabled=!prefs.enabled;Save(true);Note(prefs.enabled?"Эквалайзер включён":"Эквалайзер выключен");break;
    case "profile":{
      if(prefs.profiles.Count==0){Note("Сначала сохрани свой профиль EQ");return;}
      var list=prefs.profiles.ToList();
      int idx=(list.FindIndex(v=>v.Value.SequenceEqual(prefs.gains))+1)%list.Count;
      Manual();prefs.enabled=true;prefs.gains=list[idx].Value.ToArray();Save(true);Note("Профиль • "+list[idx].Key);break;}
    case "mixer":Process.Start(new ProcessStartInfo("ms-settings:apps-volume"){UseShellExecute=true});break;
    case "show":Reveal();break;
    case "widget":ToggleWidget();break;
    case "timer":SetSleep(sleepUntil.HasValue?0:30);break;
    case "play":case "next":case "prev":
      if(bridge?.Active==true){if(!await bridge.Forward(action))Note("Плеер не ответил");}else Actions.Press(action);break;
    case "up":case "down":case "mute":if(!Actions.Press(action))Note("Windows отклонила команду");break;
    default:if(action.StartsWith("key:")&&!Actions.Press(action))Note("Не удалось нажать клавиши");break;
   }
 }
 static int Value(JsonElement d,int max){
    int n=d.GetProperty("v").GetInt32();if(n<0||n>max)throw new FormatException();return n;
 }
 static byte HoldCode(string a,int side)=>a switch{"noise"=>2,"volume"=>3,"assistant"=>1,"spotify"=>4,_=>(byte)(5+side)};
 bool apoBusy;
 async Task ApoSetup(string? action){
   if(apoBusy)return;
   if(action=="check"){InitAudio();Push();Note(eq.Status);return;}
   if(action!=eq.Action)return;
   if(action=="effects"){Process.Start(new ProcessStartInfo("ms-settings:sound"){UseShellExecute=true});return;}
   if(action is not ("install" or "select"))return;
   string? selector=Equalizer.Selector();
   if(action=="install"&&selector!=null||action=="select"&&selector==null){InitAudio();Push();return;}
   if(selector==null&&!ApoBundle.Included){
      Process.Start(new ProcessStartInfo("https://sourceforge.net/projects/equalizerapo/files/1.4.2/"){UseShellExecute=true});return;
   }
   apoBusy=true;Push();
   string result="";
   try{
      if(await ApoBundle.Run(selector)!=0)result="Мастер закрыт. Проверь выбранный выход.";
   }catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223){result="Установка отменена";}
   catch(InvalidDataException){result="Файл повреждён. Скачай CoreTune заново.";}
   catch{result="Не удалось запустить мастер Equalizer APO";}
   finally{apoBusy=false;}
   if(closed)return;
   InitAudio();Push();
   Note(result!=""?result:eq.Ready?"Профиль записан. Проверь звук в плеере.":eq.Status);
 }
 async void MessageFromPage(object? sender,CoreWebView2WebMessageReceivedEventArgs e){
   if(!ready||closed)return;
   try{
    using var doc=JsonDocument.Parse(e.WebMessageAsJson);var d=doc.RootElement;
    var type=d.GetProperty("cmd").GetString();
    if(test!=null&&type is "fit" or "volume" or "muteBuds" or "hide" or "release" or "official" or "connect")CancelTest("Настройка остановлена");
    if(await UniversalCommand(type,d))return;
    if(GenericMode&&type is "eq" or "one" or "ambient" or "balance" or "toggle" or "holds" or "taps" or "release" or "cycle" or "fit" or "sideTone" or "seamless" or "callPath" or "talk" or "voiceOn" or "official" or "locate" or "phone" or "pc" or "dnaStart" or "dnaEnabled" or "dnaForget")return;
    switch(type){
     case "apoSetup":await ApoSetup(d.GetProperty("v").GetString());break;
     case "sources":{
       if(!ApoBundle.Included)break;
       using var dialog=new SaveFileDialog{FileName=ApoBundle.Archive,Filter="ZIP (*.zip)|*.zip",DefaultExt="zip"};
       if(dialog.ShowDialog(this)==DialogResult.OK){await ApoBundle.Export(dialog.FileName);Note("Исходники сохранены");}
       break;}
     case "connect":if(GenericMode){SwitchOutput("","",false);break;}if(away)ReturnFromPhone();else{InitAudio();radio.Reconnect(true);Push();}break;
     case "bluetooth":Process.Start(new ProcessStartInfo("ms-settings:bluetooth"){UseShellExecute=true});break;
     case "hide":WindowState=FormWindowState.Minimized;break;
     case "noise":await Noise(Value(d,remoteType=="aap"?3:2));break;
     case "eq":await radio.Send(134,(byte)Value(d,5));break;
     case "one":await radio.Send(111,(byte)Value(d,1));break;
     case "ambient":await radio.Send(132,(byte)Value(d,2));break;
     case "balance":await radio.Send(143,(byte)Value(d,32));break;
     case "toggle":{
       var bits=Buds.flags.Select(x=>(byte)(x?1:0)).ToArray();int n=Value(d,6);
       bits[n]^=1;await radio.Send(144,bits);break;
     }
     case "holds":{
       if(!Buds.online)break;
       var a=d.GetProperty("values").Deserialize<string[]>()!;
       if(a.Length!=2||!a.All(Actions.Valid))throw new FormatException();
       byte l=HoldCode(a[0],0),r=HoldCode(a[1],1);
       if(Buds.holdL!=l||Buds.holdR!=r)await radio.Send(146,l,r);
       if(Buds.online&&Buds.holdL==l&&Buds.holdR==r){
         prefs.holds=a;Save();Note("Назначения сохранены");
       }else Note("Назначения не подтверждены. Проверь подключение.");
       break;}
     case "taps":{
       var a=d.GetProperty("values").Deserialize<string[]>()!;
       if(a.Length!=3||!a.All(Actions.Valid))throw new FormatException();
       prefs.taps=a;prefs.capture=d.GetProperty("on").GetBoolean();
       await bridge!.Set(prefs.capture&&Buds.online&&Buds.flags[0]);
       Save();Note(prefs.capture?"Переназначение медиакнопок сохранено":"Штатные действия восстановлены");break;}
     case "graphic":{
       var a=d.GetProperty("values").Deserialize<int[]>()!;
       if(a.Length!=10||a.Any(x=>x is <-12 or >12))throw new FormatException();
       Manual();prefs.gains=a;prefs.enabled=d.GetProperty("on").GetBoolean();Save(true);break;}
     case "save":{
       string name=d.GetProperty("name").GetString()!.Trim();
       if(name.Length==0||name.Length>32||name.Any(char.IsControl))throw new FormatException();
       prefs.profiles[name]=(eq.Automatic?.gains??prefs.gains).ToArray();Save();Note("Профиль сохранён");break;}
     case "delete":prefs.profiles.Remove(d.GetProperty("name").GetString()!);Save();Note("Профиль удалён");break;
     default:await More(type,d);break;
    }
   }catch(Exception ex){if(!closed)Note(ex is FormatException?"Проверь назначение и сочетание клавиш":"Не удалось применить действие");}
 }
}
