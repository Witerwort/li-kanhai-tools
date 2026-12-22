using LiKanhaiTools;
using System.Reflection;
using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Key = LiKanhaiTools.PersonalityEffectKey;

internal static class EffectLayoutContracts
{
    public static void AllVersions(Action<bool, string> check)
    {
        var selected = new SettingsAvailability { HasExe = true, SupportsEffects = false };
        Console.WriteLine($"TC-F01-031 enabled={selected.CanSetEffects} hint={selected.EffectsHint}");
        check(selected.CanSetEffects && !selected.EffectsHint.Contains("2.7"), "effect editor available with selected program");
        check(!new SettingsAvailability().CanSetEffects, "choose a program first");
        var settings = new SettingsSource();
        var clean = new SettingsDraft { Root = "root", Exe = "sample", Weights = [], Curve = [] };
        settings.Remember(clean);
        var effectsOnly = clean with { Bindings = EffectBindings.Empty.With(41, Key.TacticDamageReduction) };
        check(settings.OnlyEffectsChanged(effectsOnly) && settings.OnlyEffectsChanged(clean with { OfficerSelection = true })
            && !settings.OnlyEffectsChanged(clean) && !settings.OnlyEffectsChanged(effectsOnly with { Tooltip = true }),
            "route standalone effect changes separately from mixed changes");
        string parent = TraitDeleteContracts.Fixture();
        Console.WriteLine(parent);
        byte[] ReadFixture(string file, string hash)
        {
            var path = Path.GetFullPath(Path.Combine(parent, "..", file));
            if (File.GetAttributes(Path.GetDirectoryName(path)!).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked sample.");
            byte[] data = File.ReadAllBytes(path);
            check(Convert.ToHexString(SHA256.HashData(data)) == hash, "verified offline input " + file);
            return data;
        }
        var original = ReadFixture("gate-launch-te/fixture.dat.siege-backup",
            "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B");
        var other = original.ToArray();
        other[BinaryPrimitives.ReadInt32LittleEndian(other.AsSpan(0x3c)) + 8] ^= 0x31;
        check(!other.AsSpan().SequenceEqual(original), "new identity, same instruction layout");
        ExerciseDisk(parent, "other", other, null, check);
        ExerciseDisk(parent, "original", original, null, check);
        ExerciseDisk(parent, "first", ReadFixture("custom-traits-28-te/first.dat",
            "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9"), false, check);
        ExerciseDisk(parent, "second", ReadFixture("custom-traits-28-te/second.dat",
            "B8669E68D7803D4BAA9C54AF24BD4F8B4B6E5C27164B01C12D2DC3E7E5774801"), true, check);
        ExerciseDisk(parent, "variant", ReadFixture("custom-traits-28-te/variant.dat",
            "4132352866B4753A5FAF0F2C3AD822E62876E148BA3F0FF1B59480B704F75F1B"), true, check);
    }

    private static void ExerciseDisk(string parent, string name, byte[] initial, bool? traits, Action<bool, string> check)
    {
        var root = Directory.CreateDirectory(Path.Combine(parent, name)).FullName;
        var exe = Path.Combine(root, "unrelated-name.dat");
        var shared = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName, "fixdataex.s14");
        var messages = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "0001_SC")).FullName, "msgdata.bin");
        var account = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Profile", "a", "Saves")).FullName,
            "editpersonalitySC.s14");
        var custom = new byte[6300];
        for (int i = 0; i < custom.Length; i += 63) custom[i] = 2;
        custom[1] = 3;
        custom[2] = 1;
        var fixedBytes = EffectSourceContracts.FixedData();
        File.WriteAllBytes(shared, fixedBytes);
        File.WriteAllBytes(messages, EffectSourceContracts.SampleIndex(40, 41, 51, 52, 55, 58, 61, 93, 104));
        File.WriteAllBytes(account, custom);
        var empty = EffectBindings.Empty;
        PersonalityEffectReferences Sources() =>
            PersonalityEffectReferences.Read(root, exe, PersonalityEffectReferences.Accounts(root));
        PatchService.FeatureState State() => PatchService.InspectFeatures(exe);
        void Apply(EffectBindings next, bool officer = false, Action? post = null) =>
            ApplySettings.ApplyEffectsOnly(root, exe, State(), next, officer, Sources(), post);
        byte[] Bytes() => File.ReadAllBytes(exe);
        File.WriteAllBytes(exe, initial);
        try
        {
            var start = State();
            var native = traits.HasValue ? PersonalityEffects.PercentDamageReduction |
                PersonalityEffects.MoraleOnHit | PersonalityEffects.Range : PersonalityEffects.None;
            check(start.CustomTraits28 == traits && start.NativeEffects == native &&
                start.Bindings == empty && !start.OfflineLayout, name + " distinct preinstalled effects");
            var source = Sources();
            var first = empty.Stage(null, 51, Key.TacticDamageReduction, empty, [], false, source.Table)
                .Stage(null, 52, Key.ConfusionOnNormalHit, empty, [], false, source.Table);
            if (traits.HasValue)
            {
                foreach (var occupied in new[] { Key.PercentDamageReduction, Key.MoraleOnHit, Key.Range })
                {
                    var conflict = first.Stage(null, 58, occupied, empty, [], false, source.Table);
                    Reject(() => Apply(conflict), check, "do not overwrite native " + occupied);
                    check(Bytes().AsSpan().SequenceEqual(initial), "native conflict leaves program intact");
                }
            }
            else
            {
                first = first.Stage(null, 58, Key.PercentDamageReduction, empty, [], false, source.Table)
                    .Stage(null, 61, Key.Range, empty, [], false, source.Table)
                    .Stage(null, 93, Key.MoraleOnHit, empty, [], false, source.Table);
            }
            Reject(() => ApplySettings.ApplyEffectsOnly(root, exe, start, first, false, null), check, "missing sources");
            var stale = custom.ToArray();
            stale[52] = 51;
            File.WriteAllBytes(account, stale);
            Reject(() => ApplySettings.ApplyEffectsOnly(root, exe, start, first, false, source), check, "stale sources");
            Reject(() => Apply(first), check, "late reference in second effect");
            check(Bytes().AsSpan().SequenceEqual(initial), name + " refusals leave program intact");
            File.WriteAllBytes(account, custom);
            Apply(first, true);
            var saved = State();
            var snapshot = Bytes();
            var flags = PersonalityEffects.TacticDamageReduction | PersonalityEffects.ConfusionOnNormalHit |
                PersonalityEffects.CustomOfficerSelection;
            if (!traits.HasValue) flags |= PersonalityEffects.PercentDamageReduction |
                PersonalityEffects.Range | PersonalityEffects.MoraleOnHit;
            check(saved.Bindings == first && saved.Effects == flags && saved.NativeEffects == native &&
                saved.CustomTraits28 == traits && saved.Gate == start.Gate && saved.Tooltip == start.Tooltip &&
                !snapshot.AsSpan().SequenceEqual(initial), name + " add and reopen");
            using (var reader = new PEReader(new MemoryStream(snapshot)))
            {
                var code = reader.GetSectionData(0x21dde80).GetContent(0, 16).AsSpan();
                int firstId = BinaryPrimitives.ReadInt32LittleEndian(code[9..]);
                check(firstId == (traits.HasValue ? 259 : 256) && firstId + code[15] == 355,
                    name + " officer selection upper and lower boundaries");
            }
            var roster = new RosterSource(() => shared, () => exe);
            var conflict256 = custom.ToArray();
            conflict256[1] = 0;
            File.WriteAllBytes(account, conflict256);
            if (name == "original")
                check(RosterLoader.Read(roster, false, true, "").Entries.Single().Id == 256, "original 100 slots retained");
            else
                Reject(() => RosterLoader.Read(roster, false, true, ""), check, "effect support does not allow slot 256");
            File.WriteAllBytes(account, custom);
            if (traits.HasValue)
            {
                CheckOriginalSites(initial, snapshot, check);
                PatchService.SaveCombination28(exe, saved, traits.Value, saved.Gate, !saved.Tooltip);
                var switched = State();
                check(switched.Tooltip != saved.Tooltip && switched.Bindings == first && switched.Effects == flags &&
                    switched.CustomTraits28 == traits, "toggle tooltip while effects are active");
                PatchService.SaveCombination28(exe, switched, traits.Value, saved.Gate, saved.Tooltip);
                check(Bytes().AsSpan().SequenceEqual(snapshot), "tooltip restore preserves effects");
            }
            var moved = first.Stage(51, 55, Key.TacticDamageReduction, first, [], false, source.Table);
            var backup = exe + (traits.HasValue ? ".custom-traits-28-backup" : ".siege-backup");
            var prior = File.ReadAllBytes(backup);
            {
                File.Delete(backup);
                var unsupported = State();
                Console.WriteLine($"missing backup: enabled={unsupported.SupportsEffects} 041={unsupported.Bindings.Get(41)} 051={unsupported.Bindings.Get(51)}");
                check(!unsupported.SupportsEffects && unsupported.UnverifiedEffects && unsupported.Bindings == empty,
                    "missing backup must not infer 041 from the flag for 051");
                Reject(() => Apply(moved, true), check, "unconfirmed mapping cannot be committed");
                check(Bytes().AsSpan().SequenceEqual(snapshot) && !File.Exists(backup),
                    "failed change did not recreate missing backup or modify host");
                File.WriteAllBytes(backup, prior);
            }
            if (name == "other")
            {
                var damaged = snapshot.ToArray();
                int marker = damaged.AsSpan().IndexOf("KHE1"u8);
                check(marker > 0, "dynamic marker present");
                damaged[marker + 6] = 0;
                File.WriteAllBytes(exe, damaged);
                var broken = State();
                check(!broken.SupportsEffects && broken.Bindings == empty && broken.UnverifiedEffects,
                    "incomplete layout cannot publish inferred bindings");
                Reject(() => Apply(moved), check, "partial mapping rejected");
                check(Bytes().AsSpan().SequenceEqual(damaged), "no overwrite of damaged image");
                File.WriteAllBytes(exe, snapshot);
            }
            var foreign = prior.ToArray();
            foreign[^1] ^= 0x40;
            File.WriteAllBytes(backup, foreign);
            Reject(() => Apply(moved, true), check, "foreign backup");
            check(Bytes().AsSpan().SequenceEqual(snapshot) && File.ReadAllBytes(backup).AsSpan().SequenceEqual(foreign),
                "mismatched backup and current image untouched");
            File.WriteAllBytes(backup, prior);
            bool injected = false;
            try
            {
                Apply(moved, true, () => { injected = true; throw new IOException("TE forced failure"); });
                throw new Exception("missing injected failure");
            }
            catch (IOException error) when (injected && error.Message == "TE forced failure") { }
            check(injected && Bytes().AsSpan().SequenceEqual(snapshot) && State().Bindings == first,
                "failed switch restores previously applied slots");
            Apply(moved, true);
            var final = State();
            check(final.Bindings == moved && final.Bindings.Get(51) == null &&
                final.Bindings.Get(55) == Key.TacticDamageReduction && final.Effects == flags, name + " replace ID");
            var afterMove = Bytes();
            Reject(() => ApplySettings.ApplyEffectsOnly(root, exe, saved, empty, false, Sources()), check, "stale bindings");
            check(Bytes().AsSpan().SequenceEqual(afterMove), "reject stale state without overwrite");
            if (traits.HasValue) CheckOriginalSites(initial, afterMove, check);
            Apply(empty);
            check(Bytes().AsSpan().SequenceEqual(initial) && State().Bindings == empty &&
                File.ReadAllBytes(shared).AsSpan().SequenceEqual(fixedBytes) &&
                File.ReadAllBytes(account).AsSpan().SequenceEqual(custom), name + " exact restoration");
            if (name == "other")
            {
                var receipt = shared + ".kanhai-040";
                Apply(empty.With(40, Key.PercentDamageReduction));
                check(State().Bindings.UsesHistorical040 && File.ReadAllBytes(receipt) is [15] &&
                    !File.ReadAllBytes(shared).AsSpan().SequenceEqual(fixedBytes), "040 conversion on compatible layout");
                Apply(empty);
                check(File.ReadAllBytes(receipt) is [0] && File.ReadAllBytes(shared).AsSpan().SequenceEqual(fixedBytes) &&
                    Bytes().AsSpan().SequenceEqual(initial), "040 restored, receipt reset");
            }
            if (traits.HasValue)
            {
                var single = empty.With(41, Key.TacticDamageReduction);
                Apply(single);
                check(State().Bindings == single && State().Effects == PersonalityEffects.TacticDamageReduction,
                    name + " default 041 alone, no officer extension");
                CheckOriginalSites(initial, Bytes(), check);
                Apply(empty);
                check(Bytes().AsSpan().SequenceEqual(initial), name + " default 041 exact restoration");
            }
            if (name == "other")
            {
                File.Delete(backup);
                var occupied = initial.ToArray();
                using var reader = new PEReader(new MemoryStream(initial));
                const int rva = 0x168c81;
                var section = reader.PEHeaders.SectionHeaders[reader.PEHeaders.GetContainingSectionIndex(rva)];
                occupied[section.PointerToRawData + rva - section.VirtualAddress] ^= 1;
                File.WriteAllBytes(exe, occupied);
                Reject(() => Apply(first), check, "occupied position");
                check(Bytes().AsSpan().SequenceEqual(occupied) && !File.Exists(backup), "refuse before first write");
            }
            Console.WriteLine($"PASS TC-F01-032 {name} native={native} requested={flags}");
        }
        finally
        {
            foreach (var file in new[] { exe, exe + ".siege-backup", exe + ".custom-traits-28-backup" })
                if (File.Exists(file) && !File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint)) File.Delete(file);
        }
    }

    private static void CheckOriginalSites(byte[] before, byte[] after, Action<bool, string> check)
    {
        using var reader = new PEReader(new MemoryStream(before));
        int Offset(int rva)
        {
            var section = reader.PEHeaders.SectionHeaders.Single(s =>
                rva >= s.VirtualAddress && rva - s.VirtualAddress < s.SizeOfRawData);
            return section.PointerToRawData + (rva - section.VirtualAddress);
        }
        check(after.AsSpan(Offset(0x21ddb00) + 0x51, 2) is [0xeb, 0x05],
            "preserve native proportional 040, skip historical constant 25");
        foreach (var (rva, length) in new[] { (0x15c45c, 7), (0x16abd1, 8), (0x1d76c, 15),
                     (0x15e96d, 9), (0x15e994, 9), (0x160fb6, 12) })
        {
            int at = Offset(rva);
            int handler = Offset(rva + 5 + BinaryPrimitives.ReadInt32LittleEndian(before.AsSpan(at + 1)));
            check(before[at] == 0xe9 && after.AsSpan(at, length).SequenceEqual(before.AsSpan(at, length)) &&
                after.AsSpan(handler, 48).SequenceEqual(before.AsSpan(handler, 48)), $"native site {rva:X} preserved");
        }
    }

    public static void Run(Action<bool, string> check)
    {
        SourcePaths(check);
        byte[] original = SyntheticTable();
        byte[] initial = original.ToArray();
        DynamicLayouts(original, check);
        OldAndCurrent(original, check);
        Multiple(original, 89, Key.MoraleOnHit, check);
        Multiple(original, 105, Key.Range, check);
        var legacy = PersonalityEffectDefinitions.All.Where(effect => effect.DefaultId.HasValue).ToArray();
        check(legacy.Length == 5, "F01 legacy layout exercises all five original behaviors");
        foreach (var effect in legacy)
        {
            byte source = PersonalityEffectDefinitions.DefaultId(effect.Key);
            byte target = source == 41 ? (byte)42 : (byte)41;
            var from = EffectBindings.Empty.With(source, effect.Key);
            foreach (byte slot in new byte[] { 0, 1, 40, 41, 42, 56, 89, 105, 255 })
            {
                if (slot == source || (source != 40 && slot == target)) continue;
                Reject(() => from.Change(source, slot, effect.Key, from, EffectBindings.Offline), check, $"unsupported {source}/{slot}");
            }
            if (source == 40)
            {
                var fake = from.Change(source, target, effect.Key, from, (_, _) => true);
                Reject(() => PatchService.ApplyLegacyEffectLayout(original, fake, false), check, "040 native dispatch");
                continue;
            }
            var moved = from.Change(source, target, effect.Key, from, EffectBindings.Offline);
            Reject(moved.EnsureOriginalLayout, check, "production remains guarded");
            RoundTrip(original, source, target, effect.Key, check);
            foreach (bool officer in new[] { false, true })
            {
                Verify(original, from, moved, officer, source, target, effect.Key, check);
                check(original.AsSpan().SequenceEqual(initial), "input unchanged");
            }
        }
    }

    private static void DynamicLayouts(byte[] original, Action<bool, string> check)
    {
        var keys = new[] { Key.PercentDamageReduction, Key.TacticDamageReduction, Key.ConfusionOnNormalHit,
            Key.MoraleOnHit, Key.Range };
        var empty = EffectBindings.Empty;
        var names = Enumerable.Repeat("", 119).ToArray();
        byte[] slots = [52, 58, 61, 93, 104];
        var snapshot = original.ToArray();
        for (int i = 0; i < keys.Length; i++)
        {
            var single = empty.Stage(null, slots[i], keys[i], empty, [], false, names);
            var result = PatchService.ApplyEffectLayout(original, single, false);
            var read = PatchService.ReadEffectState(result);
            check(read.Bindings == single && read.Flags == Flags(keys[i], false) &&
                PatchService.RemoveEffectLayout(result).AsSpan().SequenceEqual(snapshot),
                $"TC-F01-029 single restore {keys[i]}");
            var next = single.Stage(slots[i], 78, keys[i], single, [], false, names);
            var changed = PatchService.CommitEffectLayout(result, read, next, []);
            var again = PatchService.ReadEffectState(changed);
            check(again.Bindings == next && again.Flags == read.Flags && again.Bindings.Get(slots[i]) == null,
                "TC-F01-029 changed slot same flags");
            Reject(() => PatchService.CommitEffectLayout(changed, read, empty, []), check, "stale dynamic layout");
            Reject(() => PatchService.CommitEffectLayout(result, read, next, [new(78, "固定", 7, "样例", 1, 0)]),
                check, "late dynamic reference");
            check(PatchService.CommitEffectLayout(changed, again, empty, []).AsSpan().SequenceEqual(snapshot),
                "TC-F01-029 remove after move");
        }

        foreach (byte[] targets in new byte[][] { slots, [105, 42, 41, 52, 89], [40, 89, 105, 41, 42] })
        {
            var draft = empty;
            for (int i = 0; i < keys.Length; i++)
                draft = draft.Stage(null, targets[i], keys[i], empty, [], false, names);
            var image = PatchService.ApplyEffectLayout(original, draft, true);
            var state = PatchService.ReadEffectState(image);
            check(state.Bindings == draft && (int)state.Flags == 63 && !state.LegacyBattle,
                "TC-F01-029 five + selection");
            var inspect = PatchService.InspectEffectLayout(image, "");
            check(!inspect.SupportsEffects, "untrusted synthetic image must not authorize editing");
            check(PatchService.RemoveEffectLayout(image).AsSpan().SequenceEqual(snapshot),
                "TC-F01-029 full restore");
            check(original.AsSpan().SequenceEqual(snapshot), "TC-F01-029 inputs unchanged");
            foreach (var at in new[] { 0x21dd8b0, 0x21dd8b5, 0x21dd400, 0x21ddb20, 0x21dd615 })
            {
                var corrupt = image.ToArray();
                corrupt[at] ^= 0x80;
                Reject(() => PatchService.ReadEffectState(corrupt), check, $"TC-F01-029 corrupted {at:x}");
                Reject(() => PatchService.RemoveEffectLayout(corrupt), check, "no guessed restore");
            }
            Console.WriteLine($"MixedCode {string.Join(",", targets)} " +
                Convert.ToHexString(image.AsSpan(0x21dd400, 0xb00)));
        }
    }

    private static PersonalityEffects Flags(Key key, bool officer) =>
        (officer ? PersonalityEffects.CustomOfficerSelection : PersonalityEffects.None) | (key switch
        {
            Key.PercentDamageReduction => PersonalityEffects.PercentDamageReduction,
            Key.TacticDamageReduction => PersonalityEffects.TacticDamageReduction,
            Key.ConfusionOnNormalHit => PersonalityEffects.ConfusionOnNormalHit,
            Key.MoraleOnHit => PersonalityEffects.MoraleOnHit,
            Key.Range => PersonalityEffects.Range,
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        });

    private static void RoundTrip(byte[] original, byte source, byte target, Key key, Action<bool, string> check)
    {
        var before = EffectBindings.Empty.With(40, Key.PercentDamageReduction).With(source, key);
        var start = PatchService.ApplyLegacyEffectLayout(original, before, true);
        var snapshot = start.ToArray();
        var frozen = PatchService.ReadEffectState(snapshot);
        bool Offered(bool offline, EffectReference[] rows) => before.Options(source, before, rows, offline)
            .Any(c => c.Slot == target && c.Key == key && c.Reason is null);
        check(Offered(true, []) && !Offered(false, []), "F01 shared choices distinguish capability");
        Reject(() => before.Stage(source, target, key, before, [], false), check, "production move");
        Reject(() => before.Stage(source, 56, key, before, [], true), check, "056");
        var draft = before.Stage(source, target, key, before, [], true);
        foreach (byte occupied in new[] { source, target })
        {
            EffectReference[] refs = [new(occupied, "自建", 1, "样例", 2, 0)];
            check(!Offered(true, refs), "F01 referenced endpoint hidden");
            Reject(() => before.Stage(source, target, key, before, refs, true), check, "reference at edit");
            Reject(() => PatchService.CommitLegacyEffectLayout(start, frozen, draft, refs), check, "late reference");
        }
        Reject(() => PatchService.CommitLegacyEffectLayout(start, frozen with { Bindings = draft }, before, []), check, "stale baseline");
        check(start.AsSpan().SequenceEqual(snapshot), "rejected requests preserve all bytes");
        var changed = PatchService.CommitLegacyEffectLayout(start, frozen, draft, []);
        check(start.AsSpan().SequenceEqual(snapshot) && !changed.AsSpan().SequenceEqual(start), "isolated commit");
        var state = PatchService.InspectEffectLayout(changed.ToArray(), "");
        check(state.OfflineLayout && !state.SupportsEffects && state.Bindings == draft &&
            state.Effects == (Flags(key, true) | PersonalityEffects.PercentDamageReduction) &&
            state.Bindings.Get(40) == Key.PercentDamageReduction && state.Bindings.Get(source) == null &&
            state.Bindings.Get(target) == key, "complete offline state");
        check(state == PatchService.InspectEffectLayout(changed.ToArray(), ""), "repeat inspection");
        Reject(state.Bindings.EnsureOriginalLayout, check, "reopened layout protected");
        var updated = PatchService.ReadEffectState(changed.ToArray());
        var removed = PatchService.CommitLegacyEffectLayout(changed, updated, draft.Without(target), []);
        var expected = PatchService.ApplyLegacyEffectLayout(original, before.Without(source), true);
        check(removed.AsSpan().SequenceEqual(expected), "remove only migrated effect, retain 040 and selection");
        var back = PatchService.CommitLegacyEffectLayout(changed, updated, before, []);
        check(back.AsSpan().SequenceEqual(start), "reverse entire operation");
        byte[] live = changed.ToArray();
        ApplySettings.RestoreIfOwned(start, changed, () => live, () => live = snapshot.ToArray(), "fixture");
        check(live.AsSpan().SequenceEqual(start), "rollback after commit");
        Console.WriteLine($"shared roundtrip {source:D3}->{target:D3} + 040 + custom");
    }

    private static void Multiple(byte[] original, byte extra, Key second, Action<bool, string> check)
    {
        var before = EffectBindings.Empty.With(41, Key.TacticDamageReduction).With(extra, second);
        var pending = before.Stage(41, 42, Key.TacticDamageReduction, before, [], true);
        Reject(() => pending.Stage(extra, 41, second, before, [], true), check, "reuse before reopening");
        var start = PatchService.ApplyLegacyEffectLayout(original, before, false);
        var first = PatchService.ReadEffectState(start.ToArray());
        var one = PatchService.CommitLegacyEffectLayout(start, first, pending, []);
        var secondState = PatchService.ReadEffectState(one.ToArray());
        var reopened = secondState.Bindings;
        var both = reopened.Stage(extra, 41, second, reopened, [], true);
        Reject(() => PatchService.CommitLegacyEffectLayout(start, first, both, []), check, "direct takeover");
        var two = PatchService.CommitLegacyEffectLayout(one, secondState, both, []);
        var view = PatchService.InspectEffectLayout(two.ToArray(), "");
        check(view.OfflineLayout && !view.SupportsEffects && view.Bindings == both &&
            view.Bindings.Get(42) == Key.TacticDamageReduction && view.Bindings.Get(41) == second &&
            view.Bindings.Get(extra) is null && view.Effects == (Flags(second, false) | PersonalityEffects.TacticDamageReduction),
            "two moves and exact flags");
        check(PatchService.CommitLegacyEffectLayout(two, PatchService.ReadEffectState(two.ToArray()), pending, []).AsSpan().SequenceEqual(one),
            "undo second move");
        check(PatchService.RemoveEffectLayout(two).AsSpan().SequenceEqual(original), "remove both");
        MixedPreview(view.Bindings, extra, check);
        var names = RosterResources.Effects(view.Bindings).ToDictionary(x => x.Id, x => x.Name);
        check(names[42] == "战法减伤" && names[41] == (extra == 89 ? "普攻削士气" : "射程增加") &&
            !names.ContainsKey(extra), "reopened mixed names");
        Console.WriteLine($"staged 041->042 then {extra:D3}->041");
    }


    private static void SourcePaths(Action<bool, string> check)
    {
        const string shared = @"C:\fixture\A\0010_SC\fixdataex.s14";
        const string custom = @"C:\fixture\A\Profile\u1\Saves\editpersonalitySC.s14";
        foreach (var (path, kind, expected) in new[]
        {
            (shared, RosterKind.FixedPersonality, true),
            (shared.ToUpperInvariant(), RosterKind.FixedPersonality, true),
            (shared.Replace(@"\A\", @"\B\"), RosterKind.FixedPersonality, false),
            (shared + ".bak", RosterKind.FixedPersonality, false),
            (shared, RosterKind.CustomPersonality, false),
            (custom, RosterKind.FixedPersonality, false),
            (custom, RosterKind.CustomOfficer, false),
            (shared, RosterKind.ScenarioOfficer, false),
            (custom, RosterKind.CustomPersonality, true),
            (custom.Replace("u1","u2").ToUpperInvariant(), RosterKind.CustomPersonality, true),
            (custom.Replace(@"\A\", @"\A2\"), RosterKind.CustomPersonality, false),
            (custom.Replace("Profile", "Profile2"), RosterKind.CustomPersonality, false),
            (custom.Replace(@"u1\", ""), RosterKind.CustomPersonality, false),
            (custom.Replace("u1", @"u1\nested"), RosterKind.CustomPersonality, false),
            (custom.Replace("Saves", "Save"), RosterKind.CustomPersonality, false),
            (custom.Replace("editpersonalitySC", "editofficerSC"), RosterKind.CustomPersonality, false)
        })
            check(RosterSource.BelongsToGame(shared, path, kind) == expected, $"F08 source {kind} {path}");
    }

    private static void OldAndCurrent(byte[] original, Action<bool, string> check)
    {
        var from = EffectBindings.Empty.With(41, Key.TacticDamageReduction);
        var moved = from.Stage(41, 42, Key.TacticDamageReduction, from, [], true);
        var modern = PatchService.ApplyLegacyEffectLayout(original, from, false);
        var previous = modern.ToArray();
        var owner = typeof(PatchService).GetNestedType("PersonalityEffectPatch", BindingFlags.NonPublic)!;
        object Field(string name) => owner.GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        void Legacy(object site)
        {
            var type = site.GetType();
            ((byte[])type.GetProperty("Patched")!.GetValue(site)!).CopyTo(previous,
                (int)type.GetProperty("Rva")!.GetValue(site)!);
        }
        Legacy(Field("LegacyBattleDescriptionHook"));
        Legacy(Field("LegacyBattleHandlers"));
        foreach (object site in (Array)Field("LegacyBattleDescriptionComposer")) Legacy(site);
        var old = PatchService.ReadEffectState(previous);
        var current = PatchService.ReadEffectState(modern);
        var officer = PatchService.ReadEffectState(PatchService.ApplyLegacyEffectLayout(original, from, true));
        check(old.LegacyBattle && !current.LegacyBattle && old.Bindings == from &&
              current.Bindings == from && old.Flags == current.Flags && officer.Bindings == from &&
              old != current && officer != current, "distinguish old, current, and officer selection");
        Reject(() => PatchService.CommitLegacyEffectLayout(modern, old, moved, []), check, "changed template");
        Reject(() => PatchService.CommitLegacyEffectLayout(previous, current, moved, []), check, "stale modern");
        Reject(() => PatchService.CommitLegacyEffectLayout(modern, officer, moved, []), check, "selection changed");
        check(PatchService.CommitLegacyEffectLayout(previous, old, from, []).AsSpan().SequenceEqual(previous),
            "unchanged legacy template preserved");
        check(PatchService.RemoveEffectLayout(previous).AsSpan().SequenceEqual(original), "restore legacy");
        var changed = PatchService.CommitLegacyEffectLayout(previous, old, moved, []);
        var now = PatchService.ReadEffectState(changed);
        check(!now.LegacyBattle && now.Bindings == moved && now.Flags == old.Flags, "migrate old template");
        check(PatchService.CommitLegacyEffectLayout(changed, now, from, []).AsSpan().SequenceEqual(modern),
            "reverting mapping uses current template");
        byte[] restored = changed;
        ApplySettings.RestoreIfOwned(previous, changed, () => restored, () => restored = previous.ToArray(), "fixture");
        check(restored.AsSpan().SequenceEqual(previous) && PatchService.ReadEffectState(restored) == old,
            "rollback restores legacy bytes and identity");
    }

    private static void MixedPreview(EffectBindings bindings, byte extra, Action<bool, string> check)
    {
        foreach (int first in new[] { 49, 52 })
        {
            var row = new byte[63];
            row[first] = 42;
            row[first + 1] = 30;
            int second = 101 - first;
            row[second] = 41;
            BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(second + 1), extra == 89 ? (short)360 : (short)1);
            string text = CustomPersonalityText.Describe(row, bindings);
            string other = extra == 89 ? "60% 概率使目标士气减少 3 点" : "射程增加 1 格";
            string tactic = "所受战法伤害减少 30%";
            check(text.Contains(tactic) && text.Contains(other) &&
                  (text.IndexOf(tactic, StringComparison.Ordinal) < text.IndexOf(other, StringComparison.Ordinal)) == (first == 49),
                  "mixed descriptions in both positions " + text);
        }
    }


    private static void Verify(byte[] original, EffectBindings from, EffectBindings moved,
        bool officer, byte source, byte target, Key key, Action<bool, string> check)
    {
        var first = PatchService.ApplyLegacyEffectLayout(original, from, officer);
        var next = PatchService.ApplyLegacyEffectLayout(original, moved, officer);
        if (source == 41 && !officer)
        {
            Console.WriteLine("TacticDefault " + Convert.ToHexString(first.AsSpan(0x21DDB00, 190)));
            Console.WriteLine("TacticMoved " + Convert.ToHexString(next.AsSpan(0x21DDB00, 190)));
        }
        check(!first.AsSpan().SequenceEqual(next), "same behavior, distinct layout");
        var reopened = PatchService.ReadEffectLayout(next.ToArray());
        var inspection = PatchService.InspectEffectLayout(next, "");
        check(inspection.OfflineLayout && !inspection.SupportsEffects && inspection.Bindings == moved &&
              inspection.Effects == Flags(key, officer) &&
              inspection.Detail.Contains("离线") && inspection.Detail.Contains("无法") &&
              inspection.Detail.Contains("只读"), "offline image cannot enter production settings");
        check(reopened == moved && reopened.Get(source) == null && reopened.Get(target) == key &&
            reopened.Id(key) == target, $"reopen {source}/{target}");
        check(PatchService.ReadEffectLayout(first) == from, "prior layout still independent");
        var restored = PatchService.RemoveEffectLayout(next.ToArray());
        check(restored.AsSpan().SequenceEqual(original), "full restoration");
        check(PatchService.ApplyLegacyEffectLayout(restored, from, officer).AsSpan().SequenceEqual(first),
            "reapply exact prior table");
        int difference = 0;
        while (first[difference] == next[difference]) difference++;
        next[difference] ^= 0x80;
        Reject(() => PatchService.ReadEffectLayout(next), check, "unknown mixed layout");
        Console.WriteLine($"checked {source:D3}->{target:D3} custom={officer}");
    }

    private static void Reject(Action action, Action<bool, string> check, string name)
    {
        try { action(); }
        catch (InvalidDataException e) { check(!string.IsNullOrWhiteSpace(e.Message), name); return; }
        throw new InvalidOperationException("unexpected acceptance " + name);
    }

    // Sparse, non-runnable in-memory table. Only the offsets consumed by the reader exist.
    private static byte[] SyntheticTable()
    {
        var data = new byte[0x2200000];
        Convert.FromHexString("418B80A00000004881C40003000085C07407418B06C1E80290412906").CopyTo(data, 0x15c44a);
        "MZ"u8.CopyTo(data);
        data[0x3c] = 0x80;
        "PE"u8.CopyTo(data.AsSpan(0x80));
        data[0x86] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0xa8), data.Length);
        var type = typeof(PatchService).GetNestedType("PersonalityEffectPatch", BindingFlags.NonPublic)!;
        object Field(string name) => type.GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        static object Get(object item, string name) => item.GetType().GetProperty(name)!.GetValue(item)!;
        void Init(object site) => ((byte[])Get(site, "Original")).CopyTo(data, (int)Get(site, "Rva"));
        foreach (object item in (Array)Field("Effects"))
            foreach (object site in (Array)Get(item, "Sites")) Init(site);
        foreach (string name in new[] { "DescriptionHook", "BattleDescriptionHook", "BattleHandlers" })
            Init(Field(name));
        foreach (string name in new[] { "DescriptionComposer", "BattleDescriptionComposer" })
            foreach (object site in (Array)Field(name)) Init(site);
        return data;
    }
}
