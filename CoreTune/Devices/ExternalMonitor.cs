using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using System.Buffers.Binary;
namespace CoreTune;

// Short-lived transactions. Resolve the actual connected device every time, including on a mode change.
// External aliases and manual model assignments are deliberately excluded from this table.
static class ExternalMonitor {
 static readonly Lazy<Library> firmware=new(()=>new Library(onlyModels:true));
 static readonly Guid Spp=new("00001101-0000-1000-8000-00805f9b34fb");
 public static ModelItem? Adapter(string name){
    var v=firmware.Value.Identify(name);
    return v?.brand switch{
       "Huawei" when v.name.StartsWith("FreeBuds ",StringComparison.Ordinal)=>v,
       "JBL" when Harman.Models.ContainsKey(v.name)=>v,
       "Sony"=>v,"Bose" or "Nothing" or "CMF" when v.code.Length==4&&v.code.All(char.IsAsciiHexDigit)=>v,
       "Soundcore" when WireAudio.Layouts.ContainsKey(v.code)=>v,_=>null};
 }
 public static async Task<Cells> Bas(string name,CancellationToken ct){
    var devices=await DeviceInformation.FindAllAsync(BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)).AsTask(ct);
    var info=devices.Single(d=>d.Pairing.IsPaired&&Library.Key(d.Name)==Library.Key(name));
    using var dev=await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(ct);
    if(dev==null||dev.ConnectionStatus!=BluetoothConnectionStatus.Connected)throw new IOException();
    var services=await dev.GetGattServicesForUuidAsync(GattServiceUuids.Battery).AsTask(ct);
    using var service=services.Services.Single();
    var levels=await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel).AsTask(ct);
    var value=await levels.Characteristics.Single().ReadValueAsync(BluetoothCacheMode.Uncached).AsTask(ct);
    if(value.Status!=GattCommunicationStatus.Success||value.Value.Length!=1)throw new IOException();
    using var reader=DataReader.FromBuffer(value.Value);
    return new(l:WireAudio.Percent(reader.ReadByte()),single:true,label:"Bluetooth LE");
 }
 public static async Task<Cells> Query(string name,int desired,CancellationToken ct){
    var model=Adapter(name)??throw new InvalidOperationException();
    var devices=await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)).AsTask(ct);
    var info=devices.Single(d=>Library.Key(d.Name)==Library.Key(name)&&d.Pairing.IsPaired);
    using var dev=await BluetoothDevice.FromIdAsync(info.Id).AsTask(ct);
    if(dev==null||dev.ConnectionStatus!=BluetoothConnectionStatus.Connected)throw new IOException();
    if(model.brand=="JBL")return await Harman.Query(dev.BluetoothAddress,model,desired,ct);
    Guid[] ports=model.brand switch{
       "Sony"=>[new("956c7b26-d49a-4ba8-b03f-b17d393cb6e2"),new("96cc203e-5068-46ad-b32d-e316f5e069ba")],
       "Nothing" or "CMF"=>[new("aeac4a03-dff5-498f-843a-34487cf133eb")],
       "Huawei"=>[Spp],
       "Bose"=>[Spp,new("00000000-deca-fade-deca-deafdecacaff")],
       "Soundcore"=>[new("0cf12d31-fac3-4553-bd80-d6832e7b"+model.code[1..]),Spp],_=>[]};
    foreach(var port in ports){
       var result=await dev.GetRfcommServicesForIdAsync(RfcommServiceId.FromUuid(port),BluetoothCacheMode.Cached).AsTask(ct);
       if(result.Services.Count!=1)continue;
       using var service=result.Services[0];
       using var s=new StreamSocket();
       await s.ConnectAsync(service.ConnectionHostName,service.ConnectionServiceName).AsTask(ct);
       using var reader=new DataReader(s.InputStream){InputStreamOptions=InputStreamOptions.Partial};
       using var writer=new DataWriter(s.OutputStream);
       var wire=new Link(reader,writer,ct);
       var cells=model.brand switch{
          "Sony"=>await wire.Sony(desired),
          "Huawei"=>await wire.Huawei(model.name,desired),
          "Bose"=>await wire.Bose(model.code,desired),
          "Nothing" or "CMF"=>await wire.Nothing(model.code,desired),
          "Soundcore"=>await wire.Soundcore(model.code,desired),
          _=>throw new IOException()};
       return cells with{label=model.Title};
    }
    throw new IOException();
 }
 sealed class Link(DataReader reader,DataWriter writer,CancellationToken ct){
    byte seq;
    async Task Send(byte[] packet){
       ct.ThrowIfCancellationRequested();writer.WriteBytes(packet);
       if(await writer.StoreAsync().AsTask(ct)!=packet.Length)throw new IOException();
    }
    async Task<byte[]> Take(int len){
       if(len is <0 or >8192)throw new FormatException();
       byte[] result=new byte[len];int i=0;
       while(i<len){
          ct.ThrowIfCancellationRequested();
          if(reader.UnconsumedBufferLength==0&&await reader.LoadAsync(512).AsTask(ct)==0)throw new EndOfStreamException();
          while(reader.UnconsumedBufferLength>0&&i<len)result[i++]=reader.ReadByte();
       }
       return result;
    }
    public async Task<Cells> Nothing(string code,int mode){
       async Task<byte[]> Request(int cmd,params byte[] payload){
          await Send(WireAudio.Nothing(cmd,seq++,payload,code!="B181"));
          for(int i=0;i<24;i++){
             var h=await Take(8);if(h[0]!=85)throw new FormatException();
             var tail=await Take(h[5]+256*h[6]+((h[1]&32)!=0?2:0));
             if((h[3]+256*h[4])==(cmd&32767))return WireAudio.NothingBody([..h,..tail]);
          }
          throw new IOException();
       }
       await Request(0xc001);
       var id=await Request(0xc01c);
       if(id.Length<2||BinaryPrimitives.ReadUInt16LittleEndian(id).ToString("X4")!=code)throw new FormatException();
       var c=WireAudio.NothingCells(await Request(0xc007));
       int noise;
       try{noise=WireAudio.NothingNoise(await Request(0xc01e,3));}catch when(mode<0&&c.Present){return c;}
       if(noise<0)return c;
       if(mode is >=0 and <=2&&mode!=noise&&code!="B181"){
          await Request(0xf00f,1,(byte)(mode==0?5:mode==1?1:7),0);
          noise=WireAudio.NothingNoise(await Request(0xc01e,3));
       }
       return c with{mode=noise,choices=noise<0||code=="B181"?0:3};
    }
    public async Task<Cells> Huawei(string name,int mode){
       async Task<Dictionary<int,byte[]>> Read(byte service,byte cmd,params byte[] tlv){
          await Send(WireAudio.Huawei(service,cmd,tlv));
          for(int i=0;i<24;i++){
             var h=await Take(3);int n=h[1]*256+h[2];
             if(h[0]!=90||n is <3 or >4096)throw new FormatException();
             byte[] body=await Take(n+2);
             if(body[1]==service&&body[2]==cmd)return WireAudio.Tags([..h,..body]);
          }
          throw new IOException();
       }
       var c=WireAudio.HuaweiBattery(await Read(1,8,1,0,2,0,3,0));
       if(!c.Present||name is not ("FreeBuds Pro" or "FreeBuds Pro 2" or "FreeBuds Pro 3" or "FreeBuds 5i" or "FreeBuds 6i"))return c;
       async Task<int> Noise(){
          var t=await Read(43,42,1,0,2,0);
          return t.TryGetValue(1,out var a)&&a.Length==2&&a[1]<=2?a[1]:-1;
       }
       int actual;
       try{actual=await Noise();}catch when(mode<0){return c;}
       if(mode is >=0 and <=2&&actual>=0&&mode!=actual){
          await Send(WireAudio.Huawei(43,4,1,2,(byte)mode,255));
          await Task.Delay(250,ct);actual=await Noise();
       }
       return actual<0?c:c with{mode=actual,choices=3};
    }
    public async Task<Cells> Bose(string code,int mode){
       async Task<byte[]> Request(byte block,byte fn,params byte[] payload){
          await Send([block,fn,(byte)(payload.Length==0?1:2),(byte)payload.Length,..payload]);
          for(int i=0;i<32;i++){
             var h=await Take(4);var body=await Take(h[3]);
             if(h[0]!=block||h[1]!=fn)continue;
             if(h[2]==4)return [];
             if(h[2]==3)return body;
          }
          throw new IOException();
       }
       if((await Request(0,1)).Length==0)throw new FormatException();
       byte[] id=await Request(0,3);
       if(id.Length<2||Convert.ToHexString(id,0,2)!=code)throw new FormatException();
       var c=WireAudio.BoseCells(await Request(2,2));
       if(code is not ("400C" or "4020"))return c;
       var a=await Request(1,6);
       if(a.Length==1&&a[0]<=3&&mode is 0 or 1){
          await Request(1,6,(byte)mode);a=await Request(1,6);
       }
       return a.Length==1&&a[0]<=3?c with{mode=a[0]==0?0:1,choices=2}:c;
    }
    public async Task<Cells> Soundcore(string code,int mode){
       async Task<byte[]> Request(byte cmd,byte func,byte[] payload){
          await Send(WireAudio.Soundcore(cmd,func,payload));
          for(int i=0;i<32;i++){
             var h=await Take(9);
             if(!h.Take(5).SequenceEqual(new byte[]{9,255,0,0,1}))throw new FormatException();
             var tail=await Take(h[7]+256*h[8]-9);
             if(tail.Length==0||(byte)(WireAudio.Sum(h)+WireAudio.Sum(tail.AsSpan(0,tail.Length-1)))!=tail[^1])throw new FormatException();
             if(h[5]==cmd&&h[6]==func)return tail[..^1];
          }
          throw new IOException();
       }
       var c=WireAudio.SoundcoreCells(code,await Request(1,1,[]),out var block);
       if(c.choices==3&&mode is >=0 and <=2&&mode!=c.mode){
          block[0]=(byte)((mode+2)%3);
          await Request(6,129,block);
          c=WireAudio.SoundcoreCells(code,await Request(1,1,[]),out _);
       }
       return c;
    }
    public async Task<Cells> Sony(int mode){
       int last=-1;
       async Task<byte[]> Request(byte[] payload,bool ackOnly=false){
          await Send(WireAudio.Sony(12,seq,payload));
          bool ack=false;byte[]? answer=null;
          for(int i=0;i<40;i++){
             List<byte> packet=[];
             do{if(packet.Count>8192)throw new FormatException();packet.Add((await Take(1))[0]);}while(packet[^1]!=60);
             var (type,n,a)=WireAudio.SonyBody(packet.ToArray());
             if(type==1&&a.Length==0&&n!=seq){seq=n;ack=true;}
             if(type is 12 or 14){
                await Send(WireAudio.Sony(1,(byte)(1-n),[]));
                if(n==last)continue;last=n;
                if(type==12&&a.Length>=2&&a[0]==payload[0]+1&&a[1]==payload[1])answer=a[2..];
             }
             if(ack&&(ackOnly||answer!=null))return answer??[];
          }
          throw new IOException();
       }
       var hello=await Request([0,0]);
       if(hello.Length is not (2 or 6))throw new FormatException();
       bool v2=hello.Length==6;
       byte[] a=await Request([6,0]);
       int stride=v2?2:1;
       if(a.Length<1||a.Length!=1+a[0]*stride)throw new FormatException();
       var support=a.Skip(1).Where((_,i)=>i%stride==0).ToHashSet();
       var c=new Cells();
       (byte func,byte t)[] requests=v2?[(0x20,0),(0x21,1),(0x22,2),(0x28,8),(0x29,9),(0x2a,10)]:[(0x11,0),(0x15,1),(0x18,2)];
       foreach(var (func,t) in requests.Where(r=>support.Contains(r.func))){
          var b=await Request([(byte)(v2?34:16),t]);
          if(b.Length<2)continue;
          int level=WireAudio.Percent(b[0]);
          c=(t%8) switch{
             0=>c with{l=level,cl=b[1]==1,single=true},
             1 when b.Length>=4=>c with{l=level==0?-1:level,cl=b[1]==1,r=b[2]==0?-1:WireAudio.Percent(b[2]),cr=b[3]==1,single=false},
             2=>c with{box=level,cb=b[1]==1},_=>c};
       }
       (byte func,byte type)[] feature=v2?[(0x68,21),(0x6a,22),(0x6b,23),(0x6c,24),(0x6d,25)]:[(0x62,2)];
       var noise=feature.FirstOrDefault(x=>support.Contains(x.func)).type;
       if(noise==0)return c;
       var settings=await Request([102,noise]);
       int actual=WireAudio.SonyMode(noise,settings);
       if(actual>=0&&mode is >=0 and <=2&&mode!=actual){
          await Request(WireAudio.SonyChange(noise,settings,mode),true);
          actual=WireAudio.SonyMode(noise,await Request([102,noise]));
       }
       return actual<0?c:c with{mode=actual,choices=3};
    }
 }
}
