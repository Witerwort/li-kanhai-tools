using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using LiKanhaiTools;
using Key = LiKanhaiTools.PersonalityEffectKey;

internal static class BattleTraitContracts
{
    private static readonly string[] Names =
        ["受击反弹兵损", "限制单段兵损", "兵力越少伤害越高", "受击提高攻军", "普攻削减敌将体力",
         "战法概率追加半威力伤害", "战法兵损转给另一敌军", "己方击破敌军后增伤", "部分兵损转为士气损失",
         "被击破时使周围敌军混乱"];
    private static readonly byte[] Slots = [52, 58, 59, 60, 61, 69, 73, 78, 88, 90];

    private static EffectBindings BindAll()
    {
        var table = Enumerable.Repeat("占用", 119).ToArray();
        foreach (byte slot in Slots) table[slot] = "";
        var active = EffectBindings.Empty;
        for (int i = 0; i < Names.Length; ++i)
            active = active.Stage(null, Slots[i], (Key)(i + 6), EffectBindings.Empty, [], false, table);
        return active;
    }

    internal static void VerifyEditor(Action<bool, string> check)
    {
        var active = BindAll();
        var layout = new TraitLayout(true, 259, 0);
        var offered = layout.Options(TraitChoices.Effect, RosterResources.Conditions, RosterResources.Effects(active))!;
        var ids = offered.Select(x => x.Id).ToArray();
        for (int i = 0; i < Slots.Length; ++i)
        {
            byte slot = Slots[i];
            var rule = active.Definition(slot)!;
            check(rule.Key == (Key)(i + 6) && rule.Name == Names[i] && rule.DefaultId == null,
                $"F01 separate registration {slot}");
            check(rule.Label(slot) == $"{slot:D3} {Names[i]}", $"TC-F01-012 binding label {slot}");
            check(offered.Count(x => x.Id == slot && x.Name == $"{slot:D3}  {Names[i]}") == 1,
                $"TC-F01-012 F08 choice {slot}");
            bool lastPlan = i == 9;
            for (int n = -1; n <= 101; ++n)
            {
                check(rule.Accepts(n) == (lastPlan ? n is >= 11 and <= 99 && n % 10 != 0 : n is >= 1 and <= 100),
                    $"F08 valid range {slot}/{n}");
                byte[] fresh = [slot, (byte)n, (byte)(n >> 8)];
                check(active.InvalidBattleValue([0, 0, 0], fresh) == (rule.Accepts(n) ? null : rule),
                    $"F08 invalid value prevents saving {slot}/{n}");
                check(active.InvalidBattleValue(fresh.ToArray(), fresh) == null,
                    $"F08 unrelated edit preserves old field {slot}/{n}");
            }
            foreach (int position in new[] { 1, 2 })
            {
                var rows = new byte[63 * 2];
                for (int row = 0; row < 2; ++row)
                {
                    int value = lastPlan ? (row == 0 ? 33 : 52) : (row == 0 ? 25 : 40);
                    int offset = row * 63;
                    var expected = rows.ToArray();
                    int at = offset + (position == 1 ? 49 : 52);
                    expected[at] = slot;
                    expected[at + 1] = (byte)value;
                    void Put(string label, object input) =>
                        check(layout.Set(rows, offset, 259 + row, layout[label], input, 0, ids,
                            (_, _, _, _) => throw new Exception("Unexpected text field")), $"F08 {label} {value}");
                    Put($"效果 {position}", (int)slot);
                    Put($"数值 {position}", value.ToString());
                    check(rows.SequenceEqual(expected), $"F08 only target bytes {slot}/{row}/{position}");
                    var message = RosterResources.TraitPreview(rows, offset, active)!;
                    check(lastPlan
                        ? message.Contains($"{value / 10} 格") && message.Contains($"{value % 10} 日") &&
                            message.Contains("混乱") && !message.Contains("士气")
                        : message.Contains(value.ToString()), $"F08 independent value {slot}/{row}");
                    if (i == 3)
                        check(message.Contains("攻军") && !message.Contains("反击"), "F08 daily hits raise attack");
                }
                check(RosterResources.TraitPreview(rows, 0, active) != RosterResources.TraitPreview(rows, 63, active),
                    $"F08 shared binding with different parameters {slot}/{position}");
            }
        }
        var both = new byte[63];
        both[49] = Slots[0];
        both[50] = 25;
        both[52] = Slots[9];
        both[53] = 52;
        var before = both.ToArray();
        var preview = RosterResources.TraitPreview(both, 0, active)!;
        check(preview.Contains("25%") && preview.Contains("5 格") && preview.Contains("2 日") &&
              !preview.Contains("士气") && both.SequenceEqual(before), "F08 independent paired values");
        check(!RosterResources.TraitPreview(both, 0, EffectBindings.Empty)!.Contains("混乱"),
            "F08 unapplied binding is not active");
        check(active.InvalidBattleValue([52, 25, 0], [52, 0, 0])?.Key == Key.Reflect &&
              active.InvalidBattleValue([90, 33, 0], [90, 30, 0])?.Key == Key.LastPlan &&
              active.InvalidBattleValue([90, 30, 0], [90, 33, 0]) == null &&
              active.InvalidBattleValue([90, 30, 0], [0, 30, 0]) == null,
              "F08 editing parameter, correction and removal");
    }

