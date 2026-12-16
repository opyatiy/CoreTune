using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
namespace CoreTune;

// Interoperability with the optional WPods v0.4.5 service. See SOURCES.md.
// The UI never supplies an address, pipe name, raw packet or product ID.
sealed class AirPods {
 static readonly ModelItem[] models=Library.Bundled().Where(m=>m.brand=="Apple").ToArray();
 public ModelItem? Model {get;private set;}
 public Dictionary<int,int> Controls {get;}=new();
 Cells battery=new(label:"AirPods · WPods");
 bool? leftPrimary;
 bool assigned;
 int first,second;
 bool Adaptive=>Model?.code is "PID 2014" or "PID 2024" or "PID 2027" or "PID 201B" or "PID 202D" or "PID 2030" or "PID 2036"
     ||Controls.ContainsKey(46)||Controls.GetValueOrDefault(13)==4||(Controls.GetValueOrDefault(26)&8)!=0;
 bool HasAnc=>Model?.code is not ("PID 2002" or "PID 200F" or "PID 2013" or "PID 2019")&&Controls.ContainsKey(13);
 public Cells State {
   get{
      bool single=battery.single||Model?.name.StartsWith("AirPods Max")==true;
      return battery with{
         single=single,
         wl=single?first:leftPrimary==true?first:leftPrimary==false?second:0,
         wr=single?first:leftPrimary==true?second:leftPrimary==false?first:0,
         mode=HasAnc?Controls[13]-1:-1,choices=HasAnc?Adaptive?4:3:0
      };
   }
 }
 static int Wear(byte b,int old)=>b switch{0=>1,1=>2,2=>3,4=>old,_=>0};
 static bool Valid(int id,int value)=>id switch{
    1 or 23 or 24 or 35=>value is >=0 and <=2,
    10 or 27 or 28 or 32 or 37 or 38 or 40 or 49 or 52 or 53=>value is 1 or 2,
    13=>value is >=1 and <=4,
    26=>value is >0 and <16&&(value&(value-1))!=0,
    31 or 46 or 64=>value is >=0 and <=100,
    _=>false
 };
 // Interpret only recognized reports, never mirror unvalidated incoming packets.
 public bool Read(ReadOnlySpan<byte> p){
    if(p.Length<7||BinaryPrimitives.ReadUInt32LittleEndian(p)!=0x40004||p[5]!=0)return false;
    switch(p[4]){
      case 4:
        if(p[6] is <1 or >4||p.Length<7+5*p[6])return false;
        var next=battery;
        bool? primary=null;
        for(int i=7;i<7+p[6]*5;i+=5){
           int part=p[i],level=p[i+3]==4?-1:WireAudio.Percent(p[i+2]);
           bool charging=level>=0&&p[i+3] is 1 or 5;
           if(part is 2 or 4)primary??=part==4;
           next=part switch{
              1=>next with{l=level,cl=charging,single=true},
              2=>next with{r=level,cr=charging},
              4=>next with{l=level,cl=charging},
              8=>next with{box=level,cb=charging},
              _=>next
           };
        }
        battery=next;if(!assigned&&primary!=null)Primary(primary.Value);
        return true;
      case 6 when p.Length>=8:
        first=Wear(p[6],first);second=Wear(p[7],second);return true;
      case 8 when p[6] is 1 or 2:
        Primary(p[6]==1);assigned=true;return true;
      case 9 when p.Length>=8&&Valid(p[6],p[7]):
        Controls[p[6]]=p[7];return true;
      case 29 when p.Length>11:
        // Skip the personal name and ignore serial numbers and any trailing fields.
        int n=p[11..].IndexOf((byte)0);
        if(n<0||p.Length<17+n||p.Length>17+n&&p[17+n]!=0)return false;
        string model=Encoding.ASCII.GetString(p.Slice(12+n,5));
        string code=model switch{"A2096"=>"PID 200A","A3184"=>"PID 201F",_=>""};
        Model=models.FirstOrDefault(m=>m.alias.Contains(model)||code!=""&&m.code==code);
        return Model!=null;
      default:return false;
    }
 }
 void Primary(bool left){
    if(leftPrimary!=null&&leftPrimary!=left)(first,second)=(second,first);
    leftPrimary=left;
 }
 public byte[]? Command(int id,int value){
    if(!Controls.ContainsKey(id)||!Valid(id,value))return null;
    if(id==13&&(!HasAnc||value==4&&!Adaptive||value==1&&Controls.GetValueOrDefault(52)==2))return null;
    if(id==26&&(!HasAnc||!Adaptive&&(value&8)!=0||Controls.GetValueOrDefault(52)==2&&(value&1)!=0))return null;
    if(id==46&&!Adaptive)return null;
    return [4,0,4,0,9,0,(byte)id,(byte)value,(byte)(id==31?80:0),0,0];
 }
}

