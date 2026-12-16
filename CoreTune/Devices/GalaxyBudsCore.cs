using System.Buffers.Binary;
using System.Text;
namespace CoreTune;

sealed class BudState {
 internal IHeadsetDriver Driver=Drivers.Core;
 public bool primary=>Driver==Drivers.Core;
 public bool remoteNoise=false;
 public bool noiseSupported=>remoteNoise||Driver.Features.HasFlag(Capability.Noise);
 public string deviceModel=>Driver.Model;
 public int left=-1, right=-1, box=-1, noise, eq, ambient, balance=16, holdL, holdR;
 public bool[] flags = new bool[7];
 public bool one;
 public int wearL,wearR,cycleL,cycleR,color;
 public bool chargeL,chargeR,chargeCase,seamless,sideTone,callPath,testing;
 public string fit="",version="",versionR="",identity="";
 public void Variant(byte[] p,int offset){
    int a=BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(offset)),b=BinaryPrimitives.ReadUInt16LittleEndian(p.AsSpan(offset+2));
    color=a!=0&&b!=0&&a!=b?0:a!=0?a:b;
 }
 public void FitResult(byte l,byte r){
   static string Mark(int i)=>i switch{0=>"поправь посадку",1=>"хорошо",_=>"нет результата"};
   fit="Левый — "+Mark(l)+" · Правый — "+Mark(r);testing=false;
 }
 public static byte[] Cycle(int val)=>[(byte)((val>>2)&1),(byte)((val>>1)&1),(byte)(val&1)];
 public bool LiveCase=>online && box is >=0 and <=100 && (Driver==Drivers.Generic||wearL==3||wearR==3);
 public bool BothWorn=>wearL==1&&wearR==1;
 public string status = "Ищу наушники…";
 public bool online;
 public void Battery(byte[] p,int offset){
   left=p[offset];right=p[offset+1];box=p[offset+5];
   wearL=p[offset+4]>>4;wearR=p[offset+4]&15;
   int b=!primary?0:offset==1 ? (p.Length>7?p[7]:0) : (p.Length>43?p[43]:0);
   chargeL=(b&16)!=0;chargeR=(b&4)!=0;chargeCase=(b&1)!=0;
 }
 public bool Parse(byte id, byte[] p){
    if(id==97&&Driver is GalaxyFamily family){
       if(!family.Confirms(p))return false;
       family.Decode(this,p);return true;
    }
    if(id==97 && Driver.Confirms(p)){
       Battery(p,2); eq=p[9]; byte mask=p[10];
       flags=Array.ConvertAll(new[]{128,8,4,2,1,16,32},v=>(mask & v)!=0);
       holdL=p[11]>>4; holdR=p[11]&15; noise=p[12]; ambient=p[23]; balance=p[25]; one=p[28]==1;
       Variant(p,14);
       cycleL=(p[21]>>4)&7;cycleR=p[21]&7;seamless=p[19]==0;
       if(p.Length>34){sideTone=p[33]==1;callPath=p[34]==0;}
       status="Подключены"; online=true; return true;
    }
    if(!online) return false;
    if(id==96 && p.Length>=7){Battery(p,1);return true;}
    if(!primary){
       if(id==119&&noiseSupported&&p.Length>0){noise=p[0];return true;}
       if(id!=66||p.Length!=2||!Drivers.Allows(Driver,p[0],p[1..]))return false;
       if(p[0]==134)eq=p[1];else noise=p[1];return true;
    }
    if(id==104 && p.Length>=42){
       static string Version(byte[] data,int at){
          var text=Encoding.ASCII.GetString(data,at,20).TrimEnd('\0',' ');
          return text.StartsWith("R410")&&text.All(char.IsAsciiLetterOrDigit)?text:"";
       }
       version=Version(p,2);versionR=Version(p,22);return true;
    }
    if(id==158 && p.Length>=2){FitResult(p[0],p[1]);return true;}
    if(id==119 && p.Length>0){noise=p[0];return true;}
    if(id==66 && p.Length>=2){
       switch(p[0]){
         case 120:noise=p[1];break;
         case 134:eq=p[1];break;
         case 132:ambient=p[1];break;
         case 143:balance=p[1];break;
         case 111:one=p[1]!=0;break;
         case 175:seamless=p[1]==0;break;
         case 139:sideTone=p[1]==1;break;
         case 110:callPath=p[1]==0;break;
         case 121 when p.Length>=7:
           cycleL=4*p[1]+2*p[2]+p[3];cycleR=4*p[4]+2*p[5]+p[6];break;
         case 144 when p.Length>=8: flags=Array.ConvertAll(p[1..8],x=>x==1);break;
         case 146 when p.Length>=3: holdL=p[1];holdR=p[2];break;
         default:return false;
       }
       return true;
    }
    return false;
 }
}
