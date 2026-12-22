using LiKanhaiTools;
using System.Buffers.Binary;
using Key = LiKanhaiTools.PersonalityEffectKey;

internal static class EffectBindingContracts
{
    private static readonly (byte Id, Key Behavior, int Bit)[] Legacy =
    [
        (40, Key.PercentDamageReduction, 1), (41, Key.TacticDamageReduction, 8),
        (42, Key.ConfusionOnNormalHit, 16), (89, Key.MoraleOnHit, 2), (105, Key.Range, 4)
    ];

    public static void Run(Action<bool, string> check)
    {
        var table = SyntheticNames();
        table[51] = "";
        var empty = EffectBindings.Empty;
        var choices = empty.Options(null, empty, [], false, table).Where(c => c.Reason == null).ToArray();
        check(choices.Any(c => c.Slot == 51 && c.Key == Key.PercentDamageReduction) &&
              choices.Any(c => c.Slot == 52 && c.Key == Key.TacticDamageReduction),
            "F01 dynamic 040 to 051 and 041 to 052 not offered");
        foreach (byte slot in new byte[] { 41, 42, 51, 52, 89, 105 })
            check(choices.Where(c => c.Slot == slot).Select(c => c.Key).ToHashSet()
                .SetEquals(Legacy.Select(x => x.Behavior).Concat(Enumerable.Range(6, 10).Select(id => (Key)id))),
                $"TC-F01-028 all five defaults and ten battle effects available {slot}");
        BattleTraitContracts.VerifyEditor(check);
        check(choices.Single(c => c.Slot == 40).Key == Key.PercentDamageReduction, "040 original only");
        var percent = empty.Stage(null, 51, Key.PercentDamageReduction, empty, [], false, table);
        Reject(() => percent.Stage(null, 52, Key.PercentDamageReduction, empty, [], false, table), check,
            "duplicate percent effect");
        Reject(() => percent.Stage(null, 51, Key.Range, empty, [], false, table), check, "duplicate number");
        Reject(() => empty.Stage(null, 51, Key.Range, empty, [], false), check, "no directory table");
        AutomaticSlots(check);
        RegisteredEffects(check);
        SharedSlots(check);
        PendingSlots(check);
        DynamicSlots(check);
        SimulatedBindings(check);
        ReplaceTag(check);
        CheckConflicts(check);
        Rollback(check);
        for (int mask = 0; mask < 64; mask++)
        {
            var bindings = SettingsMessages.Bindings((PersonalityEffects)mask);
            foreach (var (id, behavior, bit) in Legacy)
            {
                Key? expected = (mask & bit) != 0 ? behavior : null;
                check(bindings.Get(id) == expected, $"F01 legacy migration {mask}/{id}");
            }
            check(bindings == SettingsMessages.Bindings((PersonalityEffects)(mask ^ 32)),
                $"F01 custom officer selection independent {mask}");
        }

        foreach (var (id, behavior, _) in Legacy)
        {
            var original = EffectBindings.Empty;
            var draft = original.With(id, behavior);
            check(original.Get(id) is null && draft.Get(id) == behavior, $"F01 staged add {id}");
            check(draft.Without(id) == original && draft.Get(id) == behavior, $"F01 staged delete {id}");
            Reject(() => draft.With(id, behavior), check, $"occupied {id}");
            foreach (byte candidate in new byte[] { 0, 1, 40, 41, 42, 89, 105, 255 })
            {
                if (candidate == id) continue;
                Reject(() => original.With(candidate, behavior), check, $"unsupported {id}/{candidate}");
                Reject(() => draft.With(candidate, behavior), check, $"duplicate {id}/{candidate}");
            }
            Reject(() => original.With(id, (Key)255), check, $"unknown behavior {id}");
        }
    }

