namespace LiKanhaiTools;

// 单一调用线程负责状态和通知。只有 ReloadAsync 的 read 在后台运行，须只捕获独立输入。
internal sealed class RosterCommands
{
    private readonly LatestRequest _catalog = new();
    private string? _pendingFixedSource;
    public bool IsClosed { get; private set; }
    public bool IsBusy { get; private set; }

    private bool _changingSearch;
    public string BoundSearch { get; private set; } = "";
    public void SearchBound(string text) => BoundSearch = text;

    public void SearchChanged(Func<bool> accept, Action apply, Action<string> restore)
    {
        if (_changingSearch) return;
        _changingSearch = true;
        try
        {
            if (AllowChange(false) && accept() && AllowChange(false)) apply();
            else restore(BoundSearch);
        }
        finally { _changingSearch = false; }
    }

    public void OfficerSaved(Action<string> setText, Action reload)
    {
        bool previous = _changingSearch;
        _changingSearch = true;
        try
        {
            setText("");
            reload();
        }
        finally { _changingSearch = previous; }
    }

    public static string ScenarioPath(string shared, string? selectedRoot, string? selected) =>
        (selectedRoot == shared ? selected : null) ?? Path.Combine(Path.GetDirectoryName(shared) ?? "", "scedaex01.s14");

    public static bool SameScenario(bool custom, string active, string path) =>
        !custom && string.Equals(active, path, StringComparison.OrdinalIgnoreCase);

    public static T? MatchScenario<T>(IEnumerable<T> items, Func<T, string> path, string active) where T : class =>
        items.FirstOrDefault(item => string.Equals(path(item), active, StringComparison.OrdinalIgnoreCase));

    // 先让选择控件完成匹配，再按需读取目录外的手选剧本。
    public static T? ExtraScenario<T>(bool custom, T? selected, string active,
        Func<string, bool> exists, Func<string, T> read) where T : class =>
        !custom && selected is null && exists(active) ? read(active) : null;

    public bool AllowChange(bool dirty) => !IsClosed && !IsBusy && !dirty;

    // 缺失文件恢复时可能尚无绑定文档，在途读取仍须阻止同一文件的 040 写入。
    public bool IsEditingFixedFile(string? active, string file)
    {
        bool Matches(string? path) => !string.IsNullOrWhiteSpace(path) &&
            string.Equals(Path.GetFullPath(path), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase);
        return !IsClosed && (Matches(active) || Matches(_pendingFixedSource));
    }

    public void Close()
    {
        IsClosed = true;
        _pendingFixedSource = null;
        _catalog.Invalidate();
    }

    // 局部切换可撤销。共享路径已变或写后回读失败时必须解绑旧文档。
    public void ReadSource<T>(bool reversible, Func<T> read, Action<T> bind,
        Action restore, Action clear, Action<Exception> fail)
    {
        if (IsClosed || IsBusy) return;
        IsBusy = true;
        T value;
        try
        {
            try { value = read(); }
            finally { IsBusy = false; }
        }
        catch (Exception error)
        {
            if (IsClosed) return;
            if (reversible) restore();
            else clear();
            fail(error);
            return;
        }
        if (!IsClosed) bind(value);
    }

    public async Task RefreshAsync<T>(Func<Task<T>> load, Action<T> bind, Action<Exception> fail)
    {
        if (IsClosed) return;
        long request = _catalog.Begin();
        T value;
        try { value = await load(); }
        catch (Exception error)
        {
            if (_catalog.Current(request)) fail(error);
            return;
        }
        if (_catalog.Current(request)) bind(value);
    }

    public async Task ReloadAsync<T>(Func<T> read, Func<bool> current, Action<T> bind, Action<Exception> fail,
        string? fixedSource = null)
    {
        if (IsBusy || IsClosed) return;
        IsBusy = true;
        _pendingFixedSource = fixedSource;
        T result;
        try { result = await Task.Run(read); }
        catch (Exception error)
        {
            if (!IsClosed && current()) fail(error);
            return;
        }
        finally
        {
            _pendingFixedSource = null;
            IsBusy = false;
        }
        if (!IsClosed && current()) bind(result);
    }

    public bool TryExchange(bool customOfficer, bool import, Func<string?> pick, Func<bool> confirm,
        Func<bool> current, Action<string> execute)
    {
        if (IsBusy || IsClosed) return false;
        if (!customOfficer) throw new InvalidOperationException("请先切换到自建武将并载入账号存档。");
        return TrySubmit(() =>
        {
            string? path = pick();
            if (string.IsNullOrWhiteSpace(path) || IsClosed || !current()) return null;
            if (import && !confirm()) return null;
            return () => execute(path);
        }, current);
    }

    public bool TryClear(bool supported, Action guard, Func<bool> confirm, Func<bool> current, Action execute) =>
        supported && TrySubmit(() =>
        {
            guard();
            return confirm() ? execute : null;
        }, current);

    private bool TrySubmit(Func<Action?> prepare, Func<bool> current)
    {
        if (IsBusy || IsClosed || !current()) return false;
        IsBusy = true;
        try
        {
            var action = prepare();
            if (action is null || IsClosed || !current()) return false;
            action();
            return true;
        }
        finally { IsBusy = false; }
    }
}
