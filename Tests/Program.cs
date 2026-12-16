using CoreTune;
using System.Text.Json;
using System.IO.Pipes;
static void Expect(bool flag,string name){if(!flag)throw new Exception(name);Console.WriteLine("OK "+name);}
var radio=new Radio();radio.Changed=()=>{};radio.Held=_=>{};radio.Notify=_=>{};
var s=radio.State;
// Minimal synthetic status. No pairing IDs, MAC addresses or captured device dumps.
var raw=new byte[44];raw[1]=10;raw[2]=100;raw[3]=77;raw[6]=0x11;raw[7]=255;raw[10]=0xbf;raw[11]=0x22;
raw[12]=1;raw[14]=0x42;raw[15]=1;raw[21]=0x66;raw[25]=16;
Expect(Convert.ToHexString(Frames.Pack(97,[0],true))=="FD041061001B38DD","status reply matches known frame");
var frame=Frames.Pack(97,raw);
var bad=frame.ToArray();bad[10]^=5;
var f=new Frames();Expect(!f.Push([4,8,2,..bad,..frame[..12]]).Any(),"CRC and partial packet");
var items=f.Push([..frame[12..],..Frames.Pack(119,[1])]).ToArray();
Expect(items.Length==2&&items[0].payload.SequenceEqual(raw),"resync and multiple frames");
Expect(s.Parse(97,raw)&&s.online&&!s.LiveCase&&s.left==100&&s.right==77&&s.BothWorn&&s.color==322,"Core extended status without case");
Expect(s.Parse(96,[1,99,77,1,1,0x31,0,17])&&s.LiveCase&&s.box==0&&s.chargeL&&!s.chargeR&&s.chargeCase,"zero case and left charging");
Expect(s.Parse(96,[1,99,77,1,1,0x13,53,4])&&s.LiveCase&&s.box==53&&!s.chargeL&&s.chargeR&&!s.chargeCase,"case present and right charging");
Expect(s.Parse(96,[1,99,77,1,1,0x11,255,0])&&!s.LiveCase&&!s.chargeCase,"case unavailable");
Expect(s.Parse(66,[121,1,0,1,0,1,1])&&s.cycleL==5&&s.cycleR==3,"independent noise cycles");
var fw=new byte[42];foreach(int at in new[]{2,22})System.Text.Encoding.ASCII.GetBytes("R410TEST123").CopyTo(fw,at);
Expect(s.Parse(104,fw)&&s.version==s.versionR&&s.version.Length>6,"firmware metadata");
radio.Dispose();radio.Dispose();radio.Reconnect();
Console.WriteLine("OK dispose twice");
if(args.Contains("check-player")){
 var player=new Playback();
 for(int i=0;i<2;i++){
 await player.Poll(json=>{using var doc=JsonDocument.Parse(json);var root=doc.RootElement;
 Console.WriteLine("Media summary only: active="+ !root.TryGetProperty("noPlayer",out _)+" receivedTitle="+(root.TryGetProperty("title",out var title)&&title.GetString()?.Length>0)+" cover="+(root.TryGetProperty("cover",out var img)&&img.GetString()?.Length>0)+" timeline="+(root.TryGetProperty("duration",out var seconds)&&seconds.GetDouble()>0)+" error="+root.TryGetProperty("error",out _));});
 await Task.Delay(350);
 }
 player.Reset();
}

