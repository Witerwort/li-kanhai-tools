using System.Buffers.Binary;
using System.Text;

namespace LiKanhaiTools.Native.Records.Engine;

internal interface IGameMemorySource
{
    byte[] Read(ulong address, int length);
}

internal sealed record RecorderMemoryLayout(
    int CityCount = 51, int CityStride = 0x168,
    int PersonCount = 1650, int PersonStride = 0x200, int PersonStatusOffset = 0x11E,
    int CorpsCount = 52, int CorpsStride = 0x28, int ForceCount = 52,
    int MinimumPlausibleCities = 10, int MinimumPlausiblePeople = 100);

internal sealed record RecorderRootPointers(ulong Persons, ulong Cities, ulong Corps);

internal sealed record DecodedSnapshot(GameSnapshot Snapshot,
    IReadOnlyDictionary<int, string> PersonNames, RecorderRootPointers Pointers,
    IReadOnlyDictionary<int, int> PersonTitleIds)
{
    internal byte[]? RawPeople { get; init; }
}

internal sealed record ActiveArmyUnit(int Slot, int LeaderId, byte[] Raw);
internal sealed record DecodedUnitTarget(int LeaderId, string Kind, int TargetId, int? TargetLeaderId);
internal sealed record DecodedGameLog(int Slot, string FirstText, string SecondText, string CodesHex);

/// <summary>
/// Offline decoder for monitor.py's validated city/person/corps arrays and army unit rows.
/// The injected source supplies exact bytes; this class does not open or modify a process.
/// </summary>
internal static class MemorySnapshotDecoder
{
    private const int UnitCount = 501, UnitStride = 0x200;
    private const int LogCount = 2001, LogStride = 0x140;

    public static IReadOnlyDictionary<int, DecodedGameLog> ReadGameLogs(IGameMemorySource memory,
        ulong root, ulong? expectedVtable = null) =>
        ReadGameLogs(memory, root, expectedVtable, null, null, out _);

    internal static IReadOnlyDictionary<int, DecodedGameLog> ReadGameLogs(IGameMemorySource memory,
        ulong root, ulong? expectedVtable, byte[]? lastBytes,
        IReadOnlyDictionary<int, DecodedGameLog>? previous, out byte[] bytes)
    {
        byte[] pointers = memory.Read(checked(root + 0x795B8), LogCount * 8);
        CheckLength(pointers, LogCount * 8);
        ulong first = U64(pointers, 0);
        if (first < 0x10000) throw new InvalidDataException("CLogData array is not initialized");
        foreach (int slot in new[] { 1, 1000, 2000 })
            if (U64(pointers, slot * 8) != checked(first + (ulong)(slot * LogStride)))
                throw new InvalidDataException("CLogData pointer array is not contiguous");
        bytes = memory.Read(first, LogCount * LogStride);
        byte[] blob = bytes;
        CheckLength(blob, LogCount * LogStride);
        if (expectedVtable is ulong vtable && U64(blob, 0) != vtable)
            throw new InvalidDataException("CLogData vtable mismatch");
        if (previous is not null && blob.AsSpan().SequenceEqual(lastBytes)) return previous;
        var logs = new Dictionary<int, DecodedGameLog>(LogCount);
        for (int slot = 0; slot < LogCount; slot++)
        {
            var row = blob.AsSpan(slot * LogStride, LogStride);
            if (lastBytes?.Length == blob.Length && previous is not null &&
                row.SequenceEqual(lastBytes.AsSpan(slot * LogStride, LogStride)) &&
                previous.TryGetValue(slot, out var unchanged))
            {
                logs[slot] = unchanged;
                continue;
            }
            string firstText = Utf16(row.Slice(0x14, 0x82 - 0x14));
            string secondText = Utf16(row.Slice(0x8A, 0x134 - 0x8A));
            if (firstText.Contains('\ufffd') || secondText.Contains('\ufffd'))
                throw new InvalidDataException("CLogData text decoding failed");
            byte[] codes = new byte[4 + 8 + 6];
            row.Slice(0x10, 4).CopyTo(codes);
            row.Slice(0x82, 8).CopyTo(codes.AsSpan(4));
            row.Slice(0x134, 6).CopyTo(codes.AsSpan(12));
            logs[slot] = new DecodedGameLog(slot, firstText, secondText,
                Convert.ToHexString(codes).ToLowerInvariant());
        }
        return logs;
    }

