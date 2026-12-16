using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace CoreTune;

// Status layout and supported writes are intentionally separate. The original
// 2019 Buds use different framing and stay on the standard Windows path.
sealed class GalaxyFamily(string name,string code,int first,int last,bool oldPort=false,bool noise=true,bool plus=false):IHeadsetDriver {
 public string Label=>"Galaxy "+name;
 public string Model=>"SM-"+code;
 public Guid Service=>oldPort?new("00001101-0000-1000-8000-00805f9b34fb"):Drivers.Core.Service;
 public Capability Features=>Drivers.Basic|Capability.Battery|Capability.HardwareEq|Capability.Location|(noise?Capability.Noise:Capability.None);
 public bool Matches(string value){
   string pattern=Regex.Escape(name).Replace(@"\ ",@"\s+").Replace("Buds",@"Buds\s*");
   return Regex.IsMatch(value,@"(?<![\p{L}\d])(?:"+pattern+"|SM-"+code+@")(?![\p{L}\d])",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
 }
 public bool Confirms(ReadOnlySpan<byte> hello){
    int at=plus?15:14;
    if(hello.Length<at+4)return false;
    int a=BinaryPrimitives.ReadUInt16LittleEndian(hello[at..]),b=BinaryPrimitives.ReadUInt16LittleEndian(hello[(at+2)..]);
    bool Valid(int v)=>v>=first&&v<=last;
    return (Valid(a)||Valid(b))&&(a==0||Valid(a))&&(b==0||Valid(b));
 }
 public void Decode(BudState state,byte[] p){
    state.Battery(p,2);state.Variant(p,plus?15:14);
    state.eq=p[plus?11:9];
    state.noise=noise?p[12]:0;
    state.one=false;state.balance=16;state.holdL=state.holdR=0;
    state.flags=new bool[7];state.seamless=state.sideTone=state.callPath=false;
    state.status="Подключены · бета";state.online=true;
 }
 public static IHeadsetDriver[] Devices()=>[
    new GalaxyFamily("Buds4 Pro","R640",359,361),new GalaxyFamily("Buds4","R540",355,356),
    new GalaxyFamily("Buds3 FE","R420",347,348),new GalaxyFamily("Buds3 Pro","R630",340,341),
    new GalaxyFamily("Buds3","R530",333,334),new GalaxyFamily("Buds FE","R400N",330,331),
    new GalaxyFamily("Buds2 Pro","R510",326,328),new GalaxyFamily("Buds2","R177",313,321),
    new GalaxyFamily("Buds Pro","R190",298,301,true),
    new GalaxyFamily("Buds Live","R180",278,284,true,false),
    new GalaxyFamily("Buds+","R175",258,266,true,false,true)
 ];
}
