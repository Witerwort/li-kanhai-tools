using System.Globalization;
using System.Buffers.Binary;
using System.IO.Compression;
using LiKanhaiTools.Native.Records.Capture.Correlators;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

/// <summary>Persists typed probe evidence and reconciles capture hooks after state derivation.</summary>
internal sealed class ProbeEventWriter(long campaignId, long sessionId, string databasePath)
{
    internal void Append(IReadOnlyList<ProbeEvent> events)
    {
        if (events.Count == 0) return;
        using var db = new SqliteConnection(databasePath);
        db.Exec("BEGIN IMMEDIATE");
        try
        {
            foreach (ProbeEvent item in events)
            {
                switch (item)
                {
                    case CaptureProbeEvent capture: InsertCapture(db, capture); break;
                    case DuelStartedProbeEvent started: InsertDuelStart(db, started); break;
                    case DuelResolvedProbeEvent resolved: InsertDuelResult(db, resolved); break;
                }
            }
            db.Exec("COMMIT");
        }
        catch
        {
            try { db.Exec("ROLLBACK"); } catch { }
            throw;
        }
    }

    internal IReadOnlyList<CaptureHookRecord> LoadRecentCaptureHooks(DateTimeOffset now)
    {
        var result = new List<CaptureHookRecord>();
        using var db = new SqliteConnection(databasePath);
        using var query = db.Prepare("SELECT id,session_id,victim_id,unit_leader_id,observed_at," +
            "linked_battle_event_id FROM capture_hook_observations WHERE campaign_id=?1 AND session_id=?2 " +
            "ORDER BY id DESC LIMIT 1000");
        query.Bind(1, campaignId);
        query.Bind(2, sessionId);
        while (query.ReadRow())
        {
            if (!DateTimeOffset.TryParse(query.ColumnText(4), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var stamp) ||
                Math.Abs((now - stamp).TotalMinutes) > 3) continue;
            result.Add(new CaptureHookRecord(query.ColumnInt64(0), query.ColumnInt64(1),
                checked((int)query.ColumnInt64(2)), checked((int)query.ColumnInt64(3)),
                null, stamp, query.ColumnInt64OrNull(5)));
        }
        return result;
    }

    /// <summary>Only a unique same-victim/same-process capture within 120 seconds may be linked.</summary>
    internal int ReconcileCaptures()
    {
        using var db = new SqliteConnection(databasePath);
        var pending = LoadPending(db);
        int linked = 0;
        foreach (var hook in pending)
        {
            if (FindUniqueBattle(db, hook) is not long battleId) continue;
            LinkCapture(db, hook, battleId);
            linked++;
        }
        return linked;
    }

    private readonly record struct PendingCapture(long HookId, int VictimId, int LeaderId, int Slot,
        int Pid, DateTimeOffset At, string Stamp);

    private List<PendingCapture> LoadPending(SqliteConnection db)
    {
        var pending = new List<PendingCapture>();
        using (var query = db.Prepare("SELECT id,victim_id,unit_leader_id,unit_slot,pid,observed_at " +
            "FROM capture_hook_observations WHERE campaign_id=?1 AND session_id=?2 " +
            "AND linked_battle_event_id IS NULL ORDER BY id DESC LIMIT 1000"))
        {
            query.Bind(1, campaignId);
            query.Bind(2, sessionId);
            while (query.ReadRow())
            {
                string stamp = query.ColumnText(5);
                if (!DateTimeOffset.TryParse(stamp, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var at)) continue;
                pending.Add(new PendingCapture(query.ColumnInt64(0), checked((int)query.ColumnInt64(1)),
                    checked((int)query.ColumnInt64(2)), checked((int)query.ColumnInt64(3)),
                    checked((int)query.ColumnInt64(4)), at, stamp));
            }
        }
        return pending;
    }

