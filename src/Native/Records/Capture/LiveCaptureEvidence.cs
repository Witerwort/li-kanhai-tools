using System.Buffers.Binary;
using System.Text;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>
/// Read-only counterpart of monitor.py's supplementary readers. Every source is checked before
/// it enters the evidence frame; one unavailable array cannot invent an attribution in another.
/// </summary>
internal sealed class LiveCaptureEvidence(
    IGameMemorySource memory, ulong root, ulong moduleBase, string exePath,
    RecorderMemoryLayout layout, ulong? unitVtable, bool extendedLayoutVerified, bool fullSnapshots = false)
{
    private const int UnitCount = 501;
    private const int UnitStride = 0x200;
    private const int CityCount = 51;
    private const int CityStride = 0x168;
    private const int GateCount = 10;
    private const int GateStride = 0xC0;
    private const ulong SiegeBufferRva = 0x2060000;
    private const int SiegeRingCapacity = 1024;
    private ulong? _lastDamageCounter;
    private int _damageGeneration;
    private IReadOnlyDictionary<int, string>? _cachedCityNames;
    private IReadOnlyList<ForceRosterRecord> _cachedForceRoster = [];
    private long _lastForceReadTick;
    private long _lastFootholdRead;
    private ulong _lastCities;
    private IReadOnlyList<RawFootholdEvidence> _footholds = [];

    private static readonly int[] ForceColors =
    [
        0x2222E9, 0x357800, 0xCA0032, 0x774F0D, 0x160070, 0x585858, 0x72B9C1,
        0xE5BD0D, 0xD7789B, 0x80DA75, 0x323232, 0xF76D16, 0xCCB7D8, 0x5A0D42,
        0x811C2A, 0x9BC142, 0xC5407A, 0x7086D1, 0xCDE4AC, 0x22938D, 0x582600,
        0x403580, 0x9D9D9D, 0x7A6532, 0x005A9E, 0xAE536E, 0xE37070, 0xDDDE91,
        0xE78C0D, 0xD1B158, 0x91005F, 0x770095, 0x864216, 0x00714D, 0xF69A63,
        0x00475B, 0x866AB8, 0x00A6C4, 0x00A638, 0xB83B4F, 0xEDD4AB, 0xE4A4A4,
        0x8FB482, 0x42560D, 0xCECDCC, 0xDDD400, 0xAFA616, 0xAC42A8, 0x939D4F,
        0xBF8FAF, 0x80A6CC, 0x006EA9, 0xA2730D, 0xBEDAE9, 0x76C8AE, 0xA6FF0D,
        0x71FFFB, 0xB4402A, 0xFF876E, 0xAF86FF, 0xFFFFFF,
    ];

    private bool SupportsSimpleChinese => extendedLayoutVerified &&
        layout.CityCount == CityCount && layout.CityStride == CityStride &&
        layout.PersonStride == 0x200 && layout.PersonStatusOffset == 0x11E;

    public CaptureEvidenceFrame ReadFrame(DateTimeOffset observedAt)
    {
        RecorderRootPointers pointers;
        try { pointers = MemorySnapshotDecoder.ReadPointers(memory, root); }
        catch (Exception error) when (Recoverable(error))
        {
            return CaptureEvidenceFrame.Empty(observedAt);
        }

        // 伤害来源只依赖据点编号与基址。精简模式轮询非关键补充属性时复用已校验的地址映射。
        long tick = Environment.TickCount64;
        bool footholdsRead = false;
        if (fullSnapshots || _lastCities != pointers.Cities || _footholds.Count < CityCount ||
            tick - _lastFootholdRead >= 500)
        {
            _footholds = Try(() => ReadFootholds(pointers), (IReadOnlyList<RawFootholdEvidence>)[],
                out footholdsRead);
            _lastFootholdRead = tick;
            _lastCities = pointers.Cities;
        }
        var footholds = _footholds;
        var cityNames = _cachedCityNames ?? Try(() => ReadCityNames(footholds),
            (IReadOnlyDictionary<int, string>)new Dictionary<int, string>());
        if (cityNames.Count >= 40) _cachedCityNames = cityNames;
        var units = Try(ReadUnits, (IReadOnlyList<RawUnitRecord>)[], out bool unitsRead);
        var observations = units.Where(x => x.LeaderId is >= 1 and <= 6000 &&
                (x.TargetKind is "city" or "unit"))
            .Select(x => new UnitObservationRecord(0, 0, x.Slot, x.LeaderId,
                x.TargetType, x.TargetId, observedAt)).ToArray();
        IReadOnlyList<ForceRosterRecord> forces = [];
        if (SupportsSimpleChinese)
        {
            long now = Environment.TickCount64;
            if (_lastForceReadTick == 0 || now - _lastForceReadTick >= 1_000)
            {
                var fresh = Try(() => ReadForces(pointers.Persons),
                    (IReadOnlyList<ForceRosterRecord>)[]);
                if (fresh.Count > 0)
                {
                    _cachedForceRoster = fresh;
                    _lastForceReadTick = now;
                }
            }
            forces = _cachedForceRoster;
        }
        IReadOnlyList<RawDamageEvent> damage = [];
        bool damageRead = false;
        if (SupportsSimpleChinese)
            damage = Try(() => ReadDamageRing(pointers.Cities, units, footholds, observedAt),
                (IReadOnlyList<RawDamageEvent>)[], out damageRead);
        var siege = damage.Select(x => new SiegeDamageRecord(checked((long)x.Counter), 0,
            observedAt, x.Kind, x.CityId, x.LeaderId, x.Damage, null,
            x.AttackerId, x.AttackerCityId)).ToArray();
        var gates = damage.Where(x => x.Kind == "unit" && x.AttackerCityId is >= 52 and <= 61)
            .Select(x => new GateHitRecord(x.LeaderId, x.Damage, x.AttackerCityId!.Value, observedAt))
            .ToArray();
        return new CaptureEvidenceFrame(observedAt, cityNames, units, footholds,
            observations, damage, siege, forces, gates,
            unitVtable is not null && unitsRead, footholdsRead && footholds.Count >= CityCount,
            SupportsSimpleChinese && damageRead, _damageGeneration);
    }

    private IReadOnlyList<RawFootholdEvidence> ReadFootholds(RecorderRootPointers pointers)
    {
        if (layout.CityCount != CityCount || layout.CityStride != CityStride ||
            layout.CorpsCount != 52 || layout.CorpsStride != 0x28)
            return [];
        byte[] cities = memory.Read(pointers.Cities, (CityCount + 1) * CityStride);
        byte[] corps = memory.Read(pointers.Corps, layout.CorpsCount * layout.CorpsStride);
        byte[] gates = Try(() => memory.Read(checked(pointers.Cities + 0xD410),
            GateCount * GateStride), []);
        byte[]? durability = Try(() => memory.Read(checked(pointers.Cities + 0x231FA4), 61 * 0x20),
            (byte[]?)null);
        return ParseFootholds(cities, corps, gates, durability);
    }

    private static IReadOnlyList<RawFootholdEvidence> ParseFootholds(
        byte[] cities, byte[] corps, byte[] gates, byte[]? durability)
    {
        var result = new List<RawFootholdEvidence>(61);

        int Force(int corpsId) => corpsId is > 0 and < 52 &&
            corps[corpsId * 0x28 + 0x10] <= 51
            ? corps[corpsId * 0x28 + 0x10] : 0;
        int? Durability(int id) => durability is { Length: >= 61 * 0x20 }
            ? U16(durability, (id - 1) * 0x20) : null;
        for (int slot = 1; slot <= CityCount; slot++)
        {
            var row = cities.AsSpan(slot * CityStride, CityStride);
            if (U16(row, 0x4E) != slot || row[0x69] != 0) continue;
            int governor = U16(row, 0x2E);
            int soldiers = checked((int)U32(row, 0x3C));
            if (soldiers is < 0 or > 300000) continue;
            result.Add(new RawFootholdEvidence(slot, false, Force(U16(row, 0x30)),
                governor is >= 1 and <= 6000 ? governor : null, soldiers,
                Durability(slot), row.ToArray()));
        }
        if (result.Count != CityCount) return [];
        for (int index = 0; gates.Length >= GateCount * GateStride && index < GateCount; index++)
        {
            var row = gates.AsSpan(index * GateStride, GateStride);
            int id = U16(row, 0x4E);
            if (id is < 52 or > 61 || result.Any(x => x.CityId == id)) continue;
            int governor = U16(row, 0x2E);
            result.Add(new RawFootholdEvidence(id, true, Force(U16(row, 0x30)),
                governor is >= 1 and <= 6000 ? governor : null, U16(row, 0x3C),
                Durability(id), row.ToArray()));
        }
        return result;
    }

    private IReadOnlyDictionary<int, string> ReadCityNames(IReadOnlyList<RawFootholdEvidence> footholds)
    {
        var names = new Dictionary<int, string>();
        foreach (var city in footholds.Where(x => !x.IsGate))
        {
            string value = ReadName(city.Raw.AsSpan(0x12, 16));
            if (ValidCjkName(value, 8)) names[city.CityId] = value;
        }
        // game_memory.py only trusts the in-memory name table when >=40 cities pass.
        if (names.Count < 40) names.Clear();
        var fromFixedData = Try(ReadFixedDataNames,
            (IReadOnlyDictionary<int, string>)new Dictionary<int, string>());
        foreach (var (id, name) in fromFixedData)
            if (!names.ContainsKey(id)) names[id] = name;
        foreach (var (id, name) in GateRosterDeriver.GateNames)
            if (!names.ContainsKey(id)) names[id] = name;
        return names;
    }

    private IReadOnlyDictionary<int, string> ReadFixedDataNames()
    {
        string? directory = Path.GetDirectoryName(exePath);
        if (directory is null) return new Dictionary<int, string>();
        string path = Path.Combine(directory, "0010_SC", "fixdataex.s14");
        if (!File.Exists(path)) return new Dictionary<int, string>();
        byte[] data = File.ReadAllBytes(path);
        var names = new Dictionary<int, string>();
        for (int id = 1; id <= CityCount; id++)
        {
            int offset = 1807 + (id - 1) * 53;
            if (offset + 12 > data.Length) break;
            string value = ReadName(data.AsSpan(offset, 12));
            if (ValidCjkName(value, 6)) names[id] = value;
        }
        for (int index = 0; index < GateCount; index++)
        {
            int offset = 0x11CE + index * 40;
            if (offset + 20 > data.Length) break;
            string value = ReadName(data.AsSpan(offset, 20));
            if (ValidCjkName(value, 10)) names[CityCount + index + 1] = value;
        }
        return names;
    }

    private IReadOnlyList<RawUnitRecord> ReadUnits()
    {
        if (unitVtable is not ulong rva || rva == 0) return [];
        var active = MemorySnapshotDecoder.ReadActiveUnits(memory, root, checked(moduleBase + rva), fullSnapshots);
        var records = new List<RawUnitRecord>(active.Count);
        foreach (var (_, unit) in active.OrderBy(x => x.Key))
        {
            int targetType = U16(unit.Raw, 0x38);
            int targetId = U16(unit.Raw, 0x3A);
            int troops = unit.Raw.Length >= 0x18 ? U16(unit.Raw, 0x16) : 0;
            byte morale = unit.Raw.Length > 0x1A ? unit.Raw[0x1A] : (byte)0;
            byte landFormation = unit.Raw.Length > 0x1B ? unit.Raw[0x1B] : (byte)0;
            var target = MemorySnapshotDecoder.DecodeUnitTarget(unit, active);
            records.Add(new RawUnitRecord(unit.Slot, unit.LeaderId, targetType, targetId,
                target?.Kind, target?.TargetLeaderId, fullSnapshots ? unit.Raw : [],
                troops, landFormation, morale));
        }
        return records;
    }

    private IReadOnlyList<ForceRosterRecord> ReadForces(ulong persons)
    {
        byte[] pointer = memory.Read(checked(root + 0xDCA0), 8);
        ulong forces = U64(pointer, 0);
        if (forces < 0x10000 || forces % 8 != 0) return [];
        byte[] rows = memory.Read(forces, 52 * 0x1D0);
        var roster = new List<ForceRosterRecord>(51);
        for (int force = 1; force < 52; force++)
        {
            int offset = force * 0x1D0;
            int rulerId = U16(rows, offset + 0x10);
            int index = PersonIndex(rulerId);
            if (index <= 0 || index > layout.PersonCount) continue;
            byte[] person = memory.Read(checked(persons + (ulong)(index * layout.PersonStride)),
                layout.PersonStride);
            if (U16(person, 0x10) != rulerId) continue;
            string ruler = ReadName(person.AsSpan(0x12, 0x12)) +
                ReadName(person.AsSpan(0x24, 0x12));
            int colorId = rows[offset + 0x49];
            int color = colorId < ForceColors.Length ? ForceColors[colorId] : 0x888888;
            roster.Add(new ForceRosterRecord(force, ruler, color, rulerId));
        }
        return roster.Count > 0 ? roster : [];
    }

    private IReadOnlyList<RawDamageEvent> ReadDamageRing(ulong cities,
        IReadOnlyList<RawUnitRecord> units, IReadOnlyList<RawFootholdEvidence> footholds,
        DateTimeOffset observedAt)
    {
        byte[] ring = memory.Read(checked(moduleBase + SiegeBufferRva), 8 + SiegeRingCapacity * 16);
        ulong counter = U64(ring, 0);
        if (counter > 1_000_000_000UL)
            throw new InvalidDataException("伤害环计数超出可信范围");
        if (_lastDamageCounter is not ulong previous)
        {
            _lastDamageCounter = counter;
            return []; // Baseline: earlier entries must not become new events.
        }
        if (counter < previous)
        {
            _lastDamageCounter = counter;
            _damageGeneration++;
            return []; // A load reset the ring; its previous content is not fresh evidence.
        }
        if (counter == previous) return [];
        ulong start = counter - previous > SiegeRingCapacity ? counter - SiegeRingCapacity : previous;
        ulong firstUnit = unitVtable is not null && units.Count > 0
            ? Try(() => U64(memory.Read(checked(root + 0x7DF60), 8), 0), 0UL) : 0;
        var result = new List<RawDamageEvent>();
        for (ulong ordinal = start; ordinal < counter; ordinal++)
        {
            int offset = 8 + (int)(ordinal & (SiegeRingCapacity - 1)) * 16;
            int target = U16(ring, offset + 2);
            if (target == 0xFFFF)
            {
                int delta = BinaryPrimitives.ReadInt32LittleEndian(ring.AsSpan(offset, 4));
                ushort low = U16(ring, offset + 4);
                if (delta is >= 0 or < -60000) continue;
                int? cityId = UniqueCityPointer(low, cities, footholds);
                if (cityId is int id)
                    result.Add(new RawDamageEvent(ordinal, "soldier", id, 0,
                        -delta, null, null, low));
            }
            else if (target == 0)
            {
                int leader = U16(ring, offset);
                int amount = U16(ring, offset + 4);
                ushort low = U16(ring, offset + 6);
                if (leader is < 1 or > 6000 || amount == 0) continue;
                var source = ResolveSourcePointer(low, firstUnit, cities, units, footholds);
                result.Add(new RawDamageEvent(ordinal, "unit", 0, leader,
                    amount, source.AttackerId, source.AttackerCityId, low));
            }
        }
        _lastDamageCounter = counter;
        return result;
    }

    private static (int? AttackerId, int? AttackerCityId) ResolveSourcePointer(ushort low,
        ulong firstUnit, ulong cities, IReadOnlyList<RawUnitRecord> units,
        IReadOnlyList<RawFootholdEvidence> footholds)
    {
        if (low == 0) return (null, null);
        var matches = new List<(int? Officer, int? City)>();
        if (firstUnit >= 0x10000)
            foreach (var unit in units)
                if (((firstUnit + (ulong)(unit.Slot * UnitStride)) & 0xFFFF) == low &&
                    unit.LeaderId is >= 1 and <= 6000)
                    matches.Add((unit.LeaderId, null));
        foreach (var foothold in footholds)
        {
            ulong address = foothold.IsGate
                ? cities + 0xD410 + (ulong)((foothold.CityId - 52) * GateStride)
                : cities + (ulong)(foothold.CityId * CityStride);
            if ((address & 0xFFFF) == low) matches.Add((null, foothold.CityId));
        }
        return matches.Count == 1 ? matches[0] : (null, null);
    }

    private static int? UniqueCityPointer(ushort low, ulong cities,
        IReadOnlyList<RawFootholdEvidence> footholds)
    {
        if (low == 0) return null;
        var matches = footholds.Where(x =>
        {
            ulong address = x.IsGate
                ? cities + 0xD410 + (ulong)((x.CityId - 52) * GateStride)
                : cities + (ulong)(x.CityId * CityStride);
            return (address & 0xFFFF) == low;
        }).Take(2).ToArray();
        return matches.Length == 1 ? matches[0].CityId : null;
    }

    private static int PersonIndex(int id)
    {
        if (id is >= 1 and <= 1000) return id;
        return id switch
        {
            >= 2001 and <= 2100 => id - 1000,
            >= 3001 and <= 3150 => id - 1600,
            >= 4001 and <= 4200 => id - 2900,
            >= 5001 and <= 5100 => id - 3700,
            >= 5101 and <= 5200 => id - 3550,
            _ => -1,
        };
    }

    private static bool ValidCjkName(string name, int maxLength) =>
        name.Length is >= 1 && name.Length <= maxLength &&
        name.All(c => c is >= '\u3400' and <= '\u9FFF');

    private static string ReadName(ReadOnlySpan<byte> bytes) =>
        Encoding.Unicode.GetString(bytes).Split('\0', 2)[0].Trim();

    private static T Try<T>(Func<T> reader, T fallback)
    {
        try { return reader(); }
        catch (Exception error) when (Recoverable(error)) { return fallback; }
    }

    private static T Try<T>(Func<T> reader, T fallback, out bool valid)
    {
        try { T value = reader(); valid = true; return value; }
        catch (Exception error) when (Recoverable(error))
        {
            valid = false;
            return fallback;
        }
    }

    private static bool Recoverable(Exception error) => error is IOException or InvalidDataException
        or ArgumentException or OverflowException or UnauthorizedAccessException;

    private static ushort U16(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(offset, 2));
    private static uint U32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));
    private static ulong U64(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset, 8));
}
