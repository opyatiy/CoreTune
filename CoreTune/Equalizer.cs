using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Globalization;
using NAudio.CoreAudioApi;

namespace CoreTune;

sealed class Settings {
 public bool enabled=true, capture=false;
 public Dictionary<string,DeviceAudio> outputs4=new();
 public HashSet<string> favorites=new();
 public StudioPrefs studio=new();
 public bool pin=true,widgetOnStart=false,closeToTray=false,autoPause=false,hotkey=false,alerts=true;
 public int wx=int.MinValue,wy=int.MinValue,low=15;
 public int lastCase=-1;
 public DateTime caseTime=default;
 public string caseKey="";
 public int tab=0,pauseMode=-1;
 public int PauseSetting=>pauseMode is >=0 and <=2?pauseMode:autoPause?2:0;
 public int[] gains=new int[10];
 public string[] holds=["noise","noise"];
 public string[] taps=["play","next","prev"];
 public Dictionary<string,int[]> profiles=new();
 public static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CoreTune");
 static readonly string FileName=Path.Combine(Root,"settings.json");
 public static readonly JsonSerializerOptions Json=new(){IncludeFields=true,WriteIndented=true};
 public static Settings Load(){
   try{
     var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName),Json)!;
     s.outputs4??=new();s.favorites??=new();s.studio??=new();s.studio.Validate();
     foreach(var key in s.outputs4.Keys.ToArray()){
        var entry=s.outputs4[key];if(entry==null||!Artwork.Key(key)){s.outputs4.Remove(key);continue;}
        if(entry.art?.Valid()!=true)entry.art=new();
     }
     if(s.holds.Length==2&&s.taps.Length==3&&s.gains.Length==10&&s.gains.All(x=>Math.Abs(x)<=12)&&s.profiles.All(v=>v.Value.Length==10&&v.Value.All(g=>Math.Abs(g)<=12)))return s;
   }catch{}
   return new();
 }
 public void Save(){Directory.CreateDirectory(Root);Write(FileName,JsonSerializer.Serialize(this,Json));}
 public static void Write(string file,string content){
    var tmp=file+".coretmp";File.WriteAllText(tmp,content,new UTF8Encoding(false));
    for(int i=0;;i++){try{File.Move(tmp,file,true);break;}catch(Exception ex) when(i<5&&ex is IOException or UnauthorizedAccessException){Thread.Sleep(35);}}
 }
}
sealed class Equalizer {
 public static readonly int[] Freq=[31,63,125,250,500,1000,2000,4000,8000,16000];
 const string DefaultHash="6DCCCE92C8FE2E244CF7440CF51B4163F87E57BD3DFBF8E2CE7F2636F53AEF91";
 const string Label="# CoreTune • ";
 string? path,endpoint;
 int rate=48000;
 public Scene? Automatic=null;
 public bool Calibrating=false,Duck=false,Mono=false,Locating=false;
 public string Config=>path??"";
 public string Endpoint=>endpoint??"";
 public int Rate=>rate;
 public string Status {get;private set;}="Поиск Equalizer APO";
 public bool Ready {get;private set;}
 public static string Render(string id,bool enabled,int[] gains){
    if(gains.Length!=10 || gains.Any(v=>v is < -12 or >12))throw new ArgumentException();
    string cfg=Label+"Universal\r\nDevice: "+Guid.Parse(id).ToString("B")+"\r\n";
    if(!enabled || gains.All(v=>v==0))return cfg+"# Bypass\r\n";
    var pad=Math.Max(0,gains.Max());
    return cfg+"Preamp: "+(-pad).ToString(CultureInfo.InvariantCulture)+" dB\r\nGraphicEQ: "+
      string.Join("; ",Freq.Zip(gains,(f,v)=>FormattableString.Invariant($"{f} {v}")))+"\r\n";
 }
 public string ActivePair="";
 public void Search(IHeadsetDriver? driver=null,string selected=""){
   driver??=Drivers.Core;
   Ready=false;endpoint=null;
   try{
     path=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\EqualizerAPO","ConfigPath",null) as string;
     if(path==null||!File.Exists(Path.Combine(path,"config.txt"))){Status="Установи Equalizer APO";return;}
     using var audio=new MMDeviceEnumerator();
     using var reg=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO\Child APOs");
     var ids=reg?.GetSubKeyNames()??[];
     List<string> eligible=new();
     foreach(var d in audio.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active|DeviceState.Unplugged|DeviceState.Disabled)){
       using(d){
        var name=d.FriendlyName;
        if(!Drivers.Stereo(name)||(selected!=""?d.ID!=selected||d.State!=DeviceState.Active:Drivers.Candidate(name)!=driver))continue;
        if(selected!=""&&d.AudioClient.MixFormat.Channels!=2)continue;
        int pos=d.ID.LastIndexOf('{'); if(pos<0||!Guid.TryParse(d.ID[pos..],out var id))continue;
        if(ids.Contains(id.ToString("B"),StringComparer.OrdinalIgnoreCase)){
          eligible.Add(id.ToString("B"));
          try{rate=d.AudioClient.MixFormat.SampleRate;}catch{}
        }
       }
     }
     if(eligible.Count!=1){Status="Выбери стереовыход "+(selected!=""?"этой пары":driver.Label)+" в Device Selector";return;}
     endpoint=eligible[0];Ready=true;Status="Equalizer APO";
   }catch{Status="Проверь установку Equalizer APO";}
 }
 public void Apply(Settings s){
    if(!Ready||path==null||endpoint==null)return;
    try{
       string main=Path.Combine(path,"config.txt"),sub=Path.Combine(path,"CoreTune.txt");
       var raw=File.ReadAllBytes(main);var config=File.ReadAllText(main);
       var orig=Convert.ToHexString(SHA256.HashData(raw))==DefaultHash;
       if(File.Exists(sub)){
           var first=File.ReadLines(sub).FirstOrDefault();
           if(first!=Label+"Galaxy Buds Core"&&first!=Label+"Universal")throw new IOException();
       }
       bool included=config.Replace("\r","").Split('\n').Any(line=>line.Trim().Equals("Include: CoreTune.txt",StringComparison.OrdinalIgnoreCase));
       if(!included&&!orig&&config.Trim().Length>0){
          Ready=false;Status="Добавь Include: CoreTune.txt в конец config.txt";
          Settings.Write(sub,Compose(s));return;
       }
       string curve=Compose(s);
       if(!File.Exists(sub)||File.ReadAllText(sub)!=curve)Settings.Write(sub,curve);
       if(!included){
           string backup=main+".before-CoreTune.bak";
           if(!File.Exists(backup))File.Copy(main,backup);
           if(!File.ReadAllBytes(main).SequenceEqual(raw))throw new IOException();
           Settings.Write(main,"# CoreTune | Original saved in config.txt.before-CoreTune.bak\r\nInclude: CoreTune.txt\r\n");
       }
    }catch{Ready=false;Status="Не удалось записать профиль Equalizer APO";}
 }
 string Compose(Settings s){
   if(Locating||Calibrating)return Render(endpoint!,false,s.gains);
   var mix=Automatic;
   string cfg=Render(endpoint!,mix?.enabled??s.enabled,mix?.gains??s.gains);
   if(Duck)cfg+="Preamp: -16 dB\r\n";
   if(Mono)cfg+="Copy: L=0.5*L+0.5*R R=0.5*L+0.5*R\r\n";
   int stage=mix?.space??s.studio.space;
   if(!Mono&&stage>0)cfg+=Spatial.Filters(path!,stage,rate);
   if(s.outputs4.TryGetValue(ActivePair,out var sound))cfg+=sound.Render(Library.BuiltIn.Value);
   if(s.studio.ears.TryGetValue(ActivePair,out var dna))cfg+=dna.Render();
   return cfg;
 }
}