    private static string[] SyntheticNames()
    {
        var rows = Enumerable.Range(0, 119).Select(i => $"占用{i}").ToArray();
        foreach (int i in new[] { 40, 41, 42, 52, 58, 59, 60, 61, 69, 73, 78, 88, 89, 90, 91, 92, 93, 104, 105 })
            rows[i] = "";
        return rows;
    }

    private sealed record DynamicEffect(Key Key) : IPersonalityEffect
    {
        public string Name => "随表";
        public string ValueHint => "示例值";
        public string Preview(int value) => $"随表 {value}";
    }

    private static void DynamicSlots(Action<bool, string> check)
    {
        var key = (Key)9;
        var empty = new EffectRegistry(new DynamicEffect(key), new FreeEffect((Key)8, [52])).Empty;
        var names = Enumerable.Range(0, 119).Select(i => $"占用{i}").ToArray();
        foreach (int i in new[] { 31, 40, 41, 42, 51, 52, 89, 95, 97, 105, 109 }) names[i] = "";
        names[56] = "未知效果 56";
        names[57] = " ";
        EffectReference[] rows = [new(109, "自建", 1, "示例", 2, 0)];
        byte[] Offered(Key behavior) => empty.Options(null, empty, rows, false, names)
            .Where(c => c.Key == behavior && c.Reason == null).Select(c => c.Slot).ToArray();
        check(Offered(key).SequenceEqual(new byte[] { 41, 42, 51, 52, 89, 105 }) && Offered((Key)8).SequenceEqual(new byte[] { 52 }),
            "TC-F01-027 dynamic and explicit slots");
        var bound = empty.Stage(null, 51, key, empty, rows, false, names);
        check(bound.Definition(51)?.Preview(3) == "随表 3" && bound.Without(51) == empty,
            "TC-F01-027 preview and rollback");
        Reject(bound.EnsureExecutableLayout, check, "unverified dynamic effect");
        Reject(() => bound.Stage(null, 52, key, empty, rows, false, names), check, "already bound");
        Reject(() => empty.Stage(null, 51, key, empty, rows, false), check, "no names");
        names[51] = "改名";
        names[84] = "";
        check(Offered(key).SequenceEqual(new byte[] { 41, 42, 52, 84, 89, 105 }), "TC-F01-027 refresh dynamic candidates");
        Reject(() => bound.CheckTable(empty, names), check, "changed dynamic name");
    }

    private static void AutomaticSlots(Action<bool, string> check)
    {
        var table = SyntheticNames();
        var empty = EffectBindings.Empty;
        for (int i = 0; i < table.Length; i++)
            if (!Legacy.Any(x => x.Id == i)) table[i] = "占用";
        var baseline = empty.With(40, Key.PercentDamageReduction);
        var draft = baseline.Without(40).With(42, Key.ConfusionOnNormalHit);
        EffectReference[] rows = [new(41, "固定", 3, "样例", 1, 0), new(89, "自建", 5, "示例", 2, 0)];
        byte[] Free(EffectBindings state, EffectBindings saved, EffectReference[] refs, string[] names) =>
            state.Options(null, saved, refs, false, names).Where(c => c.Reason == null).Select(c => c.Slot).Distinct().ToArray();
        check(Free(empty, empty, [], table).SequenceEqual(new byte[] { 40, 41, 42, 89, 105 }),
            "TC-F01-022 default slots, no unverified holes");
        check(Free(draft, baseline, rows, table).SequenceEqual(new byte[] { 105 }),
            "TC-F01-022 applied, draft and zero references");
        check(Free(draft, baseline, rows, table[..105]).Length == 0, "TC-F01-022 missing row");
        var selected = empty.Stage(null, 89, Key.MoraleOnHit, empty, [], false, table);
        table[89] = "合成已占用";
        Reject(() => selected.CheckTable(empty, table), check, "changed after selection");
        table[40] = "原生已有行为";
        check(Free(empty, empty, [], table).SequenceEqual(new byte[] { 41, 42, 105 }),
            "TC-F01-022 named occupied 089 and renamed 040 blocked");
        Reject(() => empty.Stage(null, 89, Key.MoraleOnHit, empty, [], false, table), check, "table changed");
        Reject(() => empty.Stage(null, 41, Key.TacticDamageReduction, empty, rows, false, table), check, "references changed");
    }

