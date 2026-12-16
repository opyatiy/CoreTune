using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using NAudio.CoreAudioApi;
using Windows.Storage.Streams;

namespace CoreTune;

sealed partial class PanelForm {
 AppleLink? apple;
 bool AirPodsOutput=>GenericMode&&(Library.Key(generic).Contains("airpods")||
    Library.Key(displayName).Contains("airpods")||Selected(SoundForPair())?.brand=="Apple");
 async Task<ulong> ResolvePods(string endpoint,CancellationToken ct){
    using var audio=outputs!.GetDevice(endpoint);
    if(audio.State!=DeviceState.Active||audio.AudioClient.MixFormat.Channels!=2)throw new IOException();
    var container=ContainerGuid(audio.Properties[ContainerKey]?.Value);
    var query=BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
    var connected=await DeviceInformation.FindAllAsync(query,new[]{BtContainer}).AsTask(ct);
    var matches=connected.Where(d=>d.Pairing.IsPaired&&container!=Guid.Empty&&d.Properties.TryGetValue(BtContainer,out var v)
        &&ContainerGuid(v)==container).ToArray();
    if(matches.Length!=1)
       throw new IOException("Windows не связала выход с одной парой AirPods. Переподключи наушники и выбери их стереовыход.");
    using var dev=await BluetoothDevice.FromIdAsync(matches[0].Id).AsTask(ct);
    if(dev==null||dev.ConnectionStatus!=BluetoothConnectionStatus.Connected||!dev.DeviceInformation.Pairing.IsPaired)
       throw new IOException("Сначала подключи наушники к этому ПК.");
    // A user-selected catalog picture or a BLE advert cannot authorize writes.
    bool named=Library.Key(dev.Name).Contains("airpods");
    if(!named&&!dev.SdpRecords.Any(HasAppleChannel))throw new IOException("Не удалось распознать AirPods. Проверь имя устройства Bluetooth в Windows.");
    if(audio.State!=DeviceState.Active||endpoint!=altEndpoint)throw new IOException();
    return dev.BluetoothAddress;
 }
 static bool HasAppleChannel(IBuffer record){
    if(record.Length is <17 or >65535)return false;
    using var reader=DataReader.FromBuffer(record);
    byte[] sdp=new byte[record.Length];reader.ReadBytes(sdp);
    return sdp.AsSpan().IndexOf(Convert.FromHexString("1C74EC21720BAD4D018F77997B2BE0722A"))>=0;
 }
 async Task MonitorPods(){
    if(!AirPodsOutput)return;
    var session=new CancellationTokenSource();
    remoteLife=session;remoteType="aap";remoteBusy=true;
    remoteInfo="Подключаюсь к службе WPods…";Push();
    var ct=session.Token;
    string reason="Связь с AirPods прервалась. Проверь наушники и службу WPods.";
    try{
       if(!AppleLink.Running){reason="Служба WPods не запущена. Без неё доступны EQ Windows и Bluetooth LE.";return;}
       using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
       limit.CancelAfter(30000);
       ulong address=await ResolvePods(altEndpoint,limit.Token);
       if(session!=remoteLife||closed)return;
       using var channel=AppleLink.Open();
       apple=channel;
       await channel.Start(address,limit.Token);
       bool first=true;
       while(!ct.IsCancellationRequested){
          if(!first||!channel.Pods.State.Present&&channel.Pods.Controls.Count==0)
             await channel.ReadReport(first?limit.Token:ct);
          if(session!=remoteLife||closed)return;
          var state=channel.Pods.State;
          if(first&&(state.Present||channel.Pods.Controls.Count>0)){first=false;remoteBusy=false;remoteInfo="Подключено через WPods";}
          channel.Confirm();
          if(airModel!=channel.Pods.Model){
             airModel=channel.Pods.Model;
             if(SoundForPair().autoEq){AutomaticCorrection();Save(true);}
          }
          if(state.Present)Received(state);else Push();
       }
    }catch(OperationCanceledException){reason="Нет ответа AirPods. Проверь соединение и повтори.";}
    catch(IOException e) when(e.GetType()==typeof(IOException)&&e.Message.Length>0){reason=e.Message;}
    catch{ /* Device or service disappeared. */ }
    finally{
       if(remoteLife==session&&!closed){DropRemote();remoteInfo=reason;Push();Note(reason);}
    }
 }
 async Task AppleSetting(int id,int value){
    var session=remoteLife;var link=apple;
    if(remoteType!="aap"||link==null||session==null||remoteBusy||output==null||
       output.ID!=altEndpoint||output.State!=DeviceState.Active)return;
    if(link.Pods.Command(id,value)==null){Note("Эта настройка недоступна на подключённой паре");Push();return;}
    remoteBusy=true;Push();
    try{
       bool ok=await link.Send(id,value,session.Token);
       if(session==remoteLife)Note(ok?"AirPods подтвердили настройку":"Команда отправлена. Подтверждение не получено.");
    }catch{if(session==remoteLife){DropRemote();remoteInfo="Потеряно соединение с WPods.";}}
    finally{if(session==remoteLife)remoteBusy=false;Push();}
 }
}
