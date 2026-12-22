using System.Buffers.Binary;
using LiKanhaiTools;
using RulerSwitch;
using QuhaiPersonalityEditor;

internal static class TraitDeleteContracts
{
    public static void Run(Action<bool, string> check)
    {
        var root = Fixture();
        Console.WriteLine(root);
        Confirm(check);
        Draft(check);
        foreach (int fixedCount in new[] { 256, 259 })
        foreach (int slot in new[] { 0, 47, 99 })
            Save(root, fixedCount, slot, check);
        Exhausted(root, check);
        References(root, check);
        FirstCreation(root, 256, check);
        FirstCreation(root, 259, check);
    }

    internal static string Fixture(bool officer = false)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        string? checks = null;
        for (; dir != null; dir = dir.Parent)
        {
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked parent.");
            if (dir.FullName.EndsWith(@"\outputs\dev\栗子看海工具\2.0.1\checks", StringComparison.OrdinalIgnoreCase))
                checks = dir.FullName;
        }
        var fixtures = new DirectoryInfo(Path.Combine(checks ?? throw new IOException("Outside checks."), "fixtures"));
        if (!fixtures.Exists || fixtures.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unsafe fixtures.");
        string name = (officer ? "officer-delete-" : "trait-delete-") + Guid.NewGuid().ToString("N");
        if (fixtures.EnumerateFileSystemInfos(name).Any()) throw new IOException("Existing fixture.");
        var output = fixtures.CreateSubdirectory(name);
        if (output.Attributes.HasFlag(FileAttributes.ReparsePoint) || output.EnumerateFileSystemInfos().Any())
            throw new IOException("Unsafe destination.");
        return output.FullName;
    }

    internal static void Confirm(Action<bool, string> check)
    {
        for (int i = 0; i < 32; i++)
        {
            int reads = 0, prompts = 0;
            bool ok = RosterEdits.ConfirmDelete((i & 1) == 0, (i & 2) != 0,
                () => (i & (++reads == 1 ? 4 : 16)) == 0, () => { prompts++; return (i & 8) == 0; });
            check(ok == (i == 0) && prompts == ((i & 7) == 0 ? 1 : 0) &&
                reads == ((i & 3) != 0 ? 0 : (i & 15) == 0 ? 2 : 1), "confirm, cancel, revalidate " + i);
        }
    }

    private static byte[] Table(params (int Slot, int Id)[] records)
    {
        byte[] data = new byte[6300];
        for (int i = 0; i < 100; i++) data[i * 63] = 2;
        foreach (var (slot, id) in records)
        {
            int at = slot * 63;
            data[at + 1] = (byte)(id - 256);
            data[at + 2] = 1;
            RosterDocument.PutText(data, at + 3, 12, "同名");
            data[at + 62] = (byte)(slot + 1);
        }
        return data;
    }

