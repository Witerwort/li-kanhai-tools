using System.Runtime.InteropServices;
using System.Text;
using System.Buffers.Binary;
using LiKanhaiTools.Native.Records.Engine;

static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");
static void Check(bool okay, string name) { if (!okay) throw new Exception("FAIL: " + name); }

var baseline = new GameSnapshot(new Dictionary<int, int> { [1] = 2, [2] = 2 },
    new Dictionary<int, PersonSnapshot> { [100] = new(2, 4), [101] = new(2, 4) });
Check(baseline.Fingerprint() == "a668642b5becb4b03873ca97073c20a47c1e1dab8dfc4a1cf0ebefceddf73355",
    "Python records.py fingerprint parity");
var current = new GameSnapshot(new Dictionary<int, int> { [1] = 3, [2] = 2 },
    new Dictionary<int, PersonSnapshot> { [100] = new(3, 6), [101] = new(2, 4), [102] = new(2, 4) });
var decision = SnapshotDiffEngine.Evaluate(baseline, current);
Check(!decision.PossibleSaveBoundary && decision.ChangedCities == 1 &&
      decision.ChangedPersonStatuses == 2 && decision.ChangedPersonForces == 1,
    "normal change counts include newly observed person");
Check(decision.StatusChanges.Count == 1 && decision.StatusChanges[0] == new PersonStatusChange(100, 2, 3, 4, 6),
    "status transition only, without inferred city event or actor");
Check(SnapshotDiffEngine.Evaluate(baseline, baseline).StatusChanges.Count == 0, "stable snapshot");

var largeBefore = new GameSnapshot(Enumerable.Range(1, 12).ToDictionary(x => x, _ => 1),
    Enumerable.Range(1, 102).ToDictionary(x => x, _ => new PersonSnapshot(1, 4)));
var largeAfter = new GameSnapshot(Enumerable.Range(1, 12).ToDictionary(x => x, _ => 2),
    Enumerable.Range(1, 102).ToDictionary(x => x, _ => new PersonSnapshot(2, 6)));
var boundary = SnapshotDiffEngine.Evaluate(largeBefore, largeAfter);
Check(boundary.PossibleSaveBoundary && boundary.ChangedCities == 12 && boundary.ChangedPersonStatuses == 102
    && boundary.StatusChanges.Count == 0 && boundary.BeforeFingerprint is not null,
    "save boundary suppresses status events");
var forceOnly = new GameSnapshot(largeBefore.Cities,
    Enumerable.Range(1, 102).ToDictionary(x => x, _ => new PersonSnapshot(2, 4)));
Check(!SnapshotDiffEngine.Evaluate(largeBefore, forceOnly).PossibleSaveBoundary &&
      SnapshotDiffEngine.Evaluate(largeBefore, forceOnly).ChangedPersonForces == 102,
    "large force change alone is not a save boundary");

var when = new DateTimeOffset(2026, 11, 6, 2, 0, 0, TimeSpan.Zero);
var prisoner = new PrisonerStatusEvidence(12, 5, 100, 2, 3, when, 4, 6);
var hook = new CaptureHookEvidence(100, 101, 3, when);
var fall = new CityOwnerEvidence(44, 5, 1, 2, 3, when.AddSeconds(2));
Check(CaptureAttribution.Evaluate(prisoner, hook, [fall], false).Kind == CaptureAttributionKind.CityCaptive,
    "city captives excluded even when matched hook belongs to conquering force");
var match = CaptureAttribution.Evaluate(prisoner, hook, [], false);
Check(match.Kind == CaptureAttributionKind.Capture && match.CaptorId == 101 && match.Evidence == "capture_hook",
    "verified hook attributes a capture");
var unknown = CaptureAttribution.Evaluate(prisoner, null, [], false);
Check(unknown.Kind == CaptureAttributionKind.Capture && unknown.CaptorId is null &&
    unknown.Evidence == "person_entered_prisoner_status_captor_unknown", "unknown captor preserved");
Check(CaptureAttribution.Evaluate(prisoner, null, [], true).Kind == CaptureAttributionKind.RecentDuplicate,
    "repeat prisoner transition suppressed");
Check(CaptureAttribution.Evaluate(prisoner with { NewStatus = 4 }, hook, [], false).Kind ==
    CaptureAttributionKind.NotPrisonerTransition, "non-prisoner status ignored");

var siege = SiegeLogAttribution.Parse("^FF曹操势力军的张辽队压制了洛阳。", "00121a");
Check(siege == new ParsedSiegeLog("张辽", "洛阳", "曹操", 0x1A), "siege log style and force parsing");
Check(SiegeLogAttribution.Parse("张辽占领洛阳", "00121a") is null &&
    SiegeLogAttribution.Parse("曹操军的张辽队压制了洛阳", "xx") is null,
    "unverified siege text rejected");
