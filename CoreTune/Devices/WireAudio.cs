using System.Buffers.Binary;
using System.Text.Json;
using System.Reflection;
namespace CoreTune;

// Normalized snapshot. A single cell is a headset, not an invented L/R pair.
sealed record Cells(int l=-1,int r=-1,int box=-1,bool cl=false,bool cr=false,bool cb=false,
    int wl=0,int wr=0,int mode=-1,int choices=0,bool single=false,string label="",string finish="",string product=""){
 public bool Present=>l>=0||r>=0||box>=0||choices>0;
}
static class WireAudio {
 public static readonly Dictionary<string,int[]> Layouts=JsonSerializer.Deserialize<Dictionary<string,int[]>>(
   Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreTune.Soundcore.json")!)!;
 public static int Percent(int x)=>x is >=0 and <=100?x:-1;
 public static Cells? Air(byte[] b,out string code){
    code="";
    if(b.Length!=27||b[0]!=7||b[1]!=25)return null;
    code="PID "+BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(3)).ToString("X4");
    int flags=b[5],charge=b[7]>>4;
    bool left=(flags&32)!=0,primaryLeft=left==((flags&64)==0);
    int l=Percent((left?b[6]>>4:b[6]&15)*10),r=Percent((left?b[6]&15:b[6]>>4)*10);
    int Wear(bool primary,int level)=>level<0?0:(flags&(primary?4:16))!=0?3:(flags&(primary?2:8))!=0?1:2;
    return new(l,r,Percent((b[7]&15)*10),(charge&(left?1:2))!=0,(charge&(left?2:1))!=0,
        (charge&4)!=0,Wear(primaryLeft,l),Wear(!primaryLeft,r),finish:b[2]==1?Artwork.AppleColor(b[9]):"",product:code);
 }
 public static byte Sum(ReadOnlySpan<byte> b){byte x=0;foreach(var n in b)x=unchecked((byte)(x+n));return x;}
 public static ushort Crc(ReadOnlySpan<byte> span){
    int crc=65535;
    foreach(byte n in span){crc^=n;for(int i=0;i<8;i++)crc=(crc&1)!=0?(crc>>1)^0xa001:crc>>1;}
    return (ushort)crc;
 }
 public static byte[] Nothing(int cmd,byte seq,byte[] payload,bool crc=true){
    byte[] b=[0x55,crc?(byte)0x60:(byte)0x40,1,(byte)cmd,(byte)(cmd>>8),(byte)payload.Length,(byte)(payload.Length>>8),seq,..payload];
    if(!crc)return b;
    ushort check=Crc(b);return [..b,(byte)check,(byte)(check>>8)];
 }
 public static byte[] NothingBody(byte[] b){
    if(b.Length<8||b[0]!=0x55||(b[1]&31)!=0||b[2]!=1)throw new FormatException();
    bool crc=(b[1]&32)!=0;
    int end=8+b[5]+256*b[6];
    if(b.Length!=end+(crc?2:0)||crc&&Crc(b)!=0)throw new FormatException();
    return b[8..end];
 }
 public static Cells NothingCells(byte[] a){
    if(a.Length==0||a.Length!=1+2*a[0])throw new FormatException();
    var c=new Cells();
    for(int i=1;i<a.Length;i+=2){
       int level=Percent(a[i+1]&127);bool charge=a[i+1]>=128;
       c=a[i] switch{2=>c with{l=level,cl=charge},3=>c with{r=level,cr=charge},4=>c with{box=level,cb=charge},
           6=>c with{l=level,cl=charge,single=true},_=>c};
    }
    return c;
 }
 public static int NothingNoise(byte[] b){
    if(b.Length%3==0)for(int i=0;i<b.Length;i+=3)if(b[i]==1&&b[i+2]==0)return b[i+1] switch{5=>0,7=>2,>=1 and <=4 or 6 or 8=>1,_=>-1};
    return -1;
 }
 public static byte[] Huawei(byte service,byte cmd,params byte[] tlv){
    var n=tlv.Length+3;
    byte[] data=[90,(byte)(n>>8),(byte)n,0,service,cmd,..tlv];
    int crc=0;
    foreach(var v in data){
       crc^=v<<8;
       for(int i=0;i<8;i++)crc=((crc<<1)^((crc&32768)!=0?0x1021:0))&65535;
    }
    return [..data,(byte)(crc>>8),(byte)crc];
 }
 public static Dictionary<int,byte[]> Tags(byte[] b){
    if(b.Length<8||!b.SequenceEqual(Huawei(b[4],b[5],b[6..^2])))throw new FormatException();
    Dictionary<int,byte[]> tags=[];
    for(int i=6;i<b.Length-2;){
       if(i+2>b.Length-2||i+2+b[i+1]>b.Length-2)throw new FormatException();
       int k=b[i++],len=b[i++];tags.Add(k,b[i..(i+len)]);i+=len;
    }
    return tags;
 }
 public static Cells HuaweiBattery(Dictionary<int,byte[]> tags){
    if(tags.TryGetValue(2,out var b)&&b.Length==3){
       bool C(int i)=>tags.TryGetValue(3,out var charge)&&charge.Length>i&&charge[i]==1;
       return new(Percent(b[0]),Percent(b[1]),Percent(b[2]),C(0),C(1),C(2));
    }
    return tags.TryGetValue(1,out var one)&&one.Length==1?new(l:Percent(one[0]),single:true):new();
 }
 public static Cells BoseCells(byte[] a){
    if(a.Length is >0 and <4)return new(l:Percent(a[0]),single:true);
    if(a.Length%4!=0)throw new FormatException();
    var c=new Cells();
    for(int i=0;i<a.Length;i+=4){
       int level=Percent(a[i]);
       c=a[i+3] switch{0=>c with{l=level,single=true},1=>c with{r=level},2=>c with{l=level},3=>c with{box=level},_=>c};
    }
    return c;
 }
 public static byte[] Soundcore(byte cmd,byte func,byte[] body){
    int len=10+body.Length;
    byte[] b=[8,238,0,0,0,cmd,func,(byte)len,(byte)(len>>8),..body];
    return [..b,Sum(b)];
 }
 public static Cells SoundcoreCells(string code,byte[] b,out byte[] modes){
    modes=[];
    var layout=Layouts[code];bool dual=layout[0]==1;
    int Level(int at,int max)=>at>=0&&at<b.Length&&max>0&&b[at]<=max?100*b[at]/max:-1;
    if(b.Length<(dual?6:2))throw new FormatException();
    var c=new Cells(Level(dual?2:0,layout[1]),dual?Level(3,layout[1]):-1,Level(layout[2],layout[3]),b[dual?4:1]==1,dual&&b[5]==1,single:!dual);
    var pos=layout[4];
    if(c.Present&&pos>=0&&pos+6<=b.Length&&b[pos]<=2){
       modes=b[pos..(pos+6)];
       c=c with{mode=(modes[0]+1)%3,choices=3};
    }
    return c;
 }
 public static byte[] Sony(byte type,byte seq,byte[] body){
    var a=new byte[6+body.Length];a[0]=type;a[1]=seq;
    BinaryPrimitives.WriteInt32BigEndian(a.AsSpan(2),body.Length);body.CopyTo(a,6);
    List<byte> message=[62];
    foreach(byte v in a.Append(Sum(a)))if(v is 60 or 61 or 62){message.Add(61);message.Add((byte)(v&239));}else message.Add(v);
    message.Add(60);return message.ToArray();
 }
 public static (byte type,byte seq,byte[] body) SonyBody(byte[] packet){
    if(packet.Length<9||packet[0]!=62||packet[^1]!=60)throw new FormatException();
    List<byte> bytes=[];
    for(int i=1;i<packet.Length-1;i++){
       var v=packet[i];
       if(v==61){if(++i>=packet.Length-1||packet[i] is <44 or >46)throw new FormatException();v=(byte)(packet[i]|16);}
       else if(v is 60 or 62)throw new FormatException();
       bytes.Add(v);
    }
    var a=bytes.ToArray();
    if(a.Length<7||a[1]>1||Sum(a.AsSpan(0,a.Length-1))!=a[^1]||BinaryPrimitives.ReadInt32BigEndian(a.AsSpan(2))!=a.Length-7)throw new FormatException();
    return (a[0],a[1],a[6..^1]);
 }
 public static int SonyMode(byte t,byte[] a){
    if(t==2&&a.Length==6&&a[0] is 0 or 1 or 17&&a[1] is 0 or 2&&a[2]<=2)return a[0]==0?0:a[2]>0?1:2;
    if(t is >=0x15 and <=0x19&&a.Length is >=5 and <=8&&a[0]<=1&&a[1]<=1&&a[2]<=1)return a[1]==0?0:1+a[2];
    return -1;
 }
 public static byte[] SonyChange(byte t,byte[] a,int mode){
    if(mode is <0 or >2||SonyMode(t,a)<0)throw new FormatException();
    var b=a.ToArray();
    if(t==2){b[0]=(byte)(mode==0?0:17);if(mode!=0)b[2]=(byte)(mode==2?0:b[1]==2?2:1);}
    else{b[0]=1;b[1]=(byte)(mode==0?0:1);if(mode!=0)b[2]=(byte)(mode-1);}
    return [0x68,t,..b];
 }
}
