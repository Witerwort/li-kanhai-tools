using System.Buffers.Binary;
using LiKanhaiTools;

if (args.Length is not (2 or 3))
    throw new ArgumentException("Expected: <pristine original EXE> <existing dual-hook EXE> [unsupported EXE].");

static int RvaOffset(byte[] data, int rva)
{
    var pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
    var count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
    var start = pe + 24 + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
    for (var i = 0; i < count; i++)
    {
        var section = start + 40 * i;
        var address = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section + 12));
        var size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section + 16));
        var raw = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(section + 20));
        if (address <= rva && rva < address + size) return raw + rva - address;
    }
    throw new InvalidDataException($"RVA 0x{rva:X} is not in a file-backed section.");
}
if (!File.Exists(Path.Combine(Environment.CurrentDirectory, "tests", "PatchTests.csproj")))
    throw new InvalidOperationException("Run the test from the repository root.");
var testDir = Path.Combine(Environment.CurrentDirectory, "tests", "tmp-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(testDir);
try
{
    var unpatched = Path.Combine(testDir, "SAN14PK_SC-unpatched.exe");
    var existing = Path.Combine(testDir, "SAN14PK_SC-existing-dual.exe");
    File.Copy(args[0], unpatched);
    File.Copy(args[1], existing);
    var original = File.ReadAllBytes(unpatched);
    var dual = File.ReadAllBytes(existing);

    // The shipped dual-hook EXE must be recognized even without a backup.
    if (!PatchService.Inspect(existing).StartsWith("已启用部队+城市")) throw new Exception("Existing dual hook detection failed");
    PatchService.Disable(existing);
    if (!File.ReadAllBytes(existing).SequenceEqual(original)) throw new Exception("Existing dual hook did not restore the original");
    PatchService.Enable(existing);
    if (!File.ReadAllBytes(existing).SequenceEqual(dual)) throw new Exception("Re-enabled EXE differs from shipped dual hook");

    // 1) 原版：启用 => 两个钩子；停用 => 完全还原
    if (!PatchService.Inspect(unpatched).StartsWith("未启用")) throw new Exception("Unpatched detection failed");
    PatchService.Enable(unpatched);
    if (!PatchService.Inspect(unpatched).StartsWith("已启用部队+城市")) throw new Exception("Enable detection failed");
    var enabled = File.ReadAllBytes(unpatched);
    if (!enabled.SequenceEqual(dual)) throw new Exception("Generated patch differs from shipped dual hook");
    PatchService.Disable(unpatched);
    if (!File.ReadAllBytes(unpatched).SequenceEqual(original)) throw new Exception("Round trip changed the original");

    // 2) 从双钩子副本中还原城市位，模拟旧版仅部队钩子。
    var legacyBytes = (byte[])dual.Clone();
    foreach (var (rva, length) in new[] { (0x15B8E6, 6), (0x123B3C0, 0x40) })
        Array.Copy(original, RvaOffset(original, rva), legacyBytes, RvaOffset(legacyBytes, rva), length);
    var legacy = Path.Combine(testDir, "SAN14PK_SC-unit-only.exe");
    File.WriteAllBytes(legacy, legacyBytes);
    var legacyMessage = PatchService.Inspect(legacy);
    if (!legacyMessage.Contains("缺少城市钩子")) throw new Exception("Unit-only detection failed: " + legacyMessage);
    PatchService.Enable(legacy);
    if (!PatchService.Inspect(legacy).StartsWith("已启用部队+城市")) throw new Exception("Upgrade detection failed");
    var upgraded = File.ReadAllBytes(legacy);
    if (!upgraded.SequenceEqual(dual)) throw new Exception("Unit-only upgrade differs from shipped dual hook");
    PatchService.Disable(legacy);
    if (!File.ReadAllBytes(legacy).SequenceEqual(original)) throw new Exception("Unit-only round trip changed the original");

    // 3) 被其它修改过的 EXE 必须拒绝
    var altered = (byte[])dual.Clone();
    altered[0x1000] ^= 1;
    File.WriteAllBytes(existing, altered);
    if (PatchService.Inspect(existing).StartsWith("已启用")) throw new Exception("Tampered EXE was accepted");
    try { PatchService.Disable(existing); throw new Exception("Unknown modification was accepted"); }
    catch (InvalidDataException) { }

    if (args.Length == 3)
    {
        // 2.7/2.8 的另一个版本：应在结构校验通过后同样可切换，并且能逐字节还原。
        var otherVersion = Path.Combine(testDir, "SAN14PK_SC-other-version.exe");
        File.Copy(args[2], otherVersion);
        var otherBefore = File.ReadAllBytes(otherVersion);
        var otherState = PatchService.InspectFeatures(otherVersion);
        if (otherState.Hook || otherState.Yangping) throw new Exception("Other version was not detected as clean");
        PatchService.Save(otherVersion, false, true, false, policy: false, gate: false);
        if (!YangpingPatch.IsApplied(File.ReadAllBytes(otherVersion))) throw new Exception("Other version yangping patch failed");
        PatchService.Save(otherVersion, true, true, false, policy: false, gate: false);
        PatchService.Save(otherVersion, false, false, false, policy: false, gate: false);
        if (!File.ReadAllBytes(otherVersion).SequenceEqual(otherBefore)) throw new Exception("Other version did not restore exactly");
        if (!File.Exists(otherVersion + ".siege-backup")) throw new Exception("Other version left no backup");
    }

    // 4) 梓潼屯兵修复：生成、结构校验、拒绝重复，以及三个开关的组合往返
    var yangpingExe = Path.Combine(testDir, "SAN14PK_SC-yangping.exe");
    File.Copy(args[0], yangpingExe);
    var pristineBytes = File.ReadAllBytes(yangpingExe);
    PatchService.Save(yangpingExe, false, true, false, policy: false, gate: false);
    var yangpingOnlyBytes = File.ReadAllBytes(yangpingExe);
    if (!YangpingPatch.IsApplied(yangpingOnlyBytes)) throw new Exception("Yangping patch was not applied");
    if (!PatchService.InspectFeatures(yangpingExe).Yangping) throw new Exception("Yangping state not detected");
    try { YangpingPatch.Apply(yangpingOnlyBytes); throw new Exception("Duplicate yangping patch was accepted"); }
    catch (InvalidDataException) { }
    PatchService.Save(yangpingExe, true, true, false, policy: false, gate: false);
    var bothYangping = File.ReadAllBytes(yangpingExe);
    if (bothYangping.SequenceEqual(yangpingOnlyBytes) || !YangpingPatch.IsApplied(bothYangping))
        throw new Exception("Hook + yangping combination failed");
    PatchService.Save(yangpingExe, true, false, false, policy: false, gate: false);
    if (!File.ReadAllBytes(yangpingExe).SequenceEqual(dual)) throw new Exception("Hook-only after yangping differs from shipped dual hook");
    PatchService.Save(yangpingExe, false, false, false, policy: false, gate: false);
    if (!File.ReadAllBytes(yangpingExe).SequenceEqual(pristineBytes)) throw new Exception("All-off after yangping did not restore original");
    if (!File.Exists(yangpingExe + ".siege-backup")) throw new Exception("Single backup missing");

    Console.WriteLine("PASS: existing dual hook, pristine parity, unit-only upgrade, exact restoration, tamper rejection, yangping patch + switch combinations, multi-version structure");
}
finally
{
    var absolute = Path.GetFullPath(testDir);
    var tempRoot = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "tests"));
    if (!absolute.StartsWith(tempRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory");
    Directory.Delete(absolute, recursive: true);
}