    public static RecorderRootPointers ReadPointers(IGameMemorySource memory, ulong root)
    {
        ulong persons = U64(memory.Read(checked(root + 0x148), 8), 0);
        ulong cities = U64(memory.Read(checked(root + 0xDAA8), 8), 0);
        ulong corps = U64(memory.Read(checked(root + 0xDE40), 8), 0);
        if (persons < 0x10000 || cities < 0x10000 || corps < 0x10000)
            throw new InvalidDataException("Game arrays are not initialized");
        return new RecorderRootPointers(persons, cities, corps);
    }

    public static DecodedSnapshot ReadSnapshot(IGameMemorySource memory, ulong root,
        RecorderMemoryLayout? layout = null, bool includeNames = true, bool keepRawPeople = false)
    {
        layout ??= new RecorderMemoryLayout();
        ValidateLayout(layout);
        var pointers = ReadPointers(memory, root);
        var citiesRaw = memory.Read(pointers.Cities, checked((layout.CityCount + 1) * layout.CityStride));
        var peopleRaw = memory.Read(pointers.Persons, checked((layout.PersonCount + 1) * layout.PersonStride));
        var corpsRaw = memory.Read(pointers.Corps, checked(layout.CorpsCount * layout.CorpsStride));
        CheckLength(citiesRaw, (layout.CityCount + 1) * layout.CityStride);
        CheckLength(peopleRaw, (layout.PersonCount + 1) * layout.PersonStride);
        CheckLength(corpsRaw, layout.CorpsCount * layout.CorpsStride);

        int ForceFromCorps(int corpsId) => corpsId is > 0 && corpsId < layout.CorpsCount
            ? corpsRaw[corpsId * layout.CorpsStride + 0x10] : 0;

        var cities = DecodeCities(citiesRaw, layout, ForceFromCorps);
        var (people, names, titleIds) = DecodePeople(peopleRaw, layout, ForceFromCorps, includeNames);

        // Gates are a separate array. As in the Python monitor, a failed gate read does not
        // invalidate otherwise plausible city/person arrays.
        try
        {
            byte[] gates = memory.Read(checked(pointers.Cities + 0xD410), 10 * 0xC0);
            CheckLength(gates, 10 * 0xC0);
            for (int i = 0; i < 10; i++)
            {
                var row = gates.AsSpan(i * 0xC0, 0xC0);
                int id = U16(row, 0x4E);
                if (id is < 52 or > 61) continue;
                int force = ForceFromCorps(U16(row, 0x30));
                if (force != 0) cities[id] = force;
            }
        }
        catch (IOException) { }
        return new DecodedSnapshot(new GameSnapshot(cities, people), names, pointers, titleIds)
        {
            RawPeople = keepRawPeople ? peopleRaw : null
        };
    }

    private static void ValidateLayout(RecorderMemoryLayout layout)
    {
        if (layout.CityCount is < 10 or > 51 || layout.PersonCount is < 100 or > 3000 ||
            layout.CityStride < 0x6A || layout.PersonStride < 0x36 ||
            layout.PersonStatusOffset < 6 || layout.PersonStatusOffset + 1 >= layout.PersonStride ||
            layout.CorpsCount is < 2 or > 256 || layout.CorpsStride < 0x11)
            throw new ArgumentOutOfRangeException(nameof(layout), "Unsupported recorder layout");
    }

    private static Dictionary<int, int> DecodeCities(byte[] citiesRaw, RecorderMemoryLayout layout,
        Func<int, int> forceFromCorps)
    {
        var cities = new Dictionary<int, int>();
        for (int slot = 1; slot <= layout.CityCount; slot++)
        {
            var row = citiesRaw.AsSpan(slot * layout.CityStride, layout.CityStride);
            int id = U16(row, 0x4E);
            int corpsId = U16(row, 0x30);
            int force = forceFromCorps(corpsId);
            if (row[0x69] != 0 || id < 1 || id > layout.CityCount || force >= layout.ForceCount) continue;
            if (!cities.TryAdd(id, force)) throw new InvalidDataException($"Duplicate city ID {id}");
        }
        if (cities.Count < layout.MinimumPlausibleCities)
            throw new InvalidDataException($"Only {cities.Count} plausible cities; unsupported layout");
        return cities;
    }

