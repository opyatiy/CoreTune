using System.Reflection;
using System.Globalization;
using System.Text;
using NAudio.Wave;
namespace CoreTune;

sealed class Scene {
 public string name="";
 public int[] gains=new int[10];
 public int space,volume=-1,noise=-1,native=-1;
 public bool enabled=true;
 public bool Valid()=>gains?.Length==10&&gains.All(g=>g is >=-12 and <=12)&&space is >=0 and <=3&&noise is >=-1 and <=2&&volume is >=-1 and <=100&&native is >=-1 and <=5;
}
sealed class StudioPrefs {
 public int space,theme,opacity=100,size=100,layout=1,hang=8;
 public bool history=true,mono=false,visual=true,autoMix=false;
 public bool guardian=true,meetings=false;
 public int gap=6;
 public string meetingScene="podcast";
 public string[] calls=MeetingSwitch.Allowed.ToArray();
 public Dictionary<string,EarCurve> ears=new();
 public Scene? alternate;
 public Dictionary<string,Scene> scenes=new(){
    ["focus"]=new(){name="Фокус",noise=1,gains=[-2,-1,0,1,1,1,0,-1,-1,-2]},
    ["movie"]=new(){name="Кино",space=2,gains=[3,3,1,0,-1,1,2,1,1,0]},
    ["game"]=new(){name="Игра",space=3,gains=[-2,-1,0,0,1,2,3,2,1,0]},
    ["podcast"]=new(){name="Речь",gains=[-4,-3,-1,0,1,2,3,1,0,-2]},
    ["music"]=new(){name="Музыка",space=1,gains=[2,2,1,0,-1,0,1,1,2,1]}
 };
 public Dictionary<string,string> rules=new();
 public void Validate(){
   size=Math.Clamp(size,75,130);opacity=Math.Clamp(opacity,45,100);layout=Math.Clamp(layout,0,2);
   theme=Math.Clamp(theme,0,4);space=Math.Clamp(space,0,3);hang=Math.Clamp(hang,3,30);
   gap=Math.Clamp(gap,3,20);ears??=new();calls??=[];
   foreach(var key in ears.Keys.ToArray())if(ears[key]?.Valid!=true)ears.Remove(key);
   if(alternate?.Valid()!=true)alternate=null;
   rules??=new();scenes??=new();
   foreach(string id in scenes.Keys.ToArray())if(scenes[id]?.Valid()!=true)scenes.Remove(id);
 }
}

// Diffuse field KEMAR impulses. Bill Gardner & Keith Martin, MIT Media Laboratory (1994).
// The measured source is to the right. Mirror its near/far paths for the left source.
static class Spatial {
 public static string Filters(string path,int stage,int rate){
   if(stage is <1 or >3||rate is <16000 or >192000)return "";
   int angle=new[]{0,30,55,75}[stage];
   string stem=$"CT3-{angle}-{rate}";
   var near=stem+"-near.wav";var far=stem+"-far.wav";
   if(!File.Exists(Path.Combine(path,near))||!File.Exists(Path.Combine(path,far))){
      using var raw=Assembly.GetExecutingAssembly().GetManifestResourceStream($"CoreTune.Kemar{angle}.wav")!;
      var data=new byte[556];raw.ReadExactly(data);
      double[] direct=new double[128],cross=new double[128];
      for(int i=0;i<128;i++){cross[i]=BitConverter.ToInt16(data,44+4*i)/32768d;direct[i]=BitConverter.ToInt16(data,46+4*i)/32768d;}
      int peak=Array.FindIndex(direct,x=>Math.Abs(x)==direct.Max(y=>Math.Abs(y)));
      double norm=0;
      for(int k=0;k<=512;k++){
         double a=0,b=0,c=0,d=0;
         for(int n=0;n<128;n++){
            double co=Math.Cos(k*n*Math.PI/512),si=Math.Sin(k*n*Math.PI/512);
            a+=direct[n]*co;b+=direct[n]*si;c+=cross[n]*co;d+=cross[n]*si;
         }
         norm=Math.Max(norm,Math.Sqrt(a*a+b*b)+Math.Sqrt(c*c+d*d));
      }
      for(int i=0;i<128;i++){direct[i]*=.68/norm;cross[i]*=.68/norm;}
      direct[peak]+=.30*Math.Sign(direct[peak]);
      Write(Path.Combine(path,near),direct,rate);Write(Path.Combine(path,far),cross,rate);
   }
   return $"Copy: CTX=L CTY=R\r\nChannel: L R\r\nConvolution: {near}\r\nChannel: CTX CTY\r\nConvolution: {far}\r\nCopy: L=L+CTY R=R+CTX\r\nChannel: all\r\n";
 }
 static void Write(string file,double[] ir,int rate){
   var tmp=file+".tmp";
   using(var output=new WaveFileWriter(tmp,WaveFormat.CreateIeeeFloatWaveFormat(rate,1))){
      double scale=rate/44100.0;
      for(int n=0;n<Math.Ceiling(ir.Length*scale);n++){
         double at=n/scale,y=0;
         for(int k=Math.Max(0,(int)at-16);k<=Math.Min(127,(int)at+16);k++){
            double d=at-k;if(Math.Abs(d)>16)continue;
            double x=Math.PI*d*Math.Min(scale,1);
            y+=ir[k]*(Math.Abs(x)<1e-10?1:Math.Sin(x)/x)*(.5+.5*Math.Cos(Math.PI*d/16));
         }
         output.WriteSample((float)(y/Math.Max(1,scale)));
      }
   }
   File.Move(tmp,file,true);
 }
}
