namespace LiKanhaiTools;

internal sealed class RelationSelection(IEnumerable<int> initial, int capacity, bool includeZero)
{
    private readonly List<int> _selected = initial.Where(id => includeZero || id != 0).Distinct().ToList();
    public int Count => _selected.Count;
    public int Capacity => capacity;
    public int[] Snapshot() => _selected.ToArray();
    public bool Contains(int id) => _selected.Contains(id);
    public bool Matches(int id, string name, string term) =>
        (includeZero || id != 0) && SearchTerms.Numbered(id, name, term);

    public bool TrySet(int id, bool value)
    {
        if (!value)
        {
            _selected.Remove(id);
            return true;
        }
        if (Contains(id)) return true;
        if ((id == 0 && !includeZero) || Count >= capacity) return false;
        _selected.Add(id);
        return true;
    }
}
