using System.Globalization;

namespace LiKanhaiTools.Native.Records;

internal sealed record DuelDetail(string ObservedAtUtc, string? FirstName, string? SecondName,
    string? WinnerName, long? FirstHp, long? SecondHp);

internal sealed record CaptureDetail(long Id, string ObservedAtUtc, string? CaptorName,
    string? CaptiveName, long? UnitSlot, string Evidence);

internal sealed record CityFallDetail(long Id, string ObservedAtUtc, long? CityId, string? CityName,
    string? ActorName, IReadOnlyList<string> AssistingNames, long? OldForceId, long? NewForceId,
    string Evidence, IReadOnlyList<string> CapturedNames, long? ActorId = null);

/// <summary>One 战绩明细 row including the legacy attribution text ("详情").</summary>
internal sealed record BattleDetailRow(long Id, string ObservedAtUtc, string Kind,
    string? CityName, string? ActorName, string? TargetName, string DetailText)
{
    public long[] People { get; init; } = [];
}

internal sealed record SiegeDamageDetail(string ObservedAtUtc, long CityId, string? CityName,
    string Kind, long? TotalDamage, IReadOnlyList<string> AttackerNames,
    string? ObservedAtBucket = null);

internal sealed record OfficerBattleAggregate(string Name, long DuelWins, long DuelLosses,
    long Captures, long CapturedTimes, long NamedCityFalls, long AssistedCityFalls);

internal sealed record BattleTimelineDetail(long Id, string ObservedAtUtc, string Kind,
    long? CityId, string? CityName, long? ActorId, string? ActorName,
    long? TargetId, string? TargetName, long? NewForceId, string Evidence);

/// <summary>
/// Read-only equivalents of the legacy recorder's five detailed tables and recent query timeline.
/// Nullable fields are intentionally kept nullable: an unverified winner/captor is not a zero.
/// </summary>
internal sealed class RecordDetailService(string databasePath)
{
    private readonly RecordReadService _store = new(databasePath);

    public IReadOnlyList<DuelDetail> GetDuels(string? campaignName = null)
    {
        using var db = _store.Open();
        Require(db, "duel_hook_observations", "duel_resolution_observations");
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        string sql = db.HasColumn("duel_resolution_observations", "linked_battle_event_id") ? """
            SELECT r.observed_at,
                   (SELECT name FROM entities WHERE campaign_id=r.campaign_id AND kind='person' AND entity_id=r.first_id),
                   (SELECT name FROM entities WHERE campaign_id=r.campaign_id AND kind='person' AND entity_id=r.second_id),
                   (SELECT name FROM entities WHERE campaign_id=r.campaign_id AND kind='person' AND entity_id=r.winner_id),
                   r.first_hp, r.second_hp
            FROM battle_events b
            JOIN duel_resolution_observations r ON r.id=(
                SELECT x.id FROM duel_resolution_observations x
                WHERE x.linked_battle_event_id=b.id ORDER BY x.id DESC LIMIT 1)
            WHERE b.campaign_id=?1 AND b.kind='duel' ORDER BY b.id
            """ : """
            SELECT h.observed_at,
                   (SELECT name FROM entities WHERE campaign_id=h.campaign_id AND kind='person' AND entity_id=h.first_id),
                   (SELECT name FROM entities WHERE campaign_id=h.campaign_id AND kind='person' AND entity_id=h.second_id),
                   (SELECT name FROM entities WHERE campaign_id=h.campaign_id AND kind='person' AND entity_id=r.winner_id),
                   r.first_hp,r.second_hp
            FROM duel_hook_observations h
            LEFT JOIN duel_resolution_observations r ON r.id=(
                SELECT x.id FROM duel_resolution_observations x
                WHERE x.campaign_id=h.campaign_id AND x.first_id=h.first_id AND x.second_id=h.second_id
                  AND ABS((julianday(x.observed_at)-julianday(h.observed_at))*86400)<=5
                ORDER BY x.id DESC LIMIT 1)
            WHERE h.campaign_id=?1 ORDER BY h.id
            """;
        using var query = db.Prepare(sql);
        query.BindInt64(1, campaign);
        var rows = new List<DuelDetail>();
        while (query.Step())
            rows.Add(new DuelDetail(query.Text(0)!, query.Text(1), query.Text(2), query.Text(3),
                query.NullableInt64(4), query.NullableInt64(5)));
        return rows;
    }