    private sealed record SampleEffect(Key Key = (Key)6, byte? DefaultId = 52) : IPersonalityEffect
    {
        public string Name => "样例";
        public string ValueHint => "示例值";
        public string Preview(int value) => $"样例值 {value}";
    }

    private static void RegisteredEffects(Action<bool, string> check)
    {
        var names = SyntheticNames();
        var sample = new SampleEffect();
        var empty = new EffectRegistry(sample).Empty;
        var free = empty.Options(null, empty, [], false, names).Single(c => c.Reason == null);
        check(free.Slot == 52 && free.Key == (Key)6, "TC-F01-023 custom candidate");
        var draft = empty.Stage(null, 52, sample.Key, empty, [], false, names);
        check(draft.Definition(52)?.Preview(7) == "样例值 7" && draft.Id(sample.Key) == 52 &&
              draft.Without(52) == empty && empty.Get(52) == null, "TC-F01-023 custom preview and undo");
        Reject(draft.EnsureOriginalLayout, check, "no native permission from registration");
        Reject(() => empty.Stage(null, 56, sample.Key, empty, [], false, names), check, "unregistered hole");
        Reject(() => new EffectRegistry(sample, new SampleEffect(DefaultId: 56)), check, "duplicate key");
        Reject(() => new EffectRegistry(sample, new SampleEffect((Key)7)), check, "duplicate slot");
        foreach (byte id in new byte[] { 0, 255 })
            Reject(() => new EffectRegistry(new SampleEffect(DefaultId: id)), check, $"sentinel {id}");
        check(EffectBindings.Empty.Get(52) == null && PersonalityEffectDefinitions.FindDefault(52) == null,
            "TC-F01-023 isolated registration");
    }

    private sealed record SharedEffect(Key Key, byte? DefaultId, IReadOnlyList<byte> SupportedSlots) : IPersonalityEffect
    {
        public string Name => $"共享样例 {Key}";
        public string ValueHint => "示例值";
        public string Preview(int value) => $"{Name} 值 {value}";
    }

    private sealed record FreeEffect(Key Key, IReadOnlyList<byte> SupportedSlots) : IPersonalityEffect
    {
        public string Name => "自由槽位";
        public string ValueHint => "独立参数";
        public string Preview(int value) => $"独立参数 {value}";
    }

    private static void SharedSlots(Action<bool, string> check)
    {
        var names = SyntheticNames();
        var a = new SharedEffect((Key)6, 52, [52, 58, 59]);
        var b = new SharedEffect((Key)7, 60, [58, 60]);
        var empty = new EffectRegistry(a, b).Empty;
        var options = empty.Options(null, empty, [], false, names).Where(c => c.Reason == null).ToArray();
        check(options.Select(c => c.Slot).SequenceEqual(new byte[] { 52, 58, 58, 59, 60 }) &&
            options.Where(c => c.Slot == 58).Select(c => c.Key).ToHashSet().SetEquals([a.Key, b.Key]),
            "TC-F01 shared 058 missing one or both effects");
        var first = empty.Stage(null, 58, a.Key, empty, [], false, names);
        Reject(() => first.Stage(null, 58, b.Key, empty, [], false, names), check, "shared slot occupied");
        Reject(() => first.Stage(null, 59, a.Key, empty, [], false, names), check, "duplicate multi-slot effect");
        check(first.Stage(null, 60, b.Key, empty, [], false, names).Get(58) == a.Key,
            "TC-F01-024 independent secondary binding");
        byte[] available = [104, 52];
        var free = new EffectRegistry(new FreeEffect((Key)8, available)).Empty;
        available[0] = 51;
        check(free.Options(null, free, [], false, names).Where(c => c.Reason == null)
            .Select(c => c.Slot).SequenceEqual(new byte[] { 52, 104 }), "TC-F01-024 frozen multi-slot definition");
        var start = free.Stage(null, 52, (Key)8, free, [], false, names);
        var moved = start.Stage(52, 104, (Key)8, start, [], false, names);
        check(moved.Get(52) == null && moved.Definition(104)?.Preview(9) == "独立参数 9" &&
              start.Get(52) == (Key)8 && moved.Without(104) == free, "TC-F01-024 move preview undo");
        check(!moved.PendingSlots(start, [], names).Intersect(new byte[] { 52, 104 }).Any(),
            "TC-F01-025 baseline and draft excluded");
        Reject(moved.EnsureOriginalLayout, check, "multi-slot registration is not native support");
        Reject(() => free.Stage(null, 104, (Key)8, free, [], false, names[..104]), check, "missing table slot");
        Reject(() => new EffectRegistry(new FreeEffect((Key)8, [])), check, "empty slots");
        Reject(() => new EffectRegistry(new FreeEffect((Key)8, [52, 52])), check, "repeated slots");
        Reject(() => new EffectRegistry(new FreeEffect((Key)8, [52, 255])), check, "invalid secondary slot");
        Reject(() => new EffectRegistry(new SharedEffect((Key)8, 52, [58])), check, "default missing");
    }

