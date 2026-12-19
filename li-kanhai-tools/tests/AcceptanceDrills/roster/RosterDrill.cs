using LiKanhaiTools;

namespace AcceptanceDrills;

internal static class RosterDrill
{
    public static (int[] Page, int[] Selected, int Total) Query(
        IEnumerable<(int Id, string? Name)> rows, string term, bool descending,
        int page, int size, IReadOnlyCollection<int> selected)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);

        string query = term.Trim();
        var matches = rows
            .Select(row => (row.Id, Name: string.IsNullOrWhiteSpace(row.Name) ? "" : row.Name))
            .Where(row => SearchTerms.Numbered(row.Id, row.Name, query))
            .OrderBy(row => row.Name.Length == 0);
        var ordered = descending
            ? matches.ThenByDescending(row => row.Name, StringComparer.OrdinalIgnoreCase)
            : matches.ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase);

        int[] ids = ordered.Select(row => row.Id).ToArray();
        int[] retained = ids.Intersect(selected).ToArray();
        long offset = (long)(page - 1) * size;
        int[] current = offset >= ids.Length ? [] : ids.Skip((int)offset).Take(size).ToArray();
        return (current, retained, ids.Length);
    }
}
