namespace LiKanhaiTools;

internal readonly record struct CloseState(bool Saving = false, bool Closing = false,
    bool EditorBusy = false, bool RegionBusy = false, bool MapBusy = false);

internal enum ShellUpdateChoice { Later, Install, Ignore }

internal sealed record ShellUpdate(string Version, bool Ignored, Action Ignore,
    Func<IProgress<int>, CancellationToken, Task<string>> Prepare, Action<string>? Discard = null);

internal sealed class ShellViewModel : ObservableState
{
    private PageDefinition _selected = PageCatalog.All[0];
    private string _notice = "就绪";
    private string _updateHint = "";
    public string UpdateHint { get => _updateHint; set => Set(ref _updateHint, value); }
    private string _directory = "";
    public string Title => _selected.Title;
    public string Subtitle => _selected.Subtitle;
    public string Notice { get => _notice; set => Set(ref _notice, value); }
    public string RootHint => string.IsNullOrWhiteSpace(_directory)
        ? "游戏目录：由主程序位置自动判断" : "游戏目录：" + _directory;
    public void SetDirectory(string directory)
    {
        _directory = directory;
        Notify(nameof(RootHint));
    }

    public static string[] LegacyComponents(string directory, Func<string, bool> exists)
    {
        var found = new List<string>();
        foreach (var (relative, label) in new[]
        {
            (Path.Combine("features", "bili"), "features\\bili"),
            (Path.Combine("features", "records"), "features\\records"),
            (Path.Combine("features", "bili", "B站今日牢房查询.exe"), "B站今日牢房查询.exe"),
            (Path.Combine("features", "records", "WarRecordSystem.exe"), "WarRecordSystem.exe"),
            (Path.Combine("features", "records", "engine", "WarRecordEngine.exe"), "WarRecordEngine.exe"),
        })
        {
            string path = Path.Combine(directory, relative);
            if (exists(path) && !found.Contains(label)) found.Add(label);
        }
        return found.ToArray();
    }

    public static string? LegacyHint(string directory, Func<string, bool> exists)
    {
        var found = LegacyComponents(directory, exists);
        return found.Length == 0 ? null : "检测到旧版组件（" + string.Join("、", found)
            + "）。1.2 已默认不再启动它们，本窗口不会运行旧程序；更新时可由安装/覆盖脚本清理。"
            + "游戏目录的 .siege-backup、战绩数据库与个人配置不会被本工具删除。";
    }

