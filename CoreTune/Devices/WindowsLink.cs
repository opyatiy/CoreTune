using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CoreTune;

// Only the currently verified device address is accepted by the UI command.
// No pairing, radio power or service settings are changed.
static class WindowsLink {
 [StructLayout(LayoutKind.Sequential)] struct Search {public uint size;}
 [DllImport("bthprops.cpl",SetLastError=true)]static extern nint BluetoothFindFirstRadio(ref Search search,out SafeFileHandle radio);
 [DllImport("bthprops.cpl",SetLastError=true)]static extern bool BluetoothFindNextRadio(nint handle,out SafeFileHandle radio);
 [DllImport("bthprops.cpl")]static extern bool BluetoothFindRadioClose(nint handle);
 [DllImport("kernel32.dll",SetLastError=true)]static extern bool DeviceIoControl(SafeFileHandle radio,uint code,ref ulong address,uint bytes,nint output,uint size,out uint received,nint overlapped);
 const uint DisconnectDevice=(0x41u<<16)|(3u<<2); // bthioctl.h, IOCTL_BTH_DISCONNECT_DEVICE
 public static bool Release(ulong address){
   if(address==0||address>0xffffffffffffUL)return false;
   nint scan=0;
   try{
      var search=new Search{size=(uint)Marshal.SizeOf<Search>()};
      scan=BluetoothFindFirstRadio(ref search,out var radio);
      if(scan==0)return false;
      do{
         using(radio){
            if(!radio.IsInvalid&&DeviceIoControl(radio,DisconnectDevice,ref address,8,0,0,out _,0))return true;
         }
      }while(BluetoothFindNextRadio(scan,out radio));
   }catch{}finally{if(scan!=0)BluetoothFindRadioClose(scan);}
   return false;
 }
}
