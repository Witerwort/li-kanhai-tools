using System.Buffers.Binary;
using LiKanhaiTools;
using RulerSwitch;

internal static class OfficerDeleteContracts
{
    private const int Size = 1153, Prefix = 150 * Size;
    private const RosterKind Kind = RosterKind.CustomOfficer;

    public static void Run(Action<bool, string> check)
    {
        var root = TraitDeleteContracts.Fixture(officer: true);
        Console.WriteLine(root);
        TraitDeleteContracts.Confirm(check);
        Pending(check);
        foreach (var slot in new[] { 0, 74, 149 })
            foreach (var mode in new[] { "none", "target", "others", "multiple", "last" })
                Save(root, slot, mode, check);
        References(root, check);
    }

    private static void Pending(Action<bool, string> check)
    {
        var removal = new OfficerRemoval();
        foreach (var (id, offset) in new[] { (3000, 0), (3151, Prefix), (3002, 0), (3001, 1), (3001, -1) })
        {
            Reject(() => removal.Stage(id, offset), check, "invalid officer identity");
            check(!removal.Pending, "no deletion after wrong identity");
        }
        removal.Stage(3075, 74 * Size);
        check(removal.Pending && removal.Matches(3075, 74 * Size) &&
            !removal.Matches(3075, 0) && !removal.Matches(3001, 74 * Size), "stable identity");
        try { removal.Stage(3001, 0); throw new Exception("second pending officer"); }
        catch (InvalidOperationException) { check(removal.Matches(3075, 74 * Size), "first selection retained"); }
        removal.Undo();
        check(!removal.Pending && !removal.Matches(3075, 74 * Size), "withdraw pending removal");
    }

    private static void Reject(Action action, Action<bool, string> check, string label)
    {
        try { action(); throw new Exception("accepted " + label); }
        catch (InvalidDataException e) { check(!string.IsNullOrWhiteSpace(e.Message), label); }
    }

    private static byte[] Empty()
    {
        var bytes = new byte[Prefix];
        for (int at = 0; at < Prefix; at += Size)
        {
            bytes[at + 2] = 4;
            bytes.AsSpan(at + 0x6e, 5).Fill(50);
        }
        return bytes;
    }

    private static void Activate(byte[] bytes, int slot, string name)
    {
        int at = slot * Size;
        RosterDocument.PutWord(bytes, at, 3001 + slot);
        RosterDocument.PutText(bytes, at + 4, 18, name);
        bytes[at + 0x6e] = 98;
        bytes[at + Size - 1] = 77;
    }

    private static void Write(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        file.Write(bytes);
    }

