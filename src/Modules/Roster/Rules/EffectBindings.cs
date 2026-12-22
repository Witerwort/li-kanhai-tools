namespace LiKanhaiTools;

internal sealed record EffectCandidate(byte Slot, PersonalityEffectKey Key, string? Reason);

internal sealed record EffectReference(byte Slot, string Source, int Trait, string Name, int Position, int Value);

internal sealed record EffectBindings
{
    private readonly EffectRegistry registry;
    private readonly byte[] slots;

    internal EffectBindings(EffectRegistry registry)
    {
        this.registry = registry;
        slots = new byte[registry.All.Count];
    }

    public IReadOnlyList<PersonalityEffectDefinition> Definitions => registry.All;

    public static EffectBindings Empty => PersonalityEffectDefinitions.Registry.Empty;

    public bool Equals(EffectBindings? other) => other != null && registry == other.registry &&
        slots.AsSpan().SequenceEqual(other.slots);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(registry);
        hash.AddBytes(slots);
        return hash.ToHashCode();
    }

    public static EffectBindings FromLegacy(bool percent, bool tactic, bool confusion, bool morale, bool range)
    {
        var enabled = new[] { percent, tactic, confusion, morale, range };
        var result = Empty;
        for (int i = 0; i < enabled.Length; i++)
        {
            if (!enabled[i]) continue;
            var key = (PersonalityEffectKey)(i + 1);
            result = result.With(PersonalityEffectDefinitions.DefaultId(key), key);
        }
        return result;
    }

    private int Index(PersonalityEffectKey key)
    {
        for (int i = 0; i < registry.All.Count; i++)
            if (registry.All[i].Key == key) return i;
        throw new InvalidDataException("未知个性效果。");
    }

    public byte? Id(PersonalityEffectKey key)
    {
        byte slot = slots[Index(key)];
        return slot == 0 ? null : slot;
    }

    private EffectBindings Set(PersonalityEffectKey key, byte? slot)
    {
        var next = new EffectBindings(registry);
        slots.CopyTo(next.slots, 0);
        next.slots[Index(key)] = slot ?? 0;
        return next;
    }

    public PersonalityEffectKey? Get(byte id) => Definition(id)?.Key;

    public PersonalityEffectDefinition? Definition(byte id) =>
        registry.All.FirstOrDefault(effect => Id(effect.Key) == id);

    public PersonalityEffectDefinition? InvalidBattleValue(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        if (before[..3].SequenceEqual(after[..3]) || Definition(after[0]) is not { IsBattleTrait: true } effect)
            return null;
        int value = System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(after[1..]);
        return effect.Accepts(value) ? null : effect;
    }

    public static bool Original(byte id, PersonalityEffectKey key) =>
        PersonalityEffectDefinitions.FindDefault(id)?.Key == key;

    // 编号由当前目录表和引用确定；此处仅确认已有执行器、索引范围与原生保留。
    public static bool Approved(byte id, PersonalityEffectKey key) =>
        (EffectRegistry.GeneralSlot(id) || id == 40 && key == PersonalityEffectKey.PercentDamageReduction) &&
        key is PersonalityEffectKey.PercentDamageReduction or PersonalityEffectKey.TacticDamageReduction or
            PersonalityEffectKey.ConfusionOnNormalHit or PersonalityEffectKey.MoraleOnHit or PersonalityEffectKey.Range or
            >= PersonalityEffectKey.Reflect and <= PersonalityEffectKey.LastPlan;

    public bool UsesHistorical040 => Get(40) == PersonalityEffectKey.PercentDamageReduction;

    public void EnsureExecutableLayout()
    {
        if (registry != PersonalityEffectDefinitions.Registry)
            throw new InvalidDataException("未接入执行器的效果无法应用。");
        foreach (var effect in registry.All)
            if (Id(effect.Key) is byte slot && !Approved(slot, effect.Key))
                throw new InvalidDataException($"编号与执行方式不匹配，无法应用 {effect.Label(slot)}。");
    }

    // 仅供离线模板合成。真实应用仍需通过 EnsureOriginalLayout。
    public static bool Offline(byte id, PersonalityEffectKey key) => Original(id, key) || (key, id) is
        (PersonalityEffectKey.TacticDamageReduction, 42) or
        (PersonalityEffectKey.ConfusionOnNormalHit, 41) or
        (PersonalityEffectKey.MoraleOnHit, 41) or
        (PersonalityEffectKey.Range, 41);

    public EffectBindings With(byte id, PersonalityEffectKey key) =>
        Change(null, id, key, this, (slot, effect) => registry.FindDefault(slot)?.Key == effect && registry.Supports(slot, effect));

    public EffectBindings Without(byte id) =>
        Set(Get(id) ?? throw new InvalidDataException($"编号 {id:D3} 未绑定。"), null);

    public EffectBindings Change(byte? oldId, byte id, PersonalityEffectKey key,
        EffectBindings baseline, Func<byte, PersonalityEffectKey, bool> supported)
    {
        if (baseline.registry != registry) throw new InvalidDataException("个性效果注册表已变化。");
        var remaining = oldId is byte previous ? Without(previous) : this;
        if (id is 0 or 255 || !supported(id, key))
            throw new InvalidDataException($"编号 {id:D3} 与所选行为的组合未经验证。");
        if (remaining.Get(id) != null || baseline.Get(id) is { } owner && owner != key)
            throw new InvalidDataException($"编号 {id:D3} 已被占用，不能在同一批次替换。");
        if (remaining.Id(key) != null) throw new InvalidDataException("同一效果不能绑定多个编号。");
        return remaining.Set(key, id);
    }

    public IEnumerable<EffectCandidate> Candidates(byte? editing, EffectBindings baseline,
        IEnumerable<EffectReference> references, Func<byte, PersonalityEffectKey, bool> supported)
    {
        var referenced = references.Select(r => r.Slot).ToHashSet();
        var original = editing is byte source ? Get(source) ?? throw new InvalidDataException("未绑定。") : (PersonalityEffectKey?)null;
        foreach (byte slot in registry.Slots)
        {
            foreach (var effect in registry.All)
            {
                if (original != null && original != effect.Key) continue;
                string? reason = editing == slot ? "当前编号" :
                    referenced.Contains(slot) || editing.HasValue && referenced.Contains(editing.Value)
                        ? "个性仍在引用" : null;
                if (reason == null)
                {
                    try { Change(editing, slot, effect.Key, baseline, supported); }
                    catch (InvalidDataException error) { reason = error.Message; }
                }
                yield return new(slot, effect.Key, reason);
            }
        }
    }

    // 整条替换允许改变行为，区别于保留同一行为的换号。
    public IEnumerable<EffectCandidate> Replacements(byte editing, EffectBindings baseline,
        IEnumerable<EffectReference> references)
    {
        var remaining = Without(editing);
        var rows = references.ToArray();
        bool inUse = rows.Any(r => r.Slot == editing);
        foreach (var candidate in remaining.Candidates(null, baseline, rows, Original))
        {
            if (!Original(candidate.Slot, candidate.Key)) continue;
            if (candidate.Slot == editing) yield return candidate with { Reason = "当前编号" };
            else if (baseline.Get(candidate.Slot) != null) yield return candidate with { Reason = "原始绑定占用" };
            else if (inUse) yield return candidate with { Reason = "原编号仍有个性引用" };
            else yield return candidate;
        }
    }

    public IReadOnlyList<byte> PendingSlots(EffectBindings baseline,
        IEnumerable<EffectReference> references, IReadOnlyList<string> table)
    {
        if (baseline.registry != registry) throw new InvalidDataException("个性效果注册表已变化。");
        var rows = references.ToArray();
        var excluded = rows.Select(r => r.Slot).ToHashSet();

        var pending = new List<byte>();
        for (int i = 1; i < Math.Min(table.Count, byte.MaxValue); i++)
        {
            byte id = (byte)i;
            if (EffectRegistry.Unnamed(id, table) && !excluded.Contains(id) &&
                Get(id) == null && baseline.Get(id) == null) pending.Add(id);
        }
        return pending;
    }

    public IEnumerable<EffectCandidate> Options(byte? editing, EffectBindings baseline,
        IEnumerable<EffectReference> references, bool offline, IReadOnlyList<string>? table = null)
    {
        if (editing is byte slot && Get(slot) == null) throw new InvalidDataException("编辑的绑定不存在。");
        var rows = references.ToArray();
        foreach (var number in registry.CandidateSlots(table))
            foreach (var effect in registry.All)
            {
                if (!(offline ? Offline(number, effect.Key) : registry.Supports(number, effect.Key))) continue;
                if (registry.Automatic(effect.Key) && (table == null || !EffectRegistry.Unnamed(number, table))) continue;
                string? reason = null;
                try
                {
                    Stage(editing, number, effect.Key, baseline, rows, offline, table);
                }
                catch (InvalidDataException error) { reason = error.Message; }
                yield return new(number, effect.Key, reason);
            }
    }

    public EffectBindings Stage(byte? editing, byte id, PersonalityEffectKey key,
        EffectBindings baseline, IEnumerable<EffectReference> references, bool offline, IReadOnlyList<string>? table = null)
    {
        if (registry == PersonalityEffectDefinitions.Registry && !offline && !Approved(id, key))
            throw new InvalidDataException("该效果尚未核准应用。");
        if (!offline && table == null && (registry.Automatic(key) ||
            registry == PersonalityEffectDefinitions.Registry && !Original(id, key))) throw new InvalidDataException("请先读取当前目录的个性效果名称表。");
        if (table != null) registry.RequireAvailable(id, table);
        if (editing == id) throw new InvalidDataException("当前编号不能在同一步替换。");
        if (baseline.Get(id) != null) throw new InvalidDataException("已占用，解除后须先应用并重新读取。");
        var next = Change(editing, id, key, baseline, offline ? Offline : registry.Supports);
        next.CheckTransition(baseline, references, offline);
        return next;
    }

    public void CheckTransition(EffectBindings baseline, IEnumerable<EffectReference> references, bool offline)
    {
        foreach (var item in registry.All)
        {
            if (Id(item.Key) is not byte id) continue;
            if (!(offline ? Offline(id, item.Key) : registry.Supports(id, item.Key)))
                throw new InvalidDataException("该效果与槽位的组合未验证。");
            if (baseline.Get(id) is { } owner && owner != item.Key)
                throw new InvalidDataException($"编号 {id:D3} 仍被原绑定占用，请先解除并重新读取。");
        }
        if (offline && Get(42) == PersonalityEffectKey.TacticDamageReduction && Get(41) == PersonalityEffectKey.ConfusionOnNormalHit) throw new InvalidDataException("不支持循环换号。");
        RequireUnreferenced(baseline, references);
    }

    public void CheckTable(EffectBindings baseline, IReadOnlyList<string> table)
    {
        foreach (var effect in registry.All)
            if (Id(effect.Key) is byte id && baseline.Get(id) != effect.Key)
                registry.RequireAvailable(id, table);
    }

    public void EnsureOriginalLayout()
    {
        if (registry != PersonalityEffectDefinitions.Registry)
            throw new InvalidDataException("测试注册表无法应用。");
        foreach (var effect in registry.All)
            if (Id(effect.Key) is byte slot && !Original(slot, effect.Key))
                throw new InvalidDataException($"编号与原配位置不符，无法应用 {effect.Label(slot)}，请恢复原配。");
    }

    public void RequireUnreferenced(EffectBindings baseline, IEnumerable<EffectReference> references)
    {
        var conflicts = references.Where(r => Get(r.Slot) != baseline.Get(r.Slot))
            .Select(r => $"{r.Source} 个性 {r.Trait:D3} {r.Name} 第 {r.Position} 项引用 {r.Slot:D3}（值 {r.Value}）")
            .ToArray();
        if (conflicts.Length != 0)
            throw new InvalidDataException("更改将影响以下个性，请先在个性编辑器处理引用：" +
                Environment.NewLine + string.Join(Environment.NewLine, conflicts));
    }
}