    public IReadOnlyList<CaptureDetail> GetCaptures(string? campaignName = null)
    {
        using var db = _store.Open();
        Require(db, "battle_units");
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        using var query = db.Prepare("""
            SELECT b.id,b.observed_at,
                   (SELECT name FROM entities WHERE campaign_id=b.campaign_id AND kind='person' AND entity_id=b.actor_id),
                   (SELECT name FROM entities WHERE campaign_id=b.campaign_id AND kind='person' AND entity_id=b.target_id),
                   (SELECT unit_slot FROM battle_units WHERE battle_event_id=b.id LIMIT 1),
                   b.evidence
            FROM battle_events b WHERE b.campaign_id=?1 AND b.kind='capture' ORDER BY b.id DESC
            """);
        query.BindInt64(1, campaign);
        var rows = new List<CaptureDetail>();
        while (query.Step())
            rows.Add(new CaptureDetail(query.Int64(0), query.Text(1)!, query.Text(2), query.Text(3),
                query.NullableInt64(4), query.Text(5) ?? ""));
        return rows;
    }

    public IReadOnlyList<CityFallDetail> GetCityFalls(string? campaignName = null)
    {
        using var db = _store.Open();
        Require(db, "battle_participants");
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        bool hasSiegeCaptures = db.HasTable("siege_captures");
        using var query = db.Prepare("""
            SELECT b.id,b.observed_at,b.city_id,
                   (SELECT name FROM entities WHERE campaign_id=b.campaign_id AND kind='city' AND entity_id=b.city_id),
                   (SELECT name FROM entities WHERE campaign_id=b.campaign_id AND kind='person' AND entity_id=b.actor_id),
                   b.actor_id,
                   (SELECT GROUP_CONCAT(p.name, '、') FROM battle_participants bp
                    JOIN entities p ON p.campaign_id=b.campaign_id AND p.kind='person' AND p.entity_id=bp.person_id
                    WHERE bp.battle_event_id=b.id AND bp.role='assisted_siege'
                      AND (b.actor_id IS NULL OR bp.person_id<>b.actor_id)),
                   b.old_force_id,b.new_force_id,b.evidence,b.source_state_event_id
            FROM battle_events b WHERE b.campaign_id=?1 AND b.kind='city_fall' ORDER BY b.id DESC
            """);
        query.BindInt64(1, campaign);
        var rows = new List<CityFallDetail>();
        while (query.Step())
        {
            long? ownerEventId = query.NullableInt64(10);
            rows.Add(new CityFallDetail(query.Int64(0), query.Text(1)!, query.NullableInt64(2),
                query.Text(3), query.Text(4), SplitNames(query.Text(6)), query.NullableInt64(7),
                query.NullableInt64(8), query.Text(9) ?? "",
                hasSiegeCaptures && ownerEventId is not null ? CapturedNames(db, campaign, ownerEventId.Value) : [],
                query.NullableInt64(5)));
        }
        return rows;
    }