var owner = new CityOwnerEvidence(45, 5, 1, 2, 26, when);
var siegeLogs = new List<SiegeLogEvidence>
{
    new(70, 5, when.AddSeconds(1), "曹操军的张辽队压制了洛阳。", "00121a"),
    new(71, 6, when.AddSeconds(1), "曹操军的张飞队压制了洛阳。", "00121a"),
    new(72, 5, when.AddSeconds(4), "曹操军的张飞队压制了洛阳。", "00121a"),
};
var forces = new Dictionary<string, int> { ["曹操"] = 26 };
var names = new Dictionary<string, IReadOnlyList<int>> { ["张辽"] = [100], ["张飞"] = [101] };
var siegeDecision = SiegeLogAttribution.Match(owner, "洛阳", siegeLogs, forces, names);
Check(siegeDecision?.ActorId == 100 && siegeDecision.NamedParticipants[100] == 70,
    "same session, city, force and 3-second window required for city fall");
siegeLogs.Add(new(73, 5, when.AddSeconds(2), "曹操军的张飞队压制了洛阳。", "00121a"));
Check(SiegeLogAttribution.Match(owner, "洛阳", siegeLogs, forces, names)?.ActorId is null,
    "multiple named suppressors keep actor unknown");
Check(SiegeLogAttribution.Match(owner, "洛阳", siegeLogs, forces,
    new Dictionary<string, IReadOnlyList<int>> { ["张辽"] = [100, 200], ["张飞"] = [101] })?.ActorId == 101,
    "duplicate person names are never assigned to a named suppressor");

var memory = new FixtureMemory();
const ulong root = 0x100000, personsAddress = 0x200000, citiesAddress = 0x300000,
    corpsAddress = 0x400000, unitsAddress = 0x500000, logsAddress = 0x600000,
    unitVtable = 0x123456789ABC, logVtable = 0x987654321000;
var layout = new RecorderMemoryLayout();
memory.PutU64(root + 0x148, personsAddress);

var logPointers = new byte[2001 * 8];
for (int slot = 0; slot < 2001; slot++)
    BinaryPrimitives.WriteUInt64LittleEndian(logPointers.AsSpan(slot * 8), logsAddress + (ulong)(slot * 0x140));
memory.Put(root + 0x795B8, logPointers);
var logBytes = new byte[2001 * 0x140];
BinaryPrimitives.WriteUInt64LittleEndian(logBytes, logVtable);
Encoding.Unicode.GetBytes("洛阳压制").CopyTo(logBytes.AsSpan(0x140 + 0x14));
Encoding.Unicode.GetBytes("张辽").CopyTo(logBytes.AsSpan(0x140 + 0x8A));
logBytes[0x140 + 0x10] = 0x12;
logBytes[0x140 + 0x82] = 0x34;
logBytes[0x140 + 0x134] = 0x56;
memory.Put(logsAddress, logBytes);
var logs = MemorySnapshotDecoder.ReadGameLogs(memory, root, logVtable);
Check(logs.Count == 2001 && logs[1].FirstText == "洛阳压制" && logs[1].SecondText == "张辽"
    && logs[1].CodesHex.StartsWith("1200000034") && logs[1].CodesHex.EndsWith("560000000000"),
    "CLogData text and evidence code decoding");
