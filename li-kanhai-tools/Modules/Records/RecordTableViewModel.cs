using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal sealed class RecordTableViewModel(bool compact)
{
    private readonly RecordViewState _order = new();
    private readonly List<int> _active = [];
    private RecordTable? _table;
    public ListQuery<int> Pages { get; } = new();
    public RecordFilterState Filters { get; } = new();
    public IReadOnlyList<int> Active => _active;
    public bool ShowPager => Pages.Total > 50 || Pages.PageSize != 0;
    public bool Descending => _order.Descending;

    public void Clear()
    {
        _table = null;
        Pages.Apply([]);
        _active.Clear();
        _order.Reset();
    }

    public bool Load(RecordTable table, bool preserveView)
    {
        bool preserve = preserveView && _table is not null &&
            _table.Columns.SequenceEqual(table.Columns) &&
            _table.Filters.Count == table.Filters.Count &&
            _table.Filters.Zip(table.Filters).All(pair =>
                pair.First.Column == pair.Second.Column &&
                pair.First.Kind == pair.Second.Kind &&
                pair.First.Label == pair.Second.Label &&
                (pair.First.Choices ?? []).SequenceEqual(pair.Second.Choices ?? []));
        _table = table;
        if (!preserve)
        {
            _order.Reset();
            ResetFilters();
        }
        return preserve;
    }

    public void ResetFilters()
    {
        _active.Clear();
        if (_table is null) return;
        Filters.Reset(_table.Filters);
        if (compact && _table.Filters.Count > 0) _active.Add(0);
    }

    public void AddFilter(int index)
    {
        if (compact && _table != null && (uint)index < (uint)_table.Filters.Count && !_active.Contains(index))
            _active.Add(index);
    }

    public void RemoveFilter(int index)
    {
        if (_table != null && _active.Remove(index)) Filters.Clear(index, _table.Filters[index]);
    }

    public void Sort(int column) => _order.Toggle(column);

    public IReadOnlyList<RecordRow> Rows(bool reset = true)
    {
        if (_table is null) return [];
        if (reset) Pages.Reset();
        return Pages.Apply(_order.Visible(_table, Filters)).Select(index => _table.Rows[index]).ToArray();
    }
}