sealed class AppleLink:IDisposable {
 [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
 static extern SafePipeHandle CreateFile(string path,uint access,uint share,nint security,int creation,uint flags,nint template);
 [DllImport("kernel32.dll")]static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint id);
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern nint OpenSCManager(string? machine,string? database,int rights);
 [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern nint OpenService(nint manager,string name,int rights);
 [DllImport("advapi32.dll")]static extern bool QueryServiceStatusEx(nint service,int level,[Out] uint[] data,int length,out int needed);
 [DllImport("advapi32.dll")]static extern bool CloseServiceHandle(nint service);
 static uint ServicePid(){
    var manager=OpenSCManager(null,null,1);
    if(manager==0)return 0;
    try{
       var service=OpenService(manager,"WPodsService",4);
       if(service==0)return 0;
       try{
          uint[] state=new uint[9];
          return QueryServiceStatusEx(service,0,state,36,out _)&&state[1]==4?state[7]:0;
       }finally{CloseServiceHandle(service);}
    }finally{CloseServiceHandle(manager);}
 }
 public static bool Running=>ServicePid()!=0;
 readonly NamedPipeClientStream pipe;
 public AirPods Pods {get;}=new();
 internal AppleLink(NamedPipeClientStream stream)=>pipe=stream;
 public void Dispose()=>pipe.Dispose();
 public static AppleLink Open(){
    if(!Running)throw new IOException("Служба WPods не запущена. Без неё доступны EQ Windows и Bluetooth LE.");
    // Request just data, attributes and synchronization. Generic write would
    // request permission to create pipe instances. Identification-only SQOS.
    var file=CreateFile(@"\\.\pipe\WPods.Aap",0x100183,0,0,3,0x40110000,0);
    try{
       if(file.IsInvalid)throw new IOException("Канал WPods недоступен. Проверь службу и закрой WPods в трее.");
       if(!GetNamedPipeServerProcessId(file,out uint pid)||pid==0||pid!=ServicePid())
          throw new IOException("Не удалось подтвердить службу WPods.");
       return new(new NamedPipeClientStream(PipeDirection.InOut,true,true,file));
    }catch{file.Dispose();throw;}
 }
 async Task<byte[]> Receive(CancellationToken ct){
    byte[] data=new byte[1692];
    int n=await pipe.ReadAsync(data,ct);
    if(n==0||!pipe.IsMessageComplete)throw new EndOfStreamException();
    return data[..n];
 }
 async Task<byte[]> Packet(CancellationToken ct){
    for(;;){
       var data=await Receive(ct);
       if(data[0]==1)throw new EndOfStreamException();
       if(data[0]==0&&data.Length>1)return data[1..];
    }
 }
 public async Task Start(ulong address,CancellationToken ct){
    if(address==0||address>0xffffffffffffUL)throw new ArgumentOutOfRangeException();
    pipe.ReadMode=PipeTransmissionMode.Message;
    byte[] hello=new byte[10];hello[0]=65;hello[1]=80;
    BinaryPrimitives.WriteUInt64LittleEndian(hello.AsSpan(2),address);
    await pipe.WriteAsync(hello,ct);
    var reply=await Receive(ct);
    if(reply.Length!=5||reply[0]!=2)throw new InvalidDataException();
    int code=BinaryPrimitives.ReadInt32LittleEndian(reply.AsSpan(1));
    if(code!=0)throw new IOException(code switch{
       170=>"Канал занят. Закрой приложение WPods в трее, оставь его службу и повтори.",
       1167=>"Сначала подключи AirPods к Bluetooth этого ПК.",
       _=>"Наушники не ответили службе WPods. Проверь подключение."
    });
    await pipe.WriteAsync(new byte[]{0,0,4,0,1,0,2,0,0,0,0,0,0,0,0,0},ct);
    var first=await Packet(ct);
    Pods.Read(first);
    await Task.Delay(100,ct);
    await pipe.WriteAsync(new byte[]{4,0,4,0,77,0,255,0,0,0,0,0,0,0},ct);
    await pipe.WriteAsync(new byte[]{4,0,4,0,15,0,255,255,255,255},ct);
 }
 public async Task ReadReport(CancellationToken ct){
    while(!Pods.Read(await Packet(ct))){}
 }
 TaskCompletionSource<bool>? pending;
 int requested,desired;
 public void Confirm(){
    if(Pods.Controls.TryGetValue(requested,out int v)&&v==desired)pending?.TrySetResult(true);
 }
 public async Task<bool> Send(int id,int value,CancellationToken ct){
    var frame=Pods.Command(id,value);
    if(frame==null||pending!=null)return false;
    if(Pods.Controls[id]==value)return true;
    requested=id;desired=value;
    pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
    try{
       using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
       limit.CancelAfter(3500);
       await pipe.WriteAsync(frame,limit.Token);
       return await pending.Task.WaitAsync(limit.Token);
    }catch(OperationCanceledException){return false;}
    finally{pending=null;}
 }
}
