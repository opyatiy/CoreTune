using System.Text.Json;

namespace CoreTune;

sealed partial class PanelForm {
 readonly PhotoCache catalogPhotos=new(Settings.Root);
 bool hasBlack,hasWhite;
 string autoPhotoId="",previewContext="";
 ModelItem? photoModel;
 CancellationTokenSource? activePhoto,previewPhoto,browsingPhoto;
 void BrowsePhoto(JsonElement msg){
    int ticket=msg.GetProperty("ticket").GetInt32();
    var key=PhotoKey.From(Db.Models.GetValueOrDefault(msg.GetProperty("id").GetString()??""),msg.GetProperty("hex").GetString());
    if(key==null){SendAux(new{catalogPhoto=new{ticket,status="missing"}});return;}
    browsingPhoto?.Cancel();
    browsingPhoto=CancellationTokenSource.CreateLinkedTokenSource(libraryLife.Token);
    _=FetchPhoto(key,"",browsingPhoto,false,ticket);
 }
 long photoRetry,manualAfter;
 object? photoReport;
 bool PhotoConnected=>Artwork.Key(ShownBuds.identity)&&(GenericMode||Buds.online);
 object Report(PhotoKey key,string pair,PhotoAnswer answer,int ticket=0){
    var p=answer.Photo;
    return new{ticket,pair,id=key.Model.Id,hex=Artwork.Colors.GetValueOrDefault(key.Tone)?.hex??"",
       status=answer.Status,source=p?.source??"",shade=Artwork.Colors.GetValueOrDefault(p?.tone??"")?.name??"",
       src=p==null?"":"data:image/png;base64,"+p.png};
 }
 void UpdateOnline(VisualMatch match,Appearance art){
    photoModel=match.item;
    string pair=ShownBuds.identity;
    string context=PhotoConnected?pair+"/"+match.item?.Id:"";
    if(previewContext!=context){previewPhoto?.Cancel();previewContext=context;}
    string hex=art.tint!=""?art.tint:match.shade?.hex??"";
    bool local=!GenericMode&&Buds.primary&&((hasBlack&&hex==Artwork.Colors["black"].hex)||(hasWhite&&hex==Artwork.Colors["white"].hex));
    var key=PhotoConnected&&art.style=="auto"&&art.form<0&&art.web&&(!local||art.preferWeb)?PhotoKey.From(match.item,hex):null;
    string id=key==null?"":context+"/"+key.Tone;
    if(id==autoPhotoId&&Now<photoRetry)return;
    if(id==""&&autoPhotoId==""&&photoReport==null)return;
    activePhoto?.Cancel();autoPhotoId=id;photoRetry=long.MaxValue;
    if(key==null){
       photoReport=null;SendAux(new{netArt=new{status="idle"}},true);return;
    }
    photoReport=Report(key,pair,new(null,"loading"));
    SendAux(new{netArt=photoReport},true);
    activePhoto=CancellationTokenSource.CreateLinkedTokenSource(libraryLife.Token);
    _=FetchPhoto(key,pair,activePhoto,false,0);
 }
 void TryPhoto(JsonElement msg){
    var pair=ShownBuds.identity;
    var ticket=msg.GetProperty("ticket").GetInt32();
    var key=PhotoKey.From(photoModel,msg.GetProperty("hex").GetString());
    if(!PhotoConnected||key==null||msg.GetProperty("pair").GetString()!=pair||msg.GetProperty("id").GetString()!=key.Model.Id){
       SendAux(new{photoTrial=new{ticket,status="changed"}});return;
    }
    if(Now<manualAfter){SendAux(new{photoTrial=new{ticket,status="wait"}});return;}
    manualAfter=Now+2000;
    previewPhoto?.Cancel();
    previewPhoto=CancellationTokenSource.CreateLinkedTokenSource(libraryLife.Token);
    _=FetchPhoto(key,pair,previewPhoto,true,ticket);
 }
 async Task FetchPhoto(PhotoKey key,string pair,CancellationTokenSource session,bool preview,int ticket){
    var ct=session.Token;
    try{
       PhotoAnswer result;
       try{
          if(!preview)await Task.Delay(320,ct);
          using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
          timeout.CancelAfter(TimeSpan.FromSeconds(23));
          result=await Task.Run(()=>catalogPhotos.Resolve(key,preview,timeout.Token),timeout.Token);
       }catch{result=new(null,"unavailable");}
       if(closed||ct.IsCancellationRequested)return;
       if(session==browsingPhoto){SendAux(new{catalogPhoto=Report(key,"",result,ticket)});return;}
       if(ShownBuds.identity!=pair||key.Model.Id!=photoModel?.Id)return;
       var report=Report(key,pair,result,ticket);
       if(preview){
          if(result.Status=="limited")manualAfter=Now+60000;
          SendAux(new{photoTrial=report});
       }else{
          if(result.Photo==null)photoRetry=Now+(result.Status is "unavailable" or "limited"?900000:21600000);
          photoReport=report;SendAux(new{netArt=report},true);
       }
    }finally{
       if(session==browsingPhoto)browsingPhoto=null;
       if(session==activePhoto)activePhoto=null;
       if(session==previewPhoto)previewPhoto=null;
       session.Dispose();
    }
 }
}
