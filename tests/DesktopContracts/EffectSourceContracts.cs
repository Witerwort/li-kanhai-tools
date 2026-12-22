using System.Text;
using LiKanhaiTools;
using QuhaiPersonalityEditor;
using Key = LiKanhaiTools.PersonalityEffectKey;

internal static class EffectSourceContracts
{
    private static readonly int[] Targets = [At(128, 2), At(158, 1), At(201, 1), At(239, 1)];

    private static int At(int trait, int position) =>
        PersonalityCodec.TableStart + trait * PersonalityCodec.RecordSize + PersonalityCodec.DataOffset +
        (position == 1 ? 4 : 7);

    internal static byte[] FixedData()
    {
        var bytes = new byte[Math.Max(TacticDataService.TableEnd,
            PersonalityCodec.TableStart + 259 * PersonalityCodec.RecordSize)];
        Encoding.ASCII.GetBytes(TacticDataService.HeaderMagic).CopyTo(bytes, 4);
        Encoding.Unicode.GetBytes("无效").CopyTo(bytes, PersonalityCodec.TableStart);
        Encoding.Unicode.GetBytes("扩展").CopyTo(bytes, PersonalityCodec.TableStart + 256 * PersonalityCodec.RecordSize);
        foreach (var at in Targets)
        {
            bytes[at] = 40;
            bytes[at + 1] = 1;
        }
        bytes[At(3, 2)] = 42;
        TacticDataService.WriteChecksum(bytes);
        return bytes;
    }

    private static string[] Names(params int[] holes)
    {
        var names = Enumerable.Range(0, 119).Select(i => $"样例效果{i}").ToArray();
        names[0] = "无";
        names[1] = "个性「莽撞」效果";
        names[2] = "个性「胆小」效果";
        names[3] = "个性「功名」效果";
        names[118] = "伪报成功机率增加";
        foreach (var id in holes) names[id] = "";
        return [.. names, "无", "部队", "我方邻接效果"];
    }

    internal static byte[] SampleIndex() => Indexed(Names(41, 42, 89, 105));
    internal static byte[] SampleIndex(params int[] slots) => Indexed(Names(slots));

    private static byte[] Indexed(string[] messages)
    {
        using var memory = new MemoryStream();
        using var writer = new BinaryWriter(memory);
        int offset = messages.Length * 4;
        byte[][] strings = messages.Select(s => Encoding.Unicode.GetBytes(s + "\0")).ToArray();
        int size = 24 + offset + strings.Sum(x => x.Length);
        memory.Position = 0x800;
        foreach (int v in new[] { 1, 12, 36 + size, 4, 36, size }) writer.Write(v);
        memory.Position = 0x830;
        writer.Write(0x00134c58);
        memory.Position = 0x838;
        writer.Write((ushort)messages.Length);
        writer.Write((ushort)4);
        memory.Position = 0x840;
        writer.Write(24);
        memory.Position = 0x848;
        foreach (var str in strings)
        {
            writer.Write(offset);
            offset += str.Length;
        }
        foreach (var str in strings) writer.Write(str);
        return memory.ToArray();
    }

