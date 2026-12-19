using System.Globalization;
using System.IO.Compression;
using LiKanhaiTools.Native.Records.Capture.Correlators;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>
/// Persists the evidence which the old recorder kept in observation tables. State is advanced
/// only after COMMIT, so a busy database can retry the same frame without losing an event.
/// </summary>
internal sealed class CaptureObservationWriter(long campaignId, long sessionId, string databasePath)
{
    private readonly Dictionary<int, RawUnitRecord> _units = [];
    private readonly Dictionary<int, (int Force, int Soldiers, int? Durability, int? Governor)> _cities = [];
    private readonly List<UnitObservationRecord> _recentUnits = [];
    private readonly List<SiegeDamageRecord> _recentDamage = [];
    private long _unitSequence;
    private long _citySequence;
    private ulong _lastDamageCounter;
    private bool _hasDamageBaseline;
    private int _damageGeneration;
    private int _saveEpoch;

    public CaptureObservationBatch WriteFrame(CaptureEvidenceFrame frame, bool saveBoundary = false)
    {
        if (campaignId <= 0 || sessionId <= 0) throw new InvalidOperationException("观测写入缺少存档或会话 ID");
        ArgumentNullException.ThrowIfNull(frame);
        var units = PlanUnits(frame, saveBoundary);
        var cities = PlanCities(frame, saveBoundary);
        var damage = PlanDamage(frame, saveBoundary);
        long unitSequence = _unitSequence;
        long citySequence = _citySequence;
        var addedUnits = new List<UnitObservationRecord>();
        var addedDamage = new List<SiegeDamageRecord>();
        if (units.Changed.Length > 0 || cities.Changed.Length > 0 || damage.Added.Length > 0)
        {
            using var db = new SqliteConnection(databasePath);
            db.Exec("BEGIN IMMEDIATE");
            try
            {
                WriteUnits(db, frame, units, ref unitSequence, addedUnits);
                WriteCities(db, frame, cities.Changed, ref citySequence);
                WriteDamage(db, frame, damage, addedDamage);
                db.Exec("COMMIT");
            }
            catch
            {
                try { db.Exec("ROLLBACK"); } catch { }
                throw;
            }
        }

        _unitSequence = unitSequence;
        _citySequence = citySequence;
        RememberFrame(frame, saveBoundary, units.Next, cities.Next, damage);
        _recentUnits.AddRange(addedUnits);
        _recentDamage.AddRange(addedDamage);
        DateTimeOffset oldest = frame.ObservedAt.AddMinutes(-3);
        _recentUnits.RemoveAll(x => x.ObservedAt < oldest);
        _recentDamage.RemoveAll(x => x.ObservedAt < oldest);
        return new CaptureObservationBatch(_recentUnits.ToArray(), _recentDamage.ToArray());
    }

    private sealed record UnitDelta(Dictionary<int, RawUnitRecord> Next,
        Dictionary<int, RawUnitRecord> Comparison, int[] Changed);
    private sealed record CityDelta(Dictionary<int, RawFootholdEvidence> Next, RawFootholdEvidence[] Changed);
    private sealed record DamageDelta(int Epoch, ulong Newest, RawDamageEvent[] Added);

    private UnitDelta PlanUnits(CaptureEvidenceFrame frame, bool saveBoundary)
    {
        var nextUnits = frame.UnitsValid ? frame.RawUnits.ToDictionary(x => x.Slot) :
            new Dictionary<int, RawUnitRecord>(_units);
        var comparisonUnits = saveBoundary ? new Dictionary<int, RawUnitRecord>() : _units;
        var changedUnits = frame.UnitsValid ? comparisonUnits.Keys.Union(nextUnits.Keys).OrderBy(x => x)
            .Where(slot => !comparisonUnits.TryGetValue(slot, out var old) ||
                           !nextUnits.TryGetValue(slot, out var now) ||
                           !old.RecordData.AsSpan().SequenceEqual(now.RecordData)).ToArray() : [];
        return new(nextUnits, comparisonUnits, changedUnits);
    }

