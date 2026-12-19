using LiKanhaiTools;
using RulerSwitch;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Numerics;

if(args[0]=="--upgrade-only")
{
 var upgradeChange=MufuDataService.Apply(Path.GetFullPath(args[1]),true);
 Console.WriteLine(upgradeChange.Message);return;
}
if(args[0]=="--install")
{
 string game=Path.GetFullPath(args[1]);string asset=Path.Combine(AppContext.BaseDirectory,"version-dll-assets");Directory.CreateDirectory(asset);File.Copy(args[2],Path.Combine(asset,"version.dll"),true);
 var changeInstalled=MufuDataService.Apply(game,true);
 try { VersionDllService.Set(game,VersionDllService.IsMonitorEnabled(game),VersionDllService.IsPolicyEnabled(game),VersionDllService.LoadWeights(game),VersionDllService.IsHeartEnabled(game),VersionDllService.IsYangpingEnabled(game),VersionDllService.IsFakeNewsEnabled(game),VersionDllService.LoadFakeNewsPoints(game),true); }
 catch {changeInstalled.Rollback();throw;}
 Console.WriteLine(changeInstalled.Message);return;
}
string source=args[0],root=Path.GetFullPath(args[1]);Directory.CreateDirectory(Path.Combine(root,"0010_SC"));
var files=Directory.GetFiles(Path.Combine(source,"0010_SC"),"scedaex*.s14");
foreach(var file in files)File.Copy(file,Path.Combine(root,"0010_SC",Path.GetFileName(file)),true);
File.Copy(Path.Combine(source,"0010_SC","fixdataex.s14.before-shengong-policy"),Path.Combine(root,"0010_SC","fixdataex.s14"),true);
string shared=Path.Combine(root,"0010_SC","fixdataex.s14");
var baseline=Directory.GetFiles(Path.Combine(root,"0010_SC"),"*.s14").ToDictionary(f => Path.GetFileName(f) ?? throw new InvalidDataException("缺少剧本文件名"), File.ReadAllBytes);
var change=MufuDataService.Apply(root,true);
Console.WriteLine(change.Message);
foreach(string path in Directory.GetFiles(Path.Combine(root,"0010_SC"),"scedaex*.s14"))
{
 var body=LwcCodec.Decompress(File.ReadAllBytes(path).AsSpan(0x2f2));var before=LwcCodec.Decompress(baseline[Path.GetFileName(path)].AsSpan(0x2f2));
 var allowed=new HashSet<int>();
 foreach(var officer in MufuDataService.Officers){
  var matches=Enumerable.Range(1,1650).Select(i=>0xabe8+i*363).Where(at=>Encoding.Unicode.GetString(before,at,18).Split('\0')[0]+Encoding.Unicode.GetString(before,at+18,18).Split('\0')[0]==officer.Name).ToArray();
  if(matches.Length==0)continue;int at=matches.Single();int oldPolicy=before[at+0x108];
  if(baseline["fixdataex.s14"][0x3aac2+oldPolicy*0x94+0x90]!=4)continue;
  allowed.Add(at+0x108);allowed.Add(at+0x164);if(body[at+0x108]!=58||body[at+0x164]!=officer.Level)throw new Exception("Officer patch mismatch");
 }

 if(before.Where((b,i)=>b!=body[i]&&!allowed.Contains(i)).Any())throw new Exception("Unrelated body changed");
}
var enabled=File.ReadAllBytes(shared);if(!enabled.AsSpan(0x3aac2+50*0x94+0x88,7).SequenceEqual(new byte[]{37,38,39,40,41,42,43}))throw new Exception("P50 missing E43");
// Simulate an already enabled 1.1.12 install with the previous description.
const string oldDescription="依Lv减免成本（1：政90减1；4：政85减2；7：政80减3），最低1，君主军师除外。";
int p58=0x3aac2+58*0x94,e43=0x4f2d5+43*0x86;
byte[] oldText=new byte[92];Encoding.Unicode.GetBytes(oldDescription+"\0").CopyTo(oldText,0);
oldText.CopyTo(enabled,p58+44);oldText.CopyTo(enabled,e43+22);
int legacySum=enabled.Skip(0x2f2).Sum(x=>(int)x)&65535;
BinaryPrimitives.WriteUInt32LittleEndian(enabled.AsSpan(0x1cf),(uint)BigInteger.ModPow(legacySum,0xaa4d601,0x3fde03a3));File.WriteAllBytes(shared,enabled);
string manifestPath=Path.Combine(root,"幕府协同备份","manifest.json");
var legacy=JsonSerializer.Deserialize<MufuDataService.Manifest>(File.ReadAllText(manifestPath))!;
var legacyEntries=legacy.Files.Select(entry=>entry.Relative=="0010_SC/fixdataex.s14"?entry with {Fields=entry.Fields.Select(field=>field.Offset==p58||field.Offset==e43?field with {After=Convert.ToHexString(enabled.AsSpan(field.Offset,field.Offset==p58?0x94:0x86))}:field).ToList()}:entry).ToList();
File.WriteAllText(manifestPath,JsonSerializer.Serialize(legacy with {Files=legacyEntries}));
MufuDataService.Apply(root,true);
var upgraded=File.ReadAllBytes(shared);
if(!Encoding.Unicode.GetString(upgraded,p58+44,92).StartsWith("5级政80起减1")||!Encoding.Unicode.GetString(upgraded,e43+22,92).StartsWith("5级政80起减1"))throw new Exception("Installed description migration failed");
MufuDataService.Apply(root,true);MufuDataService.Apply(root,false);
foreach(var file in baseline){var actual=File.ReadAllBytes(Path.Combine(root,"0010_SC",file.Key!));if(file.Key!.StartsWith("scedaex")){if(!LwcCodec.Decompress(actual.AsSpan(0x2f2)).SequenceEqual(LwcCodec.Decompress(file.Value.AsSpan(0x2f2))))throw new Exception("Body restore failed");}else if(!actual.SequenceEqual(file.Value))throw new Exception("Shared restore failed");}
MufuDataService.Apply(root,true);
// Edit unrelated portrait byte in one scenario while extension is enabled.
var sample=Path.Combine(root,"0010_SC",Path.GetFileName(files[0]));var disk=File.ReadAllBytes(sample);var body2=LwcCodec.Decompress(disk.AsSpan(0x2f2));body2[0xabe8+22*363+0xcc]^=1;
byte[] changed=disk[..0x2f2].Concat(LwcCodec.Compress(body2)).ToArray();int sum=changed.Skip(0x2f2).Sum(x=>(int)x)&65535;BinaryPrimitives.WriteUInt32LittleEndian(changed.AsSpan(0x1cf),(uint)BigInteger.ModPow(sum,0xaa4d601,0x3fde03a3));File.WriteAllBytes(sample,changed);
MufuDataService.Apply(root,false);if(LwcCodec.Decompress(File.ReadAllBytes(sample).AsSpan(0x2f2))[0xabe8+22*363+0xcc]!=body2[0xabe8+22*363+0xcc])throw new Exception("Unrelated edit lost");
MufuDataService.Apply(root,true);var beforeConflict=File.ReadAllBytes(shared);var tamper=File.ReadAllBytes(sample);var b3=LwcCodec.Decompress(tamper.AsSpan(0x2f2));b3[0xabe8+22*363+0x108]=1;var encoded=tamper[..0x2f2].Concat(LwcCodec.Compress(b3)).ToArray();sum=encoded.Skip(0x2f2).Sum(x=>(int)x)&65535;BinaryPrimitives.WriteUInt32LittleEndian(encoded.AsSpan(0x1cf),(uint)BigInteger.ModPow(sum,0xaa4d601,0x3fde03a3));File.WriteAllBytes(sample,encoded);
bool rejected=false;try{MufuDataService.Apply(root,false);}catch(IOException){rejected=true;}if(!rejected||!File.ReadAllBytes(shared).SequenceEqual(beforeConflict))throw new Exception("Conflict was not atomic");
Console.WriteLine($"PASS: {files.Length} scenarios, all20 officers, P50/E43, checksums, repeated enable, selective restore, unrelated edit preservation, conflict before any write");
// Migrate the exact earlier P58/E43 trial while preserving the unrelated P57.
string migration=Path.Combine(root,"trial-migration");Directory.CreateDirectory(Path.Combine(migration,"0010_SC"));
File.Copy(Path.Combine(source,"0010_SC","fixdataex.s14"),Path.Combine(migration,"0010_SC","fixdataex.s14"),true);
File.Copy(files.Single(f=>Path.GetFileName(f)=="scedaex01.s14"),Path.Combine(migration,"0010_SC","scedaex01.s14"),true);
var trial=File.ReadAllBytes(Path.Combine(migration,"0010_SC","fixdataex.s14"));
MufuDataService.Apply(migration,true);MufuDataService.Apply(migration,false);
var restoredTrial=File.ReadAllBytes(Path.Combine(migration,"0010_SC","fixdataex.s14"));
if(Encoding.Unicode.GetString(restoredTrial,0x3aac2+58*0x94,12).Split('\0')[0]!="政策")throw new Exception("Trial definition was not migrated to clean off state");
if(!trial.AsSpan(0x3aac2+57*0x94,0x94).SequenceEqual(restoredTrial.AsSpan(0x3aac2+57*0x94,0x94)))throw new Exception("Unrelated P57 trial changed");
Console.WriteLine("PASS: trial migration; P58/E43 restore to placeholders; unrelated P57 preserved");
