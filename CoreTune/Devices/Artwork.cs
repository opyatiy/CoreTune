using System.Reflection;
using System.Buffers.Binary;
using System.Text.Json;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.Security.Cryptography;

namespace CoreTune;

sealed class Appearance {
 public bool web=true,preferWeb=false;
 public string style="auto",tint="",file="";
 public int form=-1,zoom=100,x=0,y=0;
 public bool Valid()=>(style is "auto" or "volume" or "line" or "custom")&&
   (tint==""||tint!=null&&Regex.IsMatch(tint,@"\A#[0-9a-fA-F]{6}\z"))&&
   form is >=-1 and <16&&zoom is >=60 and <=220&&x is >=-60 and <=60&&y is >=-60 and <=60&&
   (file==""||Artwork.Key(file));
}
sealed record Design(int slot,string drawing,bool twin,bool mapped);
sealed record Finish(string name,string hex);
sealed record VisualMatch(ModelItem? item,Finish? shade,string via);

static class Artwork {
 public static readonly Dictionary<string,Design> Designs=LoadIndex();
 public static readonly Dictionary<string,Finish> Colors=new(){
    ["black"]=new("Чёрный","#292e37"),["white"]=new("Белый","#f0f2f5"),["graphite"]=new("Графит","#50525b"),
    ["silver"]=new("Серебристый","#b6c0cd"),["blue"]=new("Синий","#4a7ac9"),["sky"]=new("Голубой","#a5c9e8"),
    ["navy"]=new("Тёмно-синий","#334765"),["purple"]=new("Фиолетовый","#ab92d6"),["pink"]=new("Розовый","#edacc4"),
    ["red"]=new("Красный","#cf4043"),["olive"]=new("Оливковый","#8c9c7d"),["green"]=new("Зелёный","#609c86"),
    ["bronze"]=new("Бронзовый","#bc8874"),["gold"]=new("Золотой","#dfbd84"),["apricot"]=new("Абрикосовый","#ffc6a5"),
    ["yellow"]=new("Жёлтый","#f3ce55"),["rose"]=new("Розовое золото","#dea693"),["gray"]=new("Серый","#818591"),
    ["cream"]=new("Кремовый","#e9dec9"),["orange"]=new("Оранжевый","#ee8435")
 };
 static readonly string[] apple=["white","black","red","blue","pink","gray","silver","gold","rose","graphite","navy","sky","yellow"];
 public static string AppleColor(byte n)=>n<apple.Length?apple[n]:"";
 public static string GalaxyColor(int id)=>id switch{
   258 or 282=>"blue",259=>"pink",260 or 278 or 298 or 314 or 320 or 322 or 355 or 359=>"black",
   261 or 279 or 301 or 313 or 323 or 327 or 331 or 334 or 341 or 348 or 356 or 360=>"white",
   263 or 281=>"red",264=>"navy",266 or 300 or 317 or 328=>"purple",280=>"bronze",284 or 321 or 326=>"gray",
   299 or 333 or 340 or 347=>"silver",315=>"yellow",316=>"olive",330=>"graphite",361=>"apricot",_=>""
 };
 static readonly Dictionary<string,string> Aliases=new(){
   ["onyx black"]="black",["phantom black"]="black",["jet black"]="black",["matte black"]="black",["absolute black"]="black",
   ["space gray"]="graphite",["space grey"]="graphite",["rose gold"]="rose",["light blue"]="sky",["midnight blue"]="navy",["dark blue"]="navy",
   ["тёмно-синий"]="navy",["темно-синий"]="navy",["чёрные"]="black",["черные"]="black",["чёрный"]="black",["черный"]="black",
   ["белый"]="white",["белые"]="white",["серый"]="gray",["серые"]="gray",["графит"]="graphite",["серебро"]="silver",
   ["серебристый"]="silver",["серебристые"]="silver",["синий"]="blue",["синие"]="blue",["розовый"]="pink",["красный"]="red",
   ["фиолетовый"]="purple",["зелёный"]="green",["зеленый"]="green",["grey"]="gray",["violet"]="purple",["lavender"]="purple",
   ["lilac"]="purple",["midnight"]="navy",["onyx"]="black",["beige"]="cream",["bora purple"]="purple",["starlight"]="cream"
 };
 static readonly (string text,string id)[] Suffixes=Aliases.Concat(Colors.Keys.Select(k=>KeyValuePair.Create(k,k))).OrderByDescending(x=>x.Key.Length).Select(x=>(x.Key,x.Value)).ToArray();
 public static VisualMatch Match(Library db,string label,ModelItem? selected=null,string hardware="",string via="Bluetooth"){
    var plain=Library.Clean(label);
    var exact=db.Identify(plain);
    var model=selected??exact;
    Finish? nameHint=null;
    var stripped=plain.TrimEnd(' ',')',']');
    foreach(var (text,code) in Suffixes){
       if(!stripped.EndsWith(text,StringComparison.OrdinalIgnoreCase)||stripped.Length<=text.Length)continue;
       var stem=stripped[..^text.Length];
       if(!" ([-_·/".Contains(stem[^1]))continue;
       var shorter=db.Identify(stem.TrimEnd(' ','(','[','-','_','·','/'));
       if(shorter==null&&selected==null)continue;
       if(exact!=null&&shorter!=null&&shorter.Id!=exact.Id)continue;
       model??=shorter;nameHint=Colors[code];break;
    }
    if(Colors.TryGetValue(hardware,out var shade))return new(model,shade,via);
    return new(model,nameHint,nameHint==null?"":"Название устройства");
 }
 public static Design For(ModelItem? model,string raw){
    if(model!=null&&Designs.TryGetValue(model.Id,out var specific))return specific;
    var name=Library.Key(model?.Title??raw);
    if(name.Contains("airpodsmax"))return new(9,"apple_max",false,false);
    if(name.Contains("airpodspro"))return new(4,"apple_pro",true,false);
    if(name.Contains("airpods"))return new(5,"apple_open",true,false);
    if(name.Contains("buds")||name.Contains("tws"))return new(1,"generic",true,false);
    return new(12,"generic_headphones",false,false);
 }
 static Stream Read(string name)=>Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreTune."+name)??throw new InvalidDataException(name);
 static Dictionary<string,Design> LoadIndex(){
    using var stream=Read("Artwork.json");
    using var json=JsonDocument.Parse(stream);
    return json.RootElement.EnumerateObject().ToDictionary(p=>p.Name,p=>new Design(p.Value[0].GetInt32(),p.Value[1].GetString()!,p.Value[2].GetBoolean(),p.Value[3].GetBoolean()),StringComparer.OrdinalIgnoreCase);
 }
 public static readonly Lazy<string> Forms=new(()=>{
    using var file=Read("Forms.png");using var data=new MemoryStream();file.CopyTo(data);
    return "data:image/png;base64,"+Convert.ToBase64String(data.ToArray());
 });
 // Only the embedded path data is rendered. No external SVG, markup or network URLs.
 static readonly Dictionary<string,string[][]> vectors=new();
 public static string[][] Lines(string key){
    if(vectors.TryGetValue(key,out var shape))return shape;
    if(!Regex.IsMatch(key,"^[a-z0-9_]+$"))throw new InvalidDataException();
    using var file=Read("Art."+key+".svg");
    var root=XElement.Load(file);
    shape=root.Elements().Where(e=>e.Name.LocalName=="path"&&e.Attribute("stroke")?.Value!="#8A9099")
      .Select(p=>new[]{p.Attribute("d")!.Value,p.Attribute("fill")?.Value??"none",p.Attribute("stroke")?.Value??"none"}).ToArray();
    if(shape.Length==0)throw new InvalidDataException();
    vectors[key]=shape;return shape;
 }
 public static bool Key(string? s)=>s?.Length==16&&s.All(char.IsAsciiHexDigit);
}