Expect(Drivers.Candidate("Galaxy Buds Core")==Drivers.Core&&Drivers.Candidate("Headphones (SM-R410)")==Drivers.Core,"match model by name or product code");
Expect(Drivers.Candidate("SM-R4100")==Drivers.Generic&&Drivers.Candidate("Buds CoreX")==Drivers.Generic&&Drivers.Candidate("Galaxy Buds Pro").Model=="SM-R190","no match on similar name");
Expect(!Drivers.Core.Confirms([0,10])&&!Drivers.Core.Confirms(new byte[44])&&!Drivers.Generic.Confirms(raw),"reject wrong handshake");
Expect(!Drivers.Stereo("Galaxy Buds Core Hands-Free")&&!Drivers.Stereo("Головной телефон (Galaxy Buds Core)"),"exclude hands-free");
Expect((Drivers.Generic.Features&(Capability.Noise|Capability.Touch|Capability.Location))==0,"basic mode cannot control hardware");
Expect(new StudioPrefs().scenes.All(p=>p.Value.Valid()),"built-in scenes are valid");
var old=JsonSerializer.Deserialize<Settings>("""{"capture":true,"gains":[1,2,3,4,0,0,0,0,0,0]}""",Settings.Json)!;
Expect(old.studio.layout==1&&old.studio.scenes.Count==5&&old.gains[2]==3&&old.capture,"upgrade settings");
var cfg=Equalizer.Render(Guid.Empty.ToString(),true,old.gains);
Expect(cfg.Contains("Preamp: -4 dB")&&cfg.Contains("Device: {")&&cfg.Contains("16000 0"),"bounded device-specific EQ");
var data=new List<ChargePoint>();
for(int session=0;session<6;session++){
  for(int n=0;n<=10;n++)data.Add(new ChargePoint(3600*session+120*n,95-n*(session<3?1:2),90-n,-1,1,3));
}
var rates=JsonSerializer.SerializeToElement(Journal.Analyze(data,1,1));
Expect(rates.GetProperty("wear").GetDouble()==50&&rates.GetProperty("count").GetInt32()==6,"six separate comparable charge sessions");
Expect(JsonSerializer.SerializeToElement(Journal.Analyze(data,2,1)).GetProperty("rate").GetInt32()==30,"per-ear discharge slope");
Expect(JsonSerializer.SerializeToElement(Journal.Analyze(data,1,0)).GetProperty("count").GetInt32()==0,"no mixing ANC modes");
var fmt=NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000,2);
var samples=new float[48000*2];
var pcm=new byte[samples.Length*4];
using(var gate=new SpeechGate()){
 gate.Process(pcm,pcm.Length,fmt);
 Expect(gate.LastSpeech==0&&gate.Meter==0,"no voice trigger on synthetic silence");
}
using(var spectrum=new Spectrum()){
 for(int i=0;i<48000;i++)samples[2*i]=samples[2*i+1]=(float)(.08*Math.Sin(2*Math.PI*1000*i/48000));
 Buffer.BlockCopy(samples,0,pcm,0,pcm.Length);
 spectrum.Read(pcm,pcm.Length,fmt);
 Expect(Array.IndexOf(spectrum.Bars,spectrum.Bars.Max()) is 14 or 15,"1 kHz falls in expected FFT band");
}
foreach(var target in new[]{-1,-2,-3}){
 var signal=new Synth(target,48000);var buf=new float[9*48000*2];
 var done=signal.Read(buf,0,buf.Length);
 Expect(done==8*48000*2&&buf.Max(v=>Math.Abs(v))<=.171,"eight-second bounded search "+target);
 for(int ch=0;ch<2;ch++)Expect(buf.Where((v,i)=>i%2==ch).Any(v=>v!=0)==(target==-3||target==-(ch+1)),"correct channel "+ch);
}
foreach(var mode in new[]{1,2,3}){
 var synth=new Synth(mode,48000){Level=40};synth.Read(samples,0,samples.Length);
 Expect(samples.Any(v=>v!=0)&&samples.All(v=>Math.Abs(v)<.19),"ambient audio bounds "+mode);
}
var scratch=Directory.CreateTempSubdirectory("CoreTune-check-");
try{
 foreach(int rate in new[]{44100,48000})foreach(int stage in new[]{1,2,3}){
  string config=Spatial.Filters(scratch.FullName,stage,rate);
  Expect(config.Contains("Copy: L=L+CTY R=R+CTX")&&config.Contains(rate+"-near.wav"),"HRTF matrix "+stage+" at "+rate);
 }
 Expect(scratch.GetFiles("*.wav").Length==12,"separate direct and crossed impulse files");
}finally{scratch.Delete(true);}


var tracker=new RemovalTracker();
tracker.Observe(1,1,1,1);tracker.Observe(2,1,1,200);
Expect(!tracker.Due(250)&&tracker.Due(425)&&!tracker.Due(500),"left removal, debounce and exactly once");
tracker.Observe(2,1,1,700);Expect(!tracker.Due(2000),"no pause on battery updates");
tracker.Observe(1,1,1,2500);tracker.Observe(1,3,1,3000);Expect(tracker.Due(3250),"right bud goes to case");
tracker.Observe(1,1,1,3500);tracker.Observe(1,2,1,3700);tracker.Observe(1,1,1,3800);
Expect(!tracker.Due(4100),"ignore short sensor bounce");
tracker.Observe(0,1,1,4500);Expect(!tracker.Due(4800),"link loss is not removal");
tracker.Reset();tracker.Observe(1,1,2,5000);tracker.Observe(2,1,2,5100);
Expect(!tracker.Due(5500),"both-only mode ignores first bud");
tracker.Observe(2,2,2,6000);Expect(tracker.Due(6250),"both-only mode handles second bud");
tracker.Observe(1,1,0,7000);tracker.Observe(2,2,0,7100);Expect(!tracker.Due(7500),"pause disabled");
tracker.Reset();tracker.Observe(1,2,1,7800);tracker.Observe(2,2,1,7900);tracker.Reset();
Expect(!tracker.Due(8500),"disconnect cancels pending pause");
Expect(new Settings{autoPause=true}.PauseSetting==2&&new Settings{pauseMode=1}.PauseSetting==1,"pause migration and override");