    private static void PendingSlots(Action<bool, string> check)
    {
        var empty = EffectBindings.Empty;
        var names = SyntheticNames();
        names[40] = "占用";
        byte[] expected = [41, 42, 52, 58, 59, 60, 61, 69, 73, 78, 88, 89, 90, 91, 92, 93, 104, 105];
        EffectReference fixedRow = new(56, "固定", 8, "示例", 1, 0);
        EffectReference custom = new(58, "自建", 9, "示例", 2, 0);
        check(empty.PendingSlots(empty, [fixedRow], names).SequenceEqual(expected), "TC-F01-025 pending only");
        check(!empty.PendingSlots(empty, [], names).Contains((byte)56), "TC-F01-026 named 056");
        names[56] = "";
        check(empty.PendingSlots(empty, [], names).Contains((byte)56), "TC-F01-025 released reference when empty");
        names[52] = "已命名效果";
        check(empty.PendingSlots(empty, [fixedRow, custom], names[..104]).SequenceEqual(expected.Where(id => id is not (52 or 58) && id < 104)),
            "TC-F01-025 occupied, zero reference and truncated");
        byte[] blocked = [31, 40, 51, 95, 97];
        foreach (byte id in blocked.Where(id => id != 51)) names[id] = "";
        check(!empty.PendingSlots(empty, [], names).Intersect(blocked.Where(id => id != 40)).Any(), "TC-F01-025 protected numbers");
        var trial = new EffectRegistry(new FreeEffect((Key)8, blocked)).Empty;
        check(!trial.Options(null, trial, [], false, names).Any(c => c.Reason == null),
            "TC-F01-025 registration cannot override reserved numbers");
        foreach (byte id in blocked)
            Reject(() => trial.Stage(null, id, (Key)8, trial, [], false, names), check, $"protected {id}");
    }

