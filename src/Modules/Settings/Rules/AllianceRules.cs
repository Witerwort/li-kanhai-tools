using System.Collections.Immutable;

namespace LiKanhaiTools;

internal sealed record AllianceDecision(AllianceGame Game, int N, int Q, int W, int F, int B, int V,
    int S, int P, int Quota, int Roll, ImmutableArray<AllianceDeparture> Moves, string Reason);

internal static class AllianceRules
{
    public static int Score100(int[] stats, int gold = 0, int custom = 0, int blue = 0, int red = 0)
    {
        if (stats.Length != 5 || stats.Any(n => n is < 0 or > 255))
            throw new ArgumentException("名将评分需提供完整基础五维。");
        var sorted = stats.OrderDescending().ToArray();
        return sorted[0] * 50 + sorted[1] * 30 + stats.Sum() * 4 +
            Math.Clamp(gold * 300 + custom * 100 + blue * 50 - red * 100, -500, 1000);
    }

    public static int Base(int n, int q) => n < 12 || q < 4 ? 0 : Math.Clamp(Math.Min(n * 8 / 100, q / 5), 1, 5);
    public static int Victory(int q, int w) =>
        q <= 0 || 5L * w < q ? 0 : 5L * w < 2L * q ? 1 : 5L * w < 3L * q ? 2 : 5;
    public static int WeakCount(int s) => (s * 3 + 9) / 10;

    public static int Quota(int b, int v, int s, int owned, int cities, int roll1000)
    {
        if (cities <= 0 || owned <= 0 || b <= 0 || v <= 0 || roll1000 is < 0 or >= 1000) return 0;
        int cap = s switch { >= 20 => 5, >= 15 => 4, >= 10 => 3, >= 7 => 2, >= 5 => 1, _ => 0 };
        int pressure = (owned * 10L / cities) switch { < 3 => 100, 3 => 80, 4 => 60, 5 => 30, _ => 0 };
        int percent = Math.Min(Math.Min(b, v), cap) * Math.Min(cap * 20, pressure);
        return percent / 100 + (roll1000 < percent % 100 * 10 ? 1 : 0);
    }

    internal static bool ValidWorld(AllianceWorld world)
    {
        if (world.Forces.IsDefaultOrEmpty || world.CityCount <= 0) return false;
        var forces = new HashSet<int>();
        var towns = new HashSet<int>();
        foreach (var force in world.Forces)
        {
            if (!force.Key.Valid || !forces.Add(force.Key.Id) || force.Cities.IsDefaultOrEmpty ||
                force.Officers.IsDefault || force.FieldTroops < 0) return false;
            foreach (var city in force.Cities)
                if (city.Id <= 0 || !towns.Add(city.Id) || city.Distance < -1 ||
                    city.Troops < 0 || city.Capacity < 0) return false;
        }
        return towns.Count <= world.CityCount;
    }

    public static ImmutableArray<AllianceForce> Rank(AllianceWorld world)
    {
        if (world.Forces.IsDefaultOrEmpty) return [];
        var rows = world.Forces.Where(f => f.Key.Valid && !f.Cities.IsDefaultOrEmpty && !f.Officers.IsDefault)
            .Select(f => new { Force = f, Cities = f.Cities.Length, f.Troops, Staff = f.Officers.Length,
                Stars = f.Officers.Count(p => p.Score(world.Colors) >= 8500) }).ToArray();
        if (rows.Length == 0) return [];
        // 同乘四个分母，避免除法精度把同分误判成强弱。最大值为零的一项其分子也为零。
        decimal a = rows.Max(f => f.Cities), b = Math.Max(1, rows.Max(f => f.Troops));
        decimal c = Math.Max(1, rows.Max(f => f.Staff)), d = Math.Max(1, rows.Max(f => f.Stars));
        return [.. rows.OrderBy(f => 40 * b * c * d * f.Cities + 30 * a * c * d * f.Troops +
                15 * a * b * d * f.Staff + 15 * a * b * c * f.Stars)
            .ThenBy(f => f.Cities).ThenBy(f => f.Troops).ThenBy(f => f.Staff).ThenBy(f => f.Force.Key.Id)
            .Select(f => f.Force)];
    }

