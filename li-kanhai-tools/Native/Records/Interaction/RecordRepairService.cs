using System.Globalization;

namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>
/// Native port of repair.py's capture cleanup and repair_siege.py's siege-force/assist rebuild.
/// Works only on the campaign the user explicitly selected, takes a backup first and does all
/// edits in one transaction. The legacy correlate_city_falls() rebuild is NOT run here because
/// its full game-log correlator has not been migrated; existing city-fall participants are kept.
/// </summary>
internal sealed class RecordRepairService(string databasePath)
{
    private readonly string _databasePath = Path.GetFullPath(databasePath);

    public RecordRepairResult Repair(string campaignName, bool repairSiege = true)
    {
        if (string.IsNullOrWhiteSpace(campaignName))
            throw new ArgumentException("请选择要修复的存档。", nameof(campaignName));
        using var db = RecordWriteConnection.Open(_databasePath);
        long campaign = db.ExecuteScalar("SELECT id FROM campaigns WHERE name=?1 ORDER BY id DESC LIMIT 1",
            (1, campaignName.Trim()));
        if (campaign == 0) throw new InvalidOperationException($"存档不存在：{campaignName.Trim()}");
        string backup = db.BackupTo(
            $"{_databasePath}.kanhai-repair-backup-{DateTime.Now:yyyyMMdd-HHmmss}.sqlite3");
        int removed = 0, assists = 0, fixedForces = 0, cityFalls = 0;
        db.Begin();
        try
        {
            removed += MergeCapturesIntoSiege(db, campaign);
            if (repairSiege)
                (assists, fixedForces, cityFalls) = RepairSiege(db, campaign);
            db.Commit();
            return new RecordRepairResult(removed, assists, fixedForces, cityFalls, backup);
        }
        catch
        {
            try { db.Rollback(); } catch (Exception) { }
            throw;
        }
    }

