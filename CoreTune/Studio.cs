using System.Text.Json;
using System.Reflection;
using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace CoreTune;
sealed partial class PanelForm {
 static string Resource(string name){
   using var f=Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreTune."+name)!;
   using var rd=new StreamReader(f);return rd.ReadToEnd();
 }
 StudioPrefs Config=>prefs.studio;
 readonly Journal journal=new(Settings.Root);
 readonly System.Windows.Forms.Timer pulse=new(){Interval=66};
 SpeechGate? speech;
 Spectrum? spectrum;
 SoundOut? sound;
 int mode,ambience=14,oldNoise=-1,lastRev=-1;
 string matched="",candidate="",blocked="",generic="",altEndpoint="",activeScene="",audioError="";
 string[] sources=[],microphoneNames=[],microphoneIds=[];
 long locateEnd,talkEnd,seenSpeech,stable,spectrumRetry;
 bool changing,scanning,manualTalk;
 Scene? undo;
 long Now=>Environment.TickCount64;
 bool GenericMode=>generic.Length>0;
 bool CanLocate=>Buds.online&&Buds.wearL==2&&Buds.wearR==2&&volume>0&&!muted&&output!=null&&!Buds.testing&&!InTalk;
 bool InTalk=>talkEnd>0;
 int talkSecs=>(int)Math.Max(0,(talkEnd-Now+999)/1000);
 int searchSecs=>(int)Math.Max(0,(locateEnd-Now+999)/1000);
 string displayName=>GenericMode?(detectedLabel==""?generic:detectedLabel):Buds.online?Buds.Driver.Label:"Наушники";
 object StudioInfo()=>new{universal=UniversalState(),assist=AssistantState(),generic=GenericMode,displayName,mode,ambience,searchSecs,talkSecs,CanLocate,activeScene,matched,sources,microphoneNames,speaking=speech!=null,mic=speech?.Name??"",visualError=audioError,mono=eq.Mono,undo=undo!=null,rev=journal.Revision,actual=eq.Automatic,ruleSuspended=blocked.Length>0};
 void SendAux(object data,bool both=false){
   if(!ready||closed)return;
   string json=JsonSerializer.Serialize(data,Settings.Json);
   web.CoreWebView2.PostWebMessageAsJson(json);
   if(both&&miniReady&&mini?.Visible==true)miniWeb?.CoreWebView2?.PostWebMessageAsJson(json);
 }
 void RefreshJournal(){lastRev=journal.Revision;SendAux(new{history=journal.Report(ShownBuds)});}
 void StudioStart(){
   Config.Validate();Db.LoadExtras();
   pulse.Tick+=(_,_)=>{
      if(closed)return;
      AssistantPulse();
      if(spectrum!=null&&miniReady&&mini?.Visible==true){
         var bars=Now-Interlocked.Read(ref spectrum.EventTime)<350?spectrum.Bars:new int[28];
         miniWeb?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(new{bars}));
      }
      if(speech!=null){
        if(speech.Faulted){StopSpeech();Note("Микрофон недоступен");return;}
        var time=Interlocked.Read(ref speech.LastSpeech);
        if(time!=seenSpeech&&Buds.BothWorn&&!manualTalk&&Now-time<550){
          seenSpeech=time;
          if(!InTalk&&!changing)_=Talk(false);else if(InTalk)talkEnd=Now+Config.hang*1000;
        }
        if(Visible)SendAux(new{level=speech.Meter});
      }
      if(!changing&&InTalk&&Now>=talkEnd)_=LeaveTalk();
      if(mode<0&&(Now>=locateEnd||!CanLocate))StopSound();
   };
   pulse.Start();_=DiscoverAudio();
 }
 void StudioTick(){
   AssistantTick();UniversalTick();
   if(timer%2==0){
      if(timer%6==0)_=DiscoverAudio();
      if(mode!=0&&sound!=null&&!sound.Playing)StopSound();
      if(spectrum?.Failed==true){StopCapture();audioError="Спектр недоступен";spectrumRetry=Now+15000;Push();}
      if(!Config.visual||mini?.Visible!=true||output==null)StopCapture();
      else if(spectrum==null&&Now>=spectrumRetry){
         try{spectrum=new();spectrum.Start(output);audioError="";Push();}
         catch{StopCapture();audioError="Спектр недоступен";spectrumRetry=Now+15000;Push();}
      }
      if(InTalk||mode<0)SendAux(new{statusTick=true,talkSecs,searchSecs},true);
      if(Config.autoMix||eq.Automatic!=null||Config.meetings)CheckApps();
      if(timer%120==0&&Buds.online&&Config.history)journal.Add(Buds);
      if(prefs.tab==5&&lastRev!=journal.Revision&&ready)RefreshJournal();
   }
 }
 void StudioRadio(){
   if(InTalk&&Buds.online&&Buds.noise!=2)_=LeaveTalk(false);
   if(Buds.online){if(GenericMode)DropRemote();altEndpoint=generic="";if(!away)linkStatus="";}
   else{StopSpeech();if(InTalk)_=LeaveTalk(false);if(mode!=0&&!GenericMode)StopSound();}
   if(mode<0&&!CanLocate)StopSound();
   if(InTalk&&!manualTalk&&!Buds.BothWorn)_=LeaveTalk();
   bool mono=Buds.online&&Config.mono&&((Buds.wearL==1)^(Buds.wearR==1));
   if(eq.Mono!=mono){eq.Mono=mono;eq.Apply(prefs);}
   if(Config.history)journal.Add(Buds);
 }
 void StopStudio(){
   libraryLife.Cancel();DropRemote();CancelTest("");pulse.Stop();pulse.Dispose();StopCapture();speech?.Dispose();sound?.Dispose();
   if(eq.Mono||eq.Duck||eq.Locating||eq.Automatic!=null){
      eq.Mono=eq.Duck=eq.Locating=false;eq.Automatic=null;eq.Apply(prefs);
   }
 }
 void StopCapture(){spectrum?.Dispose();spectrum=null;}
 void ListMics(){
   List<string> ids=[],names=[];
   if(outputs!=null)foreach(var d in outputs.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
      using(d){names.Add(d.FriendlyName);ids.Add(d.ID);}
   }
   microphoneNames=names.ToArray();microphoneIds=ids.ToArray();Push();
   if(ids.Count==0)Note("Windows не видит микрофонов");
 }
 void StopSpeech(){
    if(speech==null)return;
    speech.Dispose();speech=null;seenSpeech=0;
    if(InTalk&&!manualTalk)_=LeaveTalk();Push();
 }
 async Task Talk(bool manual){
   if(changing||!Buds.noiseSupported||test!=null)return;
   if(InTalk){if(manual)await LeaveTalk();return;}
   if(!Buds.online||(!Buds.BothWorn&&!Buds.one)||mode<0||Buds.testing){if(manual)Note("Надень оба наушника или разреши фон с одним");return;}
   changing=true;oldNoise=Buds.noise;manualTalk=manual;
   try{
     if(oldNoise!=2)await radio.Send(120,2);
     if(closed||!Buds.online||Buds.noise!=2){Note("Фон не подтверждён");return;}
     talkEnd=Now+(manual?30000:Config.hang*1000);
     eq.Duck=true;eq.Apply(prefs);
   }finally{changing=false;if(!InTalk)manualTalk=false;Push();}
 }
 async Task LeaveTalk(bool restore=true){
   if(!InTalk)return;
   talkEnd=0;manualTalk=false;eq.Duck=false;eq.Apply(prefs);changing=true;
   try{if(restore&&Buds.online&&Buds.noise==2&&oldNoise is 0 or 1)await radio.Send(120,(byte)oldNoise);}
   finally{changing=false;Push();}
 }
 void StopSound(){
    sound?.Dispose();sound=null;mode=0;locateEnd=0;
    if(eq.Locating){eq.Locating=false;eq.Apply(prefs);}
    Push();
 }
 async Task PlaySound(int target){
   if(test!=null)return;
   if(mode!=0)StopSound();
   if(target==0)return;
   if(output==null||(!GenericMode&&!Buds.online)){Note("Выбери стереовыход");return;}
   if(target<0&&!CanLocate){Note("Сними оба наушника и проверь громкость");return;}
   mode=target;
   if(target<0){
     locateEnd=Now+8400;eq.Locating=true;eq.Apply(prefs);Push();
     var until=locateEnd;
     await Task.Delay(400);
     if(closed||mode!=target||locateEnd!=until)return;
     if(!CanLocate){StopSound();return;}
   }
   try{sound=new();sound.Start(output!,target,ambience);Push();}
   catch{StopSound();Note("Не удалось открыть стереовыход");}
 }
}
