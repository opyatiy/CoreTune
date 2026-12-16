using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using System.Text.Json;

namespace CoreTune;

static class PhotoPixels {
 // Decode only bounded raster images. Remote files are never sent directly to the WebView.
 public static async Task<byte[]> Thumbnail(byte[] data,CancellationToken ct){
    if(data.Length is <40 or >4500000)throw new InvalidDataException();
    Guid codec=data.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})?BitmapDecoder.PngDecoderId:
       data[0]==255&&data[1]==216&&data[2]==255?BitmapDecoder.JpegDecoderId:
       data.AsSpan(0,4).SequenceEqual("RIFF"u8)&&data.AsSpan(8,4).SequenceEqual("WEBP"u8)?BitmapDecoder.WebpDecoderId:throw new InvalidDataException();
    using var input=new InMemoryRandomAccessStream();
    using(var writer=new DataWriter(input)){writer.WriteBytes(data);await writer.StoreAsync().AsTask(ct);writer.DetachStream();}
    input.Seek(0);
    var decoder=await BitmapDecoder.CreateAsync(codec,input).AsTask(ct);
    uint w=decoder.PixelWidth,h=decoder.PixelHeight;
    if(w is <120 or >6000||h is <120 or >6000||w*h>16000000||w>3*h||h>3*w||decoder.FrameCount!=1)throw new InvalidDataException();
    double scale=Math.Min(1,640d/Math.Max(w,h));
    w=(uint)Math.Round(w*scale);h=(uint)Math.Round(h*scale);
    var transform=new BitmapTransform{ScaledWidth=w,ScaledHeight=h,InterpolationMode=BitmapInterpolationMode.Fant};
    var pixels=await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Straight,transform,ExifOrientationMode.IgnoreExifOrientation,ColorManagementMode.DoNotColorManage).AsTask(ct);
    var bytes=pixels.DetachPixelData();
    if(bytes.Length!=4*w*h)throw new InvalidDataException();
    ClearBackdrop(bytes,(int)w,(int)h);
    ct.ThrowIfCancellationRequested();
    using var result=new InMemoryRandomAccessStream();
    var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,result).AsTask(ct);
    encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Straight,w,h,96,96,bytes);
    await encoder.FlushAsync().AsTask(ct);
    if(result.Size>PictureVault.Limit)throw new InvalidDataException();
    result.Seek(0);
    using var reader=new DataReader(result);
    await reader.LoadAsync((uint)result.Size).AsTask(ct);
    var raw=new byte[result.Size];reader.ReadBytes(raw);
    if(!PictureVault.IsPng(raw))throw new InvalidDataException();
    return raw;
 }
 // Only remove a uniform paper-white background connected to the outside of a packshot.
 // Keep original alpha, lifestyle photographs, and nearly all-white frames intact.
 internal static void ClearBackdrop(byte[] pixels,int w,int h){
    int n=w*h;
    bool Paper(int i)=>pixels[i*4]>=249&&pixels[i*4+1]>=249&&pixels[i*4+2]>=249;
    for(int i=0;i<n;i++)if(pixels[i*4+3]<255)return;
    var seen=new bool[n];var q=new int[n];int count=0;
    void Visit(int i){if(!seen[i]&&Paper(i)){q[count++]=i;seen[i]=true;}}
    for(int x=0;x<w;x++){Visit(x);Visit(n-w+x);}
    for(int y=1;y<h-1;y++){Visit(y*w);Visit(y*w+w-1);}
    if(count<(w+h-2)*1.95)return;
    for(int i=0;i<count;i++){
       var j=q[i];if(j%w!=0)Visit(j-1);if(j%w<w-1)Visit(j+1);
       if(j>=w)Visit(j-w);if(j<n-w)Visit(j+w);
    }
    if(count<n*.12||count>n*.94)return;
    for(int i=0;i<count;i++)pixels[q[i]*4+3]=0;
 }
}

sealed class PhotoCache(string root){
 readonly string folder=Path.Combine(root,"OnlinePhotos");
 readonly SemaphoreSlim gate=new(1,1);
 string FilePath(PhotoKey key)=>Path.Combine(folder,key.Hash+".json");
 public ProductPhoto? Read(PhotoKey key){
    try{
       string path=FilePath(key);
       if(new FileInfo(path).Length>3100000)return null;
       var pic=JsonSerializer.Deserialize<ProductPhoto>(File.ReadAllText(path));
       if(pic==null||key.Tone!=""&&pic.tone!=key.Tone||pic.tone!=""&&!Artwork.Colors.ContainsKey(pic.tone)||
          !(PhotoCatalog.Shops(key.Model.brand).Contains(pic.source)||PhotoCatalog.Official(key)?.Host==pic.source)||
          !PictureVault.IsPng(Convert.FromBase64String(pic.png)))return null;
       return pic;
    }catch{return null;}
 }
 public void Write(PhotoKey key,ProductPhoto photo){
    Directory.CreateDirectory(folder);
    Settings.Write(FilePath(key),JsonSerializer.Serialize(photo));
    foreach(var old in new DirectoryInfo(folder).GetFiles("*.json").Where(f=>f.Name.Length==69&&f.Name[..64].All(char.IsAsciiHexDigit))
          .OrderByDescending(f=>f.LastWriteTimeUtc).Skip(40)){
       if(old.FullName!=FilePath(key))old.Delete();
    }
 }
 public async Task<PhotoAnswer> Resolve(PhotoKey key,bool refresh,CancellationToken ct,Func<PhotoKey,CancellationToken,Task<PhotoAnswer>>? get=null){
    await gate.WaitAsync(ct);
    try{
       if(!refresh&&Read(key) is {} prior)return new(prior,"cached");
       var answer=await (get??PhotoCatalog.Find)(key,ct);
       ct.ThrowIfCancellationRequested();
       if(answer.Photo!=null){
          try{Write(key,answer.Photo);}catch{return answer with{Status="memory"};}
       }
       return answer;
    }finally{gate.Release();}
 }
}