    public static void Run(string parent, Action<bool, string> check)
    {
        var root = Directory.CreateDirectory(Path.Combine(parent, "source")).FullName;
        string shared = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName, "fixdataex.s14");
        byte[] source = FixedData();
        File.WriteAllBytes(shared, source);
        string exe = Path.Combine(root, "synthetic.dat");
        File.WriteAllBytes(exe, [1]);
        string first = Account(root, "A", 1, 89);
        string second = Account(root, "B", 2, 105);
        var approved = PersonalityEffectReferences.Accounts(root);
        var messages = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0001_SC")).FullName, "msgdata.bin");
        var rows = Names(40, 41, 42, 51, 89, 105);
        var primary = Indexed(["前置文本", .. rows]);
        var secondary = Indexed(["变长的前置文本", "再插入一条", .. Names(40, 41, 42, 52, 89, 105)]);
        try
        {
            PersonalityEffectReferences.Read(root, exe, approved);
            throw new InvalidOperationException("missing table accepted");
        }
        catch (Exception e) when (e is FileNotFoundException or InvalidDataException)
        {
            check(!string.IsNullOrEmpty(e.Message), "TC-F01-026 refuse missing table");
        }
        File.WriteAllBytes(messages, primary);
        var snapshot = PersonalityEffectReferences.Read(root, exe, approved);
        File.WriteAllBytes(messages, secondary);
        Invalid(() => snapshot.RequireCurrent(root, exe), check, "changed msgdata.bin");
        File.WriteAllBytes(messages, primary);
        snapshot.RequireCurrent(root, exe);
        var origin = EffectBindings.Empty;
        var percent = origin.Stage(null, 51, Key.PercentDamageReduction, origin, snapshot.Rows, false, snapshot.Table);
        snapshot.Validate(origin, percent);
        Invalid(() => snapshot.Validate(origin, percent.Stage(null, 41, Key.Range, origin, [], false, snapshot.Table)
            .Stage(null, 42, Key.MoraleOnHit, origin, [], false, snapshot.Table)), check, "late fixed 042");
        check(File.ReadAllBytes(shared).SequenceEqual(source), "TC-F01-029 no historical conversion on staging");
        var other = Directory.CreateDirectory(Path.Combine(parent, "other")).FullName;
        string host = Path.Combine(other, "synthetic.dat");
        File.WriteAllBytes(host, [1]);
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(other, "0010_SC")).FullName,
            "fixdataex.s14"), source);
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(other, "0001_SC")).FullName,
            "msgdata.bin"), secondary);
        Account(other, "A", 1, 89);
        var next = PersonalityEffectReferences.Read(other, host, PersonalityEffectReferences.Accounts(other));
        Invalid(() => snapshot.RequireCurrent(other, host), check, "crossed directory");
        var clean = EffectBindings.Empty;
        check(snapshot.Table.Count == 119 && snapshot.Table[51] == "" && snapshot.Table[52] == "样例效果52" &&
            next.Table[51] == "样例效果51" && next.Table[52] == "" && next.Table[56] == "样例效果56",
            "TC-F01-026 indexed names and shifted strings");
        check(clean.PendingSlots(clean, snapshot.Rows, snapshot.Table).SequenceEqual(new byte[] { 41, 51 }) &&
            clean.PendingSlots(clean, next.Rows, next.Table).SequenceEqual(new byte[] { 41, 52, 105 }),
            "TC-F01-026 pending follows directory");
        Account(other, "B", 2, 52);
        var occupied = PersonalityEffectReferences.Read(other, host, PersonalityEffectReferences.Accounts(other));
        check(clean.PendingSlots(clean, occupied.Rows, occupied.Table).SequenceEqual(new byte[] { 41, 105 }), "TC-F01-026 zero reference");
        Invalid(() => PersonalityEffectReferences.ParseTable(Indexed([.. rows, .. rows])), check, "ambiguous table");
        Invalid(() => PersonalityEffectReferences.ParseTable(primary[..^1]), check, "truncated file");
        foreach (var value in new[] { -1, int.MaxValue, 1, 0 })
        {
            var damaged = primary.ToArray();
            BitConverter.GetBytes(value).CopyTo(damaged, 0x848 + 53 * 4);
            Invalid(() => PersonalityEffectReferences.ParseTable(damaged), check, "invalid offset " + value);
        }
        var missing = rows.ToArray();
        missing[118] = "缺失尾标";
        Invalid(() => PersonalityEffectReferences.ParseTable(Indexed(missing)), check, "missing end");
        snapshot.VerifyProgram([1], [1]);
        Invalid(() => snapshot.VerifyProgram([2], [1]), check, "changed host");
        Invalid(() => snapshot.VerifyProgram([1], [2]), check, "changed backup");
        check(snapshot.AccountCount == 2 && snapshot.Rows.Count == 7, "F01 complete sources");
        check(snapshot.Rows.Count(PercentDamageTraitValues.IsHistorical) == 4, "F01 four historical positions");
        check(snapshot.Rows.Contains(new EffectReference(42, "固定", 3, "", 2, 0)), "F01 fixed second zero");
        check(snapshot.Rows.Any(x => x is { Slot: 105, Position: 2, Source: "自建 B", Value: 0 }),
            "F01 custom second zero");
        var empty = EffectBindings.Empty;
        snapshot.Validate(empty, empty.With(40, Key.PercentDamageReduction));
        foreach (byte slot in new byte[] { 42, 89, 105 })
        {
            var bound = empty.With(slot, PersonalityEffectDefinitions.FindDefault(slot)!.Key);
            Invalid(() => snapshot.Validate(empty, bound), check, "referenced add");
            Invalid(() => snapshot.Validate(bound, empty), check, "referenced removal");
        }
        Invalid(() => PersonalityEffectReferences.Read(root, exe, approved[..1]), check, "missing approval");
        Invalid(() => PersonalityEffectReferences.Read(root, first, approved), check, "different root");
        var state = new PatchService.FeatureState(false, false, false, false, false, "合成", SupportsEffects: true);
        check(state == state with { Detail = new string("合成".ToCharArray()) } &&
              state != state with { Effects = PersonalityEffects.Range } &&
              state != state with { SupportsEffects = false }, "F01 feature state comparison");
        var custom = File.ReadAllBytes(second);
        custom[52] = 40;
        File.WriteAllBytes(second, custom);
        Invalid(() => snapshot.Verify(root, exe, state, empty), check, "stale account content");
        var changed = PersonalityEffectReferences.Read(root, exe, approved);
        Invalid(() => changed.Validate(empty, empty.With(40, Key.PercentDamageReduction)), check, "custom 040");
        Account(root, "C", 2, 40);
        Invalid(() => PersonalityEffectReferences.Read(root, exe, approved), check, "new account");
        check(File.ReadAllBytes(shared).SequenceEqual(source), "F01 read-only inspection");
        Receipt(shared, source, check);
    }

    private static string Account(string root, string name, int position, byte slot)
    {
        var directory = Directory.CreateDirectory(Path.Combine(root, "Profile", name, "Saves"));
        var bytes = new byte[6300];
        for (int i = 0; i < bytes.Length; i += 63) bytes[i] = 2;
        bytes[1] = 3;
        bytes[2] = 1;
        bytes[3] = 65;
        bytes[position == 1 ? 49 : 52] = slot;
        string file = Path.Combine(directory.FullName, "editpersonalitySC.s14");
        File.WriteAllBytes(file, bytes);
        return file;
    }

    private static void Receipt(string path, byte[] source, Action<bool, string> check)
    {
        string marker = path + ".kanhai-040";
        void Require() => PercentDamageTraitValues.RequireReceipt(path);
        Invalid(Require, check, "missing receipt");
        foreach (var bad in new byte[][] { [], [16], [0, 1] })
        {
            File.WriteAllBytes(marker, bad);
            Invalid(Require, check, "bad receipt");
        }
        File.WriteAllBytes(marker, [0]);
        var undo = PercentDamageTraitValues.Apply(path, true)!;
        var expected = source.ToArray();
        foreach (int target in Targets) expected[target + 1] = 25;
        TacticDataService.WriteChecksum(expected);
        check(File.ReadAllBytes(path).SequenceEqual(expected) && File.ReadAllBytes(marker) is [15],
            "F01 convert only four positions");
        Require();
        var foreign = expected.ToArray();
        foreign[Targets[1] + 1] = 24;
        TacticDataService.WriteChecksum(foreign);
        File.WriteAllBytes(path, foreign);
        Invalid(Require, check, "changed percent value");
        Invalid(() => PercentDamageTraitValues.Apply(path, false), check, "protect changed percent value");
        check(File.ReadAllBytes(path).SequenceEqual(foreign) && File.ReadAllBytes(marker) is [15],
            "F01 preserve external modification");
        File.WriteAllBytes(path, expected);
        var redo = PercentDamageTraitValues.Apply(path, false)!;
        check(File.ReadAllBytes(path).SequenceEqual(source) && File.ReadAllBytes(marker) is [0], "F01 disable");
        redo();
        check(File.ReadAllBytes(path).SequenceEqual(expected) && File.ReadAllBytes(marker) is [15], "F01 undo disable");
        undo();
        check(File.ReadAllBytes(path).SequenceEqual(source) && File.ReadAllBytes(marker) is [0], "F01 undo enable");
    }

    private static void Invalid(Action action, Action<bool, string> check, string context)
    {
        try { action(); }
        catch (InvalidDataException error)
        {
            check(!string.IsNullOrWhiteSpace(error.Message), "F01 rejected " + context);
            return;
        }
        throw new InvalidOperationException("F01 accepted " + context);
    }
}