    private static (Dictionary<int, PersonSnapshot> People, Dictionary<int, string> Names, Dictionary<int, int> Titles)
        DecodePeople(byte[] peopleRaw, RecorderMemoryLayout layout, Func<int, int> forceFromCorps, bool includeNames)
    {
        var people = new Dictionary<int, PersonSnapshot>();
        var names = new Dictionary<int, string>();
        var titleIds = new Dictionary<int, int>();
        for (int slot = 1; slot <= layout.PersonCount; slot++)
        {
            var row = peopleRaw.AsSpan(slot * layout.PersonStride, layout.PersonStride);
            int id = U16(row, 0x10);
            int corpsId = row[layout.PersonStatusOffset - 6];
            int status = row[layout.PersonStatusOffset];
            if (corpsId >= layout.CorpsCount) continue;
            int force = forceFromCorps(corpsId);
            if (id == 0 || force >= layout.ForceCount || status > 9) continue;
            if (!people.TryAdd(id, new PersonSnapshot(force, status)))
                throw new InvalidDataException($"Duplicate person ID {id}");
            if (includeNames) names[id] = Utf16(row.Slice(0x12, 0x12)) + Utf16(row.Slice(0x24, 0x12));
            titleIds[id] = row[layout.PersonStatusOffset + 1];
        }
        if (people.Count < layout.MinimumPlausiblePeople)
            throw new InvalidDataException($"Only {people.Count} plausible officers; unsupported layout");
        return (people, names, titleIds);
    }

    /// <summary>Equivalent of the monitor's second full read; discard torn snapshots.</summary>
    public static DecodedSnapshot ReadStableSnapshot(IGameMemorySource memory, ulong root,
        RecorderMemoryLayout? layout = null, bool keepRawPeople = false)
    {
        var first = ReadSnapshot(memory, root, layout, includeNames: false);
        var second = ReadSnapshot(memory, root, layout, keepRawPeople: keepRawPeople);
        if (first.Pointers != second.Pointers ||
            !first.Snapshot.Cities.OrderBy(x => x.Key).SequenceEqual(second.Snapshot.Cities.OrderBy(x => x.Key)) ||
            !first.Snapshot.People.OrderBy(x => x.Key).SequenceEqual(second.Snapshot.People.OrderBy(x => x.Key)) ||
            !first.PersonTitleIds.OrderBy(x => x.Key).SequenceEqual(second.PersonTitleIds.OrderBy(x => x.Key)))
            throw new InvalidDataException("Torn game state read; discard snapshot");
        return second;
    }

    public static IReadOnlyDictionary<int, ActiveArmyUnit> ReadActiveUnits(IGameMemorySource memory,
        ulong root, ulong expectedVtable, bool fullRows = true)
    {
        byte[] pointers = memory.Read(checked(root + 0x7DF60), UnitCount * 8);
        CheckLength(pointers, UnitCount * 8);
        ulong first = U64(pointers, 0);
        if (first < 0x10000) throw new InvalidDataException("CArmyUnitData array is not initialized");
        foreach (int slot in new[] { 1, 250, 500 })
            if (U64(pointers, slot * 8) != checked(first + (ulong)(slot * UnitStride)))
                throw new InvalidDataException("CArmyUnitData pointer array is not contiguous");
        byte[] blob = memory.Read(first, UnitCount * UnitStride);
        CheckLength(blob, UnitCount * UnitStride);
        var active = new Dictionary<int, ActiveArmyUnit>();
        for (int slot = 0; slot < UnitCount; slot++)
        {
            var row = blob.AsSpan(slot * UnitStride, UnitStride);
            if (U64(row, 0) != expectedVtable)
                throw new InvalidDataException($"CArmyUnitData vtable mismatch at slot {slot}");
            if (row[0x10] != 0)
                active[slot] = new ActiveArmyUnit(slot, U16(row, 0x12), (fullRows ? row : row[..0x3C]).ToArray());
        }
        return active;
    }

    public static DecodedUnitTarget? DecodeUnitTarget(ActiveArmyUnit unit,
        IReadOnlyDictionary<int, ActiveArmyUnit> active, int cityCount = 51)
    {
        if (unit.Raw.Length < 0x3C) throw new InvalidDataException("Short army unit row");
        int type = U16(unit.Raw, 0x38), id = U16(unit.Raw, 0x3A);
        if (type == 5 && id >= 1 && id <= Math.Max(cityCount, 61))
            return new DecodedUnitTarget(unit.LeaderId, "city", id, null);
        if (type == 27 && id != unit.Slot && id < UnitCount)
            return new DecodedUnitTarget(unit.LeaderId, "unit", id,
                active.TryGetValue(id, out var other) ? other.LeaderId : null);
        return null;
    }

    private static void CheckLength(byte[] data, int expected)
    {
        if (data.Length != expected) throw new InvalidDataException($"Memory read length {data.Length}, expected {expected}");
    }
    private static ushort U16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset, 2));
    private static ulong U64(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(offset, 8));
    private static string Utf16(ReadOnlySpan<byte> data) =>
        Encoding.Unicode.GetString(data).Split('\0', 2)[0];
}
