using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CoreTune;

sealed class Frames {
 readonly List<byte> queue=new();
 static ushort Crc(ReadOnlySpan<byte> b){
    int crc=0;
    foreach(byte d in b){crc^=d<<8;for(int bit=0;bit<8;bit++) crc=((crc<<1)^((crc&32768)!=0?0x1021:0))&65535;}
    return (ushort)crc;
 }
 public static byte[] Pack(byte id,byte[] payload,bool reply=false){
    byte[] b=new byte[payload.Length+7]; b[0]=253;b[1]=(byte)(payload.Length+3);b[2]=reply?(byte)16:(byte)0;
    b[3]=id;payload.CopyTo(b,4);
    BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(b.Length-3),Crc(b.AsSpan(3,payload.Length+1)));
    b[^1]=221;return b;
 }
 public IEnumerable<(byte id,byte[] payload)> Push(byte[] part){
    queue.AddRange(part);
    while(queue.Count>=4){
      if(queue[0]!=253){queue.RemoveAt(0);continue;}
      int n=queue[1]+((queue[2]&3)<<8);
      if(n<3){queue.RemoveAt(0);continue;}
      if(queue.Count<n+4)yield break;
      byte[] raw=queue.GetRange(0,n+4).ToArray();
      if(raw[^1]!=221 || BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(n+1))!=Crc(raw.AsSpan(3,n-2))){queue.RemoveAt(0);continue;}
      queue.RemoveRange(0,n+4);
      if((raw[2]&32)==0)yield return (raw[3],raw[4..^3]);
    }
 }
}