    private static void ReplaceTag(Action<bool, string> check)
    {
        foreach (var (source, oldKey, _) in Legacy)
        {
            var before = EffectBindings.Empty.With(source, oldKey);
            var allowed = before.Replacements(source, before, []).Where(c => c.Reason == null).ToArray();
            check(allowed.Length == 4 && allowed.All(c => c.Slot != source && c.Key != oldKey &&
                EffectBindings.Original(c.Slot, c.Key)), $"F01 only different default pairs {source}");
            foreach (var (target, key, _) in Legacy.Where(x => x.Id != source))
            {
                check(allowed.Count(c => c.Slot == target && c.Key == key) == 1, "F01 free replacement");
                var next = before.Change(source, target, key, before, EffectBindings.Original);
                check(next == EffectBindings.Empty.With(target, key) && before.Id(oldKey) == source &&
                      next.Get(source) is null && next.Id(oldKey) is null, "F01 whole tag replacement");
                var occupied = before.With(target, key);
                foreach (var (draft, applied) in new[] { (occupied, before), (before, occupied) })
                    check(!draft.Replacements(source, applied, []).Any(c => c.Slot == target && c.Reason == null),
                        "F01 replacement blocked by draft or prior ownership");
                foreach (byte slot in new[] { source, target })
                {
                    var row = new EffectReference(slot, "自建", 2, "样例", 2, 0);
                    check(!before.Replacements(source, before, [row]).Any(c => c.Slot == target && c.Reason == null),
                        "F01 blocked replacement with referenced endpoint");
                }
                Reject(() => before.Change(source, target, oldKey, before, EffectBindings.Original), check,
                    "same behavior move remains disabled");
            }
        }
    }

    private static void SimulatedBindings(Action<bool, string> check)
    {
        foreach (var (source, key, _) in Legacy)
        {
            byte target = source is 41 or 89 ? (byte)42 : (byte)41;
            var baseline = EffectBindings.Empty.With(source, key);
            baseline.EnsureOriginalLayout();
            bool Supports(byte id, Key behavior) => id == target && behavior == key;
            Reject(() => baseline.Change(source, target, key, baseline, (_, _) => false),
                check, $"unverified direction {source}");
            var choices = baseline.Candidates(source, baseline, [], Supports).ToArray();
            check(choices.Length == 5 && choices.Single(x => x.Reason is null).Slot == target,
                "F01 edit candidates");
            var reference = new EffectReference(target, "固定", 2, "样例", 2, 0);
            check(baseline.Candidates(source, baseline, [reference], Supports).All(x => x.Reason != null),
                "F01 referenced candidate");
            var moved = baseline.Change(source, target, key, baseline, Supports);
            check(moved.Id(key) == target && moved.Get(source) is null && moved.Get(target) == key &&
                  baseline.Id(key) == source, $"F01 synthetic move {source}");
            Render(check, source, target, key, moved);
            Reject(moved.EnsureOriginalLayout, check, $"production guard {source}");
            Reject(() => baseline.Change(null, target, key, baseline, Supports), check, "second allocation");
            var added = EffectBindings.Empty.Change(null, target, key, EffectBindings.Empty, Supports);
            check(added == moved && moved.Without(target) == EffectBindings.Empty, "F01 add and remove");
            Reject(() => moved.Without(source), check, "delete empty slot");
            foreach (string table in new[] { "固定", "自建" })
            foreach (int position in new[] { 1, 2 })
            foreach (byte slot in new[] { source, target })
            {
                var row = new EffectReference(slot, table, 12, "样例", position, 0);
                baseline.RequireUnreferenced(baseline, [row]);
                Reject(() => moved.RequireUnreferenced(baseline, [row]), check,
                    $"referenced {table}/{slot}/{position} with zero value");
                if (slot == source)
                    Reject(() => EffectBindings.Empty.RequireUnreferenced(baseline, [row]), check,
                        $"referenced delete {table}/{slot}/{position}");
            }
        }
    }

