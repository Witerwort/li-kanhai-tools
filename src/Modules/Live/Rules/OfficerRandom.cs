namespace LiKanhaiTools;

// Absolute mode draws from Min..Max. Relative mode uses Max as the radius and
// optionally narrows the final inclusive interval with Lower and Upper.
internal sealed record RandomRange(int Min, int Max, bool Relative = false, int? Lower = null, int? Upper = null)
{
    internal void Require(string name, int low, int high, bool allowRelative = false)
    {
        if (Relative)
        {
            if (!allowRelative || Min != 0 || Max < 0 || Max > high - low)
                throw new InvalidDataException($"{name}浮动幅度须在 0–{high - low} 之间。");
        }
        else if (Lower.HasValue || Upper.HasValue)
            throw new InvalidDataException($"{name}只有原值浮动模式可以额外设置结果范围。");
        int lower = Relative ? Lower ?? low : Min;
        int upper = Relative ? Upper ?? high : Max;
        if (lower < low || upper > high || lower > upper)
            throw new InvalidDataException($"{name}须在 {low}–{high} 之间，且下限不能高于上限。");
    }

    internal int Draw(Random random, int original = 0, int low = 0, int high = 120)
    {
        if (!Relative) return random.Next(Min, Max + 1);
        int lower = Lower ?? low;
        int upper = Upper ?? high;
        // Clamp both endpoints. If the windows do not overlap, both become the nearest boundary.
        return random.Next(Math.Clamp(original - Max, lower, upper), Math.Clamp(original + Max, lower, upper) + 1);
    }
}

internal enum TraitDraw { SameColor, SameCount, CustomCount }

internal sealed record OfficerAbilityRanges(RandomRange? Leadership = null, RandomRange? Strength = null,
    RandomRange? Intelligence = null, RandomRange? Politics = null, RandomRange? Charisma = null)
{
    internal (string Name, RandomRange? Range)[] Entries() =>
        [("统率", Leadership), ("武力", Strength), ("智力", Intelligence), ("政治", Politics), ("魅力", Charisma)];
}

internal sealed record OfficerRandomOptions
{
    public bool IncludeHistorical { get; init; } = true;
    public bool IncludeCustom { get; init; } = true;
    public ushort[] ExcludedIds { get; init; } = [];

    internal void ValidateScope()
    {
        if (!IncludeHistorical && !IncludeCustom)
            throw new InvalidDataException("请至少选择历史武将或自建武将。");
        if (ExcludedIds.Any(id => !OfficerRandomRules.SupportedId(id)) ||
            ExcludedIds.Distinct().Count() != ExcludedIds.Length)
            throw new InvalidDataException("排除名单编号异常，请重新读取。");
    }

    public RandomRange? Abilities { get; init; }
    public OfficerAbilityRanges? AbilityRanges { get; init; }

    internal (string Name, RandomRange? Range)[] GetAbilityRanges() =>
        (AbilityRanges ?? new(Abilities, Abilities, Abilities, Abilities, Abilities)).Entries();

    public bool Policy { get; init; }
    public bool Doctrine { get; init; }
    public RandomRange? PolicyLevel { get; init; }
    public TraitDraw? Traits { get; init; }
    public RandomRange? TraitCount { get; init; }
    public bool Tactics { get; init; }
    public RandomRange? TacticCount { get; init; }
    public bool Formations { get; init; }
    public RandomRange? FormationCount { get; init; }
    public RandomRange? Heart { get; init; }
    public bool Supplies { get; init; }

    internal bool HasChanges => GetAbilityRanges().Any(ability => ability.Range != null) || Policy || Doctrine ||
        PolicyLevel != null || Traits != null || Tactics || Formations || Heart != null || Supplies;

    public void Validate() => Validate(allowEmpty: false);