logPointers.AsSpan(1000 * 8, 8).Clear();
memory.Put(root + 0x795B8, logPointers);
try { MemorySnapshotDecoder.ReadGameLogs(memory, root, logVtable); throw new Exception("log pointer guard missed"); }
catch (InvalidDataException) { }
memory.PutU64(root + 0xDAA8, citiesAddress);
memory.PutU64(root + 0xDE40, corpsAddress);
var cityBytes = new byte[(layout.CityCount + 1) * layout.CityStride];
for (int id = 1; id <= layout.CityCount; id++)
{
    int offset = id * layout.CityStride;
    BinaryPrimitives.WriteUInt16LittleEndian(cityBytes.AsSpan(offset + 0x4E), (ushort)id);
    BinaryPrimitives.WriteUInt16LittleEndian(cityBytes.AsSpan(offset + 0x30), 1);
}
memory.Put(citiesAddress, cityBytes);
var peopleBytes = new byte[(layout.PersonCount + 1) * layout.PersonStride];
for (int slot = 1; slot <= 120; slot++)
{
    int offset = slot * layout.PersonStride;
    BinaryPrimitives.WriteUInt16LittleEndian(peopleBytes.AsSpan(offset + 0x10), (ushort)(slot + 99));
    peopleBytes[offset + layout.PersonStatusOffset - 6] = 1;
    peopleBytes[offset + layout.PersonStatusOffset] = 4;
}
Encoding.Unicode.GetBytes("张").CopyTo(peopleBytes.AsSpan(layout.PersonStride + 0x12));
Encoding.Unicode.GetBytes("辽").CopyTo(peopleBytes.AsSpan(layout.PersonStride + 0x24));
memory.Put(personsAddress, peopleBytes);
var corpsBytes = new byte[layout.CorpsCount * layout.CorpsStride];
corpsBytes[layout.CorpsStride + 0x10] = 7;
memory.Put(corpsAddress, corpsBytes);
var gatesBytes = new byte[10 * 0xC0];
BinaryPrimitives.WriteUInt16LittleEndian(gatesBytes.AsSpan(0x4E), 52);
BinaryPrimitives.WriteUInt16LittleEndian(gatesBytes.AsSpan(0x30), 1);
memory.Put(citiesAddress + 0xD410, gatesBytes);
var decoded = MemorySnapshotDecoder.ReadStableSnapshot(memory, root);
Check(decoded.Snapshot.Cities.Count == 52 && decoded.Snapshot.Cities[1] == 7 &&
    decoded.Snapshot.Cities[52] == 7 && decoded.Snapshot.People.Count == 120 &&
    decoded.Snapshot.People[100] == new PersonSnapshot(7, 4) && decoded.PersonNames[100] == "张辽",
    "city, gate, corps to force, person status and UTF-16 decoding");
memory.PutU64(root + 0x148, 0);
try { MemorySnapshotDecoder.ReadSnapshot(memory, root); throw new Exception("root pointer guard missed"); }
catch (InvalidDataException) { }
memory.PutU64(root + 0x148, personsAddress);

var unitPointers = new byte[501 * 8];
for (int i = 0; i < 501; i++)
    BinaryPrimitives.WriteUInt64LittleEndian(unitPointers.AsSpan(i * 8), unitsAddress + (ulong)(i * 0x200));
memory.Put(root + 0x7DF60, unitPointers);
var unitBytes = new byte[501 * 0x200];
for (int i = 0; i < 501; i++)
    BinaryPrimitives.WriteUInt64LittleEndian(unitBytes.AsSpan(i * 0x200), unitVtable);
unitBytes[0x200 + 0x10] = 1;
BinaryPrimitives.WriteUInt16LittleEndian(unitBytes.AsSpan(0x200 + 0x12), 100);
BinaryPrimitives.WriteUInt16LittleEndian(unitBytes.AsSpan(0x200 + 0x38), 5);
BinaryPrimitives.WriteUInt16LittleEndian(unitBytes.AsSpan(0x200 + 0x3A), 52);
unitBytes[2 * 0x200 + 0x10] = 1;
BinaryPrimitives.WriteUInt16LittleEndian(unitBytes.AsSpan(2 * 0x200 + 0x12), 101);
BinaryPrimitives.WriteUInt16LittleEndian(unitBytes.AsSpan(2 * 0x200 + 0x38), 27);
BinaryPrimitives.WriteUInt16LittleEndian(unitBytes.AsSpan(2 * 0x200 + 0x3A), 1);
memory.Put(unitsAddress, unitBytes);
var units = MemorySnapshotDecoder.ReadActiveUnits(memory, root, unitVtable);
Check(units.Count == 2 && MemorySnapshotDecoder.DecodeUnitTarget(units[1], units)?.TargetId == 52
    && MemorySnapshotDecoder.DecodeUnitTarget(units[2], units)?.TargetLeaderId == 100,
    "active unit array and observed city/unit target types");
unitPointers.AsSpan(250 * 8, 8).Clear();
memory.Put(root + 0x7DF60, unitPointers);
try { MemorySnapshotDecoder.ReadActiveUnits(memory, root, unitVtable); throw new Exception("pointer continuity guard missed"); }
catch (InvalidDataException) { }
Console.WriteLine("PASS: injectable memory snapshot and army unit decoder with guard checks");