    private CityDelta PlanCities(CaptureEvidenceFrame frame, bool saveBoundary)
    {
        var nextCities = frame.FootholdsValid ? frame.RawFootholds.Where(x => !x.IsGate)
            .ToDictionary(x => x.CityId) : new Dictionary<int, RawFootholdEvidence>();
        var changedCities = frame.FootholdsValid ? nextCities.Values.OrderBy(x => x.CityId)
            .Where(city => saveBoundary || !_cities.TryGetValue(city.CityId, out var old) ||
                           old != (city.ForceId, city.Soldiers, city.Durability,
                               city.GovernorPersonId)).ToArray() : [];
        return new(nextCities, changedCities);
    }

    private DamageDelta PlanDamage(CaptureEvidenceFrame frame, bool saveBoundary)
    {
        // LiveCaptureEvidence primes the ring counter when the session is created and returns
        // only new entries. Do not drop the first returned event in this writer.
        bool generationChanged = frame.DamageValid && frame.DamageGeneration != _damageGeneration;
        ulong damageBaseline = generationChanged ? 0 : _lastDamageCounter;
        bool hasDamageBaseline = !generationChanged && _hasDamageBaseline;
        int damageEpoch = _saveEpoch + (generationChanged ? 1 : 0);
        ulong newestCounter = !frame.DamageValid || frame.RawDamageEvents.Count == 0 ? damageBaseline :
            frame.RawDamageEvents.Max(x => x.Counter);
        var newDamage = saveBoundary || !frame.DamageValid ? [] : frame.RawDamageEvents
            .Where(x => !hasDamageBaseline || x.Counter > damageBaseline)
            .OrderBy(x => x.Counter).ToArray();
        return new(damageEpoch, newestCounter, newDamage);
    }

    private void WriteUnits(SqliteConnection db, CaptureEvidenceFrame frame, UnitDelta units,
        ref long unitSequence, List<UnitObservationRecord> addedUnits)
    {
        foreach (int slot in units.Changed)
        {
            units.Next.TryGetValue(slot, out var unit);
            unitSequence++;
            string key = $"{sessionId}:{unitSequence}";
            using (var insert = db.Prepare("INSERT OR IGNORE INTO unit_observations(" +
                "campaign_id,session_id,observed_at,slot,record_data,source_key) " +
                "VALUES (?1,?2,?3,?4,?5,?6)"))
            {
                insert.Bind(1, campaignId);
                insert.Bind(2, sessionId);
                insert.Bind(3, Stamp(frame.ObservedAt));
                insert.Bind(4, slot);
                if (unit is null) insert.BindNull(5);
                else insert.Bind(5, Compress("WZ1", unit.RecordData, 0x200));
                insert.Bind(6, key);
                insert.Execute();
            }
            long observationId = FindId(db, "unit_observations", key);
            if (unit is null) continue;
            addedUnits.Add(new UnitObservationRecord(observationId, sessionId, slot,
                unit.LeaderId, unit.TargetType, unit.TargetId, frame.ObservedAt));
            WriteTarget(db, frame, units, unitSequence, slot, unit, observationId);
        }
    }

    private void WriteTarget(SqliteConnection db, CaptureEvidenceFrame frame, UnitDelta units, long unitSequence,
        int slot, RawUnitRecord unit, long observationId)
    {
        bool targetChanged = !units.Comparison.TryGetValue(slot, out var oldUnit) ||
            oldUnit.LeaderId != unit.LeaderId || oldUnit.TargetType != unit.TargetType ||
            oldUnit.TargetId != unit.TargetId || oldUnit.TargetLeaderId != unit.TargetLeaderId;
        if (!targetChanged || unit.TargetKind is not ("city" or "unit") || unit.TargetId <= 0) return;
        using var target = db.Prepare("INSERT OR IGNORE INTO unit_target_observations(" +
            "campaign_id,session_id,observed_at,unit_slot,leader_id,target_kind,target_id," +
            "target_leader_id,source_observation_id,source_key) " +
            "VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10)");
        target.Bind(1, campaignId);
        target.Bind(2, sessionId);
        target.Bind(3, Stamp(frame.ObservedAt));
        target.Bind(4, slot);
        target.Bind(5, unit.LeaderId);
        target.Bind(6, unit.TargetKind);
        target.Bind(7, unit.TargetId);
        target.BindNullable(8, unit.TargetLeaderId);
        target.Bind(9, observationId);
        target.Bind(10, $"{sessionId}:t{unitSequence}");
        target.Execute();
    }

