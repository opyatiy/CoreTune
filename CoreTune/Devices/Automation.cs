namespace CoreTune;

// A zero placement means disconnected, not removed. Only confirm explicit transitions.
sealed class RemovalTracker {
 int previous,pending;
 long deadline;
 public void Reset(){previous=pending=0;deadline=0;}
 public void Observe(int l,int r,int mode,long now){
    int worn=(l==1?1:0)|(r==1?2:0);
    int removed=(l is >=2 and <=4?1:0)|(r is >=2 and <=4?2:0);
    int falling=previous&removed;
    previous=worn;
    if(mode==0){Reset();return;}
    pending&=removed;
    if(mode==2&&removed!=3)pending=0;
    if(falling!=0&&(mode==1||mode==2&&removed==3)){
       if(pending==0)deadline=now+220;
       pending|=falling;
    }
 }
 public bool Due(long now){
    if(pending==0||now<deadline)return false;
    pending=0;return true;
 }
}
sealed record BatteryCheck(int minutes,int left,int right,int faster,bool unusual){
 public static BatteryCheck Compute(IEnumerable<ChargePoint> data,long now,int threshold){
    ChargePoint? first=null,last=null;
    foreach(var p in data){
       if(p.time<now-3600)continue;
       if(p.wear!=3||p.left is <0 or >100||p.right is <0 or >100){first=last=null;continue;}
       if(last!=null&&(p.time-last.time>300||p.time<last.time||p.left>last.left+1||p.right>last.right+1||p.noise!=last.noise))first=null;
       first??=p;last=p;
    }
    if(first==null||last==null||now-last.time>300)return new(0,0,0,0,false);
    int mins=(int)((last.time-first.time)/60),l=Math.Max(0,first.left-last.left),r=Math.Max(0,first.right-last.right);
    bool alarm=mins>=20&&Math.Abs(l-r)>=Math.Clamp(threshold,3,20)&&Math.Max(l,r)>=1.5*Math.Min(l,r);
    return new(mins,l,r,Math.Sign(l-r),alarm);
 }
}
sealed class MeetingSwitch {
 public static readonly string[] Allowed=["discord","discordptb","discordcanary","telegram","zoom","cptHost","ms-teams","teams","skype","webex","slack"];
 public string Active {get;private set;}="";
 string next="";
 long changed;
 public bool Update(IEnumerable<string> captures,IEnumerable<string> enabled,long now,bool reset=false){
    string id=captures.Intersect(enabled,StringComparer.OrdinalIgnoreCase).FirstOrDefault()??"";
    if(id!=next){next=id;changed=now;}
    if(reset){id=next="";changed=now;}
    if(Active==id||!reset&&now-changed<(id==""?4500:1200))return false;
    Active=id;return true;
 }
}
