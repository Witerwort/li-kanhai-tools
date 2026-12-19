namespace LiKanhaiTools;

internal sealed record RegionBatch(RegionIncome Region, int Gold, int Food, int Troops)
{
    public static IReadOnlyList<RegionBatch>? Plan(IEnumerable<RegionIncome> regions, int?[] inputs, bool percent)
    {
        var edits = new List<RegionBatch>();
        foreach (var r in regions)
        {
            int gold = RegionRules.Scale(r.Gold, inputs[0], percent);
            int food = RegionRules.Scale(r.Food, inputs[1], percent);
            int troops = RegionRules.Scale(r.Troops, inputs[2], percent);
            if (gold is < 0 or > 65535 || food is < 0 or > 65535 || troops is < 0 or > 65535)
                return null;
            if ((gold, food, troops) != (r.Gold, r.Food, r.Troops))
                edits.Add(new RegionBatch(r, gold, food, troops));
        }
        return edits;
    }

    public void Apply() => (Region.Gold, Region.Food, Region.Troops) = (Gold, Food, Troops);
}