string file = Path.Combine(Path.GetTempPath(), "kanhai-offline-engine-" + Guid.NewGuid().ToString("N") + ".sqlite3");
try
{
    Check(sqlite3_open_v2(Utf8(file), out IntPtr db, 6, IntPtr.Zero) == 0, "create DB");
    try
    {
        const string sql = "CREATE TABLE events(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,"
            + "observed_at TEXT,kind TEXT,certainty TEXT,person_id INTEGER,actor_id INTEGER,"
            + "old_force_id INTEGER,new_force_id INTEGER,old_status INTEGER,new_status INTEGER,"
            + "details_json TEXT,source_key TEXT,UNIQUE(campaign_id,source_key));"
            + "CREATE TABLE possible_save_boundaries(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,"
            + "observed_at TEXT,changed_cities INTEGER,changed_people INTEGER,before_fingerprint TEXT,after_fingerprint TEXT);"
            + "CREATE TABLE battle_events(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,"
            + "observed_at TEXT,kind TEXT,city_id INTEGER,target_id INTEGER,actor_id INTEGER,"
            + "old_force_id INTEGER,new_force_id INTEGER,evidence TEXT,source_state_event_id INTEGER UNIQUE);"
            + "CREATE TABLE battle_participants(battle_event_id INTEGER,person_id INTEGER,role TEXT,"
            + "source_log_id INTEGER,PRIMARY KEY(battle_event_id,person_id,role));";
        Check(sqlite3_exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out _) == 0, "create schema");
    }
    finally { sqlite3_close(db); }
    var writer = new OfflineEventWriter(file);
    var at = new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.FromHours(8));
    Check(writer.Write(2, 5, "seq-1", at, decision) == 1, "write status event");
    Check(writer.Write(2, 5, "seq-1", at, decision) == 0, "idempotent status retry");
    Check(writer.Write(2, 5, "seq-boundary", at, boundary) == 1, "write possible save boundary");
    Check(writer.Write(2, 5, "seq-boundary", at, boundary) == 0, "idempotent boundary retry");
    Check(writer.WriteCapture(2, prisoner, match), "write verified capture");
    Check(!writer.WriteCapture(2, prisoner, match), "capture source-state idempotence");
    Check(!writer.WriteCapture(2, prisoner, CaptureAttribution.Evaluate(prisoner, hook, [fall], false)),
        "city captive not written as capture");
    Check(writer.WriteCityFall(2, owner, siegeDecision!), "write named city fall");
    Check(!writer.WriteCityFall(2, owner, siegeDecision!), "city fall source-state idempotence");
    Check(sqlite3_open_v2(Utf8(file), out db, 1, IntPtr.Zero) == 0, "read DB");
    try
    {
        Check(Scalar(db, "SELECT COUNT(*) FROM events") == 1, "exactly one event");
        Check(Scalar(db, "SELECT COUNT(*) FROM events WHERE actor_id IS NULL AND certainty='state_only' "
            + "AND old_status=4 AND new_status=6 AND person_id=100") == 1, "no inferred captor");
        Check(Scalar(db, "SELECT COUNT(*) FROM possible_save_boundaries WHERE changed_cities=12 "
            + "AND changed_people=102") == 1, "save boundary persistence");
        Check(Scalar(db, "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND target_id=100 "
            + "AND actor_id=101 AND evidence='capture_hook'") == 1, "capture attribution persistence");
        Check(Scalar(db, "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall' AND city_id=1 "
            + "AND actor_id=100 AND source_state_event_id=45") == 1, "city fall persistence");
        Check(Scalar(db, "SELECT COUNT(*) FROM battle_participants WHERE person_id=100 "
            + "AND role='logged_suppressor' AND source_log_id=70") == 1, "named suppression log linked");
    }
    finally { sqlite3_close(db); }
    Console.WriteLine("PASS: Python fingerprint, snapshot diff, boundary gate, SQLite persistence, retry dedupe");
}
finally { File.Delete(file); }

static long Scalar(IntPtr db, string sql)
{
    Check(sqlite3_prepare_v2(db, Utf8(sql), -1, out IntPtr statement, IntPtr.Zero) == 0, "prepare scalar");
    try { Check(sqlite3_step(statement) == 100, "scalar step"); return sqlite3_column_int64(statement, 0); }
    finally { sqlite3_finalize(statement); }
}

[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_close(IntPtr db);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr error);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr statement, IntPtr tail);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_step(IntPtr statement);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern long sqlite3_column_int64(IntPtr statement, int column);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_finalize(IntPtr statement);

sealed class FixtureMemory : IGameMemorySource
{
    private readonly Dictionary<ulong, byte[]> _regions = new();
    public void Put(ulong address, byte[] data) => _regions[address] = data.ToArray();
    public void PutU64(ulong address, ulong value)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(data, value);
        Put(address, data);
    }
    public byte[] Read(ulong address, int length)
    {
        foreach (var (start, data) in _regions)
        {
            if (address >= start && address + (ulong)length <= start + (ulong)data.Length)
                return data.AsSpan((int)(address - start), length).ToArray();
        }
        throw new IOException($"Unmapped fixture memory 0x{address:X}+0x{length:X}");
    }
}
