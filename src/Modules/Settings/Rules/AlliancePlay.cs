using System.Collections.Immutable;

namespace LiKanhaiTools;

// 每局试演只持有复制的数值。试演中发生的城陷、入仕及增兵均不回写快照来源。
internal sealed record AlliancePlay
{
    private static readonly Guid CampaignId = new("9ec18966-35ad-46fd-9a40-9fcb41f21ca0");
    private static readonly Guid EventId = new("abf16596-fcbe-402d-85f7-d4828f229008");
    public required AllianceGame Game { get; init; }
    public required AllianceWorld World { get; init; }
    public required AllianceConquest Battle { get; init; }
    public required AllianceDecision Decision { get; init; }
    public required AllianceSeason Season { get; init; }
    public required ImmutableArray<string> Messages { get; init; }
    public required ImmutableArray<AllianceForce> Weak { get; init; }
    public int Scenario { get; init; }
    public int N => Decision.N;
    public int Q => Decision.Q;
    public int W => Decision.W;
    public int F => Decision.F;
    public int B => Decision.B;
    public int V => Decision.V;
    public int S => Decision.S;
    public int P => Decision.P;
    public int Quota => Decision.Quota;
    public string WinnerName => World.Forces.First(f => f.Key == Battle.Winner).Name;
    public AllianceOfficer Officer(AllianceKey person) => Battle.Loser.Officers.First(o => o.Key == person);
    public AllianceForce Host(AllianceKey target) => Weak.First(h => h.Key == target);

    public static AlliancePlay Start(int scenario = 0, int seed = 0)
    {
        if (scenario is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(scenario));
        var (world, battle) = AllianceExamples.Create(scenario);
        return Begin(world, battle, scenario, seed);
    }

    public static AlliancePlay FromWorld(AllianceWorld world, int loser, int winner, int seed = 0)
    {
        if (!AllianceRules.ValidWorld(world)) throw new ArgumentException("城市归属、数量或距离不完整。");
        if (loser == winner || world.Forces.Count(f => f.Key.Id == loser) != 1 ||
            world.Forces.Count(f => f.Key.Id == winner) != 1)
            throw new ArgumentException("请选择两个不同的存续势力。");
        var old = world.Forces.Single(f => f.Key.Id == loser);
        var victor = world.Forces.Single(f => f.Key.Id == winner);
        if (old.Cities.IsDefaultOrEmpty || !old.Officers.Any(p => p.Key.Id == old.Ruler))
            throw new ArgumentException("缺少假设覆灭势力的末城或君主。");
        var origin = old.Cities.OrderByDescending(c => c.Capital).ThenBy(c => c.Id).First();

        // 军情来自玩家选择的当前快照。只假定其余旧城已失，末城转归胜方。
        // 每人独立模拟 15% 投降、50% 被俘、35% 在野。与流亡抽选使用不同的随机序列。
        var random = new Random(unchecked(seed + 613));
        var outcomes = old.Officers.OrderBy(o => o.Key.Id).ToImmutableDictionary(o => o.Key,
            o => o.Key.Id == old.Ruler ? AllianceFate.Other : random.Next(100) switch
            {
                < 15 => AllianceFate.Surrendered, < 65 => AllianceFate.Captured, _ => AllianceFate.Free
            });
        var forces = world.Forces.Where(f => f.Key != old.Key).Select(f =>
        {
            var towns = f.Cities.Select(c => c with
            {
                Distance = world.Distances.GetValueOrDefault((origin.Id, c.Id), c.Distance)
            }).ToImmutableArray();
            return f.Key == victor.Key ? f with
            {
                Cities = towns.Add(origin with { Capital = false, Distance = 0 }),
                Officers = f.Officers.AddRange(old.Officers.Where(o => outcomes[o.Key] == AllianceFate.Surrendered))
            } : f with { Cities = towns };
        });
        return Begin(world with { Forces = [.. forces] }, new(EventId, old with { Cities = [origin] },
            victor.Key, outcomes) { Confirmed = true }, 4, seed);
    }

