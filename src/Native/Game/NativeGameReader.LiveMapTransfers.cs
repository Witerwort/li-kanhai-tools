using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    private const int LiveHexCount = 48400;
    private const int LiveHexStride = 0x20;
    private const int LiveHexArea = 0x12;
    private const int LiveHexForce = 0x14;
    private const int LiveHexBuilding = 0x1A;
    private const int LiveHexArmy = 0x1C;
    private const int LiveAreaAffiliatedCity = 0x35;

    private long LiveHexBase()
    {
        RequireLiveBytes(0x21D4F0, "482B88E0DF00000FB7461048C1F905");
        long address = TryUInt64(_root + 0xDFE0);
        LiveRecordVtable(address, "CHexData");
        return address;
    }

    private byte[] ReadLiveHexes(long map)
    {
        const int half = LiveHexCount / 2 * LiveHexStride;
        var data = new byte[LiveHexCount * LiveHexStride];
        Read(map, half).CopyTo(data, 0);
        Read(map + half, data.Length - half).CopyTo(data, half);
        return data;
    }

    private Action PlanLiveFacilityMove(LiveRecordRow row, int destination, Action<long, byte[], byte[]> queue)
    {
        if (row.Id <= 61 || row.OtherOwner <= 2) throw new InvalidOperationException("城市和关隘在地图编辑器内调整位置。");
        long map = LiveHexBase();
        long from = map + row.Owner * LiveHexStride;
        long to = map + destination * LiveHexStride;
        if (ReadUInt16(from + LiveHexBuilding) != row.Id || ReadUInt16(to + LiveHexArea) == 0)
            throw new IOException("原建筑位置或目标地图格未通过核对。");
        if (ReadUInt16(to + LiveHexBuilding) != 0)
            throw new InvalidOperationException("目标地图格已有建筑。");
        if (ReadUInt16(to + LiveHexArmy) != 0)
            throw new InvalidOperationException("目标地图格已有部队。");
        byte[] cells = ReadLiveHexes(map);
        if (Enumerable.Range(0, LiveHexCount).Count(index =>
            BinaryPrimitives.ReadUInt16LittleEndian(cells.AsSpan(index * LiveHexStride + LiveHexBuilding)) == row.Id) != 1)
            throw new InvalidOperationException("该建筑占用多格，需在地图编辑器中整体移动。");

        queue(from + LiveHexBuilding, BitConverter.GetBytes((ushort)row.Id), new byte[2]);
        queue(row.Identity + 0x10, BitConverter.GetBytes(row.Owner), BitConverter.GetBytes((ushort)destination));
        queue(to + LiveHexBuilding, new byte[2], BitConverter.GetBytes((ushort)row.Id));
        return () =>
        {
            if (TryUInt64(_root + 0xDFE0) != map ||
                ReadUInt16(to + LiveHexArmy) != 0 ||
                ReadUInt16(from + LiveHexBuilding) is ushort oldSlot && oldSlot != 0 && oldSlot != row.Id ||
                ReadUInt16(to + LiveHexBuilding) is ushort newSlot && newSlot != 0 && newSlot != row.Id)
                throw new IOException("建筑或地图格在应用期间已变化。");
        };
    }

    private int[] LiveAreasOfCities(IReadOnlySet<int> cities)
    {
        RequireLiveBytes(0x212832, "488D5735");
        var areas = ReadLivePointers(LiveAreaTable, LiveAreaCount, "CAreaData");
        return Enumerable.Range(1, LiveAreaCount - 1)
            .Where(id => cities.Contains(Read(areas.Rows[id] + LiveAreaAffiliatedCity, 1)[0])).ToArray();
    }

    private int LivePrimaryDistrict(int force)
    {
        int district = Enumerable.Range(1, CorpsCount - 1).FirstOrDefault(id =>
            LiveForceForCorps(id) == force && Read(_corps + id * CorpsStride + 0x11, 1)[0] == 1);
        if (district == 0) throw new InvalidOperationException("目标势力的第一军团未找到。");
        return district;
    }

    private Action PlanLiveCorpsTransfer(LiveRecordRow row, int destination, Action<long, byte[], byte[]> queue)
    {
        RequireLiveBytes(0x2141AE, "488D5110");
        var roster = LoadLiveOfficers();
        byte order = Read(row.Identity + 0x11, 1)[0];
        LiveGovernanceRules.RequireTransfer(order, row.Owner, destination);
        _ = LivePrimaryDistrict(destination);
        int nextOrder = Enumerable.Range(1, CorpsCount - 1)
            .Where(id => LiveForceForCorps(id) == destination)
            .Max(id => (int)Read(_corps + id * CorpsStride + 0x11, 1)[0]) + 1;
        if (nextOrder > byte.MaxValue) throw new IOException("目标势力没有可用的军团序号。");
        var cities = roster.Cities.Where(city => city.CorpsId == row.Id).Select(city => city.Id).ToHashSet();
        if (cities.Count == 0) throw new IOException("当前军团没有可核对的辖区。");
        var territories = ReadGateTerritories();
        var gates = territories.Where(entry => cities.Contains(entry.Value.City) && entry.Value.Force == row.Owner)
            .Select(entry => entry.Key).ToHashSet();
        ushort advisor = ReadUInt16(_forces + row.Owner * ForceStride + 0x52);
        foreach (var officer in roster.Officers.Where(p => p.ForceId == row.Owner && p.Status is >= 1 and <= 4))
        {
            var person = Read(LiveOfficerAddress(officer.Id), PersonStride);
            if (person[LiveOfficerCorpsOffset] != row.Id) continue;
            LiveGovernanceRules.RequireTransferStation(officer.Status, officer.CityId, cities, gates, officer.Name);
            if (LiveGovernanceRules.Away(BinaryPrimitives.ReadUInt16LittleEndian(person.AsSpan(LiveOfficerPositionOffset)), officer.CityId) ||
                (person[0x196] & 1) != 0)
                throw new InvalidOperationException($"{officer.Name} 仍在行动或身兼君主，请先处理后再移交军团。");
            EnsureOfficerUnassigned(officer.Id);
            if (advisor == officer.Id) queue(_forces + row.Owner * ForceStride + 0x52, BitConverter.GetBytes(advisor), new byte[2]);
        }
        Action verifyMap = PlanLiveMapOwnership(LiveAreasOfCities(cities), row.Owner, destination, queue);
        queue(row.Identity + 0x11, [order], [(byte)nextOrder]);
        queue(row.Identity + 0x10, [(byte)row.Owner], [(byte)destination]);
        return verifyMap;
    }

    private Action PlanLiveAreaAffiliation(LiveRecordRow row, LiveRecordField field, int destination, Action<long, byte[], byte[]> queue)
    {
        RequireLiveBytes(0x212832, "488D5735");
        int former = int.Parse(field.Value);
        long map = LiveHexBase();
        int representative = ReadUInt16(row.Identity + 0x3A);
        if (representative >= LiveHexCount) throw new IOException("区域中心地图格无法确认。");
        long center = map + representative * LiveHexStride;
        if (ReadUInt16(center + LiveHexArea) != row.Id) throw new IOException("区域中心地图格与当前区域不一致。");
        ushort terrain = ReadUInt16(center + 0x10);
        if (terrain is 16 or 17)
            throw new InvalidOperationException("这里是城关中心区域。请从「城市」或「关隘」表修改归属。");
        int destinationForce = LiveForceForCorps(Read(CityRecord(destination) + 0x30, 1)[0]);
        int formerForce = former is >= 1 and <= CityCount ? LiveForceForCorps(Read(CityRecord(former) + 0x30, 1)[0]) : 0;
        Action? verifyMap = formerForce != 0 && formerForce != destinationForce
            ? PlanLiveMapOwnership([row.Id], formerForce, destinationForce, queue) : null;
        ushort official = ReadUInt16(row.Identity + 0x36);
        if (official != 0) queue(row.Identity + 0x36, BitConverter.GetBytes(official), new byte[2]);
        queue(field.Address, [(byte)former], [(byte)destination]);
        return () =>
        {
            if (TryUInt64(_root + 0xDFE0) != map)
                throw new IOException("当前地图已变化。");
            verifyMap?.Invoke();
        };
    }

    private Action PlanLiveMapOwnership(IEnumerable<int> areaIds, int former, int successor,
        Action<long, byte[], byte[]> queue)
    {
        long map = LiveHexBase();
        byte[] snapshot = ReadLiveHexes(map);
        var areas = areaIds.ToHashSet();
        var buildings = ReadLivePointers(LiveBuildingTable, 3001, "CObjectData");
        var checkedBuildings = new HashSet<int>();
        for (int i = 0; i < LiveHexCount; i++)
        {
            var cell = snapshot.AsSpan(i * LiveHexStride, LiveHexStride);
            if (!areas.Contains(BinaryPrimitives.ReadUInt16LittleEndian(cell[LiveHexArea..]))) continue;
            if (cell[LiveHexForce] == former)
                queue(map + i * LiveHexStride + LiveHexForce, [(byte)former], [(byte)successor]);
            int objectId = BinaryPrimitives.ReadUInt16LittleEndian(cell[LiveHexBuilding..]);
            if (!LiveGovernanceRules.ShouldCheckBuilding(objectId, checkedBuildings)) continue;
            LiveGovernanceRules.RequireBuilding(objectId, buildings.Rows.Length, i);
            long building = buildings.Rows[objectId];
            int anchor = ReadUInt16(building + 0x10);
            if (TryUInt64(building) != buildings.Vtable || anchor >= LiveHexCount ||
                BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(anchor * LiveHexStride + LiveHexBuilding)) != objectId)
                throw new IOException($"地图格 {i} 的建筑位置无法确认。");
            checkedBuildings.Add(objectId);
            if (!areas.Contains(BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(anchor * LiveHexStride + LiveHexArea)))) continue;
            if (Read(building + 0x13, 1)[0] == former)
                queue(building + 0x13, [(byte)former], [(byte)successor]);
        }
        return () =>
        {
            if (TryUInt64(_root + 0xDFE0) != map ||
                TryUInt64(_root + LiveBuildingTable) != buildings.Rows[0])
                throw new IOException("地图或建筑表已变化。");
        };
    }
}
