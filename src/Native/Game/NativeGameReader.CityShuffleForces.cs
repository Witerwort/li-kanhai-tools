using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal readonly record struct CityShuffleMapCell(int CityId, byte ForceId, bool IsCityFootprint = false, int GateId = 0);
    internal sealed record CityShuffleRegion(int Id, long Address, int CityId, ushort Center,
        ushort Count, byte Owner, bool IsGate, ushort Official = 0);
    internal sealed record CityShuffleGate(int Id, int CityId, int ForceId, long AreaAddress, int Anchor = -1, int RegionId = 0, ushort Governor = 0, int RecordedCityId = 0);
    internal sealed record CityShuffleUnit(int Id, long Address, ushort Leader, byte Action, ushort TargetType, ushort Target, bool Verified);
    internal sealed record CityShuffleForceSite(LiveForce Force, CityShuffleCity City, ushort Governor,
        IReadOnlyList<CityShufflePerson> Residents, IReadOnlyList<CityShuffleRegion> Regions);
    internal sealed record CityShuffleLand(long Map, long Areas, CityShuffleMapCell[] Cells,
        IReadOnlyDictionary<int, int> Anchors, IReadOnlySet<int> SafeAnchors, IReadOnlyDictionary<int, byte> Colors,
        CityShuffleRegion[] Regions, CityShuffleGate[] Gates)
    {
        internal long BuildingRoot { get; init; }
    }

    internal static bool IsCityShuffleDetachedGate(bool districtized, int anchorBuilding, bool linkedOnMap,
        int anchor, int representative, int centerOwner, int areaOwner, ushort governor, ushort official,
        bool hasParticipants) =>
        districtized && anchorBuilding == 0 && !linkedOnMap && anchor >= 0 && anchor == representative &&
        centerOwner == areaOwner && areaOwner is >= 0 and < 46 && governor == 0 && official == 0 && !hasParticipants;

    private CityShuffleLand ReadCityShuffleLand(CityShuffleCity[] cities, IReadOnlyList<LiveForce> forces,
        LiveOfficerCatalog roster, IReadOnlyList<CityShuffleUnit> units)
    {
        long map = LiveHexBase();
        long buildingRoot = TryUInt64(_root + LiveBuildingTable);
        byte[] hexes = ReadLiveHexes(map);
        var areas = ReadLivePointers(LiveAreaTable, LiveAreaCount, "CAreaData");
        var territories = ReadGateTerritories();
        var linkedGates = new HashSet<int>();
        for (int index = 0; index < LiveHexCount; ++index)
        {
            int building = BinaryPrimitives.ReadUInt16LittleEndian(hexes.AsSpan(index * LiveHexStride + LiveHexBuilding));
            if (territories.ContainsKey(building))
                linkedGates.Add(building);
        }
        bool districtized = GateService.Inspect(Path.GetDirectoryName(ExecutablePath)!) == GateState.Enabled;
        var gates = territories.Select(pair =>
        {
            int id = pair.Key;
            int anchor = ReadUInt16(LiveBaseObject(id) + 0x10);
            if (anchor >= LiveHexCount)
                throw new IOException($"关隘 {id} 的中心格已变化。");
            var center = hexes.AsSpan(anchor * LiveHexStride, LiveHexStride);
            int region = BinaryPrimitives.ReadUInt16LittleEndian(center[LiveHexArea..]);
            long gateRecord = _cities + LiveGateBase + (id - 52) * LiveGateStride;
            long areaAddress = pair.Value.AreaAddress;
            ushort governor = ReadUInt16(gateRecord + LiveBaseGovernorOffset);
            if (region > 0 && region < LiveAreaCount && areas.Rows[region] == areaAddress &&
                IsCityShuffleDetachedGate(districtized,
                    BinaryPrimitives.ReadUInt16LittleEndian(center[LiveHexBuilding..]), linkedGates.Contains(id),
                    anchor, ReadUInt16(areaAddress + 0x3A), center[LiveHexForce], Read(areaAddress + 0x78, 1)[0],
                    governor, ReadUInt16(areaAddress + 0x36),
                    roster.Officers.Any(person => person.CityId == id && person.Status is >= 1 and <= 4 or 6) ||
                    units.Any(unit => unit.TargetType == 6 && (unit.Target == id || unit.Target == id - 51))))
                return null;
            return new CityShuffleGate(id, pair.Value.City, pair.Value.Force, pair.Value.AreaAddress,
                anchor, region, governor, pair.Value.City);
        }).OfType<CityShuffleGate>().ToArray();
        var gateAreas = gates.GroupBy(gate => gate.AreaAddress).ToDictionary(group => group.Key, group => group.First());
        var cityIds = cities.Select(city => city.City.Id).ToHashSet();
        var areaCities = new int[LiveAreaCount];
        var areaGates = new int[LiveAreaCount];
        var regions = new List<CityShuffleRegion>();
        for (int id = 1; id < LiveAreaCount; id++)
        {
            long region = areas.Rows[id];
            int city = Read(region + LiveAreaAffiliatedCity, 1)[0];
            if (!cityIds.Contains(city))
                continue;
            ushort center = ReadUInt16(region + 0x3A);
            if (center >= LiveHexCount || BinaryPrimitives.ReadUInt16LittleEndian(
                hexes.AsSpan(center * LiveHexStride + LiveHexArea)) != id)
                continue; // Unused area slots cannot contribute a representative.
            bool isGate = gateAreas.TryGetValue(region, out var gate);
            areaCities[id] = city;
            areaGates[id] = gate?.Id ?? 0;
            regions.Add(new(id, region, city, center, ReadUInt16(region + 0x68),
                Read(region + 0x78, 1)[0], isGate, ReadUInt16(region + 0x36)));
        }

        var gateById = gates.ToDictionary(gate => gate.Id);
        var regionCenters = regions.ToDictionary(region => region.Id, region => (int)region.Center);
        var cells = new CityShuffleMapCell[LiveHexCount];
        for (int i = 0; i < cells.Length; i++)
        {
            var hex = hexes.AsSpan(i * LiveHexStride, LiveHexStride);
            ushort area = BinaryPrimitives.ReadUInt16LittleEndian(hex[LiveHexArea..]);
            if (area >= LiveAreaCount)
                throw new IOException($"地图格 {i} 的所属区域无法核对。");
            int city = areaCities[area];
            int buildingId = BinaryPrimitives.ReadUInt16LittleEndian(hex[LiveHexBuilding..]);
            bool footprint = gateById.TryGetValue(areaGates[area], out var mapGate)
                ? buildingId == mapGate.Id || i == mapGate.Anchor || i == regionCenters[area]
                : city != 0 && buildingId == city;
            cells[i] = new(city, hex[LiveHexForce], footprint, areaGates[area]);
        }

        var anchors = new Dictionary<int, int>();
        var safeAnchors = new HashSet<int>();
        foreach (var place in cities.Where(place => place.City.ForceId < 46))
        {
            var city = place.City;
            long building = LiveBaseObject(city.Id);
            int anchor = ReadUInt16(building + 0x10);
            if (anchor >= LiveHexCount ||
                BinaryPrimitives.ReadUInt16LittleEndian(hexes.AsSpan(anchor * LiveHexStride + LiveHexBuilding)) != city.Id ||
                cells[anchor].CityId != city.Id)
                continue;
            anchors.Add(city.Id, anchor);
            if (Read(building + 0x13, 1)[0] == city.ForceId && cells[anchor].ForceId == city.ForceId)
                safeAnchors.Add(city.Id);
        }

        // 20A0F0 uses the force-table entry's +0x49 color index for the map renderer.
        var colors = forces.ToDictionary(force => force.Id,
            force => Read(_forces + force.Id * ForceStride + 0x49, 1)[0]);
        if (colors.Values.Any(color => color >= 60))
            throw new IOException("正常势力的地图颜色无法核对。");
        if (LiveHexBase() != map || TryUInt64(_root + LiveBuildingTable) != buildingRoot)
            throw new IOException("地图正在变化，请重新打开换国。");

        return new(map, areas.Rows[0], cells, anchors, safeAnchors, colors, regions.ToArray(), gates)
        {
            BuildingRoot = buildingRoot
        };
    }

    private CityShuffleUnit[] ReadCityShuffleUnits(LiveOfficerCatalog roster)
    {
        RequireLiveBytes(0x212B00, "488D561D");
        var table = ReadLivePointers(LiveUnitTable, LiveUnitCount, "CArmyUnitData");
        var officers = roster.Officers.ToDictionary(person => person.Id);
        byte[] records = Read(table.Rows[0], LiveUnitCount * PersonStride);
        var result = new List<CityShuffleUnit>();
        for (int id = 0; id < table.Rows.Length; id++)
        {
            long address = table.Rows[id];
            var record = records.AsSpan(id * PersonStride, PersonStride);
            if (address != table.Rows[0] + id * PersonStride ||
                BinaryPrimitives.ReadInt64LittleEndian(record) != table.Vtable)
                throw new IOException($"部队表第 {id} 槽与原生布局不一致。");
            if (record[0x10] == 0)
                continue;
            ushort leader = BinaryPrimitives.ReadUInt16LittleEndian(record[0x12..]);
            bool valid = officers.TryGetValue(leader, out var person) && person.Status is >= 1 and <= 4 &&
                ReadUInt16(LiveOfficerAddress(leader) + LiveOfficerPositionOffset) == id + 61;
            result.Add(new(id, address, leader, record[0x37],
                BinaryPrimitives.ReadUInt16LittleEndian(record[0x38..]),
                BinaryPrimitives.ReadUInt16LittleEndian(record[0x3A..]), valid));
        }
        return result.ToArray();
    }

    private CityShuffleForceSite[] ReadCityShuffleForceSites(LiveOfficerCatalog roster, CityShuffleCity[] cities,
        IReadOnlyList<LiveForce> forces, CityShuffleLand land, HashSet<long> members)
    {
        var peopleByCity = new Dictionary<int, List<CityShufflePerson>>();
        var cityById = cities.ToDictionary(city => city.City.Id);
        var gateById = land.Gates.ToDictionary(gate => gate.Id);
        var forceById = forces.ToDictionary(force => force.Id);
        var settled = cities.Select(city => city.City.ForceId).ToHashSet();
        foreach (var person in roster.Officers.Where(p => p.Status is >= 1 and <= 4 && settled.Contains(p.ForceId) && forceById.ContainsKey(p.ForceId)))
        {
            long address = LiveOfficerAddress(person.Id);
            byte[] record = Read(address, PersonStride);
            int corps = record[LiveOfficerCorpsOffset];
            int position = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerPositionOffset));
            if (!members.Contains(address) || record[PersonStatusOffset] != person.Status ||
                LiveForceForCorps(corps) != person.ForceId ||
                BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(LiveOfficerHomeOffset)) != person.CityId)
                throw new IOException($"{person.Name}的军团、身份或驻地无法核对。");

            if (gateById.TryGetValue(person.CityId, out var gate) && gate.ForceId == person.ForceId)
                continue; // The gate stays with its army and its physical garrison.
            if (!cityById.TryGetValue(person.CityId, out var town) || town.City.ForceId != person.ForceId ||
                corps != town.City.CorpsId)
                throw new IOException($"{person.Name}的驻地与所属军团不一致。");

            if (!peopleByCity.TryGetValue(person.CityId, out var people))
                peopleByCity.Add(person.CityId, people = []);
            people.Add(new(person, address) { Position = position, Corps = corps });
        }

        var sites = new List<CityShuffleForceSite>();
        foreach (var city in cities)
        {
            if (city.City.ForceId != 0 && !forceById.ContainsKey(city.City.ForceId))
                continue; // Protected non-playable force.
            var people = peopleByCity.GetValueOrDefault(city.City.Id) ?? [];
            ushort governor = ReadUInt16(city.Address + LiveBaseGovernorOffset);
            if (governor != 0 && !people.Any(person => person.Officer.Id == governor))
                throw new IOException($"{city.City.Name}的太守与驻地不一致，不能安全应用换国。");
            if (city.City.ForceId != 0 && (city.City.CorpsId <= 0 || city.City.CorpsId >= CorpsCount ||
                LiveForceForCorps(city.City.CorpsId) != city.City.ForceId))
                throw new IOException($"{city.City.Name}的军团无法核对。");
            if (city.City.ForceId == 0 && (city.City.CorpsId != 0 || !land.SafeAnchors.Contains(city.City.Id)))
                continue; // Dormant nonzero military slots are not empty destinations.
            sites.Add(new(forceById.GetValueOrDefault(city.City.ForceId) ?? new LiveForce(0, ""), city,
                governor, people.AsReadOnly(), land.Regions.Where(region => region.CityId == city.City.Id).ToArray()));
        }
        return sites.ToArray();
    }

    private static bool SameForceSite(CityShuffleForceSite left, CityShuffleForceSite right) =>
        left.Force == right.Force && left.City == right.City && left.Governor == right.Governor &&
        left.Residents.SequenceEqual(right.Residents) && left.Regions.SequenceEqual(right.Regions);

    internal readonly record struct CityShuffleOwnershipChange(int CityId, int OldOwner, int NewOwner,
        int OldCorps, int NewCorps, ushort OldGovernor, ushort NewGovernor);

    internal static CityShuffleOwnershipChange[] PlanCityOwnershipChanges(CityShuffleSource source,
        IReadOnlyList<CityShuffleFactionMove> moves)
    {
        var sites = source.ForceSites.ToDictionary(site => site.City.City.Id);
        var outgoing = moves.ToDictionary(move => move.OriginalCityId);
        var incoming = moves.ToDictionary(move => move.TargetCityId);
        foreach (var move in moves)
            if (move.OriginalCityId == move.TargetCityId || !sites.TryGetValue(move.OriginalCityId, out var origin) ||
                origin.Force.Id != move.Id || !sites.ContainsKey(move.TargetCityId))
                throw new InvalidDataException("换国城市映射中有未知来源或去向。");
        return outgoing.Keys.Concat(incoming.Keys).Distinct().Order().Select(id =>
        {
            var original = sites[id];
            var next = incoming.TryGetValue(id, out var move) ? sites[move.OriginalCityId] : null;
            if (original.Force.Id != 0 && !outgoing.ContainsKey(id))
                throw new InvalidDataException("目标城仍被不迁移的原势力占用。");
            return new CityShuffleOwnershipChange(id, original.Force.Id, next?.Force.Id ?? 0,
                original.City.City.CorpsId, next?.City.City.CorpsId ?? 0, original.Governor, next?.Governor ?? 0);
        }).ToArray();
    }

    internal static int PlanCityShuffleResidentPosition(CityShufflePerson person, CityShuffleFactionMove move,
        IReadOnlyList<CityShuffleUnit> units, IReadOnlyList<LiveOfficerRow> activePeople,
        IReadOnlySet<uint> assigned, IReadOnlySet<int> changingCities)
    {
        if (assigned.Contains(person.Officer.Id))
            throw new CityShufflePreflightException($"{person.Officer.Name}仍有已下达的行动。请保留该势力原位，或等行动结束。");
        if (person.Position == move.OriginalCityId)
            return move.TargetCityId;
        if (person.Position > 61)
        {
            var unit = units.SingleOrDefault(candidate => candidate.Id == person.Position - 61);
            var leader = unit is null ? null : activePeople.FirstOrDefault(row => row.Id == unit.Leader);
            if (unit?.Verified != true || leader?.ForceId != person.Officer.ForceId)
                throw new CityShufflePreflightException($"{person.Officer.Name}的在外部队无法核对。请保留该势力原位。");
        }
        else if (person.Position <= 0 || changingCities.Contains(person.Position))
            throw new CityShufflePreflightException($"{person.Officer.Name}暂驻的其他据点将改变归属。请保留相关势力原位。");
        return person.Position;
    }

    internal readonly record struct CityShuffleCorpsTarget(int Id, int ForceId, ushort Target);

    private CityShuffleCorpsTarget[] ReadCityShuffleCorpsTargets(IReadOnlyList<LiveForce> forces)
    {
        RequireLiveBytes(0x214483, "488D5720");
        RequireLiveBytes(0x214543, "488D5717");
        RequireLiveBytes(0x21454F, "488D5718");
        RequireLiveBytes(0x21455B, "488D5719");
        var active = forces.Select(force => force.Id).ToHashSet();
        var targets = new List<CityShuffleCorpsTarget>();
        for (int id = 1; id < CorpsCount; id++)
        {
            int force = LiveForceForCorps(id);
            if (!active.Contains(force))
                continue;
            ushort target = ReadUInt16(_corps + id * CorpsStride + 0x18);
            if ((target >> 8) == 2)
                targets.Add(new(id, force, target));
        }
        return targets.ToArray();
    }

    internal static void GuardCityShuffleCorpsTargets(IReadOnlyList<CityShuffleCorpsTarget> targets,
        IReadOnlyList<CityShuffleOwnershipChange> changes)
    {
        var changed = changes.Where(change => change.NewOwner != change.OldOwner)
            .ToDictionary(change => change.CityId);
        foreach (var delegation in targets)
        {
            if ((delegation.Target >> 8) != 2 || !changed.TryGetValue(delegation.Target & 0xFF, out var change))
                continue;
            throw new CityShufflePreflightException($"势力 {delegation.ForceId} 的军团 {delegation.Id} 正委任前往城市 {change.CityId}。请保留该城原属势力，或先更改委任。");
        }
    }

    internal readonly record struct CityShuffleAppointment(long Address, ushort OldOfficial, ushort NewOfficial);

    internal static CityShuffleAppointment[] PlanCityShuffleAppointments(CityShuffleSource source,
        IReadOnlyList<CityShuffleFactionMove> moves)
    {
        if (moves.Count == 0)
            return [];
        var sites = source.ForceSites.ToDictionary(site => site.City.City.Id);
        var outgoing = moves.ToDictionary(move => move.OriginalCityId);
        var affected = moves.SelectMany(move => new[] { move.OriginalCityId, move.TargetCityId }).ToHashSet();
        var eligible = affected.ToDictionary(city => city, city => sites[city].Regions
            .Where(region => !region.IsGate && region.Owner == sites[city].Force.Id)
            .OrderBy(region => region.Id).ToArray());
        var next = new Dictionary<long, ushort>();
        foreach (int city in affected)
        {
            var site = sites[city];
            var eligibleAddresses = eligible[city].Select(region => region.Address).ToHashSet();
            foreach (var region in site.Regions.Where(region => !region.IsGate && region.Official != 0))
            {
                if (!outgoing.ContainsKey(city) || !eligibleAddresses.Contains(region.Address) ||
                    !site.Residents.Any(person => person.Officer.Id == region.Official))
                    throw new CityShufflePreflightException($"{site.City.City.Name}的辖区官 {region.Official} 与迁移关系无法核对。请保留相关势力原位。");
                next[region.Address] = 0;
            }
        }
        foreach (var move in moves)
        {
            var former = eligible[move.OriginalCityId].Where(region => region.Official != 0).ToArray();
            var destination = eligible[move.TargetCityId];
            if (former.Length > destination.Length)
                throw new CityShufflePreflightException($"{sites[move.TargetCityId].City.City.Name}的可接任辖区不足，无法迁入{sites[move.OriginalCityId].City.City.Name}的所有辖区官。请重抽。");
            for (int index = 0; index < former.Length; index++)
                next[destination[index].Address] = former[index].Official;
        }
        return eligible.Values.SelectMany(regions => regions).Where(region =>
                next.TryGetValue(region.Address, out ushort value) && value != region.Official)
            .Select(region => new CityShuffleAppointment(region.Address, region.Official, next[region.Address]))
            .ToArray();
    }

    internal static bool CanRetagCityShuffleCell(CityShuffleMapCell cell, int previousOwner, bool occupiedAfter) =>
        cell.ForceId == previousOwner && (previousOwner != 0 || occupiedAfter);

    internal readonly record struct CityShuffleGateChange(CityShuffleGate Gate, int NewOwner, int NewCorps);

    internal sealed record CityShuffleGateAssessment(
        CityShuffleGateChange[] Changes, IReadOnlySet<int> BlockedRegions)
    {
        internal string? BlockReason => BlockedRegions.Count == 0 ? null :
            $"地区 {string.Join("、", BlockedRegions.Order())} 有多个关隘，无法核对改属。请重抽或保留相关势力原位。";
    }

    internal static CityShuffleGateAssessment AssessCityShuffleGateChanges(IReadOnlyList<CityShuffleGate> gates,
        IReadOnlyList<CityShuffleOwnershipChange> changes)
    {
        var cities = changes.ToDictionary(change => change.CityId);
        var planned = gates.Where(gate => gate.ForceId < 46 && cities.TryGetValue(gate.CityId, out var change) &&
                change.OldOwner != change.NewOwner && change.NewOwner != gate.ForceId)
            .Select(gate => new CityShuffleGateChange(gate, cities[gate.CityId].NewOwner, cities[gate.CityId].NewCorps))
            .ToArray();
        var plannedRegions = planned.Where(change => change.Gate.RegionId > 0)
            .Select(change => change.Gate.RegionId).ToHashSet();
        var blocked = gates.Where(gate => plannedRegions.Contains(gate.RegionId)).GroupBy(gate => gate.RegionId)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
        return new(planned.Where(change => !blocked.Contains(change.Gate.RegionId)).ToArray(), blocked);
    }

    internal static CityShuffleGateChange[] PlanCityShuffleGateChanges(IReadOnlyList<CityShuffleGate> gates,
        IReadOnlyList<CityShuffleOwnershipChange> changes)
    {
        var assessment = AssessCityShuffleGateChanges(gates, changes);
        if (assessment.BlockReason is { } reason)
            throw new CityShufflePreflightException(reason);
        return assessment.Changes;
    }

    private Action PlanCityShuffleForceMoves(CityShuffleSource source, CityShuffleFactionMove[] moves,
        Action<long, byte[], byte[]> queue)
    {
        if (moves.Length == 0)
            return () => { };
        if (source.FactionBlockReason is { } reason)
            throw new IOException(reason);
        var land = source.Land ?? throw new IOException("没有已核对的领地快照。");
        var sites = source.ForceSites.ToDictionary(site => site.City.City.Id);
        var outgoing = moves.ToDictionary(move => move.OriginalCityId);
        var ownership = PlanCityOwnershipChanges(source, moves).ToDictionary(change => change.CityId);
        GuardCityShuffleCorpsTargets(source.CorpsTargets, ownership.Values.ToArray());
        var stagedCities = ownership.Keys.ToHashSet();
        foreach (int city in stagedCities)
            if (!land.SafeAnchors.Contains(city))
                throw new CityShufflePreflightException($"{sites[city].City.City.Name}的城旗或中心格与原属势力不一致。请锁住相关势力原位再重抽。");
        foreach (var prisoner in source.Prisoners)
            if (stagedCities.Contains(prisoner.CityId))
                throw new CityShufflePreflightException($"{prisoner.Name}当前被关押在{sites[prisoner.CityId].City.City.Name}。请保留该城原属势力后重抽。");

        int OwnerAfter(int city) => ownership.TryGetValue(city, out var change) ? change.NewOwner :
            sites.GetValueOrDefault(city)?.Force.Id ?? 0;

        foreach (var move in moves)
        {
            var former = sites[move.OriginalCityId];
            foreach (var person in former.Residents)
            {
                int position = PlanCityShuffleResidentPosition(person, move, source.Units,
                    source.ActivePeople, source.Assigned, stagedCities);
                QueueWord(person.Address + LiveOfficerHomeOffset, move.OriginalCityId, move.TargetCityId);
                QueueWord(person.Address + LiveOfficerPositionOffset, person.Position, position);
            }
        }

        foreach (var appointment in PlanCityShuffleAppointments(source, moves))
            QueueWord(appointment.Address + 0x36, appointment.OldOfficial, appointment.NewOfficial);

        var gateChanges = PlanCityShuffleGateChanges(land.Gates, ownership.Values.ToArray());
        var gateChangesByArea = gateChanges.GroupBy(change => change.Gate.RegionId)
            .ToDictionary(group => group.Key, group => group.First());
        foreach (var change in gateChanges)
        {
            var gate = change.Gate;
            var region = land.Regions.Single(region => region.Id == gate.RegionId);
            int representative = region.Center;
            long building = LiveBaseObject(gate.Id);
            if (land.Cells[gate.Anchor].ForceId != gate.ForceId || land.Cells[representative].ForceId != gate.ForceId ||
                Read(building + 0x13, 1)[0] != gate.ForceId)
                throw new CityShufflePreflightException($"关隘 {gate.Id} 的中心格与代表格归属不符，未执行换国。");
            long gateRecord = _cities + LiveGateBase + (gate.Id - 52) * LiveGateStride;
            var residents = source.GateResidents.Where(person => person.Officer.CityId == gate.Id).ToArray();
            if (gate.Governor != 0 && !residents.Any(person => person.Officer.Id == gate.Governor))
                throw new CityShufflePreflightException($"关隘 {gate.Id} 的守将未能核对，未执行换国。");
            if (region.Official != 0 && !residents.Any(person => person.Officer.Id == region.Official))
                throw new CityShufflePreflightException($"关隘 {gate.Id} 的地区负责人与驻军不一致，未执行换国。");
            if (source.Prisoners.Any(person => person.CityId == gate.Id))
                throw new CityShufflePreflightException($"关隘 {gate.Id} 有未转移的俘虏，未执行换国。");
            if (source.Units.Any(unit => unit.TargetType == 6 && (unit.Target == gate.Id || unit.Target == gate.Id - 51)))
                throw new CityShufflePreflightException($"有部队正在前往关隘 {gate.Id}，未执行换国。");
            foreach (var person in residents)
            {
                if (person.Officer.Status is 1 or 2 || person.Officer.ForceId != gate.ForceId ||
                    source.Assigned.Contains(person.Officer.Id) || person.IsBusy || person.Position != gate.Id)
                    throw new CityShufflePreflightException($"{person.Officer.Name}在关隘有未结职务或行动，未执行换国。");
                int retreat = sites.Values.Where(site =>
                        (ownership.TryGetValue(site.City.City.Id, out var next) ? next.NewCorps : site.City.City.CorpsId) == person.Corps &&
                        OwnerAfter(site.City.City.Id) == gate.ForceId && land.SafeAnchors.Contains(site.City.City.Id))
                    .Select(site => site.City.City.Id).OrderBy(city => Distance(gate.Anchor, land.Anchors[city])).ThenBy(city => city)
                    .FirstOrDefault();
                if (retreat == 0)
                    throw new CityShufflePreflightException($"{person.Officer.Name}所属军团没有可撤往的城市，未执行换国。");
                QueueWord(person.Address + LiveOfficerHomeOffset, gate.Id, retreat);
                QueueWord(person.Address + LiveOfficerPositionOffset, gate.Id, retreat);
                if (person.Officer.Status == 3)
                    queue(person.Address + PersonStatusOffset, [3], [4]);
            }
            if (gate.Governor != 0)
                QueueWord(gateRecord + LiveBaseGovernorOffset, gate.Governor, 0);
            if (region.Official != 0)
                QueueWord(region.Address + 0x36, region.Official, 0);
        }

        static int Distance(int first, int second)
        {
            const int mapWidth = 220;
            int dx = first % mapWidth - second % mapWidth;
            int dy = first / mapWidth - second / mapWidth;
            return dx * dx + dy * dy;
        }

        foreach (var unit in source.Units.Where(unit => unit.TargetType == 5 && stagedCities.Contains(unit.Target)))
        {
            var leader = source.ActivePeople.SingleOrDefault(row => row.Id == unit.Leader);
            if (leader is null || !sites.TryGetValue(unit.Target, out var target))
                throw new IOException($"部队 {unit.Id} 的城市目标无法核对。");
            // A running route may carry a second cached target. Retaining its physical
            // target is safe only if the target's owner (and hence diplomacy) is unchanged.
            if (target.Force.Id != OwnerAfter(unit.Target))
                throw new CityShufflePreflightException($"{leader.Name}的部队正在前往{target.City.City.Name}。请保留目标城原属势力，或等行动结束。");
        }

        var incoming = moves.ToDictionary(move => move.TargetCityId);
        var cityResources = ownership.Keys.ToDictionary(id => id, id => Read(sites[id].City.Address + 0x34, 17));
        foreach (var change in ownership.Values)
        {
            var city = sites[change.CityId].City;
            if (change.NewCorps != change.OldCorps)
                queue(city.Address + 0x30, [(byte)change.OldCorps], [(byte)change.NewCorps]);
            QueueWord(city.Address + LiveBaseGovernorOffset, change.OldGovernor, change.NewGovernor);
            byte[] beforeResources = cityResources[change.CityId];
            byte[] afterResources = incoming.TryGetValue(change.CityId, out var inMove)
                ? cityResources[inMove.OriginalCityId]
                : new byte[17];
            if (!beforeResources.AsSpan().SequenceEqual(afterResources))
                queue(city.Address + 0x34, beforeResources, afterResources);
        }

        byte[] hexes = ReadLiveHexes(land.Map);
        var buildings = ReadLivePointers(LiveBuildingTable, 3001, "CObjectData");
        var seenBuildings = new HashSet<int>();
        var affectedCounts = new Dictionary<int, int[]>();
        var changedAreas = new HashSet<int>();
        var nextHexOwners = new byte[land.Cells.Length];
        for (int i = 0; i < land.Cells.Length; i++)
        {
            var cell = land.Cells[i];
            int city = cell.CityId;
            var hex = hexes.AsSpan(i * LiveHexStride, LiveHexStride);
            ushort area = BinaryPrimitives.ReadUInt16LittleEndian(hex[LiveHexArea..]);
            if (hex[LiveHexForce] != cell.ForceId)
                throw new IOException("领地图格与预览不符。");
            int buildingId = BinaryPrimitives.ReadUInt16LittleEndian(hex[LiveHexBuilding..]);
            byte next = cell.ForceId;
            bool gateChanged = gateChangesByArea.TryGetValue(area, out var gateChange);
            if (gateChanged && CanRetagCityShuffleCell(cell, gateChange.Gate.ForceId, gateChange.NewOwner != 0))
                next = (byte)gateChange.NewOwner;
            else if (cell.GateId == 0 && stagedCities.Contains(city) &&
                CanRetagCityShuffleCell(cell, sites[city].Force.Id, OwnerAfter(city) != 0))
                next = (byte)OwnerAfter(city);
            nextHexOwners[i] = next;
            if (gateChanged || (cell.GateId == 0 && stagedCities.Contains(city)))
            {
                if (!affectedCounts.TryGetValue(area, out var counts))
                    affectedCounts.Add(area, counts = new int[256]);
                counts[next]++;
            }
            if (next != cell.ForceId)
            {
                changedAreas.Add(area);
                queue(land.Map + i * LiveHexStride + LiveHexForce, [cell.ForceId], [next]);
            }
            if (next == cell.ForceId || buildingId == 0)
                continue;
            if (buildingId >= buildings.Rows.Length)
                throw new IOException($"地图格 {i} 的设施编号无法核对。");
            long building = buildings.Rows[buildingId];
            ushort anchor = ReadUInt16(building + 0x10);
            if (anchor >= LiveHexCount ||
                BinaryPrimitives.ReadUInt16LittleEndian(hexes.AsSpan(anchor * LiveHexStride + LiveHexBuilding)) != buildingId)
                throw new IOException($"设施 {buildingId} 的锚点无法核对。");
            if (anchor == i && seenBuildings.Add(buildingId) && Read(building + 0x13, 1)[0] == cell.ForceId)
                queue(building + 0x13, [cell.ForceId], [next]);
        }

        foreach (var region in land.Regions.Where(region => changedAreas.Contains(region.Id)))
        {
            int afterOwner = nextHexOwners[region.Center];
            int afterCount = afterOwner == 0 ? 0 : affectedCounts[region.Id][afterOwner];
            long cache = _moduleBase + 0x1FC5CF0 + 64 + 2 * region.Id;
            if (region.Owner != land.Cells[region.Center].ForceId || ReadUInt16(cache) != region.Count)
                throw new IOException($"地区 {region.Id} 的领地缓存无法核对。");
            if (afterOwner != region.Owner)
                queue(region.Address + 0x78, [region.Owner], [(byte)afterOwner]);
            QueueWord(cache, region.Count, afterCount);
            QueueWord(region.Address + 0x68, region.Count, afterCount);
        }

        long mapManager = TryUInt64(_moduleBase + 0x1A37F10);
        if (mapManager < 0x10000 || BinaryPrimitives.ReadUInt32LittleEndian(Read(mapManager + 0x30B20, 4)) > 1)
            throw new IOException("地图贴图更新状态无法确认。");
        return () =>
        {
            if (TryUInt64(_moduleBase + 0x1A37F10) != mapManager || TryUInt64(_root + 0xDFE0) != land.Map ||
                TryUInt64(_root + LiveAreaTable) != land.Areas ||
                TryUInt64(_root + LiveBuildingTable) != buildings.Rows[0])
                throw new IOException("地图、地区或设施表已变化。");
        };

        void QueueWord(long address, int before, int after)
        {
            if (before != after)
                queue(address, BitConverter.GetBytes(checked((ushort)before)), BitConverter.GetBytes(checked((ushort)after)));
        }
    }
}
