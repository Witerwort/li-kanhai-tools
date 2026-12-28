using System.Buffers.Binary;
using System.IO;

namespace LiKanhaiTools.Native.Game;

internal sealed partial class NativeGameReader
{
    internal sealed record HelperRandomPlan(Dictionary<int, int> Selections, (int ForceId, string Reason)[] Skipped)
    {
        internal int[] GovernorTransfers { get; init; } = [];
    }

    private sealed record HelperAppointment(int Officer, long Address, int City, int Corps);

    private sealed record HelperGovernance(ILookup<int, HelperAppointment> Appointments, HashSet<uint> Assigned,
        HashSet<long> Registered);

    internal HelperRandomPlan PrepareHelperRandom(HelperSnapshot expected, IReadOnlyCollection<int> forceIds,
        HelperFormerRulerPolicy policy, Random random)
    {
        if (forceIds.Count == 0 || forceIds.Count != forceIds.Distinct().Count() ||
            policy is not (HelperFormerRulerPolicy.Loyal or HelperFormerRulerPolicy.Independent))
            throw new InvalidDataException("请选择势力及原君主处理方式。");
        RequireHelperBattle(expected.Battle, expected.Turn);
        RequireLiveBytes(0x214228, "488D5712");
        var governance = ReadHelperGovernance(historicalPool: true);
        var people = expected.People.ToDictionary(person => person.Officer.Id);
        var references = expected.Forces.SelectMany(force => new[] { (int)force.Advisor, force.Ruler }).ToHashSet();
        var candidates = new List<HelperOfficer>();
        foreach (var person in expected.People)
        {
            var officer = person.Officer;
            if (!person.ReadyForHistoricalSuccession || references.Contains(officer.Id) ||
                governance.Appointments.Contains(officer.Id) || governance.Assigned.Contains((uint)officer.Id)) continue;
            try
            {
                long address = RequireHelperAvailableAddress(person, governance.Assigned);
                if (governance.Registered.Contains(address) &&
                    Read(address + LiveOfficerPostOffset, 1)[0] == 0) candidates.Add(officer);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException)
            {
                // An individual who has changed since the roster read cannot be a candidate.
                CheckHelperBattle(expected.Battle, expected.Turn);
            }
        }

        var skipped = new List<(int ForceId, string Reason)>();
        var eligible = new List<int>();
        var transfers = new List<int>();
        var forces = expected.Forces.ToDictionary(force => force.Id);
        foreach (int id in forceIds.Order())
        {
            try
            {
                if (!forces.TryGetValue(id, out var force) || !people.TryGetValue(force.Ruler, out var former))
                    throw new InvalidOperationException("无法确认现任君主。");
                RequireHelperAvailableAddress(former, governance.Assigned);
                RequireHelperLeadership(force, former);
                long home = RequireHelperCity(former);
                long governorTransfer = policy == HelperFormerRulerPolicy.Independent
                    ? RequireHelperRelease(governance, former, home) : 0;
                if (force.Advisor != 0 && force.Advisor != force.Ruler)
                {
                    var advisor = RequireHelperAdvisor(people, force);
                    RequireHelperAvailableAddress(advisor, governance.Assigned);
                    if (policy == HelperFormerRulerPolicy.Independent) RequireHelperRelease(governance, advisor, 0);
                }
                if (eligible.Count >= candidates.Count)
                {
                    skipped.Add((id, "没有足够的空闲、已登记且无职务冲突的历史武将。"));
                    continue;
                }
                eligible.Add(id);
                if (governorTransfer != 0) transfers.Add(id);
            }
            catch (Exception error) when (error is IOException or InvalidOperationException)
            {
                CheckHelperBattle(expected.Battle, expected.Turn);
                skipped.Add((id, error.Message));
            }
        }

        var selections = eligible.Count == 0 ? new Dictionary<int, int>() :
            Helper106Rules.DrawHistoricalSuccessors(candidates, eligible, random);
        CheckHelperBattle(expected.Battle, expected.Turn);
        return new(selections, skipped.ToArray()) { GovernorTransfers = transfers.ToArray() };
    }

