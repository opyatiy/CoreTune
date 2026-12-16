using NAudio.Wave;
using System.Globalization;
namespace CoreTune;

sealed class EarCurve {
 public static readonly int[] Hz=[250,500,1000,2000,4000,8000];
 public int[] correction=new int[12];
 public bool enabled=true;
 public bool Valid=>correction?.Length==12&&correction.All(v=>v is >=-6 and <=0);
 public string Render(){
    if(!Valid||!enabled)return "";
    string Side(int offset,string channel){
       var points=Hz.Select((f,i)=>FormattableString.Invariant($"{f} {correction[offset+i]}"));
       return "Channel: "+channel+"\r\nGraphicEQ: 125 0; "+string.Join("; ",points)+"; 16000 0\r\n";
    }
    return Side(0,"L")+Side(6,"R")+"Channel: all\r\n";
 }
 public static EarCurve? From(IReadOnlyList<int> levels){
    if(levels.Count!=12||levels.Any(x=>x is <-1 or >4)||levels.Take(6).Count(x=>x>=0)<3||levels.Skip(6).Count(x=>x>=0)<3)return null;
    // Keep unheard/skipped bands neutral. At most 6 dB attenuation, never amplify.
    var measured=levels.Where(x=>x>=0).Order().ToArray();
    int upper=measured[(int)Math.Floor((measured.Length-1)*.85)];
    return new(){correction=levels.Select(x=>x<0?0:-Math.Clamp((upper-x)*2,0,6)).ToArray()};
 }
}
sealed class ListeningTest(string key,int volume) {
 readonly List<int> results=[];
 public string Key=>key;
 public int Volume=>volume;
 public int Index=>results.Count;
 public int Step {get;private set;}
 public bool Listened;
 public bool Done=>Index==12;
 public EarCurve? Result=>EarCurve.From(results);
 public void Answer(int action){
    if(action==3){
      if(Index>0){Step=Math.Max(0,results[^1]);results.RemoveAt(Index-1);}
    }else if(!Done){
      if(action!=2&&!Listened)return;
      if(action==1&&Step<4)Step++;
      else{results.Add(action==0?Step:-1);Step=0;}
    }
    Listened=false;
 }
}
sealed class ProbeTone(int rate,int index,int step):ISampleProvider {
 public WaveFormat WaveFormat{get;}=WaveFormat.CreateIeeeFloatWaveFormat(rate,2);
 int cursor;
 public int Read(float[] buffer,int offset,int count){
    int frames=Math.Min(count/2,(int)(rate*.85)-cursor);
    double gain=Math.Pow(10,(-56+6*Math.Clamp(step,0,4))/20d);
    for(int i=0;i<frames;i++,cursor++){
       double t=(double)cursor/rate;
       double env=Math.Clamp(Math.Min(t-.1,.80-t)/.065,0,1);
       float sample=(float)(gain*env*Math.Sin(Math.Tau*EarCurve.Hz[index%6]*t));
       buffer[offset+i*2]=index<6?sample:0;
       buffer[offset+i*2+1]=index>=6?sample:0;
    }
    return 2*frames;
 }
}
