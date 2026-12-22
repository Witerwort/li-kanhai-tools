namespace LiKanhaiTools.Native.Records;

internal sealed partial class RecordQueryPageService
{
    private readonly record struct BattleEvent(string Kind, long? Actor, long? Target, long? City);

    private static IEnumerable<BattleEvent> BattleEvents(NativeSqliteConnection db, long campaign)
    {
        using (var query = db.Prepare("""
            SELECT kind,actor_id,target_id,city_id FROM battle_events
            WHERE campaign_id=?1 AND kind IN ('duel','capture','city_fall','death')
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                string kind = query.Text(0)!;
                long? actor = query.NullableInt64(1), target = query.NullableInt64(2), city = query.NullableInt64(3);
                yield return new(kind, actor, target, city);
            }
        }
    }

    private static IEnumerable<(long? Attacker, long? Leader, long Damage)> UnitDamage(
        NativeSqliteConnection db, long campaign)
    {
        if (db.HasColumn("siege_damage_observations", "attacker_id") &&
            db.HasColumn("siege_damage_observations", "leader_id"))
        {
            using var query = db.Prepare("""
                SELECT attacker_id,leader_id,damage FROM siege_damage_observations
                WHERE campaign_id=?1 AND kind='unit'
                """);
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                long? attacker = query.NullableInt64(0), leader = query.NullableInt64(1);
                long damage = query.Int64(2);
                yield return (attacker, leader, damage);
            }
        }
    }

    // A death changes counters, but never admits an officer to either result set.
    private sealed class Casualties
    {
        public Dictionary<long, long> Kills { get; } = [];
        public Dictionary<long, long> Deaths { get; } = [];

        public void Count(long? actor, long? target)
        {
            if (actor is > 0) Kills[actor.Value] = Kills.GetValueOrDefault(actor.Value) + 1;
            if (target is > 0) Deaths[target.Value] = Deaths.GetValueOrDefault(target.Value) + 1;
        }
    }

    /// <summary>
    /// The legacy 武将战绩 page: per-officer damage, duel opponents with w-l, capture targets,
    /// captors, siege/gate/kill/death counts. Row membership follows query_page.py's union:
    /// kill-only officers are not added, city and gate falls both admit the actor.
    /// </summary>
    public IReadOnlyList<BattlePerformanceRow> GetBattlePerformance(string? campaignName = null, bool includeHistory = true)
    {
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var names = PersonNames(db, campaign);
        var members = ReadBattleMembers(db, campaign);
        var totals = new BattleTotals(members);
        // 当前架构一次有序扫描同时计算基础战果和扩展统计，旧库仍按其已有字段读取。
        if (!db.HasColumn("battle_events", "evidence") || !db.HasColumn("battle_events", "session_id"))
        {
            foreach (var battle in BattleEvents(db, campaign)) totals.Count(battle);
            foreach (var hit in UnitDamage(db, campaign)) totals.CountDamage(hit.Attacker, hit.Leader, hit.Damage);
            return totals.Rows(names).ToList();
        }
        var careers = BattleCareer.Read(db, campaign, members, includeHistory: includeHistory, personNames: names,
            countBattle: (kind, actor, target, city) => totals.Count(new(kind, actor, target, city)));
        foreach (var (id, stats) in careers)
        {
            totals.CountDamage(id, null, stats.DamageDone);
            totals.CountDamage(null, id, stats.DamageTaken);
        }
        members.UnionWith(careers.Keys);
        return totals.Rows(names).Select(x => x with { Career = careers.GetValueOrDefault(x.OfficerId) ?? new() }).ToList();
    }

    private static HashSet<long> ReadBattleMembers(NativeSqliteConnection db, long campaign)
    {
        var members = new HashSet<long>();

        if (db.HasTable("person_forces"))
        {
            using var query = db.Prepare("SELECT person_id FROM person_forces WHERE campaign_id=?1");
            query.BindInt64(1, campaign);
            while (query.Step()) members.Add(query.Int64(0));
        }
        if (db.HasTable("person_status"))
        {
            using var query = db.Prepare("SELECT person_id FROM person_status WHERE campaign_id=?1");
            query.BindInt64(1, campaign);
            while (query.Step()) members.Add(query.Int64(0));
        }
        using (var query = db.Prepare("""
            SELECT person_id FROM events
            WHERE campaign_id=?1 AND kind='person_force_changed'
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step()) if (query.NullableInt64(0) is long id && id > 0) members.Add(id);
        }
        return members;
    }

