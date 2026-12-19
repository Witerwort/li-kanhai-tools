using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    private const int LiveBaseGovernorOffset = 0x2E;
    private const int LiveOfficerCorpsOffset = 0x118;
    private const int LiveOfficerHomeOffset = 0x11A;
    private const int LiveOfficerPositionOffset = 0x11C;
    private const int LiveOfficerPostOffset = 0x11F;

    private sealed record GateTerritory(long AreaAddress, int City, int Force);

    private Dictionary<int, GateTerritory> ReadGateTerritories()
    {
        // The native hex lookup subtracts the contiguous CHex base and divides by 32.
        RequireLiveBytes(0x21D4F0, "482B88E0DF00000FB7461048C1F905");
        long hexes = TryUInt64(_root + 0xDFE0);
        long hexVtable = TryUInt64(hexes);
        if (hexes < 0x10000 || hexVtable < _moduleBase) throw new IOException("关隘地图尚未载入。");
        var gates = new Dictionary<int, GateTerritory>();
        for (int id = 52; id <= 61; id++)
        {
            long record = _cities + LiveGateBase + (id - 52) * LiveGateStride;
            if (ReadUInt16(record + 0x4E) != id) continue;
            ushort hex = ReadUInt16(LiveBaseObject(id) + 0x10);
            if (hex >= 48400 || TryUInt64(hexes + hex * 0x20L) != hexVtable)
                throw new IOException($"关隘 {id} 的地图格未通过校验。");
            ushort region = ReadUInt16(hexes + hex * 0x20L + 0x12);
            if (region is 0 or >= LiveAreaCount) throw new IOException($"关隘 {id} 的区域未通过校验。");
            long area = TryUInt64(_root + LiveAreaTable + region * sizeof(long));
            LiveRecordVtable(area, "CAreaData");
            ushort representative = ReadUInt16(area + 0x3A);
            if (representative >= 48400 || TryUInt64(hexes + representative * 0x20L) != hexVtable)
                throw new IOException($"关隘 {id} 的代表地图格未通过校验。");
            gates.Add(id, new(area, Read(area + 0x35, 1)[0], Read(hexes + representative * 0x20L + 0x14, 1)[0]));
        }
        return gates;
    }

    private LiveRecordField LiveCityDistrictField(LiveCity city, long address, Func<ushort, string> person, Func<int, string> forceName)
    {
        if (city.Id > 46 || city.ForceId is 0 or >= 46) return new("军团", city.CorpsId.ToString("D3"));
        var districts = Enumerable.Range(1, CorpsCount - 1)
            .Where(id => LiveForceForCorps(id) is > 0 and < 46)
            .Select(id => new LiveRecordOption((uint)id, $"{forceName(LiveForceForCorps(id))} · {person(ReadUInt16(_corps + id * CorpsStride + 0x12))}")).ToArray();
        return Number("军团", address + 0x30, 1, CorpsCount - 1, 1) with { Choices = districts };
    }

    private LiveRecordField LiveGateCityField(LiveOfficerCatalog roster, GateTerritory gate)
    {
        if (gate.Force is 0 or >= 46) return new("附属城市", gate.City.ToString("D2"));
        return Number("附属城市", gate.AreaAddress + 0x35, 1, CityCount, 1) with
        {
            Choices = roster.Cities.Where(city => city.ForceId == gate.Force && city.Id <= 46)
                .Select(city => new LiveRecordOption((uint)city.Id, city.Name)).ToArray()
        };
    }

    private Action PlanLiveBaseDistrict(LiveRecordRow row, LiveRecordField field, int destination,
        Action<long, byte[], byte[]> queue)
    {
        RequireLiveBytes(0x2145FE, "488D5730");
        var roster = LoadLiveOfficers();
        int former = int.Parse(field.Value);
        var change = ResolveBaseDistrict(row, field, destination, roster);
        var (city, oldDistrict, force, newDistrict, newForce, _, _) = change;
        var people = PlanDistrictOfficers(roster, change, queue);
        Action? verifyMap = null;
        if (city && newForce != force)
        {
            int[] areas = LiveAreasOfCities(new HashSet<int> { row.Id });
            var rebased = people.Where(person => person.RebasedTo.HasValue).Select(person => person.Id).ToHashSet();
            foreach (int area in areas)
            {
                long record = TryUInt64(_root + LiveAreaTable + area * sizeof(long));
                ushort official = ReadUInt16(record + 0x36);
                if (rebased.Contains(official)) queue(record + 0x36, BitConverter.GetBytes(official), new byte[2]);
            }
            verifyMap = PlanLiveMapOwnership(areas, force, newForce, queue);
        }
        queue(field.Address, [(byte)former], [(byte)destination]);
        return () =>
        {
            if (TryUInt64(_root + 0xDE40) != _corps || LiveForceForCorps(oldDistrict) != force || LiveForceForCorps(newDistrict) != newForce ||
                people.Any(person => LiveOfficerAddress(person.Id) != person.Address ||
                    !MatchesPosition(person.Address + LiveOfficerHomeOffset, person.Home, person.RebasedTo) ||
                    !MatchesPosition(person.Address + LiveOfficerPositionOffset, person.Position,
                        person.Position == person.Home ? person.RebasedTo : null)))
                throw new IOException("据点、军团或驻城武将已变化，请重新读取战局。");
            verifyMap?.Invoke();
        };
        bool MatchesPosition(long address, int previous, int? updated) =>
            ReadUInt16(address) is ushort value && (value == previous || value == updated);
    }

    private sealed record BaseDistrictChange(bool City, int OldDistrict, int Force, int NewDistrict,
        int NewForce, int FallbackCity, HashSet<int> Affected);

    private BaseDistrictChange ResolveBaseDistrict(LiveRecordRow row, LiveRecordField field,
        int destination, LiveOfficerCatalog roster)
    {
        bool city = row.Category == LiveCategory.City;
        var territories = ReadGateTerritories();
        int oldDistrict = row.Owner;
        int force = LiveForceForCorps(oldDistrict);
        LiveGovernanceRules.RequireSource(force);
        var destinationCity = city ? null : roster.Cities.SingleOrDefault(candidate => candidate.Id == destination);
        int newDistrict = city ? destination : destinationCity?.CorpsId ?? 0;
        int newForce = LiveForceForCorps(newDistrict);
        LiveGovernanceRules.RequireDistrict(city, newDistrict, newForce, force);
        if (!city && (!territories.TryGetValue(row.Id, out var currentGate) ||
            currentGate.AreaAddress + 0x35 != field.Address || currentGate.Force != force))
            throw new InvalidOperationException("关隘须选择同势力下的附属城市。");
        int fallbackCity = city ? roster.Cities.FirstOrDefault(candidate => candidate.CorpsId == oldDistrict && candidate.Id != row.Id)?.Id ?? 0 : 0;
        LiveGovernanceRules.RequireFallback(city, fallbackCity);

        var affected = AffectedBases(city, row, field, territories, force);
        return new(city, oldDistrict, force, newDistrict, newForce, fallbackCity, affected);
    }

    private static HashSet<int> AffectedBases(bool city, LiveRecordRow row, LiveRecordField field,
        Dictionary<int, GateTerritory> territories, int force)
    {
        var affected = new HashSet<int> { row.Id };
        if (city)
            foreach (var (id, gate) in territories)
                if (gate.City == row.Id && gate.Force == force) affected.Add(id);
        if (!city && territories.Any(pair => pair.Key != row.Id && pair.Value.AreaAddress + 0x35 == field.Address))
            throw new InvalidOperationException("该区域包含多个关隘，无法单独更改此关隘的附属城市。");
        return affected;
    }

    private List<(ushort Id, long Address, int Home, int Position, int? RebasedTo)> PlanDistrictOfficers(
        LiveOfficerCatalog roster, BaseDistrictChange change, Action<long, byte[], byte[]> queue)
    {
        var (_, oldDistrict, force, newDistrict, newForce, fallbackCity, affected) = change;
        var people = new List<(ushort Id, long Address, int Home, int Position, int? RebasedTo)>();
        if (newDistrict == oldDistrict) return people;
        foreach (var officer in roster.Officers.Where(officer => officer.ForceId == force &&
            affected.Contains(officer.CityId) && officer.Status is >= 1 and <= 4))
        {
            long address = LiveOfficerAddress(officer.Id);
            int position = ReadUInt16(address + LiveOfficerPositionOffset);
            if (Read(address + LiveOfficerCorpsOffset, 1)[0] != oldDistrict)
                throw new IOException($"武将 {officer.Name} 的军团已变化，请重新读取。");
            bool outside = position != officer.CityId;
            bool busy = (Read(address + 0x196, 1)[0] & 1) != 0;
            if (LiveGovernanceRules.Rebase(fallbackCity, newForce, force, outside, officer.Status, busy, officer.Name))
            {
                RebaseOfficer(officer, address, outside, fallbackCity, queue);
                people.Add((officer.Id, address, officer.CityId, position, (ushort)fallbackCity));
                continue;
            }
            EnsureOfficerUnassigned(officer.Id);
            people.Add((officer.Id, address, officer.CityId, position, null));
            queue(address + LiveOfficerCorpsOffset, [(byte)oldDistrict], [(byte)newDistrict]);
            if (newForce != force)
            {
                long adviser = _forces + force * ForceStride + 0x52;
                if (ReadUInt16(adviser) == officer.Id)
                    queue(adviser, BitConverter.GetBytes(officer.Id), new byte[2]);
            }
        }
        return people;
    }

    private void RebaseOfficer(LiveOfficerRow officer, long address, bool outside, int fallbackCity,
        Action<long, byte[], byte[]> queue)
    {
        if (!outside) EnsureOfficerUnassigned(officer.Id);
        ushort home = (ushort)officer.CityId, fallback = (ushort)fallbackCity;
        queue(address + LiveOfficerHomeOffset, BitConverter.GetBytes(home), BitConverter.GetBytes(fallback));
        if (!outside) queue(address + LiveOfficerPositionOffset, BitConverter.GetBytes(home), BitConverter.GetBytes(fallback));
        long homeRecord = home <= CityCount ? CityRecord(home) : _cities + LiveGateBase + (home - 52) * LiveGateStride;
        if (ReadUInt16(homeRecord + LiveBaseGovernorOffset) == officer.Id)
            queue(homeRecord + LiveBaseGovernorOffset, BitConverter.GetBytes(officer.Id), new byte[2]);
        if (officer.Status == 3) queue(address + PersonStatusOffset, [3], [4]);
    }

    private LiveRecordField LiveRulerField(LiveOfficerCatalog roster, int force, long address, ushort ruler, string label)
    {
        var current = roster.Officers.FirstOrDefault(officer => officer.Id == ruler);
        if (current is null || current.CityId is < 1 or > 61)
            return new("君主", label) { ReadOnlyReason = "需要可识别的现任君主和驻地才能办理交接。" };
        var options = roster.Officers.Where(officer =>
            officer.ForceId == force && officer.Status is >= 2 and <= 4)
            .Select(officer => new LiveRecordOption(officer.Id, officer.Name)).Prepend(new(ruler, current.Name)).ToArray();
        return Number("君主", address + 0x10, 2, MaxPersonId, 1) with { Choices = options };
    }

    private LiveRecordField LiveGovernorField(LiveOfficerCatalog roster, LiveCity city, long address)
    {
        ushort current = ReadUInt16(address + LiveBaseGovernorOffset);
        string name = roster.Officers.FirstOrDefault(officer => officer.Id == current)?.Name ?? (current == 0 ? "无" : "未识别");
        string title = city.Id >= 52 ? "守将" : "太守";
        if (city.Id is > 46 and < 52 || city.ForceId is 0 or >= 46 || city.CorpsId == 0)
            return new(title, $"{current:D4} {name}");
        return Number(title, address + LiveBaseGovernorOffset, 2, MaxPersonId) with
        {
            Choices = [new(0, "无"), .. roster.Officers
                .Where(officer => officer.ForceId == city.ForceId && officer.CityId == city.Id && officer.Status is >= 1 and <= 4)
                .Select(officer => new LiveRecordOption(officer.Id, officer.Name))]
        };
    }

    private Action PlanLiveAppointment(LiveRecordRow row, LiveRecordField field, ushort next,
        Action<long, byte[], byte[]> queue)
    {
        RequireLiveBytes(0x2145BE, "488D512E41B802000000");
        ushort former = ushort.Parse(field.Value);
        if (row.Category == LiveCategory.Force) return PlanLiveSuccession(row, field, former, next, queue);
        int city = row.Id, force = LiveForceForCorps(row.Owner);
        LiveGovernanceRules.RequireAppointment(city, force);

        long oldOfficer = GetResident(former);
        long newOfficer = GetResident(next);
        byte oldStatus = oldOfficer == 0 ? (byte)0 : Read(oldOfficer + PersonStatusOffset, 1)[0];
        byte newStatus = newOfficer == 0 ? (byte)0 : Read(newOfficer + PersonStatusOffset, 1)[0];
        LiveGovernanceRules.RequireResidents(former, oldStatus, next, newStatus);
        if (oldStatus == 3) Byte(oldOfficer + PersonStatusOffset, 3, 4);
        if (newStatus == 4) Byte(newOfficer + PersonStatusOffset, 4, 3);
        Word(field.Address, former, next);
        return () =>
        {
            if (TryUInt64(_root + 0xDE40) != _corps || TryUInt64(_root + 0xDAA8) != _cities ||
                (former != 0 && !SameResident(former, oldOfficer)) || (next != 0 && !SameResident(next, newOfficer)))
                throw new IOException("参与任免的武将或归属已变化，请重新读取战局。");
        };

        long GetResident(ushort id)
        {
            if (id == 0) return 0;
            long address = LiveOfficerAddress(id);
            if (!SameResident(id, address) || (Read(address + 0x196, 1)[0] & 1) != 0)
                throw new InvalidOperationException("参与任免的武将须在本城空闲。");
            EnsureOfficerUnassigned(id);
            return address;
        }
        bool SameResident(ushort id, long address) =>
            LiveOfficerAddress(id) == address &&
            ReadUInt16(address + LiveOfficerHomeOffset) == city &&
            ReadUInt16(address + LiveOfficerPositionOffset) == city &&
            LiveForceForCorps(Read(address + LiveOfficerCorpsOffset, 1)[0]) == force;
        void Byte(long address, byte before, byte after)
        {
            if (before != after) queue(address, [before], [after]);
        }
        void Word(long address, ushort before, ushort after)
        {
            byte[] original = new byte[2], updated = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(original, before);
            BinaryPrimitives.WriteUInt16LittleEndian(updated, after);
            queue(address, original, updated);
        }
    }

    private Action PlanLiveCorpsCommander(LiveBattle battle, LiveRecordRow row, LiveRecordField field, ushort next,
        Action<long, byte[], byte[]> queue)
    {
        RequireLiveBytes(0x214228, "488D5712");
        ushort former = ushort.Parse(field.Value);
        if (Read(row.Identity + 0x11, 1)[0] == 1)
        {
            var force = LoadLiveRecords(battle, LiveCategory.Force).Single(force => force.Id == row.Owner);
            var ruler = force.Fields.Single(option => option.Name == "君主");
            if (!ruler.Editable || force.Owner != former) throw new IOException("军团主将与势力君主不一致，请重新读取。");
            return PlanLiveSuccession(force, ruler, former, next, queue);
        }
        long outgoing = LiveOfficerAddress(former), incoming = LiveOfficerAddress(next);
        var previous = Read(outgoing, PersonStride);
        var candidate = Read(incoming, PersonStride);
        if (previous[PersonStatusOffset] != 2 || candidate[PersonStatusOffset] is < 3 or > 4 ||
            !AtCorpsPost(previous) || !AtCorpsPost(candidate))
            throw new InvalidOperationException("请选驻在该军团、当前无任务的现役武将。");
        EnsureOfficerUnassigned(former);
        EnsureOfficerUnassigned(next);

        byte formerRank = LoadLiveOfficers().Cities.Any(city => city.Id == BinaryPrimitives.ReadUInt16LittleEndian(previous.AsSpan(LiveOfficerHomeOffset)) &&
            ReadUInt16(CityRecord(city.Id) + LiveBaseGovernorOffset) == former) ? (byte)3 : (byte)4;
        queue(outgoing + PersonStatusOffset, [2], [formerRank]);
        queue(incoming + PersonStatusOffset, [candidate[PersonStatusOffset]], [2]);
        queue(field.Address, BitConverter.GetBytes(former), BitConverter.GetBytes(next));
        return () =>
        {
            if (LiveOfficerAddress(former) != outgoing || LiveOfficerAddress(next) != incoming ||
                !AtCorpsPost(Read(outgoing, PersonStride)) || !AtCorpsPost(Read(incoming, PersonStride)))
                throw new IOException("军团任免期间武将位置或任务已变化，请重新读取。");
        };

        bool AtCorpsPost(byte[] record) => record[LiveOfficerCorpsOffset] == row.Id &&
            BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerHomeOffset)) ==
            BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset)) &&
            (record[0x196] & 1) == 0;
    }

    private Action PlanLiveSuccession(LiveRecordRow row, LiveRecordField field, ushort former, ushort next,
        Action<long, byte[], byte[]> queue)
    {
        RequireLiveBytes(0x214228, "488D5712");
        long oldOfficer = LiveOfficerAddress(former), newOfficer = LiveOfficerAddress(next);
        var old = Read(oldOfficer, PersonStride);
        var incoming = Read(newOfficer, PersonStride);
        int oldDistrict = old[LiveOfficerCorpsOffset], newDistrict = incoming[LiveOfficerCorpsOffset];
        int oldHome = BinaryPrimitives.ReadUInt16LittleEndian(old.AsSpan(LiveOfficerHomeOffset));
        int newHome = BinaryPrimitives.ReadUInt16LittleEndian(incoming.AsSpan(LiveOfficerHomeOffset));
        ValidateSuccessors(row, former, next, old, incoming, oldDistrict, newDistrict, oldHome, newHome);

        long mainDistrict = _corps + oldDistrict * CorpsStride;
        if (ReadUInt16(mainDistrict + 0x12) != former)
            throw new IOException("未能确认现任君主所在军团的主将。");
        ReplaceReference(mainDistrict + 0x12);
        if (newDistrict != oldDistrict) ReplaceReference(_corps + newDistrict * CorpsStride + 0x12);
        ReplaceReference(BaseAddress(oldHome) + LiveBaseGovernorOffset);
        if (newHome != oldHome) ReplaceReference(BaseAddress(newHome) + LiveBaseGovernorOffset);
        if (ReadUInt16(row.Identity + 0x52) == next) Word(row.Identity + 0x52, next, 0);

        if (oldDistrict != newDistrict)
        {
            queue(oldOfficer + LiveOfficerCorpsOffset, [(byte)oldDistrict], [(byte)newDistrict]);
            queue(newOfficer + LiveOfficerCorpsOffset, [(byte)newDistrict], [(byte)oldDistrict]);
        }
        if (oldHome != newHome)
            ExchangeResidences(former, next, oldOfficer, newOfficer, oldHome, newHome, Word);
        queue(oldOfficer + PersonStatusOffset, [1], [incoming[PersonStatusOffset]]);
        queue(newOfficer + PersonStatusOffset, [incoming[PersonStatusOffset]], [1]);
        if (old[LiveOfficerPostOffset] != 0) queue(oldOfficer + LiveOfficerPostOffset, [old[LiveOfficerPostOffset]], [0]);
        if (incoming[LiveOfficerPostOffset] != 73) queue(newOfficer + LiveOfficerPostOffset, [incoming[LiveOfficerPostOffset]], [73]);
        Word(field.Address, former, next);
        return () =>
        {
            if (TryUInt64(_root + 0xDE40) != _corps || TryUInt64(_root + 0xDAA8) != _cities ||
                LiveOfficerAddress(former) != oldOfficer || LiveOfficerAddress(next) != newOfficer)
                throw new IOException("交接期间武将或据点记录已变化，请重新读取战局。");
        };

        long BaseAddress(int id) => id <= CityCount ? CityRecord(id) : _cities + LiveGateBase + (id - 52) * LiveGateStride;
        void ReplaceReference(long address)
        {
            ushort incumbent = ReadUInt16(address);
            if (LiveGovernanceRules.Exchange(incumbent, former, next) is int replacement)
                Word(address, incumbent, (ushort)replacement);
        }
        void Word(long address, ushort before, ushort after) => queue(address, BitConverter.GetBytes(before), BitConverter.GetBytes(after));
    }

    private void ValidateSuccessors(LiveRecordRow row, ushort former, ushort next, byte[] old, byte[] incoming,
        int oldDistrict, int newDistrict, int oldHome, int newHome)
    {
        if (!LiveGovernanceRules.IsRuler(old[PersonStatusOffset]) ||
            !LiveGovernanceRules.CanSucceed(incoming[PersonStatusOffset]) ||
            LiveForceForCorps(oldDistrict) != row.Id || LiveForceForCorps(newDistrict) != row.Id)
            throw new InvalidOperationException("继任者须为该势力现役武将。");
        if (!AtPost(old, oldHome) || !AtPost(incoming, newHome))
            throw new InvalidOperationException("请先让参与交接的武将结束行动并返回驻地。");
        EnsureOfficerUnassigned(former);
        EnsureOfficerUnassigned(next);

        static bool AtPost(byte[] record, int home) => LiveGovernanceRules.ValidHome(home) &&
            BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset)) == home && (record[0x196] & 1) == 0;
    }

    private void ExchangeResidences(ushort former, ushort next, long oldOfficer, long newOfficer, int oldHome,
        int newHome, Action<long, ushort, ushort> word)
    {
        RequireLiveBytes(0x212638, "488D5736");
        for (int id = 1; id < LiveAreaCount; id++)
        {
            long area = TryUInt64(_root + LiveAreaTable + id * sizeof(long));
            if (area < 0x10000) continue;
            int city = Read(area + 0x35, 1)[0];
            if (city == oldHome && ReadUInt16(area + 0x36) == former) word(area + 0x36, former, next);
            if (city == newHome && ReadUInt16(area + 0x36) == next) word(area + 0x36, next, former);
        }
        word(oldOfficer + LiveOfficerHomeOffset, (ushort)oldHome, (ushort)newHome);
        word(oldOfficer + LiveOfficerPositionOffset, (ushort)oldHome, (ushort)newHome);
        word(newOfficer + LiveOfficerHomeOffset, (ushort)newHome, (ushort)oldHome);
        word(newOfficer + LiveOfficerPositionOffset, (ushort)newHome, (ushort)oldHome);
    }
}
