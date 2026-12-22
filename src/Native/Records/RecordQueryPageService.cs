namespace LiKanhaiTools.Native.Records;

internal sealed record ForceQueryRow(long ForceId, string Name, string? RulerName, string? Title,
    long CurrentCities, long MaxCities, bool Destroyed, IReadOnlyList<string> RulerChanges);

internal sealed record CityQueryRow(long CityId, string Name, long? CurrentForceId,
    string? CurrentForceName, IReadOnlyList<ForceChange> OwnerChanges);

internal sealed record CityHarmQueryRow(long CityId, string Name, long SoldierDamage,
    long DurabilityDamage, long UnitDamageDealt, long DamageObservationCount);

internal sealed record OfficerQueryRow(long OfficerId, string Name, long? CurrentForceId,
    string CurrentForceName, string Status, string? Title, IReadOnlyList<ForceChange> ForceChanges,
    long UnitDamageDone, long UnitDamageTaken, long DuelWins, long DuelLosses, long Captures,
    long CapturedTimes, long NamedCityFalls, long NamedGateFalls, long Kills, long Deaths);

internal sealed record DuelOpponent(long PersonId, string Name, long Wins, long Losses);

internal sealed record CaptureCounter(long PersonId, string Name, long Times);

/// <summary>One 武将战绩 row. The opponent/capture details keep the legacy page's text column semantics.</summary>
internal sealed record BattlePerformanceRow(long OfficerId, string Name, long DamageDone, long DamageTaken,
    IReadOnlyList<DuelOpponent> Opponents, IReadOnlyList<CaptureCounter> Captures,
    IReadOnlyList<CaptureCounter> CapturedBy, long SiegeCount, long GateCount, long Kills, long Deaths)
{
    public BattleCareer Career { get; init; } = new();
    public long? Defeats => Career.Defeats;
    public long? Defeated => Career.Defeated;
    public long? Assists => Career.Assists;
    public long? Sorties => Career.Sorties;
    public long? RulerCaptures => Career.RulerCaptures;
    public long? ForceKills => Career.ForceKills;
    public long NetDamage => DamageDone - DamageTaken;
    public double? DamageRatio => Career.DamageRatio;
    public long BestDuelStreak => Career.BestDuelStreak;
    public double? DuelWinRate => Career.DuelWinRate;
}

/// <summary>
/// Read-only data for the legacy query page. No automatic backfill or migration is performed.
/// </summary>
internal sealed partial class RecordQueryPageService(string databasePath)
{
    private readonly RecordReadService _store = new(databasePath);
    private static readonly IReadOnlyDictionary<long, string> GateNames = new Dictionary<long, string>
    {
        [52] = "壶关", [53] = "虎牢关", [54] = "潼关", [55] = "韶关", [56] = "武关",
        [57] = "阳平关", [58] = "白水关", [59] = "剑阁", [60] = "山海关", [61] = "绵竹关",
    };

    public IReadOnlyList<ForceQueryRow> GetForces(string? campaignName = null)
    {
        using var db = _store.Open();
        Require(db, "forces");
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        string destroyed = db.HasColumn("forces", "destroyed") ? "destroyed" : "0";
        string ruler = db.HasColumn("forces", "ruler_name") ? "ruler_name" : "NULL";
        string title = db.HasColumn("forces", "title") ? "title" : "NULL";
        string current = db.HasColumn("forces", "current_cities") ? "current_cities" : "0";
        string maximum = db.HasColumn("forces", "max_cities") ? "max_cities" : "0";
        var rulerChanges = ReadRulerChanges(db, campaign);
        var (completeCitySnapshot, ownedCities) = ReadCityOwnership(db, campaign);
        using var query = db.Prepare($"SELECT force_id,name,{ruler},{title},{current},{maximum},{destroyed} " +
                                     "FROM forces WHERE campaign_id=?1 ORDER BY force_id");
        query.BindInt64(1, campaign);
        var rows = new List<ForceQueryRow>();
        while (query.Step())
        {
            long id = query.Int64(0);
            bool isDestroyed = query.Int64(6) != 0;
            long currentCities = completeCitySnapshot
                ? isDestroyed ? 0 : ownedCities.GetValueOrDefault(id)
                : query.Int64(4);
            rows.Add(new ForceQueryRow(id, query.Text(1)!, query.Text(2), query.Text(3), currentCities,
                Math.Max(query.Int64(5), currentCities), isDestroyed,
                rulerChanges.GetValueOrDefault(id) ?? []));
        }
        return rows;
    }

