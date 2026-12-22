namespace LiKanhaiTools;

// 行为键独立于界面顺序、设置位标志和游戏中的效果编号。
internal enum PersonalityEffectKey
{
    PercentDamageReduction = 1,
    TacticDamageReduction = 2,
    ConfusionOnNormalHit = 3,
    MoraleOnHit = 4,
    Range = 5
}

internal interface IPersonalityEffect
{
    PersonalityEffectKey Key { get; }
    // 旧效果的固定原配。新效果可只声明可选槽位，不指定默认号。
    byte? DefaultId => null;
    IReadOnlyList<byte>? SupportedSlots => DefaultId is byte id ? [id] : null;
    string Name { get; }
    string ValueHint { get; }
    string? Preview(int value);
}

internal sealed class PersonalityEffectDefinition(IPersonalityEffect implementation)
{
    public PersonalityEffectKey Key { get; } = implementation.Key;
    public byte? DefaultId { get; } = implementation.DefaultId;
    public IReadOnlyList<byte>? SupportedSlots { get; } = implementation.SupportedSlots is { } slots
        ? Array.AsReadOnly(slots.ToArray()) : null;
    public string Name { get; } = implementation.Name;
    public string ValueHint { get; } = implementation.ValueHint;
    public string Label(byte id) => $"{id:D3} {Name}";
    public string? Preview(int value) => value > 0 ? implementation.Preview(value) : null;
}

internal sealed class EffectRegistry
{
    public IReadOnlyList<PersonalityEffectDefinition> All { get; }
    public IReadOnlyList<byte> Slots { get; }
    public EffectBindings Empty => new(this);

    public EffectRegistry(params IPersonalityEffect[] effects)
    {
        var items = effects.Select(effect => new PersonalityEffectDefinition(effect)).ToArray();
        if (items.Any(e => (int)e.Key <= 0 || e.DefaultId is 0 or 255 ||
            (e.SupportedSlots is { } slots && (slots.Count == 0 || slots.Any(slot => slot is 0 or 255) ||
                slots.Distinct().Count() != slots.Count)) ||
            (e.DefaultId is byte id && e.SupportedSlots?.Contains(id) != true) ||
            string.IsNullOrWhiteSpace(e.Name) || string.IsNullOrWhiteSpace(e.ValueHint)) ||
            items.DistinctBy(e => e.Key).Count() != items.Length ||
            items.Where(e => e.DefaultId != null).GroupBy(e => e.DefaultId).Any(g => g.Count() > 1))
            throw new InvalidDataException("个性效果注册信息无效，行为键和默认槽位必须唯一。");
        All = Array.AsReadOnly(items);
        Slots = Array.AsReadOnly(items.SelectMany(e => e.SupportedSlots ?? []).Distinct().Order().ToArray());
    }

    public PersonalityEffectDefinition? FindDefault(byte id) => id == 0 ? null : All.FirstOrDefault(e => e.DefaultId == id);

    // 普通候选只来自表内空名称。040 除原配转换外仍有原生减伤语义。
    internal static bool GeneralSlot(byte id) => id is > 0 and <= 118 and not (31 or 40 or 95 or 97);

    public IEnumerable<byte> CandidateSlots(IReadOnlyList<string>? table)
    {
        if (table == null || this != PersonalityEffectDefinitions.Registry && All.All(e => e.SupportedSlots != null)) return Slots;
        return Slots.Concat(Enumerable.Range(1, Math.Clamp(table.Count - 1, 0, 254))
            .Select(i => (byte)i).Where(id => Unnamed(id, table))).Distinct().Order();
    }

    public bool Supports(byte id, PersonalityEffectKey key) =>
        this == PersonalityEffectDefinitions.Registry ? EffectBindings.Approved(id, key) : GeneralSlot(id) &&
        All.Any(e => e.Key == key && (e.SupportedSlots == null || e.SupportedSlots.Contains(id)));

    public bool Automatic(PersonalityEffectKey key) => All.Any(e => e.Key == key && e.SupportedSlots == null);

    public static bool Unnamed(byte id, IReadOnlyList<string> table) =>
        GeneralSlot(id) && id < table.Count && table[id] == "";

    public void RequireAvailable(byte slot, IReadOnlyList<string> table)
    {
        if (slot >= table.Count) throw new InvalidDataException("编号超出当前效果表。");
        string name = table[slot];
        if (name == "") return;
        throw new InvalidDataException($"效果表已有定义或无法确认空位（{name}）。");
    }
}

internal static class PersonalityEffectDefinitions
{
    private sealed record BuiltIn(PersonalityEffectKey Key, byte? DefaultId, string Name,
        string ValueHint, Func<int, string>? Format = null) : IPersonalityEffect
    {
        public string? Preview(int value) => Format?.Invoke(value);
    }

    public static EffectRegistry Registry { get; } = new(
            new BuiltIn(PersonalityEffectKey.PercentDamageReduction, 40, "百分比减伤",
                "仅绑定 040 时安南、心学、英主、缮甲的原值 1 自动改为 25，关闭后恢复。其他编号按百分比独立减伤"),
            new BuiltIn(PersonalityEffectKey.TacticDamageReduction, 41, "战法减伤",
                "数值 30 表示战法兵力伤害减少 30%，可与百分比减伤叠加",
                value => $"所受战法伤害减少 {Math.Min(value, 100)}%（需启用扩展效果）"),
            new BuiltIn(PersonalityEffectKey.ConfusionOnNormalHit, 42, "受普攻使攻击者混乱",
                "末位为基础混乱天数，其余为概率。306 表示 30% 概率、6 日",
                value => $"遭普攻时以 {Math.Min(value / 10, 100)}% 概率使攻击者混乱，基础 {value % 10} 日（需启用扩展效果）"),
            new BuiltIn(PersonalityEffectKey.MoraleOnHit, 89, "普攻削士气",
                "数值 360 代表普攻命中时有 60% 概率扣 3 点士气",
                value => $"普攻命中时以 {value % 100}% 概率使目标士气减少 {value / 100} 点（需启用扩展效果）"),
            new BuiltIn(PersonalityEffectKey.Range, 105, "射程增加",
                "满足个性条件时增加射程，数值 1 为增加 1 格",
                value => $"射程增加 {value} 格（需启用扩展效果）"));

    public static IReadOnlyList<PersonalityEffectDefinition> All => Registry.All;

    public static byte DefaultId(PersonalityEffectKey key) =>
        All.FirstOrDefault(e => e.Key == key)?.DefaultId ?? throw new ArgumentOutOfRangeException(nameof(key));

    public static PersonalityEffectDefinition? FindDefault(byte id) => Registry.FindDefault(id);
}
