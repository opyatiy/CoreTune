using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CoreTune;

// Only canonical catalogue entries can form queries. Endpoint names and Bluetooth IDs
// are deliberately absent from the transport and the on-disk cache.
sealed record PhotoKey(ModelItem Model,string Tone) {
 public string Hash=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("v1|"+Model.Id+"|"+Tone)));
 public static PhotoKey? From(ModelItem? item,string? hex){
    if(item==null||!item.Valid)return null;
    if(string.IsNullOrEmpty(hex))return new(item,"");
    var key=Artwork.Colors.FirstOrDefault(x=>string.Equals(x.Value.hex,hex,StringComparison.OrdinalIgnoreCase)).Key;
    return key==null?null:new(item,key);
 }
}
sealed record ProductPhoto(string source,string tone,string png);
sealed record PhotoLink(string Host,string Url,string Tone);
sealed record ProductListing(string Handle,string Image,string Shade);
sealed record PhotoAnswer(ProductPhoto? Photo,string Status);

static class PhotoCatalog {
 const string JB="www.jbhifi.com.au",TM="www.technomobi.co.za",UK="www.clove.co.uk";
 public static IEnumerable<string> Shops(string brand){
    string[] preferred=brand switch{
       "QCY"=>["www.qcy.com","www.qcystore.pk","dynsol.pk"],
       "JBL"=>[JB,"gameonjo.com","dynsol.pk"],
       "CMF" or "Nothing" or "1MORE" or "EarFun"=>["dynsol.pk",JB,"www.headphonezone.in"],
       "Soundcore"=>["us.soundcore.com"],
       "SOUNDPEATS"=>["soundpeats.com"],
       "Skullcandy"=>["www.skullcandy.com"],
       "Baseus"=>["www.baseus.com"],
       "Moondrop"=>["shenzhenaudio.com","www.headphonezone.in"],
       "Shokz"=>["shokz.com"],
       "Xiaomi"=>["mistore.pk",TM],
       "Huawei" or "HONOR" or "realme" or "OPPO" or "OnePlus"=>[TM,"dynsol.pk",UK],
       "beyerdynamic" or "Sennheiser"=>["www.headphonezone.in"],
       _=>[]
    };
    return preferred.Concat([JB,UK,TM]).Distinct().Take(3);
 }
 static readonly Dictionary<string,string> apple=new(){
    ["AirPods (1st generation)"]="MMEF2",["AirPods (2nd generation)"]="MV7N2",["AirPods (3rd generation)"]="MME73",
    ["AirPods 4"]="MXP63",["AirPods 4 with Active Noise Cancellation"]="MXP93",["AirPods Pro"]="MWP22",
    ["AirPods Pro 2 (Lightning)"]="MQD83",["AirPods Pro 2 (USB-C)"]="MTJV3",["AirPods Pro 3"]="MFHP4"
 };
 public static PhotoLink? Official(PhotoKey key){
    var id=key.Model.Id;var tint=key.Tone;
    if(id=="Samsung|Galaxy Buds Core"&&tint is "" or "black" or "white"){
       var white=tint=="white";var code=white?"sm-r410nzwainu":"sm-r410nzkainu";
       var n=white?"547798415":"547798402";
       return new("images.samsung.com",$"https://images.samsung.com/is/image/samsung/p6pim/in/{code}/gallery/in-galaxy-buds-core-r410-{code}-{n}?wid=640&fmt=png-alpha",white?"white":"black");
    }
    if(key.Model.brand=="Apple"){
       string? sku=null;
       if(tint is "" or "white"&&apple.TryGetValue(key.Model.name,out sku))tint="white";
       if(id=="Apple|AirPods Max (USB-C)"){
          if(tint=="")tint="navy";
          var finish=tint switch{"navy"=>"midnight","cream"=>"starlight","blue" or "orange" or "purple"=>tint,_=>null};
          if(finish!=null)sku="airpods-max-select-202409-"+finish;
       }
       if(id=="Apple|AirPods Max"){
          if(tint=="")tint="graphite";
          var finish=tint switch{"graphite"=>"spacegray","sky"=>"skyblue","silver" or "green" or "pink"=>tint,_=>null};
          if(finish!=null)sku="airpods-max-select-"+finish+"-202011";
       }
       if(sku!=null)return new("store.storeimages.cdn-apple.com","https://store.storeimages.cdn-apple.com/4982/as-images.apple.com/is/"+sku+"?wid=640&fmt=png-alpha",tint);
    }
    return null;
 }
 static string Term(ModelItem item){
    var name=Regex.Replace(item.name,@"^(?:LE-|Anker )","",RegexOptions.IgnoreCase);
    name=Regex.Replace(name,"^"+Regex.Escape(item.brand)+@"[\s-]+","",RegexOptions.IgnoreCase);
    if(item.brand=="Bose")name=name.Replace("QC ","QuietComfort ").Replace(" HP"," Headphones");
    if(item.brand=="Samsung")name=Regex.Replace(name,@"Buds(\d)","Buds $1");
    if(item.brand=="JBL")name=Regex.Replace(name,@"^(Tune|Live|Club|Quantum)(\d)","$1 $2",RegexOptions.IgnoreCase);
    return name.Trim();
 }
 public static string SearchUrl(string host,ModelItem m){
    var term=Term(m);
    if(host is JB or TM or UK&&term.Length<6)term=m.brand+" "+term;
    return "https://"+host+"/search/suggest.json?q="+Uri.EscapeDataString(term)+"&resources%5Btype%5D=product&resources%5Blimit%5D=10";
 }
 static readonly Regex Accessory=new(@"\b(replacement|spare|tips?|earpads?|ear\s*(?:tips?|pads?)|pads?|cushions?|covers?|protectors?|sleeve|skin|holder|shield|guards?|adapter|cables?|covers?|pouch|stand|earhooks?|straps?|shell|headband|bundle|pack of|silicone|protective|charging dock|refills?|accessor\w*|carrying case|case for|case only|for (?:apple|sony|samsung|jbl|airpods|galaxy|bose))\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
 static string Normalize(string s){
    s=Regex.Replace(s.ToLowerInvariant(),@"\b(\d+)(?:st|nd|rd|th) gen(?:eration)?\b","$1");
    return Regex.Replace(s,@"[^\p{L}\d+]+"," ").Trim();
 }
 static readonly string[] variants=["pro","max","mini","lite","neo","se","fe","core","plus","ultra","anc","sport","active","open","nc","air","live","gen","generation","play","ii","iii","iv","s","a","i","x","tws","2s","2a","prime","elite","flex","fit","clip","uc","plus","wireless","true"];
 public static bool Matches(ModelItem m,string title,string vendor,string category){
    if(!Library.Safe(title)||Accessory.IsMatch(title)||Accessory.IsMatch(category)||Regex.IsMatch(title,@"\bcase\b",RegexOptions.IgnoreCase)&&!Regex.IsMatch(title,@"\bwith\b.*\bcase\b",RegexOptions.IgnoreCase))return false;
    var plain=Normalize(title);var brand=Library.Key(m.brand);
    var mark=Library.Key(vendor);
    if(!Library.Key(plain).StartsWith(brand,StringComparison.Ordinal)&&!mark.StartsWith(brand,StringComparison.Ordinal)
       &&!(brand=="xiaomi"&&plain.StartsWith("redmi "))&&!(brand=="soundcore"&&plain.StartsWith("anker soundcore ")))return false;
    var term=Normalize(Term(m));
    if(term.Length==0)return false;
    if(Regex.IsMatch(plain,@"\b(for|fits|compatible|protector|parts|fitted|cushion|repair|wings|lanyard|earpad|dock|charger|refill|stickers|earcups|pouch|dongle)\b"))return false;
    // Allow differences in word spacing (Buds3 / Buds 3), but require both
    // boundaries and never allow an unspecified generation, Pro, Max, etc.
    var pattern=@"(?:^| )"+string.Join(" *",term.Where(c=>c!=' ').Select(c=>Regex.Escape(c.ToString())))+@"(?= |$)";
    var match=Regex.Match(plain,pattern,RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
    if(!match.Success)return false;
    var rest=plain[(match.Index+match.Length)..].Trim();
    if(rest.StartsWith("with "))rest=rest[5..];
    if(rest.StartsWith("open ear ")&&m.brand!="Nothing")rest=rest[9..];
    if(rest.StartsWith("active noise"))rest=rest[7..];
    if(rest.StartsWith("true wireless")&&term!="momentum"&&term!="accentum")rest=rest[13..].Trim();
    var next=rest.Split(' ')[0];
    if(next.Contains('+')||next.Length>0&&char.IsDigit(next[0])||variants.Contains(next)&&next is not ("wireless" or "tws"))return false;
    if(term=="airpods 4"&&(rest.Contains("noise cancellation")||rest.Contains("anc")))return false;
    if(term=="airpods max"&&rest.Contains("usb c"))return false;
    if(Regex.IsMatch(plain,@"\s\+\s")||plain.Contains(" and ")||title.Contains(" & "))return false;
    return true;
 }
 static readonly Dictionary<string,string> shades=new(){
    ["rose gold"]="rose",["space gray"]="graphite",["space grey"]="graphite",["midnight blue"]="navy",["light blue"]="sky",["sky blue"]="sky",["dark blue"]="navy",["navy blue"]="navy",
    ["grey"]="gray",["onyx"]="black",["obsidian"]="black",["starlight"]="cream",["lavender"]="purple",["violet"]="purple",["midnight"]="navy",["ivory"]="cream"
 };
 public static string Shade(string words){
    words=" "+Normalize(words)+" ";
    HashSet<string> detected=[];
    foreach(var item in shades)if(words.Contains(" "+item.Key+" ")){
       detected.Add(item.Value);words=words.Replace(" "+item.Key+" "," ");
    }
    foreach(string id in Artwork.Colors.Keys)if(words.Contains(" "+id+" "))detected.Add(id);
    return detected.Count==1?detected.First():detected.Count>1?"mixed":"";
 }
 public static string PhotoUrl(string raw){
    if(raw.StartsWith("//"))raw="https:"+raw;
    if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri)||uri.Scheme!="https"||!uri.IsDefaultPort||uri.UserInfo!=""||uri.Host!="cdn.shopify.com"||uri.Fragment!=""||
      !Regex.IsMatch(uri.AbsolutePath,@"^/s/files/[0-9/]+(?:files|products)/[^/\\]{1,350}\.(?:png|jpg|jpeg|webp)$",RegexOptions.IgnoreCase))return "";
    var version=Regex.Match(uri.Query,@"[?&]v=(\d{1,20})(?:&|$)");
    return uri.GetLeftPart(UriPartial.Path)+(version.Success?"?v="+version.Groups[1].Value+"&":"?")+"width=640";
 }
 static string Get(JsonElement row,string key)=>row.ValueKind==JsonValueKind.Object&&row.TryGetProperty(key,out var s)&&s.ValueKind==JsonValueKind.String?s.GetString()!:"";
 static string Image(JsonElement row,string field)=>row.TryGetProperty("featured_image",out var img)?Get(img,field):"";
 public static List<ProductListing> Listings(ModelItem m,JsonElement json){
    List<ProductListing> items=[];
    foreach(var p in json.GetProperty("resources").GetProperty("results").GetProperty("products").EnumerateArray().Take(10)){
       var title=Get(p,"title");var handle=Get(p,"handle");
       if(!Regex.IsMatch(handle,@"\A[a-z0-9][a-z0-9_-]{0,210}\z")||!Matches(m,title,Get(p,"vendor"),Get(p,"type")))continue;
       var shade=Shade(title);var alt=Image(p,"alt");var alternative=Shade(alt);
       // Alt text may refer to a different variant. Ask the variant catalogue when in doubt.
       if(shade!=""&&alternative!=""&&alternative!=shade)shade="mixed";
       if(shade==""&&alternative!="mixed"&&Library.Key(alt).Contains(Library.Key(Term(m))))shade=alternative;
       var photo=PhotoUrl(Get(p,"image"));
       if(photo=="")photo=PhotoUrl(Image(p,"url"));
       items.Add(new(handle,photo,shade));
    }
    return items;
 }
 public static string Variant(JsonElement root,string handle,string color){
    if(color==""||Get(root,"handle")!=handle)return "";
    foreach(var entry in root.GetProperty("variants").EnumerateArray().Take(80)){
       if(Shade(Get(entry,"title"))!=color)continue;
       var src=PhotoUrl(Image(entry,"src"));if(src!="")return src;
    }
    return "";
 }
 // Small brand catalogues include variants and their own photos in a single response.
 // Keep only the image references while the app runs, never price or tracking fields.
 sealed record Item(string Name,string Vendor,string Type,ProductListing[] Photos);
 static readonly System.Collections.Concurrent.ConcurrentDictionary<string,(DateTime At,Item[] Rows)> catalogs=new();
 static bool BrandCatalog(string host)=>host is "www.qcy.com" or "soundpeats.com" or "us.soundcore.com" or "www.baseus.com" or "www.skullcandy.com";
 static Item[] Index(JsonElement json){
    List<Item> result=[];
    foreach(var p in json.GetProperty("products").EnumerateArray().Take(250)){
       string name=Get(p,"title"),handle=Get(p,"handle");
       if(!Library.Safe(name))continue;
       List<ProductListing> options=[];
       if(p.TryGetProperty("variants",out var vs)&&vs.ValueKind==JsonValueKind.Array)
       foreach(var variant in vs.EnumerateArray().Take(80)){
          var src=PhotoUrl(Image(variant,"src"));
          var shade=Shade(Get(variant,"title"));
          if(src!=""&&shade!="mixed")options.Add(new(handle,src,shade));
       }
       if(p.TryGetProperty("images",out var images)&&images.ValueKind==JsonValueKind.Array&&images.GetArrayLength()>0){
          var src=PhotoUrl(Get(images[0],"src"));
          if(src!=""&&!options.Any(o=>o.Image==src))options.Add(new(handle,src,Shade(name)));
       }
       if(options.Count>0)result.Add(new(name,Get(p,"vendor"),Get(p,"product_type"),options.ToArray()));
    }
    return result.ToArray();
 }
 static List<ProductListing> MatchRows(IEnumerable<Item> rows,ModelItem m)=>rows.Where(x=>Matches(m,x.Name,x.Vendor,x.Type)).SelectMany(x=>x.Photos).ToList();
 internal static List<ProductListing> BrandResults(JsonElement json,ModelItem m)=>MatchRows(Index(json),m);
 static async Task<List<ProductListing>> LoadCatalog(string host,ModelItem m,CancellationToken ct){
    if(!catalogs.TryGetValue(host,out var data)||DateTime.UtcNow-data.At>TimeSpan.FromHours(2)){
       using var doc=await Json("https://"+host+"/products.json?limit=250",ct);
       data=(DateTime.UtcNow,Index(doc.RootElement));catalogs[host]=data;
    }
    return MatchRows(data.Rows,m);
 }
 static readonly HttpClient client=MakeClient();
 static HttpClient MakeClient(){
    var c=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.All}){
       Timeout=TimeSpan.FromSeconds(7),MaxResponseContentBufferSize=4500000};
    c.DefaultRequestHeaders.UserAgent.ParseAdd("CoreTune/4.3 (Windows; Headphones artwork)");
    return c;
 }
 static async Task<byte[]> Fetch(string url,bool image,CancellationToken ct){
    using var req=new HttpRequestMessage(HttpMethod.Get,url);
    req.Headers.Accept.ParseAdd(image?"image/png, image/jpeg, image/webp":"application/json");
    using var resp=await client.SendAsync(req,ct);
    resp.EnsureSuccessStatusCode();
    var mime=resp.Content.Headers.ContentType?.MediaType;
    if(image&&mime is not ("image/jpeg" or "image/png" or "image/webp"))throw new InvalidDataException();
    var bytes=await resp.Content.ReadAsByteArrayAsync(ct);
    if(!image&&bytes.Length>1600000&&!url.EndsWith("/products.json?limit=250"))throw new InvalidDataException();
    return bytes;
 }
 static async Task<JsonDocument> Json(string url,CancellationToken ct)=>JsonDocument.Parse(await Fetch(url,false,ct),new(){MaxDepth=36});
 static async Task<ProductPhoto> Download(PhotoLink link,CancellationToken ct){
    var raw=await Fetch(link.Url,true,ct);
    var png=await PhotoPixels.Thumbnail(raw,ct);
    return new(link.Host,link.Tone,Convert.ToBase64String(png));
 }
 public static async Task<PhotoAnswer> Find(PhotoKey key,CancellationToken ct){
    var direct=Official(key);
    bool reached=false,failed=false,found=false,throttled=false;
    if(direct!=null)try{return new(await Download(direct,ct),"ok");}catch when(!ct.IsCancellationRequested){failed=true;}
    foreach(var host in Shops(key.Model.brand)){
       ct.ThrowIfCancellationRequested();
       try{
          List<ProductListing> list;
          if(BrandCatalog(host))list=await LoadCatalog(host,key.Model,ct);
          else{
             using var results=await Json(SearchUrl(host,key.Model),ct);
             list=Listings(key.Model,results.RootElement);
          }
          reached=true;found|=list.Count>0;
          var match=list.FirstOrDefault(p=>p.Image!=""&&p.Shade!="mixed"&&(key.Tone==""||p.Shade==key.Tone));
          if(match!=null)return new(await Download(new(host,match.Image,match.Shade),ct),"ok");
          if(key.Tone==""||BrandCatalog(host))continue;
          foreach(var p in list.Where(x=>x.Shade is "" or "mixed").Take(2)){
             using var product=await Json("https://"+host+"/products/"+p.Handle+".js",ct);
             var src=Variant(product.RootElement,p.Handle,key.Tone);
             if(src!="")return new(await Download(new(host,src,key.Tone),ct),"ok");
          }
       }catch(HttpRequestException e) when(e.StatusCode==HttpStatusCode.TooManyRequests){throttled=true;}
       catch when(!ct.IsCancellationRequested){failed=true;}
    }
    ct.ThrowIfCancellationRequested();
    return new(null,throttled?"limited":!reached||failed?"unavailable":found&&key.Tone!=""?"shade":"missing");
 }
}
