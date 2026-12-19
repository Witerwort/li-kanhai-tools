using LiKanhaiTools;
if (args.Length == 4 && args[0] == "--test-custom-officer-selection")
{
    string fixture = Path.GetFullPath(args[3]);
    byte[] game = File.ReadAllBytes(args[1]);
    byte[] gameBackup = File.ReadAllBytes(args[2]);
    if (File.Exists(fixture) || File.Exists(fixture + ".siege-backup"))
        throw new IOException("Choose an unused offline fixture path.");
    File.WriteAllBytes(fixture, game);
    File.WriteAllBytes(fixture + ".siege-backup", gameBackup);
    try
    {
        var baseline = PatchService.InspectFeatures(fixture);
        if (!baseline.SupportsEffects || baseline.Effects.HasFlag(PersonalityEffects.CustomOfficerSelection))
            throw new Exception("Expected a compatible game fixture without the new selection switch.");
        void Set(PersonalityEffects effects) => PatchService.Save(fixture, baseline.Hook, baseline.Yangping,
            baseline.Heart, baseline.Policy, baseline.Gate, baseline.Tooltip, effects);
        var desired = baseline.Effects | PersonalityEffects.CustomOfficerSelection;
        Set(desired);
        if (PatchService.InspectFeatures(fixture).Effects != desired)
            throw new Exception("Selection patch did not round-trip alongside the original effects.");
        byte[] enabled = File.ReadAllBytes(fixture);
        if (game.Zip(enabled).Count(pair => pair.First != pair.Second) > 49 || enabled.Length != game.Length)
            throw new Exception("Selection enable rewrote more than its two patch sites.");
        Set(baseline.Effects);
        if (!File.ReadAllBytes(fixture).AsSpan().SequenceEqual(game))
            throw new Exception("Selection disable did not restore the exact original state.");
        Set(PersonalityEffects.CustomOfficerSelection);
        if (PatchService.InspectFeatures(fixture).Effects != PersonalityEffects.CustomOfficerSelection)
            throw new Exception("Selection-only mode unexpectedly enabled an existing effect.");
        Set(baseline.Effects);
        if (!File.ReadAllBytes(fixture).AsSpan().SequenceEqual(game))
            throw new Exception("Selection-only mode failed to restore the previous state.");
        Console.WriteLine("PASS: selection-only, coexistence, and byte-identical restore");
    }
    finally
    {
        File.Delete(fixture);
        File.Delete(fixture + ".siege-backup");
    }
    return;
}
if (args.Length == 2 && args[0] == "--check-battlefield-exe")
{
    if (BattlefieldCompatibility.Issue(args[1]) is string issue) throw new Exception(issue);
    Console.WriteLine("PASS: all battlefield entries match the selected SC executable");
    return;
}
if(args.Length==2&&args[0]=="--test-dll-switches"){
 var assetDir=Path.Combine(AppContext.BaseDirectory,"version-dll-assets");Directory.CreateDirectory(assetDir);File.Copy(args[1],Path.Combine(assetDir,"version.dll"),true);
 File.Copy(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1]))!, "speed-battle.dll"),
    Path.Combine(assetDir,"speed-battle.dll"),true);
 var fixtureRoot=Path.GetFullPath("outputs/dll-switch-tests/"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(fixtureRoot);
 var prior=new byte[]{1,3,7,9};
 for(int mask=0;mask<1024;mask++){
  var dir=Path.Combine(fixtureRoot,mask.ToString());Directory.CreateDirectory(dir);var dll=Path.Combine(dir,"version.dll");File.WriteAllBytes(dll,prior);
  var weights=VersionDllService.DefaultWeights.ToDictionary(x=>x.Key,x=>x.Value);weights[10]=17;weights[43]=11;
  bool monitor=(mask&1)!=0,policy=(mask&2)!=0,heart=(mask&4)!=0,yp=(mask&8)!=0;
  bool mufu=(mask&32)!=0;bool fake=(mask&16)!=0;int[] points=[2,12,30,47,65,90];
  bool succession=(mask&64)!=0;
  bool speedFour=(mask&128)!=0, damageRepair=(mask&256)!=0, gateGarrison=(mask&512)!=0;
  File.WriteAllText(Path.Combine(dir,"battle-phase.ini"), "[BattlePhase]\nTailTicks=19\n");
  bool battlefield = (mask & 1) == 0 && (mask & 2) != 0;
  VersionDllService.Set(dir,monitor,policy,weights,heart,yp,fake,points,mufu,succession,speedFour,damageRepair,gateGarrison,battlefield);
  if (VersionDllService.IsBattlefieldEnabled(dir) != battlefield) throw new Exception("Battlefield flag roundtrip failed");
  if(VersionDllService.IsSpeedFourEnabled(dir)!=speedFour||VersionDllService.IsDamageRepairEnabled(dir)!=damageRepair)
    throw new Exception($"Independent battle flags failed: {mask}");
  if(!File.ReadAllText(Path.Combine(dir,"battle-phase.ini")).Contains("TailTicks=19"))
    throw new Exception("Existing tail tuning was changed");
  if(speedFour||damageRepair){
    if(!File.ReadAllBytes(dll).SequenceEqual(File.ReadAllBytes(Path.Combine(assetDir,"speed-battle.dll")))
       ||!File.ReadAllBytes(Path.Combine(dir,"kanhai_version_original.dll")).SequenceEqual(File.ReadAllBytes(args[1])))
       throw new Exception("Missing companion or incorrect battle DLL");
  }
  if(VersionDllService.IsGateGarrisonEnabled(dir)!=gateGarrison)throw new Exception("Gate garrison flag roundtrip failed");
  if(VersionDllService.IsCustomSuccessionEnabled(dir)!=succession)throw new Exception("Succession flag roundtrip failed");
  if(VersionDllService.IsMufuEnabled(dir)!=mufu)throw new Exception("Independent mufu flag roundtrip failed");
  if(VersionDllService.LoadWeights(dir)[43]!=11)throw new Exception("E43 weight roundtrip failed");
  if(VersionDllService.IsFakeNewsEnabled(dir)!=fake||!VersionDllService.LoadFakeNewsPoints(dir).SequenceEqual(points))throw new Exception("Fake news roundtrip failed");
  if(VersionDllService.IsInstalled(dir)!=(mask!=0)||VersionDllService.IsMonitorEnabled(dir)!=monitor||VersionDllService.IsPolicyEnabled(dir)!=policy||VersionDllService.IsHeartEnabled(dir)!=heart||VersionDllService.IsYangpingEnabled(dir)!=yp)throw new Exception($"DLL toggle matrix failed: {mask}");
  VersionDllService.Set(dir,false,false,null,false,false);
  if(VersionDllService.IsSpeedFourEnabled(dir)||VersionDllService.IsDamageRepairEnabled(dir)||VersionDllService.IsGateGarrisonEnabled(dir)||VersionDllService.IsBattlefieldEnabled(dir))throw new Exception("Runtime flags not reset");
  if(!File.ReadAllBytes(dll).SequenceEqual(prior)||VersionDllService.LoadWeights(dir)[10]!=17)throw new Exception("Backup restoration or weight preservation failed");
 }
 var battlefieldRoot = Path.Combine(fixtureRoot, "battlefield-only");
 Directory.CreateDirectory(battlefieldRoot);
 var battlefieldDll = Path.Combine(battlefieldRoot, "version.dll");
 File.WriteAllBytes(battlefieldDll, prior);
 if (VersionDllService.IsBattlefieldEnabled(battlefieldRoot)) throw new Exception("Battlefield must default off");
 VersionDllService.Set(battlefieldRoot, false, false, battlefieldAI: true);
 if (!VersionDllService.IsBattlefieldEnabled(battlefieldRoot) || !VersionDllService.IsInstalled(battlefieldRoot))
     throw new Exception("Battlefield alone did not install the core");
 VersionDllService.Set(battlefieldRoot, false, false);
 if (VersionDllService.IsBattlefieldEnabled(battlefieldRoot) || !File.ReadAllBytes(battlefieldDll).SequenceEqual(prior))
     throw new Exception("Battlefield alone did not restore the previous DLL");
 // Persisted character data must survive all-features-off, including the DLL's reader.
 var savedRoot=Path.Combine(fixtureRoot,"saved-hearts");Directory.CreateDirectory(savedRoot);
 File.WriteAllBytes(Path.Combine(savedRoot,"version.dll"),prior);
 VersionDllService.Set(savedRoot,false,false,null,true);
 var profile=Path.Combine(savedRoot,"Profile","fixture","Saves");Directory.CreateDirectory(profile);
 var characterPath=Path.Combine(profile,"editdataexSC.s14");
 var characterBytes=new byte[172950+28];new byte[]{75,72,72,69,65,82,84,1}.CopyTo(characterBytes,172950);
 characterBytes[172958]=1;characterBytes[172960]=1;
 File.WriteAllBytes(characterPath,characterBytes);
 VersionDllService.Set(savedRoot,false,false,null,false);
 if(!VersionDllService.IsInstalled(savedRoot)||VersionDllService.IsHeartEnabled(savedRoot)||!VersionDllService.HasSavedHearts(savedRoot))throw new Exception("Disabled heart must retain storage-only DLL");
 if(!File.ReadAllBytes(characterPath).SequenceEqual(characterBytes)||!File.ReadAllBytes(Path.Combine(savedRoot,"version.dll.kanhai-backup")).SequenceEqual(prior))throw new Exception("Switch-off mutated saved characters or backup");
 using(var config=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(savedRoot,"kanhai-policy.json"))))
  if(config.RootElement.GetProperty("randomHeart").GetBoolean()||!config.RootElement.GetProperty("heartStorage").GetBoolean())throw new Exception("Storage-only flags inconsistent");
 VersionDllService.Set(savedRoot,false,false,null,true);
 if(!VersionDllService.IsHeartEnabled(savedRoot)||!File.ReadAllBytes(characterPath).SequenceEqual(characterBytes))throw new Exception("Re-enable lost saved hearts");
 var siblingRoot=Path.Combine(fixtureRoot,"sibling-scope");Directory.CreateDirectory(Path.Combine(siblingRoot,"test-copy","Profile","fixture","Saves"));
 File.WriteAllBytes(Path.Combine(siblingRoot,"test-copy","Profile","fixture","Saves","editdataexSC.s14"),characterBytes);
 if(VersionDllService.HasSavedHearts(siblingRoot))throw new Exception("Nested test installation incorrectly retained main DLL");
 Console.WriteLine("PASS: all 1024 DLL configurations, curves, backup restoration, weights, storage-only disable/re-enable and Profile isolation");return;
}
if(args.Length==2&&args[0]=="--export-runtime"){
 Directory.CreateDirectory(args[1]);
 var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
 var heart=(byte[])typeof(HeartPatch).GetField("Code",flags)!.GetValue(null)!;
 File.WriteAllBytes(Path.Combine(args[1],"heart.bin"),heart);
 var method=typeof(YangpingPatch).GetMethod("BuildThunk",flags)!;
 for(int k=0;k<2;k++)File.WriteAllBytes(Path.Combine(args[1],$"yangping{k}.bin"),(byte[])method.Invoke(null,new object[]{k,0})!);
 return;
}
var root=Path.GetFullPath("outputs/feature-regression");Directory.CreateDirectory(root);
var input=args[0];var backup=args[1];var original=File.ReadAllBytes(backup);
var actual=File.ReadAllBytes(input);
if(args.Length>2){
 var expectedTooltip=File.ReadAllBytes(args[2]);
 if(!AbilityTooltipPatch.Apply(original).SequenceEqual(expectedTooltip))
  throw new Exception("Tooltip patch differs from the game-tested isolated EXE");
}
Console.WriteLine("Actual: "+PatchService.InspectFeatures(input));
foreach(var y in new[]{false,true})foreach(var h in new[]{false,true}){
 var bytes=original;if(y)bytes=YangpingPatch.Apply(bytes);if(h)bytes=HeartPatch.Apply(bytes);
 var f=Path.Combine(root,$"y{y}-h{h}.exe");File.WriteAllBytes(f,bytes);File.WriteAllBytes(f+".siege-backup",original);
 Console.WriteLine($"y={y} h={h} len={bytes.Length} equalsActual={actual.SequenceEqual(bytes)} state={PatchService.InspectFeatures(f)}");
 var state=PatchService.InspectFeatures(f);
 if(state.Yangping!=y||state.Heart!=h||state.Detail.Contains("不匹配"))throw new Exception("Feature recognition regression");
}
var scratch=Path.Combine(root,"roundtrip.exe");
File.WriteAllBytes(scratch,original);File.WriteAllBytes(scratch+".siege-backup",original);
for(int mask=0;mask<64;mask++){
 bool hook=(mask&1)!=0,y=(mask&2)!=0,h=(mask&4)!=0,p=(mask&8)!=0,g=(mask&16)!=0,t=(mask&32)!=0;
 PatchService.Save(scratch,hook,y,h,p,g,t);
 var state=PatchService.InspectFeatures(scratch);
 if(state.Hook!=hook||state.Yangping!=y||state.Heart!=h||state.Policy!=p||state.Gate!=g||state.Tooltip!=t||state.Detail.Contains("不匹配"))throw new Exception($"Combination {mask} failed: {state}");
}
PatchService.Save(scratch,false,false,false,false,false);
if(!File.ReadAllBytes(scratch).SequenceEqual(original))throw new Exception("All-off exact restore failed");
var tampered=HeartPatch.Apply(YangpingPatch.Apply(original));tampered[0x1000]^=1;File.WriteAllBytes(scratch,tampered);
if(!PatchService.InspectFeatures(scratch).Detail.Contains("不匹配"))throw new Exception("Unrelated tamper accepted");
File.Copy(input,scratch,true);PatchService.Save(scratch,false,false,false,false,false);
if(!File.ReadAllBytes(scratch).SequenceEqual(original))throw new Exception("Actual legacy EXE migration restore failed");
Console.WriteLine("PASS: 64 feature combinations including tooltip protection, exact all-off restore, unrelated tamper rejection");