var pair=Enumerable.Range(0,16).Select(n=>new ChargePoint(120*n,95-n,70-n,-1,1,3)).ToList();
Expect(!BatteryCheck.Compute(pair,1800,6).unusual,"different starting charge is not a fault");
var uneven=pair.Select((p,i)=>p with{right=70-2*i}).ToList();
var guard=BatteryCheck.Compute(uneven,1800,6);
Expect(guard.unusual&&guard.faster==-1&&guard.minutes==30&&guard.left==15&&guard.right==30,"guardian detects faster right discharge");
Expect(!BatteryCheck.Compute(uneven.Take(9),960,6).unusual,"no early battery alert");
uneven[12]=uneven[12] with{wear=1};
Expect(!BatteryCheck.Compute(uneven,1800,6).unusual,"stop comparing when one bud leaves the ear");
var meeting=new MeetingSwitch();
Expect(!meeting.Update(["Music"],["Zoom"],0)&&!meeting.Update(["zoom"],["Zoom"],50)&&meeting.Update(["zoom"],["Zoom"],1300),"call app allowlist and start debounce");
Expect(!meeting.Update([],["Zoom"],2000)&&!meeting.Update([],["Zoom"],5000)&&meeting.Update([],["Zoom"],6700)&&meeting.Active=="","meeting exit restores normal priority");
var calibration=new ListeningTest("pair",20);
calibration.Answer(0);Expect(calibration.Index==0,"cannot answer an unplayed tone");
calibration.Listened=true;calibration.Answer(1);Expect(calibration.Step==1&&calibration.Index==0&&!calibration.Listened,"raise next probe only after explicit answer");
for(int i=0;i<12;i++){calibration.Listened=true;calibration.Answer(0);}
Expect(calibration.Done&&calibration.Result?.Valid==true,"finish two ears");
calibration.Answer(3);Expect(calibration.Index==11&&!calibration.Done,"return to previous frequency");
var dna=EarCurve.From([0,2,2,3,1,2,4,0,3,-1,2,4]);
Expect(dna!=null&&dna.Valid&&dna.correction.Min()==-6&&dna.correction[9]==0&&dna.Render().Contains("Channel: R")&&dna.Render().EndsWith("Channel: all\r\n"),"per-ear correction bounded, skip neutral");
Expect(EarCurve.From(Enumerable.Repeat(-1,12).ToArray())==null,"insufficient answers produce no curve");
foreach(int i in new[]{0,5,6,11}){
 var tone=new ProbeTone(48000,i,4);var buf=new float[96000];
 int used=tone.Read(buf,0,buf.Length);
 Expect(used==81600&&tone.Read(buf,0,100)==0&&buf.Max(v=>Math.Abs(v)) is >0 and <.026f&&buf.Where((_,n)=>n%2==(i<6?1:0)).All(v=>v==0),"one-shot bounded ear-specific tone "+i);
}
Expect(!WindowsLink.Release(0),"invalid address rejected before calling Windows");
foreach(var (model,color) in new (string,int)[]{("SM-R175",260),("SM-R180",279),("SM-R190",298),("SM-R177",314),("SM-R510",327),("SM-R400N",331),("SM-R530",333),("SM-R630",341),("SM-R420",347),("SM-R540",356),("SM-R640",361)}){
 var driver=Drivers.Candidate(model);
 Expect(driver.Model==model&&Drivers.Candidate(driver.Label)==driver&&driver!=Drivers.Core,"identify "+model);
 var sample=new byte[45];int at=model=="SM-R175"?15:14;
 sample[2]=85;sample[3]=75;sample[6]=0x11;sample[7]=255;sample[at]=(byte)color;sample[at+1]=(byte)(color>>8);
 var state=new BudState{Driver=driver};
 Expect(driver.Confirms(sample)&&!driver.Confirms(raw)&&state.Parse(97,sample)&&state.left==85&&state.BothWorn&&!state.LiveCase,"validate and decode "+model);
 Expect(Drivers.Allows(driver,134,[1])&&!Drivers.Allows(driver,146,[5,6])&&!Drivers.Allows(driver,120,[4])&&!Drivers.Allows(driver,144,[1]),"model write allowlist "+model);
}
Expect(Drivers.Candidate("Galaxy Buds2 Pro (A)")?.Model=="SM-R510"&&Drivers.Candidate("Galaxy Buds3 FE").Model=="SM-R420","prefer specific variants");

