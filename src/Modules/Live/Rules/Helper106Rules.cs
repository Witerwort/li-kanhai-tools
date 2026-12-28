using System.IO;

namespace LiKanhaiTools;

internal sealed record HelperOfficer(int Slot, int Id, string Name, int Status, int ForceId, int CorpsId,
    int Leadership, int Strength)
{
    public string Label => $"{Slot:D4} · {Name}（ID {Id:D4}）";
}

internal enum HelperFormerRulerPolicy { Succession, Loyal, Independent }

internal static class Helper106Rules
{
    internal static HelperOfficer[] Deaths(IEnumerable<HelperOfficer> officers) => officers
        .Where(row => row.Slot is >= 1 and <= 1000 && row.Status == 9)
        .OrderBy(row => row.Slot).ToArray();

    internal static HelperOfficer[] NotableDeaths(IEnumerable<HelperOfficer> officers, int threshold)
    {
        if (threshold is < 0 or > 255) throw new InvalidDataException("名将阈值须为 0–255。");
        return Deaths(officers).Where(row => row.Leadership >= threshold || row.Strength >= threshold).ToArray();
    }

    internal static (int ForceId, int Count)[] TopForces(IEnumerable<HelperOfficer> officers) => officers
        .Where(row => row.Slot is >= 1 and <= 1650 && row.ForceId is >= 1 and <= 45 &&
            row.CorpsId is >= 1 and <= 51 && row.Status is >= 1 and <= 8)
        .GroupBy(row => row.ForceId).Select(group => (ForceId: group.Key, Count: group.Count()))
        .OrderByDescending(row => row.Count).ThenBy(row => row.ForceId).Take(10).ToArray();

    internal static HelperOfficer[] HeartTargets(IEnumerable<HelperOfficer> officers, int start, int end)
    {
        if (start < 1 || end > 1650 || start > end)
            throw new InvalidDataException("武将槽号范围须为 1–1650，且起始编号不能大于结束编号。");
        return officers.Where(row => row.Slot >= start && row.Slot <= end && row.Status is >= 1 and <= 9)
            .OrderBy(row => row.Slot).ToArray();
    }

    internal static void RequireSuccession(HelperOfficer former, HelperOfficer successor)
    {
        if (!CanSucceed(former, successor))
            throw new InvalidOperationException("请选择与现任君主同势力、同军团的现役武将。");
    }

    internal static bool CanSucceed(HelperOfficer former, HelperOfficer successor) =>
        former.Id != successor.Id && former.Status == 1 && successor.Status is >= 2 and <= 4 &&
        former.ForceId > 0 && successor.ForceId == former.ForceId && former.CorpsId > 0 && successor.CorpsId == former.CorpsId;

    internal static Dictionary<int, int> DrawSuccessors(IEnumerable<HelperOfficer> officers,
        IReadOnlyCollection<int> forces, Random random)
    {
        var people = officers.ToLookup(person => person.ForceId);
        var selections = new Dictionary<int, int>();
        foreach (int force in forces.Order())
        {
            var former = people[force].SingleOrDefault(person => person.Status == 1)
                ?? throw new InvalidDataException($"势力 {force} 的现任君主无法核实。");
            var candidates = people[force].Where(person => CanSucceed(former, person)).OrderBy(person => person.Slot).ToArray();
            if (candidates.Length == 0) throw new InvalidOperationException($"{former.Name}势力没有合格的同军团继任者。");
            selections.Add(force, candidates[random.Next(candidates.Length)].Id);
        }
        return selections;
    }

    internal static bool IsHistoricalCandidate(HelperOfficer officer) =>
        officer.Slot is >= 1 and <= 1000 && officer.Status is 4 or 5;

    internal static Dictionary<int, int> DrawHistoricalSuccessors(IEnumerable<HelperOfficer> candidates,
        IReadOnlyCollection<int> forces, Random random)
    {
        var pool = candidates.Where(IsHistoricalCandidate).OrderBy(person => person.Slot).Select(person => person.Id).Distinct().ToList();
        if (forces.Count == 0 || pool.Count < forces.Count)
            throw new InvalidOperationException("合格历史武将不足，无法为每个所选势力抽取不同君主。");
        var selections = new Dictionary<int, int>();
        foreach (int force in forces.Order())
        {
            int index = random.Next(pool.Count);
            selections.Add(force, pool[index]);
            pool.RemoveAt(index);
        }
        return selections;
    }
}
