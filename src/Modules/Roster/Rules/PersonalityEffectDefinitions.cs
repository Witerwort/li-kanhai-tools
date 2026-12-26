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
    public bool Accepts(int value) => Key switch
    {
        PersonalityEffectKey.Decapitate => value is >= 1 and <= 9999,
        PersonalityEffectKey.LastPlan => value is >= 11 and <= 99 && value % 10 != 0,
        _ => !IsBattleTrait || value is >= 1 and <= 100
    };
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
            new BuiltIn(PersonalityEffectKey.Reflect, null, "受击反弹兵损",
                "1～100，填 25 时，受普攻或战法造成的实际兵损有 25% 反弹给攻击者，自身照常损兵",
                v => $"受到敌军普攻或战法伤害后，攻击部队额外损失本队实际兵损的 {v}%。本队照常损兵，反弹不会再触发受击效果"),
            new BuiltIn(PersonalityEffectKey.IronWall, null, "限制单段兵损",
                "1～100，填 8 时，所受普攻和战法每段兵损上限为出征兵力的 8%，每段分开计算",
                v => $"所受普攻和战法每段兵损上限为出征兵力的 {v}%，向下取整且上限不低于 1 兵。多段伤害分别计算"),
            new BuiltIn(PersonalityEffectKey.BloodBattle, null, "兵力越少伤害越高",
                "1～100，填 6 时，当前兵力比出征时每少一整成，普攻和战法增伤 6%，最多 8 档",
                v => $"当前兵力比出征时每少一整成，普攻和战法伤害提高 {v}%，最多 8 档（{8*v}%）。补兵后按当前兵力重算"),
            new BuiltIn(PersonalityEffectKey.Unrivaled, null, "受击损兵提高攻军",
                "1～100，填 15 时，本旬每次受击损兵提高攻军 15%，最多 4 层，换旬清零。同一次战法只计一次",
                v => $"本旬每次受到敌军普攻或战法造成的实际兵损，攻军提高 {v}%，最多 4 层（{4*v}%），换旬清零。同一次战法的多段伤害和追加伤害只计一次"),
            new BuiltIn(PersonalityEffectKey.Decapitate, null, "普攻概率削减敌主将体力",
                "1～99 为基础点数，概率 50%。100～9999 的末两位是概率，00 必定，前面是基础点数。250 表示 50% 扣 2 点，100 表示必扣 1 点（均为基础值）",
                PreviewStamina),
            new BuiltIn(PersonalityEffectKey.Surprise, null, "战法概率追加半威力伤害",
                "1～100，填 25 时，每次伤害战法有 25% 概率以一半威力追加伤害，多个目标共用一次判定",
                v => $"每次发动伤害战法有 {v}% 概率以一半威力对原目标追加伤害。多段和多个目标共用一次判定，伤害重新计算，不重复施加异常状态"),
            new BuiltIn(PersonalityEffectKey.Redirect, null, "所受战法兵损转给其他敌军",
                "1～100，填 30 时，将所受战法兵损的 30% 转给本队 2 格内另一支敌军，排除施法者",
                v => $"将所受战法兵损的 {v}% 转给本队 2 格内另一支敌军，排除施法者。优先选最近的，同距选可承接兵力多的，再同则选编号小的。无法转移的部分仍由本队承担"),
            new BuiltIn(PersonalityEffectKey.Victory, null, "己方击破敌军后增伤",
                "1～100，填 3 时，本队出征后本势力每击破一支敌军，普攻和战法增伤 3%，最多 10 层",
                v => $"本队出征后，本势力每击破一支敌军，本队普攻和战法伤害提高 {v}%，最多 10 层（{10*v}%）。同一次战法按发动前的击破数计算"),
            new BuiltIn(PersonalityEffectKey.Demoralize, null, "部分兵损转为敌军士气损失",
                "1～100，填 20 时，取本队造成兵损的 20% 换取敌军士气损失，每满 50 兵换 1 点，每次最多 8 点",
                v => $"取本队普攻或战法对敌军造成兵损的 {v}% 换取敌军士气损失。每满 50 兵换 1 点，每次结算最多 8 点，按实际扣除的士气折减兵损，未兑换部分仍扣兵"),
            new BuiltIn(PersonalityEffectKey.LastPlan, null, "被击破时使周围敌军混乱",
                "十位为格数，个位为天数，各 1～9。填 33 时，本队因兵尽或士气溃败被敌军击破，使 3 格内敌军混乱 3 日",
                v => $"本队因兵尽或士气溃败被敌军击破时，使本队 {v/10} 格内的敌军混乱 {v%10} 日。主动撤销和剧情移除不触发"));

    private static string PreviewStamina(int value)
    {
        int basis = value < 100 ? value : value / 100;
        int chance = value < 100 ? 50 : value % 100 == 0 ? 100 : value % 100;
        return $"每次普攻使敌军实际损兵时，独立以 {chance}% 概率扣敌主将体力，基础 {basis} 点。" +
            "双方主将武力差不足 15 点不调整，差 15～29 点调整 1 点，差 30 点以上调整 2 点。" +
            "本方较高多扣，较低少扣，每次至少扣 1 点，敌主将至少保留 1 点。无每日次数或总额限制。低体力灭队时可能加重伤病";
    }

    public static IReadOnlyList<PersonalityEffectDefinition> All => Registry.All;

    public static byte DefaultId(PersonalityEffectKey key) =>
        All.FirstOrDefault(e => e.Key == key)?.DefaultId ?? throw new ArgumentOutOfRangeException(nameof(key));

    public static PersonalityEffectDefinition? FindDefault(byte id) => Registry.FindDefault(id);
}
