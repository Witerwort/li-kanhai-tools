namespace LiKanhaiTools;

// 行为键独立于界面顺序、设置位标志和游戏中的效果编号。
internal enum PersonalityEffectKey
{
    PercentDamageReduction = 1,
    TacticDamageReduction = 2,
    ConfusionOnNormalHit = 3,
    MoraleOnHit = 4,
    Range = 5,
    Reflect = 6,
    IronWall = 7,
    BloodBattle = 8,
    Unrivaled = 9,
    Decapitate = 10,
    Surprise = 11,
    Redirect = 12,
    Victory = 13,
    Demoralize = 14,
    LastPlan = 15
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
    public bool IsBattleTrait => Key is >= PersonalityEffectKey.Reflect and <= PersonalityEffectKey.LastPlan;
    public bool Accepts(int value) => !IsBattleTrait || (Key == PersonalityEffectKey.LastPlan
        ? value is >= 11 and <= 99 && value % 10 != 0
        : value is >= 1 and <= 100);
    public string? Preview(int value) => !Accepts(value) ? $"数值无效，{ValueHint}" :
        value > 0 ? implementation.Preview(value) : null;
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
                value => $"射程增加 {value} 格（需启用扩展效果）"),
            new BuiltIn(PersonalityEffectKey.Reflect, null, "受击反弹兵损", "1～100，25 表示返还所受兵损的 25%",
                v => $"向攻击部队返还本次兵损的 {v}%"),
            new BuiltIn(PersonalityEffectKey.IronWall, null, "限制单段兵损", "1～100，8 表示单段兵损上限为出征兵力的 8%",
                v => $"每段兵损至多为出征兵力的 {v}%"),
            new BuiltIn(PersonalityEffectKey.BloodBattle, null, "兵力越少伤害越高", "1～100，6 表示每损失一成兵增伤 6%，最多 8 档",
                v => $"每损失一成兵增伤 {v}%，最多 {8*v}%"),
            new BuiltIn(PersonalityEffectKey.Unrivaled, null, "受击提高攻军", "1～100，15 表示当日每次受击攻军提高 15%，最多 4 层",
                v => $"当日每次受击攻军提高 {v}%，最多 {4*v}%"),
            new BuiltIn(PersonalityEffectKey.Decapitate, null, "普攻削减敌将体力", "1～100，12 表示普攻基础扣主将 12 体力，受武力差和每日 30 点上限影响",
                v => $"普攻基础扣主将 {v} 体力，低体力灭队可能加重伤病"),
            new BuiltIn(PersonalityEffectKey.Surprise, null, "战法概率追加半威力伤害", "1～100，25 表示 25% 概率追加半威力战法伤害",
                v => $"战法有 {v}% 概率追加半威力伤害"),
            new BuiltIn(PersonalityEffectKey.Redirect, null, "战法兵损转给另一敌军", "1～100，30 表示转移 30% 战法兵损给两格内另一支敌军",
                v => $"转移 {v}% 战法兵损给两格内另一支敌军"),
            new BuiltIn(PersonalityEffectKey.Victory, null, "己方击破敌军后增伤", "1～100，3 表示出征期间己方每击破一队增伤 3%，最多 10 层",
                v => $"己方每击破一队增伤 {v}%，最多 {10*v}%"),
            new BuiltIn(PersonalityEffectKey.Demoralize, null, "部分兵损转为士气损失", "1～100，20 表示将 20% 兵损转为士气损失，每 50 兵换 1 点，最多 8 点",
                v => $"将 {v}% 兵损转为士气损失，每 50 兵换 1 点，最多 8 点"),
            new BuiltIn(PersonalityEffectKey.LastPlan, null, "被击破时使周围敌军混乱", "十位为范围，个位为天数，各 1～9。33 表示被击破时使 3 格内敌军混乱 3 日",
                v => $"被击破时使 {v/10} 格内敌军混乱 {v%10} 日"));

    public static IReadOnlyList<PersonalityEffectDefinition> All => Registry.All;

    public static byte DefaultId(PersonalityEffectKey key) =>
        All.FirstOrDefault(e => e.Key == key)?.DefaultId ?? throw new ArgumentOutOfRangeException(nameof(key));

    public static PersonalityEffectDefinition? FindDefault(byte id) => Registry.FindDefault(id);
}
