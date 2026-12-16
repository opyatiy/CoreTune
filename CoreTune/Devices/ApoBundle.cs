using System.IO.Compression;
using System.Security.Cryptography;
using System.Diagnostics;

namespace CoreTune;

static class ApoBundle {
 internal const string Installer="EqualizerAPO-x64-1.4.2.exe";
 internal const string Archive="CoreTune-4.3-sources.zip";
 internal const string SetupHash="7403BE7427BBE1936A40DDED082829B6E217FC4F5990FEE5CBA501F0AE055AFA";
 const string SourceHash="BACD5C78BE71F3AAAB010684AB39F0E5C1BBB45FCD75CBB92C103A145A731DC4";
 static Stream Resource(string name)=>typeof(ApoBundle).Assembly.GetManifestResourceStream("CoreTune."+name)??throw new InvalidDataException();
 public static readonly bool Included=typeof(ApoBundle).Assembly.GetManifestResourceInfo("CoreTune.ApoSetup")!=null;

 public static void Check(Stream data,string expected){
    if(!Convert.ToHexString(SHA256.HashData(data)).Equals(expected,StringComparison.OrdinalIgnoreCase))
       throw new InvalidDataException("SHA-256");
 }
 public static void Verify(){
    if(!Included)throw new InvalidDataException();
    using var setup=Resource("ApoSetup");
    Check(setup,SetupHash);
    using var source=Resource("Sources");
    using var zip=new ZipArchive(source);
    using var upstream=zip.GetEntry("EqualizerAPO-src-1.4.2.zip")!.Open();
    Check(upstream,SourceHash);
    foreach(var item in new[]{"CoreTune/CoreTune.csproj","CoreTune/Devices/ApoBundle.cs","Tools/bundle.py","LICENSE","NOTICES.txt","EqualizerAPO-License.txt","dotnet/THIRD-PARTY-NOTICES.TXT"})
       if(zip.GetEntry(item)==null)throw new InvalidDataException(item);
 }
 public static async Task Export(string file){
    using var source=Resource("Sources");
    using var target=new FileStream(file,FileMode.Create,FileAccess.Write,FileShare.None);
    await source.CopyToAsync(target);
 }
 public static async Task<int> Run(string? selector){
    // Neither command paths nor arguments are supplied by the page. Only the
    // original setup or an installed device selector may prompt for elevation.
    DirectoryInfo? temp=null;
    try{
       if(selector==null){
          temp=Directory.CreateTempSubdirectory("CoreTune-");
          var path=Path.Combine(temp.FullName,Installer);
          using(var bytes=Resource("ApoSetup"))
          using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
             await bytes.CopyToAsync(output);
          using var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
          Check(locked,SetupHash);
          return await Launch(path);
       }
       return await Launch(selector);
    }finally{
       if(temp!=null)try{File.Delete(Path.Combine(temp.FullName,Installer));temp.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}
    }
 }
 static async Task<int> Launch(string file){
    using var p=Process.Start(new ProcessStartInfo(file){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(file)!})??throw new IOException();
    await p.WaitForExitAsync();
    return p.ExitCode;
 }
}
