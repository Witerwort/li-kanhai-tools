using LiKanhaiTools;
using TraitCodec = QuhaiPersonalityEditor.PersonalityCodec;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using LinkState = CityAdjacencyLauncher.LinkState;

internal static class SettingsContracts
{
    [DllImport("kernel32.dll", EntryPoint = "CreateFileMappingW", SetLastError = true)]
    private static extern SafeFileHandle ImageSection(SafeFileHandle file, nint attributes, uint protection,
        uint maximumHigh, uint maximumLow, nint name);

    [DllImport("imagehlp.dll", ExactSpelling = true)]
    private static extern nint CheckSumMappedFile([In] byte[] image, uint size, out uint stored, out uint computed);

    // Ask Windows to validate an image without executing it or mapping a view.
    internal static int ImageError(string path)
    {
        const uint ImageNoExecuteReadOnly = 0x11000002;
        using var stream = File.OpenRead(path);
        using var section = ImageSection(stream.SafeFileHandle, 0, ImageNoExecuteReadOnly, 0, 0, 0);
        return section.IsInvalid ? Marshal.GetLastPInvokeError() : 0;
    }

    internal static void CustomTraits28(Action<bool, string> check, string? samples)
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/custom-traits-28-te"));
        if (!root.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks\fixtures\custom-traits-28-te", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Expected fixed custom traits fixture");
        string first = Path.Combine(root, "first.dat"), second = Path.Combine(root, "second.dat");
        string old = Path.GetFullPath(Path.Combine(root, "../gate-launch-te/fixture.dat.siege-backup"));
        const string suffix = ".custom-traits-28-backup";
        string modified = Path.Combine(root, "variant.dat");
        foreach (string path in new[] { first, second, old, modified })
        {
            for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent)
                if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidOperationException("Missing or linked fixture directory");
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint) ||
                File.Exists(path + suffix) || File.Exists(path + ".siege-backup"))
                throw new InvalidOperationException("Linked or stale fixture");
        }
        var original = File.ReadAllBytes(first);
        var expanded = File.ReadAllBytes(second);
        var previous = File.ReadAllBytes(old);
        string Digest(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
        check(Digest(original) == "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9" &&
            Digest(expanded) == "B8669E68D7803D4BAA9C54AF24BD4F8B4B6E5C27164B01C12D2DC3E7E5774801" &&
            Digest(previous) == "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B", "TC-F01-001 fixture digests");
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidDataException e) { check(e.Message.Length > 0, label); return; }
            throw new InvalidOperationException(label);
        }
        var variant = File.ReadAllBytes(modified);
        check(Digest(variant) == "4132352866B4753A5FAF0F2C3AD822E62876E148BA3F0FF1B59480B704F75F1B",
            "TC-F01-002 V1.3.3 fixture");
        // Independent oracle: project only differences from the historical pair onto this variant.
        var disabled = variant.ToArray();
        var differences = new List<int>();
        for (int i = 0; i < original.Length; i++)
            if (original[i] != expanded[i])
            {
                disabled[i] = original[i];
                differences.Add(i);
            }
        check(differences.Count == 115 && differences.Count(i => variant[i] != expanded[i]) == 2 &&
            Digest(disabled) == "2A30B4FC184C50317A49F0CAD6A3ED7415CF055D091DBC7A5AF9F41C197CDDD6",
            "independent disabled variant with unrelated changes preserved");
        var safeOriginal = SafeTraitsOff(original, 5);
        var safeVariant = SafeTraitsOff(disabled, 2);
        check(PatchService.CustomTraitsState(original) == false, "legacy unmarked bytes remain recognizable");
        Reject(() => PatchService.PlanCustomTraits28(original, false, true), "unmarked legacy category is ambiguous");
        Reject(() => PatchService.PlanCustomTraits28(original, false, true, expanded),
            "legacy unmarked category cannot be chosen from a separate executable");
        var edited = safeOriginal.ToArray();
        edited[^1] ^= 1;
        var editedTarget = expanded.ToArray();
        editedTarget[^1] ^= 1;
        check(PatchService.PlanCustomTraits28(edited, false, true).AsSpan().SequenceEqual(editedTarget) &&
            PatchService.PlanCustomTraits28(editedTarget, true, false).AsSpan().SequenceEqual(SafeTraitsOff(edited, 5)),
            "unrelated local edit preserved both ways");
        check(PatchService.InspectFeatures(old).CustomTraits28 == null, "2.7 unsupported");
        Reject(() => PatchService.PlanCustomTraits28(previous, false, true), "2.7 unavailable");
        string config = Path.Combine(root, "kanhai-config.json");
        using (var stream = new FileStream(config, FileMode.CreateNew))
            stream.Write("""{"extra":{"id":42}}"""u8);
        try
        {
            var preferences = new ShellSettings(root);
            check(!preferences.ReadCustomTraitsPreference(old), "TC-F01-003 2.7 default off");
            preferences.SaveCustomTraitsPreference(old, true);
            var reloaded = new ShellSettings(root);
            check(reloaded.ReadCustomTraitsPreference(old.ToUpperInvariant()) &&
                !reloaded.ReadCustomTraitsPreference(first), "per-exe after reload");
            reloaded.SaveCustomTraitsPreference(first, true);
            reloaded.SaveCustomTraitsPreference(old.ToUpperInvariant(), false);
            var again = new ShellSettings(root);
            check(!again.ReadCustomTraitsPreference(old) && again.ReadCustomTraitsPreference(first),
                "independent preferences across versions");
            check(File.ReadAllBytes(old).AsSpan().SequenceEqual(previous) &&
                File.ReadAllBytes(first).AsSpan().SequenceEqual(original) &&
                System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(config))!["extra"]?["id"]?.GetValue<int>() == 42,
                "preference preserves 2.7, 2.8 files and unrelated config");
        }
        finally { File.Delete(config); }
        void RoundTrip(string path, bool start, byte[] source, byte[] target)
        {
            string backup = path + suffix;
            var returned = start ? source : SafeTraitsOff(source, 5);
            bool? Read() => PatchService.InspectFeatures(path).CustomTraits28;
            check(Read() == start && ImageError(path) == 0, "initial value from contents");
            try
            {
                if (start)
                {
                    Reject(() => PatchService.Rebaseline(path), "97-slot rebaseline forbidden");
                }
                Reject(() => PatchService.SaveCustomTraits28(path, !start, start), "stale selection");
                check(!File.Exists(backup) && File.ReadAllBytes(path).AsSpan().SequenceEqual(source), "no stale write");
                PatchService.SaveCustomTraits28(path, start, !start);
                check(Read() == !start && ImageError(path) == 0 &&
                    File.ReadAllBytes(path).AsSpan().SequenceEqual(target), "toggle exact historical image");
                check(!File.Exists(backup), "toggle does not create a whole EXE backup");
                File.WriteAllBytes(backup, [1]);
                PatchService.SaveCustomTraits28(path, !start, start);
                check(Read() == start && File.ReadAllBytes(path).AsSpan().SequenceEqual(returned) &&
                    File.ReadAllBytes(backup).AsSpan().SequenceEqual(new byte[] { 1 }),
                    "round trip exact, stale backup preserved");
                var foreign = source.ToArray();
                foreign[differences[0]] = target[differences[0]];
                File.WriteAllBytes(path, foreign);
                check(Read() == null, "partial data unsupported despite original backup");
                Reject(() => PatchService.SaveCustomTraits28(path, start, !start), "modified file refused");
                check(File.ReadAllBytes(path).AsSpan().SequenceEqual(foreign) && !File.Exists(path + ".siege-backup"),
                    "no foreign write or unrelated backup");
            }
            finally
            {
                File.WriteAllBytes(path, source);
                if (File.Exists(backup) && !File.GetAttributes(backup).HasFlag(FileAttributes.ReparsePoint))
                    File.Delete(backup);
            }
        }
        File.WriteAllBytes(first, safeOriginal);
        try
        {
            RoundTrip(first, false, safeOriginal, expanded);
            Combinations28(check, root, first, safeOriginal, 0);
        }
        finally
        {
            File.WriteAllBytes(first, original);
        }
        RoundTrip(second, true, expanded, safeOriginal);
        RoundTrip(modified, true, variant, safeVariant);
        Combinations28(check, root, second, expanded, 1);
        Combinations28(check, root, modified, variant, 3);
        if (samples == null) return;
        var files = Directory.GetFiles(samples, "SAN14PK_SC_曲海简中修改版*.exe");
        check(files.Length == 15, "complete local sample set");
        int alternate = 0;
        foreach (string sample in files.Order())
        {
            if (File.GetAttributes(sample).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Linked input");
            var data = File.ReadAllBytes(sample);
            var expectedOff = data.ToArray();
            foreach (int i in differences) expectedOff[i] = original[i];
            bool alternateClass = differences.All(i => data[i] == variant[i]);
            check(alternateClass || differences.All(i => data[i] == expanded[i]), "sample class mismatch");
            if (alternateClass) alternate++;
            var off = PatchService.PlanCustomTraits28(data, true, false);
            check(off.AsSpan().SequenceEqual(SafeTraitsOff(expectedOff, alternateClass ? 2 : 5)), "variant changed outside the feature");
            var on = PatchService.PlanCustomTraits28(off, false, true);
            check(on.AsSpan().SequenceEqual(data), "variant did not restore original class");
            bool builtInGate = Path.GetFileName(sample).Contains("V1.2.2") || Path.GetFileName(sample).Contains("V1.3.");
            var combination = PatchService.PlanCombination28(data, true, true, true);
            var restored = PatchService.PlanCombination28(combination, true, builtInGate, false);
            check(restored.AsSpan().SequenceEqual(data), "all-on variant failed to restore independent changes");
            Console.WriteLine($"Round trip {Path.GetFileName(sample)} {Digest(data)}");
        }
        check(alternate > 0 && alternate < files.Length, "exercise both known classes");
        Console.WriteLine($"Variants {files.Length} alternate={alternate}");
    }

    private static byte[] SafeTraitsOff(byte[] historical, int category)
    {
        var result = (byte[])historical.Clone();
        foreach (int offset in new[] { 0x1E52B7, 0x1F8195 })
        {
            result.AsSpan(offset, 7).Fill(0x90);
            if (category == 2)
                result[offset] = 0x66;
        }

        using var reader = new PEReader(new MemoryStream(result, writable: false));
        if (reader.PEHeaders.PEHeader!.CheckSum != 0)
        {
            if (CheckSumMappedFile(result, (uint)result.Length, out _, out uint computed) == 0)
                throw new InvalidDataException("Unable to compute the fixture PE checksum");
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(
                result.AsSpan(reader.PEHeaders.PEHeaderStartOffset + 64, 4), computed);
        }
        return result;
    }

    private static void Combinations28(Action<bool, string> check, string root, string file, byte[] initial, int start)
    {
        string[] names = ["0000/Map.bin", "0000/MapEx.bin", "0010_SC/fixdataex.s14"];
        string backup = file + ".custom-traits-28-backup";
        string[] live = names.Select(name => Path.Combine(root, name)).ToArray();
        string[] Files(string category) => names.Select(name =>
            Path.Combine(root, "关隘地区化备份", category, name)).ToArray();
        foreach (string path in live.Concat(Files("原始关隘")).Concat(Files("地区化")).Concat(Files("修改前")))
        {
            for (var d = new FileInfo(path).Directory; d != null; d = d.Parent)
                if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidOperationException("Linked fixture directory");
            if (File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Linked fixture");
        }
        var original = Files("原始关隘").Select(File.ReadAllBytes).ToArray();
        var region = Files("地区化").Select(File.ReadAllBytes).ToArray();
        bool Matches(string[] paths, byte[][] data) => paths.Select((path, i) =>
            File.ReadAllBytes(path).AsSpan().SequenceEqual(data[i])).All(match => match);
        bool builtIn = (start & 2) != 0;
        bool Flags(PatchService.FeatureState value, int mask) =>
            value.CustomTraits28 == ((mask & 1) != 0) && value.Gate == (builtIn || (mask & 2) != 0) &&
            value.Tooltip == ((mask & 4) != 0) && !value.NeedsGateRepair;
        var initialState = PatchService.InspectFeatures(file);
        var returned = (start & 1) == 0 ? SafeTraitsOff(initial, 5) : initial;
        check(Flags(initialState, start) && !File.Exists(backup) && Matches(live, original) &&
            GateService.Inspect(root) == GateState.Disabled, "TC-F01-004 initial state " + Path.GetFileName(file));
        try
        {
            bool injected = false;
            try
            {
                ApplySettings.ApplyCombination28(root, file, initialState, GateState.Disabled, true, true, true, () =>
                {
                    injected = true;
                    throw new IOException("TE rollback");
                });
                throw new InvalidOperationException("expected rollback");
            }
            catch (IOException e) when (injected && e.Message == "TE rollback") { }
            check(injected && Matches(live, original) && File.ReadAllBytes(file).AsSpan().SequenceEqual(initial),
                "failure after combination restores all four files");
            var states = new Dictionary<int, string>();
            foreach (int mask in new[] { 7, 5, 1, 3, 7, 6, 4, 0, 2, 6, 7, 0, start & 1 })
            {
                var prior = PatchService.InspectFeatures(file);
                bool gate = (mask & 2) != 0;
                ApplySettings.ApplyCombination28(root, file, prior, GateService.Inspect(root),
                    (mask & 1) != 0, gate, (mask & 4) != 0);
                var actual = PatchService.InspectFeatures(file);
                check(Flags(actual, mask) && ImageError(file) == 0 && Matches(live, gate ? region : original)
                    && GateService.Inspect(root) == (gate ? GateState.Enabled : GateState.Disabled),
                    $"TC-F01-004 {Path.GetFileName(file)} mask={mask}: {actual.Detail}");
                string digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
                if (builtIn && states.TryGetValue(mask ^ 2, out var other))
                    check(other.StartsWith(digest, StringComparison.Ordinal), "native gate entry must be preserved");
                digest += gate ? "-regional" : "-native";
                if (!states.TryAdd(mask, digest)) check(states[mask] == digest, "order-dependent result");
            }
            check(states.Values.Distinct().Count() == 8 && File.ReadAllBytes(file).AsSpan().SequenceEqual(returned)
                && Matches(Files("原始关隘"), original) && Matches(Files("地区化"), region), "eight distinct states and exact return");
            if (start == 0)
            {
                // The selected EXE has no gate change. A previous EXE left shared data regional.
                for (int i = 0; i < live.Length; i++) File.WriteAllBytes(live[i], region[i]);
                foreach (int mask in new[] { 1, 5, 4, 0 })
                {
                    ApplySettings.ApplyCombination28(root, file, PatchService.InspectFeatures(file),
                        GateState.Enabled, (mask & 1) != 0, false, (mask & 4) != 0);
                    check(Flags(PatchService.InspectFeatures(file), mask) && Matches(live, region),
                        "selecting a program without gate must preserve previously regional shared data");
                }
                check(File.ReadAllBytes(file).AsSpan().SequenceEqual(returned), "unrelated changes restore selected program");
                for (int i = 0; i < live.Length; i++) File.WriteAllBytes(live[i], original[i]);
                var local = original.Select(bytes => bytes.ToArray()).ToArray();
                var merged = region.Select(bytes => bytes.ToArray()).ToArray();
                check(local[2][^1] == merged[2][^1], "non-overlapping fixture");
                local[2][^1] ^= 1;
                merged[2][^1] ^= 1;
                File.WriteAllBytes(live[2], local[2]);
                ApplySettings.ApplyCombination28(root, file, initialState, GateState.Disabled, true, true, true);
                check(Matches(live, merged) && Flags(PatchService.InspectFeatures(file), 7),
                    "preserve unrelated scenario edit alongside gate enable");
                ApplySettings.ApplyCombination28(root, file, PatchService.InspectFeatures(file),
                    GateState.Enabled, false, false, false);
                check(Matches(live, local) && File.ReadAllBytes(file).AsSpan().SequenceEqual(returned),
                    "preserve unrelated scenario edit after gate disable");
                int overlap = Enumerable.Range(20, local[2].Length - 20).First(i => local[2][i] != merged[2][i]);
                local[2][overlap] = Enumerable.Range(0, 256).Select(i => (byte)i)
                    .First(value => value != original[2][overlap] && value != region[2][overlap]);
                File.WriteAllBytes(live[2], local[2]);
                bool conflict = false;
                try { ApplySettings.ApplyCombination28(root, file, initialState, GateState.Disabled, true, true, true); }
                catch (Exception e) when (e is IOException or InvalidDataException) { conflict = true; }
                check(conflict && Matches(live, local) && File.ReadAllBytes(file).AsSpan().SequenceEqual(returned) &&
                    Matches(Files("原始关隘"), original) && Matches(Files("地区化"), region),
                    "conflicting scenario leaves program, both maps, scenario and source backups untouched");
                File.WriteAllBytes(live[2], original[2]);
                int fixedEffect = TraitCodec.TableStart + 128 * TraitCodec.RecordSize + TraitCodec.DataOffset + 4;
                string destination = Files("地区化")[2];
                foreach (int index in new[] { fixedEffect, region[2].Length - 1 })
                {
                    var polluted = region.Select(bytes => bytes.ToArray()).ToArray();
                    check(original[2][index] == region[2][index], "outside regional differences");
                    polluted[2][index] ^= 1;
                    try
                    {
                        File.WriteAllBytes(destination, polluted[2]);
                        bool refused = false;
                        try { ApplySettings.ApplyCombination28(root, file, initialState, GateState.Disabled, true, true, true); }
                        catch (Exception e) when (e is IOException or InvalidDataException) { refused = true; }
                        check(refused && Matches(live, original) && File.ReadAllBytes(file).AsSpan().SequenceEqual(returned) &&
                            Matches(Files("原始关隘"), original) && Matches(Files("地区化"), polluted),
                            "reject extra backup delta, restore program and live files, preserve source evidence");
                    }
                    finally { File.WriteAllBytes(destination, region[2]); }
                }
            }
            var previous = PatchService.InspectFeatures(file);
            var foreign = initial.ToArray();
            foreign[^1] ^= 1;
            File.WriteAllBytes(file, foreign);
            bool rejected = false;
            try { ApplySettings.ApplyCombination28(root, file, previous, GateService.Inspect(root), true, true, true); }
            catch (Exception error) when (error is InvalidDataException or IOException or InvalidOperationException)
            { rejected = true; }
            check(rejected && File.ReadAllBytes(file).AsSpan().SequenceEqual(foreign) &&
                Matches(live, original), "foreign edit retained, maps unchanged");
            Console.WriteLine($"PASS TC-F01-004 {Path.GetFileName(file)} eight states, rollback and stale input");
        }
        finally
        {
            File.WriteAllBytes(file, initial);
            for (int i = 0; i < live.Length; i++) File.WriteAllBytes(live[i], original[i]);
            if (File.Exists(backup) && !File.GetAttributes(backup).HasFlag(FileAttributes.ReparsePoint)) File.Delete(backup);
        }
    }

    internal static void GateLaunch(Action<bool, string> check)
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/gate-launch-te"));
        if (!root.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks\fixtures\gate-launch-te", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Expected fixed gate-launch fixture");
        string file = Path.Combine(root, "fixture.dat"), backup = file + ".siege-backup";
        for (var dir = new DirectoryInfo(root); dir != null; dir = dir.Parent)
            if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Missing or linked fixture directory");
        foreach (string path in new[] { file, backup })
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("Linked fixture file");
        var broken = File.ReadAllBytes(file);
        var original = File.ReadAllBytes(backup);
        string Digest(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
        check(Digest(broken) == "0ED1FBBA539DC4DE2E9CA072F489725089EF611AE4231ECA21415BC2DA8CE502" &&
              Digest(original) == "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B",
              "TC-F01-001 exact regression pair");
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (InvalidDataException e) { check(e.Message.Length > 0, label); return; }
            throw new InvalidOperationException(label);
        }
        check(ImageError(file) == 193 && ImageError(backup) == 0, "Windows rejects broken image only");
        var before = PatchService.InspectFeatures(file);
        check(before.Gate && before.NeedsGateRepair && !string.IsNullOrWhiteSpace(before.GateRepairWarning),
            "old gate requires repair");
        var plan = PatchService.PlanGateRepair(broken, original);
        using var pe = new PEReader(new MemoryStream(broken, false));
        using var next = new PEReader(new MemoryStream(plan, false));
        var sections = pe.PEHeaders.SectionHeaders;
        var fixedSections = next.PEHeaders.SectionHeaders;
        int index = sections.Length - 2;
        check(fixedSections.Length == sections.Length && index >= 0 &&
            fixedSections[index].VirtualAddress + fixedSections[index].VirtualSize == fixedSections[index+1].VirtualAddress,
            "repaired virtual continuity");
        // PE/COFF section table. Only VirtualSize and the dependent optional header checksum may differ.
        int field = pe.PEHeaders.PEHeaderStartOffset + pe.PEHeaders.CoffHeader.SizeOfOptionalHeader + 40 * index + 8;
        int checksum = pe.PEHeaders.PEHeaderStartOffset + 64;
        check(plan.Length == broken.Length && plan.AsSpan(0, checksum).SequenceEqual(broken.AsSpan(0, checksum)) &&
              plan.AsSpan(checksum + 4, field - checksum - 4).SequenceEqual(broken.AsSpan(checksum + 4, field - checksum - 4)) &&
              plan.AsSpan(field + 4).SequenceEqual(broken.AsSpan(field + 4)) &&
              !plan.AsSpan(field, 4).SequenceEqual(broken.AsSpan(field, 4)),
              "only virtual size and dependent checksum changed");
        check(CheckSumMappedFile(plan, (uint)plan.Length, out uint stored, out uint computed) != 0 &&
            stored == computed && stored != 0, "Windows verifies repaired image checksum");
        var foreign = broken.ToArray();
        foreign[^1] ^= 1;
        Reject(() => PatchService.PlanGateRepair(foreign, original), "foreign content");
        Reject(() => PatchService.PlanGateRepair(plan, original), "repair already complete");
        Reject(() => PatchService.PlanGateRepair(broken, foreign), "unrelated backup");
        try
        {
            PatchService.RepairGate(file, before);
            var actual = PatchService.InspectFeatures(file);
            check(File.ReadAllBytes(file).AsSpan().SequenceEqual(plan) && ImageError(file) == 0,
                "direct repair produces loadable image");
            check(!actual.NeedsGateRepair && actual.GateRepairWarning == null && actual.Gate &&
                actual.Hook == before.Hook && actual.Yangping == before.Yangping && actual.Policy == before.Policy &&
                actual.Tooltip == before.Tooltip && actual.Heart == before.Heart && actual.Effects == before.Effects &&
                actual.Bindings == before.Bindings, "direct repair clears warning and preserves selection");
            Reject(() => PatchService.RepairGate(file, before), "stale repair");
            check(File.ReadAllBytes(file).AsSpan().SequenceEqual(plan), "stale call unchanged");
            void Save(bool gate, bool extras, bool yangping = false, bool policy = false)
            {
                var flags = extras ? PersonalityEffects.CustomOfficerSelection : PersonalityEffects.None;
                PatchService.Save(file, extras, yangping, false, policy, gate, extras, flags);
                var state = PatchService.InspectFeatures(file);
                check(state.Gate == gate && state.Yangping == yangping && state.Policy == policy && state.Hook == extras && state.Tooltip == extras && state.Effects == flags &&
                    !state.NeedsGateRepair && state.GateRepairWarning == null && ImageError(file) == 0,
                    $"roundtrip gate={gate} extra={extras} yangping={yangping} policy={policy}");
                if (!gate && !extras && !yangping && !policy) check(File.ReadAllBytes(file).AsSpan().SequenceEqual(original), "exact restoration");
            }
            Save(false, false);
            Save(true, false);
            Save(true, true);
            Save(false, true);
            Save(true, false, yangping: true);
            Save(false, false, yangping: true);
            Save(true, false, policy: true);
            Save(false, false, policy: true);
            Save(false, false);
            File.WriteAllBytes(file, foreign);
            Reject(() => PatchService.RepairGate(file, before), "unknown file");
            check(File.ReadAllBytes(file).AsSpan().SequenceEqual(foreign), "unknown image unchanged");
        }
        finally
        {
            File.WriteAllBytes(file, broken);
            check(File.ReadAllBytes(backup).AsSpan().SequenceEqual(original), "original backup untouched");
        }
    }

    private static async Task SharedChecks(Action<bool, string> check)
    {
        VerifyHandoff(check);
        check(new SettingsAvailability().SharedDataIssue is null, "shared unavailable without executable");
        foreach (string mode in new[] { "gate", "adjacency", "disabled" })
        {
            var state = new SettingsAvailability
            {
                HasExe = true, GateKnown = mode != "gate", AdjacencyIssue = mode == "adjacency" ? "failed" : null
            };
            var input = new SettingsDraft { Exe = "sample", Curve = [1, 1, 1, 1, 1, 1], Hook = true,
                Gate = state.GateEnabled, Adjacency = false, SharedDataIssue = state.SharedDataIssue };
            int writes = 0;
            string result = await new SettingsEditor().SaveAsync(input, _ => true, () => false, () => false,
                _ => { writes++; return Task.FromResult("saved"); }, () => true, () => { }, () => { });
            check(mode == "disabled" ? writes == 1 && result == "saved" :
                writes == 0 && result.Contains("重新读取") && result.Contains(mode == "gate" ? "关隘" : "邻接"),
                "shared issue " + mode);
        }

        int reads = 0;
        LinkState Link() { reads++; return LinkState.Enabled; }
        GateState Gate() { reads++; return GateState.Enabled; }
        check(ApplySettings.SharedIssue(null, GateState.Disabled, Link, Gate) != null && reads == 0,
            "unknown adjacency not treated as disabled");
        check(ApplySettings.SharedIssue(LinkState.Disabled, GateState.Unknown, Link, Gate) != null && reads == 0,
            "unknown gate rejected before reads");
        check(ApplySettings.SharedIssue(LinkState.Disabled, GateState.Enabled, Link, Gate) != null && reads == 1,
            "adjacency drift short circuit");
        check(ApplySettings.SharedIssue(LinkState.Enabled, GateState.Disabled, Link, Gate) != null && reads == 3,
            "gate drift");
        check(ApplySettings.SharedIssue(LinkState.Enabled, GateState.Enabled, Link, Gate) == null && reads == 5,
            "matching state");
        check(ApplySettings.SharedIssue(LinkState.Disabled, GateState.Disabled, () => LinkState.Disabled,
            () => GateState.Unknown) != null, "unrecognized gate on recheck");
        check(ApplySettings.SharedIssue(LinkState.Enabled, GateState.Enabled,
            () => throw new IOException("read failed"), Gate)?.Contains("read failed") == true && reads == 5,
            "failed recheck blocks commit");
    }

    private static void VerifyHandoff(Action<bool, string> check)
    {
        var busy = new IOException("game started");
        foreach (string state in new[] { "drift", "started", "allowed" })
        {
            var calls = new List<string>();
            try
            {
                ApplySettings.VerifyBeforeWrite(() =>
                {
                    calls.Add("shared");
                    return state == "drift" ? "shared changed" : null;
                }, () =>
                {
                    calls.Add("running");
                    if (state == "started") throw busy;
                });
                calls.Add("write");
            }
            catch (InvalidOperationException e) when (state == "drift" && e.Message.Contains("shared changed")) { }
            catch (IOException e) when (state == "started" && ReferenceEquals(e, busy)) { }
            string[] expected = state switch
            {
                "drift" => ["shared"],
                "started" => ["shared", "running"],
                _ => ["shared", "running", "write"]
            };
            check(calls.SequenceEqual(expected), "last settings validation " + state);
        }
    }

    public static async Task Run(Action<bool,string> check)
    {
        await SharedChecks(check);
        int[] curve = [1, 15, 29, 46, 72, 100];
        string[] text = [" 1 ", "15", "29", "46", "72", "100"];
        check(SettingsGuard.TryCurve(text, out var parsed) && parsed.SequenceEqual(curve), "C1 valid six");
        foreach (string bad in new[] { "", "101", "-1", "0", "1.25", "2147483648" })
        {
            text[3] = bad;
            check(!SettingsGuard.TryCurve(text, out _) && !SettingsGuard.TryCurvePoint(bad, out _),
                "C1 bad point " + bad);
        }
        check(!SettingsGuard.TryCurve(["1"], out _) &&
            !SettingsGuard.TryCurve(["1","2","3","4","5","6","7"], out _), "C1 require six nodes");

        var weights = new Dictionary<int,int> { [1] = 42, [43] = 77, [999] = 21 };
        var edits = new Dictionary<int,string> { [1] = " 0 ", [2] = "100" };
        check(SettingsGuard.TryWeights(weights, edits, out var result, out _) && result[1] == 0 &&
            result[2] == 100 && result[43] == 77 && result[999] == 21 && weights[1] == 42, "C1 hidden + unknown");
        foreach (string bad in new[] { "", "-1", "101", "1.25", "2147483648" })
        {
            edits[2] = bad;
            check(!SettingsGuard.TryWeights(weights, edits, out _, out int invalidId) &&
                invalidId == 2 && weights[1] == 42 && !weights.ContainsKey(2), "C1 bad weight " + bad);
        }
        check(SettingsGuard.Unknown(false, "") && SettingsGuard.Unknown(true, "无法读取") &&
            SettingsGuard.Unknown(true, "不匹配") && SettingsGuard.Unknown(true, "缺少原版备份") &&
            !SettingsGuard.Unknown(true, "已识别"), "C3 unknown executable");
        check(!SettingsGuard.TradeAvailable(false, true) && !SettingsGuard.TradeAvailable(true, false) &&
            SettingsGuard.TradeAvailable(true, true), "C3 trade requires both conditions");

        var defaults = new Dictionary<int,int> { [1] = 10 };
        var loadedA = SettingsEditor.WeightsForPath(weights, defaults);
        loadedA[1] = 100;
        var missingB = SettingsEditor.WeightsForPath(null, defaults);
        check(missingB[1] == 10 && !missingB.ContainsKey(999) && weights[1] == 42, "C6 new path no old weights");
        missingB[1] = 19;
        check(defaults[1] == 10, "C6 no aliasing defaults");
        var editor = new SettingsEditor();
        var draft = new SettingsDraft
        {
            Root = "root", Exe = "sample", Weights = weights, Curve = curve, SupportsEffects = true,
            Previous040 = false, Bindings = EffectBindings.FromLegacy(true, false, false, false, false), TradeSupported = false, TradePriority = true
        };
        int applies = 0, fixedRefresh = 0, refresh = 0;
        SettingsDraft? saved = null;
        bool current = true;
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> Apply(SettingsDraft source, bool exists = true, bool editing = false, bool dirty = false) =>
            editor.SaveAsync(source, path => exists && path == "sample", () => editing, () => dirty, value =>
            {
                applies++;
                saved = value;
                return pending.Task;
            }, () => current, () => fixedRefresh++, () => refresh++);
        await Apply(draft, false);
        check(applies == 0 && !editor.IsSaving, "C3 invalid path");
        await Apply(draft, editing: true, dirty: true);
        check(applies == 0 && !editor.IsSaving, "C2 block pending 040");
        current = false;
        await Apply(draft);
        check(applies == 0 && !editor.IsSaving, "C6 stale before submit");
        current = true;
        var first = Apply(draft, editing: false, dirty: true);
        check(editor.IsSaving && applies == 1, "C5 busy");
        await Apply(draft);
        check(editor.IsSaving && applies == 1, "C5 no duplicate");
        weights[1] = 91;
        curve[0] = 99;
        check(saved is { ManageTradePriority: true } && saved.Weights[1] == 42 && saved.Curve[0] == 1,
            "C4 independent snapshot");
        pending.SetResult("saved");
        check(await first == "saved" && fixedRefresh == 1 && refresh == 1 && !editor.IsSaving, "C2 refresh after changed 040");

        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Apply(draft with { Bindings = EffectBindings.Empty, Previous040 = true });
        pending.SetException(new IOException("apply-failure"));
        check((await second).Contains("apply-failure") && !editor.IsSaving &&
            refresh == 1 && fixedRefresh == 1, "C5 failure retains draft without reload");
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = Apply(draft);
        current = false;
        pending.SetResult("stale");
        await third;
        check(refresh == 1 && fixedRefresh == 1 && !editor.IsSaving, "C6 no stale refresh");
        current = true;
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var fourth = Apply(draft with { TradePriority = false, SupportsEffects = false }, editing: true, dirty: true);
        pending.SetResult("retry");
        check(await fourth == "retry" && saved is { ManageTradePriority: false } &&
            refresh == 2 && fixedRefresh == 1 && applies == 4, "C2 unsupported 040 and C3 unavailable trade");
        string warning = await editor.SaveAsync(draft, _ => true, () => false, () => false,
            _ => Task.FromResult("saved"), () => true, () => { }, () => throw new IOException("readback"));
        check(!editor.IsSaving && warning.Contains("已保存") && warning.Contains("readback"),
            "C5 distinguish successful commit from refresh failure");
    }
}
