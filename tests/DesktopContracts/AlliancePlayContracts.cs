using LiKanhaiTools;
using System.Collections.Immutable;

internal static class AlliancePlayContracts
{
    internal static void Run(Action<bool, string> check)
    {
        Limits(check);
        Story(check);
        Settlement(check);
        WorldState(check);
        BattleInput(check);
    }

    private static AllianceKey Key(int id) => new(id, 1);
    private static AllianceOfficer Officer(int id, int level) =>
        new(Key(id), $"将{id}", [level, level, level, level, level]);
    private static AllianceForce Force(int id, int troops = 5000) =>
        new(Key(id), $"势力{id}", id, [new(id, $"城{id}", troops, 50000, 5) { Capital = true }], [Officer(id, 80)]);
    private static AllianceWorld World() =>
        new(Enumerable.Range(1, 20).Select(i => Force(i, 5000 + 100 * (i - 1))).ToImmutableArray(), 30);

    // 提供给未显示的 STA 单例。首家有足够名将，后 20 家组成战后排名。
    internal static AllianceWorld BattleSample()
    {
        var world = World();
        return world with
        {
            Forces = world.Forces.Insert(0, Fall().Loser with { Cities = Force(21).Cities }),
            Distances = Enumerable.Range(1, 20).ToImmutableDictionary(i => (21, i), _ => 3)
        };
    }

    private static void BattleInput(Action<bool, string> check)
    {
        var original = BattleSample();
        var play = AlliancePlay.FromWorld(original, 21, 20);
        check(play.N == 50 && play.Q == 15 && play.S == 20 && play.Game.Active.Any(), "合成战局重排战后形势");
        check(play.World.Forces.All(f => f.Key.Id != 21) &&
            play.World.Forces.Single(f => f.Key.Id == 20).Cities.Any(c => c.Id == 21) &&
            original.Forces[0].Key.Id == 21 && original.Forces[^1].Cities.Length == 1, "假设末城易主，不改输入");
        check(play.Game.Active.Values.All(t => t.Due == 4), "实际邻接距离优先于演示距离");
        foreach (var (loser, winner) in new[] { (21, 21), (0, 1), (21, 100) })
        {
            bool rejected = false;
            try { AlliancePlay.FromWorld(original, loser, winner); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, $"不接受失效战局 {loser}→{winner}");
        }
    }

    private static AllianceConquest Fall()
    {
        var old = Force(21) with
        {
            Cities = Force(20).Cities,
            Officers = [Officer(21, 99), .. Enumerable.Range(101, 49).Select(i =>
                Officer(i, i <= 102 ? 99 : i <= 115 ? 85 : 60))]
        };
        var fates = old.Officers.ToImmutableDictionary(x => x.Key, x => x.Key.Id switch
        {
            101 or 102 or 103 or 104 or 105 => AllianceFate.Free,
            >= 106 and <= 110 => AllianceFate.Captured,
            >= 111 and <= 115 => AllianceFate.Surrendered,
            _ => AllianceFate.Other
        });
        return new AllianceConquest(Guid.Parse("00000000-0000-0000-0000-000000000021"), old, Key(20), fates)
            { Confirmed = true };
    }