    private static int MergeCapturesIntoSiege(RecordWriteConnection db, long campaign)
    {
        if (!HasTable(db, "siege_captures")) return 0;
        var captures = new List<(long Id, long? Session, string Stamp, long? OldForce, long? Actor, long? Victim)>();
        using (var query = db.Prepare("""
            SELECT id,session_id,observed_at,old_force_id,actor_id,target_id
            FROM battle_events WHERE campaign_id=?1 AND kind='capture'
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
                captures.Add((query.Int64(0), query.NullableInt64(1), query.Text(2) ?? "",
                    query.NullableInt64(3), query.NullableInt64(4), query.NullableInt64(5)));
        }
        int merged = 0;
        bool fullSchema = HasColumn(db, "siege_captures", "city_id") &&
            HasColumn(db, "siege_captures", "fall_time");
        foreach (var capture in captures)
        {
            if (capture.Session is null || capture.OldForce is null || capture.Victim is not > 0) continue;
            if (FindFall(db, campaign, capture.Session.Value, capture.OldForce.Value, capture.Stamp, capture.Actor)
                is not { } fall) continue;
            MergeCapture(db, campaign, fullSchema, fall, capture.Id, capture.Victim.Value, capture.Stamp);
            merged++;
        }
        return merged;
    }

    private static (long OwnerId, long CityId, string Stamp, long? Actor)? FindFall(RecordWriteConnection db,
        long campaign, long session, long oldForce, string stamp, long? sourceActor)
    {
        var falls = new List<(long OwnerId, long CityId, string Stamp, long? Actor)>();
        using (var query = db.Prepare("""
            SELECT e.id,e.city_id,e.observed_at,b.actor_id
            FROM events e JOIN battle_events b
              ON b.campaign_id=e.campaign_id AND b.kind='city_fall'
              AND b.source_state_event_id=e.id
            WHERE e.campaign_id=?1 AND e.session_id=?2
              AND e.kind='city_owner_changed' AND e.old_force_id=?3
            """))
        {
            query.BindInt64(1, campaign);
            query.BindInt64(2, session);
            query.BindInt64(3, oldForce);
            while (query.Step())
            {
                if (query.NullableInt64(1) is not long city || city <= 0 ||
                    Math.Abs((Moment(stamp) - Moment(query.Text(2))).TotalSeconds) > 3.0)
                    continue;
                long? actor = query.NullableInt64(3);
                if (sourceActor is > 0 && actor != sourceActor) continue;
                falls.Add((query.Int64(0), city, query.Text(2) ?? "", actor));
            }
        }
        return falls.Count == 1 ? falls[0] : null;
    }

    private static void MergeCapture(RecordWriteConnection db, long campaign, bool fullSchema,
        (long OwnerId, long CityId, string Stamp, long? Actor) fall, long captureId, long victim, string stamp)
    {
        using (var insert = db.Prepare(fullSchema ? """
            INSERT OR IGNORE INTO siege_captures
            (campaign_id,owner_event_id,city_id,fall_time,person_id,observed_at)
            VALUES (?1,?2,?3,?4,?5,?6)
            """ : """
            INSERT OR IGNORE INTO siege_captures
            (campaign_id,owner_event_id,person_id,observed_at)
            VALUES (?1,?2,?5,?6)
            """))
        {
            insert.BindInt64(1, campaign);
            insert.BindInt64(2, fall.OwnerId);
            if (fullSchema)
            {
                insert.BindInt64(3, fall.CityId);
                insert.BindText(4, fall.Stamp);
            }
            insert.BindInt64(5, victim);
            insert.BindText(6, stamp);
            insert.Step();
        }
        // Preserve the raw hook observation; only detach its obsolete capture row.
        if (HasTable(db, "capture_hook_observations") &&
            HasColumn(db, "capture_hook_observations", "linked_battle_event_id"))
        {
            using var unlink = db.Prepare("""
                UPDATE capture_hook_observations SET linked_battle_event_id=NULL
                WHERE linked_battle_event_id=?1
                """);
            unlink.BindInt64(1, captureId);
            unlink.Step();
        }
        DeleteBattleEvent(db, captureId, deleteHookLink: false);
    }

    /// <summary>repair.py first loop: captures whose source state event is a city owner change.</summary>
    private static int RemoveCapturesJoinedToCityFalls(RecordWriteConnection db, long campaign)
    {
        var captures = new List<(long BattleId, long? Session, string Stamp, long? OldForce)>();
        using (var query = db.Prepare("""
            SELECT b.id,e.session_id,e.observed_at,e.old_force_id
            FROM battle_events b JOIN events e ON e.id=b.source_state_event_id
            WHERE b.campaign_id=?1 AND b.kind='capture'
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
                captures.Add((query.Int64(0), query.NullableInt64(1), query.Text(2) ?? "",
                    query.NullableInt64(3)));
        }
        int removed = 0;
        foreach (var (battleId, session, stamp, oldForce) in captures)
        {
            if (session is null) continue;
            DateTimeOffset captureTime = Moment(stamp);
            bool near = false;
            using (var query = db.Prepare("""
                SELECT observed_at FROM events WHERE session_id=?1
                AND kind='city_owner_changed' AND old_force_id=?2
                """))
            {
                query.BindInt64(1, session.Value);
                if (oldForce is null) query.BindNull(2); else query.BindInt64(2, oldForce.Value);
                while (query.Step())
                {
                    if (Math.Abs((captureTime - Moment(query.Text(0))).TotalSeconds) > 3.0) continue;
                    near = true;
                    break;
                }
            }
            if (!near) continue;
            DeleteBattleEvent(db, battleId, deleteHookLink: false);
            removed++;
        }
        return removed;
    }

    /// <summary>repair.py second loop / correlate.drop_city_captures: captures written seconds before a city fell.</summary>
    private static int RemoveCapturesNearCityFall(RecordWriteConnection db, long campaign)
    {
        var falls = new List<(long? Session, string Stamp, long? OldForce)>();
        using (var query = db.Prepare("""
            SELECT session_id,observed_at,old_force_id FROM events
            WHERE campaign_id=?1 AND kind='city_owner_changed'
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
                falls.Add((query.NullableInt64(0), query.Text(1) ?? "", query.NullableInt64(2)));
        }
        int removed = 0;
        foreach (var (session, stamp, oldForce) in falls)
        {
            if (session is null || oldForce is null) continue;
            DateTimeOffset reference = Moment(stamp);
            var candidates = new List<(long Id, string Stamp)>();
            using (var query = db.Prepare("""
                SELECT id,observed_at FROM battle_events
                WHERE campaign_id=?1 AND kind='capture' AND session_id=?2 AND old_force_id=?3
                """))
            {
                query.BindInt64(1, campaign);
                query.BindInt64(2, session.Value);
                query.BindInt64(3, oldForce.Value);
                while (query.Step()) candidates.Add((query.Int64(0), query.Text(1) ?? ""));
            }
            foreach (var (battleId, captureStamp) in candidates)
            {
                if (Math.Abs((Moment(captureStamp) - reference).TotalSeconds) > 3.0) continue;
                DeleteBattleEvent(db, battleId, deleteHookLink: true);
                removed++;
            }
        }
        return removed;
    }

    private static (int Assists, int FixedForces, int Rows) RepairSiege(RecordWriteConnection db, long campaign)
    {
        var personForces = ReadPersonForces(db, campaign);
        var events = new List<(long Id, string Stamp, long? City, long? Actor, long? NewForce, string Evidence)>();
        using (var query = db.Prepare("""
            SELECT id,observed_at,city_id,actor_id,new_force_id,evidence FROM battle_events
            WHERE campaign_id=?1 AND kind='city_fall' ORDER BY id
            """))
        {
            query.BindInt64(1, campaign);
            while (query.Step())
                events.Add((query.Int64(0), query.Text(1) ?? "", query.NullableInt64(2),
                    query.NullableInt64(3), query.NullableInt64(4), query.Text(5) ?? ""));
        }
        int assists = 0, fixedForces = 0;
        foreach (var (eventId, stamp, city, actor, newForce, evidence) in events)
        {
            long? targetForce = RepairForce(db, eventId, actor, newForce, evidence, personForces, ref fixedForces);
            if (actor is not > 0) continue;
            var assist = FindAssists(db, campaign, city, stamp, actor.Value, targetForce, personForces);
            ReplaceAssists(db, eventId, assist, ref assists);
        }
        return (assists, fixedForces, events.Count);
    }

    private static Dictionary<long, long> ReadPersonForces(RecordWriteConnection db, long campaign)
    {
        var personForces = new Dictionary<long, long>();
        if (HasTable(db, "person_forces"))
        {
            using var query = db.Prepare("SELECT person_id,force_id FROM person_forces WHERE campaign_id=?1");
            query.BindInt64(1, campaign);
            while (query.Step())
                if (query.NullableInt64(1) is long force) personForces[query.Int64(0)] = force;
        }
        return personForces;
    }

    private static long? RepairForce(RecordWriteConnection db, long eventId, long? actor, long? newForce,
        string evidence, Dictionary<long, long> personForces, ref int fixedForces)
    {
        long? targetForce = newForce;
        long? actorForce = actor is > 0 ? personForces.GetValueOrDefault(actor.Value) : null;
        if (actorForce is > 0 && (newForce is null || newForce == 0 ||
            evidence.StartsWith("siege_log_only", StringComparison.Ordinal)))
        {
            using var update = db.Prepare("UPDATE battle_events SET new_force_id=?1 WHERE id=?2");
            update.BindInt64(1, actorForce.Value);
            update.BindInt64(2, eventId);
            update.Step();
            targetForce = actorForce;
            fixedForces++;
        }
        return targetForce;
    }

    private static List<long> FindAssists(RecordWriteConnection db, long campaign, long? city, string stamp,
        long actor, long? targetForce, Dictionary<long, long> personForces)
    {
        var assist = new List<long>();
        using (var query = db.Prepare("""
            SELECT attacker_ids FROM siege_damage_observations
            WHERE campaign_id=?1 AND city_id=?2 AND kind IN ('soldier','durability')
              AND observed_at<=?3 ORDER BY id DESC LIMIT 5
            """))
        {
            query.BindInt64(1, campaign);
            if (city is null) query.BindNull(2); else query.BindInt64(2, city.Value);
            query.BindText(3, stamp);
            while (query.Step())
            {
                var ids = ParseIds(query.Text(0));
                if (!ids.Contains(actor)) continue;
                foreach (long other in ids)
                {
                    if (other == actor || assist.Contains(other)) continue;
                    if (targetForce is not null && personForces.GetValueOrDefault(other, -1) != targetForce.Value)
                        continue;
                    assist.Add(other);
                }
            }
        }
        return assist;
    }

    private static void ReplaceAssists(RecordWriteConnection db, long eventId, List<long> assist, ref int assists)
    {
        using (var delete = db.Prepare("""
            DELETE FROM battle_participants WHERE battle_event_id=?1 AND role='assisted_siege'
            """))
        {
            delete.BindInt64(1, eventId);
            delete.Step();
        }
        foreach (long person in assist)
        {
            using var insert = db.Prepare("""
                INSERT OR IGNORE INTO battle_participants(battle_event_id,person_id,role,source_log_id)
                VALUES (?1,?2,'assisted_siege',NULL)
                """);
            insert.BindInt64(1, eventId);
            insert.BindInt64(2, person);
            insert.Step();
            assists++;
        }
    }

    private static List<long> ParseIds(string? text)
    {
        var ids = new List<long>();
        foreach (string part in (text ?? "").Split(','))
        {
            string trimmed = part.Trim();
            if (trimmed.Length == 0) continue;
            // Python's str.isdigit() accepts only digits; keep the same rule.
            if (!trimmed.All(char.IsAsciiDigit)) continue;
            if (long.TryParse(trimmed, NumberStyles.None, CultureInfo.InvariantCulture, out long id))
                ids.Add(id);
        }
        return ids;
    }

    private static void DeleteBattleEvent(RecordWriteConnection db, long battleId, bool deleteHookLink)
    {
        using (var query = db.Prepare("DELETE FROM battle_units WHERE battle_event_id=?1"))
        {
            query.BindInt64(1, battleId);
            query.Step();
        }
        using (var query = db.Prepare("DELETE FROM battle_participants WHERE battle_event_id=?1"))
        {
            query.BindInt64(1, battleId);
            query.Step();
        }
        if (deleteHookLink && HasTable(db, "capture_hook_observations") &&
            HasColumn(db, "capture_hook_observations", "linked_battle_event_id"))
        {
            using var query = db.Prepare("DELETE FROM capture_hook_observations WHERE linked_battle_event_id=?1");
            query.BindInt64(1, battleId);
            query.Step();
        }
        using var delete = db.Prepare("DELETE FROM battle_events WHERE id=?1");
        delete.BindInt64(1, battleId);
        delete.Step();
    }

    private static bool HasTable(RecordWriteConnection db, string table)
    {
        using var query = db.Prepare("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?1 LIMIT 1");
        query.BindText(1, table);
        return query.Step();
    }

    private static bool HasColumn(RecordWriteConnection db, string table, string column)
    {
        using var query = db.Prepare($"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\")");
        while (query.Step())
            if (string.Equals(query.Text(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>correlate.moment: naive timestamps are treated as UTC.</summary>
    internal static DateTimeOffset Moment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return DateTimeOffset.UnixEpoch;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? parsed
            : DateTimeOffset.UnixEpoch;
    }
}