    private static Dictionary<long, List<string>> ReadRulerChanges(NativeSqliteConnection db, long campaign)
    {
        var rulerChanges = new Dictionary<long, List<string>>();
        if (db.HasTable("force_ruler_changes"))
        {
            using var history = db.Prepare("""
                SELECT force_id,old_ruler_name,new_ruler_name FROM force_ruler_changes
                WHERE campaign_id=?1 ORDER BY id
                """);
            history.BindInt64(1, campaign);
            while (history.Step())
            {
                long id = history.Int64(0);
                if (!rulerChanges.TryGetValue(id, out var chain)) rulerChanges[id] = chain = [];
                chain.Add($"{history.Text(1) ?? "—"}→{history.Text(2) ?? "—"}");
            }
        }
        return rulerChanges;
    }

    private static (bool Complete, Dictionary<long, long> Counts) ReadCityOwnership(
        NativeSqliteConnection db, long campaign)
    {
        // Native capture already persists the 46 ordinary city owners. Older native builds
        // left forces.current_cities at zero, so derive a read-only fallback from that snapshot.
        var ownedCities = new Dictionary<long, long>();
        bool completeCitySnapshot = false;
        if (db.HasTable("city_current_force"))
        {
            using (var count = db.Prepare("SELECT COUNT(*) FROM city_current_force WHERE campaign_id=?1 AND city_id BETWEEN 1 AND 46"))
            {
                count.BindInt64(1, campaign);
                completeCitySnapshot = count.Step() && count.Int64(0) == 46;
            }
            if (completeCitySnapshot)
            {
                using var owners = db.Prepare("SELECT force_id,COUNT(*) FROM city_current_force WHERE campaign_id=?1 AND city_id BETWEEN 1 AND 46 AND force_id>0 GROUP BY force_id");
                owners.BindInt64(1, campaign);
                while (owners.Step()) ownedCities[owners.Int64(0)] = owners.Int64(1);
            }
        }
        return (completeCitySnapshot, ownedCities);
    }

    public IReadOnlyList<CityQueryRow> GetCities(string? campaignName = null)
    {
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var forces = ForceNames(db, campaign);
        var currentForces = ReadCityForces(db, campaign);
        var changes = new Dictionary<long, List<ForceChange>>();
        using (var history = db.Prepare("""
            SELECT city_id,old_force_id,new_force_id FROM events
            WHERE campaign_id=?1 AND kind='city_owner_changed' ORDER BY id
            """))
        {
            history.BindInt64(1, campaign);
            while (history.Step())
            {
                long? city = history.NullableInt64(0);
                if (city is null or 0) continue;
                if (!changes.TryGetValue(city.Value, out var chain)) changes[city.Value] = chain = [];
                chain.Add(new ForceChange(history.NullableInt64(1), history.NullableInt64(2)));
            }
        }
        using var query = db.Prepare("SELECT entity_id,name FROM entities WHERE campaign_id=?1 AND kind='city' ORDER BY entity_id");
        query.BindInt64(1, campaign);
        var rows = new List<CityQueryRow>();
        while (query.Step())
        {
            long id = query.Int64(0);
            long? forceId = currentForces.TryGetValue(id, out long value) && value != 0 ? value : null;
            rows.Add(new CityQueryRow(id, query.Text(1)!, forceId,
                forceId is null ? null : forces.GetValueOrDefault(forceId.Value, $"势力{forceId.Value}"),
                changes.GetValueOrDefault(id) ?? []));
        }
        return rows;
    }

    private static Dictionary<long, long> ReadCityForces(NativeSqliteConnection db, long campaign)
    {
        var currentForces = new Dictionary<long, long>();
        if (db.HasTable("city_current_force"))
        {
            using var current = db.Prepare("SELECT city_id,force_id FROM city_current_force WHERE campaign_id=?1");
            current.BindInt64(1, campaign);
            while (current.Step()) currentForces[current.Int64(0)] = current.Int64(1);
        }
        return currentForces;
    }

