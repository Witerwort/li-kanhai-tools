namespace LiKanhaiTools;

// The owner supplies independent snapshots. Only a successful submission advances the baseline.
internal sealed class EditorSession<T> : ObservableState
{
    private readonly LinkedList<T> _undo = new();
    private T _baseline = default!;
    private bool _loaded;
    public T Current { get; private set; } = default!;
    public bool IsBusy { get; private set; }
    public bool IsDirty => _loaded && !EqualityComparer<T>.Default.Equals(_baseline, Current);
    public bool CanUndo => _undo.Count > 0 && !IsBusy;

    public void Load(T snapshot)
    {
        EnsureIdle();
        Accept(snapshot);
    }

    private void Accept(T snapshot)
    {
        _loaded = true;
        _baseline = Current = snapshot;
        _undo.Clear();
        Publish();
    }

    public void Change(T snapshot)
    {
        EnsureIdle();
        if (!_loaded) throw new InvalidOperationException("请先载入数据。");
        if (EqualityComparer<T>.Default.Equals(Current, snapshot)) return;
        _undo.AddLast(Current);
        if (_undo.Count > 128) _undo.RemoveFirst();
        Current = snapshot;
        Publish();
    }

    public void Undo()
    {
        if (!CanUndo) return;
        Current = _undo.Last!.Value;
        _undo.RemoveLast();
        Publish();
    }

    public async Task SaveAsync(Func<T, Task<T>> submit)
    {
        EnsureIdle();
        if (!_loaded) throw new InvalidOperationException("请先载入数据。");
        IsBusy = true;
        try
        {
            Publish();
            Accept(await submit(Current));
        }
        finally
        {
            IsBusy = false;
            Publish();
        }
    }

    private void EnsureIdle()
    {
        if (IsBusy) throw new InvalidOperationException("正在保存，请稍候。");
    }

    private void Publish()
    {
        Notify(nameof(Current));
        Notify(nameof(IsBusy));
        Notify(nameof(IsDirty));
        Notify(nameof(CanUndo));
    }
}