    // Read a caller-supplied offline image and exercise the real patcher in memory only.
    internal static void VerifyImage(Action<bool, string> check, Stream input, bool paired)
    {
        using var stream = new BinaryReader(input);
        int size = paired ? stream.ReadInt32() : 0x2000000;
        if (size is < 0x1b00000 or > 0x2000000) throw new InvalidDataException("Image size");
        var original = stream.ReadBytes(size);
        var digest = SHA256.HashData(original);
        bool v28 = PatchService.CustomTraitsState(original).HasValue;
        byte[] trusted = paired ? stream.ReadBytes(0x2000000) : v28 ? [] : File.ReadAllBytes(Path.GetFullPath(
            "../../../fixtures/gate-launch-te/fixture.dat.siege-backup", AppContext.BaseDirectory));
        if (stream.BaseStream.ReadByte() >= 0) throw new InvalidDataException("Unexpected trailing input");
        PatchService.FeatureState Read(byte[] data) => v28 ? PatchService.Inspect28(data) :
            PatchService.TryMatch(data, trusted) ?? throw new InvalidDataException("2.7 state unknown");
        var prior = Read(original);
        var before = PatchService.ReadEffectState(original);
        check(prior.SupportsEffects && prior.Bindings == before.Bindings, "F01 prior feature state");
        var active = before.Bindings;
        var table = Enumerable.Repeat("", 119).ToArray();
        for (int i = 0; i < Slots.Length; ++i)
            active = active.Stage(null, Slots[i], (Key)(i + 6), before.Bindings, [], false, table);
        var image = PatchService.CommitEffectLayout(original, before, active, []);
        check(SHA256.HashData(original).SequenceEqual(digest), "F01 immutable input");
        var state = Read(image);
        check(state.Bindings == active && state.SupportsEffects && !state.UnverifiedEffects &&
              state.Effects.HasFlag(PersonalityEffects.BattleTraits) && PatchService.ReadEffectLayout(image) == active,
              "F01 ten mappings read back");
        check(state.ObserverSave == prior.ObserverSave && state.Alliance == prior.Alliance &&
              state.AllianceOptions == prior.AllianceOptions && state.NativeEffects == prior.NativeEffects &&
              state.CustomTraits28 == prior.CustomTraits28 && state.Gate == prior.Gate &&
              state.Tooltip == prior.Tooltip, "F01 preserve F10/custom traits/gate/tooltip/observer");
        var baseline = PatchService.ReadEffectState(image);
        var moved = active.Stage(Slots[0], 91, Key.Reflect, active, [], false, table);
        void Reject(Action action, string name)
        {
            try { action(); }
            catch (InvalidDataException) { check(true, name); return; }
            throw new InvalidOperationException(name);
        }
        Reject(() => PatchService.CommitEffectLayout(image, before, moved, []), "F01 stale baseline");
        Reject(() => PatchService.CommitEffectLayout(image, baseline, moved,
            [new(Slots[0], "F08", 260, "sample", 2, 40)]), "F01 referenced remap");
        var alternate = PatchService.CommitEffectLayout(image, baseline, moved, []);
        check(Read(alternate).Bindings == moved, "F01 remap readback");
        check(PatchService.CommitEffectLayout(alternate, PatchService.ReadEffectState(alternate),
            active, []).AsSpan().SequenceEqual(image), "F01 remap roundtrip");
        check(PatchService.RemoveEffectLayout(image).AsSpan().SequenceEqual(
              PatchService.RemoveEffectLayout(original)), "F01 exact PE restore");
        if (paired)
        {
            var backupHash = SHA256.HashData(trusted);
            // Explicitly request the newest F10 layout in the production combination planner.
            var target = v28
                ? PatchService.PlanCombination28(original, prior.CustomTraits28!.Value, prior.Gate, prior.Tooltip,
                    trusted, active, state.Effects, prior.ObserverSave, true, prior.AllianceOptions)
                : PatchService.PlanChange(trusted, state.Effects, prior.Hook, prior.Yangping, prior.Heart, prior.Policy,
                    prior.Gate, prior.Tooltip, active, prior.ObserverSave, true, prior.AllianceOptions);
            var loaded = Read(target);
            check(loaded.Alliance && !loaded.AllianceUpgrade && loaded.Bindings == active &&
                loaded.ObserverSave == prior.ObserverSave && loaded.CustomTraits28 == prior.CustomTraits28 &&
                loaded.Gate == prior.Gate && loaded.Tooltip == prior.Tooltip && loaded.SupportsEffects,
                "F01 latest F10 with all ten effects after planning");
            var second = v28
                ? PatchService.PlanCombination28(target, loaded.CustomTraits28!.Value, loaded.Gate, loaded.Tooltip,
                    trusted, moved, loaded.Effects, loaded.ObserverSave, true, loaded.AllianceOptions)
                : PatchService.PlanChange(trusted, loaded.Effects, loaded.Hook, loaded.Yangping, loaded.Heart, loaded.Policy,
                    loaded.Gate, loaded.Tooltip, moved, loaded.ObserverSave, true, loaded.AllianceOptions);
            var saved = Read(second);
            check(saved.Bindings == moved && saved.Alliance && saved.AllianceOptions == loaded.AllianceOptions &&
                SHA256.HashData(original).SequenceEqual(digest) && SHA256.HashData(trusted).SequenceEqual(backupHash),
                "F01 remap on combined F10 program preserves inputs");
            Console.WriteLine($"BACKUP {Convert.ToHexString(backupHash)} F10=True remap=True");
        }
        using var pe = new PEReader(new MemoryStream(image));
        var section = pe.PEHeaders.SectionHeaders.Single(s => s.Name == ".khbt");
        var ram = pe.PEHeaders.SectionHeaders.Single(s => s.Name == ".khbs");
        check(((uint)section.SectionCharacteristics & 0xe0000000) == 0x60000000 &&
            ((uint)ram.SectionCharacteristics & 0xe0000000) == 0xc0000000 &&
            ram.VirtualAddress == section.VirtualAddress + 0x8000, "F01 split code and mutable state");
        var bytes = image.AsSpan(section.PointerToRawData, section.SizeOfRawData);
        check(bytes.Slice(32, Slots.Length).SequenceEqual(Slots), "F01 slot list in linked payload");
        foreach (int at in new[] { 32, 0x80, 0x102 })
        {
            bytes[at] ^= 1;
            Reject(() => PatchService.ReadEffectState(image), $"F01 tamper at {at}");
            bytes[at] ^= 1;
        }
        Console.WriteLine($"STATE {(v28 ? "2.8" : "2.7")} F10={state.Alliance} observer={state.ObserverSave} effects={state.Effects}");
        Console.WriteLine($"INPUT {Convert.ToHexString(digest)}");
        Console.WriteLine($"PAYLOAD {section.VirtualAddress:X} {Convert.ToBase64String(bytes)}");
    }
}
