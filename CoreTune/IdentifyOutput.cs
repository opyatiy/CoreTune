using NAudio.CoreAudioApi;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace CoreTune;

sealed partial class PanelForm {
 static readonly PropertyKey ContainerKey=new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"),2);
 static Guid ContainerGuid(object? value)=>Guid.TryParse(value?.ToString(),out var id)?id:Guid.Empty;
 const string BtContainer="System.Devices.Aep.ContainerId";
 long nextDevices;
 string lastOutput="";
 bool CanDetect=>!pinned&&(!radio.Paused||autoPaused)&&!closed&&outputs!=null&&!away&&!switching&&!InTalk&&!changing&&!Buds.testing&&test==null;
 async Task DiscoverAudio(){
    if(!CanDetect||scanning)return;
    scanning=true;
    try{
       using var d=outputs!.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
       var endpoint=d.FriendlyName;string id=d.ID;
       if(lastOutput==id+endpoint&&Now<nextDevices)return;
       if(!Drivers.Stereo(endpoint)||d.AudioClient.MixFormat.Channels!=2)return;
       bool headphone=false;Guid container=Guid.Empty;string hardware="";
       try{hardware=d.DeviceFriendlyName;}catch{}
       try{container=ContainerGuid(d.Properties[ContainerKey]?.Value);}catch{}
       try{headphone=Convert.ToInt32(d.Properties[PropertyKeys.PKEY_AudioEndpoint_FormFactor]?.Value) is 3 or 5;}catch{}
       string linked="";bool otherGalaxy=Buds.online;
       if(Drivers.Candidate(endpoint)==Drivers.Generic){
          try{
             var selector=BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
             var devices=await DeviceInformation.FindAllAsync(selector,new[]{BtContainer});
             otherGalaxy|=devices.Any(x=>Drivers.Candidate(x.Name)!=Drivers.Generic);
             var byId=devices.Where(x=>container!=Guid.Empty&&x.Properties.TryGetValue(BtContainer,out var v)&&ContainerGuid(v)==container).ToList();
             var clean=Library.Key(Library.Clean(endpoint));
             if(byId.Count==1)linked=byId[0].Name;
             else if(clean.Length>=3)linked=devices.FirstOrDefault(x=>Library.Key(x.Name)==clean)?.Name??"";
          }catch{}
       }
       if(!CanDetect)return;
       using var check=outputs.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia);
       if(id!=check.ID||endpoint!=check.FriendlyName)return;
       string label=DeviceNames.Pick(Db,endpoint,hardware,linked);
       bool galaxy=Drivers.Candidate(endpoint)!=Drivers.Generic||Drivers.Candidate(label)!=Drivers.Generic;
       bool recognized=DeviceNames.Identify(Db,label)!=null;
       // An HDMI monitor, ordinary speakers or an ambiguous Bluetooth name must not
       // displace a verified Galaxy session. Leave the Windows default untouched.
       bool take=!galaxy&&(recognized||linked!=""||headphone&&!otherGalaxy);
       lastOutput=id+endpoint;nextDevices=Now+12000;
       if(take){
          var name=linked!=""?linked:Library.Clean(endpoint);
          if(name==""||id==altEndpoint&&generic==name&&detectedLabel==label)return;
          SwitchOutput(name,id,false,label);
       }else if(GenericMode)SwitchOutput("","",false);
    }catch{ /* The endpoint can disappear while Windows switches audio profiles. */ }
    finally{scanning=false;}
 }
}
