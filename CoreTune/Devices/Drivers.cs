namespace CoreTune;

[Flags]
enum Capability { None=0, Media=1,Volume=2,Spectrum=4,Battery=8,Noise=16,Touch=32,Location=64,HardwareEq=128,Fit=256 }
interface IHeadsetDriver {
 string Label{get;}
 string Model{get;}
 Capability Features{get;}
 Guid Service {get;}
 bool Matches(string name);
 bool Confirms(ReadOnlySpan<byte> hello);
}
sealed class CoreDriver:IHeadsetDriver {
 public string Label=>"Galaxy Buds Core";
 public string Model=>"SM-R410";
 public Guid Service=>new("2e73a4ad-332d-41fc-90e2-16bef06523f2");
 public Capability Features=>Drivers.Basic|Capability.Battery|Capability.Noise|Capability.Touch|Capability.Location|Capability.HardwareEq|Capability.Fit;
 public bool Matches(string name)=>System.Text.RegularExpressions.Regex.IsMatch(name,@"(?<![\p{L}\d])(?:Buds\s+Core|SM-R410)(?![\p{L}\d])",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant);
 public bool Confirms(ReadOnlySpan<byte> p){
   if(p.Length<29||p[1]!=10)return false;
   int l=p[14]|p[15]<<8,r=p[16]|p[17]<<8;
   return (l is 0 or 322 or 323)&&(r is 0 or 322 or 323);
 }
}
sealed class StandardBluetooth:IHeadsetDriver {
 public string Label=>"Bluetooth Audio";
 public string Model=>"Windows";
 public Guid Service=>Guid.Empty;
 public Capability Features=>Drivers.Basic;
 public bool Matches(string name)=>!string.IsNullOrWhiteSpace(name);
 public bool Confirms(ReadOnlySpan<byte> hello)=>false;
}
static class Drivers {
 public const Capability Basic=Capability.Media|Capability.Volume|Capability.Spectrum;
 public static readonly IHeadsetDriver Core=new CoreDriver(),Generic=new StandardBluetooth();
 public static readonly IHeadsetDriver[] Specific=[Core,..GalaxyFamily.Devices()];
 public static bool Allows(IHeadsetDriver driver,byte cmd,byte[] payload)=>driver==Core||driver is GalaxyFamily&&payload.Length==1&&((cmd==134&&payload[0]<=5)||(cmd==120&&payload[0]<=2&&driver.Features.HasFlag(Capability.Noise)));
 public static IHeadsetDriver Candidate(string name)=>Specific.FirstOrDefault(x=>x.Matches(name))??Generic;
 public static bool Stereo(string text)=>!text.Contains("Hands-Free",StringComparison.OrdinalIgnoreCase)&&!text.Contains("Головной телефон",StringComparison.OrdinalIgnoreCase)&&!text.Contains("Handsfree",StringComparison.OrdinalIgnoreCase);
}