var db=Library.BuiltIn.Value;
Console.WriteLine($"Database: {db.Models.Count} models, {db.Brands.Length} labels, {db.Eq.Count} filters, {db.Count} EQ names");
Expect(db.Models.Count>1100&&db.Brands.Length>=37&&db.Eq.Count>=8800,"embedded model and filter data");
Expect(db.Identify("Наушники (Galaxy Buds Core)")?.code=="SM-R410"&&db.Identify("SM-R410")?.name=="Galaxy Buds Core","Russian Windows alias");
Expect(db.Identify("Headphones (WH-1000XM5 Stereo)")?.brand=="Sony","Sony device with Windows wrapper");
Expect(db.Identify("AirPods Pro")?.code=="PID 200E"&&db.Identify("A2698")?.code=="PID 2014","Apple product ids");
Expect(db.Identify("Not a Galaxy Buds Core")==null&&db.Identify("My AirPods Pro - Me")==null,"avoid accidental substring match");
Expect(db.Best(db.Identify("Galaxy Buds Core"),"")==null,"no made up Buds Core filter");
var reference=db.Best(db.Identify("WH-1000XM5"),"");
Expect(reference!=null&&reference.name=="Sony WH-1000XM5","matching AutoEq by exact manufacturer name");
Expect(reference!.Apo(50).Split("Filter:").Length==11&&reference.Apo(0)=="","ten peaking filters and zero strength");
Expect(!(reference with{gains=[10000]}).Valid&&(reference with{pad=13}).Apo(100)=="","reject invalid equalization");
var custom=new DeviceAudio{enabled=true,filter=reference.Id,balance=-47,swap=true,mono=true};
Expect(custom.Render(db).Contains("Channel: R\r\nPreamp: -11.3 dB")&&custom.Render(db).Contains("L=R R=L"),"channel matrix after EQ");
Expect(!new DeviceAudio{filter="Include: stranger.txt",enabled=true}.Render(db).Contains("Include:"),"never concatenate filter keys");
var page4=JsonSerializer.SerializeToElement(db.Lookup("sony","",true,0,[reference.Id],true));
Expect(page4.GetProperty("total").GetInt32()==1,"favorites and search");
Expect(Library.ReadBrand("JBL","{\"devices\":[{\"name\":\"Test\"},{\"name\":\"Hidden\",\"hidden\":true}]}").Count==1,"catalog parser excludes hidden devices");
if(Environment.GetEnvironmentVariable("CORETUNE_FIXTURES") is string fixtures){
    foreach(var item in Library.Sources){
      var brandFile=File.ReadAllText(Path.Combine(fixtures,item.Key,"devices.json"));
      Expect(Library.ReadBrand(item.Value,brandFile).Count>0,"offline update parser "+item.Key);
    }
}
Expect(ExternalMonitor.Adapter("AirPods Pro")==null&&ExternalMonitor.Adapter("Sony WH-1000XM5 X")==null,"block hardware requests with unknown identity");
Expect(ExternalMonitor.Adapter("WH-1000XM5")?.brand=="Sony"&&ExternalMonitor.Adapter("CMF Buds 2 Plus")?.code=="B184","native capability resolver");
var air=new byte[27];air[0]=7;air[1]=25;air[3]=14;air[4]=32;air[5]=34;air[6]=0x85;air[7]=0x29;
Expect(WireAudio.Air(air,out var product) is {l:80,r:50,box:90,cr:true,cl:false,wl:1,wr:2}&&product=="PID 200E","AirPods left sender placement and battery");
air[5]=66;air[7]=0x4f;
Expect(WireAudio.Air(air,out _) is {l:50,r:80,wl:1,wr:2,box:-1,cb:true},"AirPods secondary right sender and unavailable case");
Expect(WireAudio.Air(air[..13],out _)==null,"reject truncated Apple adverts");
Expect(Convert.ToHexString(WireAudio.Nothing(0xc007,0,[]))=="55600107C00000006D1F","Nothing read fixture");
Expect(Convert.ToHexString(WireAudio.Nothing(0xf00f,5,[1,7,0]))=="5560010FF0030005010700FB47","Nothing transparency fixture");
var cmf=Convert.FromHexString("5520011E4006000301070002040011BA");
Expect(WireAudio.NothingNoise(WireAudio.NothingBody(cmf))==2,"Nothing noise response");
cmf[^1]^=1;bool rejected=false;try{WireAudio.NothingBody(cmf);}catch(FormatException){rejected=true;}
Expect(rejected,"reject corrupt Nothing data");
Expect(WireAudio.NothingCells([3,2,217,3,44,4,197]) is {l:89,cl:true,r:44,box:69,cb:true},"Nothing cell flags");
Expect(WireAudio.BoseCells([33,0,0,1,77,0,0,2,52,0,0,3]) is {l:77,r:33,box:52},"BMAP components");
Expect(Convert.ToHexString(WireAudio.Soundcore(1,1,[]))=="08EE00000001010A0002","Soundcore state request");
byte[] space40=new byte[129];space40[2]=5;space40[3]=3;space40[117]=1;space40[124]=57;
Expect(WireAudio.SoundcoreCells("A3936",space40,out var block) is {l:100,r:60,box:57,mode:2}&&block.Length==6,"Space A40 layout");
Expect(WireAudio.SoundcoreCells("A3004",[2,0],out _) is {l:40,single:true,choices:0},"short state never enables ANC");
Expect(Convert.ToHexString(WireAudio.Sony(1,1,[]))=="3E010100000000023C","MDR acknowledgement");
var escaped=WireAudio.Sony(12,0,[60,61,62,3]);
Expect(WireAudio.SonyBody(escaped).body.SequenceEqual(new byte[]{60,61,62,3}),"MDR escaping");
escaped[1]^=1;rejected=false;try{WireAudio.SonyBody(escaped);}catch(FormatException){rejected=true;}
Expect(rejected,"reject corrupt MDR data");
Expect(WireAudio.SonyChange(23,[1,1,1,0,19],1).SequenceEqual(new byte[]{104,23,1,1,0,0,19}),"MDR keep voice and level");
Expect(WireAudio.SonyMode(2,[1,2,2,0,1,12])==1&&WireAudio.SonyMode(2,[0,1])==-1,"MDR first generation modes");
Expect(Harman.Battery([1,0,0,80,80,255,255],true) is {l:80,box:-1,single:true},"JBL 720BT battery");
Expect(ExternalMonitor.Adapter("JBL Tune Flex 2")?.brand=="JBL"&&Harman.Models["JBL Tune Flex 2"][2]==0x210e,"JBL product id");
Expect(Convert.ToHexString(Harman.Change(2))=="AA910710010002010300"&&Harman.Mode([18,1,0,2,1,3,0])==2,"Harman ambient readback");
Expect(Harman.Mode([18,1,1,2,1,3,0])==-1,"unsupported noise combination");

Expect(Convert.ToHexString(WireAudio.Huawei(1,8,1,0,2,0,3,0))=="5A0009000108010002000300FBB9","FreeBuds CRC16-XMODEM");
Expect(WireAudio.HuaweiBattery(WireAudio.Tags(WireAudio.Huawei(1,8,2,3,71,77,255,3,3,1,0,0))) is {l:71,r:77,box:-1,cl:true},"FreeBuds component values");
rejected=false;try{WireAudio.Tags(WireAudio.Huawei(1,8,2,6,71));}catch(FormatException){rejected=true;}
Expect(rejected,"reject malformed FreeBuds data");
Expect(ExternalMonitor.Adapter("HUAWEI FreeBuds Pro 3")?.brand=="Huawei","FreeBuds paired name");

var basePrefs=new Settings{gains=[-2,-1,0,1,2,3,4,0,1,2],enabled=false};
basePrefs.studio.space=2;custom.Capture(basePrefs);basePrefs.gains[2]=9;basePrefs.enabled=true;
Expect(custom.Restore(basePrefs)&&basePrefs.gains[2]==0&&!basePrefs.enabled&&basePrefs.studio.space==2,"device graphic EQ recall is independent");
custom.manual[2]=999;
Expect(!custom.Restore(basePrefs)&&basePrefs.gains[2]==0,"invalid saved curve cannot override user EQ");

