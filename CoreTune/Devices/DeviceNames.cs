using System.Text.RegularExpressions;

namespace CoreTune;

// Display-only recognition. Never use stripped or inferred names to open a protocol.
static class DeviceNames {
 static readonly Regex Prefix=new(@"^(?:(?:\d+\s*-\s*)|(?:LE|BT|Bluetooth|A2DP|Headphones|Headset|Гарнитура|Наушники|Головные телефоны)[\s:_-]+)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
 static readonly Regex Ending=new(@"[\s·_-]+(?:Stereo|Стерео|Headphones|Bluetooth Audio|A2DP|LE Audio|Hands[- ]Free AG Audio)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
 public static string Clean(string text){
    var s=Library.Clean(text);
    for(int i=0;i<3;i++){
       var next=Library.Clean(Ending.Replace(Prefix.Replace(s,""),"")).Trim();
       if(next==""||s==next)break;s=next;
    }
    // A personalised AirPods label often contains an owner, before or after the model.
    var a=Regex.Match(s,@"^(?:.+[’']s\s+)?((?:Apple\s+)?AirPods(?:\s+(?:Pro|Max))?(?:\s+[1-5])?(?:\s+\(?(?:USB-C|Lightning)\)?)?)(?:\s+(?:of|от)\s+.+)?$",RegexOptions.IgnoreCase);
    return a.Success?a.Groups[1].Value:s;
 }
 public static ModelItem? Identify(Library db,string raw){
    var basic=db.ByAppearance(raw);
    if(basic!=null)return basic;
    var name=Clean(raw);
    return db.ByAppearance(name)??(Library.Key(name) switch{
       "airpods1" or "appleairpods1"=>db.Identify("A1523"),
       "airpods2" or "appleairpods2"=>db.Identify("A2032"),
       "airpods3" or "appleairpods3"=>db.Identify("A2565"),
       "airpods4anc" or "appleairpods4anc"=>db.Identify("A3056"),
       _=>null
    });
 }
 public static string Pick(Library db,string endpoint,string hardware,string bluetooth){
    // When the endpoint has been renamed, try the actual device in the same container.
    string[] possible=[Library.Clean(endpoint),bluetooth.Trim(),hardware.Trim()];
    foreach(var candidate in possible)if(candidate!=""&&Identify(db,candidate)!=null)return db.ByAppearance(candidate)!=null?candidate:Clean(candidate);
    return bluetooth.Length>0?bluetooth:Library.Clean(endpoint);
 }
 public static string Title(string label,ModelItem? selected,bool generic,bool connected){
    if(!generic&&!connected)return "Наушники";
    return generic&&selected!=null?selected.Title:label;
 }
}
