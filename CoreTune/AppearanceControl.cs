using System.Text.Json;
using Microsoft.Web.WebView2.Core;
namespace CoreTune;

sealed partial class PanelForm {
 readonly PictureVault pictures=new(Settings.Root);
 ModelItem? airModel;
 string airTint="",artMain="",artMini="";
 object ArtState(ModelItem? selected,DeviceAudio sound){
    var b=ShownBuds;
    var isAir=GenericMode&&remoteType=="air"&&airModel!=null;
    var current=isAir&&string.IsNullOrEmpty(sound.model)?airModel:selected;
    string hardware=GenericMode?airTint:b.online?Artwork.GalaxyColor(b.color):"";
    var match=Artwork.Match(Db,displayName,current,hardware,isAir?"Сигнал Bluetooth LE":"Статус наушников");
    var design=Artwork.For(match.item,displayName);
    UpdateOnline(match,sound.art);
    return new{design,id=match.item?.Id??"",name=match.item?.Title??displayName,detected=match.shade,source=match.via,
       localPhoto=!GenericMode&&b.online&&b.primary,air=isAir,pair=b.identity,custom=sound.art.file};
 }
 void SendDesigns(CoreWebView2 core,bool miniView){
    if(miniView)artMini="";else artMain="";
    if(photoReport!=null)core.PostWebMessageAsJson(JsonSerializer.Serialize(new{netArt=photoReport}));
    var icons=miniView?null:Artwork.Designs.Values.Where(x=>x.slot<0).Select(x=>x.drawing).Distinct().ToDictionary(x=>x,Artwork.Lines);
    core.PostWebMessageAsJson(JsonSerializer.Serialize(new{artwork=new{atlas=Artwork.Forms.Value,colors=Artwork.Colors,index=miniView?null:Artwork.Designs,icons}}));
 }
 void ShareArt(){
    var sound=SoundForPair();
    var design=Artwork.For(airModel!=null&&string.IsNullOrEmpty(sound.model)?airModel:Selected(sound),displayName);
    var pair=ShownBuds.identity;var file=sound.art.file;
    var key=pair+"/"+file+"/"+design.drawing;
    bool sendMini=miniReady&&mini?.Visible==true&&artMini!=key;
    if(sendMini&&artMini==""&&photoReport!=null)miniWeb!.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new{netArt=photoReport}));
    if(key==artMain&&!sendMini)return;
    var json=JsonSerializer.Serialize(new{artPiece=new{pair,file,name=design.drawing,lines=Artwork.Lines(design.drawing),
       custom=file==""?"":pictures.ReadData(pair,file)}});
    if(key!=artMain){web.CoreWebView2.PostWebMessageAsJson(json);artMain=key;}
    if(sendMini){miniWeb!.CoreWebView2.PostWebMessageAsJson(json);artMini=key;}
 }
 void SaveArt(JsonElement d){
    string id=ShownBuds.identity;
    void Reply(bool ok,string message)=>SendAux(new{artResult=new{ok,message}});
    if(!Artwork.Key(id)||id!=d.GetProperty("pair").GetString()||!GenericMode&&!Buds.online){
       Reply(false,"Устройство сменилось. Открой настройки ещё раз.");return;
    }
    var a=SoundForPair(true);var before=a.art;var next=new Appearance();bool stored=false;
    try{
       next=d.GetProperty("settings").Deserialize<Appearance>(Settings.Json)!;
       if(next==null||!next.Valid())throw new FormatException();
       string input=d.GetProperty("upload").GetString()??"";
       bool remove=d.GetProperty("remove").GetBoolean();
       next.file=remove?"":before.file;
       if(input!=""){
          const string prefix="data:image/png;base64,";
          if(input.Length>3000000||!input.StartsWith(prefix,StringComparison.Ordinal))throw new FormatException();
          byte[] bytes=Convert.FromBase64String(input[prefix.Length..]);
          if(!PictureVault.IsPng(bytes))throw new FormatException();
          using var stream=new MemoryStream(bytes);
          using var image=System.Drawing.Image.FromStream(stream,false,true);
          if(image.RawFormat.Guid!=System.Drawing.Imaging.ImageFormat.Png.Guid||image.Width>700||image.Height>700)throw new FormatException();
          next.file=pictures.Store(id,bytes);stored=true;
       }
       if(next.style=="custom"&&next.file=="")throw new FormatException();
       a.art=next;
       prefs.Save();
    }catch{
       a.art=before;
       if(stored&&next!=null&&inputChanged(next,before))try{pictures.Remove(id,next.file);}catch{}
       Reply(false,"Картинка не сохранена. Проверь файл и доступ к локальной папке.");return;
    }
    static bool inputChanged(Appearance a,Appearance b)=>Artwork.Key(a.file)&&a.file!=b.file;
    bool kept=false;
    if(inputChanged(before,next))try{pictures.Remove(id,before.file);}catch{kept=true;}
    autoPhotoId="";artMain=artMini="";
    Push();Reply(true,kept?"Вид изменён. Старая копия осталась на диске.":"Внешний вид сохранён для этой пары");
 }
}
