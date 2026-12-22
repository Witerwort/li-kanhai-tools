using System.Collections.Immutable;

namespace LiKanhaiTools;

internal enum AllianceFate { Unknown, Surrendered, Captured, Free, Released, Other }
internal enum AllianceColor { Neutral, Gold, Custom, Blue, Red }
internal sealed record AllianceTrait(int Id, AllianceColor Color);

internal sealed record AllianceOfficer(AllianceKey Key, string Name, ImmutableArray<int> Stats)
{
    public ImmutableArray<int> Dislikes { get; init; } = [];
    public ImmutableArray<AllianceTrait> Traits { get; init; } = [];
    public bool Blocked { get; init; }
    public int Score(bool colors)
    {
        if (!colors) return AllianceRules.Score100(Stats.ToArray());
        var traits = Traits.Where(t => t.Id > 0).GroupBy(t => t.Id)
            .Select(group => group.OrderByDescending(t => t.Color == AllianceColor.Custom).First().Color).ToArray();
        int Count(AllianceColor color) => traits.Count(t => t == color);
        return AllianceRules.Score100(Stats.ToArray(), Count(AllianceColor.Gold), Count(AllianceColor.Custom),
            Count(AllianceColor.Blue), Count(AllianceColor.Red));
    }
}

internal sealed record AllianceCity(int Id, string Name, int Troops, int Capacity, int Distance = -1)
{
    public bool Capital { get; init; }
    public bool Besieged { get; init; }
    public bool CanHost { get; init; } = true;
}

internal sealed record AllianceForce(AllianceKey Key, string Name, int Ruler,
    ImmutableArray<AllianceCity> Cities, ImmutableArray<AllianceOfficer> Officers)
{
    // 输入已排除非现役和特殊人物，城外兵力已按据点和部队去重。
    public int FieldTroops { get; init; }
    public int Troops => FieldTroops + Cities.Sum(city => city.Troops);
    public AllianceCity? Destination(int exclude = 0) => Cities.Where(c => c.Id != exclude && c.CanHost)
        .OrderByDescending(c => c.Capital).ThenBy(c => c.Distance < 0 ? int.MaxValue : c.Distance)
        .ThenByDescending(c => c.Troops).ThenBy(c => c.Id).FirstOrDefault();
}

// 战后所有正常势力共用同一份世界快照。未能确认个性分类时整局统一按五维计分。
internal sealed record AllianceWorld(ImmutableArray<AllianceForce> Forces, int CityCount)
{
    public bool Colors { get; init; }
    public ImmutableDictionary<(int From, int To), int> Distances { get; init; } =
        ImmutableDictionary<(int, int), int>.Empty;
}

internal sealed record AllianceConquest(Guid Event, AllianceForce Loser, AllianceKey Winner,
    ImmutableDictionary<AllianceKey, AllianceFate> Results)
{
    // 适配器必须同时确认敌对末城攻占、正式灭亡、处置完成及未逾期。
    public bool Confirmed { get; init; }
    public bool Ended { get; init; }
}

internal sealed record AllianceSeason
{
    public static AllianceSeason Empty { get; } = new();
    public bool Stopped { get; private init; }
    public bool Paused { get; private init; }
    public ImmutableHashSet<AllianceKey> Graduated { get; private init; } = ImmutableHashSet<AllianceKey>.Empty;
    private int LastMonth { get; init; } = -1;
    private int LastTurn { get; init; } = -1;
    private AllianceKey Leader { get; init; }
    private int Dominance { get; init; }
    private ImmutableDictionary<AllianceKey, (int Power, int Army)> Months { get; init; } =
        ImmutableDictionary<AllianceKey, (int, int)>.Empty;

    internal AllianceSeason Observe(AllianceWorld world, int turn, bool monthEnd)
    {
        if (turn < LastTurn) return this;
        var ranking = AllianceRules.Rank(world);
        var leader = ranking.MaxBy(f => f.Cities.Length);
        bool dominance = leader != null && world.CityCount > 0 && 5L * leader.Cities.Length >= 3L * world.CityCount;
        var graduated = Graduated.Union(ranking.Where(f => f.Cities.Length >= 5).Select(f => f.Key));
        var next = this with
        {
            Graduated = graduated, LastTurn = turn, Paused = dominance,
            Stopped = Stopped || turn >= 720 || ranking.Length <= 4
        };
        if (!monthEnd || LastMonth >= turn / 3) return next;

        bool consecutive = LastMonth == turn / 3 - 1;
        int months = !dominance ? 0 : consecutive && Leader == leader!.Key ? Dominance + 1 : 1;
        int count = AllianceRules.WeakCount(ranking.Length);
        var top = ranking.TakeLast(count).Select(f => f.Key).ToHashSet();
        var armies = ranking.Reverse().OrderByDescending(f => f.Troops).Take(count).Select(f => f.Key).ToHashSet();
        var streaks = ImmutableDictionary.CreateBuilder<AllianceKey, (int, int)>();
        foreach (var force in ranking)
        {
            var key = force.Key;
            var old = consecutive ? Months.GetValueOrDefault(key) : default;
            int power = top.Contains(key) ? old.Power + 1 : 0;
            int army = armies.Contains(key) ? old.Army + 1 : 0;
            if (power >= 6 || army >= 6) graduated = graduated.Add(key);
            streaks[key] = (power, army);
        }
        return next with
        {
            LastMonth = turn / 3, Dominance = months, Leader = leader?.Key ?? default,
            Stopped = next.Stopped || months >= 3, Graduated = graduated, Months = streaks.ToImmutable()
        };
    }
}
