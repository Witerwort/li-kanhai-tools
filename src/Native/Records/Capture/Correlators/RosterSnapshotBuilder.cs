using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Correlators;

internal static class RosterSnapshotBuilder
{
    internal static IReadOnlyList<PersonRosterRecord> BuildPeople(
        IReadOnlyDictionary<int, PersonSnapshot> people,
        IReadOnlyDictionary<int, int> titleIds,
        IReadOnlyList<ForceRosterRecord> forces)
    {
        // A newly declared ruler can retain the old force in the corps field.
        // The force array is authoritative for the ruler's own membership.
        var rulerForces = forces.Where(x => x.Active && x.RulerId is > 0)
            .GroupBy(x => x.RulerId!.Value)
            .ToDictionary(x => x.Key, x => x.Last().ForceId);
        return people.OrderBy(x => x.Key)
            .Select(x => new PersonRosterRecord(x.Key,
                rulerForces.GetValueOrDefault(x.Key, x.Value.ForceId), x.Value.Status,
                titleIds.GetValueOrDefault(x.Key))).ToList();
    }
}
