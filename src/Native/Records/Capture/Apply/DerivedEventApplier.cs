using System.Globalization;
using System.Text.Json;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Apply;

internal sealed record GameLogWrite(DateTimeOffset ObservedAt, int Slot, string FirstText,
    string SecondText, string CodesHex, string SourceKey);

/// <summary>
/// 把 <see cref="DerivedEvent"/> 应用进旧版 records.py schema（battle_events / battle_participants /
/// battle_units / siege_captures / siege_damage_observations / person_forces / person_status /
/// person_force_changed / city_current_force / forces / force_ruler_changes / game_logs）。
///
/// 约定：
/// - 每次 <see cref="Apply"/> 是一条决策一个事务（BEGIN IMMEDIATE / COMMIT），失败回滚并抛可读异常；
/// - 幂等：INSERT OR IGNORE 依赖 source_key / 唯一键，Update/Link 只按主键改既有行；
/// - 本类只写“既有库”，不建库/表（建库仍由 <see cref="RecordDatabase"/> 负责）；
/// - 不启动游戏、不读真实库；测试用工作区临时库。
/// </summary>
internal sealed partial class DerivedEventApplier(string databasePath)
{
    private readonly string _databasePath = Path.GetFullPath(databasePath);

    /// <summary>应用一批派生事件；返回实际执行（含忽略）的事件数。同一批事件在一个事务内完成。</summary>
    public int Apply(long campaignId, long sessionId, IReadOnlyList<DerivedEvent> events)
    {
        if (campaignId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        if (sessionId <= 0) throw new ArgumentOutOfRangeException(nameof(sessionId));
        if (events.Count == 0) return 0;
        if (!File.Exists(_databasePath))
            throw new FileNotFoundException($"战绩数据库不存在，无法写入派生事件：{_databasePath}", _databasePath);
        using var db = new SqliteConnection(_databasePath);
        db.Exec("BEGIN IMMEDIATE");
        try
        {
            int applied = 0;
            foreach (var item in events)
            {
                ApplyOne(db, campaignId, sessionId, item);
                applied++;
            }
            db.Exec("COMMIT");
            return applied;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            try { db.Exec("ROLLBACK"); } catch { /* 保留原始错误 */ }
            throw new InvalidOperationException(
                $"应用派生事件失败（{events.Count} 条，campaign={campaignId}）：{error.Message}", error);
        }
    }

    /// <summary>写一条 game_logs 并返回其自增 id；重复 source_key 返回既有行 id（monitor.py 日志轮询口径）。</summary>
    public long AppendGameLog(long campaignId, long sessionId, DateTimeOffset observedAt, int slot,
        string firstText, string secondText, string codesHex, string sourceKey)
    {
        return AppendGameLogs(campaignId, sessionId,
            [new GameLogWrite(observedAt, slot, firstText, secondText, codesHex, sourceKey)])[0];
    }

    /// <summary>启动基线一次提交，避免逐条日志各自 fsync；返回值顺序与输入一致。</summary>
    public IReadOnlyList<long> AppendGameLogs(long campaignId, long sessionId,
        IReadOnlyList<GameLogWrite> logs)
    {
        if (campaignId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        if (sessionId <= 0) throw new ArgumentOutOfRangeException(nameof(sessionId));
        ArgumentNullException.ThrowIfNull(logs);
        if (logs.Count == 0) return [];
        if (logs.Any(log => string.IsNullOrWhiteSpace(log.SourceKey)))
            throw new ArgumentException("game_logs.source_key 不能为空", nameof(logs));
        using var db = new SqliteConnection(_databasePath);
        db.Exec("BEGIN IMMEDIATE");
        try
        {
            var ids = new List<long>(logs.Count);
            using var insert = db.Prepare(
                "INSERT OR IGNORE INTO game_logs(campaign_id,session_id,observed_at,slot,first_text,second_text," +
                "codes_hex,source_key) VALUES (?1,?2,?3,?4,?5,?6,?7,?8)");
            using var existing = db.Prepare(
                "SELECT id,campaign_id,session_id,observed_at,first_text FROM game_logs WHERE source_key=?1");
            foreach (var log in logs)
            {
                insert.Reset();
                insert.Bind(1, campaignId);
                insert.Bind(2, sessionId);
                insert.Bind(3, Timestamp(log.ObservedAt));
                insert.Bind(4, log.Slot);
                insert.Bind(5, log.FirstText);
                insert.Bind(6, log.SecondText);
                insert.Bind(7, log.CodesHex);
                insert.Bind(8, log.SourceKey);
                insert.Execute();

                ids.Add(ProjectStoredLog(db, existing, campaignId, sessionId, log));
            }
            db.Exec("COMMIT");
            return ids;
        }
        catch
        {
            try { db.Exec("ROLLBACK"); } catch { /* preserve original failure */ }
            throw;
        }
    }

    private static long ProjectStoredLog(SqliteConnection db, SqliteStatement existing, long campaignId,
        long sessionId, GameLogWrite log)
    {
        // A repeated source_key projects the row already stored, never a
        // conflicting retry payload. Both tables commit as one decision.
        existing.Reset();
        existing.Bind(1, log.SourceKey);
        if (!existing.ReadRow()) throw new InvalidOperationException("写入游戏日志后未找到对应记录");
        long logId = existing.ColumnInt64(0);
        long storedCampaign = existing.ColumnInt64(1);
        long storedSession = existing.ColumnInt64(2);
        string storedStamp = existing.ColumnText(3);
        string storedText = existing.ColumnText(4);
        existing.Reset();
        if (storedCampaign != campaignId || storedSession != sessionId)
            throw new InvalidOperationException($"日志来源键跨会话冲突：{log.SourceKey}");
        ProjectLogEvent(db, storedCampaign, storedSession, storedStamp, storedText, logId);
        return logId;
    }

    /// <summary>
    /// Backfill older game_logs that were written before log_events projection was enabled.
    /// Recognized records are inserted once by source_log_id; unrecognized text remains raw-only.
    /// Call once after opening a campaign, before deriving log effects from an existing database.
    /// </summary>
    public int ProjectPendingLogEvents(long campaignId)
    {
        if (campaignId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        using var db = new SqliteConnection(_databasePath);
        const int pageSize = 500;
        long lastScannedId = 0;
        int inserted = 0;
        while (true)
        {
            db.Exec("BEGIN IMMEDIATE");
            try
            {
                // A page bounds memory and write-lock duration for large legacy databases.
                // Move by game_logs.id, including unmatched text, so it cannot block later logs.
                var pending = new List<(long Id, long SessionId, string ObservedAt, string Text)>();
                using (var select = db.Prepare("""
                    SELECT g.id,g.session_id,g.observed_at,g.first_text
                    FROM game_logs g LEFT JOIN log_events e ON e.source_log_id=g.id
                    WHERE g.campaign_id=?1 AND g.id>?2 AND e.id IS NULL
                    ORDER BY g.id LIMIT ?3
                    """))
                {
                    select.Bind(1, campaignId);
                    select.Bind(2, lastScannedId);
                    select.Bind(3, pageSize);
                    while (select.ReadRow())
                        pending.Add((select.ColumnInt64(0), select.ColumnInt64(1),
                            select.ColumnText(2), select.ColumnText(3)));
                }
                foreach (var (id, session, stamp, raw) in pending)
                    if (ProjectLogEvent(db, campaignId, session, stamp, raw, id)) inserted++;
                db.Exec("COMMIT");
                if (pending.Count == 0 || pending.Count < pageSize) return inserted;
                lastScannedId = pending[^1].Id;
            }
            catch
            {
                try { db.Exec("ROLLBACK"); } catch { /* preserve original failure */ }
                throw;
            }
        }
    }

    private static bool ProjectLogEvent(SqliteConnection db, long campaignId, long sessionId,
        string observedAt, string raw, long sourceLogId)
    {
        var parsed = GameLogDeriver.Parse(raw);
        if (parsed is null) return false;
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO log_events(campaign_id,session_id,observed_at,kind,subject,text,source_log_id)
            VALUES (?1,?2,?3,?4,?5,?6,?7)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, observedAt);
        insert.Bind(4, parsed.Kind);
        insert.Bind(5, parsed.Subject);
        insert.Bind(6, parsed.Text);
        insert.Bind(7, sourceLogId);
        insert.Execute();
        return db.ScalarLong("SELECT changes()") > 0;
    }

    /// <summary>按 events.source_key 查自增 id（宿主把刚写的基础事件转成派生证据）。</summary>
    public long? FindEventId(long campaignId, string sourceKey)
    {
        using var db = new SqliteConnection(_databasePath);
        using var statement = db.Prepare(
            "SELECT id FROM events WHERE campaign_id=?1 AND source_key=?2 LIMIT 1");
        statement.Bind(1, campaignId);
        statement.Bind(2, sourceKey);
        return statement.ReadInt64();
    }

    public List<BattleEventRecord> LoadRecentBattleEvents(long campaignId, int limit = 400)
    {
        var rows = new List<BattleEventRecord>();
        using var db = new SqliteConnection(_databasePath);
        using var statement = db.Prepare(
            "SELECT id,session_id,observed_at,kind,city_id,actor_id,target_id,old_force_id,new_force_id," +
            "evidence,source_state_event_id FROM battle_events WHERE campaign_id=?1 " +
            "ORDER BY id DESC LIMIT ?2");
        statement.Bind(1, campaignId);
        statement.Bind(2, limit);
        while (statement.ReadRow())
        {
            rows.Add(new BattleEventRecord(
                statement.ColumnInt64(0), statement.ColumnInt64(1), statement.ColumnText(3),
                statement.ColumnInt64OrNull(4) is long city ? (int)city : null,
                statement.ColumnInt64OrNull(5) is long actor ? (int)actor : null,
                statement.ColumnInt64OrNull(6) is long target ? (int)target : null,
                statement.ColumnInt64OrNull(7) is long oldForce ? (int)oldForce : null,
                statement.ColumnInt64OrNull(8) is long newForce ? (int)newForce : null,
                Moment(statement.ColumnText(2)), statement.ColumnText(9), statement.ColumnInt64OrNull(10)));
        }
        rows.Reverse();
        return rows;
    }

    // 只读已经提交的城陷辅佐。目标不变时沿用同一观察编号，按有效区间而非最初记录的年龄核实。
    internal int[] LoadSiegeAssists(long campaignId, BattleEventRecord row, IReadOnlyList<UnitObservationRecord> units)
    {
        if (campaignId <= 0 || row.SessionId <= 0 || row.Id <= 0 || row.Kind != "city_fall" ||
            row.Evidence != "city_state_plus_named_suppression_log" || row.SourceStateEventId is not > 0 ||
            row.CityId is not (>= 1 and <= 46) || row.ActorId is not > 0 || units.Count == 0 ||
            row.OldForceId is not > 0 || row.NewForceId is not > 0 || row.OldForceId == row.NewForceId) return [];
        var active = units.Where(u => u.SessionId == row.SessionId && u.FirstSeen <= row.ObservedAt &&
                u.ObservedAt >= row.ObservedAt.AddSeconds(-new DerivationTolerances().UnitObservationSeconds) &&
                (u.EndedAt is null || u.EndedAt > row.ObservedAt))
            .GroupBy(u => u.Slot).Select(g => g.MaxBy(u => u.Id)!)
            .Where(u => u.Id > 0 && u.LeaderId > 0 && u.LeaderId != row.ActorId &&
                u.TargetType == 5 && u.TargetId == row.CityId)
            .Select(u => (u.Id, (long)u.Slot, (long)u.LeaderId)).ToHashSet();
        if (active.Count == 0) return [];
        using var db = new SqliteConnection(_databasePath, readOnly: true);
        using var query = db.Prepare("""
            SELECT u.source_observation_id,u.unit_slot,p.person_id,b.observed_at
            FROM battle_events b JOIN battle_participants p ON p.battle_event_id=b.id AND p.role='assisted_siege'
            JOIN battle_units u ON u.battle_event_id=b.id AND u.leader_id=p.person_id AND u.role='assist_siege'
            WHERE b.campaign_id=?1 AND b.session_id=?2 AND b.id=?3 AND b.source_state_event_id=?4
            AND b.kind='city_fall' AND b.evidence='city_state_plus_named_suppression_log'
            AND b.city_id=?5 AND b.actor_id=?6 AND b.old_force_id=?7 AND b.new_force_id=?8
            """);
        query.Bind(1, campaignId);
        query.Bind(2, row.SessionId);
        query.Bind(3, row.Id);
        query.Bind(4, row.SourceStateEventId.Value);
        query.Bind(5, row.CityId.Value);
        query.Bind(6, row.ActorId.Value);
        query.Bind(7, row.OldForceId.Value);
        query.Bind(8, row.NewForceId.Value);
        HashSet<int> result = [];
        while (query.ReadRow())
            if (active.Contains((query.ColumnInt64(0), query.ColumnInt64(1), query.ColumnInt64(2))) &&
                Moment(query.ColumnText(3)).ToUnixTimeMilliseconds() == row.ObservedAt.ToUnixTimeMilliseconds())
                result.Add((int)query.ColumnInt64(2));
        return result.Order().ToArray();
    }

    public List<CityOwnerEvidence> LoadRecentCityOwnerEvents(long campaignId, int limit = 400)
    {
        var rows = new List<CityOwnerEvidence>();
        using var db = new SqliteConnection(_databasePath);
        using var statement = db.Prepare(
            "SELECT id,session_id,observed_at,city_id,old_force_id,new_force_id FROM events " +
            "WHERE campaign_id=?1 AND kind='city_owner_changed' ORDER BY id DESC LIMIT ?2");
        statement.Bind(1, campaignId);
        statement.Bind(2, limit);
        while (statement.ReadRow())
        {
            rows.Add(new CityOwnerEvidence(
                statement.ColumnInt64(0), statement.ColumnInt64(1), (int)statement.ColumnInt64(3),
                statement.ColumnInt64OrNull(4) is long oldForce ? (int)oldForce : null,
                statement.ColumnInt64OrNull(5) is long newForce ? (int)newForce : null,
                Moment(statement.ColumnText(2))));
        }
        rows.Reverse();
        return rows;
    }

    public List<PersonForceRecord> LoadPersonForces(long campaignId)
    {
        var rows = new List<PersonForceRecord>();
        using var db = new SqliteConnection(_databasePath);
        using var statement = db.Prepare(
            "SELECT person_id,force_id FROM person_forces WHERE campaign_id=?1");
        statement.Bind(1, campaignId);
        while (statement.ReadRow())
            rows.Add(new PersonForceRecord((int)statement.ColumnInt64(0), (int)statement.ColumnInt64(1)));
        return rows;
    }

    /// <summary>Load the campaign's historical force set before comparing it with the live roster.</summary>
    public List<ForceRecord> LoadForces(long campaignId)
    {
        var rows = new List<ForceRecord>();
        using var db = new SqliteConnection(_databasePath);
        using var statement = db.Prepare(
            "SELECT force_id,name,color,ruler_id,ruler_name,title,destroyed,current_cities,max_cities,country_name " +
            "FROM forces WHERE campaign_id=?1 ORDER BY force_id");
        statement.Bind(1, campaignId);
        while (statement.ReadRow())
            rows.Add(new ForceRecord((int)statement.ColumnInt64(0), statement.ColumnText(1),
                (int)statement.ColumnInt64(2),
                statement.ColumnInt64OrNull(3) is long rulerId ? (int)rulerId : null,
                statement.ColumnText(4), statement.ColumnText(5),
                statement.ColumnInt64(6) != 0,
                (int)statement.ColumnInt64(7), (int)statement.ColumnInt64(8),
                statement.ColumnText(9)));
        return rows;
    }

    /// <summary>最近 game_logs（旧版 correlate 只回看 400 条），供同场关联与死亡归因。</summary>
    public List<GameLogEvidence> LoadRecentGameLogs(long campaignId, int limit = 400)
    {
        var rows = new List<GameLogEvidence>();
        using var db = new SqliteConnection(_databasePath);
        using var statement = db.Prepare(
            "SELECT id,session_id,observed_at,slot,first_text,second_text,codes_hex FROM game_logs " +
            "WHERE campaign_id=?1 ORDER BY id DESC LIMIT ?2");
        statement.Bind(1, campaignId);
        statement.Bind(2, limit);
        while (statement.ReadRow())
        {
            rows.Add(new GameLogEvidence(
                statement.ColumnInt64(0), statement.ColumnInt64(1), Moment(statement.ColumnText(2)),
                (int)statement.ColumnInt64(3), statement.ColumnText(4), statement.ColumnText(5),
                statement.ColumnText(6)));
        }
        rows.Reverse();
        return rows;
    }

    private static void ApplyForceRoster(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var upsert = db.Prepare("""
            INSERT INTO forces(campaign_id,force_id,name,color,updated_at,destroyed,ruler_id,ruler_name,
                current_cities,max_cities)
            VALUES (?1,?2,?3,?4,?5,COALESCE(?6,0),?7,?8,COALESCE(?9,0),COALESCE(?10,0))
            ON CONFLICT(campaign_id,force_id) DO UPDATE SET
                name=CASE WHEN excluded.name<>'' THEN excluded.name ELSE forces.name END,
                color=CASE WHEN excluded.color>0 THEN excluded.color ELSE forces.color END,
                destroyed=CASE WHEN ?6 IS NULL THEN forces.destroyed ELSE ?6 END,
                ruler_id=COALESCE(excluded.ruler_id,forces.ruler_id),
                ruler_name=CASE WHEN excluded.ruler_name<>'' THEN excluded.ruler_name ELSE forces.ruler_name END,
                current_cities=CASE WHEN ?11=1 THEN 0 WHEN ?9 IS NOT NULL THEN ?9 ELSE forces.current_cities END,
                max_cities=CASE WHEN ?10 IS NOT NULL THEN MAX(COALESCE(forces.max_cities,0),?10)
                    ELSE forces.max_cities END,
                updated_at=excluded.updated_at
            WHERE (excluded.name<>'' AND excluded.name IS NOT forces.name)
               OR (excluded.color>0 AND excluded.color IS NOT forces.color)
               OR (?6 IS NOT NULL AND ?6 IS NOT forces.destroyed)
               OR (excluded.ruler_id IS NOT NULL AND excluded.ruler_id IS NOT forces.ruler_id)
               OR (excluded.ruler_name<>'' AND excluded.ruler_name IS NOT forces.ruler_name)
               OR (?11=1 AND forces.current_cities IS NOT 0)
               OR (?9 IS NOT NULL AND ?9 IS NOT forces.current_cities)
               OR (?10 IS NOT NULL AND ?10>COALESCE(forces.max_cities,0))
            """);
        upsert.Bind(1, campaignId);
        upsert.Bind(2, e.ForceId ?? throw Missing(e, "ForceId"));
        upsert.Bind(3, e.ForceName ?? "");
        upsert.Bind(4, e.Color ?? 0);
        upsert.Bind(5, Timestamp(e.ObservedAt));
        upsert.BindNullable(6, e.Destroyed is null ? null : e.Destroyed.Value ? 1 : 0);
        upsert.BindNullable(7, e.RulerId);
        upsert.BindNullable(8, e.RulerName);
        upsert.BindNullable(9, e.CurrentCities);
        upsert.BindNullable(10, e.MaxCities);
        upsert.Bind(11, e.Destroyed == true ? 1 : 0);
        upsert.Execute();
    }

    private static void ApplyForceRulerChange(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        int forceId = e.ForceId ?? throw Missing(e, "ForceId");
        int rulerId = e.RulerId ?? throw Missing(e, "RulerId");
        using (var update = db.Prepare(
            "UPDATE forces SET ruler_id=?1, ruler_name=?2, updated_at=?3 WHERE campaign_id=?4 AND force_id=?5"))
        {
            update.Bind(1, rulerId);
            update.Bind(2, e.RulerName ?? "");
            update.Bind(3, Timestamp(e.ObservedAt));
            update.Bind(4, campaignId);
            update.Bind(5, forceId);
            update.Execute();
        }
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO force_ruler_changes(campaign_id,force_id,old_ruler_id,new_ruler_id,
                old_ruler_name,new_ruler_name,observed_at,source_key)
            VALUES (?1,?2,?3,?4,?5,?6,?7,?8)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, forceId);
        insert.BindNullable(3, e.OldRulerId);
        insert.Bind(4, rulerId);
        insert.Bind(5, e.OldRulerName ?? "");
        insert.Bind(6, e.RulerName ?? "");
        insert.Bind(7, Timestamp(e.ObservedAt));
        insert.Bind(8, e.SourceKey ?? $"log:{campaignId}:{e.SourceLogId}");
        insert.Execute();
    }

    private static void ApplyForceTitle(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var update = db.Prepare(
            "UPDATE forces SET title=?1, country_name=COALESCE(?5,country_name), updated_at=?2 " +
            "WHERE campaign_id=?3 AND force_id=?4");
        update.Bind(1, e.TitleName ?? throw Missing(e, "TitleName"));
        update.Bind(2, Timestamp(e.ObservedAt));
        update.Bind(3, campaignId);
        update.Bind(4, e.ForceId ?? throw Missing(e, "ForceId"));
        update.BindNullable(5, e.CountryName);
        update.Execute();
    }

    private static void ApplyPersonForce(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var upsert = db.Prepare("""
            INSERT INTO person_forces(campaign_id,person_id,force_id,updated_at) VALUES (?1,?2,?3,?4)
            ON CONFLICT(campaign_id,person_id) DO UPDATE SET
                force_id=excluded.force_id, updated_at=excluded.updated_at
            WHERE force_id IS NOT excluded.force_id
            """);
        upsert.Bind(1, campaignId);
        upsert.Bind(2, e.PersonId ?? throw Missing(e, "PersonId"));
        upsert.Bind(3, e.NewForceId ?? e.ForceId ?? throw Missing(e, "NewForceId"));
        upsert.Bind(4, Timestamp(e.ObservedAt));
        upsert.Execute();
    }

    private static void ApplyPersonStatus(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var upsert = db.Prepare("""
            INSERT INTO person_status(campaign_id,person_id,status,force_id,title_id,title_name,updated_at)
            VALUES (?1,?2,?3,?4,?5,?6,?7)
            ON CONFLICT(campaign_id,person_id) DO UPDATE SET
                status=excluded.status, force_id=excluded.force_id,
                title_id=excluded.title_id, title_name=excluded.title_name,
                updated_at=excluded.updated_at
            WHERE status IS NOT excluded.status OR force_id IS NOT excluded.force_id
               OR title_id IS NOT excluded.title_id OR title_name IS NOT excluded.title_name
            """);
        upsert.Bind(1, campaignId);
        upsert.Bind(2, e.PersonId ?? throw Missing(e, "PersonId"));
        upsert.Bind(3, e.NewStatus ?? throw Missing(e, "NewStatus"));
        upsert.BindNullable(4, e.NewForceId);
        upsert.BindNullable(5, e.TitleId);
        upsert.BindNullable(6, e.TitleName);
        upsert.Bind(7, Timestamp(e.ObservedAt));
        upsert.Execute();
    }

    private static void ApplyPersonForceChanged(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO events(campaign_id,session_id,observed_at,kind,certainty,
                person_id,old_force_id,new_force_id,details_json,source_key)
            VALUES (?1,NULL,?2,'person_force_changed','state_only',?3,?4,?5,?6,?7)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, Timestamp(e.ObservedAt));
        insert.Bind(3, e.PersonId ?? throw Missing(e, "PersonId"));
        insert.BindNullable(4, e.OldForceId);
        insert.Bind(5, e.NewForceId ?? throw Missing(e, "NewForceId"));
        insert.Bind(6, e.DetailsJson ?? "{}");
        insert.Bind(7, e.SourceKey ?? throw Missing(e, "SourceKey"));
        insert.Execute();
    }

    private static void ApplyCityCurrentForce(SqliteConnection db, long campaignId, DerivedEvent e)
    {
        using var upsert = db.Prepare("""
            INSERT INTO city_current_force(campaign_id,city_id,force_id,updated_at) VALUES (?1,?2,?3,?4)
            ON CONFLICT(campaign_id,city_id) DO UPDATE SET
                force_id=excluded.force_id, updated_at=excluded.updated_at
            WHERE force_id IS NOT excluded.force_id
            """);
        upsert.Bind(1, campaignId);
        upsert.Bind(2, e.CityId ?? throw Missing(e, "CityId"));
        upsert.Bind(3, e.NewForceId ?? e.ForceId ?? throw Missing(e, "NewForceId"));
        upsert.Bind(4, Timestamp(e.ObservedAt));
        upsert.Execute();
    }

    private static InvalidOperationException Missing(DerivedEvent e, string field) =>
        new($"派生事件 {e.Kind}（source_key={e.SourceKey ?? "<无>"}）缺少必填字段 {field}");

    private static string Timestamp(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);

    private static DateTimeOffset Moment(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
