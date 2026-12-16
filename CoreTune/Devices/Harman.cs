using System.Reflection;
using System.Text.Json;
using System.Threading.Channels;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;
namespace CoreTune;

// Only the BLE Direct/Feature family. No protocol 4, RACE or serial fallback.
static class Harman {
 public static readonly Dictionary<string,int[]> Models=JsonSerializer.Deserialize<Dictionary<string,int[]>>(
   Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreTune.Jbl.json")!)!;
 static Guid Uuid(int n)=>new("65786365-6c70-6f69-6e74-2e636f6d000"+n);
 public static Cells Battery(byte[] b,bool single){
    if(b.Length<7||b[0]!=1)throw new FormatException();
    return single?new(l:WireAudio.Percent(b[4]),cl:b[2]==1,single:true):
       new(WireAudio.Percent(b[3]),WireAudio.Percent(b[4]),WireAudio.Percent(b[6]),b[1]==1,b[2]==1,b[5]==1);
 }
 public static int Mode(byte[] b){
    if(b.Length!=7||b[0] is not (16 or 18)||b[1]!=1||b[3]!=2||b[5]!=3||b[2]>1||b[4]>1||b[6]!=0||b[2]+b[4]>1)return -1;
    return b[2]+2*b[4];
 }
 public static byte[] Change(int mode)=>mode switch{
    0=>[170,145,1,19],1=>[170,145,7,16,1,1,2,0,3,0],2=>[170,145,7,16,1,0,2,1,3,0],_=>throw new ArgumentException()};
 public static async Task<Cells> Query(ulong classicAddress,ModelItem m,int mode,CancellationToken ct){
    var layout=Models[m.name];
    using var device=await BluetoothLEDevice.FromBluetoothAddressAsync(classicAddress).AsTask(ct);
    if(device==null||device.BluetoothAddress!=classicAddress)throw new IOException();
    var services=await device.GetGattServicesForUuidAsync(Uuid(0)).AsTask(ct);
    using var service=services.Services.Single();
    var notify=(await service.GetCharacteristicsForUuidAsync(Uuid(1)).AsTask(ct)).Characteristics.Single();
    var control=(await service.GetCharacteristicsForUuidAsync(Uuid(2)).AsTask(ct)).Characteristics.Single();
    var queue=Channel.CreateBounded<byte[]>(24);
    void Event(GattCharacteristic _,GattValueChangedEventArgs e){
       try{
          if(e.CharacteristicValue.Length is <3 or >258)return;
          using var reader=DataReader.FromBuffer(e.CharacteristicValue);
          byte[] a=new byte[reader.UnconsumedBufferLength];reader.ReadBytes(a);
          if(a[0]==170&&a[2]==a.Length-3)queue.Writer.TryWrite(a);
       }catch{}
    }
    async Task Send(byte[] packet){
       using var writer=new DataWriter();writer.WriteBytes(packet);
       if(await control.WriteValueAsync(writer.DetachBuffer(),GattWriteOption.WriteWithResponse).AsTask(ct)!=GattCommunicationStatus.Success)throw new IOException();
    }
    async Task<byte[]> Get(byte[] packet,byte response){
       while(queue.Reader.TryRead(out _))ct.ThrowIfCancellationRequested();
       await Send(packet);
       for(int i=0;i<24;i++){
          var data=await queue.Reader.ReadAsync(ct);
          if(data[1]==response)return data[3..];
       }
       throw new IOException();
    }
    notify.ValueChanged+=Event;
    try{
       if(await notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify).AsTask(ct)!=GattCommunicationStatus.Success)throw new IOException();
       var hello=await Get([170,17,0],18);
       if(hello.Length<20||!layout.Skip(2).Contains(hello[16]+256*hello[17]))throw new FormatException();
       var cells=Battery(await Get([170,37,1,0],37),layout[0]==1) with{label=m.name};
       if(layout[1]==0)return cells;
       int actual=Mode(await Get([170,145,1,17],145));
       if(actual>=0&&mode>=0&&mode!=actual){
          await Send(Change(mode));await Task.Delay(320,ct);
          actual=Mode(await Get([170,145,1,17],145));
       }
       return actual<0?cells:cells with{choices=3,mode=actual};
    }finally{
       notify.ValueChanged-=Event;
       try{
          using var grace=new CancellationTokenSource(650);
          await notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None).AsTask(grace.Token);
       }catch{}
    }
 }
}