Expect(Artwork.Designs.Count==db.Models.Count&&db.Models.Keys.All(Artwork.Designs.ContainsKey),"all built-in models have an artwork entry");
var allLooks=Artwork.Designs.Values.ToList();
Expect(allLooks.All(x=>x.slot is >=-1 and <16)&&allLooks.Count(x=>x.mapped)==722,"drawing and family mapping coverage");
Expect(allLooks.Select(x=>x.drawing).Distinct().All(key=>Artwork.Lines(key).Length>0),"all indexed contour resources embedded and readable");
Expect(Artwork.Forms.Value.StartsWith("data:image/png;base64,iVBOR")&&Artwork.Forms.Value.Length>100000,"transparent atlas is embedded");
Expect(Artwork.For(db.Identify("Galaxy Buds Core"),"") is {slot:0,drawing:"samsung_core",twin:true,mapped:true},"correct Core drawing");
Expect(Artwork.For(db.Identify("AirPods Pro"),"").slot==4&&Artwork.For(db.Identify("WH-1000XM5"),"").slot==8,"earbuds and over-ear get different product views");
Expect(Artwork.For(null,"My AirPods Pro").slot==4&&!Artwork.For(null,"My AirPods Pro").mapped,"renamed products fall back by form only");
Expect(Artwork.GalaxyColor(323)=="white"&&Artwork.GalaxyColor(322)=="black"&&Artwork.GalaxyColor(340)=="silver"&&Artwork.GalaxyColor(0)=="","known and missing Samsung colors");
var otherSide=new BudState();var rightColor=new byte[44];rightColor[1]=10;rightColor[16]=67;rightColor[17]=1;
Expect(otherSide.Parse(97,rightColor)&&otherSide.color==323,"Core right-only color");
rightColor[14]=66;rightColor[15]=1;
Expect(otherSide.Parse(97,rightColor)&&otherSide.color==0,"mismatched earbuds never assert one hardware color");
var gen3=new BudState{Driver=Drivers.Candidate("Galaxy Buds3 Pro")};
rightColor[14]=84;rightColor[16]=0;rightColor[17]=0;
Expect(gen3.Parse(97,rightColor)&&gen3.color==340,"family status retains color");
var visualMatch=Artwork.Match(db,"Наушники (WH-1000XM5 Black)");
Expect(visualMatch.item?.brand=="Sony"&&visualMatch.shade?.name=="Чёрный"&&ExternalMonitor.Adapter("WH-1000XM5 Black")==null,"color suffix only affects display candidate");
Expect(Artwork.Match(db,"WH-1000XM5 (Серебристые)").shade?.name=="Серебристый","Russian model shade");
Expect(Artwork.Match(db,"AirPods Pro White",null,"black").shade?.name=="Чёрный","reported color outranks name");
Expect(Artwork.Match(db,"Unknown Purple").shade==null,"no color from arbitrary unknown words");
air[2]=1;air[9]=8;
Expect(WireAudio.Air(air,out _) is {finish:"rose",product:"PID 200E"},"BLE product and finish");
air[9]=254;Expect(WireAudio.Air(air,out _)?.finish=="","unknown BLE color remains unknown");
var srcLook=new Appearance{style="custom",tint="#2a3F7e",form=11,x=-10,y=15,zoom=148,file="ABCDEF1123456789"};
var readLook=JsonSerializer.Deserialize<Appearance>(JsonSerializer.Serialize(srcLook,Settings.Json),Settings.Json)!;
Expect(readLook.Valid()&&readLook.x==-10&&readLook.file==srcLook.file&&readLook.tint==srcLook.tint,"appearance and custom zoom round trip");
Expect(!new Appearance{style="random"}.Valid()&&!new Appearance{tint="url(x)"}.Valid()&&!new Appearance{form=16}.Valid()&&!new Appearance{file="../test.png"}.Valid(),"reject unsafe display settings");
var pictureTest=Directory.CreateTempSubdirectory("CoreTune-pictures-");
try{
 var vault=new PictureVault(pictureTest.FullName);
 var transparent=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
 var id1="0123456789ABCDEF";var id2="0123456789ABCDE0";
 var token=vault.Store(id1,transparent);
 Expect(vault.ReadData(id1,token).StartsWith("data:image/png;base64,")&&vault.ReadData(id2,token)==""&&vault.ReadData("../cache",token)=="","custom picture belongs only to one pair");
 Expect(!PictureVault.IsPng([0,1,2])&&!PictureVault.IsPng(transparent[..30])&&!PictureVault.IsPng(new byte[2400000]),"unsupported pictures rejected");
 var tooLarge=transparent.ToArray();tooLarge[16]=1;Expect(!PictureVault.IsPng(tooLarge),"reject oversized dimensions");
 vault.Remove(id1,token);
 Expect(vault.ReadData(id1,token)=="","forget app copy");
}finally{pictureTest.Delete(true);}