    private static AlliancePlay Begin(AllianceWorld world, AllianceConquest battle, int scenario, int seed)
    {
        var game = AllianceGame.Start(CampaignId);
        var season = AllianceSeason.Empty.Observe(world, 0, false);
        var decision = AllianceRules.Resolve(game, world, battle, seed, season);
        var weak = AllianceRules.Rank(world).Take(AllianceRules.WeakCount(decision.S)).ToImmutableArray();
        var winner = world.Forces.Single(f => f.Key == battle.Winner);
        var messages = ImmutableArray.CreateBuilder<string>();
        messages.Add($"第 0 旬　{winner.Name}攻下{battle.Loser.Cities[0].Name}，{battle.Loser.Name}覆灭。" +
            $"胜方收降或扣押名将 {decision.W} 人。");
        if (decision.Moves.Length == 0) messages.Add(decision.Reason);
        foreach (var move in decision.Moves)
        {
            var officer = battle.Loser.Officers.Single(p => p.Key == move.Person);
            var host = weak.Single(h => h.Key == move.Target);
            var city = host.Cities.Single(c => c.Id == move.City);
            messages.Add($"启程　{officer.Name}携 {move.Troops} 人投奔{host.Name}，" +
                $"预计第 {decision.Game.Active[move.Person].Due} 旬抵达{city.Name}。");
        }
        return new()
        {
            Game = decision.Game, Season = season, World = world, Battle = battle, Decision = decision,
            Weak = weak, Scenario = scenario, Messages = messages.ToImmutable()
        };
    }

    public AlliancePlay Next() => Next(null);

    // 玩家可指定一座正在被援助的城市在下一旬失守。原生结果始终先于抵达。
    public AlliancePlay Next(AllianceKey? loseCityFor)
    {
        if (Game.Active.Count == 0) return this;
        int turn = Game.Turn + 1;
        var game = Game;
        var messages = Messages.ToBuilder();
        var forces = World.Forces;
        var losses = new HashSet<AllianceKey>();
        foreach (var (person, trip) in Game.Active)
        {
            if (person != loseCityFor && !(Scenario == 0 && turn == 4 && trip.Target == Weak[2].Key) &&
                !(Scenario == 1 && turn == 2 && trip.Target == Weak[0].Key)) continue;
            var host = forces.Single(f => f.Key == trip.Target);
            var town = host.Cities.Single(c => c.Id == trip.City);
            var remaining = host.Cities.Remove(town);
            var winner = forces.First(f => f.Key == Battle.Winner);
            forces = forces.Replace(winner, winner with { Cities = winner.Cities.Add(town with { Capital = false }) });
            forces = remaining.Length == 0 ? forces.Remove(host) : forces.Replace(host, host with { Cities = remaining });
            losses.Add(trip.Target);
        }

        var season = Season.Observe(World with { Forces = forces }, turn, turn % 3 == 2);
        foreach (var move in Decision.Moves)
        {
            if (!Game.Active.TryGetValue(move.Person, out var trip)) continue;
            var host = forces.FirstOrDefault(f => f.Key == trip.Target);
            var officer = Officer(move.Person);
            var city = host?.Cities.FirstOrDefault(c => c.Id == trip.City);
            bool arrived = city != null && turn >= trip.Due;
            game = game.Advance(turn, move.Person, new(trip.Target)
            {
                City = trip.City, TargetGone = host == null, CityLost = losses.Contains(trip.Target),
                AlternateCity = host?.Destination()?.Id ?? 0, Joined = arrived, TroopsConfirmed = arrived,
                FreeSpace = city == null ? 0 : Math.Max(0, city.Capacity - city.Troops)
            });
            string prefix = $"第 {turn} 旬　";
            if (game.Active.TryGetValue(move.Person, out var next))
            {
                if (next.City != trip.City)
                    messages.Add(prefix + $"{officer.Name}改道{host!.Cities.Single(c => c.Id == next.City).Name}，第 {next.Due} 旬抵达。");
                continue;
            }

            var receipt = game.Receipts[move.Person];
            if (receipt.Result == AllianceFinish.Arrived && host != null && city != null)
            {
                var changed = city with { Troops = city.Troops + receipt.Accepted!.Value };
                forces = forces.Replace(host, host with
                {
                    Cities = host.Cities.Replace(city, changed), Officers = host.Officers.Add(officer)
                });
                messages.Add(prefix + $"{officer.Name}投效{host.Name}，忠诚 95。{city.Name}增兵 {receipt.Accepted}，" +
                    $"驻军 {city.Troops:N0} → {changed.Troops:N0}，解散 {receipt.Disbanded} 人。");
            }
            else
            {
                string lost = host == null ? Host(trip.Target).Name + "覆灭" : "无处可归";
                messages.Add(prefix + $"{lost}，{officer.Name}转为在野，{trip.Troops} 人解散。");
            }
        }
        return this with { Game = game, Season = season, World = World with { Forces = forces }, Messages = messages.ToImmutable() };
    }
}
