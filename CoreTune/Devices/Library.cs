using System.Globalization;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CoreTune;

sealed record ModelItem(string brand,string name,string code,string[] alias) {
 public string Id=>brand+"|"+name;
 public string Title=>name.StartsWith(brand+" ",StringComparison.OrdinalIgnoreCase)?name:brand+" "+name;
 public bool Apple=>brand is "Apple" or "Beats";
 public bool Valid=>Library.Safe(brand)&&Library.Safe(name)&&code!=null&&code.Length<=80&&alias!=null&&alias.Length<160&&alias.All(a=>Library.Safe(a));
}
sealed record FilterSet(string name,string source,int pad,int[] gains,bool preferred) {
 public string Id=>name+"|"+source;
 public bool Valid=>Library.Safe(name)&&Library.Safe(source)&&pad is <=0 and >=-300&&gains?.Length==10&&gains.All(v=>v is >=-240 and <=180);
 public string Apo(int percent){
    if(!Valid||percent<=0)return "";
    double amount=Math.Min(100,percent)/1000d;
    string Db(int x)=>(x*amount).ToString("0.00",CultureInfo.InvariantCulture);
    int[] freq=[31,62,125,250,500,1000,2000,4000,8000,16000];
    var cfg=new StringBuilder("# AutoEq / CoreTune\r\nPreamp: "+Db(pad)+" dB\r\n");
    for(int i=0;i<10;i++)cfg.Append("Filter: ON PK Fc ").Append(freq[i]).Append(" Hz Gain ").Append(Db(gains[i])).Append(" dB Q 1.41\r\n");
    return cfg.ToString();
 }
}
sealed class DeviceAudio {
 public string model="",filter="";
 public Appearance art=new();
 public int[] manual=[];
 public int space=0;
 public bool useGraphic=true;
 public void Capture(Settings s){manual=s.gains.ToArray();space=s.studio.space;useGraphic=s.enabled;}
 public bool Restore(Settings s){
    if(manual?.Length!=10||space is <0 or >3||manual.Any(x=>x is <-12 or >12))return false;
    s.gains=manual.ToArray();s.studio.space=space;s.enabled=useGraphic;return true;
 }
 public bool enabled=false,autoEq=false;
 public int blend=100,balance=0;
 public bool mono=false,swap=false;
 public string Render(Library db){
    string cfg=enabled&&db.Eq.TryGetValue(filter??"",out var target)?target.Apo(blend):"";
    if(swap)cfg+="Copy: L=R R=L\r\n";
    if(mono)cfg+="Copy: L=0.5*L+0.5*R R=0.5*L+0.5*R\r\n";
    if(balance!=0){
        string side=balance>0?"L":"R";
        string amount=(Math.Abs(Math.Clamp(balance,-100,100))*.24).ToString("0.0",CultureInfo.InvariantCulture);
        cfg+="Channel: "+side+"\r\nPreamp: -"+amount+" dB\r\nChannel: all\r\n";
    }
    return cfg;
 }
}
sealed class Library {
 public static readonly Lazy<Library> BuiltIn=new(()=>new Library());
 static string Embedded(string file){
    using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("CoreTune."+file)!;
    using var reader=new StreamReader(stream);return reader.ReadToEnd();
 }
 public static bool Safe(string? s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=210&&!s.Any(char.IsControl);
 public static string Key(string? s)=>new((s??"").ToLowerInvariant().Where(c=>char.IsLetterOrDigit(c)||c=='+').ToArray());
 public static string Clean(string s){
    string label=s.Trim();
    int p=label.IndexOf('(');
    if(p>=0&&label.EndsWith(')')&&Regex.IsMatch(label[..p].Trim(),@"^(?:headphones|headset|speakers|наушники|гарнитура|динамики|головные телефоны|аудиовыход)$",RegexOptions.IgnoreCase))label=label[(p+1)..^1];
    return Regex.Replace(label,@"^\d+ - |(?: stereo| стерео)$","",RegexOptions.IgnoreCase).Trim();
 }
 public readonly Dictionary<string,FilterSet> Eq=new(StringComparer.OrdinalIgnoreCase);
 public Dictionary<string,ModelItem> Models {get;private set;}=new();
 Dictionary<string,string> aliases=new();
 readonly Dictionary<string,FilterSet> exact=new();
 public string[] Brands {get;private set;}=[];
 public int Count=>exact.Count;
 public string Stamp="Встроенная база";
 public static ModelItem[] Bundled()=>JsonSerializer.Deserialize<ModelItem[]>(Embedded("Models.json"))!;
 public Library(bool onlyModels=false){
   if(onlyModels){Reindex(Bundled());return;}
   using var json=JsonDocument.Parse(Embedded("AutoEq.json"));
   foreach(var a in json.RootElement.EnumerateArray()){
      var v=new FilterSet(a[0].GetString()!,a[1].GetString()!,a[2].GetInt32(),a[3].Deserialize<int[]>()!,a[4].GetBoolean());
      if(!v.Valid)continue;
      Eq.TryAdd(v.Id,v);
      if(v.preferred||!exact.ContainsKey(v.name))exact[v.name]=v;
   }
   Reindex(Bundled());
 }
 public void Reindex(IEnumerable<ModelItem> all){
    var byId=new Dictionary<string,ModelItem>(StringComparer.OrdinalIgnoreCase);
    foreach(var item in all.Where(v=>v.Valid)){
       if(byId.TryGetValue(item.Id,out var prior))byId[item.Id]=prior with{alias=prior.alias.Concat(item.alias).Distinct().Take(140).ToArray()};
       else byId.Add(item.Id,item);
    }
    Dictionary<string,string> index=[];
    foreach(var e in byId.Values)foreach(var n in e.alias.Append(e.name).Append(e.Title)){
       var k=Key(n);if(k.Length<4)continue;
       if(index.TryGetValue(k,out var prev)&&prev!=e.Id)index[k]="";
       else index[k]=e.Id;
    }
    Models=byId;aliases=index;Brands=Models.Values.Select(x=>x.brand).Distinct().Order().ToArray();
 }
 public ModelItem? Identify(string raw){
    var k=Key(Clean(raw));
    return aliases.TryGetValue(k,out var id)?Models.GetValueOrDefault(id):null;
 }
 public FilterSet? Best(ModelItem? item,string raw){
    var labels=item==null?new[]{Clean(raw)}:new[]{item.Title,item.name};
    foreach(var label in labels)if(exact.TryGetValue(label,out var v))return v;
    return null;
 }
 public ModelItem? ByAppearance(string label)=>Identify(label)??Artwork.Match(this,label).item;
 public object Lookup(string q,string brand,bool eq,int page,HashSet<string> stars,bool saved){
    string[] words=q.Split(' ',StringSplitOptions.RemoveEmptyEntries).Select(Key).Where(x=>x!="").Take(10).ToArray();
    var key=Key(q);
    int Score(string title,string more){
       string label=Key(title);if(label==key)return 0;
       var search=label+Key(more);
       if(words.Any(w=>!search.Contains(w)))return 100;
       return label.StartsWith(key)?1:label.Contains(key)?2:3;
    }
    var query=eq?Eq.Values.Where(v=>!saved||stars.Contains(v.Id)).Select(v=>(id:v.Id,label:v.name,subtitle:v.source,rank:Score(v.name,v.source),pref:v.preferred)):
       Models.Values.Where(v=>(brand==""||v.brand==brand)&&(!saved||stars.Contains(v.Id))).Select(v=>(id:v.Id,label:v.Title,subtitle:v.code.Length>0?v.brand+" · "+v.code:v.brand,rank:Score(v.Title,string.Join(' ',v.alias)),pref:false));
    var rows=query.Where(x=>x.rank<100).OrderBy(x=>x.rank).ThenBy(x=>x.label,StringComparer.OrdinalIgnoreCase).ThenByDescending(x=>x.pref).ToArray();
    page=Math.Clamp(page,0,Math.Max(0,(rows.Length-1)/30));
    var results=rows.Skip(page*30).Take(30).Select(x=>new{x.id,x.label,x.subtitle,x.pref,star=stars.Contains(x.id),bands=eq?Eq[x.id].gains:null,pad=eq?Eq[x.id].pad:0});
    return new{q,brand,eq,page,saved,total=rows.Length,results};
 }
 // A database refresh only imports printable names and aliases. It cannot change a protocol or add a command.
 public static List<ModelItem> ReadBrand(string brand,string data){
    using var doc=JsonDocument.Parse(data,new(){MaxDepth=48});
    JsonElement rows=default;
    foreach(var field in new[]{"devices","products","models"})if(doc.RootElement.TryGetProperty(field,out rows))break;
    if(rows.ValueKind!=JsonValueKind.Array||rows.GetArrayLength()>2000)throw new FormatException();
    var list=new List<ModelItem>();
    foreach(var row in rows.EnumerateArray()){
       if(row.ValueKind!=JsonValueKind.Object||row.TryGetProperty("hidden",out var hidden)&&hidden.ValueKind==JsonValueKind.True)continue;
       string Get(string field)=>row.TryGetProperty(field,out var value)&&value.ValueKind==JsonValueKind.String?value.GetString()!.Trim():"";
       List<string> names=[];
       foreach(string field in new[]{"names","aliases","alternate_names","bluetooth_names","codes","model_numbers"})
         if(row.TryGetProperty(field,out var a)&&a.ValueKind==JsonValueKind.Array)
           names.AddRange(a.EnumerateArray().Where(v=>v.ValueKind==JsonValueKind.String&&Safe(v.GetString())).Select(v=>v.GetString()!).Take(40));
       var title=Get("name");if(title=="")title=names.FirstOrDefault()??"";
       var make=brand;
       foreach(var variant in new[]{"Beats","Powerbeats","HONOR","realme","OPPO","OnePlus","CMF"})if(title.StartsWith(variant,StringComparison.OrdinalIgnoreCase))make=variant=="Powerbeats"?"Beats":variant;
       var code=Get("model");if(code=="")code=Get("product_id");
       if(code!=""&&brand=="Apple")code="PID "+code;
       var item=new ModelItem(make,title,code,names.Distinct().Take(100).ToArray());
       if(item.Valid)list.Add(item);
    }
    return list;
 }
 public static readonly Dictionary<string,string> Sources=new(){
   ["1more"]="1MORE",["apple"]="Apple",["baseus"]="Baseus",["beyerdynamic"]="beyerdynamic",["bose"]="Bose",["cambridge"]="Cambridge",["dell"]="Dell",["earfun"]="EarFun",["fairbuds"]="Fairphone",["huawei"]="Huawei",["jabra"]="Jabra",["jbl"]="JBL",["nothing"]="Nothing",["oneplus"]="OnePlus",["pixel"]="Google",["qcy"]="QCY",["samsung"]="Samsung",["sennheiser"]="Sennheiser",["skullcandy"]="Skullcandy",["sony"]="Sony",["soundcore"]="Soundcore",["soundpeats"]="SOUNDPEATS"
 };
 static string StorePath=>Path.Combine(Settings.Root,"models4.json");
 public void LoadExtras(){
    try{
       if(!File.Exists(StorePath)||new FileInfo(StorePath).Length>6000000)return;
       var extra=JsonSerializer.Deserialize<List<ModelItem>>(File.ReadAllText(StorePath))!;
       if(extra.Count>10000||!extra.All(v=>v.Valid))return;
       Reindex(Bundled().Concat(extra));Stamp=File.GetLastWriteTime(StorePath).ToString("dd.MM.yyyy");
    }catch{}
 }
 public async Task<int> Update(CancellationToken ct){
    using var http=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(18),MaxResponseContentBufferSize=6000000};
    http.DefaultRequestHeaders.UserAgent.ParseAdd("CoreTune/4.2");
    var extra=new List<ModelItem>();
    foreach(var group in Sources.Chunk(4)){
      var rows=await Task.WhenAll(group.Select(async k=>{
        string uri="https://raw.githubusercontent.com/Omega-Destroyer/PairFree/main/data/"+k.Key+"/devices.json";
        var data=await http.GetStringAsync(uri,ct);return ReadBrand(k.Value,data);
      }));
      foreach(var list in rows){if(list.Count==0)throw new FormatException();extra.AddRange(list);}
    }
    var newItems=extra.Where(v=>!Models.ContainsKey(v.Id)).Select(v=>v.Id).Distinct().Count();
    string json=JsonSerializer.Serialize(extra);
    if(Encoding.UTF8.GetByteCount(json)>6000000||extra.Count>10000)throw new InvalidDataException();
    ct.ThrowIfCancellationRequested();Settings.Write(StorePath,json);LoadExtras();return newItems;
 }
}