    public static bool GameRunning(IEnumerable<string> names) =>
        names.Any(name => name.StartsWith("SAN14PK_SC", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("SAN14PK_TC", StringComparison.OrdinalIgnoreCase));

    public static string StartGame(string root, string exe, Func<string, bool> exists, Action<string, string> launch)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exe) || !exists(exe)) return "启动失败：请先选择游戏主程序。";
            launch(root, exe);
            return "游戏已启动。";
        }
        catch (Exception error) { return "启动失败：" + error.Message; }
    }

    private bool _confirmingClose;
    private bool _closing;
    private readonly LatestRequest _checks = new();
    private ShellUpdate? _available;
    private CancellationTokenSource? _download;
    private string? _pending;
    public string? UpdateTip { get; private set; }
    public bool IsChecking { get; private set; }
    public bool IsDownloading => _download is not null;
    public bool CanInstall => _available is not null && !IsChecking && !IsDownloading &&
        _pending is null && !_closing && !_confirmingClose;

    public async Task<bool> CheckUpdatesAsync(bool manual, Func<Task<ShellUpdate?>> check,
        Func<string, ShellUpdateChoice> prompt)
    {
        if (IsChecking || IsDownloading || _pending is not null || _closing || _confirmingClose) return false;
        long version = _checks.Begin();
        IsChecking = true;
        UpdateHint = "正在检查更新…";
        UpdateTip = null;
        _available = null;
        try
        {
            var offer = await check();
            return PresentOffer(offer, manual, version, prompt);
        }
        catch (Exception error)
        {
            if (_checks.Current(version))
            {
                UpdateHint = "暂时无法检查更新";
                UpdateTip = error.Message;
                if (manual) Notice = "检查更新失败：" + error.Message;
            }
            return false;
        }
        finally { if (_checks.Current(version)) IsChecking = false; }
    }

    private bool PresentOffer(ShellUpdate? offer, bool manual, long version, Func<string, ShellUpdateChoice> prompt)
    {
        if (!_checks.Current(version)) return false;
        if (offer is null)
        {
            UpdateHint = "当前已是最新版本";
            return false;
        }
        if (!manual && offer.Ignored)
        {
            UpdateHint = $"已忽略 {offer.Version}";
            return false;
        }
        _available = offer;
        UpdateHint = $"新版 {offer.Version} 可用";
        UpdateTip = $"看海工具 {offer.Version} 可更新";
        if (!_checks.Current(version)) return false;
        var choice = prompt(offer.Version);
        if (!_checks.Current(version)) return false;
        if (choice == ShellUpdateChoice.Ignore)
        {
            offer.Ignore();
            _available = null;
            UpdateTip = null;
            UpdateHint = $"已忽略 {offer.Version}";
        }
        return choice == ShellUpdateChoice.Install;
    }

    public async Task<bool> DownloadUpdateAsync(bool saving, Func<bool> gameRunning, Action<string> fail)
    {
        if (saving || !CanInstall || _available is not { } offer) return false;
        using var source = new CancellationTokenSource();
        _download = source;
        bool acceptingProgress = true;
        try
        {
            if (gameRunning()) throw new IOException("请先保存并退出游戏，再更新工具。");
            var progress = new Progress<int>(percent =>
            {
                if (acceptingProgress && _download == source && !source.IsCancellationRequested)
                    UpdateHint = $"下载更新 {percent}%";
            });
            source.Token.ThrowIfCancellationRequested();
            string job;
            try { job = await offer.Prepare(progress, source.Token); }
            finally { acceptingProgress = false; }
            if (source.IsCancellationRequested)
            {
                DiscardJob(job);
                UpdateHint = "已取消下载";
                return false;
            }
            if (string.IsNullOrWhiteSpace(job)) throw new InvalidDataException("缺少已校验的更新任务。");
            _pending = job;
            UpdateHint = "校验完成，正在退出功能窗口…";
            return true;
        }
        catch (Exception error) when (error is OperationCanceledException || source.IsCancellationRequested)
        {
            UpdateHint = "已取消下载";
            return false;
        }
        catch (Exception error)
        {
            UpdateHint = "更新未完成";
            fail(error.Message);
            return false;
        }
        finally { _download = null; }
    }

    public bool CancelDownload()
    {
        if (_download is null) return false;
        _download.Cancel();
        return true;
    }

    private void AbandonUpdate()
    {
        if (_pending is not { } job) return;
        _pending = null;
        DiscardJob(job);
        UpdateHint = "更新未完成";
    }

    private void DiscardJob(string job)
    {
        try { _available?.Discard?.Invoke(job); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            UpdateTip = $"无法登记待清理的更新文件：{error.Message}";
        }
    }

    public Task<bool> CloseProgramsAsync(Func<Task> cleanup, Action<string> handoff) =>
        CloseWhenReadyAsync(() => default, cleanup, handoff, _ => { });

    public async Task<bool> CloseWhenReadyAsync(Func<CloseState> read, Func<Task> cleanup,
        Action<string> handoff, Action<bool> blockSaves, Action? releaseMap = null,
        Func<Task<bool>>? confirmMap = null)
    {
        if (_closing || _confirmingClose || CancelDownload()) return false;
        _closing = true;
        _checks.Invalidate();
        IsChecking = false;
        bool complete = false, blocked = false;
        try
        {
            if (!ReadyToClose(read())) return false;
            await cleanup();
            // 等待期间仍须响应地图保存。交接及排队关闭期间则不能再启动保存。
            blocked = true;
            blockSaves(true);
            if (!ReadyToClose(read())) return false;
            if (confirmMap is not null)
            {
                if (!await confirmMap())
                {
                    AbandonUpdate();
                    return false;
                }
                if (!ReadyToClose(read())) return false;
            }
            releaseMap?.Invoke();
            if (_pending is { } job) handoff(job);
            _pending = null;
            complete = true;
            return true;
        }
        catch (Exception error)
        {
            AbandonUpdate();
            Notice = $"关闭清理失败：{error.Message}";
            return false;
        }
        finally
        {
            if (!complete)
            {
                _closing = false;
                if (blocked) blockSaves(false);
            }
        }
    }

    private bool ReadyToClose(CloseState state)
    {
        string? reason = ClosingBarrier(state);
        if (reason is null) return true;
        AbandonUpdate();
        if (reason.Length > 0) Notice = reason;
        return false;
    }

    public static Task CleanupProgramsAsync(Func<Func<Task>?> records, Func<Func<Task>?> bili,
        Action<string> notice, Action clear) =>
        CleanupProgramsAsync(records, bili, notice, () => { }, clear);

    public static async Task CleanupProgramsAsync(Func<Func<Task>?> records, Func<Func<Task>?> bili,
        Action<string> notice, Action clearRecord, Action clearBili)
    {
        if (records() is { } stopRecords)
        {
            notice("正在停止战绩采集并等待探针清理…");
            await stopRecords();
            clearRecord();
        }
        if (bili() is { } stopBili)
        {
            notice("正在断开弹幕连接并关闭悬浮字幕…");
            await stopBili();
        }
        clearBili();
    }

    private static string? ClosingBarrier(CloseState state) => state switch
    {
        { Saving: true } => "正在保存功能设置，请完成后再关闭。",
        { Closing: true } => "",
        { EditorBusy: true } => "编辑器正在读取或保存，请稍候再关闭。",
        { RegionBusy: true } => "府域页面正在载入或保存，请稍候再关闭。",
        { MapBusy: true } => "地图页面正在载入或保存，请稍候再关闭。",
        _ => null
    };

    public bool CanStartClose(CloseState state, params Func<bool>[] confirmations)
    {
        if (_confirmingClose || _closing || CancelDownload()) return false;
        if (!ReadyToClose(state)) return false;
        if (IsChecking)
        {
            _checks.Invalidate();
            IsChecking = false;
            UpdateHint = "已取消检查更新";
        }
        _confirmingClose = true;
        bool approved = false;
        try
        {
            approved = confirmations.All(confirm => confirm());
            return approved;
        }
        finally
        {
            _confirmingClose = false;
            if (!approved) AbandonUpdate();
        }
    }

    public PageDefinition Navigate(int index)
    {
        _selected = PageCatalog.All[index];
        Notify(nameof(Title));
        Notify(nameof(Subtitle));
        return _selected;
    }
}