    public static void Load27(Action<bool, string> check)
    {
        string root = Fixture();
        Console.WriteLine(root);
        string shared = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName, "fixdataex.s14");
        string saves = Directory.CreateDirectory(Path.Combine(root, "Profile", "sample", "Saves")).FullName;
        string path = Path.Combine(saves, "editpersonalitySC.s14");
        string exe = Path.Combine(root, "SAN14PK_SC曲海金戈简中版.exe");
        byte[] Sample(string relative, string digest)
        {
            string sample = Path.GetFullPath(Path.Combine(root, "..", relative));
            if (File.GetAttributes(Path.GetDirectoryName(sample)!).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(sample).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked fixture.");
            var bytes = File.ReadAllBytes(sample);
            check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) == digest, relative);
            return bytes;
        }
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidDataException e) { check(e.Message.Length != 0, label); return; }
            throw new InvalidOperationException("Accepted " + label);
        }
        var previous = Sample("gate-launch-te/fixture.dat.siege-backup",
            "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B");
        var newer = Sample("custom-traits-28-te/first.dat",
            "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9");
        var fixedBytes = EffectSourceContracts.FixedData();
        foreach (var (id, name) in new[] { (256, "淑范"), (257, "清白"), (258, "怖慑") })
            RosterDocument.PutText(fixedBytes, PersonalityCodec.TableStart + id * PersonalityCodec.RecordSize, 12, name);
        fixedBytes[PersonalityCodec.TableStart + 256 * PersonalityCodec.RecordSize + PersonalityCodec.DataOffset + 4] = 89;
        TacticDataService.WriteChecksum(fixedBytes);
        Write(shared, fixedBytes);
        var original = Table(Enumerable.Range(0, 9).Select(i => (i, 256 + i)).ToArray());
        original[52] = 105;
        Write(path, original);
        Write(Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0001_SC")).FullName, "msgdata.bin"),
            EffectSourceContracts.SampleIndex());
        Write(exe, previous);
        try
        {
            Exercise27(root, shared, saves, path, exe, original, fixedBytes, newer, check, Reject);
            var broken = Sample("gate-launch-te/fixture.dat",
                "0ED1FBBA539DC4DE2E9CA072F489725089EF611AE4231ECA21415BC2DA8CE502");
            File.WriteAllBytes(exe, PatchService.PlanGateRepair(broken, previous));
            File.WriteAllBytes(path, original);
            string backup = exe + ".siege-backup";
            Write(backup, previous);
            try
            {
                var files = new RosterSource(() => shared, () => exe);
                files.ConfigureFiles(shared, saves);
                var loaded = RosterLoader.Read(files.Snapshot(), false, true, "");
                check(loaded.Entries.Length == 9, "manual 2.7 with matching backup");
                File.WriteAllBytes(backup, newer);
                Reject(() => RosterLoader.Read(files, false, true, ""), "mismatched backup");
                var edit = original.ToArray();
                edit[53]++;
                Reject(() => loaded.Current.Save(edit), "backup changed before edit");
                check(File.ReadAllBytes(path).SequenceEqual(original), "backup rejection leaves original untouched");
                bool allow = false;
                int changes = 0;
                files.CanChange += () => allow;
                files.Changed += () => changes++;
                check(!files.CanChangeConfiguredRoot(), "manual source blocks host change with unsaved edits");
                allow = true;
                check(files.CanChangeConfiguredRoot(), "manual source accepts host change after edits are resolved");
                files.ConfiguredRootChanged();
                check(changes == 1 && files.Shared == shared, "refresh manual source exactly once after host change");
            }
            finally { File.Delete(backup); }
        }
        finally { File.Delete(exe); }
    }

    private static void Exercise27(string root, string shared, string saves, string path, string exe,
        byte[] original, byte[] fixedBytes, byte[] newer, Action<bool, string> check, Action<Action, string> reject)
    {
        string selected = exe;
        var source = new RosterSource(() => shared, () => selected);
        var frozen = source.Snapshot();
        selected = Path.Combine(root, "unknown.dat");
        Write(selected, [1]);
        RosterLoader.Snapshot Read(RosterSource files) => RosterLoader.Read(files, false, true, "");
        reject(() => Read(source.Snapshot()), "unknown host");
        var legacy = (RosterSource)Activator.CreateInstance(typeof(RosterSource), (Func<string>)(() => shared))!;
        reject(() => Read(legacy), "no host, legacy RosterUi constructor");
        reject(() => Read(new RosterSource(() => shared,
            () => Path.GetFullPath(Path.Combine(root, "../gate-launch-te/fixture.dat.siege-backup")))), "foreign host");
        var other = Directory.CreateDirectory(Path.Combine(root, "manual")).FullName;
        Write(Path.Combine(other, "editpersonalitySC.s14"), original);
        var manual = new RosterSource(() => shared, () => exe);
        manual.ConfigureFiles(null, other);
        reject(() => Read(manual.Snapshot()), "foreign account");

        var result = Read(frozen);
        check(result.Entries.Select(e => e.Id).SequenceEqual(Enumerable.Range(256, 9)), "TC-F08-001 load all nine");
        var doc = result.Current;
        check(result.Fixed.FixedPersonalityCount == 259 && doc.FixedPersonalityCount == 256 &&
            doc.Data.SequenceEqual(original), "separate fixed and custom boundaries, preserve bytes");
        var officers = Officers(true);
        RosterDocument.PutWord(officers, 0x73, 256);
        RosterDocument.PutWord(officers, 0x75, 265);
        Write(Path.Combine(saves, "editdataexSC.s14"), officers);
        var officerView = RosterLoader.Read(frozen, true, true, "");
        check(officerView.Warning == null && officerView.Personalities.Where(e => e.Id >= 256)
            .Select(e => (e.Id, e.Name)).SequenceEqual(Enumerable.Range(256, 9).Select(id => (id, "同名"))),
            "F09 unique custom names");
        var references = PersonalityEffectReferences.Read(root, exe, PersonalityEffectReferences.Accounts(root));
        check(references.Rows.Contains(new EffectReference(89, "固定", 256, "淑范", 1, 0)) &&
            references.Rows.Contains(new EffectReference(105, "自建 sample", 256, "同名", 2, 0)), "F01 both references");
        reject(() => frozen.CheckTraitRemoval(doc, [256]), "referenced 256");
        var next = doc.NewTrait(frozen.ReferencedTraits(doc));
        check(next.Id == 266 && next.Offset == 9 * 63, "skip referenced 265");
        var draft = new TraitDraft();
        draft.Reset(doc.Data);
        draft.Create(next.Offset, next.Id);
        RosterDocument.PutText(draft.Buffer, next.Offset + 3, 12, "新");
        draft.Buffer[53] = 17;
        frozen.CheckTraitRemoval(doc, [next.Id]);
        doc.Save(draft.Snapshot());
        var after = Read(frozen);
        var expected = Table(Enumerable.Range(0, 9).Select(i => (i, 256 + i)).ToArray());
        expected[52] = 105;
        expected[53] = 17;
        expected[9 * 63 + 1] = 10;
        expected[9 * 63 + 2] = 1;
        RosterDocument.PutText(expected, 9 * 63 + 3, 12, "新");
        check(after.Entries.Length == 10 && after.Entries.Last() is { Id: 266, Name: "新" } &&
            after.Current.Data.SequenceEqual(expected) && File.ReadAllBytes(shared).SequenceEqual(fixedBytes),
            "isolated edit and add, read back exact byte differences");
        foreach (var invalid in new[] { Table((0, 256), (1, 256)), Table((0, 356)), original[..^1] })
        {
            File.WriteAllBytes(path, invalid);
            reject(() => Read(frozen), "duplicate, invalid ID or truncation");
        }
        File.WriteAllBytes(path, expected);
        var edit = expected.ToArray();
        edit[53]++;
        var alternate = fixedBytes.ToArray();
        Array.Clear(alternate, PersonalityCodec.TableStart + 256 * PersonalityCodec.RecordSize, 12);
        TacticDataService.WriteChecksum(alternate);
        File.WriteAllBytes(shared, alternate);
        reject(() => after.Current.Save(edit), "shared table changed before edit");
        File.WriteAllBytes(shared, fixedBytes);
        File.WriteAllBytes(exe, newer);
        reject(() => frozen.CheckTraitRemoval(after.Current, [266]), "host changed after load");
        reject(() => after.Current.Save(edit), "host changed before edit");
        reject(() => Read(frozen), "2.8 reserved IDs");
        check(File.ReadAllBytes(path).SequenceEqual(expected), "failure leaves bytes intact");
        File.WriteAllBytes(path, Table((0, 259)));
        check(Read(frozen).Current.NewEntry().Id == 260, "2.8 legal range");
    }

    private static void Draft(Action<bool, string> check)
    {
        var original = Table((0, 355), (17, 270), (99, 259));
        var d = new TraitDraft();
        d.Reset(original);
        d.Buffer[50] = 9;
        d.Buffer[17 * 63 + 50] = 11;
        var expected = d.Snapshot();
        d.Delete(original, 0, 355, false);
        d.Delete(original, 17 * 63, 270, false);
        d.Buffer[99 * 63 + 50] = expected[99 * 63 + 50] = 91;
        check(d.DeletedIds.Order().SequenceEqual(new[] { 270, 355 }) && d.Buffer[50] == original[50],
            "stored removal drops edits only for selected record");
        check(d.UndoDelete() == 270 && d.Buffer[2] == 0 && d.Buffer[17 * 63 + 50] == 11, "undo second");
        check(d.UndoDelete() == 355 && d.Buffer.SequenceEqual(expected), "undo preserves later edits");
        try { d.UndoDelete(); throw new Exception("empty undo"); } catch (InvalidOperationException) { }
        d.Delete(original, 0, 355, false);
        var once = d.Snapshot();
        d.Create(63, 271);
        d.Buffer[63 + 3] = 33;
        d.Delete(original, 63, 271, true);
        check(d.Buffer.SequenceEqual(once) && d.DeletedIds.Single() == 355, "pending creation withdrawal");
        foreach (var (at, id, pending) in new[] { (0,355,false),(-63,259,false),(6300,259,false),
            (17*63,259,false),(17*63,270,true),(17*63+1,270,false),(63,271,false),(17*63,356,false) })
        {
            try { d.Delete(original, at, id, pending); throw new Exception("accepted invalid delete"); }
            catch (Exception e) when (e is InvalidDataException or ArgumentOutOfRangeException or InvalidOperationException) { }
            check(d.Buffer.SequenceEqual(once) && d.DeletedIds.Single() == 355, "invalid delete unchanged");
        }
        d.Reset(original);
        check(!d.Changed(original) && d.DeletedIds.Count == 0, "reload clears history");
        var duplicate = Table((0, 259), (99, 259));
        d.Reset(duplicate);
        try { d.Delete(duplicate, 0, 259, false); throw new Exception("duplicate ID accepted"); }
        catch (InvalidDataException) { check(!d.Changed(duplicate) && d.DeletedIds.Count == 0, "duplicate protected"); }
        var retired = Table((0, 270));
        retired[2] = 0;
        d.Reset(retired);
        d.Create(0, 315);
        d.Delete(retired, 0, 315, true);
        check(d.Buffer.SequenceEqual(retired) && d.DeletedIds.Count == 0, "withdraw restores old slot residue");
    }

    private static void Write(string file, byte[] bytes)
    {
        using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        stream.Write(bytes);
    }

    private static void Save(string root, int fixedCount, int slot, Action<bool, string> check)
    {
        var path = Path.Combine(root, $"table-{fixedCount}-{slot}.dat");
        int at = slot * 63;
        var src = slot == 99 ? Table((slot, fixedCount)) : Table((slot, fixedCount), (85, 355));
        if (slot == 47) Array.Clear(src, at + 3, 12);
        Write(path, src);
        RosterDocument Load() => new(path, RosterKind.CustomPersonality, fixedCount, true);
        var doc = Load();
        var draft = new TraitDraft();
        draft.Reset(doc.Data);
        draft.Delete(doc.Data, at, fixedCount, false);
        byte[] expected = src.ToArray();
        expected[at + 2] = 0;
        check(draft.Buffer.SequenceEqual(expected) && doc.Data.SequenceEqual(src), "only active byte");
        var edits = new RosterEdits();
        int reload = 0, notify = 0;
        string? Commit(Action guard, Action<byte[]> write) => edits.CommitTrait(draft, doc.Data, null, null,
            guard, write, () => { reload++; return null; }, () => notify++);
        foreach (bool failGuard in new[] { true, false })
        {
            var result = Commit(() => { if (failGuard) throw new IOException("guard"); },
                _ => throw new IOException("write"));
            check(result == (failGuard ? "guard" : "write") && notify == 0 && reload == 0 &&
                draft.Buffer.SequenceEqual(expected) && draft.DeletedIds.Single() == fixedCount &&
                File.ReadAllBytes(path).SequenceEqual(src), "save failure preserves draft");
        }
        Commit(() => { }, doc.Save);
        var after = Load();
        check(after.Data.SequenceEqual(expected) && notify == 1 && reload == 1 && draft.DeletedIds.Count == 0,
            "committed bytes and refreshed");
        check(after.Entries().All(e => e.Id != fixedCount) && (slot == 99 ? !after.Entries().Any() :
            after.Entries().Single() is { Id: 355, Offset: 5355 }), "stable remaining IDs");
        check(after.ReusesTrait(fixedCount) && after.NewEntry().Id == fixedCount + 1 && after.NewEntry().Offset != at,
            "prefer unused ID and unused physical slot");
    }
    private static void FirstCreation(string parent, int id, Action<bool, string> check)
    {
        string root = Directory.CreateDirectory(Path.Combine(parent, $"first-{id}")).FullName;
        string shared = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName, "fixdataex.s14");
        string saves = Directory.CreateDirectory(Path.Combine(root, "manual")).FullName;
        string path = Path.Combine(saves, "editpersonalitySC.s14");
        string officers = Path.Combine(saves, "editdataexSC.s14");
        var data = EffectSourceContracts.FixedData();
        if (id == 256)
        {
            Array.Clear(data, PersonalityCodec.TableStart + 256 * PersonalityCodec.RecordSize, 12);
            TacticDataService.WriteChecksum(data);
        }
        Write(shared, data);
        var source = new RosterSource(() => shared);
        source.ConfigureFiles(null, saves);
        var doc = new RosterDocument(path, RosterKind.CustomPersonality, id);
        source.CheckTraitRemoval(doc, [id]);
        check(!File.Exists(path) && !File.Exists(officers), "manual first creation preflight is read-only");
        if (id == 256)
        {
            var zero = Table();
            zero[2] = 1;
            Write(path, zero);
            var active = new RosterDocument(path, RosterKind.CustomPersonality, id, true);
            var retired = new TraitDraft();
            retired.Reset(active.Data);
            retired.Delete(active.Data, 0, id, false);
            source.CheckTraitRemoval(active, retired.ReferenceTargets(null));
            active.Save(retired.Snapshot());
            doc = new RosterDocument(path, RosterKind.CustomPersonality, id, true);
            check(doc.Data.SequenceEqual(Table()) && !doc.ReusesTrait(id), "retired 256 indistinguishable from blank");
        }
        var row = doc.NewTrait(source.ReferencedTraits(doc));
        check(row.Id == id, "first free ID");
        var draft = new TraitDraft();
        draft.Reset(doc.Data);
        draft.Create(row.Offset, row.Id);
        RosterDocument.PutText(draft.Buffer, row.Offset + 3, 12, "新");
        var before = draft.Snapshot();
        var officerBytes = Officers(true);
        RosterDocument.PutWord(officerBytes, 0x73, id);
        Write(officers, officerBytes);
        check(doc.NewTrait(source.ReferencedTraits(doc)).Id == id + 1, "avoid referenced blank ID");
        var edits = new RosterEdits();
        int writes = 0;
        string? Commit() => edits.CommitTrait(draft, doc.Data, row.Id, "新",
            () => source.CheckTraitRemoval(doc, draft.ReferenceTargets(row.Id)),
            bytes => { writes++; doc.Save(bytes); }, () => null, () => { });
        var denied = Commit();
        check(denied?.Contains(id.ToString()) == true && writes == 0 && draft.Buffer.SequenceEqual(before) &&
            (id == 256 ? File.ReadAllBytes(path).SequenceEqual(Table()) : !File.Exists(path)),
            "late reference blocks new ID, retains pending row");
        File.Delete(officers);
        Commit();
        check(writes == 1 && File.ReadAllBytes(path).SequenceEqual(before) && !File.Exists(officers) &&
            new RosterDocument(path, RosterKind.CustomPersonality, id, true).Entries().Single().Id == id,
            "first creation or reclaimed slot saved after recheck");
    }

    private static void Exhausted(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "reused.dat");
        var full = Table(Enumerable.Range(0, 100).Select(i => (i, 355 - i)).ToArray());
        full[17 * 63 + 2] = 0;
        Write(path, full);
        var doc = new RosterDocument(path, RosterKind.CustomPersonality, 256, true);
        var next = doc.NewEntry();
        check(next.Id == 338 && next.Offset == 17 * 63 && doc.ReusesTrait(next.Id), "last reused ID needs validation");
        var newFile = Path.Combine(root, "not-yet-created.dat");
        var empty = new RosterDocument(newFile, RosterKind.CustomPersonality, 259);
        var d = new TraitDraft();
        d.Reset(empty.Data);
        var row = empty.NewEntry();
        d.Create(row.Offset, row.Id);
        d.Delete(empty.Data, row.Offset, row.Id, true);
        var result = new RosterEdits().CommitTrait(d, empty.Data, null, null, () => throw new Exception("guard"),
            empty.Save, () => throw new Exception("reload"), () => throw new Exception("notify"));
        check(result is null && !File.Exists(newFile), "pending withdrawal never creates a file");
    }

    private static byte[] Officers(bool custom)
    {
        int start = custom ? 0 : 0xABE8, size = custom ? 1153 : 363;
        byte[] data = new byte[start + size * (custom ? 150 : 1651) + (custom ? 0 : 4)];
        if (custom)
            for (int i = 0; i < 150; i++) data[i * size + 2] = 4;
        else
        {
            data[0] = 92;
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(start - 4), 1651);
            data[^4] = 11;
        }
        foreach (int record in new[] { 0, 1 })
        {
            int at = start + record * size;
            RosterDocument.PutWord(data, at + (custom ? 0 : 0xce), (custom ? 3001 : 10) + record);
            if (record == 1) RosterDocument.PutText(data, at + (custom ? 4 : 0), 18, "样例");
            for (int i = 0; i < 9; i++)
                RosterDocument.PutWord(data, at + (custom ? 0x73 : 0xe8) + 2 * i, i == 8 ? 355 : 259);
        }
        if (custom) return data;
        byte[] header = new byte[0x2f2];
        header[0] = 92;
        "SN14SCEXVER0001"u8.CopyTo(header.AsSpan(4));
        return [.. header, .. LwcCodec.Compress(data)];
    }

    private static void References(string root, Action<bool, string> check)
    {
        var shared = Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName;
        var saves = Directory.CreateDirectory(Path.Combine(root, "Profile", "sample", "Saves")).FullName;
        var fixedFile = Path.Combine(shared, "fixdataex.s14");
        var traitFile = Path.Combine(saves, "editpersonalitySC.s14");
        var officer = Path.Combine(saves, "editdataexSC.s14");
        var scenario = Path.Combine(shared, "scedaex001.s14");
        Write(fixedFile, EffectSourceContracts.FixedData());
        Write(traitFile, Table((17, 259)));
        var traits = new RosterDocument(traitFile, RosterKind.CustomPersonality, 259, true);
        var source = new RosterSource(() => fixedFile);
        source.CheckTraitRemoval(traits, [259]);
        check(!File.Exists(officer), "no implicit creation");
        foreach (bool custom in new[] { false, true })
        {
            var file = custom ? officer : scenario;
            var bytes = Officers(custom);
            Write(file, bytes);
            var doc = new RosterDocument(file, custom ? RosterKind.CustomOfficer : RosterKind.ScenarioOfficer,
                requireExisting: true);
            var rows = doc.TraitReferences().ToArray();
            check(rows.Length == 18 && rows[0].Name == "" && rows[0].Officer == (custom ? 3001 : 10) &&
                  rows.Take(9).Select(r => r.Position).SequenceEqual(Enumerable.Range(1, 9)) &&
                  rows[8].Trait == 355 && rows[9].Name.Contains("样例"), "9 positions including unnamed officer");
            doc.RequireUnreferenced([260]);
            try { doc.RequireUnreferenced([259, 355]); throw new Exception("reference ignored"); }
            catch (InvalidDataException e)
            {
                check(e.Message.Contains(file) && e.Message.Contains("355") && e.Message.Contains("259") &&
                    e.Message.Contains("样例") && e.Message.Contains("9"), "all references located");
            }
            try { source.CheckTraitRemoval(traits, [259]); throw new Exception("unscanned source"); }
            catch (InvalidDataException e) { check(e.Message.Contains("259"), "source blocks removal"); }
            check(File.ReadAllBytes(file).SequenceEqual(bytes), "officers untouched");
            File.WriteAllBytes(file, [1]);
            try { source.CheckTraitRemoval(traits, [259]); throw new Exception("corrupt source ignored"); }
            catch (InvalidDataException) { check(File.ReadAllBytes(file).SequenceEqual(new byte[] {1}), "corrupt source protected"); }
            File.Delete(file);
        }
        var manual = Path.Combine(root, "outside.s14");
        Write(manual, Officers(false));
        var manualSource = new RosterSource(() => fixedFile);
        manualSource.OfficersChanged(manual);
        try { manualSource.CheckTraitRemoval(traits, [259]); throw new Exception("manual scenario missed"); }
        catch (InvalidDataException e) { check(e.Message.Contains(manual), "manual scenario protected"); }
        var changedSource = new RosterSource(() => fixedFile);
        changedSource.ConfigureFiles(null, Directory.CreateDirectory(Path.Combine(root, "other")).FullName);
        try { changedSource.CheckTraitRemoval(traits, [259]); throw new Exception("old profile accepted"); }
        catch (InvalidDataException) { check(File.Exists(traitFile), "reject changed profile"); }
        var pending = new TraitDraft();
        pending.Reset(traits.Data);
        pending.Delete(traits.Data, 17 * 63, 259, false);
        var external = traits.Data.ToArray();
        external[^1] = 9;
        File.WriteAllBytes(traitFile, external);
        int calls = 0;
        var message = new RosterEdits().CommitTrait(pending, traits.Data, null, null, () => { }, traits.Save,
            () => { calls++; return null; }, () => calls++);
        check(!string.IsNullOrEmpty(message) && calls == 0 && pending.DeletedIds.Single() == 259 &&
            File.ReadAllBytes(traitFile).SequenceEqual(external), "concurrent change preserved");
        var fixedTable = RosterLoader.FixedTraits(fixedFile);
        var choices = RosterLoader.Personalities(source, fixedTable);
        check(choices.Warning == null && choices.Choices.Any(c => c.Id == 259), "F09 original choices");
        var newer = new RosterDocument(traitFile, RosterKind.CustomPersonality, 259, true);
        var fresh = new TraitDraft();
        fresh.Reset(newer.Data);
        fresh.Delete(newer.Data, 17 * 63, 259, false);
        bool refreshed = false;
        var saved = new RosterEdits().CommitTrait(fresh, newer.Data, null, null,
            () => source.CheckTraitRemoval(newer, fresh.DeletedIds), newer.Save,
            () => RosterLoader.Read(source, false, true, "").Entries.Length == 0 ? null : "unexpected row",
            () =>
            {
                var after = RosterLoader.Personalities(source, fixedTable);
                refreshed = after.Warning == null && after.Choices.All(c => c.Id != 259);
            });
        check(refreshed && saved == "个性改动已保存。" && File.ReadAllBytes(traitFile)[^1] == 9,
            "F08 reload and F09 choices refreshed without overwriting external edit");
    }
}