    public static AllianceDecision Resolve(AllianceGame game, AllianceWorld world, AllianceConquest battle,
        int seed = 0, AllianceSeason? season = null)
    {
        AllianceDecision Skip(string reason) => new(game, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], reason);
        if (battle.Ended)
        {
            game = game.Close(AllianceFinish.Ended);
            return Skip("天下已定，所有旅途结束。");
        }
        if (game.Processed(battle.Event)) return Skip("本次灭亡已经结算。");
        var loser = battle.Loser;
        if (!battle.Confirmed || battle.Event == Guid.Empty || !loser.Key.Valid || !ValidWorld(world) ||
            loser.Cities.IsDefaultOrEmpty || loser.Cities.Length != 1 || loser.Officers.IsDefaultOrEmpty ||
            !battle.Winner.Valid || !world.Forces.Any(f => f.Key == battle.Winner &&
                f.Cities.Any(c => c.Id == loser.Cities[0].Id)) ||
            world.Forces.Any(f => f.Key == loser.Key) || !loser.Officers.Any(p => p.Key.Id == loser.Ruler) ||
            loser.Officers.Any(p => !p.Key.Valid || battle.Results.GetValueOrDefault(p.Key) == AllianceFate.Unknown))
            return Skip("末城归属、原名单或原生处置尚未确认。");
        if (loser.Officers.Concat(world.Forces.SelectMany(f => f.Officers))
            .Any(p => p.Stats.IsDefault || p.Stats.Length != 5 || p.Stats.Any(n => n is < 0 or > 255)))
            return Skip("基础五维不完整。");

        var people = loser.Officers.DistinctBy(p => p.Key).OrderBy(p => p.Key.Id).ToArray();
        var stars = people.Where(p => p.Key.Id != loser.Ruler && p.Score(world.Colors) >= 8500).ToArray();
        int w = stars.Count(p => battle.Results[p.Key] is AllianceFate.Surrendered or AllianceFate.Captured);
        var free = stars.Where(p => battle.Results[p.Key] == AllianceFate.Free && !p.Blocked &&
            !game.HasDeparted(p.Key)).ToList();
        var ranking = Rank(world);
        if (!ranking.Any(f => f.Key == battle.Winner) || ranking.GroupBy(f => f.Key.Id).Any(g => g.Count() > 1))
            return Skip("存活势力或胜方城市无法确认。");
        int s = ranking.Length, owned = ranking.Max(f => f.Cities.Length);
        int p100 = world.CityCount > 0 ? owned * 100 / world.CityCount : 0;
        int b = Base(people.Length, stars.Length), v = Victory(stars.Length, w);
        // 单独随机序列。默认试演选用能重现策划示例的种子，正常抽签从不检查姓名或名次。
        var random = new Random(unchecked(seed + 1177));
        int roll = random.Next(1000);
        season = (season ?? AllianceSeason.Empty).Observe(world, game.Turn, false);
        int quota = !game.CanDispatch || season.Stopped || free.Count == 0 ? 0 :
            Quota(b, v, s, owned, world.CityCount, roll);
        var weak = ranking.Take(WeakCount(s)).Where(f => f.Key != battle.Winner &&
            !season.Graduated.Contains(f.Key) && f.Cities.Length <= 4 && f.Troops >= 5000 &&
            !(f.Cities.Length == 1 && f.Cities[0] is { Besieged: true, Troops: < 3000 })).ToArray();

        var moves = new List<AllianceDeparture>();
        var candidates = free.ToList();
        while (moves.Count < quota && candidates.Count > 0)
        {
            var available = new List<AllianceDeparture>();
            foreach (var officer in candidates)
            {
                int score = officer.Score(world.Colors);
                if (score >= 9500 && moves.Any(m => m.Score100 >= 9500)) continue;
                foreach (var host in weak)
                {
                    if (moves.Any(m => m.Target == host.Key) || officer.Dislikes.Contains(host.Ruler) ||
                        host.Destination() is not { } city) continue;
                    int leader = officer.Stats[0];
                    var request = new AllianceDeparture(officer.Key, host.Key, city.Id, city.Distance,
                        AllianceGame.StandardTroops(leader), score) { Leadership = leader };
                    if (!game.CanHost(request)) continue;
                    available.Add(request);
                    break;
                }
            }
            if (available.Count == 0) break;
            var chosen = available[random.Next(available.Count)];
            moves.Add(chosen);
            candidates.RemoveAll(p => p.Key == chosen.Person);
        }

        var updated = game.Depart(battle.Event, [.. moves]);
        string reason = moves.Count > 0 ? "" : season.Stopped || !game.CanDispatch ? "天下进入永久停发期。" :
            world.CityCount <= 0 ? "无法确认可占领城市总数。" : season.Paused ? "霸主已占六成城，暂停启程。" :
            b == 0 ? "旧臣或名将人数未达门槛。" : v == 0 ? "胜方所得不足两成，保留所有在野名将。" :
            free.Count == 0 ? "没有可启程的新在野名将。" : quota == 0 ? "本轮取整后没有名额。" :
            "最弱三成势力均无合适去处。";
        return new(updated, people.Length, stars.Length, w, free.Count, b, v, s, p100, quota, roll,
            [.. moves.Select(m => m with { Troops = updated.Active[m.Person].Troops })], reason);
    }
}