    private void WriteCities(SqliteConnection db, CaptureEvidenceFrame frame, RawFootholdEvidence[] changedCities,
        ref long citySequence)
    {
        foreach (var city in changedCities)
        {
            citySequence++;
            string key = $"{sessionId}:c{citySequence}";
            using var insert = db.Prepare("INSERT OR IGNORE INTO city_observations(" +
                "campaign_id,session_id,observed_at,city_id,record_data,source_key) " +
                "VALUES (?1,?2,?3,?4,?5,?6)");
            insert.Bind(1, campaignId);
            insert.Bind(2, sessionId);
            insert.Bind(3, Stamp(frame.ObservedAt));
            insert.Bind(4, city.CityId);
            insert.Bind(5, Compress("WC1", city.Raw, 0x168));
            insert.Bind(6, key);
            insert.Execute();
        }
    }

    private void WriteDamage(SqliteConnection db, CaptureEvidenceFrame frame, DamageDelta delta,
        List<SiegeDamageRecord> addedDamage)
    {
        foreach (var damage in delta.Added)
        {
            string key = $"{sessionId}:d{delta.Epoch}:{damage.Counter}:{damage.Kind}";
            using (var insert = db.Prepare("INSERT OR IGNORE INTO siege_damage_observations(" +
                "campaign_id,session_id,observed_at,kind,city_id,leader_id,attacker_id," +
                "attacker_city_id,damage,source_key) VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10)"))
            {
                insert.Bind(1, campaignId);
                insert.Bind(2, sessionId);
                insert.Bind(3, Stamp(frame.ObservedAt));
                insert.Bind(4, damage.Kind);
                insert.Bind(5, damage.CityId);
                insert.Bind(6, damage.LeaderId);
                insert.BindNullable(7, damage.AttackerId);
                insert.BindNullable(8, damage.AttackerCityId);
                insert.Bind(9, damage.Damage);
                insert.Bind(10, key);
                insert.Execute();
            }
            addedDamage.Add(new SiegeDamageRecord(FindId(db, "siege_damage_observations", key),
                sessionId, frame.ObservedAt, damage.Kind, damage.CityId, damage.LeaderId,
                damage.Damage, AttackerId: damage.AttackerId,
                AttackerCityId: damage.AttackerCityId));
        }
    }

    private void RememberFrame(CaptureEvidenceFrame frame, bool saveBoundary, Dictionary<int, RawUnitRecord> nextUnits,
        Dictionary<int, RawFootholdEvidence> nextCities, DamageDelta damage)
    {
        if (frame.UnitsValid)
        {
            _units.Clear();
            foreach (var (slot, unit) in nextUnits)
                _units[slot] = unit with { RecordData = (byte[])unit.RecordData.Clone() };
        }
        if (frame.FootholdsValid)
        {
            _cities.Clear();
            foreach (var city in nextCities.Values)
                _cities[city.CityId] = (city.ForceId, city.Soldiers, city.Durability,
                    city.GovernorPersonId);
        }
        _saveEpoch = damage.Epoch + (saveBoundary ? 1 : 0);
        if (frame.DamageValid)
        {
            _lastDamageCounter = damage.Newest;
            _hasDamageBaseline = true;
            _damageGeneration = frame.DamageGeneration;
        }
        else if (saveBoundary) _hasDamageBaseline = false;
    }

    private static long FindId(SqliteConnection db, string table, string sourceKey)
    {
        using var query = db.Prepare($"SELECT id FROM {table} WHERE source_key=?1 LIMIT 1");
        query.Bind(1, sourceKey);
        return query.ReadInt64() ?? throw new InvalidDataException($"{table} 行未能回读：{sourceKey}");
    }

    private static byte[] Compress(string prefix, byte[] raw, int expectedLength)
    {
        if (raw.Length != expectedLength)
            throw new InvalidDataException($"原始观测长度 {raw.Length} 与预期 {expectedLength} 不符");
        using var output = new MemoryStream();
        output.Write(System.Text.Encoding.ASCII.GetBytes(prefix));
        using (var compressor = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true))
            compressor.Write(raw);
        return output.ToArray();
    }

    private static string Stamp(DateTimeOffset moment) => moment.ToUniversalTime()
        .ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
}

internal sealed record CaptureObservationBatch(
    IReadOnlyList<UnitObservationRecord> UnitObservations,
    IReadOnlyList<SiegeDamageRecord> DamageObservations);
