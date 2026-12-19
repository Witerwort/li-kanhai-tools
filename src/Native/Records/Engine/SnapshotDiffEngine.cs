using System.Security.Cryptography;
using System.Text;

namespace LiKanhaiTools.Native.Records.Engine;

internal sealed record PersonSnapshot(int ForceId, int Status);

internal sealed class GameSnapshot
{
    public IReadOnlyDictionary<int, int> Cities { get; }
    public IReadOnlyDictionary<int, PersonSnapshot> People { get; }

    public GameSnapshot(IReadOnlyDictionary<int, int> cities, IReadOnlyDictionary<int, PersonSnapshot> people)
    {
        Cities = new Dictionary<int, int>(cities);
        People = new Dictionary<int, PersonSnapshot>(people);
    }

    /// <summary>Matches records.py's sorted compact JSON SHA-256 fingerprint.</summary>
    public string Fingerprint()
    {
        var text = new StringBuilder("{\"cities\":[");
        bool first = true;
        foreach (var (id, force) in Cities.OrderBy(x => x.Key))
        {
            if (!first) text.Append(',');
            text.Append('[').Append(id).Append(',').Append(force).Append(']');
            first = false;
        }
        text.Append("],\"people\":[");
        first = true;
        foreach (var (id, person) in People.OrderBy(x => x.Key))
        {
            if (!first) text.Append(',');
            text.Append('[').Append(id).Append(",[").Append(person.ForceId).Append(',')
                .Append(person.Status).Append("]]");
            first = false;
        }
        text.Append("]}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).ToLowerInvariant();
    }
}

internal sealed record PersonStatusChange(int PersonId, int OldForceId, int NewForceId,
    int OldStatus, int NewStatus);

internal sealed record SnapshotDecision(int ChangedCities, int ChangedPersonStatuses,
    bool PossibleSaveBoundary, string? BeforeFingerprint, string? AfterFingerprint,
    IReadOnlyList<PersonStatusChange> StatusChanges, int ChangedPersonForces = 0);

/// <summary>
/// Pure, offline equivalent of monitor.py's save-boundary gate and records.py's status diff.
/// The caller must perform the legacy double-read stability check before calling Evaluate.
/// The caller may use stable ownership and force differences to trigger timely derivation.
/// </summary>
internal static class SnapshotDiffEngine
{
    public static SnapshotDecision Evaluate(GameSnapshot before, GameSnapshot after)
    {
        int cityChanges = after.Cities.Count(x => !before.Cities.TryGetValue(x.Key, out int old) || old != x.Value);
        int personStatusChanges = after.People.Count(x =>
            !before.People.TryGetValue(x.Key, out var old) || old.Status != x.Value.Status);
        int personForceChanges = after.People.Count(x =>
            before.People.TryGetValue(x.Key, out var old) && old.ForceId != x.Value.ForceId);
        if (cityChanges > 10 && personStatusChanges > 100)
            return new SnapshotDecision(cityChanges, personStatusChanges, true,
                before.Fingerprint(), after.Fingerprint(), [], personForceChanges);

        var changes = new List<PersonStatusChange>();
        foreach (var (id, current) in before.People)
        {
            if (!after.People.TryGetValue(id, out var next) || current.Status == next.Status) continue;
            changes.Add(new PersonStatusChange(id, current.ForceId, next.ForceId,
                current.Status, next.Status));
        }
        return new SnapshotDecision(cityChanges, personStatusChanges, false, null, null,
            changes, personForceChanges);
    }
}