    /// <summary>
    /// The legacy 战绩明细 rows: time, kind, city, both officers and the attribution text
    /// (duel remaining HP, capture sentence, city-fall executor, death cause).
    /// </summary>
    public IReadOnlyList<BattleDetailRow> GetBattleDetails(string? campaignName = null, int limit = 500)
    {
        if (limit is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(limit));
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var people = PersonNames(db, campaign);
        var cities = new Dictionary<long, string>();
        using (var query = db.Prepare("SELECT entity_id,name FROM entities WHERE campaign_id=?1 AND kind='city'"))
        {
            query.BindInt64(1, campaign);
            while (query.Step()) cities[query.Int64(0)] = query.Text(1)!;
        }
        var forces = new Dictionary<long, string>();
        if (db.HasTable("forces"))
        {
            using var query = db.Prepare("SELECT force_id,name FROM forces WHERE campaign_id=?1");
            query.BindInt64(1, campaign);
            while (query.Step()) forces[query.Int64(0)] = query.Text(1)!;
        }
        var assists = BattleCareer.ReadAssists(db, campaign);
        using var battles = db.Prepare("""
            SELECT id,observed_at,kind,city_id,actor_id,target_id,new_force_id,evidence,
                   source_state_event_id
            FROM battle_events WHERE campaign_id=?1 AND kind NOT IN ('sortie','sortie_end')
            ORDER BY id DESC LIMIT ?2
            """);
        battles.BindInt64(1, campaign);
        battles.BindInt64(2, limit);
        var rows = new List<BattleDetailRow>();
        while (battles.Step())
        {
            long id = battles.Int64(0);
            string observed = battles.Text(1)!;
            string kind = battles.Text(2)!;
            long? city = battles.NullableInt64(3);
            long? actor = battles.NullableInt64(4);
            long? target = battles.NullableInt64(5);
            long? newForce = battles.NullableInt64(6);
            string evidence = battles.Text(7) ?? "";
            long? ownerEventId = battles.NullableInt64(8);
            string actorName = actor is null or 0 ? "" : PersonLabel(people, actor.Value);
            string targetName = target is null or 0 ? "" : PersonLabel(people, target.Value);
            rows.Add(new BattleDetailRow(id, observed, kind,
                city is null or 0 ? "" : cities.GetValueOrDefault(city.Value, ""),
                actorName, targetName,
                kind switch
                {
                    "unit_defeat" => $"{(actor is > 0 ? actorName : "来源不明")} 击破 {targetName}队" +
                        (assists.TryGetValue(id, out var helpers)
                            ? " 助攻 " + string.Join("、", helpers.Select(h => PersonLabel(people, h))) : ""),
                    "force_fall" => $"{actorName} 攻下最后一城，敌方灭亡",
                    _ => DetailText(db, campaign, id, kind, observed, actor, target, newForce,
                        ownerEventId, evidence, people, forces),
                })
            {
                People = new[] { actor ?? 0, target ?? 0 }.Where(x => x > 0)
                    .Concat(assists.GetValueOrDefault(id) ?? []).Distinct().ToArray(),
            });
        }
        return rows;
    }

    private static string DetailText(NativeSqliteConnection db, long campaign, long battleId, string kind, string observed,
        long? actor, long? target, long? newForce, long? ownerEventId, string evidence,
        IReadOnlyDictionary<long, string> people, IReadOnlyDictionary<long, string> forces)
    {
        string actorName = actor is null or 0 ? "-" : PersonLabel(people, actor.Value);
        string targetName = target is null or 0 ? "-" : PersonLabel(people, target.Value);
        switch (kind)
        {
            case "city_fall":
                return SiegeDetail(db, campaign, ownerEventId, actorName);
            case "capture":
                return $"{(actor is > 0 ? actorName : "未确认")} 抓获 {targetName}" +
                    (evidence.Contains(";ruler", StringComparison.Ordinal) ? "（君主）" : "") +
                    (evidence.Contains(";executed", StringComparison.Ordinal) ? " 随即遭处决" : "");
            case "duel":
                return DuelDetailText(db, campaign, battleId, observed, actor, target, actorName, targetName);
            case "death":
                return DeathDetail(actor, target, newForce, evidence, people, forces);
            default:
                return "";
        }
    }

    private static string SiegeDetail(NativeSqliteConnection db, long campaign, long? ownerEventId, string actorName)
    {
        var captives = ownerEventId is long owner && db.HasTable("siege_captures")
            ? CapturedNames(db, campaign, owner) : [];
        return captives.Count == 0 ? $"执行：{actorName}" :
            $"执行：{actorName}；下城被俘：{string.Join('、', captives)}";
    }

    private static string DuelDetailText(NativeSqliteConnection db, long campaign, long battleId, string observed,
        long? actor, long? target, string actorName, string targetName)
    {
        string hp = "";
        if (actor is not null && target is not null)
        {
            string sql = db.HasColumn("duel_resolution_observations", "linked_battle_event_id") ? """
                SELECT first_id,second_id,first_hp,second_hp FROM duel_resolution_observations
                WHERE campaign_id=?1 AND linked_battle_event_id=?2
                ORDER BY id DESC LIMIT 1
                """ : """
                SELECT first_id,second_id,first_hp,second_hp FROM duel_resolution_observations
                WHERE campaign_id=?1 AND observed_at=?2
                ORDER BY id DESC LIMIT 1
                """;
            using var query = db.Prepare(sql);
            query.BindInt64(1, campaign);
            if (db.HasColumn("duel_resolution_observations", "linked_battle_event_id"))
                query.BindInt64(2, battleId);
            else query.BindText(2, observed);
            if (query.Step())
            {
                long firstId = query.Int64(0);
                long firstHp = query.Int64(2), secondHp = query.Int64(3);
                long loserHp = target.Value == firstId ? firstHp : secondHp;
                long winnerHp = target.Value == firstId ? secondHp : firstHp;
                hp = $"（胜方体力 {winnerHp}，败方体力 {loserHp}）";
            }
        }
        return $"{actorName} 胜 {targetName}{hp}";
    }