    private static void Settlement(Action<bool, string> check)
    {
        var game = AllianceGame.Start(Guid.Parse("00000000-0000-0000-0000-000000000030"));
        var world = World();
        var battle = Fall();
        var first = AllianceRules.Resolve(game, world, battle);
        check(first.N == 50 && first.Q == 15 && first.W == 10 && first.F == 5 && first.Quota == 3,
            "A03 旧君主不评分，合格者 15 人");
        check(first.Moves.Length == 3 && first.Moves.Count(m => m.Score100 >= 9500) <= 1, "A03 单批仅一位高分");
        check(first.Moves.Select(m => m.Target.Id).SequenceEqual(new[] { 1, 2, 3 }), "B01 最弱优先，每家一名");
        var second = AllianceRules.Resolve(first.Game, world, battle);
        var third = AllianceRules.Resolve(second.Game, world, battle);
        check(!second.Moves.Any() && !third.Moves.Any() && third.Game.Active.Count == 3, "A01 相同灭国三读");
        check(!AllianceRules.Resolve(game, world, battle with { Confirmed = false }).Moves.Any(), "A02 非正式灭国跳过");
        check(!AllianceRules.Resolve(game, world, battle with { Winner = Key(19) }).Moves.Any(),
            "A02 胜方未取得末城，不能抽选");
        check(!AllianceRules.Resolve(game, world, battle with { Loser = battle.Loser with { Cities = [] } }).Moves.Any(),
            "A02 亡国末城缺失");
        var invalidHost = world.Forces[0];
        foreach (var bad in new[] { invalidHost.Cities[0] with { Distance = -2 }, invalidHost.Cities[0] with { Id = 2 } })
        {
            var malformed = world with { Forces = world.Forces.SetItem(0, invalidHost with { Cities = [bad] }) };
            check(!AllianceRules.Resolve(game, malformed, battle).Moves.Any(), "A09 拒绝负距离或重号城市");
        }
        check(!AllianceRules.Resolve(game, world, battle with { Winner = default }).Moves.Any() &&
            !AllianceRules.Resolve(game, world, battle with { Results = battle.Results.Remove(Key(101)) }).Moves.Any(),
            "A09 胜方和处置结果缺失");
        check(!AllianceRules.Resolve(game, world, battle with
            { Loser = battle.Loser with { Officers = battle.Loser.Officers.SetItem(1, Officer(101, 95) with { Stats = [] }) } })
            .Moves.Any(), "A09 旧臣基础五维缺失");
        var trait = Officer(401, 85) with { Traits = [new(8, AllianceColor.Gold), new(8, AllianceColor.Custom),
            new(8, AllianceColor.Red), new(0, AllianceColor.Gold), new(16, AllianceColor.Blue)] };
        check(trait.Score(true) == 8650 && trait.Score(false) == 8500, "A05 个性去重、自建优先及无色回退");
        var released = battle with
        {
            Results = battle.Results.SetItem(Key(101), AllianceFate.Captured)
                .SetItem(Key(102), AllianceFate.Other).SetItem(Key(103), AllianceFate.Released)
        };
        var kept = AllianceRules.Resolve(game, world, released);
        check(kept.Q == 15 && kept.W == 11 && kept.F == 2 && kept.Moves.Length == 2 &&
            kept.Moves.All(m => m.Person.Id is 104 or 105), "A04 扣押、转仕与后来释放不能回补");
        var toWinner = released with { Results = released.Results.SetItem(Key(101), AllianceFate.Surrendered) };
        check(AllianceRules.Resolve(game, world, toWinner).W == 11, "A10 同一人最终投降只计一次");
        var seen = new HashSet<int>();
        for (int seed = 0; seed < 256 && seen.Count < 5; seed++)
            seen.Add(AllianceRules.Resolve(game, world, battle, seed).Moves[0].Person.Id);
        check(seen.SetEquals([101, 102, 103, 104, 105]), "A03 各名将包括前两名均有首抽机会");
        var picky = battle with { Loser = battle.Loser with { Officers = [.. battle.Loser.Officers.Select(
            o => o.Key == first.Moves[0].Person ? o with { Dislikes = [1] } : o)] } };
        var reversed = AllianceRules.Resolve(game, world, picky);
        check(reversed.Moves[0].Target == Key(2) && reversed.Moves[1].Target == Key(1),
            "B02 厌恶君主跳过，下一人仍可投该国");
        var weakest = world.Forces[0];
        var besieged = weakest.Cities[0] with { Besieged = true, Troops = 2999 };
        int Destination(int defenders, int field)
        {
            var host = weakest with { Cities = [besieged with { Troops = defenders }], FieldTroops = field };
            var all = world with { Forces = world.Forces.SetItem(0, host) };
            return AllianceRules.Resolve(game, all, battle).Moves[0].Target.Id;
        }
        check(Destination(2999, 2001) == 2 && Destination(3000, 2000) == 1 &&
            Destination(3000, 1999) == 2, "B03 围城 3000、总兵 5000 边界");
        var unavailable = world with { Forces = [.. world.Forces.Select(f =>
            f.Key.Id <= 6 ? f with { Cities = [f.Cities[0] with { CanHost = false }] } : f)] };
        check(!AllianceRules.Resolve(game, unavailable, battle).Moves.Any(), "B01 前六弱都不能接，不向第七家扩展");
        var onlyOne = unavailable with { Forces = unavailable.Forces.SetItem(0, weakest) };
        var one = AllianceRules.Resolve(game, onlyOne, battle);
        var another = battle with { Event = Guid.Parse("00000000-0000-0000-0000-000000000022") };
        check(one.Moves.Length == 1 && !AllianceRules.Resolve(one.Game, onlyOne, another).Moves.Any(),
            "B04 同旬另一事件不能复用唯一合格接收方");
        var same = AllianceRules.Rank(world with { Forces = [.. world.Forces.Reverse().Select(f => Force(f.Key.Id))] });
        check(same.Select(f => f.Key.Id).SequenceEqual(Enumerable.Range(1, 20)), "B02 实力平局按编号");
    }