    private static void Save(string root, int slot, string mode, Action<bool, string> check)
    {
        var file = Path.Combine(root, $"{slot}-{mode}.s14");
        int id = 3001 + slot, other = (slot + 1) % 150;
        var data = Empty();
        if (mode != "last")
            for (int i = 0; i < 150; i++) Activate(data, i, "同名");
        Activate(data, slot, slot == 74 ? "" : "同名");
        RosterDocument.PutWord(data, slot * Size + 0x43, 3001 + other);
        Write(file, data);
        RosterDocument Load() => new(file, Kind, requireExisting: true);
        var initial = Load();
        byte[] edited = initial.Data.ToArray();
        int[] heart = [10, -20, 0, 0, 20, 0, 10, -10, 10, 0, 10, -10];
        if (mode is "target" or "multiple" or "last") edited = initial.WriteCustomHeart(edited, id, RosterEdits.HeartDefaults());
        if (mode is "others" or "multiple") edited = initial.WriteCustomHeart(edited, 3001 + other, heart);
        if (edited.Length > Prefix) initial.Save(edited);
        var doc = Load();
        var row = doc.Entries().Single(e => e.Id == id);
        var before = doc.Data.ToArray();
        Write(file + ".before", before);
        Reject(() => doc.DeleteOfficer(row with { Offset = other * Size }), check, "wrong physical slot");
        Reject(() => doc.DeleteOfficer(row with { Id = 3001 + other }), check, "wrong id");
        doc.RequireOfficerUnreferenced(id);
        var prepared = doc.DeleteOfficer(row);
        check(doc.Data.SequenceEqual(before) && File.ReadAllBytes(file).SequenceEqual(before), "prepare only");
        var expected = data.ToArray();
        Empty().AsSpan(slot * Size, Size).CopyTo(expected.AsSpan(slot * Size));
        check(prepared.AsSpan(0, Prefix).SequenceEqual(expected), "only selected slot resets");
        int published = 0;
        var edits = new RosterEdits();
        string? Commit(Action guard, Action<byte[]> write) => edits.CommitOfficer(doc.Data, [],
            _ => doc.DeleteOfficer(row), guard, write, () => published++);
        foreach (var guardFails in new[] { true, false })
        {
            var message = Commit(() => { if (guardFails) throw new IOException("guard"); }, _ => throw new IOException("write"));
            check(message == (guardFails ? "guard" : "write") && published == 0 &&
                File.ReadAllBytes(file).SequenceEqual(before), "failed request does not publish");
        }
        Commit(() => { }, doc.Save);
        var after = Load();
        Write(file + ".after", after.Data);
        check(published == 1 && after.Data.AsSpan(0, Prefix).SequenceEqual(expected) &&
            !after.Entries().Any(e => e.Id == id) && after.Entries().Count() == (mode == "last" ? 0 : 149),
            "reopen unchanged neighbors");
        check(after.ReadCustomHeart(id) == null, "removed custom heart");
        if (mode is "others" or "multiple")
            check(after.Data.Length == Prefix + 28 && after.ReadCustomHeart(3001 + other)!.SequenceEqual(heart),
                "retained unrelated heart");
        else check(after.Data.Length == Prefix, "standard file after last removal");
        check(Commit(() => throw new Exception("repeat"), doc.Save)!.Contains("已保存") && published == 1,
            "duplicate save blocked");
        if (mode != "last")
        {
            var free = after.NewEntry();
            check(free.Id == id && free.Offset == slot * Size, "reused identity");
            var reuse = after.Data.ToArray();
            RosterDocument.PutWord(reuse, free.Offset, id);
            RosterDocument.PutText(reuse, free.Offset + 4, 18, "新人");
            after.Save(reuse);
            var created = Load();
            check(created.ReadCustomHeart(id) == null && created.Data[free.Offset + 0x6e] == 50 &&
                created.ReadWord(free.Offset + 0x43) == 0, "reused slot inherits no old fields");
        }
        Console.WriteLine($"PASS slot={slot} mode={mode}");
    }
    private static byte[] Scenario(bool referenced)
    {
        const int at = 0xabe8;
        var body = new byte[at + 363 * 1651 + 4];
        body[0] = 92;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(at - 4), 1651);
        body[^4] = 11;
        RosterDocument.PutWord(body, at + 0xce, 10);
        RosterDocument.PutWord(body, at + 0xd2, 3001);
        RosterDocument.PutWord(body, at + 0x118, 3001);
        if (referenced) RosterDocument.PutWord(body, at + 0x13e, 3001);
        var header = new byte[0x2f2];
        header[0] = 92;
        "SN14SCEXVER0001"u8.CopyTo(header.AsSpan(4));
        return [.. header, .. LwcCodec.Compress(body)];
    }

    private static void References(string root, Action<bool, string> check)
    {
        var shared = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName, "fixdataex.s14");
        var saves = Directory.CreateDirectory(Path.Combine(root, "Profile", "A", "Saves")).FullName;
        var file = Path.Combine(saves, "editdataexSC.s14");
        Write(shared, EffectSourceContracts.FixedData());
        var data = Empty();
        Activate(data, 0, "甲");
        Activate(data, 149, "");
        const int at = 149 * Size;
        RosterDocument.PutWord(data, at + 0x41, 3001);
        RosterDocument.PutWord(data, at + 0x49, 3001);
        Write(file, data);
        var source = new RosterSource(() => shared);
        RosterDocument Load() => new(file, Kind, requireExisting: true);
        var doc = Load();
        source.CheckOfficerRemoval(doc, 3001);
        var loaded = RosterLoader.Read(source, true, true, Path.Combine(root, "absent.s14"));
        check(loaded.Entries.Any(e => e.Id == 3150 && e.Name.Length == 0), "unnamed officer available for selection");
        check(doc.Data.SequenceEqual(data), "group numbers not references");
        foreach (int field in new[] { 0x43, 0x45, 0x47, 0x4b }.Concat(Enumerable.Range(0, 16).Select(i => 0x4e + i * 2)))
        {
            var linked = data.ToArray();
            RosterDocument.PutWord(linked, at + field, 3001);
            File.WriteAllBytes(file, linked);
            var current = Load();
            try { source.CheckOfficerRemoval(current, 3001); throw new Exception("missing reference " + field); }
            catch (InvalidDataException e)
            {
                check(e.Message.Contains("3150") && e.Message.Contains(file) &&
                    File.ReadAllBytes(file).SequenceEqual(linked), "reference in unnamed officer " + field);
            }
        }
        Reject(() => source.CheckOfficerRemoval(doc, 3001), check, "stale officer file");
        var live = File.ReadAllBytes(file);
        var row = doc.Entries().Single(e => e.Id == 3001);
        var error = new RosterEdits().CommitOfficer(doc.Data, [], _ => doc.DeleteOfficer(row), () => { },
            doc.Save, () => throw new Exception("unexpected publish"));
        check(!string.IsNullOrEmpty(error) && File.ReadAllBytes(file).SequenceEqual(live), "commit conflict protected");
        File.WriteAllBytes(file, data);
        var path = Path.Combine(root, "0010_SC", "scedaex001.s14");
        Write(path, Scenario(false));
        source.CheckOfficerRemoval(doc, 3001);
        var scenario = new RosterDocument(path, RosterKind.ScenarioOfficer, requireExisting: true);
        Reject(() => scenario.DeleteOfficer(scenario.Entries().Single()), check, "scenario cannot delete");
        File.WriteAllBytes(path, Scenario(true));
        Reject(() => source.CheckOfficerRemoval(doc, 3001), check, "scenario last hostility slot");
        File.WriteAllBytes(path, [1]);
        Reject(() => source.CheckOfficerRemoval(doc, 3001), check, "invalid scenario");
        File.Delete(path);
        var manual = Path.Combine(root, "outside.s14");
        Write(manual, Scenario(true));
        source.OfficersChanged(manual);
        Reject(() => source.CheckOfficerRemoval(doc, 3001), check, "manual scenario");
        var switched = new RosterSource(() => shared);
        switched.ConfigureFiles(null, Directory.CreateDirectory(Path.Combine(root, "other")).FullName);
        Reject(() => switched.CheckOfficerRemoval(doc, 3001), check, "profile switched");
        check(File.ReadAllBytes(file).SequenceEqual(data), "reference scan preserves file");
    }
}
