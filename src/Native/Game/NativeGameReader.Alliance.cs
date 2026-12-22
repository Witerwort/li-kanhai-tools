using System.Buffers.Binary;
using System.Collections.Immutable;
using System.IO;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal static async Task<AllianceWorld> LoadAllianceAsync(ILiveSession<NativeGameReader> live, string exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !Path.IsPathFullyQualified(exe) ||
            !Path.GetFileName(exe).StartsWith(GameProcessDiscovery.GameProcessPrefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请先在「游戏主程序」页选择正在运行的游戏。");
        string path = Path.GetFullPath(exe);
        var matches = await Task.Run(() => GameProcessDiscovery.FindCandidates(path)
            .Where(p => StringComparer.OrdinalIgnoreCase.Equals(path, p.ExePath)).ToArray()).ConfigureAwait(false);
        if (matches.Length != 1)
            throw new InvalidOperationException("请只运行一个与所选主程序路径一致的游戏，并停在战局地图。");
        return await live.ReadAsync(matches[0].ProcessId, reader =>
            StringComparer.OrdinalIgnoreCase.Equals(path, reader.ExecutablePath) ? reader.ReadAllianceWorld() :
                throw new InvalidOperationException("游戏主程序路径已变化。")).ConfigureAwait(false);
    }

    // 只截取试演所需的可显示字段。按实际身份和军团筛选，不从在野名单推断旧部。
    internal AllianceWorld ReadAllianceWorld()
    {
        if (_writable) throw new InvalidOperationException("试演仅接受只读会话。");
        var catalog = LoadLiveOfficers();
        int turn = KarmaTurn(catalog.Battle);
        var data = Read(_persons, (PersonCount + 1) * PersonStride);
        var distances = ImmutableDictionary.CreateBuilder<(int, int), int>();
        var hops = ReadCityDistances();
        var towns = catalog.Cities.Where(c => c.Id is >= 1 and <= 46).ToArray();
        foreach (var from in towns)
            foreach (var to in towns)
                if (hops[from.Id, to.Id] < int.MaxValue)
                    distances[(from.Id, to.Id)] = hops[from.Id, to.Id];

        var forces = ImmutableArray.CreateBuilder<AllianceForce>();
        foreach (var force in catalog.Forces.Where(f => f.Id is > 0 and < 46))
        {
            var serving = catalog.Officers.Where(o => o.ForceId == force.Id && o.Status is >= 1 and <= 4).ToArray();
            var ruler = serving.Single(o => o.Status == 1);
            var cities = ImmutableArray.CreateBuilder<AllianceCity>();
            foreach (var town in towns.Where(c => c.ForceId == force.Id))
            {
                var address = CityRecord(town.Id);
                int troops = BinaryPrimitives.ReadInt32LittleEndian(Read(address + 0x3C, 4));
                if (troops is < 0 or > 300000 || Read(address + 0x30, 1)[0] != town.CorpsId)
                    throw new IOException("城市归属或兵力无法核实。");
                cities.Add(new(town.Id, town.Name, troops, 300000) { Capital = town.Id == ruler.CityId });
            }
            if (cities.Count == 0) continue;
            var officers = ImmutableArray.CreateBuilder<AllianceOfficer>();
            foreach (var officer in serving)
            {
                var row = data.AsSpan(PersonIndex(officer.Id) * PersonStride, PersonStride);
                if (BinaryPrimitives.ReadUInt16LittleEndian(row[PersonIdOffset..]) != officer.Id ||
                    row[PersonStatusOffset] != officer.Status || LiveForceForCorps(row[0x118]) != force.Id)
                    throw new IOException("在职名单已变化，请停在地图后重新读取。");
                var dislikes = ImmutableArray.CreateBuilder<int>();
                for (int i = 0; i < RelationSlots; i++)
                {
                    int id = BinaryPrimitives.ReadUInt16LittleEndian(row[(LikeOffset + 2 * (RelationSlots + i))..]);
                    if (id > 0) dislikes.Add(id);
                }
                officers.Add(new(new(officer.Id, 1), officer.Name, [.. row.Slice(0x124, 5)])
                    { Dislikes = dislikes.ToImmutable() });
            }
            forces.Add(new(new(force.Id, 1), ruler.Name, ruler.Id, cities.ToImmutable(), officers.ToImmutable()));
        }

        var after = LoadLiveOfficers();
        if (after.Battle != catalog.Battle || KarmaTurn(after.Battle) != turn ||
            !catalog.Officers.SequenceEqual(after.Officers) || !catalog.Cities.SequenceEqual(after.Cities) ||
            !catalog.Forces.SequenceEqual(after.Forces))
            throw new IOException("战局已变化，请在游戏暂停后再读一次。");
        return new(forces.ToImmutable(), towns.Length) { Distances = distances.ToImmutable() };
    }
}