    private static void WorldState(Action<bool, string> check)
    {
        var world = World();
        var strong = world.Forces[^1];
        var leading = strong with { Cities = [.. Enumerable.Range(20, 30)
            .Select(i => new AllianceCity(i, $"城{i}", 5000, 50000, 2))] };
        var dominant = new AllianceWorld(world.Forces.SetItem(19, leading), 50);
        var month1 = AllianceSeason.Empty.Observe(dominant, 2, true);
        var month2 = month1.Observe(dominant, 2, true).Observe(dominant, 5, true);
        check(month1.Paused && !month2.Stopped && month2.Graduated.Contains(strong.Key), "D04 六成暂停，月末不可重复计");
        check(month2.Observe(dominant, 8, true).Observe(world, 11, true).Stopped, "D04 连续三月永久停发");
        var resumed = month2.Observe(world, 8, true);
        check(!resumed.Paused && !resumed.Stopped && resumed.Graduated.Contains(strong.Key), "B07/D04 失地恢复发放，毕业保留");
        var season = AllianceSeason.Empty;
        for (int i = 2; i <= 14; i += 3) season = season.Observe(world, i, true);
        check(!season.Graduated.Contains(strong.Key) && season.Observe(world, 17, true).Graduated.Contains(strong.Key),
            "B08 五个月不足，连续六个月毕业");
        var rivals = world with
        {
            Forces = [.. world.Forces.Select(f => f.Key == strong.Key ? f :
                f with { Officers = f.Officers.Add(Officer(f.Key.Id + 50, 100)) })]
        };
        check(!AllianceRules.Rank(rivals).TakeLast(6).Any(f => f.Key == strong.Key) &&
            season.Observe(rivals, 17, true).Graduated.Contains(strong.Key),
            "B08 综合实力中断，独立兵力连续六个月仍毕业");
        var four = world with { Forces = [.. world.Forces.Take(4)] };
        check(AllianceSeason.Empty.Observe(four, 1, false).Stopped, "D05 剩四家立即停发");
        check(!AllianceSeason.Empty.Observe(world, 719, false).Stopped &&
            AllianceSeason.Empty.Observe(world, 720, false).Stopped, "D05 第 720 旬永久停发");
    }

    private static void Limits(Action<bool, string> check)
    {
        check(AllianceRules.Score100([92, 97, 68, 55, 78], 1, 0, 2, 1) == 9470, "A05 未取整 94.7 分");
        check(AllianceRules.Score100([85, 85, 85, 85, 85]) == 8500, "A05 两项同值均可计分");
        check(AllianceRules.Score100([95, 95, 95, 95, 95], 5) == 10500, "A05 个性加分上限 10");
        check(AllianceRules.Score100([90, 90, 90, 90, 90], 0, 0, 0, 8) == 8500, "A05 个性扣分下限 5");
        check(AllianceRules.Score100([85, 85, 85, 85, 85], 0, 1, 1) == 8650, "A05 自建与蓝色");
        check(AllianceRules.Base(11, 4) == 0 && AllianceRules.Base(12, 4) == 1 &&
            AllianceRules.Base(100, 3) == 0, "A06 保底门槛");
        check(AllianceRules.Base(85, 20) == 4 && AllianceRules.Base(125, 40) == 5, "A07 基础上限");
        foreach (var (got, cap) in new[] { (3, 0), (4, 1), (7, 1), (8, 2), (11, 2), (12, 5) })
            check(AllianceRules.Victory(20, got) == cap, $"A07 胜方所得 {got}/20");
        check(AllianceRules.Quota(4, 5, 18, 28, 100, 199) == 4 &&
            AllianceRules.Quota(4, 5, 18, 28, 100, 200) == 3, "A08 取整使用严格小于 200");
        check(AllianceRules.Victory(0, 0) == 0 && AllianceRules.Quota(4, 5, 18, 0, 0, 0) == 0,
            "A09 分母缺失不发放");
        foreach (var (s, quota) in new[] { (20, 5), (19, 4), (15, 4), (14, 2), (10, 2), (9, 1), (7, 1),
                     (6, 1), (5, 1), (4, 0) })
            check(AllianceRules.Quota(5, 5, s, 20, 100, 0) == quota, $"D01 {s} 家先限人数再折算");
        foreach (var (p, quota) in new[] { (29, 5), (30, 4), (40, 3), (50, 2), (60, 0) })
            check(AllianceRules.Quota(5, 5, 20, p, 100, 0) == quota, $"D02 领头者占 {p}%");
        check(AllianceRules.Quota(5, 5, 8, 53, 100, 599) == 1 &&
            AllianceRules.Quota(5, 5, 8, 53, 100, 600) == 0, "D03 只取较低系数 0.6");
    }