sealed class PictureVault(string root){
 public const int Limit=2200000;
 string PathFor(string pair,string token){
    if(!Artwork.Key(pair)||!Artwork.Key(token))throw new FormatException();
    return Path.Combine(root,"Pictures",pair+"-"+token+".png");
 }
 static string Digest(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes))[..16];
 public static bool IsPng(byte[] raw){
    if(raw.Length is <45 or >Limit||!raw.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})||!raw.AsSpan(12,4).SequenceEqual("IHDR"u8)||!raw.AsSpan(raw.Length-8,4).SequenceEqual("IEND"u8))return false;
    int w=BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(16)),h=BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(20));
    return w is >0 and <=700&&h is >0 and <=700;
 }
 public string Store(string pair,byte[] raw){
    if(!IsPng(raw))throw new FormatException();
    string token=Digest(raw),path=PathFor(pair,token);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    var tmp=path+".writing";
    try{File.WriteAllBytes(tmp,raw);File.Move(tmp,path,true);}
    finally{if(File.Exists(tmp))File.Delete(tmp);}
    return token;
 }
 public string ReadData(string pair,string token){
    try{
       string path=PathFor(pair,token);
       if(new FileInfo(path).Length>Limit)return "";
       var raw=File.ReadAllBytes(path);
       return IsPng(raw)&&Digest(raw)==token?"data:image/png;base64,"+Convert.ToBase64String(raw):"";
    }catch{return "";}
 }
 public void Remove(string pair,string token){
    string path=PathFor(pair,token);
    if(File.Exists(path))File.Delete(path);
 }
}