    private HelperGovernance ReadHelperGovernance(bool historicalPool)
    {
        var appointments = new List<HelperAppointment>();
        var cities = Read(_cities, (CityCount + 1) * CityStride);
        for (int slot = 1; slot <= CityCount; slot++)
        {
            var row = cities.AsSpan(slot * CityStride, CityStride);
            ushort governor = BinaryPrimitives.ReadUInt16LittleEndian(row[LiveBaseGovernorOffset..]);
            if (governor == 0) continue;
            int id = BinaryPrimitives.ReadUInt16LittleEndian(row[0x4E..]);
            appointments.Add(new(governor, _cities + slot * CityStride + LiveBaseGovernorOffset, id, 0));
        }
        for (int gate = 0; gate < 10; gate++)
        {
            long address = _cities + LiveGateBase + gate * LiveGateStride + LiveBaseGovernorOffset;
            ushort governor = ReadUInt16(address);
            if (governor != 0) appointments.Add(new(governor, address, 52 + gate, 0));
        }
        if (historicalPool)
        {
            for (int id = 1; id < LiveAreaCount; id++)
            {
                long area = TryUInt64(_root + LiveAreaTable + id * sizeof(long));
                if (area < 0x10000) continue;
                long address = area + 0x36;
                ushort officer = ReadUInt16(address);
                if (officer != 0) appointments.Add(new(officer, address, 0, 0));
            }
            var corps = Read(_corps, CorpsCount * CorpsStride);
            for (int id = 1; id < CorpsCount; id++)
            {
                if (corps[id * CorpsStride + 0x10] is 0 or >= ForceCount) continue;
                ushort officer = BinaryPrimitives.ReadUInt16LittleEndian(corps.AsSpan(id * CorpsStride + 0x12));
                if (officer != 0) appointments.Add(new(officer, _corps + id * CorpsStride + 0x12, 0, id));
            }
        }
        return new(appointments.ToLookup(post => post.Officer), LiveAssignedOfficerIds().ToHashSet(),
            historicalPool ? LiveRosterMembers().ToHashSet() : []);
    }

    private (long Force, long Corps) RequireHelperLeadership(HelperForce force, HelperPerson former)
    {
        var officer = former.Officer;
        if (force.Id is < 1 or > 45 || officer.Status != 1 || officer.ForceId != force.Id || officer.CorpsId is < 1 or >= CorpsCount)
            throw new InvalidOperationException("无法确认现任君主和军团归属。");
        long forceAddress = _forces + force.Id * ForceStride;
        long corpsAddress = _corps + officer.CorpsId * CorpsStride;
        if (ReadUInt16(forceAddress + 0x10) != force.Ruler || ReadUInt16(forceAddress + 0x52) != force.Advisor ||
            ReadUInt16(corpsAddress + 0x12) != force.Ruler)
            throw new IOException("君主、军师或军团主将已变化，请重新读取。");
        return (forceAddress, corpsAddress);
    }

    private long RequireHelperCity(HelperPerson former)
    {
        int residence = BinaryPrimitives.ReadUInt16LittleEndian(former.Record.AsSpan(LiveOfficerHomeOffset));
        if (residence is < 1 or > CityCount) throw new InvalidOperationException("现任君主须驻于普通城市。");
        long home = CityRecord(residence);
        if (Read(home + 0x30, 1)[0] != former.Officer.CorpsId || Read(home + 0x69, 1)[0] != 0)
            throw new InvalidOperationException("现任君主的驻地未归属本军团。");
        return home;
    }

    private static HelperPerson RequireHelperAdvisor(Dictionary<int, HelperPerson> people, HelperForce force)
    {
        if (!people.TryGetValue(force.Advisor, out var advisor) || advisor.Officer.ForceId != force.Id || advisor.Officer.Status != 4)
            throw new InvalidOperationException("当前军师的身份或势力无法核实。");
        return advisor;
    }

    private static long RequireHelperRelease(HelperGovernance governance, HelperPerson person, long rulerHome)
    {
        var officer = person.Officer;
        var remaining = governance.Appointments[officer.Id]
            .Where(post => rulerHome == 0 || post.Corps != officer.CorpsId).ToArray();
        if (remaining.Length == 0) return 0;
        if (rulerHome != 0 && remaining.Length == 1 && remaining[0].Address == rulerHome + LiveBaseGovernorOffset &&
            remaining[0].City == BinaryPrimitives.ReadUInt16LittleEndian(person.Record.AsSpan(LiveOfficerHomeOffset)))
            return remaining[0].Address;
        throw new InvalidOperationException($"{officer.Name}仍负责其他军团、据点或地域，须先解除相关职务。");
    }

    private long RequireHelperAvailableAddress(HelperPerson person, HashSet<uint> assigned)
    {
        long address = RequireHelperPerson(person);
        var record = Read(address, PersonStride);
        if (!AtHelperHome(record) || !record.AsSpan(LiveOfficerHomeOffset, sizeof(ushort) * 2)
            .SequenceEqual(person.Record.AsSpan(LiveOfficerHomeOffset, sizeof(ushort) * 2)) || assigned.Contains((uint)person.Officer.Id))
            throw new InvalidOperationException($"请先让{person.Officer.Name}结束行动并返回驻地。");
        return address;
    }
}