if(Environment.GetEnvironmentVariable("CORETUNE_LIVE")=="yes"){
  var temp=Directory.CreateTempSubdirectory("CoreTune-web-check-");
  try{
    var pc=new PhotoCache(temp.FullName);
    foreach(var item in args){
       var tokens=item.Split(':');var mk=db.Models.GetValueOrDefault(tokens[0])??db.ByAppearance(tokens[0]);
       if(mk==null){Console.WriteLine("unknown "+tokens[0]);continue;}
       var key=new PhotoKey(mk,tokens[1]);
       using var cts=new CancellationTokenSource(24000);
       try{
         var x=await pc.Resolve(key,false,cts.Token);
         Console.WriteLine($"LIVE {mk.Id} {tokens[1]} => {x.Status} {x.Photo?.source} {x.Photo?.tone} {x.Photo?.png.Length}");
         if(x.Photo!=null){
            var y=await pc.Resolve(key,false,cts.Token,(_,_)=>throw new Exception("unexpected cache miss"));
            if(x.Photo!=y.Photo)throw new Exception("cache mismatch");
         }
       }catch(Exception e){Console.WriteLine(e.ToString().Substring(0,Math.Min(400,e.ToString().Length)));}
    }
  }finally{temp.Delete(true);}
}



// Online photo tests use no network by default.
var webCore=db.Identify("Galaxy Buds Core")!;
var webSony=db.Identify("WH-1000XM5")!;
var webQcy=db.Identify("QCY T13")!;
var webBlack=PhotoKey.From(webCore,Artwork.Colors["black"].hex)!;
var webWhite=PhotoKey.From(webCore,Artwork.Colors["white"].hex)!;
Expect(PhotoKey.From(null,"")==null&&PhotoKey.From(webSony,"#111111")==null,"unknown endpoints and RGB values never become queries");
Expect(webBlack.Hash!=webWhite.Hash&&webBlack.Hash!=new PhotoKey(webSony,"black").Hash,"separate model and color keys");
Expect(PhotoCatalog.Official(webBlack) is {Tone:"black",Host:"images.samsung.com"}&&PhotoCatalog.Official(webWhite)?.Url!=PhotoCatalog.Official(webBlack)?.Url,"Buds Core colors have distinct Samsung images");
Expect(PhotoCatalog.Official(new(webCore,"blue"))==null,"no invented manufacturer colour");
Expect(PhotoCatalog.Official(new(db.Models["Apple|AirPods Pro 2 (USB-C)"],"white"))?.Url.Contains("MTJV3")==true,"AirPods Pro 2 USB-C uses its own product ID");
Expect(PhotoCatalog.Official(new(db.Models["Apple|AirPods Pro 2 (USB-C)"],"black"))==null,"no black AirPods fallback to white");
Expect(PhotoCatalog.Matches(webSony,"Sony WH-1000XM5 Premium Noise Cancelling Over-Ear Headphones (Black)","Sony","audio"),"exact vendor product");
Expect(!PhotoCatalog.Matches(webSony,"Sony WH-1000XM5 Replacement Earpads (Black)","Sony","audio"),"reject accessories");
Expect(!PhotoCatalog.Matches(webSony,"Case for Sony WH-1000XM5","Sony","")&&!PhotoCatalog.Matches(webQcy,"QCY T13 Charging Case","QCY",""),"reject cases");
Expect(!PhotoCatalog.Matches(webQcy,"QCY T13 ANC","QCY","")&&!PhotoCatalog.Matches(webQcy,"QCY T13 Pro","QCY","")&&!PhotoCatalog.Matches(webQcy,"QCY T130","QCY",""),"do not confuse suffixes or longer IDs");
Expect(!PhotoCatalog.Matches(db.Identify("Galaxy Buds")!,"Samsung Galaxy Buds3 Pro","Samsung",""),"base model does not match later generations");
Expect(!PhotoCatalog.Matches(db.Identify("Galaxy Buds3")!,"Samsung Galaxy Buds 3 Pro","Samsung",""),"reject wrong Samsung edition");
Expect(PhotoCatalog.Matches(db.Identify("Galaxy Buds3 Pro")!,"Samsung Galaxy Buds3 Pro - Silver","Samsung",""),"tolerate Buds spacing");
Expect(PhotoCatalog.Shade("Space Gray")=="graphite"&&PhotoCatalog.Shade("Pastel Pink")=="pink"&&PhotoCatalog.Shade("Light Blue")=="sky"&&PhotoCatalog.Shade("Navy Blue")=="navy","catalogue colour names");
Expect(PhotoCatalog.Shade("Black / White")=="mixed"&&PhotoCatalog.Shade("Blackberry")=="","avoid mixed colors and partial words");
const string storePath="/s/files/1/0123/4567/files/sample.jpg";
string imageUrl="https://cdn.shopify.com"+storePath;
Expect(PhotoCatalog.PhotoUrl(imageUrl+"?v=123&tag=ad")==imageUrl+"?v=123&width=640","only public product URL parameters");
Expect(new[]{"http://cdn.shopify.com","https://cdn.shopify.com.example.org","https://localhost","https://cdn.shopify.com:8080","https://test@cdn.shopify.com"}.All(x=>PhotoCatalog.PhotoUrl(x+storePath)=="")&&PhotoCatalog.PhotoUrl(imageUrl+".svg")=="","reject alternate hosts, user info, ports and SVG");
var rootShop=JsonSerializer.SerializeToElement(new{resources=new{results=new{products=new[]{
 new{handle="wrong",vendor="SONY",title="Sony WH-1000XM5 replacement earbuds",image=imageUrl},
 new{handle="right",vendor="SONY",title="Sony WH-1000XM5 (Black)",image=imageUrl}}}}});
Expect(PhotoCatalog.Listings(webSony,rootShop) is [{Handle:"right",Shade:"black"}],"predictive catalogue skips incorrect products");
var variantItem=new{handle="t13",title="QCY T13",vendor="QCY",variants=new[]{
 new{title="Black",featured_image=new{src=imageUrl}},new{title="White",featured_image=new{src=imageUrl.Replace("sample","white")}}}};
