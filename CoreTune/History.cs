using System.Text.Json;

namespace CoreTune;
sealed record ChargePoint(long time,int left,int right,int box,int noise,int wear);
sealed class Journal {
 readonly string root;
 public Journal(string root){this.root=root;}
 string file="";
 List<ChargePoint> rows=new();
 public int Revision;
 public BatteryCheck Guard(int limit)=>BatteryCheck.Compute(rows,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),limit);
 public bool Erase(BudState b){
   if(b.identity.Length!=16||!b.identity.All(char.IsAsciiHexDigit))return false;
   try{
      string target=Path.Combine(root,"charge-"+b.identity+".json");
      if(File.Exists(target))File.Delete(target);
      rows.Clear();Revision++;return true;
   }catch{return false;}
 }
 public void Add(BudState b,bool force=false){
    try{
       if(b.identity.Length!=16||!b.identity.All(char.IsAsciiHexDigit))return;
       string target=Path.Combine(root,"charge-"+b.identity+".json");
       if(file!=target){
          file=target;rows=new();
          if(File.Exists(file))try{rows=JsonSerializer.Deserialize<List<ChargePoint>>(File.ReadAllText(file))??new();}catch{}
       }
       var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
       int wear=b.online?(b.wearL==1&&!b.chargeL?1:0)+(b.wearR==1&&!b.chargeR?2:0):-1;
       var point=new ChargePoint(now,b.online&&b.left is >=0 and <=100?b.left:-1,b.online&&b.right is >=0 and <=100?b.right:-1,b.LiveCase?b.box:-1,b.noise,wear);
       var last=rows.LastOrDefault();
       if(last!=null&&!force&&last with{time=now}==point&&now-last.time<120)return;
       if(last!=null&&now==last.time&&last.wear==wear&&last.box<=point.box)rows[^1]=point;
       else rows.Add(point);
       rows.RemoveAll(p=>p.time<now-60*60*24*30);
       if(rows.Count>15000)rows.RemoveRange(0,rows.Count-15000);
       Revision++;Settings.Write(file,JsonSerializer.Serialize(rows));
    }catch{}
 }
 public object Report(BudState b){
   long since=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-7*86400;
   var recent=(file==Path.Combine(root,"charge-"+b.identity+".json")?rows:[]).Where(p=>p.time>=since-23*86400).ToList();
   return new{points=recent.Where(p=>p.time>=since).ToArray(),l=Analyze(recent,1,b.noise),r=Analyze(recent,2,b.noise)};
 }
 // Only compare uninterrupted stretches in the same noise mode.
 public static object Analyze(List<ChargePoint> data,int ear,int noise){
    var sessions=new List<(double rate,int minutes,int drop)>();
    int Value(ChargePoint p)=>ear==1?p.left:p.right;
    bool Valid(ChargePoint p)=>p.wear>0&&(p.wear&ear)!=0&&p.noise==noise&&Value(p)>=0;
    ChargePoint? first=null,last=null;
    void Finish(){
       if(first!=null&&last!=null){
          var diff=Value(first)-Value(last);
          int minutes=(int)((last.time-first.time)/60);
          if(minutes>=20&&diff>=4)sessions.Add((60.0*diff/minutes,minutes,diff));
       }
       first=null;last=null;
    }
    foreach(var p in data){
       if(!Valid(p)){Finish();continue;}
       if(last!=null&&(p.time-last.time>300||p.time<last.time||Value(p)>Value(last)+1))Finish();
       first??=p;last=p;
    }
    Finish();
    static double Rate(IEnumerable<(double rate,int minutes,int drop)> a)=>60d*a.Sum(s=>s.drop)/Math.Max(1,a.Sum(s=>s.minutes));
    var rate=Rate(sessions.TakeLast(4));double? wear=null;
    if(sessions.Count>=6)wear=Math.Round(100*(1-Rate(sessions.Take(3))/Rate(sessions.TakeLast(3))),1);
    return new{rate=Math.Round(rate,1),wear,count=sessions.Count,minutes=sessions.Sum(s=>s.minutes)};
 }
}
