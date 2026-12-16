using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NAudio.CoreAudioApi;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;
namespace CoreTune;

sealed partial class PanelForm {
 static Library Db=>Library.BuiltIn.Value;
 BudState foreign=new(){Driver=Drivers.Generic};
 BudState ShownBuds=>GenericMode?foreign:Buds;
 bool autoPaused;
 string detectedLabel="";
 bool pinned,databusy,remoteBusy,remoteSingle;
 int remoteModes=3;
 string remoteInfo="",remoteType="";
 long seenRadio,nextRadio;
 CancellationTokenSource? remoteLife;
 readonly CancellationTokenSource libraryLife=new();
 BluetoothLEAdvertisementWatcher? watch;
 record Endpoint(string id,string label,string key,bool system,bool galaxy);
 static string HashId(string raw)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
 IEnumerable<Endpoint> Outputs(){
    var list=new List<Endpoint>();
    try{
       if(outputs==null)return list;
       string active="";
       try{using var d=outputs.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);active=d.ID;}catch{}
       foreach(var d in outputs.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active)){
          using(d)try{
             if(!Drivers.Stereo(d.FriendlyName)||d.AudioClient.MixFormat.Channels!=2)continue;
             list.Add(new(d.ID,d.FriendlyName,HashId(d.ID),active==d.ID,Drivers.Candidate(d.FriendlyName)!=Drivers.Generic));
          }catch{}
       }
    }catch{}
    return list.OrderByDescending(x=>x.system);
 }
 void OutputList()=>SendAux(new{routes=Outputs().Select(x=>new{x.key,x.label,x.system,x.galaxy}).ToArray()});
 DeviceAudio SoundForPair(bool create=false){
    string id=ShownBuds.identity;
    if(id.Length!=16)return new();
    if(prefs.outputs4.TryGetValue(id,out var profile)&&profile!=null)return profile;
    var a=new DeviceAudio();if(create)prefs.outputs4[id]=a;return a;
 }
 ModelItem? Selected(DeviceAudio audio)=>Db.Models.GetValueOrDefault(audio.model??"")??(GenericMode?airModel:null)??DeviceNames.Identify(Db,displayName);
 string HeadsetTitle=>DeviceNames.Title(displayName,GenericMode?Selected(SoundForPair()):null,GenericMode,Buds.online);
 void AutomaticCorrection(){
    var audio=SoundForPair();
    if(!audio.autoEq)return;
    var match=Db.Best(Selected(audio),displayName);
    audio.filter=match?.Id??"";audio.enabled=match!=null;
 }
 bool AirEnabled=>AirPodsOutput||GenericMode&&(Library.Key(generic).Contains("beats")||Selected(SoundForPair())?.Apple==true);
 object UniversalState(){
    var audio=SoundForPair();
    var m=Selected(audio);if(!GenericMode&&!Buds.online)m=null;var visual=ArtState(m,audio);var best=Db.Best(m,displayName);
    var current=Db.Eq.GetValueOrDefault(audio.filter??"");
    return new{visual,audio,pinned,endpoint=generic,route=GenericMode?HashId(altEndpoint):"",assign=ShownBuds.identity.Length==16&&(GenericMode||Buds.online),
      model=m?.Title??displayName,make=m?.brand??"",code=m?.code??"",match=best?.Id??"",current=current?.name??"",source=current?.source??"",
      bands=current?.gains,pad=current?.pad??0,models=Db.Models.Count,filters=Db.Eq.Count,names=Db.Count,brands=Db.Brands,stamp=Db.Stamp,databusy,
      remote=remoteType,remoteInfo,remoteBusy,single=remoteSingle,modes=remoteModes,air=AirEnabled,
      airPods=AirPodsOutput,controls=apple?.Pods.Controls,adapter=GenericMode?ExternalMonitor.Adapter(generic)?.brand??"":""};
 }
 void SwitchOutput(string name,string id,bool pin,string detected=""){
    if(closed)return;
    if(away||switching||InTalk||changing||Buds.testing){Note("Заверши текущий режим наушников");return;}
    CancelTest("");StopCapture();StopSpeech();if(mode!=0)StopSound();
    DropRemote();removal.Reset();pauseInfo="";undo=null;activeScene="";
    lastOutput="";generic=name;detectedLabel=detected;altEndpoint=id;pinned=pin;
    lowLeft=lowRight=lowBox=false;
    foreign=new(){Driver=Drivers.Generic,identity=id==""?"":HashId(id),status="Стереовыход Windows"};
    autoPaused=!pin&&id!="";
    if(pin||autoPaused){if(!radio.Paused)radio.Pause(true);if(bridge!=null)_=bridge.Set(false);}
    else if(id==""&&radio.Paused)radio.Pause(false);
    eq.Mono=false;eq.Automatic=null;matched=blocked=candidate="";
    VolumeRead(true);InitAudio();CheckApps(false,true);
    if(GenericMode)tray.Text="CoreTune • "+generic[..Math.Min(45,generic.Length)];
    Push();RefreshJournal();
 }
 void ClearReading(){
    foreign=new(){Driver=Drivers.Generic,identity=foreign.identity,status="Стереовыход Windows"};
    airModel=null;airTint="";remoteSingle=false;remoteModes=3;seenRadio=0;removal.Reset();
 }
 void DropRemote(){
    var old=remoteLife;remoteLife=null;
    old?.Cancel();old?.Dispose();
    apple?.Dispose();apple=null;
    if(watch!=null){
       var last=watch;watch=null;
       try{last.Stop();}catch{}
    }
    remoteInfo=remoteType="";remoteBusy=false;ClearReading();
 }
 void Received(Cells cells){
    if(!GenericMode||closed||!cells.Present)return;
    bool variantChange=airTint!=cells.finish||airModel?.code!=cells.product;
    if(remoteType=="air"&&variantChange){
       airModel=Db.Models.Values.FirstOrDefault(x=>x.Apple&&x.code==cells.product);airTint=cells.finish;
    }
    bool same=!variantChange&&seenRadio!=0&&foreign.left==cells.l&&foreign.right==cells.r&&foreign.box==cells.box&&foreign.chargeL==cells.cl&&foreign.chargeR==cells.cr&&foreign.chargeCase==cells.cb&&foreign.wearL==cells.wl&&foreign.wearR==cells.wr&&foreign.noise==Math.Max(0,cells.mode)&&foreign.remoteNoise==(cells.choices>1);
    seenRadio=Now;
    if(same&&remoteType=="air")return;
    foreign.online=true;foreign.status=remoteType=="air"?"BLE · примерно":remoteType=="aap"?"AirPods · WPods":"Данные получены";
    foreign.left=cells.l;foreign.right=cells.r;foreign.box=cells.box;
    foreign.chargeL=cells.cl;foreign.chargeR=cells.cr;foreign.chargeCase=cells.cb;
    foreign.wearL=cells.wl;foreign.wearR=cells.wr;foreign.noise=Math.Max(0,cells.mode);
    foreign.remoteNoise=cells.choices>1;remoteModes=Math.Max(2,cells.choices);remoteSingle=cells.single;
    remoteInfo=cells.label+" · "+DateTime.Now.ToString("HH:mm:ss")+(remoteType=="air"?" · по радиосигналу":"");
    if(Config.history)journal.Add(foreign);
    List<string> low=[];
    void Check(string part,int level,bool charging,ref bool shown){
       if(level<0)return;
       if(level>prefs.low+4||charging)shown=false;
       if(!shown&&!charging&&prefs.alerts&&level<=prefs.low){shown=true;low.Add(part+" "+level+"%");}
    }
    Check(cells.single?"Заряд":"Левый",cells.l,cells.cl,ref lowLeft);
    Check("Правый",cells.r,cells.cr,ref lowRight);
    Check("Кейс",cells.box,cells.cb,ref lowBox);
    if(low.Count!=0)tray.ShowBalloonTip(5000,HeadsetTitle+" • Низкий заряд",string.Join(" · ",low),ToolTipIcon.Info);
    if(remoteType is "air" or "aap")removal.Observe(cells.wl,cells.wr,prefs.PauseSetting,Now);
    Push();
 }
 void StartAir(){
    if(!AirEnabled)return;
    var models=Library.Bundled().Where(m=>m.Apple&&m.code.StartsWith("PID ")).ToArray();
    // A default Windows label like "AirPods Pro" does not identify a generation.
    var expected=Db.Models.GetValueOrDefault(SoundForPair().model??"");
    string filter=expected?.Apple==true?expected.code:"";
    bool pods=AirPodsOutput;
    var w=new BluetoothLEAdvertisementWatcher{ScanningMode=BluetoothLEScanningMode.Passive};
    watch=w;
    ulong address=0;long stamp=0;int count=0;Cells? previous=null;
    void OnUi(Action act){try{if(!closed)BeginInvoke(new Action(()=>{if(!closed&&w==watch)act();}));}catch{}}
    w.Received+=(_,e)=>{
       if(e.RawSignalStrengthInDBm is < -68 or >0)return;
       try{
          foreach(var part in e.Advertisement.GetManufacturerDataByCompanyId(76)){
             if(part.Data.Length!=27)continue;
             byte[] b=new byte[27];using var r=DataReader.FromBuffer(part.Data);r.ReadBytes(b);
             var cells=WireAudio.Air(b,out var code);
             if(cells==null||!cells.Present||filter!=""&&code!=filter)continue;
             var m=models.FirstOrDefault(x=>x.code==code);
             if(m==null)continue;
             if(filter==""&&pods&&m.brand!="Apple")continue;
             var source=e.BluetoothAddress;
             OnUi(()=>{
                if(Now-stamp>16000){address=0;count=0;previous=null;removal.Reset();}
                if(address!=0&&address!=source){
                   DropRemote();remoteInfo="Несколько сигналов. Оставь рядом одну пару и повтори.";Push();return;
                }
                address=source;stamp=Now;
                count=previous==cells?count+1:1;previous=cells;
                if(count>=2)Received(cells with{label=m.Title});
             });
          }
       }catch{}
    };
    w.Stopped+=(_,e)=>OnUi(()=>{DropRemote();remoteInfo="Windows остановила Bluetooth LE";Push();});
    remoteInfo="Ищу два одинаковых сигнала рядом…";w.Start();Push();
 }
 async Task ReadRemote(int target=-1){
    if(!GenericMode||remoteBusy||remoteLife==null||remoteType is not ("bas" or "native"))return;
    var session=remoteLife;
    remoteBusy=true;Push();
    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
    timeout.CancelAfter(12500);
    try{
       var data=remoteType=="bas"?await ExternalMonitor.Bas(generic,timeout.Token):await ExternalMonitor.Query(generic,target,timeout.Token);
       if(session!=remoteLife||closed)return;
       if(!data.Present)throw new IOException();
       Received(data);
       if(target>=0)Note(data.mode==target?"Наушники подтвердили режим":"Смена режима не подтверждена");
    }catch{
       if(session!=remoteLife||closed)return;
       DropRemote();remoteInfo=target>=0?"Нет подтверждения режима. Обнови данные.":"Нет ответа. Проверь сопряжение и закрой фирменное приложение.";
    }finally{
       if(session==remoteLife){remoteBusy=false;nextRadio=Now+45000;}
       Push();
    }
 }
 async Task Noise(int target){
    if(GenericMode){
       if(remoteType=="aap"&&foreign.remoteNoise&&target>=0&&target<remoteModes)await AppleSetting(13,target+1);
       else if(remoteType=="native"&&foreign.remoteNoise&&target>=0&&target<remoteModes)await ReadRemote(target);
       else Note("Нет подтверждённого управления шумом");
       return;
    }
    await LeaveTalk(false);if(!GenericMode)await radio.Send(120,(byte)target);
 }
 void UniversalTick(){
    if(!GenericMode||timer%2!=0)return;
    if(timer%6==0){
       bool active=false;
       try{active=output!=null&&output.State==DeviceState.Active&&output.ID==altEndpoint;}catch{}
       if(!active){SwitchOutput("","",false);Note("Выход отключён · включён автовыбор");return;}
    }
    if(remoteType=="air"&&seenRadio!=0&&Now-seenRadio>16000){ClearReading();remoteInfo="Сигнал пропал. Ожидаю новые данные…";Push();}
    if((remoteType is "native" or "bas")&&!remoteBusy&&Now>=nextRadio)_=ReadRemote();
 }
 async Task<bool> UniversalCommand(string? cmd,JsonElement d){
    string Id()=>d.GetProperty("v").GetString()??"";
    bool Flag()=>d.GetProperty("v").GetBoolean();
    if(cmd=="catalogPhoto"){BrowsePhoto(d);return true;}
    if(cmd=="cancelCatalog"){browsingPhoto?.Cancel();return true;}
    if(cmd=="photoTry"){TryPhoto(d);return true;}
    if(cmd=="photoStop"){previewPhoto?.Cancel();return true;}
    if(cmd=="artSave"){SaveArt(d);return true;}
    if(cmd=="routes"){OutputList();return true;}
    if(cmd=="airSetting"){await AppleSetting(d.GetProperty("id").GetInt32(),Value(d,100));return true;}
    if(cmd=="wpodsInfo"){
       System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/FPNDev/wpods#before-you-install"){UseShellExecute=true});
       return true;
    }
    if(cmd=="route"){
       if(Id()==""){SwitchOutput("","",false);_=DiscoverAudio();}
       else if(Outputs().SingleOrDefault(x=>x.key==Id()) is Endpoint e){
          if(e.galaxy){SwitchOutput("","",false);radio.Reconnect(true);}
          else SwitchOutput(Library.Clean(e.label),e.id,true);
       }else Note("Выход уже отключён");
       OutputList();return true;
    }
    if(cmd=="remote"){
       if(!GenericMode)return true;
       var action=Id();
       if(action=="refresh"){await ReadRemote();return true;}
       DropRemote();
       if(action=="aap"&&AirPodsOutput){_=MonitorPods();}
       else if(action=="air"&&AirEnabled){
          remoteType="air";try{StartAir();}catch{DropRemote();remoteInfo="Bluetooth LE недоступен";}
       }else if(action=="bas"||action=="native"&&ExternalMonitor.Adapter(generic)!=null){
          remoteType=action;remoteLife=new();await ReadRemote();
       }
       Push();return true;
    }
    if(cmd=="lookup"){
       string q=d.GetProperty("q").GetString()??"",brand=d.GetProperty("brand").GetString()??"";
       if(q.Length<=150&&brand.Length<80)SendAux(new{library=Db.Lookup(q,brand,d.GetProperty("eq").GetBoolean(),d.GetProperty("page").GetInt32(),prefs.favorites,d.GetProperty("saved").GetBoolean())});
       return true;
    }
    if(cmd=="favorite"){
       var id=Id();
       if(Db.Models.ContainsKey(id)||Db.Eq.ContainsKey(id)){
          if(!prefs.favorites.Remove(id)&&prefs.favorites.Count<500)prefs.favorites.Add(id);
          Save();
       }
       return true;
    }
    if(cmd=="updateModels"){
       if(databusy)return true;
       databusy=true;Push();
       try{
          int n=await Db.Update(libraryLife.Token);
          SendAux(new{catalogNote="Список обновлён · новых моделей "+n});
       }catch{SendAux(new{catalogNote="Обновление не удалось. Сохранена прежняя база."});}
       finally{databusy=false;Push();}
       return true;
    }
    if(cmd is not ("pickModel" or "pickFilter" or "eqToggle" or "autoEq" or "blend" or "pan" or "mirror" or "fold" or "clearCorrection"))return false;
    if(ShownBuds.identity.Length!=16||(!Buds.online&&!GenericMode)||test!=null){Note("Сначала подключи наушники или выбери выход");Push();return true;}
    var tone=SoundForPair(true);
    switch(cmd){
       case "pickModel":
          if(!GenericMode||Id()!=""&&!Db.Models.ContainsKey(Id()))return true;
          if(remoteType is "air" or "aap")DropRemote();
          tone.model=Id();AutomaticCorrection();break;
       case "pickFilter":
          if(!Db.Eq.ContainsKey(Id()))return true;
          tone.filter=Id();tone.enabled=true;tone.autoEq=false;tone.blend=100;break;
       case "eqToggle":tone.enabled=Flag()&&Db.Eq.ContainsKey(tone.filter);tone.autoEq=false;break;
       case "autoEq":tone.autoEq=Flag();AutomaticCorrection();break;
       case "blend":tone.blend=Value(d,100);break;
       case "pan":tone.balance=Value(d,200)-100;break;
       case "mirror":tone.swap=Flag();break;
       case "fold":tone.mono=Flag();break;
       case "clearCorrection":tone.autoEq=tone.enabled=false;tone.filter="";tone.blend=100;break;
    }
    Save(true);
    if(!eq.Ready)Note("Сохранено. Для звука выбери этот выход в Equalizer APO");
    return true;
 }
}
