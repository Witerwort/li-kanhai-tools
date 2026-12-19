namespace LiKanhaiTools;

public sealed record RegionCityOption(int Id, string Name)
{
    public override string ToString() => Name;
}

public sealed record RegionCityTotals(int Count, long Gold, long Food, long Troops);

internal sealed record CityPair(RegionCityOption? A, RegionCityOption? B)
{
    public CityPair Swap() => new(B, A);
}

internal sealed record CityMetric(string Metric, string A, string B, string Difference, string Ratio);

internal sealed record CityComparisonSummary(string LeftHeading, string RightHeading, string Note, CityMetric[] Rows);

public static class RegionCityComparison
{
    public static IReadOnlyList<RegionCityOption> Cities(RegionIncomeDocument document) => document.Regions
        .GroupBy(r => r.CityId).OrderBy(g => g.Key).Select(g => new RegionCityOption(g.Key, g.First().CityName)).ToList();

    public static IReadOnlyList<RegionIncome> Regions(RegionIncomeDocument document, int cityId) => document.Regions
        .Where(r => r.CityId == cityId).OrderBy(r => r.Id).ToList();

    public static RegionCityTotals Totals(IEnumerable<RegionIncome> regions)
    {
        int count = 0; long gold = 0, food = 0, troops = 0;
        foreach (var r in regions) { count++; gold += r.Gold; food += r.Food; troops += r.Troops; }
        return new RegionCityTotals(count, gold, food, troops);
    }

    internal static CityPair Select(IReadOnlyList<RegionCityOption> cities, int? first, int? second)
    {
        var a = cities.FirstOrDefault(c => c.Id == first) ?? cities.FirstOrDefault();
        var b = cities.FirstOrDefault(c => c.Id == second) ??
            cities.FirstOrDefault(c => c.Id != a?.Id) ?? a;
        return new(a, b);
    }

    internal static CityComparisonSummary Summarize(RegionCityOption a, RegionCityOption b,
        IReadOnlyList<RegionIncome> left, IReadOnlyList<RegionIncome> right)
    {
        var at = Totals(left);
        var bt = Totals(right);
        string note = a.Id == b.Id ? "当前选择了同一座城市，可在上方选择另一座。" :
            "两侧分别列出所属府；基础值总和不等于实际月收入。● 表示尚未保存的修改。";
        return new($"{a.Name} · {at.Count}府 · {left.Count(r => r.IsChanged)}府已修改",
            $"{b.Name} · {bt.Count}府 · {right.Count(r => r.IsChanged)}府已修改", note,
            [Row("府数量", at.Count, bt.Count), Row("金钱基础值总和", at.Gold, bt.Gold),
             Row("粮食基础值总和", at.Food, bt.Food), Row("募兵基础值总和", at.Troops, bt.Troops)]);
    }

    private static CityMetric Row(string metric, long a, long b)
    {
        long delta = a - b;
        string difference = delta > 0 ? "+" + delta.ToString("N0") : delta.ToString("N0");
        string ratio = b == 0 ? "—" : ((decimal)delta / b * 100).ToString("+0.0;-0.0;0.0") + "%";
        return new(metric, a.ToString("N0"), b.ToString("N0"), difference, ratio);
    }
}
