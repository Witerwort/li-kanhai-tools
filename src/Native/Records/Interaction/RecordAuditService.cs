namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>
/// Read-only port of audit.py: every battle event must carry the evidence that produced it,
/// references must resolve, source_key must be unique and no capture may miss its victim.
/// The audit only reports; it never edits the database.
/// </summary>
internal sealed class RecordAuditService(string databasePath)
{
    private readonly RecordReadService _store = new(databasePath);

    public RecordAuditResult Audit(string campaignName)
    {
        if (string.IsNullOrWhiteSpace(campaignName))
            throw new ArgumentException("请选择要审计的存档。", nameof(campaignName));
        string name = campaignName.Trim();
        using var db = _store.Open();
        long campaign = CampaignId(db, name);
        if (campaign == 0)
            return new RecordAuditResult(name, [$"档案不存在：{name}"], new Dictionary<string, long>());

        var problems = new List<string>();
        var entities = new HashSet<(string Kind, long Id)>();
        using (var query = db.Prepare("SELECT kind,entity_id FROM entities WHERE campaign_id=?1"))
        {
            query.BindInt64(1, campaign);
            while (query.Step()) entities.Add((query.Text(0)!, query.Int64(1)));
        }

        AuditBattles(db, campaign, entities, problems);
        AuditIntegrity(db, campaign, problems);

        var counts = new Dictionary<string, long>();
        using (var query = db.Prepare("""
            SELECT kind,COUNT(*) FROM battle_events WHERE campaign_id=?1 GROUP BY kind
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step()) counts[query.Text(0)!] = query.Int64(1);
        }
        return new RecordAuditResult(name, problems, counts);
    }

    private static void AuditBattles(NativeSqliteConnection db, long campaign,
        HashSet<(string Kind, long Id)> entities, List<string> problems)
    {
        using (var query = db.Prepare("""
            SELECT id,kind,city_id,actor_id,target_id,evidence,source_state_event_id
            FROM battle_events WHERE campaign_id=?1
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
            {
                long battleId = query.Int64(0);
                string kind = query.Text(1)!;
                long? cityId = query.NullableInt64(2);
                long? actorId = query.NullableInt64(3);
                long? targetId = query.NullableInt64(4);
                string? evidence = query.Text(5);
                long? sourceEvent = query.NullableInt64(6);
                CheckReferences(db, entities, problems, battleId, actorId, targetId, cityId, evidence, sourceEvent);
                CheckObservation(db, campaign, problems, battleId, kind, actorId, targetId);
            }
        }
    }

    private static void CheckReferences(NativeSqliteConnection db, HashSet<(string Kind, long Id)> entities,
        List<string> problems, long battleId, long? actorId, long? targetId, long? cityId, string? evidence, long? sourceEvent)
    {
        if (string.IsNullOrWhiteSpace(evidence))
            problems.Add($"战绩 {battleId} 缺少证据字段");
        if (actorId is not null && !entities.Contains(("person", actorId.Value)))
            problems.Add($"战绩 {battleId} 的执行者 {actorId} 没有姓名记录");
        if (targetId is not null && !entities.Contains(("person", targetId.Value)))
            problems.Add($"战绩 {battleId} 的目标 {targetId} 没有姓名记录");
        if (cityId is not null && !entities.Contains(("city", cityId.Value)))
            problems.Add($"战绩 {battleId} 的城市 {cityId} 没有姓名记录");
        if (sourceEvent is not null && !EventExists(db, sourceEvent.Value))
            problems.Add($"战绩 {battleId} 引用了不存在的事件 {sourceEvent}");
    }

    private static void CheckObservation(NativeSqliteConnection db, long campaign, List<string> problems,
        long battleId, string kind, long? actorId, long? targetId)
    {
        switch (kind)
        {
            case "duel":
                CheckDuel(db, campaign, problems, battleId, actorId, targetId);
                break;
            case "capture" when actorId is not null:
                if (!HasColumn(db, "capture_hook_observations", "victim_id") ||
                    !HasColumn(db, "capture_hook_observations", "unit_leader_id"))
                    problems.Add($"抓捕 {battleId} 的抓捕者没有对应的结算观测（缺少抓捕探针表）");
                else if (targetId is null ||
                         CaptureHookCount(db, campaign, targetId.Value, actorId.Value) == 0)
                    problems.Add($"抓捕 {battleId} 的抓捕者没有对应的结算观测");
                break;
            case "city_fall":
                CheckCityFallLog(db, battleId, actorId, problems);
                break;
        }
    }

    private static void CheckDuel(NativeSqliteConnection db, long campaign, List<string> problems,
        long battleId, long? actorId, long? targetId)
    {
        if (!HasColumn(db, "duel_resolution_observations", "winner_id") ||
            !HasColumn(db, "duel_resolution_observations", "loser_id"))
            problems.Add($"单挑 {battleId} 的胜负没有对应的结算观测（缺少结算观测表）");
        else if (actorId is null || targetId is null ||
                 DuelResolutionCount(db, campaign, actorId.Value, targetId.Value) == 0)
            problems.Add($"单挑 {battleId} 的胜负没有对应的结算观测");
    }

    private static void AuditIntegrity(NativeSqliteConnection db, long campaign, List<string> problems)
    {
        if (HasColumn(db, "events", "source_key"))
        {
            using var duplicate = db.Prepare("""
                SELECT source_key FROM events WHERE campaign_id=?1 AND source_key IS NOT NULL
                GROUP BY source_key HAVING COUNT(*)>1 LIMIT 5
                """);
            duplicate.BindInt64(1, campaign);
            var duplicates = new List<string>();
            while (duplicate.Step()) duplicates.Add(duplicate.Text(0) ?? "");
            if (duplicates.Count > 0)
                problems.Add($"事件 source_key 重复：{string.Join("、", duplicates)}");
        }

        long orphanCaptures = CountWhere(db, """
            SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='capture'
            AND actor_id IS NOT NULL AND target_id IS NULL
            """, campaign);
        if (orphanCaptures > 0) problems.Add($"有 {orphanCaptures} 条抓捕战绩缺少被俘者");
        long unnamedDuels = CountWhere(db, """
            SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='duel' AND actor_id IS NULL
            """, campaign);
        if (unnamedDuels > 0) problems.Add($"有 {unnamedDuels} 条单挑战绩缺少胜者");
    }

    private static void CheckCityFallLog(NativeSqliteConnection db, long battleId, long? actorId,
        List<string> problems)
    {
        if (!db.HasTable("game_logs") || !HasColumn(db, "battle_participants", "source_log_id"))
        {
            problems.Add($"攻城 {battleId} 没有游戏日志参与者（缺少日志来源表/列）");
            return;
        }
        var logged = new Dictionary<long, string>();
        using (var participants = db.Prepare("""
            SELECT bp.person_id, gl.first_text FROM battle_participants bp
            JOIN game_logs gl ON gl.id=bp.source_log_id WHERE bp.battle_event_id=?1
            """))
        {
            participants.BindInt64(1, battleId);
            while (participants.Step()) logged[participants.Int64(0)] = participants.Text(1) ?? "";
        }
        if (logged.Count == 0)
            problems.Add($"攻城 {battleId} 没有游戏日志参与者");
        else if (actorId is not null && !logged.ContainsKey(actorId.Value))
            problems.Add($"攻城 {battleId} 的记名武将在日志参与者中缺失");
    }

    private static long CampaignId(NativeSqliteConnection db, string name)
    {
        using var query = db.Prepare("SELECT id FROM campaigns WHERE name=?1 ORDER BY id DESC LIMIT 1");
        query.BindText(1, name);
        return query.Step() ? query.Int64(0) : 0;
    }

    private static bool EventExists(NativeSqliteConnection db, long eventId)
    {
        using var query = db.Prepare("SELECT 1 FROM events WHERE id=?1 LIMIT 1");
        query.BindInt64(1, eventId);
        return query.Step();
    }

    private static long DuelResolutionCount(NativeSqliteConnection db, long campaign, long winner, long loser)
    {
        using var query = db.Prepare("""
            SELECT COUNT(*) FROM duel_resolution_observations
            WHERE campaign_id=?1 AND winner_id=?2 AND loser_id=?3
            """);
        query.BindInt64(1, campaign);
        query.BindInt64(2, winner);
        query.BindInt64(3, loser);
        return query.Step() ? query.Int64(0) : 0;
    }

    private static long CaptureHookCount(NativeSqliteConnection db, long campaign, long victim, long leader)
    {
        using var query = db.Prepare("""
            SELECT COUNT(*) FROM capture_hook_observations
            WHERE campaign_id=?1 AND victim_id=?2 AND unit_leader_id=?3
            """);
        query.BindInt64(1, campaign);
        query.BindInt64(2, victim);
        query.BindInt64(3, leader);
        return query.Step() ? query.Int64(0) : 0;
    }

    private static long CountWhere(NativeSqliteConnection db, string sql, long campaign)
    {
        using var query = db.Prepare(sql);
        query.BindInt64(1, campaign);
        return query.Step() ? query.Int64(0) : 0;
    }

    private static bool HasColumn(NativeSqliteConnection db, string table, string column)
    {
        if (!db.HasTable(table)) return false;
        using var query = db.Prepare($"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\")");
        while (query.Step())
            if (string.Equals(query.Text(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
