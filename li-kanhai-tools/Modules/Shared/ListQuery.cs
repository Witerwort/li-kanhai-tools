namespace LiKanhaiTools;

internal sealed class ListQuery<T> : ObservableState
{
    private int _size;
    public int PageSize
    {
        get => _size;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (Set(ref _size, value)) Reset();
        }
    }
    public int Page { get; private set; }
    public int Total { get; private set; }
    public int Pages => Total == 0 ? 0 : PageSize == 0 ? 1 : 1 + (Total - 1) / PageSize;
    public bool HasPrevious => Page > 0;
    public bool HasNext => Page + 1 < Pages;
    public string Summary => $"{(Pages == 0 ? 0 : Page + 1)} / {Pages} 页 · {Total} 条";

    public void Reset() => Page = 0;
    public void Move(int delta) => Page = (int)Math.Clamp((long)Page + delta, 0, Math.Max(0, Pages - 1));

    public IReadOnlyList<T> Apply(IEnumerable<T> source, Func<T, bool>? match = null,
        Func<IEnumerable<T>, IEnumerable<T>>? sort = null)
    {
        var filtered = match is null ? source : source.Where(match);
        var items = (sort is null ? filtered : sort(filtered)).ToList();
        Total = items.Count;
        Move(0);
        Notify(nameof(Page));
        Notify(nameof(Total));
        Notify(nameof(Pages));
        Notify(nameof(Summary));
        Notify(nameof(HasPrevious));
        Notify(nameof(HasNext));
        return PageSize == 0 ? items : items.Skip(Page * PageSize).Take(PageSize).ToArray();
    }
}
