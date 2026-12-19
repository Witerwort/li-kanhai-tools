using System.Net.Http;
using System.IO;
using System.IO.Compression;
using LiKanhaiTools;
using System.Text.Json;
if(args.Length==1 && args[0]=="--online"){
 if(await UpdateService.CheckAsync() is not null)throw new Exception("Current revision incorrectly offers an update");
 Console.WriteLine("PASS .NET production HTTPS check identifies 1.1.13 as current");return;
}
bool sameVolumeOnly = args is ["--same-volume-only"];
var root=Path.GetFullPath("outputs/updater-tests/"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
void Assert(bool value,string reason){if(!value)throw new Exception(reason);}
void Write(string path,string value){Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,value);}
string Package(string name){
 var p=Path.Combine(root,name);
 foreach(var file in new[]{"🌰看海工具.exe","version-dll-assets/version.dll","features/bili/B站今日牢房查询.exe","features/records/WarRecordSystem.exe","features/records/engine/WarRecordEngine.exe","features/bili/_internal/python314.dll","features/records/_internal/python314.dll","features/records/engine/_internal/python314.dll"})
  Write(Path.Combine(p,file),"new");
 return p;
}
var cleanupId=Guid.NewGuid().ToString("N");
var cleanupRoot=Path.Combine(root,"cleanup-install");
var download=Path.Combine(cleanupRoot,".update-downloads",cleanupId);
Write(Path.Combine(download,"release.zip"),"archive");
Write(Path.Combine(download,"package/file"),"extracted");
Write(Path.Combine(download,"helper.exe"),"helper");
var heldCleanup=new FileStream(Path.Combine(download,"helper.exe"),FileMode.Open,FileAccess.Read,FileShare.None);
UpdateService.MarkCompleted(cleanupRoot,download);
var clean=Task.Run(()=>UpdateService.CleanupCompletedDownloads(cleanupRoot,TimeSpan.FromSeconds(5)));
await Task.Delay(500);Assert(!clean.IsCompleted,"cleanup must wait for active helper");
heldCleanup.Dispose();await clean;
Assert(!Directory.Exists(download),"completed downloads not removed");
var outside=Path.Combine(root,Guid.NewGuid().ToString("N"));Write(Path.Combine(outside,"keep"),"safe");
Write(Path.Combine(cleanupRoot,".update-downloads",Path.GetFileName(outside)+".completed"),outside);
UpdateService.CleanupCompletedDownloads(cleanupRoot,TimeSpan.Zero);
Assert(File.Exists(Path.Combine(outside,"keep")),"cleanup deleted an unrelated path");
Console.WriteLine("PASS cleanup removes completed archive/package/helper after release and rejects unrelated paths");
var previousBundle=Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
try
{
 Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR",download);
 var restart=UpdateService.RestartInfo(root);
 Assert(!restart.UseShellExecute && !restart.Environment.ContainsKey("DOTNET_BUNDLE_EXTRACT_BASE_DIR"),"restart inherited disposable helper runtime");
 Console.WriteLine("PASS restarted tool is isolated from disposable helper runtime");
}
finally{Environment.SetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR",previousBundle);}
var valid=JsonSerializer.Serialize(new UpdateRelease("1.1.13",2026110503,UpdateService.ReleaseOrigin+"test/test.zip",new string('a',64),100,"test"));
Assert(UpdateService.ParseRelease(valid).Version=="1.1.13","manifest parse");
using (var signing=System.Security.Cryptography.RSA.Create(2048)){
 var payload=System.Text.Encoding.UTF8.GetBytes(valid);
 var signature=signing.SignData(payload,System.Security.Cryptography.HashAlgorithmName.SHA256,System.Security.Cryptography.RSASignaturePadding.Pkcs1);
 var key=Convert.ToBase64String(signing.ExportSubjectPublicKeyInfo());
 string Envelope()=>JsonSerializer.Serialize(new {payload,signature});
 Assert(UpdateService.ParseSignedRelease(Envelope(),key).Version=="1.1.13","valid signature rejected");
 payload[0]^=1;
 try {UpdateService.ParseSignedRelease(Envelope(),key);throw new Exception("tampered manifest accepted");}
 catch(InvalidDataException){}
 Console.WriteLine("PASS signed update manifest and tamper rejection");
}
var release=UpdateService.ParseRelease(valid);
var mirror=UpdateService.ReadMirrorOrigin("https://updates.example.test")!;
foreach(var unsafeOrigin in new[]{"http://updates.example.test", "https://user@updates.example.test", "https://updates.example.test/path", "https://updates.example.test:444"})
 Assert(UpdateService.ReadMirrorOrigin(unsafeOrigin) is null,"invalid mirror origin accepted");
foreach(var mode in new[]{"ok","403","bad-json","redirect","wrong-size"}){
 var handler=new MirrorHandler(valid,mode);
 using var client=new HttpClient(handler);
 var actual=await UpdateService.ReadAvailableReleaseAsync(client,mirror);
 Assert(actual.Url==release.Url && handler.Requests[0].Host==mirror.Host,"mirror manifest not preferred");
 Assert(handler.Requests.Count==(mode is "403" or "bad-json" or "redirect" ? 2 : 1),"manifest fallback mismatch");
 handler.Requests.Clear();
 using var response=await UpdateService.OpenPackageAsync(actual,mirror,client,CancellationToken.None);
 Assert(handler.Requests[0].AbsolutePath=="/downloads/test.zip","mirror package path");
 Assert(handler.Requests.Count==(mode is "403" or "redirect" or "wrong-size" ? 2 : 1),"package fallback mismatch");
}
Console.WriteLine("PASS mirror priority, HTTPS origin validation, invalid manifest and HTTP fallback, rejected mirror redirect and size mismatch");

var preferencesRoot = Path.Combine(root, "synthetic-preferences");
var preferencesPath = Path.Combine(preferencesRoot, "update-settings.json");
Write(preferencesPath, """{"other":{"flag":true,"numbers":[3,5]},"IgnoredVersion":"0.0"}""");
UpdatePreferences.Ignore(release, preferencesRoot);
using (var doc = JsonDocument.Parse(File.ReadAllText(preferencesPath)))
{
    var other = doc.RootElement.GetProperty("other");
    Assert(other.GetProperty("flag").GetBoolean() && other.GetProperty("numbers")[1].GetInt32() == 5 &&
        UpdatePreferences.Load(preferencesRoot).Ignores(release), "U8 unknown settings lost");
}
foreach (string bad in new[] { "{broken", "null", "[]", "7", """{"IgnoredVersion":[]}""", """{"IgnoredVersion":5}""", """{"IgnoredVersion":{"unexpected":1}}""" })
{
    Write(preferencesPath, bad);
    byte[] before = File.ReadAllBytes(preferencesPath);
    bool rejected = false;
    try { UpdatePreferences.Ignore(release, preferencesRoot); }
    catch (Exception e) when (e is JsonException or InvalidDataException) { rejected = true; }
    Assert(rejected && File.ReadAllBytes(preferencesPath).SequenceEqual(before)
        && Directory.GetFiles(preferencesRoot).Length == 1, "U8 invalid settings changed");
}
Console.WriteLine("PASS U8 preserved nested preferences and rejected seven malformed settings");
UpdatePreferences.Ignore(release,root);
Assert(UpdatePreferences.Load(root).Ignores(release),"ignored version not persisted");
Assert(UpdatePreferences.Load(root).Ignores(release with { Revision = release.Revision+1 }),"same version revision must stay ignored");
Assert(!UpdatePreferences.Load(root).Ignores(release with { Version = "1.1.14" }),"future version was ignored");

try {UpdateService.ParseRelease(valid.Replace("https://github.com","https://bad.example"));throw new Exception("foreign URL accepted");}catch(InvalidDataException){}
Assert(UpdateService.ManifestUrl=="https://witerwort.github.io/li-miaomiao-tools/updates/kanhai.json","incorrect Pages manifest URL");
var sourceUri=new Uri(UpdateService.ReleaseOrigin+"test/test.zip");
foreach(var badUrl in new[]{"http://github.com/Witerwort/li-miaomiao-tools/releases/download/test/test.zip","https://github.com/other/repo/releases/download/test/test.zip","https://github.com.evil.test/Witerwort/li-miaomiao-tools/releases/download/test/test.zip","https://example.com/file.zip"})
 Assert(!UpdateService.IsReleaseUrl(new Uri(badUrl)),"unsafe package URL accepted");
Assert(!UpdateService.IsDownloadRedirect(new Uri("https://release-assets.githubusercontent.com.evil.test/file")),"unsafe redirect accepted");
using(var client=new HttpClient(new RedirectHandler(false)))
using(var response=await UpdateService.OpenDownloadAsync(sourceUri,CancellationToken.None,client))
 Assert(await response.Content.ReadAsStringAsync()=="package","GitHub redirect failed");
foreach(var mode in new[]{"untrusted","loop","downgrade"})
{
 using var client=new HttpClient(new RedirectHandler(true,mode));
 try {using var response=await UpdateService.OpenDownloadAsync(sourceUri,CancellationToken.None,client);throw new Exception("bad redirect accepted");}catch(InvalidDataException){}
}
Console.WriteLine("PASS new Pages manifest, repository restriction, GitHub asset redirect, malicious redirect/downgrade/loop rejection");
var install=Path.Combine(root,"install");Write(Path.Combine(install,"🌰看海工具.exe"),"old");
Write(Path.Combine(install,"kanhai-config.json"),"{}");
UpdatePreferences.Ignore(release,install);
Write(Path.Combine(install,"features/records/data/test.db"),"data");
Write(Path.Combine(install,"features/records/_internal/stale.dll"),"stale");
Write(Path.Combine(install,"features/records/_internal/main_app_config.json"),"private");
var p=Package("package");
var zip=Path.Combine(root,"valid.zip");
ZipFile.CreateFromDirectory(p,zip);
var wrapped=Path.Combine(root,"wrapped.zip");
using(var z=ZipFile.Open(wrapped,ZipArchiveMode.Create))
 foreach(var f in Directory.GetFiles(p,"*",SearchOption.AllDirectories))
  z.CreateEntryFromFile(f,"栗子看海工具/"+Path.GetRelativePath(p,f).Replace(Path.DirectorySeparatorChar,'/'));
var extracted=Path.Combine(root,"extracted");
UpdateService.ExtractPackage(wrapped,extracted);
UpdateService.ApplyPackage(extracted,install);
Assert(File.ReadAllText(Path.Combine(install,"🌰看海工具.exe"))=="new","host update");
Assert(File.ReadAllText(Path.Combine(install,"features/records/data/test.db"))=="data","database preserve");
Assert(File.ReadAllText(Path.Combine(install,"kanhai-config.json"))=="{}","config preserve");
Assert(UpdatePreferences.Load(install).Ignores(release),"update preferences overwritten");
Assert(!File.Exists(Path.Combine(install,"features/records/_internal/stale.dll")),"stale runtime retained");
Assert(File.ReadAllText(Path.Combine(install,"features/records/_internal/main_app_config.json"))=="private","private preferences lost");
// A process may exit before antivirus/image handles release its executable.
var lockedHost=Path.Combine(install,"🌰看海工具.exe");
var transient=Package("transient-lock-package");
var held=new FileStream(lockedHost,FileMode.Open,FileAccess.Read,FileShare.None);
var updating=Task.Run(()=>UpdateService.ApplyPackage(transient,install,sharingTimeout:TimeSpan.FromSeconds(5)));
await Task.Delay(600);
Assert(!updating.IsCompleted,"transient lock did not wait");
held.Dispose();
await updating;
Assert(File.ReadAllText(lockedHost)=="new","transient lock update failed");
var permanent=Package("permanent-lock-package");
Write(Path.Combine(permanent,"🌰看海工具.exe"),"must-not-apply");
using(var locked=new FileStream(lockedHost,FileMode.Open,FileAccess.Read,FileShare.None))
{
 try{UpdateService.ApplyPackage(permanent,install,sharingTimeout:TimeSpan.FromMilliseconds(200));throw new Exception("permanent lock accepted");}
 catch(IOException e){Assert(e.Message.Contains("持续被占用"),"lock error lacks recovery instructions");}
}
Assert(File.ReadAllText(lockedHost)=="new","locked update modified host");
Assert(File.ReadAllText(Path.Combine(install,"features/records/_internal/main_app_config.json"))=="private","locked update modified preferences");
Console.WriteLine("PASS transient executable lock waits and succeeds; persistent lock leaves original installation intact");
var crossPackage=Path.Combine(Path.GetTempPath(),"KanhaiUpdate",Guid.NewGuid().ToString("N"));
bool crossVolume = !Path.GetPathRoot(crossPackage)!.Equals(Path.GetPathRoot(install),StringComparison.OrdinalIgnoreCase);
try
{
 Directory.CreateDirectory(crossPackage);
 var crossSource=Package("cross-source");
 foreach(var f in Directory.GetFiles(crossSource,"*",SearchOption.AllDirectories))Write(Path.Combine(crossPackage,Path.GetRelativePath(crossSource,f)),File.ReadAllText(f));
 if (sameVolumeOnly) Assert(!crossVolume, "same-volume fixture requires one drive");
 else Assert(crossVolume, "cross-volume test requires distinct drives");
 UpdateService.ApplyPackage(crossPackage,install);
 Assert(File.ReadAllText(lockedHost)=="new","temporary package host");
 Assert(File.Exists(Path.Combine(crossPackage,"features/records/_internal/python314.dll")),"package consumed by update");
 UpdateService.MarkCompleted(install,crossPackage);
 UpdateService.CleanupCompletedDownloads(install,TimeSpan.FromSeconds(1));
 Assert(!Directory.Exists(crossPackage),"legacy temporary update leftovers retained");
 Console.WriteLine(crossVolume ? "PASS cross-volume temporary package and cleanup" :
     "PASS same-volume temporary package and cleanup only");
}
finally{if(Directory.Exists(crossPackage))Directory.Delete(crossPackage,true);}
var fail=Package("fail-package");Write(Path.Combine(fail,"🌰看海工具.exe"),"newer");Write(Path.Combine(fail,"zzblocked/child"),"file");
Write(Path.Combine(install,"zzblocked"),"block");
try {UpdateService.ApplyPackage(fail,install);throw new Exception("failure not triggered");}catch(IOException){}
Assert(File.ReadAllText(Path.Combine(install,"features/records/_internal/main_app_config.json"))=="private","rollback runtime");
Assert(File.ReadAllText(Path.Combine(install,"🌰看海工具.exe"))=="new","rollback host");
foreach(var bad in new[]{"栗子看海工具/../../escape","栗子看海工具/kanhai-config.json","栗子看海工具/update-settings.json","栗子看海工具/../escape"}){
 var path=Path.Combine(root,Guid.NewGuid()+".zip");
 using(var z=ZipFile.Open(path,ZipArchiveMode.Create)){using var writer=new StreamWriter(z.CreateEntry(bad).Open());writer.Write("bad");}
 try{UpdateService.ExtractPackage(path,Path.Combine(root,Guid.NewGuid().ToString()));throw new Exception("bad package accepted");}catch(InvalidDataException){}
}
Console.WriteLine("PASS manifest validation, package structure, path traversal, protected data, runtime replacement, rollback and preference preservation");
NativeLayoutTests.Run();
Console.WriteLine("PASS 1.2 发布链：旧契约包/原生包/桥接包/旧→新迁移/必备文件/损坏包/回滚/降级");

if(args.Length==1 && !sameVolumeOnly){
 var real=Path.Combine(root,"real-package");
 UpdateService.ExtractPackage(args[0],real);
 UpdateService.ApplyPackage(real,install);
 Assert(File.ReadAllText(Path.Combine(install,"features/records/data/test.db"))=="data","real package database preserve");
 Assert(File.ReadAllText(Path.Combine(install,"features/records/_internal/main_app_config.json"))=="private","real package preference preserve");
 Console.WriteLine("PASS real release extraction, full install and retained user data");
}

sealed class RedirectHandler(bool invalid, string mode="untrusted") : HttpMessageHandler
{
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
 {
  if(request.RequestUri!.Host=="release-assets.githubusercontent.com")return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new StringContent("package")});
  var location=invalid?(mode=="loop"?request.RequestUri.AbsoluteUri:mode=="downgrade"?"http://release-assets.githubusercontent.com/file":"https://evil.example/file"):"https://release-assets.githubusercontent.com/file?signature=test";
  var response=new HttpResponseMessage(System.Net.HttpStatusCode.Found);response.Headers.Location=new Uri(location);return Task.FromResult(response);
 }
}

sealed class MirrorHandler(string manifest,string mode) : HttpMessageHandler
{
 public List<Uri> Requests { get; } = [];
 protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
 {
  var url=request.RequestUri!;
  Requests.Add(url);
  bool mirror=url.Host=="updates.example.test";
  if(mirror && mode=="403")return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
  if(mirror && mode=="redirect"){
   var redirect=new HttpResponseMessage(System.Net.HttpStatusCode.Found);
   redirect.Headers.Location=new Uri("https://untrusted.example/test.zip");
   return Task.FromResult(redirect);
  }
  HttpContent content=url.AbsolutePath.EndsWith(".json")
   ? new StringContent(mirror && mode=="bad-json" ? "invalid" : manifest)
   : new ByteArrayContent(new byte[mirror && mode=="wrong-size" ? 99 : 100]);
  return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=content});
 }
}