    private static string DeathDetail(long? actor, long? target, long? newForce, string evidence,
        IReadOnlyDictionary<long, string> people, IReadOnlyDictionary<long, string> forces)
    {
        string dead = target is null or 0 ? "-" : PersonLabel(people, target.Value);
        string killerForce = newForce is null or 0 ? "" : ForceLabel(forces, newForce.Value);
        if (killerForce.Length == 0 && evidence.Contains("killer=", StringComparison.Ordinal))
            killerForce = evidence.Split("killer=", 2)[1].Trim();
        if (actor is > 0) return $"{dead} 被 {PersonLabel(people, actor.Value)} 阵斩";
        if (evidence.Contains("executed", StringComparison.Ordinal))
            return killerForce.Length > 0 ? $"{dead} 被 {killerForce} 处决" : $"{dead} 被处决";
        if (killerForce.Length > 0) return $"{dead} 被 {killerForce} 处决";
        return evidence.Contains("death_plain", StringComparison.Ordinal) ? $"{dead} 死亡" : $"{dead} 阵亡";
    }

    private static string PersonLabel(IReadOnlyDictionary<long, string> people, long id) =>
        people.TryGetValue(id, out string? name) ? name : id.ToString(CultureInfo.InvariantCulture);

    private static string ForceLabel(IReadOnlyDictionary<long, string> forces, long id) =>
        forces.TryGetValue(id, out string? name) ? name : $"势力{id}";