    private sealed class BattleTotals(HashSet<long> members)
    {
        private readonly Dictionary<long, Dictionary<long, long[]>> opponents = [];
        private readonly Dictionary<long, List<long>> captures = [];
        private readonly Dictionary<long, List<long>> capturedBy = [];
        private readonly Dictionary<long, long> siege = [];
        private readonly Dictionary<long, long> gates = [];
        private readonly Casualties casualties = new();
        private readonly Dictionary<long, long> damageDone = [];
        private readonly Dictionary<long, long> damageTaken = [];

        public void Count(BattleEvent battle)
        {
            var (kind, actor, target, city) = battle;
            switch (kind)
            {
                case "duel" when actor is > 0 && target is > 0:
                    members.Add(actor.Value);
                    members.Add(target.Value);
                    AddDuel(opponents, actor.Value, target.Value, win: true);
                    AddDuel(opponents, target.Value, actor.Value, win: false);
                    break;
                case "capture" when target is > 0:
                    members.Add(target.Value);
                    if (actor is > 0)
                    {
                        members.Add(actor.Value);
                        AddCapture(captures, actor.Value, target.Value);
                    }
                    AddCapture(capturedBy, target.Value, actor ?? 0);
                    break;
                case "city_fall" when actor is > 0:
                    members.Add(actor.Value);
                    if (city is >= 52) gates[actor.Value] = gates.GetValueOrDefault(actor.Value) + 1;
                    else siege[actor.Value] = siege.GetValueOrDefault(actor.Value) + 1;
                    break;
                case "death":
                    casualties.Count(actor, target);
                    break;
            }
        }

        public void CountDamage(long? attacker, long? leader, long damage)
        {
            if (attacker is > 0)
            {
                members.Add(attacker.Value);
                damageDone[attacker.Value] = damageDone.GetValueOrDefault(attacker.Value) + damage;
            }
            if (leader is > 0)
            {
                members.Add(leader.Value);
                damageTaken[leader.Value] = damageTaken.GetValueOrDefault(leader.Value) + damage;
            }
        }

        public IReadOnlyList<BattlePerformanceRow> Rows(Dictionary<long, string> names)
        {
            var rows = new List<BattlePerformanceRow>();
            foreach (long id in members.Where(id => id is < 5000 or > 6000).OrderBy(id => id))
            {
                var duels = (opponents.GetValueOrDefault(id) ?? [])
                    .Select(item => new DuelOpponent(item.Key, names.GetValueOrDefault(item.Key, item.Key.ToString()),
                        item.Value[0], item.Value[1]))
                    .OrderByDescending(item => item.Wins + item.Losses).ThenBy(item => item.PersonId)
                    .ToList();
                var made = Counters(captures.GetValueOrDefault(id), names);
                var lost = Counters(capturedBy.GetValueOrDefault(id), names);
                rows.Add(new BattlePerformanceRow(id, names.GetValueOrDefault(id, id.ToString()),
                    damageDone.GetValueOrDefault(id), damageTaken.GetValueOrDefault(id), duels, made, lost,
                    siege.GetValueOrDefault(id), gates.GetValueOrDefault(id),
                    casualties.Kills.GetValueOrDefault(id), casualties.Deaths.GetValueOrDefault(id)));
            }
            return rows;
        }
    }

    private static void AddDuel(Dictionary<long, Dictionary<long, long[]>> map, long actor, long target, bool win)
    {
        if (!map.TryGetValue(actor, out var byOpponent)) map[actor] = byOpponent = [];
        if (!byOpponent.TryGetValue(target, out var record)) byOpponent[target] = record = new long[2];
        record[win ? 0 : 1]++;
    }

    private static void AddCapture(Dictionary<long, List<long>> map, long actor, long target)
    {
        if (!map.TryGetValue(actor, out var list)) map[actor] = list = [];
        list.Add(target);
    }

    private static List<CaptureCounter> Counters(List<long>? ids, IReadOnlyDictionary<long, string> names)
    {
        if (ids is null || ids.Count == 0) return [];
        return ids.GroupBy(id => id)
            .Select(group => new CaptureCounter(group.Key, group.Key == 0 ? "未确认" : names.GetValueOrDefault(group.Key, group.Key.ToString()),
                group.Count()))
            .OrderByDescending(item => item.Times).ThenBy(item => item.PersonId)
            .ToList();
    }
}