    public IReadOnlyList<CityHarmQueryRow> GetCityHarm(string? campaignName = null)
    {
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var cityNames = CityNames(db, campaign);
        var rows = new Dictionary<long, HarmAccumulator>();
        using (var received = db.Prepare("""
            SELECT city_id,kind,SUM(damage),COUNT(*) FROM siege_damage_observations
            WHERE campaign_id=?1 AND kind IN ('soldier','durability') GROUP BY city_id,kind
            """))
        {
            received.BindInt64(1, campaign);
            while (received.Step())
            {
                long id = received.Int64(0);
                var item = rows.TryGetValue(id, out var prior) ? prior : new HarmAccumulator();
                if (received.Text(1) == "soldier") item.Soldier = received.Int64(2);
                else item.Durability = received.Int64(2);
                item.Observations += received.Int64(3);
                rows[id] = item;
            }
        }
        if (db.HasColumn("siege_damage_observations", "attacker_city_id"))
        {
            using var dealt = db.Prepare("""
                SELECT attacker_city_id,SUM(damage) FROM siege_damage_observations
                WHERE campaign_id=?1 AND kind='unit' AND attacker_city_id IS NOT NULL GROUP BY attacker_city_id
                """);
            dealt.BindInt64(1, campaign);
            while (dealt.Step())
            {
                long id = dealt.Int64(0);
                var item = rows.TryGetValue(id, out var prior) ? prior : new HarmAccumulator();
                item.Dealt = dealt.Int64(1);
                rows[id] = item;
            }
        }
        return rows.OrderBy(x => x.Key).Select(x => new CityHarmQueryRow(x.Key,
            cityNames.GetValueOrDefault(x.Key, GateNames.GetValueOrDefault(x.Key, x.Key.ToString())),
            x.Value.Soldier, x.Value.Durability, x.Value.Dealt, x.Value.Observations)).ToList();
    }

    public IReadOnlyList<OfficerQueryRow> GetOfficers(string? campaignName = null)
    {
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var names = PersonNames(db, campaign);
        var forces = ForceNames(db, campaign);
        var destroyed = DestroyedForces(db, campaign);
        var people = new Dictionary<long, OfficerAccumulator>();
        OfficerAccumulator Person(long id)
        {
            if (!people.TryGetValue(id, out var person)) people[id] = person = new OfficerAccumulator();
            return person;
        }

        ReadOfficerState(db, campaign, Person);
        var casualties = new Casualties();
        foreach (var battle in BattleEvents(db, campaign))
            CountOfficerEvent(battle, Person, casualties);
        foreach (var (attacker, leader, damage) in UnitDamage(db, campaign))
        {
            if (attacker is > 0) Person(attacker.Value).UnitDamageDone += damage;
            if (leader is > 0) Person(leader.Value).UnitDamageTaken += damage;
        }

        return people.Where(x => x.Key is < 5000 or > 6000).OrderBy(x => x.Key)
            .Select(x => OfficerRow(x.Key, x.Value, casualties, names, forces, destroyed)).ToList();
    }

