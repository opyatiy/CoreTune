using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;
using System.Diagnostics;
using System.Text.Json;

namespace CoreTune;
sealed partial class PanelForm {
 readonly RemovalTracker removal=new();
 readonly MeetingSwitch meetings=new();
 ListeningTest? test;
 WasapiOut? tone;
 bool away,switching,probing;
 string linkStatus="",testNote="",pauseInfo="";
 long nextAlarm;
 int checkedRev=-1;
 BatteryCheck check=new(0,0,0,0,false);
 string MeetingId=>meetings.Active!=""&&Config.meetings&&Config.scenes.ContainsKey(Config.meetingScene)?"@"+meetings.Active:"";
 object AssistantState()=>new{
     away,switching,linkStatus,pauseInfo,call=meetings.Active,check,testNote,probing,
     dna=Config.ears.GetValueOrDefault(Buds.identity),
     test=test==null?null:new{index=test.Index,step=test.Step,heard=test.Listened,done=test.Done,result=test.Result,volume=test.Volume}
 };
 void AssistantPulse(){
   if(removal.Due(Now)&&ShownBuds.online&&prefs.PauseSetting>0&&!away)_=PausePlayer(true);
   if(test!=null&&(!Visible||!Buds.online||!Buds.BothWorn||test.Key!=Buds.identity||Buds.testing||volume!=test.Volume||muted||meetings.Active!=""))
      CancelTest("Условия изменились. Настройка остановлена");
 }
 void AssistantTick(){
   if(timer%2==0){
      CheckMeeting();
      if(lastAlarmPair!=ShownBuds.identity){nextAlarm=0;lastAlarmPair=ShownBuds.identity;checkedRev=-1;}
      if(checkedRev!=journal.Revision){
         checkedRev=journal.Revision;
         check=Config.history?journal.Guard(Config.gap):new(0,0,0,0,false);
         if(check.unusual&&ShownBuds.online&&Config.guardian&&Now>=nextAlarm){
            nextAlarm=Now+3600000;
            tray.ShowBalloonTip(7000,"CoreTune · Расход заряда",(check.faster>0?"Левый":"Правый")+" разряжается быстрее. Разница за "+check.minutes+" мин — "+Math.Abs(check.left-check.right)+" п. п.",ToolTipIcon.Info);
         }
         Push();
      }
   }
 }
 string lastAlarmPair="";
 void CheckMeeting(bool reset=false){
    List<string> active=[];
    if(!reset&&Config.meetings&&(GenericMode||Buds.online)&&outputs!=null){
      try{
        foreach(var dev in outputs.EnumerateAudioEndPoints(DataFlow.Capture,DeviceState.Active)){
          using(dev)try{
            var sessions=dev.AudioSessionManager;sessions.RefreshSessions();
            var items=sessions.Sessions;
            for(int i=0;i<items.Count;i++)try{
               using var s=items[i];
               if(s.State!=AudioSessionState.AudioSessionStateActive||s.GetProcessID==0||s.GetProcessID==Environment.ProcessId)continue;
               using var proc=Process.GetProcessById((int)s.GetProcessID);
               active.Add(proc.ProcessName);
            }catch{}
          }catch{}
        }
      }catch{}
    }
    if(meetings.Update(active,Config.calls,Now,reset||!Config.meetings||(!GenericMode&&!Buds.online))){
       CheckApps(false,true);
       if(meetings.Active!="")Note("Встреча · "+meetings.Active);
    }
 }
 async Task ToPhone(){
   if(GenericMode||away||switching||!Buds.online||radio.Address==0||Buds.testing||changing)return;
   switching=true;var address=radio.Address;var session=radio.ConnectionCount;
   try{
      CancelTest("");StopSound();speech?.Dispose();speech=null;
      await LeaveTalk();
      if(closed||!Buds.online||radio.Address!=address||session!=radio.ConnectionCount)return;
      away=true;linkStatus="Освобождаю соединение…";radio.Pause(true);Push();
      await Task.Delay(350);
      if(closed)return;
      bool ok=await Task.Run(()=>WindowsLink.Release(address));
      if(closed)return;
      linkStatus=ok?"Выбери наушники в Bluetooth телефона. Возврат на ПК доступен ниже.":"Канал управления на паузе. Отключи наушники в Bluetooth Windows и выбери их на телефоне.";
   }finally{switching=false;Push();}
 }
 void ReturnFromPhone(){
    if(switching)return;
    away=false;linkStatus="Подключаю к ПК. Если аудио осталось на телефоне, выбери наушники в Bluetooth Windows.";
    radio.ReturnToPc();Push();
 }
 bool ReadyForTest=>!GenericMode&&Buds.online&&output!=null&&eq.Ready&&Buds.BothWorn&&!Buds.testing&&!InTalk&&!changing&&speech==null&&mode==0&&meetings.Active==""&&volume is >0 and <=40&&!muted;
 void CancelTest(string message){
    if(test==null)return;
    test=null;probing=false;testNote=message;tone?.Dispose();tone=null;
    if(eq.Calibrating){eq.Calibrating=false;eq.Apply(prefs);}
    Push();
 }
 async Task PlayProbe(){
    var current=test;
    if(current==null||current.Done||probing)return;
    VolumeRead();
    if(!ReadyForTest||test!=current||current.Volume!=volume){CancelTest("Проверь громкость, подключение и посадку");return;}
    current.Listened=false;probing=true;testNote="";
    try{
       eq.Calibrating=true;eq.Apply(prefs);Push();
       await Task.Delay(320);
       if(closed||test!=current)return;
       VolumeRead();
       if(test!=current||volume!=current.Volume||!ReadyForTest)throw new IOException();
       var format=output!.AudioClient.MixFormat;
       if(format.Channels!=2)throw new IOException();
       tone=new WasapiOut(output,AudioClientShareMode.Shared,true,60);
       var signal=new ProbeTone(format.SampleRate,current.Index,current.Step);
       var stopped=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
       tone.PlaybackStopped+=(_,e)=>stopped.TrySetResult(e.Exception==null);
       tone.Init(signal.ToWaveProvider());tone.Play();
       bool ok=await stopped.Task.WaitAsync(TimeSpan.FromSeconds(4));
       if(test==current&&!closed){
          current.Listened=ok;
          if(!ok)testNote="Выход недоступен. Повтори попытку";
       }
    }catch{if(test==current)testNote="Не удалось проиграть тон. Проверь стереовыход";}
    finally{
       if(test==current&&!closed){
         tone?.Dispose();tone=null;probing=false;eq.Calibrating=false;eq.Apply(prefs);Push();
       }
    }
 }
 async Task AssistantCommand(string? cmd,JsonElement d){
    bool Yes()=>d.GetProperty("v").GetBoolean();
    switch(cmd){
      case "phone":await ToPhone();break;
      case "pc":ReturnFromPhone();break;
      case "guard":Config.guardian=Yes();checkedRev=-1;Save();break;
      case "gap":Config.gap=Math.Max(3,Value(d,20));checkedRev=-1;Save();break;
      case "meetings":Config.meetings=Yes();CheckMeeting(true);Save();break;
      case "callScene":{
        string id=d.GetProperty("v").GetString()!;
        if(Config.scenes.ContainsKey(id)){Config.meetingScene=id;CheckApps(false,true);Save();}
        break;}
      case "callApps":{
        string[] apps=d.GetProperty("v").GetString()!.Split([',',';'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
           .Select(x=>x.ToLowerInvariant()).Select(x=>x.EndsWith(".exe")?x[..^4]:x).Distinct().ToArray();
        if(apps.Length is <1 or >24||apps.Any(x=>x.Length is 0 or >100||x.IndexOfAny(Path.GetInvalidFileNameChars())>=0)){Note("Введи имена процессов через запятую");return;}
        Config.calls=apps;CheckMeeting(true);Save();Note("Список приложений сохранён");break;}
      case "dnaStart":
        VolumeRead();
        if(ReadyForTest&&test==null){test=new(Buds.identity,volume);testNote="";Push();}
        else Note("Надень оба наушника. Нужен APO, громкость 1–40% и выключенный режим разговора");
        break;
      case "dnaPlay":await PlayProbe();break;
      case "dnaAnswer":if(!probing&&test!=null){test.Answer(Value(d,3));testNote="";Push();}break;
      case "dnaApply":
        if(test!=null&&test.Key==Buds.identity&&Buds.online&&test.Result is EarCurve curve){
           Config.ears[Buds.identity]=curve;CancelTest("Настройка применена к этой паре");Save(true);
        }break;
      case "dnaCancel":CancelTest("");break;
      case "dnaEnabled":if(Config.ears.TryGetValue(Buds.identity,out var saved)){saved.enabled=Yes();Save(true);}break;
      case "dnaForget":if(Buds.online){Config.ears.Remove(Buds.identity);testNote="Профиль удалён";Save(true);}break;
    }
 }
}