    private static void Render(Action<bool, string> check, byte source, byte target, Key key, EffectBindings moved)
    {
        (short value, string name, string description) = source switch
        {
            40 => ((short)25, "百分比减伤", "百分比减伤（数值 25）"),
            41 => ((short)30, "战法减伤", "所受战法伤害减少 30%（需启用扩展效果）"),
            42 => ((short)306, "受普攻使攻击者混乱", "遭普攻时以 30% 概率使攻击者混乱，基础 6 日（需启用扩展效果）"),
            89 => ((short)360, "普攻削士气", "普攻命中时以 60% 概率使目标士气减少 3 点（需启用扩展效果）"),
            105 => ((short)1, "射程增加", "射程增加 1 格（需启用扩展效果）"),
            _ => throw new ArgumentOutOfRangeException(nameof(source))
        };
        string message = SettingsMessages.SaveMessage(false, false, false, false, false, false,
            moved, false, "", "bak");
        check(message == $"已保存：{target:D3} {name}；原版备份：bak", $"F01 mapped label {key}");
        var options = RosterResources.Effects(moved).ToDictionary(x => x.Id, x => x.Name);
        check(options[target] == name && !options.ContainsKey(source), $"F08 mapped choices {key}");
        check(!RosterResources.Effects(EffectBindings.Empty).Any(x => x.Id == target), "F08 empty choices");
        foreach (int at in new[] { 49, 52 })
        {
            byte[] row = new byte[63];
            row[at] = target;
            BinaryPrimitives.WriteInt16LittleEndian(row.AsSpan(at + 1), value);
            check(CustomPersonalityText.Describe(row, moved) == "条件　无\n效果　" + description,
                $"F08 actual preview {key}/{at}");
            check(CustomPersonalityText.Describe(row, EffectBindings.Empty).Contains(
                $"{target:D3} 原值（数值 {value}，未确认扩展效果）"), "F08 unbound raw value");
        }
    }

    private static void CheckConflicts(Action<bool, string> check)
    {
        const Key tactic = Key.TacticDamageReduction, confusion = Key.ConfusionOnNormalHit;
        var both = EffectBindings.Empty.With(41, tactic).With(42, confusion);
        var draft = both.Without(42);
        Reject(() => both.Change(41, 42, tactic, both, (_, _) => true), check, "occupied swap");
        Reject(() => draft.Change(41, 42, tactic, both, (_, _) => true), check, "delete then reclaim");
        var empty = draft.Without(41);
        Reject(() => empty.Change(null, 41, confusion, both, (_, _) => true), check, "cycle first leg");
        Reject(() => empty.Change(null, 42, tactic, both, (_, _) => true), check, "cycle second leg");
        check(draft.Get(41) == tactic && draft.Get(42) is null && both.Get(42) == confusion,
            "F01 rejected edits preserve draft and original");
        foreach (byte id in new byte[] { 0, 255 })
            Reject(() => EffectBindings.Empty.Change(null, id, tactic, EffectBindings.Empty, (_, _) => true),
                check, "invalid target despite capability");
    }

    private static void Rollback(Action<bool, string> check)
    {
        byte[] before = [1, 2], target = [1, 3], foreign = [1, 4];
        foreach (var mode in new[] { "already", "owned", "foreign", "bad-readback", "write-error" })
        {
            byte[] current = mode == "already" ? before : mode == "foreign" ? foreign : target;
            var failure = new IOException("injected");
            int writes = 0;
            void Restore()
            {
                writes++;
                if (mode == "write-error") throw failure;
                if (mode != "bad-readback") current = before;
            }
            try
            {
                ApplySettings.RestoreIfOwned(before, target, () => current.ToArray(), Restore, "fixture.bak");
                check((mode is "already" or "owned") && writes == (mode == "already" ? 0 : 1) &&
                      current.SequenceEqual(before), $"F01 restore expected bytes {mode}");
            }
            catch (IOException error)
            {
                check(mode switch
                {
                    "foreign" => writes == 0 && current.SequenceEqual(foreign) && error.Message.Contains("fixture.bak"),
                    "bad-readback" => writes == 1 && error.Message.Contains("fixture.bak"),
                    "write-error" => writes == 1 && ReferenceEquals(error, failure),
                    _ => false
                }, $"F01 restore failure {mode}");
            }
        }
    }

    private static void Reject(Action attempt, Action<bool, string> check, string context)
    {
        try { attempt(); }
        catch (InvalidDataException error)
        {
            check(!string.IsNullOrWhiteSpace(error.Message), "F01 rejection " + context);
            return;
        }
        throw new InvalidOperationException("F01 accepted " + context);
    }
}