    private static void ReadOfficerState(NativeSqliteConnection db, long campaign,
        Func<long, OfficerAccumulator> personById)
    {
        if (db.HasTable("person_forces"))
        {
            using var query = db.Prepare("SELECT person_id,force_id FROM person_forces WHERE campaign_id=?1");
            query.BindInt64(1, campaign);
            while (query.Step()) personById(query.Int64(0)).CurrentForce = query.NullableInt64(1);
        }
        if (db.HasTable("person_status"))
        {
            string title = db.HasColumn("person_status", "title_name") ? "title_name" : "NULL";
            using var query = db.Prepare($"SELECT person_id,status,{title} FROM person_status WHERE campaign_id=?1");
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                var person = personById(query.Int64(0));
                person.StatusCode = query.NullableInt64(1);
                string? titleName = query.Text(2);
                person.Title = titleName == "无效" ? null : titleName;
                person.Scanned = true;
            }
        }
        using (var query = db.Prepare("""
            SELECT person_id,old_force_id,new_force_id FROM events
            WHERE campaign_id=?1 AND kind='person_force_changed' ORDER BY id
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                long? id = query.NullableInt64(0);
                if (id is null or 0) continue;
                personById(id.Value).ForceChanges.Add(new ForceChange(query.NullableInt64(1), query.NullableInt64(2)));
            }
        }
    }

    private static void CountOfficerEvent(BattleEvent battle, Func<long, OfficerAccumulator> personById,
        Casualties casualties)
    {
        var (kind, actor, target, city) = battle;
        switch (kind)
        {
            case "duel" when actor is > 0 && target is > 0:
                personById(actor.Value).DuelWins++;
                personById(target.Value).DuelLosses++;
                break;
            case "capture" when target is > 0:
                if (actor is > 0) personById(actor.Value).Captures++;
                personById(target.Value).CapturedTimes++;
                break;
            case "city_fall" when actor is > 0:
                if (city is >= 52) personById(actor.Value).NamedGateFalls++;
                else personById(actor.Value).NamedCityFalls++;
                break;
            case "death":
                casualties.Count(actor, target);
                break;
        }
    }

    private static OfficerQueryRow OfficerRow(long id, OfficerAccumulator person, Casualties casualties,
        Dictionary<long, string> names, Dictionary<long, string> forces, HashSet<long> destroyed)
    {
        person.Deaths = casualties.Deaths.GetValueOrDefault(id);
        person.Kills = casualties.Kills.GetValueOrDefault(id);
        long? currentForce = person.CurrentForce is > 0 ? person.CurrentForce :
            person.ForceChanges.LastOrDefault()?.NewForceId;
        bool scanned = person.Scanned || person.CurrentForce is not null || person.ForceChanges.Count > 0;
        long? effectiveForce = currentForce is > 0 ? currentForce : null;
        string forceName = OfficerForce(effectiveForce, scanned, forces, destroyed);
        long? statusCode = person.StatusCode ?? (person.Deaths > 0 ? 9 : null);
        string status = OfficerStatus(scanned, statusCode, effectiveForce);
        if (statusCode == 9 && effectiveForce is not null) forceName += "（已亡）";
        return new OfficerQueryRow(id, names.GetValueOrDefault(id, id.ToString()), effectiveForce,
            forceName, status, person.Title, person.ForceChanges,
            person.UnitDamageDone, person.UnitDamageTaken, person.DuelWins, person.DuelLosses,
            person.Captures, person.CapturedTimes, person.NamedCityFalls, person.NamedGateFalls,
            person.Kills, person.Deaths);
    }

    private static string OfficerForce(long? effectiveForce, bool scanned,
        Dictionary<long, string> forces, HashSet<long> destroyed) =>
        effectiveForce is null ? (scanned ? "在野" : "未采集") :
            forces.GetValueOrDefault(effectiveForce.Value, $"势力{effectiveForce.Value}") +
            (destroyed.Contains(effectiveForce.Value) ? "（已灭亡）" : "");

    private static string OfficerStatus(bool scanned, long? statusCode, long? effectiveForce) =>
        !scanned ? "未采集" : statusCode switch
        {
            9 => "已死亡",
            6 => "被俘",
            _ when effectiveForce is not null => "在仕",
            > 0 => "在野",
            _ => "-",
        };

    private static Dictionary<long, string> PersonNames(NativeSqliteConnection db, long campaign) =>
        Names(db, campaign, "person");
    private static Dictionary<long, string> CityNames(NativeSqliteConnection db, long campaign) =>
        Names(db, campaign, "city");

    private static Dictionary<long, string> Names(NativeSqliteConnection db, long campaign, string kind)
    {
        using var query = db.Prepare("SELECT entity_id,name FROM entities WHERE campaign_id=?1 AND kind=?2");
        query.BindInt64(1, campaign);
        query.BindText(2, kind);
        var names = new Dictionary<long, string>();
        while (query.Step()) names[query.Int64(0)] = query.Text(1)!;
        return names;
    }

    private static Dictionary<long, string> ForceNames(NativeSqliteConnection db, long campaign)
    {
        if (!db.HasTable("forces")) return [];
        using var query = db.Prepare("SELECT force_id,name FROM forces WHERE campaign_id=?1");
        query.BindInt64(1, campaign);
        var names = new Dictionary<long, string>();
        while (query.Step()) names[query.Int64(0)] = query.Text(1)!;
        return names;
    }

    private static HashSet<long> DestroyedForces(NativeSqliteConnection db, long campaign)
    {
        var destroyed = new HashSet<long>();
        if (!db.HasTable("forces") || !db.HasColumn("forces", "destroyed")) return destroyed;
        using var query = db.Prepare("SELECT force_id FROM forces WHERE campaign_id=?1 AND destroyed<>0");
        query.BindInt64(1, campaign);
        while (query.Step()) destroyed.Add(query.Int64(0));
        return destroyed;
    }

    private static void Require(NativeSqliteConnection db, string table)
    {
        if (!db.HasTable(table)) throw new RecordReadException(RecordReadError.UnsupportedSchema,
            $"战绩数据库缺少 {table} 表。");
    }

    private sealed class HarmAccumulator
    {
        internal long Soldier;
        internal long Durability;
        internal long Dealt;
        internal long Observations;
    }

    private sealed class OfficerAccumulator
    {
        internal long? CurrentForce;
        internal long? StatusCode;
        internal string? Title;
        internal bool Scanned;
        internal List<ForceChange> ForceChanges = [];
        internal long UnitDamageDone;
        internal long UnitDamageTaken;
        internal long DuelWins;
        internal long DuelLosses;
        internal long Captures;
        internal long CapturedTimes;
        internal long NamedCityFalls;
        internal long NamedGateFalls;
        internal long Kills;
        internal long Deaths;
    }
}
