using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using LiKanhaiTools;
using Key = LiKanhaiTools.PersonalityEffectKey;

internal static class BattleTraitContracts
{
    private static readonly string[] Names =
        ["受击反弹兵损", "限制单段兵损", "兵力越少伤害越高", "受击损兵提高攻军", "普攻概率削减敌主将体力",
         "战法概率追加半威力伤害", "所受战法兵损转给其他敌军", "己方击破敌军后增伤", "部分兵损转为敌军士气损失",
         "被击破时使周围敌军混乱"];
    private static readonly byte[] Slots = [52, 58, 59, 60, 61, 69, 73, 78, 88, 90];
    private static readonly (string Hint, string Preview)[] Accuracy =
    [
        ("实际兵损|25%|攻击者|照常损兵", "敌军普攻或战法|攻击部队|实际兵损的 37%|照常损兵|不会再触发"),
        ("每段|出征兵力|8%", "每段兵损|出征兵力的 37%|不低于 1 兵|分别计算"),
        ("出征|一整成|6%|8 档", "出征|一整成|37%|8 档|296%|补兵"),
        ("本旬|受击损兵|15%|4 层|换旬清零|只计一次", "本旬|实际兵损|攻军提高 37%|4 层|148%|换旬清零|追加伤害只计一次"),
        ("1～99|50%|100～9999|00 必定|250|100 表示必扣 1 点", "每次普攻|实际损兵|独立|50%|基础 37 点|15～29|30 点|至少保留 1 点|无每日次数或总额限制|可能加重伤病"),
        ("25%|一半威力|共用一次判定", "37%|一半威力|原目标|共用一次判定|不重复施加异常"),
        ("所受战法|30%|2 格|排除施法者", "所受战法兵损的 37%|本队 2 格|排除施法者|最近|仍由本队承担"),
        ("本队出征后|本势力|3%|10 层", "出征后|本势力|37%|10 层|370%|发动前"),
        ("20%|敌军士气|50 兵|1 点|8 点", "造成兵损的 37%|敌军士气损失|50 兵换 1 点|最多 8 点|实际扣除|仍扣兵"),
        ("十位|个位|1～9|3 格|混乱 3 日", "兵尽或士气溃败|本队 3 格|敌军混乱 7 日|主动撤销|剧情移除不触发")
    ];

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
            var detailed = rule.Preview(37)!;
            check(Accuracy[i].Hint.Split('|').All(rule.ValueHint.Contains) &&
                (i is 4 or 9 || rule.ValueHint.Contains("1～100")), $"TC-F01-016 hint {slot}");
            check(Accuracy[i].Preview.Split('|').All(detailed.Contains), $"TC-F01-016 preview {slot}");
            check(rule.Preview(0) == $"数值无效，{rule.ValueHint}", $"TC-F01-016 invalid {slot}");
            check(rule.Key == (Key)(i + 6) && rule.Name == Names[i] && rule.DefaultId == null,
                $"F01 separate registration {slot}");
            check(rule.Label(slot) == $"{slot:D3} {Names[i]}", $"TC-F01-012 binding label {slot}");
            check(offered.Count(x => x.Id == slot && x.Name == $"{slot:D3}  {Names[i]}") == 1,
                $"TC-F01-012 F08 choice {slot}");
            bool lastPlan = i == 9;
            for (int n = -1; n <= 101; ++n)
            {
                check(rule.Accepts(n) == (i == 4 ? n is >= 1 and <= 9999 : lastPlan ? n is >= 11 and <= 99 && n % 10 != 0 : n is >= 1 and <= 100),
                    $"F08 valid range {slot}/{n}");
                byte[] fresh = [slot, (byte)n, (byte)(n >> 8)];
                check(active.InvalidBattleValue([0, 0, 0], fresh) == (rule.Accepts(n) ? null : rule),
                    $"F08 invalid value prevents saving {slot}/{n}");
                check(active.InvalidBattleValue(fresh.ToArray(), fresh) == null,
                    $"F08 unrelated edit preserves old field {slot}/{n}");
            }
            if (i == 4)
            {
                foreach (int n in new[] { -32768, 0, 1, 2, 99, 100, 101, 130, 150, 200, 250, 299, 301, 350, 480, 500, 9900, 9999, 10000, 32767 })
                {
                    bool valid = n is >= 1 and <= 9999;
                    byte[] field = [slot, (byte)n, (byte)(n >> 8)];
                    check(rule.Accepts(n) == valid && (active.InvalidBattleValue([0,0,0], field) == null) == valid,
                        $"TC-F01-023 edit and save stamina {n}");
                    if (!valid) continue;
                    int amount = n < 100 ? n : n / 100;
                    int chance = n < 100 ? 50 : n % 100 == 0 ? 100 : n % 100;
                    var text = rule.Preview(n)!;
                    check(text.Contains($" {chance}%") && text.Contains($"基础 {amount} 点") &&
                        !text.Contains("每日限"), $"TC-F01-023 decoded stamina {n}");
                    var record = new byte[63];
                    foreach (int k in new[] { 1, 2 })
                    {
                        check(layout.Set(record, 0, 259, layout[$"效果 {k}"], (int)slot, 0, ids,
                            (_, _, _, _) => throw new Exception()), $"TC-F01-023 set effect {k}");
                        check(layout.Set(record, 0, 259, layout[$"数值 {k}"], n.ToString(), 0, ids,
                            (_, _, _, _) => throw new Exception()) && record.AsSpan(k == 1 ? 49 : 52, 3).SequenceEqual(field),
                            $"TC-F01-023 short field {n}/{k}");
                    }
                    check(RosterResources.TraitPreview(record, 0, active)!.Split(text).Length == 3,
                        $"TC-F01-023 independent stamina fields {n}");
                }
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
                    check(message.Contains(rule.Preview(value)!), $"TC-F01-016 complete preview {slot}/{position}/{value}");
                    check(lastPlan
                        ? message.Contains($"{value / 10} 格") && message.Contains($"{value % 10} 日") &&
                            message.Contains("混乱") && !message.Replace("士气溃败", "").Contains("士气")
                        : message.Contains(value.ToString()), $"F08 independent value {slot}/{row}");
                    if (i == 3)
                        check(message.Contains("攻军") && message.Contains("本旬") && !message.Contains("次日") &&
                            !message.Contains("反击"), "F08 ten-day period hits raise attack");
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
              !preview.Replace("士气溃败", "").Contains("士气") && both.SequenceEqual(before), "F08 independent paired values");
        check(!RosterResources.TraitPreview(both, 0, EffectBindings.Empty)!.Contains("混乱"),
            "F08 unapplied binding is not active");
        check(active.InvalidBattleValue([52, 25, 0], [52, 0, 0])?.Key == Key.Reflect &&
              active.InvalidBattleValue([90, 33, 0], [90, 30, 0])?.Key == Key.LastPlan &&
              active.InvalidBattleValue([90, 30, 0], [90, 33, 0]) == null &&
              active.InvalidBattleValue([90, 30, 0], [0, 30, 0]) == null,
              "F08 editing parameter, correction and removal");
    }

    // Emit only the changed code spans to the in-memory emulator. Never export a PE or a user record.
    private static void EmitText(string name, byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image));
        var section = pe.PEHeaders.SectionHeaders.Single(s => s.Name == ".khbt");
        using var data = new MemoryStream();
        foreach (var (rva, count) in new[] { (0x466f89, 8), (0x46735b, 8), (0x467495, 8), (0x21dd700, 0x780) })
            data.Write(pe.GetSectionData(rva).GetContent(0, count).AsSpan());
        data.Write(image.AsSpan(section.PointerToRawData, section.SizeOfRawData));
        if (name is "mixed" or "remap")
        {
            var first = pe.GetSectionData(0x243ed2).GetContent(0, 0x3f);
            var second = pe.GetSectionData(0x2441c2).GetContent(0, 0x3f);
            Console.WriteLine($"COLLECT {name} {Convert.ToBase64String(first.Concat(second).ToArray())}");
        }
        Console.WriteLine($"TEXT {name} {section.VirtualAddress:X} {Convert.ToBase64String(data.ToArray())}");
    }

    private static void VerifyText(Action<bool, string> check, byte[] original, byte[] trusted, bool v28,
        PatchService.FeatureState prior, Func<byte[], PatchService.FeatureState> read)
    {
        var before = PatchService.ReadEffectState(original);
        using var reader = new PEReader(new MemoryStream(original));
        var ext = reader.PEHeaders.SectionHeaders.SingleOrDefault(s => s.Name == ".khbt");
        string version = ext.SizeOfRawData > 0 ? System.Text.Encoding.ASCII.GetString(original, ext.PointerToRawData, 4) : "";
        bool old = version is "KHB1" or "KHB2" or "KHB3";
        check(prior.TraitTextUpgrade == old, "legacy tooltip identity");
        byte[] core = PatchService.RemoveEffectLayout(original);
        if (old)
        {
            var upgraded = PatchService.CommitEffectLayout(original, before, before.Bindings,
                [new(69, "F08", 269, "绝境", 1, 20), new(61, "F08", 269, "绝境", 2, 30)]);
            check(!upgraded.AsSpan().SequenceEqual(original) && !read(upgraded).TraitTextUpgrade &&
                PatchService.ReadEffectLayout(upgraded) == before.Bindings, $"{version} refresh with unchanged binding and references");
            var current = PatchService.ReadEffectState(upgraded);
            check(current.Flags == before.Flags &&
                PatchService.CommitEffectLayout(upgraded, current, current.Bindings, []).AsSpan().SequenceEqual(upgraded) &&
                PatchService.RemoveEffectLayout(upgraded).AsSpan().SequenceEqual(core), "upgrade stable, removal exact");
            if (!v28)
            {
                var planned = PatchService.PlanChange(trusted, prior.Effects, prior.Hook, prior.Yangping, prior.Heart,
                    prior.Policy, prior.Gate, prior.Tooltip, before.Bindings, prior.ObserverSave, prior.Alliance, prior.AllianceOptions);
                check(planned.AsSpan().SequenceEqual(upgraded), "same mappings refresh via 2.7 backup planner");
            }
            EmitText("upgraded", upgraded);
        }
        var custom = EffectBindings.Empty;
        byte[] ids = [78, 73, 69, 61, 60, 59, 58, 52, 42, 41];
        for (int i = 0; i < ids.Length; ++i)
            custom = custom.Change(null, ids[i], (Key)(i + 6), custom, EffectBindings.Approved);
        custom = custom.Change(null, 91, Key.ConfusionOnNormalHit, custom, EffectBindings.Approved);
        if (!prior.NativeEffects.HasFlag(PersonalityEffects.MoraleOnHit))
            custom = custom.Change(null, 88, Key.MoraleOnHit, custom, EffectBindings.Approved);
        if (!prior.NativeEffects.HasFlag(PersonalityEffects.Range))
            custom = custom.Change(null, 90, Key.Range, custom, EffectBindings.Approved);
        var mixed = PatchService.ApplyEffectLayout(core, custom, false);
        check(PatchService.ReadEffectLayout(mixed) == custom && !read(mixed).TraitTextUpgrade,
            "mixed tooltip readback");
        EmitText("mixed", mixed);
        // Check all three old signatures against both games. The installed 2.7 pair supplies the actual
        // KHB2 sample and the matching predecessor, including the user's legacy three/five effects.
        var legacy = typeof(BattleTraitPatch).GetMethod("Build",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        byte[] priorCore = !v28 && ext.SizeOfRawData > 0 ? BattleTraitPatch.Remove(original, out _) : core;
        foreach (int generation in new[] { 1, 2, 3 })
        {
            var oldImage = (byte[])legacy.Invoke(null, [priorCore, ids, generation])!;
            var stale = read(oldImage);
            string label = $"KHB{generation}";
            check(stale.TraitTextUpgrade && stale.TraitPeriodUpgrade == (generation < 3) && stale.Bindings.Id(Key.Reflect) == 78, $"{label} old mapping preserved");
            if (!v28 && version == label)
                check(oldImage.AsSpan().SequenceEqual(original), $"{label} matches installed sample");
            var backupHash = SHA256.HashData(oldImage);
            var planned = v28
                ? PatchService.PlanCombination28(oldImage, stale.CustomTraits28!.Value, stale.Gate,
                    stale.Tooltip, trusted, stale.Bindings, stale.Effects)
                : PatchService.PlanChange(trusted, stale.Effects, stale.Hook, stale.Yangping, stale.Heart,
                    stale.Policy, stale.Gate, stale.Tooltip, stale.Bindings, stale.ObserverSave, stale.Alliance, stale.AllianceOptions);
            var updated = read(planned);
            check(!updated.TraitTextUpgrade && !updated.TraitPeriodUpgrade && updated.Bindings == stale.Bindings &&
                updated.ObserverSave == stale.ObserverSave && updated.AllianceOptions == stale.AllianceOptions &&
                updated.NativeEffects == stale.NativeEffects && SHA256.HashData(oldImage).SequenceEqual(backupHash),
                $"{label} same bindings upgrade via dedicated backup");
            var committed = PatchService.CommitEffectLayout(oldImage, PatchService.ReadEffectState(oldImage),
                stale.Bindings, [new(60, "F08", 271, "断魂", 1, 2)]);
            check(committed.AsSpan().SequenceEqual(planned) && PatchService.RemoveEffectLayout(committed)
                .AsSpan().SequenceEqual(PatchService.RemoveEffectLayout(oldImage)), $"{label} upgrade and restore");
            if (v28 || generation != 2)
                EmitText(v28 && generation == 1 ? "legacy28" : $"khb{generation}-{(v28 ? 28 : 27)}", planned);
            using var oldPe = new PEReader(new MemoryStream(oldImage));
            var text = oldPe.PEHeaders.SectionHeaders.Single(s => s.Name == ".khbt");
            int start = text.PointerToRawData;
            var obsolete = oldImage.AsSpan(start + 0x100, generation == 3 ? 8404 : 8188);
            string oldHash = generation == 3 ? "EB1C39F1D0AB390FFA9222FD5DA1C35C21AC405D6ED7BE4FCB864DE7EC8A7C39"
                : "772406510F0304329E476BADA1A747941F474F03CCF43FD7A939C40353F0076E";
            check(Convert.ToHexString(SHA256.HashData(obsolete)) == oldHash, $"{label} exact prior payload");
            check(committed.AsSpan(start, 4).SequenceEqual("KHB4"u8) &&
                !committed.AsSpan(start + 0x100, obsolete.Length).SequenceEqual(obsolete) &&
                committed.AsSpan(start + 0x100, BattleTraitCode.Payload.Length).SequenceEqual(BattleTraitCode.Payload) &&
                PatchService.CommitEffectLayout(committed, PatchService.ReadEffectState(committed), stale.Bindings, [])
                    .AsSpan().SequenceEqual(committed), $"{label} stamina payload and stable reapply");
            foreach (int at in new[] {text.PointerToRawData + 3, text.PointerToRawData + 0x129, text.PointerToRawData + text.SizeOfRawData - 64})
            {
                oldImage[at] ^= 1;
                try { PatchService.ReadEffectLayout(oldImage); throw new InvalidOperationException($"{label} tamper accepted"); }
                catch (InvalidDataException) { check(true, $"{label} tamper rejected"); }
                finally { oldImage[at] ^= 1; }
            }
        }
        if (!v28 && !prior.NativeEffects.HasFlag(PersonalityEffects.MoraleOnHit))
        {
            using var mixedReader = new PEReader(new MemoryStream(mixed));
            var hook = mixedReader.GetSectionData(0x16abd1).GetContent(0, 8);
            var code = mixedReader.GetSectionData(0x21dd400).GetContent(0, 0x121);
            Console.WriteLine($"MORALE {Convert.ToBase64String(hook.Concat(code).ToArray())}");
            // Exercise the older three-action formatter without the extra battle formatter.
            var plain = custom.Without(91);
            var refreshed = PatchService.ApplyEffectLayout(core, plain, false);
            check(PatchService.RemoveEffectLayout(refreshed).AsSpan().SequenceEqual(core), "three-action restore");
            EmitText("plain", refreshed);
        }
        var one = EffectBindings.Empty.Change(null, 118, Key.LastPlan, EffectBindings.Empty, EffectBindings.Approved);
        var single = PatchService.CommitEffectLayout(mixed, PatchService.ReadEffectState(mixed), one, []);
        check(PatchService.ReadEffectLayout(single) == one &&
            PatchService.CommitEffectLayout(single, PatchService.ReadEffectState(single), EffectBindings.Empty, [])
                .AsSpan().SequenceEqual(core), "remove all but one then restore");
        EmitText("single", single);
        using var pe = new PEReader(new MemoryStream(single));
        var s = pe.PEHeaders.SectionHeaders.Single(h => h.Name == ".khbt");
        foreach (int p in new[] { s.PointerToRawData + s.SizeOfRawData - 64,
            s.PointerToRawData + 42, s.PointerToRawData + s.SizeOfRawData - 0x800 })
        {
            single[p] ^= 1;
            try { PatchService.ReadEffectLayout(single); throw new InvalidOperationException("text tamper accepted"); }
            catch (InvalidDataException) { check(true, "text tamper rejected"); }
            finally { single[p] ^= 1; }
        }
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
        if (paired) VerifyText(check, original, trusted, v28, prior, Read);
        // The installed 2.7 executable may already use these slots in another order.
        var clean = PatchService.RemoveEffectLayout(original);
        var empty = PatchService.ReadEffectState(clean);
        var active = empty.Bindings;
        var table = Enumerable.Repeat("", 119).ToArray();
        for (int i = 0; i < Slots.Length; ++i)
            active = active.Stage(null, Slots[i], (Key)(i + 6), empty.Bindings, [], false, table);
        var image = PatchService.CommitEffectLayout(clean, empty, active, []);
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
        Reject(() => PatchService.CommitEffectLayout(image, empty, moved, []), "F01 stale baseline");
        Reject(() => PatchService.CommitEffectLayout(image, baseline, moved,
            [new(Slots[0], "F08", 260, "sample", 2, 40)]), "F01 referenced remap");
        var alternate = PatchService.CommitEffectLayout(image, baseline, moved, []);
        if (paired) EmitText("remap", alternate);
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