    internal void Validate(bool allowEmpty)
    {
        ValidateScope();
        var abilities = GetAbilityRanges();
        if (!allowEmpty && !HasChanges)
            throw new InvalidDataException("请至少选择一项要随机的内容。");
        foreach (var (name, range) in abilities)
            range?.Require(name, 0, 120, true);
        PolicyLevel?.Require("施政等级", 1, 6);
        Heart?.Require("内心", 1, 5, true);
        if ((Traits.HasValue && !Enum.IsDefined(Traits.Value)) ||
            (Traits == TraitDraw.CustomCount) != (TraitCount != null))
            throw new InvalidDataException("请选择个性随机方式和相应的数量范围。");
        if ((!Tactics && TacticCount != null) || (!Formations && FormationCount != null))
            throw new InvalidDataException("请先选择对应的战法或阵型选项。");
        TraitCount?.Require("个性数量", 0, 5);
        TacticCount?.Require("战法数量", 0, 10);
        FormationCount?.Require("阵型数量", 1, 10);
    }
}

internal sealed record OfficerRandomPool(IReadOnlyDictionary<int, byte> Traits, int[] Tactics, int[] Policies);

internal static class OfficerRandomRules
{
    internal static bool Custom(ushort id) => id is >= 3001 and <= 3150;
    internal static bool SupportedId(ushort id) => id is >= 1 and <= 1000 || Custom(id);
    internal static bool InCategory(ushort id, OfficerRandomOptions options) =>
        SupportedId(id) && (Custom(id) ? options.IncludeCustom : options.IncludeHistorical);
    internal static bool Included(ushort id, OfficerRandomOptions options) =>
        InCategory(id, options) && !options.ExcludedIds.Contains(id);

    internal static bool Eligible(byte status, int force, int city) =>
        status is >= 1 and <= 8 && !LiveOfficerRules.IsForeign(force, city);

    internal static int[] Draw(Random random, string name, IEnumerable<int> source, int oldCount, RandomRange? range)
    {
        var candidates = source.Distinct().ToArray();
        int required = range?.Max ?? oldCount;
        if (required > candidates.Length)
            throw new InvalidDataException($"战局中可选的{name}只有 {candidates.Length} 项，无法抽取 {required} 项。");
        int count = range?.Draw(random) ?? oldCount;
        random.Shuffle(candidates);
        return candidates[..count];
    }

    // The first three custom slots in some games are fixed traits in others.
    // The live type is authoritative. The id alone never establishes a custom trait.
    private static bool KnownTrait(int id, byte type) => id is >= 1 and <= 355 &&
        (type is 1 or 2 or 3 || type == 5 && id >= 256);

    internal static bool ValidTrait(int id, byte type, string name) =>
        KnownTrait(id, type) && !string.IsNullOrWhiteSpace(name) && !name.Any(char.IsControl) &&
        name.Trim() is not ("无效" or "无" or "未使用" or "空白" or "占位");

    internal static int[] DrawTraits(Random random, OfficerRandomOptions options, OfficerRandomPool pool, int[] slots)
    {
        var colors = pool.Traits.Where(x => KnownTrait(x.Key, x.Value))
            .ToDictionary(x => x.Key, x => x.Value);
        int Rank(int id) => id == 0 ? 5 : colors.GetValueOrDefault(id) switch
        {
            3 => 0, 5 => 1, 1 => 2, 2 => 3, _ => 4
        };
        if (options.Traits != TraitDraw.SameColor)
            return Draw(random, "个性", colors.Keys, slots.Count(id => id != 0), options.TraitCount)
                .OrderBy(Rank).ToArray();

        // Keep original custom and unclassified ids. OrderBy preserves their relative order.
        var result = slots.ToArray();
        foreach (var group in Enumerable.Range(0, slots.Length).GroupBy(i => colors.GetValueOrDefault(slots[i])))
        {
            if (group.Key is 0 or 5) continue;
            var picked = Draw(random, "同色个性", colors.Where(x => x.Value == group.Key).Select(x => x.Key),
                group.Count(), null);
            int index = 0;
            foreach (int slot in group) result[slot] = picked[index++];
        }
        return result.OrderBy(Rank).ToArray();
    }
}