    public IReadOnlyList<SiegeDamageDetail> GetSiegeDamage(string? campaignName = null, int limit = 300)
    {
        if (limit is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(limit));
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        var names = PersonNames(db, campaign);
        using var query = db.Prepare("""
            SELECT substr(s.observed_at,1,19) AS t,MIN(s.observed_at),
                   s.city_id,c.name,s.kind,SUM(s.damage),GROUP_CONCAT(s.attacker_ids)
            FROM siege_damage_observations s
            LEFT JOIN entities c ON c.campaign_id=s.campaign_id AND c.kind='city' AND c.entity_id=s.city_id
            WHERE s.campaign_id=?1 AND s.kind IN ('soldier','durability')
            GROUP BY t,s.city_id,s.kind ORDER BY t DESC,s.kind LIMIT ?2
            """);
        query.BindInt64(1, campaign);
        query.BindInt64(2, limit);
        var rows = new List<SiegeDamageDetail>();
        while (query.Step())
        {
            var attackerNames = new List<string>();
            foreach (string raw in (query.Text(6) ?? "").Split(','))
            {
                if (!long.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long personId) ||
                    !names.TryGetValue(personId, out string? name) || attackerNames.Contains(name)) continue;
                attackerNames.Add(name);
            }
            rows.Add(new SiegeDamageDetail(query.Text(1)!, query.Int64(2), query.Text(3),
                query.Text(4)!, query.NullableInt64(5), attackerNames, query.Text(0)));
        }
        return rows;
    }

    public IReadOnlyList<OfficerBattleAggregate> GetOfficerAggregates(string? campaignName = null)
    {
        using var db = _store.Open();
        Require(db, "battle_participants");
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        using var query = db.Prepare("""
            SELECT name,
                   (SELECT COUNT(*) FROM battle_events b WHERE b.campaign_id=e.campaign_id AND b.kind='duel' AND b.actor_id=e.entity_id),
                   (SELECT COUNT(*) FROM battle_events b WHERE b.campaign_id=e.campaign_id AND b.kind='duel' AND b.target_id=e.entity_id),
                   (SELECT COUNT(*) FROM battle_events b WHERE b.campaign_id=e.campaign_id AND b.kind='capture' AND b.actor_id=e.entity_id),
                   (SELECT COUNT(*) FROM battle_events b WHERE b.campaign_id=e.campaign_id AND b.kind='capture' AND b.target_id=e.entity_id),
                   (SELECT COUNT(*) FROM battle_events b WHERE b.campaign_id=e.campaign_id AND b.kind='city_fall' AND b.actor_id=e.entity_id),
                   (SELECT COUNT(*) FROM battle_participants bp JOIN battle_events b ON b.id=bp.battle_event_id
                    WHERE b.campaign_id=e.campaign_id AND b.kind='city_fall' AND bp.role='assisted_siege'
                    AND bp.person_id=e.entity_id)
            FROM entities e WHERE e.campaign_id=?1 AND e.kind='person'
            ORDER BY 4 DESC,2 DESC,6 DESC,7 DESC
            """);
        query.BindInt64(1, campaign);
        var rows = new List<OfficerBattleAggregate>();
        while (query.Step())
            rows.Add(new OfficerBattleAggregate(query.Text(0)!, query.Int64(1), query.Int64(2),
                query.Int64(3), query.Int64(4), query.Int64(5), query.Int64(6)));
        return rows;
    }

    public IReadOnlyList<BattleTimelineDetail> GetTimeline(string? campaignName = null, int limit = 500)
    {
        if (limit is < 1 or > 10000) throw new ArgumentOutOfRangeException(nameof(limit));
        using var db = _store.Open();
        long campaign = RecordReadService.ResolveCampaign(db, campaignName).Id;
        using var query = db.Prepare("""
            SELECT b.id,b.observed_at,b.kind,b.city_id,city.name,b.actor_id,actor.name,
                   b.target_id,target.name,b.new_force_id,b.evidence
            FROM battle_events b
            LEFT JOIN entities city ON city.campaign_id=b.campaign_id AND city.kind='city' AND city.entity_id=b.city_id
            LEFT JOIN entities actor ON actor.campaign_id=b.campaign_id AND actor.kind='person' AND actor.entity_id=b.actor_id
            LEFT JOIN entities target ON target.campaign_id=b.campaign_id AND target.kind='person' AND target.entity_id=b.target_id
            WHERE b.campaign_id=?1 ORDER BY b.id DESC LIMIT ?2
            """);
        query.BindInt64(1, campaign);
        query.BindInt64(2, limit);
        var rows = new List<BattleTimelineDetail>();
        while (query.Step())
            rows.Add(new BattleTimelineDetail(query.Int64(0), query.Text(1)!, query.Text(2)!,
                query.NullableInt64(3), query.Text(4), query.NullableInt64(5), query.Text(6),
                query.NullableInt64(7), query.Text(8), query.NullableInt64(9), query.Text(10) ?? ""));
        return rows;
    }

    private static Dictionary<long, string> PersonNames(NativeSqliteConnection db, long campaign)
    {
        using var query = db.Prepare("SELECT entity_id,name FROM entities WHERE campaign_id=?1 AND kind='person'");
        query.BindInt64(1, campaign);
        var names = new Dictionary<long, string>();
        while (query.Step()) names[query.Int64(0)] = query.Text(1)!;
        return names;
    }

    private static IReadOnlyList<string> CapturedNames(NativeSqliteConnection db, long campaign, long ownerEventId)
    {
        using var query = db.Prepare("""
            SELECT e.name FROM siege_captures sc
            JOIN entities e ON e.campaign_id=sc.campaign_id AND e.kind='person' AND e.entity_id=sc.person_id
            WHERE sc.campaign_id=?1 AND sc.owner_event_id=?2 ORDER BY sc.observed_at
            """);
        query.BindInt64(1, campaign);
        query.BindInt64(2, ownerEventId);
        var names = new List<string>();
        while (query.Step()) names.Add(query.Text(0)!);
        return names;
    }

    private static IReadOnlyList<string> SplitNames(string? names) =>
        string.IsNullOrEmpty(names) ? [] : names.Split('、');

    private static void Require(NativeSqliteConnection db, params string[] tables)
    {
        foreach (string table in tables)
            if (!db.HasTable(table))
                throw new RecordReadException(RecordReadError.UnsupportedSchema, $"战绩数据库缺少 {table} 表。");
    }
}