sealed class Radio : IDisposable {
 public BudState State {get;private set;}=new();
 public ulong Address {get;private set;}
 public Action? Changed;
 public Action<int>? Held;
 public Action<string>? Notify;
 readonly SemaphoreSlim sender=new(1,1);
 readonly CancellationTokenSource life=new();
 CancellationTokenSource? session;
 StreamSocket? socket;
 bool quit,tryPaired,paused;
 public bool Paused=>paused;
 public bool Busy;
 public long ConnectionCount;
 string? lastKnown;
 public bool Returning {get;private set;}
 public void ReturnToPc(){Reconnect(true);Returning=true;}
 public void Pause(bool pause){paused=pause;Reconnect();}
 readonly Dictionary<byte,(byte[] payload,DateTime when)> pending=new();
 public void Reconnect(bool alsoPaired=false){
   if(quit)return;
   if(alsoPaired){paused=false;tryPaired=true;Returning=false;}
   var s=session;
   try{s?.Cancel();}catch(ObjectDisposedException){}
 }
 public void Dispose(){
   if(quit)return;quit=true;Changed=null;Held=null;Notify=null;
   life.Cancel();try{socket?.Dispose();}catch{}session=null;
 }
 void Offline(string reason){State.online=false;State.testing=false;State.status=reason;pending.Clear();Changed?.Invoke();}
 public async Task Run(){
  while(!quit){
    using var c=CancellationTokenSource.CreateLinkedTokenSource(life.Token);
    session=c;
    try {
      if(paused){Offline("Управление на паузе");await Task.Delay(Timeout.Infinite,c.Token);}
      else await Connect(c.Token);
    } catch (Exception ex) when(!quit){
      Busy=(uint)ex.HResult==0x80072740;
      Offline((uint)ex.HResult switch {
        0x80072740=>"Канал занят. Закрой Galaxy Buds и QuickControls.",
        0x80070005=>"Нет доступа к Bluetooth",
        _ when paused=>"Управление на паузе",
        _ when c.IsCancellationRequested=>"Подключаю заново…",
        _ when ex is OperationCanceledException=>"Ожидаю наушники…",
        _ when ex is IOException=>ex.Message,
        _=>"Нет связи • "+ex.HResult.ToString("X8")
      });
    } catch when(quit){break;}
    finally {socket=null;if(quit)session=null;}
    if(!quit && !c.IsCancellationRequested){
        try{await Task.Delay(Busy?6500:3800,c.Token);}catch(OperationCanceledException){}
    }
    session=null;
  }
 }
 async Task Connect(CancellationToken ct){
   string q=BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
   var all=await DeviceInformation.FindAllAsync(q).AsTask(ct);
   var match=all.Where(x=>Drivers.Candidate(x.Name)!=Drivers.Generic).ToArray();
   if(Returning&&lastKnown!=null)match=match.Where(x=>x.Id==lastKnown).ToArray();
   else if(match.Length>1&&match.Count(x=>Drivers.Core.Matches(x.Name))==1)match=match.Where(x=>Drivers.Core.Matches(x.Name)).ToArray();
   if(match.Length==0&&tryPaired){
     tryPaired=false;
     var bonded=await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true)).AsTask(ct);
     var choices=bonded.Where(x=>Drivers.Candidate(x.Name)!=Drivers.Generic).ToArray();
     match=choices.Where(x=>x.Id==lastKnown).ToArray();
     if(!Returning&&match.Length==0)match=choices.Where(x=>x.Name.Equals("Galaxy Buds Core",StringComparison.OrdinalIgnoreCase)).ToArray();
     if(!Returning&&match.Length==0&&choices.Length==1)match=choices;
   }
   if(match.Length==0) throw new IOException("Ожидаю Galaxy Buds в Windows");
   tryPaired=false;
   if(match.Length>1) throw new IOException("Подключи только одну пару Galaxy Buds");
   using var start=CancellationTokenSource.CreateLinkedTokenSource(ct);
   start.CancelAfter(12500);
   using var device=await BluetoothDevice.FromIdAsync(match[0].Id).AsTask(start.Token);
   if(device==null)throw new IOException("Нет доступа к устройству");
   var driver=Drivers.Candidate(match[0].Name);
   if(driver==Drivers.Generic)throw new IOException("Неизвестная модель");
   var id=RfcommServiceId.FromUuid(driver.Service);
   var services=await device.GetRfcommServicesForIdAsync(id,BluetoothCacheMode.Cached).AsTask(start.Token);
   using var svc=services.Services.FirstOrDefault();
   if(svc==null)throw new IOException("Нет канала управления. Переподключи Galaxy Buds.");
   using var s=new StreamSocket();
   await s.ConnectAsync(svc.ConnectionHostName,svc.ConnectionServiceName).AsTask(start.Token);
   socket=s;
   using var lost=CancellationTokenSource.CreateLinkedTokenSource(ct);
   void DetectLost(BluetoothDevice d,object o){
      try{if(d.ConnectionStatus==BluetoothConnectionStatus.Disconnected)lost.Cancel();}catch{}
   }
   device.ConnectionStatusChanged+=DetectLost;
   try{
   using var rd=new DataReader(s.InputStream){InputStreamOptions=InputStreamOptions.Partial};
   var frames=new Frames();
   while(true){
     uint count=await rd.LoadAsync(4096).AsTask(State.online?lost.Token:start.Token);
     ct.ThrowIfCancellationRequested();
     if(count==0)throw new IOException("Соединение прервано");
     var bytes=new byte[count];rd.ReadBytes(bytes);
     foreach(var (msg,p) in frames.Push(bytes)){
       if(msg==97){
         if(!driver.Confirms(p))throw new IOException("Эта модель не поддерживается");
         await Write(Frames.Pack(97,[0],true),s,ct);
         if(!State.online){
            State=new BudState{Driver=driver};Address=device.BluetoothAddress;Returning=false;
            State.identity=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(match[0].Id)))[..16];
            lastKnown=match[0].Id;State.version=State.versionR=State.fit="";Busy=false;ConnectionCount++;
         }
       }
       if(State.Parse(msg,p))Changed?.Invoke();
       if(msg==158)_=TestFit(false);
       if(msg==66 && p.Length>0 && pending.Remove(p[0],out var expected)){
         bool ok=p.AsSpan(1).SequenceEqual(expected.payload);
         Notify?.Invoke(ok?"Наушники подтвердили настройку":"Ответ отличается. Сверяю настройки…");
         if(!ok)Reconnect();
       }
       if(msg==147 && p.Length>0 && State.online && State.flags[0]&&State.flags[4]){
          if(p[0]==5 && State.holdL==5)Held?.Invoke(0);
          if(p[0]==6 && State.holdR==6)Held?.Invoke(1);
       }
     }
   }
   }finally{device.ConnectionStatusChanged-=DetectLost;}
 }
 public async Task TestFit(bool on){
   if(!State.online||socket==null||session==null)return;
   if(!State.primary)return;
   if(on&&!State.BothWorn){Notify?.Invoke("Надень оба наушника");return;}
   State.testing=on;if(on)State.fit="Идёт проверка посадки…";else if(State.fit.StartsWith("Идёт"))State.fit="Проверка остановлена";
   Changed?.Invoke();
   try{await Write(Frames.Pack(157,[on?(byte)1:(byte)0]),socket,session.Token);}catch{Reconnect();}
 }
 async Task Write(byte[] data,StreamSocket s,CancellationToken ct){
    await sender.WaitAsync(ct);
    try {using var wr=new DataWriter(s.OutputStream);wr.WriteBytes(data);await wr.StoreAsync().AsTask(ct);wr.DetachStream();}
    finally{sender.Release();}
 }
 public async Task Send(byte command,params byte[] payload){
    if(!State.online || socket==null || session==null){Notify?.Invoke("Нет связи с наушниками");return;}
    if(!Drivers.Allows(State.Driver,command,payload)){Notify?.Invoke("Эта настройка недоступна на данной модели");return;}
    if(pending.ContainsKey(command)){Notify?.Invoke("Дождись ответа наушников");return;}
    var sent=DateTime.UtcNow;
    pending[command]=(payload,sent);
    try{
       await Write(Frames.Pack(command,payload),socket,session.Token);
       for(int i=0;i<48 && pending.ContainsKey(command);i++)await Task.Delay(50);
       if(pending.TryGetValue(command,out var t)&&t.when==sent){
         pending.Remove(command);Notify?.Invoke("Нет подтверждения. Сверяю настройки…");Reconnect();
       }
    } catch {pending.Remove(command);if(!quit)Reconnect();}
 }
}
