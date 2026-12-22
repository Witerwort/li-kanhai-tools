using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using LiKanhaiTools.Native.Records.Capture.Correlators;

namespace LiKanhaiTools.Native.Records.Capture;

internal sealed record SiegeSource(long Campaign, long Session, long CityEvent, int Actor, int Lord, int Attacker, int Owner, int CityId = 0)
{
    internal int[]? Helpers { get; init; }
    internal int[]? Members { get; init; }
}
internal sealed record SettledDefeat(long Id, int Winner, int Loser, int[] Assists, bool Complete,
    int WinnerForce, int LoserForce, DateTimeOffset ObservedAt, string Kind = "unit_defeat", int WinnerRulerId = 0, bool AllowHatred = true, SiegeSource? Siege = null);

/// <summary>
/// Persists the evidence which the old recorder kept in observation tables. State is advanced
/// only after COMMIT, so a busy database can retry the same frame without losing an event.
/// </summary>
internal sealed class CaptureObservationWriter(long campaignId, long sessionId, string databasePath,
    bool fullSnapshots = false)
{
    private readonly Dictionary<int, RawUnitRecord> _units = [];
    private readonly Dictionary<int, (int Force, int Soldiers, int? Durability, int? Governor)> _cities = [];
    private readonly List<UnitObservationRecord> _recentUnits = [];
    private readonly Dictionary<int, UnitObservationRecord> _activeUnits = [];
    private DateTimeOffset _lastValidUnits;
    private DateTimeOffset _nextPrune;
    private readonly List<SiegeDamageRecord> _recentDamage = [];
    private long _unitSequence;
    private long _citySequence;
    private ulong _lastDamageCounter;
    private bool _hasDamageBaseline;
    private int _damageGeneration;
    private int _saveEpoch;
    private bool _unitBaseline;
    private bool _defeatEnabled;
    private bool _captureEnabled;
    private bool _assistEnabled;
    private readonly Dictionary<int, HashSet<(int Person, int Force)>> _contributors = [];
    private DateTimeOffset _boundary;

    internal IReadOnlyList<SettledDefeat> LastDefeats { get; private set; } = [];

    public CaptureObservationBatch WriteFrame(CaptureEvidenceFrame frame, bool saveBoundary = false)
    {
        if (campaignId <= 0 || sessionId <= 0) throw new InvalidOperationException("观测写入缺少存档或会话 ID");
        ArgumentNullException.ThrowIfNull(frame);
        LastDefeats = [];
        List<SettledDefeat> committed = [];
        var units = PlanUnits(frame, saveBoundary);
        var cities = PlanCities(frame, saveBoundary);
        var damage = PlanDamage(frame, saveBoundary);
        long unitSequence = _unitSequence;
        long citySequence = _citySequence;
        var addedUnits = new List<UnitObservationRecord>();
        var addedDamage = new List<SiegeDamageRecord>();
        var hits = new List<(int Victim, int Person, int Force)>();
        bool enable = !_defeatEnabled && frame.DefeatEnabled;
        bool enableCapture = !_captureEnabled && frame.CaptureEnabled;
        bool enableAssist = false;
        if (units.Changed.Length > 0 || cities.Changed.Length > 0 || damage.Added.Length > 0 ||
            frame.Defeats.Count > 0 || enable || enableCapture || (!_unitBaseline && frame.UnitsValid))
        {
            using var db = new SqliteConnection(databasePath);
            db.Exec("BEGIN IMMEDIATE");
            try
            {
                WriteUnits(db, frame, units, ref unitSequence, addedUnits);
                WriteCities(db, frame, cities.Changed, ref citySequence);
                WriteDamage(db, frame, damage, addedDamage, hits);
                // 读环成功不等于采到了部队伤害。只有同一会话中可归属的部队命中才支持零助攻。
                enableAssist = !_assistEnabled && frame.DefeatEnabled && hits.Count > 0;
                if (enable) MarkCoverage(db, frame, "defeat");
                if (enableCapture) MarkCoverage(db, frame, "capture");
                if (enableAssist) MarkCoverage(db, frame, "assist");
                if (!_unitBaseline && frame.UnitsValid) MarkCoverage(db, frame, "sortie");
                if (!saveBoundary)
                {
                    foreach (var item in frame.Defeats)
                        WriteDefeat(db, item, hits, units, committed, frame.DamageValid);
                    if (_unitBaseline && frame.UnitsValid)
                        WriteSorties(db, frame, units);
                }
                db.Exec("COMMIT");
            }
            catch
            {
                try { db.Exec("ROLLBACK"); } catch { }
                throw;
            }
        }

        LastDefeats = committed;
        if (saveBoundary)
        {
            _boundary = frame.ObservedAt;
            _recentDamage.Clear();
            _recentUnits.Clear();
            _activeUnits.Clear();
            _cities.Clear();
            _contributors.Clear();
            _units.Clear();
            _unitBaseline = false;
        }
        if (frame.UnitsValid)
        {
            _unitBaseline = true;
            foreach (int slot in units.Changed)
                if (units.Next.TryGetValue(slot, out var unit) &&
                    units.Comparison.GetValueOrDefault(slot)?.LeaderId != unit.LeaderId)
                    _contributors.Remove(unit.LeaderId);
        }
        foreach (var (victim, person, force) in hits)
        {
            if (!_contributors.TryGetValue(victim, out var group)) _contributors[victim] = group = [];
            group.Add((person, force));
        }
        foreach (var item in frame.Defeats) _contributors.Remove(item.VictimId);
        _defeatEnabled |= frame.DefeatEnabled;
        _captureEnabled |= enableCapture;
        _assistEnabled |= enableAssist;
        _unitSequence = unitSequence;
        _citySequence = citySequence;
        RememberFrame(frame, saveBoundary, units.Next, cities.Next, damage);
        if (frame.UnitsValid)
        {
            foreach (int slot in units.Changed)
                if (_activeUnits.Remove(slot, out var ended))
                    _recentUnits.Add(ended with { ObservedAt = _lastValidUnits, EndedAt = frame.ObservedAt });
            foreach (var unit in addedUnits) _activeUnits[unit.Slot] = unit;
            _lastValidUnits = frame.ObservedAt;
        }
        _recentDamage.AddRange(addedDamage);
        DateTimeOffset oldest = frame.ObservedAt.AddMinutes(-3);
        if (frame.ObservedAt >= _nextPrune)
        {
            _nextPrune = frame.ObservedAt.AddSeconds(1);
            _recentUnits.RemoveAll(x => x.ObservedAt < oldest);
            _recentDamage.RemoveAll(x => x.ObservedAt < oldest);
        }
        // 采集和派生在同一串行循环中进行，只有实际派生时才需要物化短窗口。
        return new CaptureObservationBatch(() => _recentUnits.Where(x => x.ObservedAt >= oldest)
            .Concat(_activeUnits.Values.Where(_ => _lastValidUnits >= oldest)
                .Select(x => x with { ObservedAt = _lastValidUnits })).ToArray(), _recentDamage);
    }

    private void MarkCoverage(SqliteConnection db, CaptureEvidenceFrame frame, string capability)
    {
        using var insert = db.Prepare("INSERT OR IGNORE INTO events(campaign_id,session_id,observed_at,kind,certainty,source_key) " +
            "VALUES(?1,?2,?3,?4,'state_only',?5)");
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, Stamp(frame.ObservedAt));
        insert.Bind(4, "coverage_" + capability);
        insert.Bind(5, $"coverage:{sessionId}:{capability}");
        insert.Execute();
    }

    private void WriteSorties(SqliteConnection db, CaptureEvidenceFrame frame, UnitDelta units)
    {
        foreach (int slot in units.Changed)
        {
            var before = units.Comparison.GetValueOrDefault(slot);
            var now = units.Next.GetValueOrDefault(slot);
            if (before?.LeaderId == now?.LeaderId) continue;
            if (before?.LeaderId is > 0 and < 5000)
                WriteBattle(db, frame.ObservedAt, "sortie_end", before.LeaderId, null, null, null, $"slot={slot}");
            if (now?.LeaderId is > 0 and < 5000)
                WriteBattle(db, frame.ObservedAt, "sortie", now.LeaderId, null, null, null, $"slot={slot}");
        }
    }

    private long WriteBattle(SqliteConnection db, DateTimeOffset at, string kind, int? actor,
        int? target, int? oldForce, int? newForce, string evidence)
    {
        using var insert = db.Prepare("INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id," +
            "target_id,old_force_id,new_force_id,evidence) VALUES(?1,?2,?3,?4,?5,?6,?7,?8,?9)");
        insert.Bind(1, campaignId);
        insert.Bind(2, sessionId);
        insert.Bind(3, Stamp(at));
        insert.Bind(4, kind);
        insert.BindNullable(5, actor);
        insert.BindNullable(6, target);
        insert.BindNullable(7, oldForce);
        insert.BindNullable(8, newForce);
        insert.Bind(9, evidence);
        insert.Execute();
        return db.ScalarLong("SELECT last_insert_rowid()");
    }

    private void WriteDefeat(SqliteConnection db, UnitDefeatEvidence item,
        List<(int Victim, int Person, int Force)> hits, UnitDelta units, List<SettledDefeat> committed, bool damageValid)
    {
        if (item.VictimId is <= 0 or >= 5000 || item.VictimSlot is < 0 or > 500 ||
            item.ObservedAt < _boundary || string.IsNullOrWhiteSpace(item.SourceKey)) return;
        string evidence = $"unit_defeat:{item.VictimSlot}:{item.SourceKey}";
        using var exists = db.Prepare("SELECT 1 FROM battle_events WHERE campaign_id=?1 AND session_id=?2 " +
            "AND kind='unit_defeat' AND evidence=?3 LIMIT 1");
        exists.Bind(1, campaignId);
        exists.Bind(2, sessionId);
        exists.Bind(3, evidence);
        if (exists.ReadRow()) return;
        int? actor = item.ActorId is > 0 and < 5000 && item.ActorId != item.VictimId &&
            !(item.OldForceId is > 0 && item.OldForceId == item.NewForceId) ? item.ActorId : null;
        long id = WriteBattle(db, item.ObservedAt, "unit_defeat", actor, item.VictimId, item.OldForceId,
            actor is null ? null : item.NewForceId, evidence);
        if (actor is null || item.NewForceId is not > 0) return;
        // 伤害按本次目标出征积累，实际经过多少秒与游戏倍速均不影响助攻。
        bool newDeployment = units.Next.GetValueOrDefault(item.VictimSlot)?.LeaderId == item.VictimId &&
            units.Comparison.GetValueOrDefault(item.VictimSlot)?.LeaderId != item.VictimId;
        var prior = newDeployment ? [] : _contributors.GetValueOrDefault(item.VictimId) ?? [];
        var candidates = prior.Concat(hits.Where(x => x.Victim == item.VictimId).Select(x => (x.Person, x.Force)))
            .Where(x => x.Person != actor && x.Person != item.VictimId && x.Force == item.NewForceId)
            .Select(x => x.Person).Distinct().ToArray();
        foreach (int participant in candidates)
        {
            using var add = db.Prepare("INSERT OR IGNORE INTO battle_participants(battle_event_id,person_id,role) " +
                "VALUES(?1,?2,'unit_assist')");
            add.Bind(1, id);
            add.Bind(2, participant);
            add.Execute();
        }
        if (item.OldForceId is > 0)
            committed.Add(new(id, actor.Value, item.VictimId, candidates, damageValid && (_assistEnabled || hits.Count > 0),
                item.NewForceId.Value, item.OldForceId.Value, item.ObservedAt));
    }

    private sealed record UnitDelta(Dictionary<int, RawUnitRecord> Next,
        Dictionary<int, RawUnitRecord> Comparison, int[] Changed);
    private sealed record CityDelta(Dictionary<int, RawFootholdEvidence> Next, RawFootholdEvidence[] Changed);
    private sealed record DamageDelta(int Epoch, ulong Newest, RawDamageEvent[] Added);

    private UnitDelta PlanUnits(CaptureEvidenceFrame frame, bool saveBoundary)
    {
        var nextUnits = frame.UnitsValid ? frame.RawUnits.ToDictionary(x => x.Slot) :
            _units;
        var comparisonUnits = saveBoundary ? new Dictionary<int, RawUnitRecord>() : _units;
        var changedUnits = frame.UnitsValid ? comparisonUnits.Keys.Union(nextUnits.Keys).OrderBy(x => x)
            .Where(slot => !comparisonUnits.TryGetValue(slot, out var old) ||
                           !nextUnits.TryGetValue(slot, out var now) ||
                           old.LeaderId != now.LeaderId || old.TargetKind != now.TargetKind ||
                           old.TargetType != now.TargetType || old.TargetId != now.TargetId ||
                           old.TargetLeaderId != now.TargetLeaderId ||
                           (fullSnapshots && !old.RecordData.AsSpan().SequenceEqual(now.RecordData))).ToArray() : [];
        return new(nextUnits, comparisonUnits, changedUnits);
    }

    private CityDelta PlanCities(CaptureEvidenceFrame frame, bool saveBoundary)
    {
        var nextCities = frame.FootholdsValid ? frame.RawFootholds.Where(x => !x.IsGate)
            .ToDictionary(x => x.CityId) : new Dictionary<int, RawFootholdEvidence>();
        var changedCities = frame.FootholdsValid ? nextCities.Values.OrderBy(x => x.CityId)
            .Where(city => saveBoundary || !_cities.TryGetValue(city.CityId, out var old) ||
                           old.Force != city.ForceId || old.Governor != city.GovernorPersonId ||
                           (fullSnapshots && (old.Soldiers != city.Soldiers || old.Durability != city.Durability))).ToArray() : [];
        return new(nextCities, changedCities);
    }

    private DamageDelta PlanDamage(CaptureEvidenceFrame frame, bool saveBoundary)
    {
        // LiveCaptureEvidence primes the ring counter when the session is created and returns
        // only new entries. Do not drop the first returned event in this writer.
        bool generationChanged = frame.DamageValid && frame.DamageGeneration != _damageGeneration;
        ulong damageBaseline = generationChanged || saveBoundary ? 0 : _lastDamageCounter;
        bool hasDamageBaseline = !generationChanged && _hasDamageBaseline;
        int damageEpoch = _saveEpoch + (generationChanged ? 1 : 0);
        ulong newestCounter = !frame.DamageValid || frame.RawDamageEvents.Count == 0 ? damageBaseline :
            Math.Max(damageBaseline, frame.RawDamageEvents.Max(x => x.Counter));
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
                else insert.Bind(5, fullSnapshots ? Compress("WZ1", unit.RecordData, 0x200) : LeanUnit(unit));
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
            oldUnit.LeaderId != unit.LeaderId || oldUnit.TargetKind != unit.TargetKind ||
            oldUnit.TargetType != unit.TargetType ||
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
            insert.Bind(5, fullSnapshots ? Compress("WC1", city.Raw, 0x168) : LeanCity(city));
            insert.Bind(6, key);
            insert.Execute();
        }
    }

    private void WriteDamage(SqliteConnection db, CaptureEvidenceFrame frame, DamageDelta delta,
        List<SiegeDamageRecord> addedDamage, List<(int Victim, int Person, int Force)> hits)
    {
        int? Force(int? person)
        {
            if (person is not > 0) return null;
            if (frame.PersonForces.TryGetValue(person.Value, out var known)) return known > 0 ? known : null;
            using var query = db.Prepare("SELECT force_id FROM person_forces WHERE campaign_id=?1 AND person_id=?2");
            query.Bind(1, campaignId);
            query.Bind(2, person.Value);
            return query.ReadInt64() is long force && force > 0 ? checked((int)force) : null;
        }
        foreach (var damage in delta.Added)
        {
            int? force = damage.Kind == "unit" ? Force(damage.AttackerId) : null;
            int? victimForce = damage.Kind == "unit" ? Force(damage.LeaderId) : null;
            if (damage.Damage > 0 && force is > 0 && damage.AttackerId is > 0 and < 5000 &&
                damage.LeaderId is > 0 and < 5000 && damage.AttackerId != damage.LeaderId && force != victimForce)
                hits.Add((damage.LeaderId, damage.AttackerId.Value, force.Value));
            string key = $"{sessionId}:d{delta.Epoch}:{damage.Counter}:{damage.Kind}";
            using (var insert = db.Prepare("INSERT OR IGNORE INTO siege_damage_observations(" +
                "campaign_id,session_id,observed_at,kind,city_id,leader_id,attacker_id," +
                "attacker_city_id,damage,source_key,attacker_force_id,leader_force_id) " +
                "VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10,?11,?12)"))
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
                insert.BindNullable(11, force);
                insert.BindNullable(12, victimForce);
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
                _units[slot] = fullSnapshots ? unit with { RecordData = (byte[])unit.RecordData.Clone() } :
                    unit.RecordData.Length == 0 ? unit : unit with { RecordData = [] };
        }
        if (frame.FootholdsValid)
        {
            // 补充观测可能只带部分城市。缺行不代表清除已有基线。
            foreach (var city in nextCities.Values)
                _cities[city.CityId] = (city.ForceId, city.Soldiers, city.Durability,
                    city.GovernorPersonId);
        }
        _saveEpoch = damage.Epoch + (saveBoundary ? 1 : 0);
        if (frame.DamageValid)
        {
            _lastDamageCounter = damage.Newest;
            // 事件按从 0 开始的 ordinal 编号。只读到空环不能占用第一击的序号。
            _hasDamageBaseline = frame.RawDamageEvents.Count > 0 ||
                (!saveBoundary && _damageGeneration == frame.DamageGeneration && _hasDamageBaseline);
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

    private static byte[] LeanUnit(RawUnitRecord unit)
    {
        var data = new byte[11];
        "WU2"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(3), (ushort)unit.LeaderId);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(5), (ushort)unit.TargetType);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(7), (ushort)unit.TargetId);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(9), (ushort)(unit.TargetLeaderId ?? 0));
        return data;
    }

    private static byte[] LeanCity(RawFootholdEvidence city)
    {
        var data = new byte[7];
        "WC2"u8.CopyTo(data);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(3), (ushort)city.ForceId);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(5), (ushort)(city.GovernorPersonId ?? 0));
        return data;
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

// 视图只在下一帧到来前使用。避免每 50ms 都复制三分钟内的全部伤害。
internal sealed class CaptureObservationBatch(Func<IReadOnlyList<UnitObservationRecord>> readUnits,
    IReadOnlyList<SiegeDamageRecord> damage)
{
    private IReadOnlyList<UnitObservationRecord>? _units;
    public IReadOnlyList<UnitObservationRecord> UnitObservations => _units ??= readUnits();
    public IReadOnlyList<SiegeDamageRecord> DamageObservations => damage;
}