var vt=JsonSerializer.SerializeToElement(variantItem);
Expect(PhotoCatalog.Variant(vt,"t13","white").Contains("white.jpg")&&PhotoCatalog.Variant(vt,"t13","blue")==""&&PhotoCatalog.Variant(vt,"other","black")=="","correct product variant and handle");
Expect(PhotoCatalog.BrandResults(JsonSerializer.SerializeToElement(new{products=new[]{variantItem}}),webQcy) is [{Shade:"black"},{Shade:"white"}],"select individual color options from a brand feed");
var whiteBg=Enumerable.Repeat((byte)255,4*25).ToArray();
for(int i=1;i<4;i++)for(int j=1;j<4;j++)if(i!=2||j!=2)whiteBg[(5*i+j)*4]=0;
PhotoPixels.ClearBackdrop(whiteBg,5,5);
Expect(whiteBg[3]==0&&whiteBg[4*12+3]==255&&whiteBg[4*6+3]==255,"only the outside background becomes transparent");
var oldArt=JsonSerializer.Deserialize<Appearance>("{\"style\":\"custom\"}",Settings.Json)!;
Expect(oldArt.web&&!oldArt.preferWeb&&oldArt.style=="custom","migrating older settings does not replace user images");
var webTemp=Directory.CreateTempSubdirectory("CoreTune-online-");
try{
 var cache=new PhotoCache(webTemp.FullName);
 int reads=0;
 var pngData=Convert.FromBase64String(Artwork.Forms.Value.Split(',')[1]);
 var png=await PhotoPixels.Thumbnail(pngData,CancellationToken.None);
 Expect(PictureVault.IsPng(png),"native decoder produces bounded PNG");
 bool reject=false;
 try{await PhotoPixels.Thumbnail(new byte[64],CancellationToken.None);}catch(InvalidDataException){reject=true;}
 Expect(reject,"non-raster file refused");
 var samplePhoto=new ProductPhoto("images.samsung.com","black",Convert.ToBase64String(png));
 Task<PhotoAnswer> Provider(PhotoKey key,CancellationToken ct){reads++;return Task.FromResult(new PhotoAnswer(samplePhoto,"ok"));}
 var load1=await cache.Resolve(webBlack,false,default,Provider);
 var load2=await cache.Resolve(webBlack,false,default,Provider);
 Expect(load1.Photo==load2.Photo&&reads==1&&load2.Status=="cached","reconnect works without a second HTTP call");
 Expect(cache.Read(webWhite)==null,"no other color on cache miss");
 await cache.Resolve(webBlack,true,default,(_,_)=>Task.FromResult(new PhotoAnswer(null,"limited")));
 Expect(cache.Read(webBlack)==samplePhoto,"unsuccessful refresh preserves last photo");
 using var stopped=new CancellationTokenSource();
 try{await cache.Resolve(webWhite,false,stopped.Token,(_,_)=>{stopped.Cancel();return Task.FromResult(new PhotoAnswer(samplePhoto with{tone="white"},"ok"));});}catch(OperationCanceledException){}
 Expect(cache.Read(webWhite)==null,"disconnected device cannot commit a late result");
 File.WriteAllText(Path.Combine(webTemp.FullName,"OnlinePhotos",webBlack.Hash+".json"),"broken");
 Expect(cache.Read(webBlack)==null,"corrupted cache is a miss");
}finally{webTemp.Delete(true);}



Expect(DeviceNames.Identify(db,"Наушники (2 - LE_WH-1000XM5 Black Stereo)")?.Id==webSony.Id,"Windows endpoint wrappers, LE and a finish");
Expect(DeviceNames.Identify(db,"Headphones (Lena’s AirPods Pro)")?.Id=="Apple|AirPods Pro","personal AirPods label");
Expect(DeviceNames.Identify(db,"AirPods Pro 2 (USB-C)")?.code=="PID 2024","distinguish USB-C when explicitly present");
Expect(DeviceNames.Identify(db,"AirPods Pro 2")==null,"avoid guessing a connector");
Expect(DeviceNames.Identify(db,"Apple AirPods 4 ANC")?.code=="PID 201B","AirPods edition abbreviation");
Expect(DeviceNames.Identify(db,"Гарнитура (AirPods 3)")?.Id=="Apple|AirPods (3rd generation)","generation alias");
Expect(DeviceNames.Pick(db,"Headphones (Nick)","WH-1000XM5","Nick")=="WH-1000XM5","use matching hardware description when renamed");
Expect(DeviceNames.Pick(db,"Headphones (Music)","USB Audio","QCY T13")=="QCY T13","identify via matching Bluetooth device");
Expect(DeviceNames.Pick(db,"Наушники (Подарок)","USB Audio","")=="Подарок","unknown device retains its own name");
Expect(DeviceNames.Identify(db,"My WH-1000XM5 case")==null,"no loose substring match");
Expect(DeviceNames.Title("Bluetooth Audio",webSony,true,true)=="Sony WH-1000XM5","resolve the same title for all surfaces");
Expect(DeviceNames.Title("Galaxy Buds Core",null,false,false)=="Наушники","no placeholder Galaxy during detection");