    private long? FindUniqueBattle(SqliteConnection db, PendingCapture hook)
    {
        var candidates = new List<long>();
        using (var find = db.Prepare("SELECT b.id,b.observed_at FROM battle_events b " +
            "JOIN sessions s ON s.id=b.session_id WHERE b.campaign_id=?1 AND b.kind='capture' " +
            "AND b.target_id=?2 AND s.pid=?3 AND (b.actor_id IS NULL OR b.actor_id=?4) " +
            "AND NOT EXISTS (SELECT 1 FROM capture_hook_observations h " +
            "WHERE h.linked_battle_event_id=b.id AND h.id<>?5) " +
            "ORDER BY b.id DESC LIMIT 50"))
        {
            find.Bind(1, campaignId);
            find.Bind(2, hook.VictimId);
            find.Bind(3, hook.Pid);
            find.Bind(4, hook.LeaderId);
            find.Bind(5, hook.HookId);
            while (find.ReadRow() && candidates.Count < 2)
            {
                if (DateTimeOffset.TryParse(find.ColumnText(1), CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var at) &&
                    Math.Abs((hook.At - at).TotalSeconds) <= 120)
                    candidates.Add(find.ColumnInt64(0));
            }
        }
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private void LinkCapture(SqliteConnection db, PendingCapture hook, long battleId)
    {
        db.Exec("BEGIN IMMEDIATE");
        try
        {
            LinkCaptor(db, hook, battleId);
            LinkUnit(db, hook, battleId, sessionId);
            db.Exec("COMMIT");
        }
        catch
        {
            try { db.Exec("ROLLBACK"); } catch { }
            throw;
        }
    }

    private void LinkCaptor(SqliteConnection db, PendingCapture hook, long battleId)
    {
        using (var update = db.Prepare("UPDATE battle_events SET actor_id=?1," +
            "evidence='capture_resolution_hook_plus_prisoner_state' " +
            "WHERE id=?2 AND campaign_id=?3 AND (actor_id IS NULL OR actor_id=?1)"))
        {
            update.Bind(1, hook.LeaderId);
            update.Bind(2, battleId);
            update.Bind(3, campaignId);
            update.Execute();
        }
        using (var update = db.Prepare("UPDATE capture_hook_observations " +
            "SET linked_battle_event_id=?1 WHERE id=?2 AND linked_battle_event_id IS NULL"))
        {
            update.Bind(1, battleId);
            update.Bind(2, hook.HookId);
            update.Execute();
        }
        using (var person = db.Prepare("INSERT OR IGNORE INTO battle_participants(" +
            "battle_event_id,person_id,role) VALUES (?1,?2,'captor')"))
        {
            person.Bind(1, battleId);
            person.Bind(2, hook.LeaderId);
            person.Execute();
        }
    }

    internal static void LinkCapturedUnit(SqliteConnection db, long campaign, long hookId, long battleId)
    {
        using var query = db.Prepare("SELECT session_id,unit_leader_id,unit_slot,observed_at FROM capture_hook_observations " +
            "WHERE id=?1 AND campaign_id=?2 AND linked_battle_event_id=?3 AND unit_slot IS NOT NULL");
        query.Bind(1, hookId);
        query.Bind(2, campaign);
        query.Bind(3, battleId);
        if (!query.ReadRow()) return;
        var hook = new PendingCapture(hookId, 0, (int)query.ColumnInt64(1), (int)query.ColumnInt64(2), 0,
            default, query.ColumnText(3));
        LinkUnit(db, hook, battleId, query.ColumnInt64(0));
    }

    private static void LinkUnit(SqliteConnection db, PendingCapture hook, long battleId, long sessionId)
    {
        // A recycled slot must not be linked to a different leader. The raw hook remains authoritative.
        long? unitObservation = null;
        using (var unit = db.Prepare("SELECT id,record_data FROM unit_observations WHERE session_id=?1 " +
            "AND slot=?2 AND observed_at<=?3 ORDER BY id DESC LIMIT 1"))
        {
            unit.Bind(1, sessionId);
            unit.Bind(2, hook.Slot);
            unit.Bind(3, hook.Stamp);
            if (unit.ReadRow() && UnitLeaderMatches(unit.ColumnBlob(1), hook.LeaderId))
                unitObservation = unit.ColumnInt64(0);
        }
        if (unitObservation is long observationId)
        {
            using var unit = db.Prepare("INSERT OR IGNORE INTO battle_units(" +
                "battle_event_id,unit_slot,leader_id,role,source_observation_id) " +
                "VALUES (?1,?2,?3,'captor_unit',?4)");
            unit.Bind(1, battleId);
            unit.Bind(2, hook.Slot);
            unit.Bind(3, hook.LeaderId);
            unit.Bind(4, observationId);
            unit.Execute();
        }
    }

    private static bool UnitLeaderMatches(byte[]? stored, int leaderId)
    {
        if (stored is null || stored.Length < 4) return false;
        if (stored.Length == 11 && stored.AsSpan(0, 3).SequenceEqual("WU2"u8))
            return BinaryPrimitives.ReadUInt16LittleEndian(stored.AsSpan(3)) == leaderId;
        byte[] raw;
        if (stored.AsSpan(0, 3).SequenceEqual("WZ1"u8))
        {
            using var compressed = new MemoryStream(stored, 3, stored.Length - 3);
            using var decompressor = new ZLibStream(compressed, CompressionMode.Decompress);
            using var output = new MemoryStream();
            decompressor.CopyTo(output);
            raw = output.ToArray();
        }
        else raw = stored;
        return raw.Length == 0x200 &&
            BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x12, 2)) == leaderId;
    }

    private void InsertCapture(SqliteConnection db, CaptureProbeEvent e)
    {
        using var insert = db.Prepare("INSERT OR IGNORE INTO capture_hook_observations(" +
            "campaign_id,session_id,observed_at,victim_id,unit_leader_id,unit_slot," +
            "person_pointer,unit_pointer,pid,source_key) VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10)");
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, e.ObservedAtText);
        insert.Bind(4, e.VictimId);
        insert.Bind(5, e.UnitLeaderId);
        insert.Bind(6, e.UnitSlot);
        insert.Bind(7, $"0x{e.PersonPointer:X}");
        insert.Bind(8, $"0x{e.UnitPointer:X}");
        insert.Bind(9, e.GamePid);
        insert.Bind(10, e.SourceKey);
        insert.Execute();
    }

    private void InsertDuelStart(SqliteConnection db, DuelStartedProbeEvent e)
    {
        using var insert = db.Prepare("INSERT OR IGNORE INTO duel_hook_observations(" +
            "campaign_id,session_id,observed_at,first_id,second_id,first_pointer,second_pointer," +
            "pid,source_key) VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9)");
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, e.ObservedAtText);
        insert.Bind(4, e.FirstId);
        insert.Bind(5, e.SecondId);
        insert.Bind(6, $"0x{e.FirstPointer:X}");
        insert.Bind(7, $"0x{e.SecondPointer:X}");
        insert.Bind(8, e.GamePid);
        insert.Bind(9, e.SourceKey);
        insert.Execute();
    }

    private void InsertDuelResult(SqliteConnection db, DuelResolvedProbeEvent e)
    {
        InsertDuelObservation(db, e);
        if (e.WinnerId is not int winner || e.LoserId is not int loser) return;
        long? linked;
        using (var query = db.Prepare("SELECT linked_battle_event_id FROM duel_resolution_observations " +
            "WHERE source_key=?1 LIMIT 1"))
        {
            query.Bind(1, e.SourceKey);
            linked = query.ReadRow() ? query.ColumnInt64OrNull(0) : null;
        }
        if (linked is not null) return;
        // A second start/resolution pair, even for the same officers seconds later, may be a
        // genuine rematch. Deduplicate only the exact source_key above, never by time/pair.
        using (var battle = db.Prepare("INSERT INTO battle_events(" +
            "campaign_id,session_id,observed_at,kind,actor_id,target_id,evidence) " +
            "VALUES (?1,?2,?3,'duel',?4,?5,'duel_result_flags_and_hp_hook')"))
        {
            battle.Bind(1, campaignId);
            battle.Bind(2, sessionId);
            battle.Bind(3, e.ObservedAtText);
            battle.Bind(4, winner);
            battle.Bind(5, loser);
            battle.Execute();
        }
        long battleId = db.ScalarLong("SELECT last_insert_rowid()");
        using var update = db.Prepare("UPDATE duel_resolution_observations " +
            "SET linked_battle_event_id=?1 WHERE source_key=?2 AND linked_battle_event_id IS NULL");
        update.Bind(1, battleId);
        update.Bind(2, e.SourceKey);
        update.Execute();
    }

    private void InsertDuelObservation(SqliteConnection db, DuelResolvedProbeEvent e)
    {
        using (var insert = db.Prepare("INSERT OR IGNORE INTO duel_resolution_observations(" +
            "campaign_id,session_id,observed_at,first_id,second_id,winner_id,loser_id," +
            "first_result,second_result,first_hp,second_hp,pid,source_key) " +
            "VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10,?11,?12,?13)"))
        {
            insert.Bind(1, campaignId);
            insert.Bind(2, sessionId);
            insert.Bind(3, e.ObservedAtText);
            insert.Bind(4, e.FirstId);
            insert.Bind(5, e.SecondId);
            insert.BindNullable(6, e.WinnerId);
            insert.BindNullable(7, e.LoserId);
            insert.Bind(8, e.FirstResult);
            insert.Bind(9, e.SecondResult);
            insert.Bind(10, e.FirstHp);
            insert.Bind(11, e.SecondHp);
            insert.Bind(12, e.GamePid);
            insert.Bind(13, e.SourceKey);
            insert.Execute();
        }
    }
}
