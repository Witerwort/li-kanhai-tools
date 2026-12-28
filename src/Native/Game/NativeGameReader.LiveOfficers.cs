using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record LiveField(string Group, string Name, int Offset, int Width, int Count, int Min, int Max, bool Text = false);
    internal static readonly LiveField[] LiveFields =
    [
        new("基本", "姓", 0x12, 18, 1, 0, 8, true),
        new("基本", "名", 0x24, 18, 1, 0, 8, true),
        new("基本", "字", 0x36, 18, 1, 0, 8, true),
        new("基本", "拼音", 0x48, 50, 1, 0, 24, true),
        new("基本", "头像编号", 0xDE, 2, 1, 0, 65534),
        new("基本", "性别", 0xE1, 1, 1, 0, 1),
        new("基本", "登场年", 0xE2, 2, 1, 0, 350),
        new("基本", "生年", 0xE4, 2, 1, 0, 350),
        new("基本", "卒年", 0xE6, 2, 1, 0, 350),
        new("基本", "忠诚", 0x120, 1, 1, 0, 255),
        new("基本", "官职编号", 0x11F, 1, 1, 0, 255),
        new("基本", "相性", 0xF6, 1, 1, 0, 149),
        new("能力与配备", "统率", 0x124, 1, 1, 0, 255),
        new("能力与配备", "武力", 0x125, 1, 1, 0, 255),
        new("能力与配备", "智力", 0x126, 1, 1, 0, 255),
        new("能力与配备", "政治", 0x127, 1, 1, 0, 255),
        new("能力与配备", "魅力", 0x128, 1, 1, 0, 255),
        new("能力与配备", "个性", 0x150, 2, 5, 0, 355),
        new("能力与配备", "战法", 0x168, 1, 10, 0, 200),
        new("能力与配备", "主义", 0x184, 1, 1, 0, 6),
        new("能力与配备", "政策编号", 0x185, 1, 1, 0, 120),
        new("能力与配备", "施政等级", 0x1BA, 1, 1, 0, 6),
        new("关系与内心", "家族组", 0xEA, 2, 1, 0, 6000),
        new("关系与内心", "父亲", 0xEC, 2, 1, 0, 6000),
        new("关系与内心", "母亲", 0xEE, 2, 1, 0, 6000),
        new("关系与内心", "配偶", 0xF2, 2, 1, 0, 6000),
        new("关系与内心", "结义组", 0xF4, 2, 1, 0, 6000),
        new("关系与内心", "亲爱", 0xF8, 2, 8, 0, 6000),
        new("关系与内心", "厌恶", 0x108, 2, 8, 0, 6000),
        .. RosterDocument.HeartNames.Select((name, index) => new LiveField("关系与内心", name, 0x1A2 + 2 * index, 2, 1, 1, 5))
    ];
    private const int LiveFormationOffset = 0x164;
    private const uint LiveFormationMask = 0x7FE;
    internal sealed record LiveBattle(int ProcessId, long ProcessStarted, long RootPointer, long Root,
        long People, long Calendar, ushort Year);
    internal sealed record LiveOfficerRow(ushort Id, string Name, byte Status, int CityId, string City)
    {
        public int ForceId { get; init; }
        public string State => Status switch
        {
            1 => "君主", 2 => "都督", 3 => "太守", 4 => "一般", 5 => "在野", 6 => "俘虏",
            7 => "未登场", 8 => "未发现", 9 => "死亡", _ => "未使用"
        };
        public string Label => $"{Id:D4}  {Name} · {Status:D2} {State}";
    }
    internal sealed record LiveCity(int Id, string Name, int CorpsId, int ForceId);
    internal sealed record LiveForce(int Id, string Name);
    internal sealed record LiveOfficerCatalog(LiveBattle Battle, LiveOfficerRow[] Officers, LiveCity[] Cities)
    {
        public LiveForce[] Forces { get; init; } = [];
    }
    internal sealed record LiveOfficerSnapshot(LiveBattle Battle, ushort Id, byte[] Bytes);
    internal sealed record LiveOfficerWrite(int Offset, byte[] Before, byte[] After);

    internal static string? LiveTransferUnavailable(byte[] record, LiveCity[] cities)
    {
        int home = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0x11A));
        var source = cities.SingleOrDefault(city => city.Id == home);
        if (home is < 1 or > 46 || source is null || source.CorpsId != record[0x118] || source.ForceId is < 1 or >= 46)
            return "调动需要武将驻在所属势力的普通城市。";
        if (BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0x11C)) != home || (record[0x196] & 1) != 0)
            return "请先让武将回到驻城并空闲，再办理调动。";
        return null;
    }

    private LiveBattle CurrentLiveBattle()
    {
        if (_persons == 0) throw new InvalidOperationException("请先载入存档并进入战局地图。");
        RequireLiveBytes(0x21D6F0, "85D27908C6811E01000000C3B8090000003BD00F4FD088911E010000C3");
        RequireLiveBytes(0x544827, "66898B1A010000");
        RequireLiveBytes(0x54484B, "6689839E010000");
        // This getter and both relationship readers identify the person-table layout.
        long rootPointer = VerifyRelationshipReader(0x20B709, LikeOffset);
        if (rootPointer != VerifyRelationshipReader(0x2092E9, LikeOffset + RelationBytes / 2))
            throw new NotSupportedException("无法核对当前游戏的武将记录布局。");
        long calendar = TryUInt64(_root + CalendarPointerOffset);
        if (calendar < 0x10000) throw new InvalidOperationException("请先载入存档并进入战局地图。");
        ushort year = ReadUInt16(calendar + CalendarYearOffset);
        if (year is 0 or > 349) throw new InvalidOperationException("当前战局年份无法识别。");
        using var process = System.Diagnostics.Process.GetProcessById(ProcessId);
        var battle = new LiveBattle(ProcessId, process.StartTime.ToFileTimeUtc(), rootPointer, _root, _persons, calendar, year);
        CheckLiveBattle(battle);
        return battle;
    }

    private void RequireLiveBytes(int rva, string expectedHex)
    {
        var expected = Convert.FromHexString(expectedHex);
        if (!Read(_moduleBase + rva, expected.Length).AsSpan().SequenceEqual(expected))
            throw new NotSupportedException("当前简中主程序的武将编辑布局未通过校验。");
    }

    private void CheckLiveBattle(LiveBattle battle)
    {
        if (battle.ProcessId != ProcessId || battle.Root != _root || battle.People != _persons ||
            TryUInt64(battle.RootPointer) != _root || TryUInt64(_root + 0x148) != _persons ||
            TryUInt64(_root + CalendarPointerOffset) != battle.Calendar ||
            ReadUInt16(battle.Calendar + CalendarYearOffset) != battle.Year)
            throw new IOException("游戏或战局已变化，请重新连接并读取武将。");
    }

    public LiveOfficerCatalog LoadLiveOfficers()
    {
        var battle = CurrentLiveBattle();
        var data = Read(_persons, (PersonCount + 1) * PersonStride);
        var pointers = Read(_root + 0x148, (MaxPersonId + 1) * sizeof(long));
        var corpsTable = Read(_corps, CorpsCount * CorpsStride);
        int ForceForCorps(int id) => id is > 0 and < CorpsCount ? corpsTable[id * CorpsStride + 0x10] : 0;
        var rows = new List<LiveOfficerRow>();
        for (int slot = 1; slot <= PersonCount; slot++)
        {
            var record = data.AsSpan(slot * PersonStride, PersonStride);
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(record[PersonIdOffset..]);
            byte state = record[PersonStatusOffset];
            if (state is 0 or > 9 || PersonIndex(id) != slot ||
                BinaryPrimitives.ReadInt64LittleEndian(pointers.AsSpan(id * sizeof(long))) != _persons + slot * PersonStride)
                continue;
            string name = DecodeName(record.Slice(0x12, 18)) + DecodeName(record.Slice(0x24, 18));
            if (name.Length == 0) continue;
            int city = BinaryPrimitives.ReadUInt16LittleEndian(record[0x11A..]);
            rows.Add(new LiveOfficerRow(id, name, state, city, city > 0 && city < _cityNames.Length ? _cityNames[city] : "无")
                { ForceId = ForceForCorps(record[0x118]) });
        }
        if (!rows.Any(row => row.Status == 1))
            throw new InvalidOperationException("请先载入存档并进入战局地图。");
        var cities = new List<LiveCity>();
        for (int slot = 1; slot <= CityCount; slot++)
        {
            long address = _cities + slot * CityStride;
            int id = ReadUInt16(address + 0x4E);
            if (id is < 1 or > CityCount || Read(address + 0x69, 1)[0] != 0) continue;
            int corps = Read(address + 0x30, 1)[0];
            cities.Add(new(id, _cityNames[id], corps, ForceForCorps(corps)));
        }
        var roster = rows.ToDictionary(row => row.Id);
        var forces = Enumerable.Range(1, ForceCount - 1).Select(id =>
        {
            ushort ruler = ReadUInt16(_forces + id * ForceStride + 0x10);
            return roster.TryGetValue(ruler, out var row) && row.Status == 1 && row.ForceId == id
                ? new LiveForce(id, row.Name + "势力") : null;
        }).OfType<LiveForce>().ToArray();
        CheckLiveBattle(battle);
        return new(battle, rows.OrderBy(row => row.Id).ToArray(), cities.OrderBy(city => city.Id).ToArray()) { Forces = forces };
    }

    private int LiveForceForCorps(int id) => id is > 0 and < CorpsCount ? Read(_corps + id * CorpsStride + 0x10, 1)[0] : 0;

    private long LiveOfficerAddress(ushort id)
    {
        int slot = PersonIndex(id);
        if (slot < 1) throw new IOException("武将编号不属于当前名册。");
        long address = _persons + slot * PersonStride;
        if (TryUInt64(_root + 0x148 + id * sizeof(long)) != address ||
            ReadUInt16(address + PersonIdOffset) != id)
            throw new IOException($"武将 {id} 的记录已变化，请重新读取。");
        return address;
    }

    public LiveOfficerSnapshot LoadLiveOfficer(LiveBattle expected, ushort id)
    {
        var battle = CurrentLiveBattle();
        if (battle != expected) throw new IOException("游戏或战局已变化，请重新连接。");
        var bytes = Read(LiveOfficerAddress(id), PersonStride);
        CheckLiveBattle(battle);
        if (bytes[PersonStatusOffset] is 0 or > 9) throw new IOException("武将已离开当前剧本。");
        return new(battle, id, bytes);
    }

    internal static string FormatLiveField(byte[] record, LiveField field)
    {
        if (field.Text) return DecodeName(record.AsSpan(field.Offset, field.Width));
        if (field.Offset is >= 0x1A2 and < 0x1BA)
        {
            short raw = BinaryPrimitives.ReadInt16LittleEndian(record.AsSpan(field.Offset));
            return ((raw + 20) / 10 + 1).ToString();
        }
        var numbers = Enumerable.Range(0, field.Count).Select(i =>
            field.Width == 1 ? (int)record[field.Offset + i] :
            BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(field.Offset + i * field.Width)));
        return field.Count == 1 ? numbers.Single().ToString() : string.Join(", ", numbers.Where(number => number != 0));
    }

    internal static int[] LiveFormations(byte[] bytes) => Enumerable.Range(1, 10)
        .Where(id => (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(LiveFormationOffset)) & (1u << id)) != 0).ToArray();

    internal static bool MissingCustomHeart(LiveOfficerSnapshot officer) => officer.Id is >= 3001 and <= 3150 &&
        officer.Bytes.AsSpan(0x1A2, 24).IndexOfAnyExcept((byte)0) == -1;

    internal static int[]? GetMissingLiveHeart(LiveOfficerSnapshot officer, string executable)
    {
        if (!MissingCustomHeart(officer)) return null;
        var source = new RosterSource(() => Path.Combine(Path.GetDirectoryName(executable)!, "0010_SC", "fixdataex.s14"));
        const string filename = "editdataexSC.s14";
        try
        {
            var file = new RosterDocument(Path.Combine(source.Profile(filename), filename), RosterKind.CustomOfficer, requireExisting: true);
            string name = DecodeName(officer.Bytes.AsSpan(0x12, 18)) + DecodeName(officer.Bytes.AsSpan(0x24, 18));
            if (file.Entries().Any(entry => entry.Id == officer.Id && entry.Name == name) &&
                file.ReadCustomHeart(officer.Id) is { } saved)
                return saved;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { }
        return DefaultCustomHeart(officer.Id);
    }

    // Keep the same fixed-ID default as PersistentHeart::Legacy.
    internal static int[] DefaultCustomHeart(ushort id)
    {
        uint seed = unchecked((uint)(id - 3001) * 0x9E3779B9u + 0x7F4A7C15u);
        if (seed == 0) seed = 0x7F4A7C15u;
        var values = new int[12];
        for (int index = 0; index < values.Length; index++)
        {
            seed ^= seed << 13;
            seed ^= seed >> 17;
            seed ^= seed << 5;
            values[index] = (seed % 20) switch { < 2 => -20, < 5 => -10, < 10 => 0, < 15 => 10, _ => 20 };
        }
        Array.Clear(values, 3, 3);
        values[3 + seed % 3] = 20;
        return values;
    }

    internal static LiveOfficerWrite[] PlanLiveEdits(byte[] record, IReadOnlyDictionary<LiveField, string> changes,
        IReadOnlyCollection<int>? formations, ushort year, int? returnCity)
        => PlanLivePlacement(record, changes, formations, year, returnCity, 0, null);

    private static LiveOfficerWrite[] PlanLivePlacement(byte[] record, IReadOnlyDictionary<LiveField, string> changes,
        IReadOnlyCollection<int>? formations, ushort year, int? destination, int corps, int[]? restoredHeart,
        bool transfer = false, bool changesForce = false, bool preserveDisplayValues = true)
    {
        var plan = new LivePlacementPlan(record);
        plan.Fields(changes, preserveDisplayValues);
        if (formations is not null) plan.Formations(formations);
        if (destination is int city)
        {
            byte state = record[PersonStatusOffset];
            LiveOfficerRules.RequirePlacement(city, corps, CorpsCount, state, transfer);
            LiveOfficerRules.RequireSeparatePlacement(changes.Count, formations is not null);
            plan.Years(state, year);
            plan.Place(city, corps, year, restoredHeart, transfer, changesForce);
        }
        return plan.Writes.ToArray();
    }

    private sealed class LivePlacementPlan(byte[] record)
    {
        internal readonly List<LiveOfficerWrite> Writes = [];

        private void Add(int offset, byte[] after)
        {
            byte[] before = record.AsSpan(offset, after.Length).ToArray();
            if (!before.AsSpan().SequenceEqual(after)) Writes.Add(new(offset, before, after));
        }

        private void Word(int offset, ushort value)
        {
            var bytes = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            Add(offset, bytes);
        }

        internal void Fields(IReadOnlyDictionary<LiveField, string> changes, bool preserveDisplayValues)
        {
            foreach (var (field, value) in changes)
            {
                if (!LiveFields.Contains(field)) throw new ArgumentException("未知武将字段。");
                if (preserveDisplayValues && value == FormatLiveField(record, field)) continue;
                var bytes = new byte[field.Width * field.Count];
                if (field.Text)
                {
                    LiveOfficerRules.RequireText(value, field.Name, field.Max);
                    new UnicodeEncoding(false, false, true).GetBytes(value, bytes);
                }
                else
                {
                    var numbers = LiveOfficerRules.Numbers(value, field.Name, field.Count, field.Min, field.Max);
                    for (int i = 0; i < numbers.Length; i++)
                    {
                        int number = numbers[i];
                        if (field.Offset is >= 0x1A2 and < 0x1BA) number = (number - 3) * 10;
                        if (field.Width == 1) bytes[i] = (byte)number;
                        else BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * field.Width), unchecked((short)number));
                    }
                }
                Add(field.Offset, bytes);
            }
        }

        internal void Formations(IReadOnlyCollection<int> formations)
        {
            uint mask = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(LiveFormationOffset)) & ~LiveFormationMask;
            mask |= LiveOfficerRules.FormationBits(formations);
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, mask);
            Add(LiveFormationOffset, bytes);
        }

        internal void Years(byte state, ushort year)
        {
            ushort debut = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0xE2));
            ushort birth = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0xE4));
            ushort death = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(0xE6));
            var years = LiveOfficerRules.Years(state, year, debut, birth, death);
            if (years.Debut is ushort start) Word(0xE2, start);
            if (years.Birth is ushort born) Word(0xE4, born);
            if (years.Death is ushort end) Word(0xE6, end);
        }

        private void RestoreHeart(int[] restoredHeart)
        {
            var heart = new byte[24];
            for (int i = 0; i < 12; i++)
                BinaryPrimitives.WriteInt16LittleEndian(heart.AsSpan(i * 2), (short)restoredHeart[i]);
            Add(0x1A2, heart);
        }

        internal void Place(int city, int corps, ushort year, int[]? restoredHeart, bool transfer, bool changesForce)
        {
            if (restoredHeart is not null) RestoreHeart(restoredHeart);
            Add(0x118, [(byte)corps]);
            Word(0x11A, (ushort)city);
            Word(0x11C, (ushort)city);
            if (transfer && changesForce) Add(0x11F, [0]);
            if (!transfer || changesForce)
                Add(0x120, [LiveOfficerRules.InitialLoyalty((record[0x197] & 0x20) != 0, corps)]);
            if (!transfer) Word(0x19E, corps == 0 ? (ushort)0 : year);
            Add(PersonStatusOffset, [corps == 0 ? (byte)5 : (byte)4]);
        }
    }

    public LiveOfficerSnapshot SaveLiveOfficer(LiveOfficerSnapshot expected,
        IReadOnlyDictionary<LiveField, string> changes, IReadOnlyCollection<int>? formations, int? returnCity = null, int forceId = 0)
    {
        if (!_writable) throw new InvalidOperationException("游戏进程未以写入权限打开。");
        var current = LoadLiveOfficer(expected.Battle, expected.Id);
        if (current.Bytes[PersonStatusOffset] != expected.Bytes[PersonStatusOffset])
            throw new IOException("武将状态已变化，请重新读取。");
        int corps = 0;
        long destinationAddress = 0;
        bool transfer = returnCity.HasValue && expected.Bytes[PersonStatusOffset] == 4;
        bool changesForce = false;
        if (returnCity is int city)
            (corps, destinationAddress, changesForce) = PrepareLiveDestination(city, forceId, transfer, current, expected);
        long address = LiveOfficerAddress(expected.Id);
        var heart = returnCity.HasValue && !transfer ? GetMissingLiveHeart(expected, ExecutablePath) : null;
        var edits = PlanLivePlacement(expected.Bytes, changes, formations, expected.Battle.Year, returnCity, corps, heart, transfer, changesForce);
        RequireCurrentFields(current, edits);
        using var registration = returnCity.HasValue && !LiveRosterContains(address)
            ? OpenLiveRosterRegistration()
            : null;
        ApplyLiveWrites(edits, () =>
        {
            CheckLiveBattle(expected.Battle);
            if (LiveOfficerAddress(expected.Id) != address)
                throw new IOException("武将记录已变化。");
            if (transfer && (Read(address + PersonStatusOffset, 1)[0] != 4 || (Read(address + 0x196, 1)[0] & 1) != 0))
                throw new IOException("武将身份或任务状态已变化，请重新读取。");
            if (returnCity is int target &&
                (TryUInt64(_root + 0xDAA8) != _cities || ReadUInt16(destinationAddress + 0x4E) != target ||
                 Read(destinationAddress + 0x69, 1)[0] != 0 ||
                 (forceId != 0 && (Read(destinationAddress + 0x30, 1)[0] != corps || LiveForceForCorps(corps) != forceId))))
                throw new IOException("目标城市或归属已变化，请重新读取战局。");
        }, (edit) => Read(address + edit.Offset, edit.Before.Length),
            (edit, bytes) => WriteLiveField(address + edit.Offset, bytes),
            registration is null ? null : () => RegisterLiveOfficer(registration, address));
        return LoadLiveOfficer(expected.Battle, expected.Id);
    }

    private void WriteLiveField(long address, byte[] bytes)
    {
        if (!WriteProcessMemory(_handle, new IntPtr(address), bytes, (nuint)bytes.Length, out nuint written)
            || written != (nuint)bytes.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "武将字段写入失败。");
    }

    private static void RequireCurrentFields(LiveOfficerSnapshot current, LiveOfficerWrite[] edits)
    {
        foreach (var edit in edits)
            if (!current.Bytes.AsSpan(edit.Offset, edit.Before.Length).SequenceEqual(edit.Before))
                throw new IOException("待改字段已经变化，请重新读取武将。");
    }

    private (int Corps, long DestinationAddress, bool ChangesForce) PrepareLiveDestination(int city, int forceId,
        bool transfer, LiveOfficerSnapshot current, LiveOfficerSnapshot expected)
    {
        int corps = 0;
        bool changesForce = false;
        var catalog = LoadLiveOfficers();
        var option = catalog.Cities.SingleOrDefault(option => option.Id == city);
        if (option is null)
            throw new InvalidOperationException("该城市目前不在战局中。");
        long destinationAddress = CityRecord(city);
        if (forceId != 0)
        {
            if (forceId >= 46 || !catalog.Forces.Any(force => force.Id == forceId) || option.ForceId != forceId)
                throw new InvalidOperationException("请选择目标势力所属的城市。");
            corps = option.CorpsId;
        }
        if (transfer)
        {
            LiveOfficerRules.RequireTransferForce(forceId);
            if (LiveTransferUnavailable(current.Bytes, catalog.Cities) is { } reason)
                throw new InvalidOperationException(reason);
            EnsureOfficerUnassigned(expected.Id);
            int sourceCity = BinaryPrimitives.ReadUInt16LittleEndian(current.Bytes.AsSpan(0x11A));
            changesForce = catalog.Cities.Single(candidate => candidate.Id == sourceCity).ForceId != forceId;
        }
        return (corps, destinationAddress, changesForce);
    }

    private void EnsureOfficerUnassigned(ushort id)
    {
        foreach (uint member in LiveAssignedOfficerIds()) RequireUnassigned(member, id);
    }

    private IEnumerable<uint> LiveAssignedOfficerIds()
    {
        // The game's command-member lookup (RVA 208A30) walks these two handle pools.
        RequireLiveBytes(0x208A3A, "488B057F07DC01488BF1488B9028510800");
        long manager = TryUInt64(_root + 0x85128);
        if (manager < 0x10000) throw new IOException("行动命令尚未加载。");
        long handle = TryUInt64(manager + 0x18);
        if (handle == 0) yield break;
        long commands = TryUInt64(_moduleBase + 0x201C350);
        long members = TryUInt64(_moduleBase + 0x19E0C10);
        if (commands == 0 || members == 0) throw new IOException("行动命令无法确认。");
        uint ReadIndex(long address) => BinaryPrimitives.ReadUInt32LittleEndian(Read(address, 4));
        uint commandIndex = ReadIndex(handle);
        uint commandCount = ReadIndex(_moduleBase + 0x201C380);
        uint memberCount = ReadIndex(_moduleBase + 0x19E0C40);
        if (commandIndex >= commandCount) throw new IOException("行动命令索引无法确认。");
        var seen = new HashSet<long>();
        for (long node = TryUInt64(commands + commandIndex * 8L); node != 0; node = TryUInt64(node + 8))
        {
            RequireUniqueMember(seen, node, 20000, "行动命令链无法确认。");
            long command = TryUInt64(node);
            if (command == 0) continue;
            long memberHandle = TryUInt64(command + 0x20);
            if (memberHandle == 0) continue;
            uint index = ReadIndex(memberHandle);
            if (index >= memberCount) continue;
            var assigned = new HashSet<long>();
            for (long person = TryUInt64(members + index * 8L); person != 0; person = TryUInt64(person + 8))
            {
                RequireUniqueMember(assigned, person, 1651, "行动人员名单无法确认。");
                yield return ReadIndex(person);
            }
        }
    }

    private static void RequireUniqueMember(HashSet<long> seen, long value, int limit, string error)
    {
        if (!seen.Add(value) || seen.Count > limit) throw new IOException(error);
    }

    private static void RequireUnassigned(uint member, ushort id)
    {
        if (member == id) throw new InvalidOperationException("该武将仍有已下达的任务，请在游戏里取消或完成后再调动。");
    }

    internal static void ApplyLiveWrites(IEnumerable<LiveOfficerWrite> edits, Action check,
        Func<LiveOfficerWrite, byte[]> read, Action<LiveOfficerWrite, byte[]> write, Action? complete = null,
        Action? checkRollback = null, Action? rollbackCompleted = null)
    {
        var attempted = new Stack<LiveOfficerWrite>();
        int position = 0;
        string phase = "准备写入";
        try
        {
            foreach (var edit in edits)
            {
                position = attempted.Count + 1;
                phase = "写入前检查";
                check();
                if (!read(edit).AsSpan().SequenceEqual(edit.Before))
                    throw new IOException("武将数据在写入前发生变化。");
                attempted.Push(edit);
                phase = "写入";
                write(edit, edit.After);
                phase = "回读校验";
                if (!read(edit).AsSpan().SequenceEqual(edit.After))
                    throw new IOException("武将字段写入后回读校验失败。");
            }
            position = 0;
            phase = "提交后复核";
            check();
            complete?.Invoke();
        }
        catch (Exception error) when (attempted.Count > 0 && error is not LiveRosterRegistrationUncertainException)
        {
            var failures = new List<(int Item, Exception Error)>();
            int index = attempted.Count;
            foreach (var edit in attempted)
            {
                int item = index--;
                try
                {
                    (checkRollback ?? check)();
                    var current = read(edit);
                    int prefix = 0;
                    while (prefix < current.Length && current[prefix] == edit.After[prefix]) prefix++;
                    if (!current.AsSpan(prefix).SequenceEqual(edit.Before.AsSpan(prefix)))
                    {
                        failures.Add((item, new IOException("当前内容已变化，未覆盖。")));
                        continue;
                    }
                    if (!current.AsSpan().SequenceEqual(edit.Before)) write(edit, edit.Before);
                    if (!read(edit).AsSpan().SequenceEqual(edit.Before))
                        failures.Add((item, new IOException("回退后校验不符。")));
                }
                catch (Exception rollbackError) { failures.Add((item, rollbackError)); }
            }
            if (failures.Count == 0)
                rollbackCompleted?.Invoke();
            throw WriteFailure(position, phase, error, attempted.Count, failures);
        }
    }

    private static IOException WriteFailure(int position, string phase, Exception error, int attempted,
        IReadOnlyList<(int Item, Exception Error)> failures)
    {
        string item = position > 0 ? $"第 {position} 项" : "";
        string first = $"{item}{phase}失败：{error.Message}";
        if (failures.Count == 0) return new IOException($"{first} 已回退本次改动。", error);
        string details = string.Join(Environment.NewLine,
            failures.Select(failure => $"第 {failure.Item} 项回退失败：{failure.Error.Message}"));
        var causes = new AggregateException(failures.Select(failure => failure.Error).Prepend(error));
        return new IOException($"{first}{Environment.NewLine}{details}{Environment.NewLine}" +
            $"已尝试 {attempted} 项，其中 {attempted - failures.Count} 项已回退。部分字段无法确认已回退，请重新读档。", causes);
    }
}