    private static void Story(Action<bool, string> check)
    {
        var play = AlliancePlay.Start();
        check(play.N == 85 && play.Q == 20 && play.W == 13 && play.F == 7, "A08 邺城原生处置后名册");
        check(play.S == 18 && play.P == 28 && play.B == 4 && play.V == 5 && play.Quota == 3 &&
            play.Game.Active.Count == 3, "A08 默认演算三人奔赴弱势力");
        check(play.Game.Active.Values.Select(trip => trip.Target).Distinct().Count() == 3 &&
            play.Game.Active.Values.Sum(trip => trip.Troops) == 2100, "B01 分赴三家，共 2100 兵");
        check(play.Decision.Roll == 620 && play.Weak.Length == 6, "A08/B01 取整抽值与弱势范围");
        check(play.Messages.Length > 0 && play.Messages.Any(m => m.Contains("颜良")), "启程战报可读");
        var now = play;
        for (int i = 1; i <= 5; ++i)
        {
            now = now.Next();
            check(now.Game.Turn == play.Game.Turn + i, $"C01 第 {i} 旬");
            check(now.Game.Active.Count == (i < 3 ? 3 : 5 - i), $"C10 第 {i} 旬在途人数");
            check(now.Game.Active.Values.Sum(t => t.Troops) +
                now.Game.Receipts.Values.Sum(r => r.Accepted + r.Disbanded) == 2100, $"C10 第 {i} 旬兵数守恒");
        }
        check(play.Game.Active.Count == 3 && now.Game.Receipts.Count == 3 &&
            now.Game.Receipts.Values.Sum(r => r.Accepted) == 1100 &&
            now.Game.Receipts.Values.Sum(r => r.Disbanded) == 1000, "C10 不回写首帧，实收 1100、解散 1000");
        check(now.Game.Receipts.Values.Count(r => r.Result == AllianceFinish.Arrived) == 2 &&
            now.Game.Receipts.Values.Count(r => r.Result == AllianceFinish.Scattered) == 1, "C10 两人入仕一人星散");
        check(now.World.Forces.SelectMany(f => f.Cities).Sum(c => c.Troops) -
            play.World.Forces.SelectMany(f => f.Cities).Sum(c => c.Troops) == 1100, "C10 实际模拟驻兵净增长");
        check(now.Messages.Any(m => m.Contains("颜良") && m.Contains("600") && m.Contains("95")) &&
            now.Messages.Any(m => m.Contains("高览") && m.Contains("在野")), "C10 归附与解散中文战报");
        check(now.Next() == now, "C11 抵达后重复推进不重发");
        var same = AlliancePlay.Start();
        check(same.Messages.SequenceEqual(play.Messages) && same.Game.Active.Keys.ToHashSet().SetEquals(play.Game.Active.Keys),
            "D10 同一场景及种子重现");
        var rerouted = AlliancePlay.Start(1).Next().Next();
        check(rerouted.Game.Active.Values.Any(t => t.Rerouted) && rerouted.Messages.Any(m => m.Contains("改道")),
            "C04 失城改道一次并告知");
        var reroutedPerson = rerouted.Game.Active.Single(p => p.Value.Rerouted).Key;
        var trapped = rerouted.Next(reroutedPerson);
        check(trapped.Game.Receipts[reroutedPerson].Result == AllianceFinish.Scattered &&
            !trapped.Game.IsExiled(reroutedPerson), "C05 手动让新目标失守应立即终止旅程");
        var stopped = AlliancePlay.Start(2);
        check(!stopped.Game.Active.Any() && stopped.Quota == 0, "D05 末世不启程");
        var empty = AlliancePlay.Start(3);
        check(empty.V == 0 && !empty.Game.Active.Any(), "A09 胜方所得不足");
    }
}
