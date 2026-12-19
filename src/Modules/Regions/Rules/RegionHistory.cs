namespace LiKanhaiTools;

internal sealed class RegionHistory
{
    private sealed record Entry(RegionIncome Region, int Gold, int Food, int Troops);
    private readonly LinkedList<Entry[]> _history = new();

    public int Count => _history.Count;

    public void Remember(IEnumerable<RegionIncome> regions)
    {
        _history.AddLast(regions.Select(r => new Entry(r, r.Gold, r.Food, r.Troops)).ToArray());
        if (_history.Count > 128) _history.RemoveFirst();
    }

    public void Clear() => _history.Clear();

    public bool Restore()
    {
        if (_history.Last is not { } last) return false;
        _history.RemoveLast();
        foreach (var item in last.Value)
        {
            item.Region.Gold = item.Gold;
            item.Region.Food = item.Food;
            item.Region.Troops = item.Troops;
        }
        return true;
    }
}