var pods=new AirPods();
Expect(pods.Command(13,2)==null&&!pods.Read([4,0,4,0,9,0,13,0]),"AirPods require a valid mode report");
Expect(pods.Read([4,0,4,0,9,0,13,3,0,0,0])&&pods.State is {choices:3,mode:2}&&pods.Command(13,4)==null,"transparency with no unreported adaptive mode");
Expect(pods.Command(13,2)!.SequenceEqual(new byte[]{4,0,4,0,9,0,13,2,0,0,0})&&pods.State.mode==2,"ANC packet does not change confirmed state");
byte[] Product(string model)=>[4,0,4,0,29,0,0,0,0,0,0,65,0,..System.Text.Encoding.ASCII.GetBytes(model),0,65];
Expect(pods.Read(Product("A3048"))&&pods.State.choices==4&&pods.Model?.code=="PID 2024","detect AirPods Pro 2 USB-C from a device report");
foreach(var name in new[]{"A2083","A2698","A3049","A3063","A3056","A2096","A3184","A3454","A3531"}){
 var hardware=new AirPods();
 Expect(hardware.Read(Product(name))&&hardware.Read([4,0,4,0,9,0,13,2,0,0,0])&&hardware.State.mode==1&&hardware.Command(13,3)!=null,"AirPods ANC with reported mode "+name);
}
Expect(pods.Read(Product("A3053"))&&pods.Command(13,2)==null&&pods.State.choices==0,"standard AirPods 4 never get ANC");
pods.Read(Product("A3048"));
Expect(pods.Read([4,0,4,0,9,0,52,2])&&pods.Command(13,1)==null&&pods.Command(13,4)!=null,"Allow Off and Adaptive are distinct");
Expect(pods.Read([4,0,4,0,9,0,26,6])&&pods.Command(26,3)==null&&pods.Command(26,4)==null&&pods.Command(26,14)!=null,"stem cycle needs at least two allowed modes");
Expect(pods.Read([4,0,4,0,9,0,31,20])&&pods.Command(31,80)?[8]==80&&pods.Command(31,101)==null&&pods.Command(57,15)==null,"tone bounds and unknown commands blocked");
Expect(pods.Read([4,0,4,0,4,0,3,2,1,80,2,0,4,1,46,1,0,8,1,96,2,0])&&pods.State is {l:46,r:80,box:96,cl:true,cr:false},"AAP case and individual batteries");
Expect(pods.Read([4,0,4,0,6,0,0,2])&&pods.State is {wl:3,wr:1}&&pods.Read([4,0,4,0,6,0,4,1])&&pods.State is {wl:2,wr:1},"AAP primary right and transitional wear reports");
Expect(pods.Read([4,0,4,0,8,0,1])&&pods.State is {wl:2,wr:1}&&pods.Read([4,0,4,0,6,0,0,1])&&pods.State is {wl:1,wr:2},"AAP role changes preserve physical placement");
Expect(!pods.Read([4,0,4,0,4,0,2,2,1,55,2,0])&&pods.State.r==80&&!pods.Read([4,0,4,0,9,0,13,6]),"reject truncated batteries and malformed modes");
Expect(pods.Read([4,0,4,0,4,0,1,8,1,80,4,0])&&pods.State.box==-1,"clear disconnected case");
Expect(pods.Read(Product("A3184"))&&pods.Read([4,0,4,0,4,0,1,1,1,97,2,0])&&pods.State is {l:97,single:true},"AirPods Max has one cell");
using(var deadline=new CancellationTokenSource(9000)){
 var ct=deadline.Token;
 string name="CoreTuneChecks-"+Guid.NewGuid().ToString("N");
 using var server=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Message,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly,4096,4096);
 using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous);
 using var link=new AppleLink(client);
 await Task.WhenAll(server.WaitForConnectionAsync(ct),client.ConnectAsync(ct));
 async Task<byte[]> Next(){
    byte[] data=new byte[128];int n=await server.ReadAsync(data,ct);return data[..n];
 }
 var connection=link.Start(0x1234,ct);
 Expect(Convert.ToHexString(await Next())=="41503412000000000000","WPods service handshake addresses just the selected pair");
 await server.WriteAsync(new byte[]{2,0,0,0,0},ct);
 Expect(Convert.ToHexString(await Next())=="00000400010002000000000000000000","AAP handshake frame");
 await server.WriteAsync(new byte[]{3,0},ct);
 await server.WriteAsync(new byte[]{0,1,0,4,0},ct);
 Expect(Convert.ToHexString(await Next())=="040004004D00FF00000000000000"&&Convert.ToHexString(await Next())=="040004000F00FFFFFFFF","feature flags and notification subscription");
 await connection;
 await server.WriteAsync(new byte[]{0,4,0,4,0,9,0,13,3,0,0,0},ct);
 await link.ReadReport(ct);
 var change=link.Send(13,2,ct);
 Expect(Convert.ToHexString(await Next())=="0400040009000D02000000"&&!change.IsCompleted,"ANC waits for a response through the pipe");
 await server.WriteAsync(new byte[]{0,4,0,4,0,9,0,13,2,0,0,0},ct);
 await link.ReadReport(ct);link.Confirm();
 Expect(await change&&link.Pods.State.mode==1,"WPods echoed ANC confirmed");
 await server.WriteAsync(new byte[]{1,0,0,0,0},ct);
 bool closed=false;try{await link.ReadReport(ct);}catch(EndOfStreamException){closed=true;}
 Expect(closed,"release after WPods disconnect");
}
using(var file=new MemoryStream([1,2,3])){
 bool refused=false;
 try{ApoBundle.Check(file,ApoBundle.SetupHash);}catch(InvalidDataException){refused=true;}
 Expect(refused,"reject a damaged APO installer before running it");
}

