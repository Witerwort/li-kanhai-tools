using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Records.Engine;

/// <summary>
/// Writes a completed offline decision into the existing recorder schema. It does not create
/// campaigns, sessions, or tables, attach to a game, or award battle credit. One transaction
/// covers a whole decision. The same source token can be retried without duplicate events.
/// </summary>
internal sealed class OfflineEventWriter(string databasePath)
{
    private readonly string _databasePath = Path.GetFullPath(databasePath);

    public bool WriteCityFall(long campaignId, CityOwnerEvidence owner, SiegeFallDecision decision)
    {
        ValidateFall(campaignId, owner, decision);
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("Existing recorder database is required", _databasePath);
        using var db = new WriteConnection(_databasePath);
        db.Exec("BEGIN IMMEDIATE");
        try
        {
            using (var insert = db.Prepare("""
                INSERT OR IGNORE INTO battle_events(campaign_id,session_id,observed_at,kind,
                    city_id,actor_id,old_force_id,new_force_id,evidence,source_state_event_id)
                VALUES (?1,?2,?3,'city_fall',?4,?5,?6,?7,'city_state_plus_named_suppression_log',?8)
                """))
            {
                insert.Bind(1, campaignId);
                insert.Bind(2, owner.SessionId);
                insert.Bind(3, owner.ObservedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"));
                insert.Bind(4, owner.CityId);
                insert.BindNullable(5, decision.ActorId);
                insert.BindNullable(6, owner.OldForceId);
                insert.Bind(7, owner.NewForceId!.Value);
                insert.Bind(8, owner.EventId);
                insert.Execute();
            }
            bool created = db.Changes > 0;
            long battleId;
            using (var find = db.Prepare("""
                SELECT id FROM battle_events WHERE campaign_id=?1 AND kind='city_fall'
                  AND source_state_event_id=?2 LIMIT 1
                """))
            {
                find.Bind(1, campaignId);
                find.Bind(2, owner.EventId);
                battleId = find.ReadInt64() ?? throw new InvalidOperationException("City fall event not found after write");
            }
            AddParticipants(db, battleId, decision);
            db.Exec("COMMIT");
            return created;
        }
        catch
        {
            try { db.Exec("ROLLBACK"); } catch { }
            throw;
        }
    }

    public int Write(long campaignId, long sessionId, string sourceToken,
        DateTimeOffset observedAt, SnapshotDecision decision)
    {
        if (campaignId <= 0 || sessionId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        if (string.IsNullOrWhiteSpace(sourceToken)) throw new ArgumentException("Source token is required", nameof(sourceToken));
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("Existing recorder database is required", _databasePath);
        using var db = new WriteConnection(_databasePath);
        db.Exec("BEGIN IMMEDIATE");
        try
        {
            string stamp = observedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffzzz");
            int inserted = decision.PossibleSaveBoundary
                ? InsertBoundary(db, campaignId, sessionId, stamp, decision)
                : InsertStatusChanges(db, campaignId, sessionId, sourceToken, stamp, decision);
            db.Exec("COMMIT");
            return inserted;
        }
        catch
        {
            try { db.Exec("ROLLBACK"); } catch { /* preserve original error */ }
            throw;
        }
    }

    private static void ValidateFall(long campaignId, CityOwnerEvidence owner, SiegeFallDecision decision)
    {
        if (campaignId <= 0 || owner.SessionId <= 0 || owner.EventId <= 0 ||
            owner.NewForceId is null || decision.OwnerEventId != owner.EventId ||
            decision.CityId != owner.CityId || decision.NamedParticipants.Count == 0)
            throw new ArgumentException("Incomplete city fall evidence");
    }

    private static void AddParticipants(WriteConnection db, long battleId, SiegeFallDecision decision)
    {
        using (var participant = db.Prepare("""
            INSERT OR IGNORE INTO battle_participants(battle_event_id,person_id,role,source_log_id)
            VALUES (?1,?2,'logged_suppressor',?3)
            """))
        {
            foreach (var (personId, logId) in decision.NamedParticipants)
            {
                participant.Reset();
                participant.Bind(1, battleId);
                participant.Bind(2, personId);
                participant.Bind(3, logId);
                participant.Execute();
            }
        }
    }

    private static int InsertBoundary(WriteConnection db, long campaignId, long sessionId, string stamp,
        SnapshotDecision decision)
    {
        using var insert = db.Prepare("""
            INSERT INTO possible_save_boundaries(campaign_id,session_id,observed_at,
                changed_cities,changed_people,before_fingerprint,after_fingerprint)
            SELECT ?1,?2,?3,?4,?5,?6,?7
            WHERE NOT EXISTS (SELECT 1 FROM possible_save_boundaries
                WHERE campaign_id=?1 AND session_id=?2 AND before_fingerprint=?6
                  AND after_fingerprint=?7)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, stamp);
        insert.Bind(4, decision.ChangedCities);
        insert.Bind(5, decision.ChangedPersonStatuses);
        insert.Bind(6, decision.BeforeFingerprint ?? throw new ArgumentException("Missing before fingerprint"));
        insert.Bind(7, decision.AfterFingerprint ?? throw new ArgumentException("Missing after fingerprint"));
        insert.Execute();
        return db.Changes;
    }

    private static int InsertStatusChanges(WriteConnection db, long campaignId, long sessionId, string sourceToken,
        string stamp, SnapshotDecision decision)
    {
        int inserted = 0;
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO events(campaign_id,session_id,observed_at,kind,certainty,
                person_id,old_force_id,new_force_id,old_status,new_status,details_json,source_key)
            VALUES (?1,?2,?3,'person_status_changed','state_only',?4,?5,?6,?7,?8,'{}',?9)
            """);
        foreach (var change in decision.StatusChanges)
        {
            insert.Reset();
            insert.Bind(1, campaignId);
            insert.Bind(2, sessionId);
            insert.Bind(3, stamp);
            insert.Bind(4, change.PersonId);
            insert.Bind(5, change.OldForceId);
            insert.Bind(6, change.NewForceId);
            insert.Bind(7, change.OldStatus);
            insert.Bind(8, change.NewStatus);
            insert.Bind(9, $"native-status:{sessionId}:{sourceToken}:{change.PersonId}");
            insert.Execute();
            inserted += db.Changes;
        }
        return inserted;
    }

    /// <summary>
    /// Persist a capture already classified by CaptureAttribution. City captives and repeats
    /// are intentionally skipped. Hook observation back-linking remains with the future probe.
    /// </summary>
    public bool WriteCapture(long campaignId, PrisonerStatusEvidence status,
        CaptureAttributionResult attribution)
    {
        if (campaignId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        if (attribution.Kind != CaptureAttributionKind.Capture) return false;
        if (!File.Exists(_databasePath)) throw new FileNotFoundException("Existing recorder database is required", _databasePath);
        using var db = new WriteConnection(_databasePath);
        using var insert = db.Prepare("""
            INSERT OR IGNORE INTO battle_events(campaign_id,session_id,observed_at,kind,city_id,
                target_id,actor_id,old_force_id,new_force_id,evidence,source_state_event_id)
            VALUES (?1,?2,?3,'capture',NULL,?4,?5,?6,?7,?8,?9)
            """);
        insert.Bind(1, campaignId);
        insert.Bind(2, status.SessionId);
        insert.Bind(3, status.ObservedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffzzz"));
        insert.Bind(4, status.PersonId);
        insert.BindNullable(5, attribution.CaptorId);
        insert.BindNullable(6, status.OldForceId);
        insert.BindNullable(7, status.NewForceId);
        insert.Bind(8, attribution.Evidence ?? throw new ArgumentException("Missing evidence", nameof(attribution)));
        insert.Bind(9, status.StateEventId);
        insert.Execute();
        return db.Changes == 1;
    }

    private sealed class WriteConnection : IDisposable
    {
        private IntPtr _db;
        internal int Changes => sqlite3_changes(_db);

        public WriteConnection(string path)
        {
            int code = sqlite3_open_v2(Utf8(path), out _db, 0x00000002, IntPtr.Zero);
            if (code != 0)
            {
                string detail = Error();
                Dispose();
                throw new InvalidOperationException($"SQLite open {code}: {detail}");
            }
            sqlite3_busy_timeout(_db, 3000);
        }

        internal void Exec(string sql)
        {
            int code = sqlite3_exec(_db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out var error);
            if (code == 0) return;
            string detail = error == IntPtr.Zero ? Error() : Marshal.PtrToStringUTF8(error) ?? Error();
            if (error != IntPtr.Zero) sqlite3_free(error);
            throw new InvalidOperationException($"SQLite exec {code}: {detail}");
        }

        internal WriteStatement Prepare(string sql)
        {
            int code = sqlite3_prepare_v2(_db, Utf8(sql), -1, out var statement, IntPtr.Zero);
            if (code != 0) throw new InvalidOperationException($"SQLite prepare {code}: {Error()}");
            return new WriteStatement(this, statement);
        }

        internal void Check(int code, string action)
        {
            if (code != 0) throw new InvalidOperationException($"SQLite {action} {code}: {Error()}");
        }

        private string Error() => _db == IntPtr.Zero ? "no database handle" :
            Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)) ?? "unknown error";

        public void Dispose()
        {
            if (_db == IntPtr.Zero) return;
            sqlite3_close(_db);
            _db = IntPtr.Zero;
        }
    }

    private sealed class WriteStatement(WriteConnection db, IntPtr statement) : IDisposable
    {
        private IntPtr _statement = statement;
        internal void Bind(int index, long value) => db.Check(sqlite3_bind_int64(_statement, index, value), "bind");
        internal void BindNullable(int index, long? value)
        {
            if (value is long number) Bind(index, number);
            else db.Check(sqlite3_bind_null(_statement, index), "bind null");
        }
        internal void Bind(int index, string value)
        {
            byte[] bytes = Utf8(value);
            db.Check(sqlite3_bind_text(_statement, index, bytes, bytes.Length - 1, new IntPtr(-1)), "bind");
        }
        internal void Execute()
        {
            int code = sqlite3_step(_statement);
            if (code != 101) db.Check(code, "step");
        }
        internal long? ReadInt64()
        {
            int code = sqlite3_step(_statement);
            if (code == 101) return null;
            if (code != 100) { db.Check(code, "read"); return null; }
            return sqlite3_column_int64(_statement, 0);
        }
        internal void Reset()
        {
            db.Check(sqlite3_reset(_statement), "reset");
            db.Check(sqlite3_clear_bindings(_statement), "clear bindings");
        }
        public void Dispose()
        {
            if (_statement == IntPtr.Zero) return;
            sqlite3_finalize(_statement);
            _statement = IntPtr.Zero;
        }
    }

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr memory);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_changes(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_null(IntPtr statement, int index);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_reset(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_clear_bindings(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);
}
