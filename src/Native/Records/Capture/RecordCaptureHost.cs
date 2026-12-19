using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>
/// 采集宿主工厂：只做设置校验与组件装配，不启动真实进程、不打开真实数据库
/// （数据库由宿主在 StartAsync 之后的后台循环里创建）。测试可注入假连接器。
/// </summary>
internal sealed class RecordCaptureHostFactory : IRecordCaptureHostFactory
{
    /// <summary>显式参数less 构造，供 UI 启动时注册（internal 类的默认构造不可直接 new）。</summary>
    public RecordCaptureHostFactory()
    {
    }

    public IRecordCaptureHost Create(RecordCaptureOptions options, string installDirectory)
    {
        var normalized = RecordCaptureOptionsValidator.Validate(options, installDirectory);
        var connector = new ProcessCaptureSessionConnector(normalized);
        return new RecordCaptureHost(normalized, installDirectory, connector);
    }

    /// <summary>测试/离线验证入口：注入假内存连接器，不触碰真实进程。</summary>
    internal static RecordCaptureHost CreateWithConnector(RecordCaptureOptions options,
        string installDirectory, ICaptureSessionConnector connector)
    {
        var normalized = RecordCaptureOptionsValidator.Validate(options, installDirectory);
        return new RecordCaptureHost(normalized, installDirectory, connector);
    }
}

internal static class RecordCaptureOptionsValidator
{
    public static RecordCaptureOptions Validate(RecordCaptureOptions options, string installDirectory)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(installDirectory))
            throw new ArgumentException("安装目录不能为空", nameof(installDirectory));
        if (string.IsNullOrWhiteSpace(options.CampaignName))
            throw new ArgumentException("存档名不能为空；同一局游戏应使用同一个存档名。", nameof(options));
        if (options.CampaignName.Trim().Length > 200)
            throw new ArgumentException("存档名过长（最多 200 字符）。", nameof(options));
        string databasePath = RecordDatabase.ResolveDatabasePath(installDirectory, options.DatabasePath);
        string? exePath = options.GameExePath;
        if (string.IsNullOrWhiteSpace(exePath)) exePath = null;
        else if (!Path.IsPathFullyQualified(exePath))
            exePath = Path.GetFullPath(Path.Combine(installDirectory,
                exePath.Trim().Replace('/', Path.DirectorySeparatorChar)));
        if (exePath is not null && Directory.Exists(exePath))
            throw new ArgumentException($"游戏主程序路径指向目录：{exePath}", nameof(options));
        int poll = options.PollIntervalMilliseconds <= 0 ? 50 : options.PollIntervalMilliseconds;
        poll = Math.Clamp(poll, 20, 1000);
        return options with
        {
            DatabasePath = databasePath,
            CampaignName = options.CampaignName.Trim(),
            GameExePath = exePath,
            PollIntervalMilliseconds = poll,
        };
    }
}

/// <summary>旧版 config.json（exe/campaign/db/capture_hook）读取，供 UI/发布域迁移设置用。</summary>
internal static class RecordCaptureConfig
{
    public const string DefaultDatabasePath = "data/war_records.sqlite3";

    public static RecordCaptureOptions Load(string configPath, string installDirectory)
    {
        if (!File.Exists(configPath))
            throw new FileNotFoundException($"旧版采集配置不存在：{configPath}", configPath);
        using var document = JsonDocument.Parse(File.ReadAllText(configPath, Encoding.UTF8));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"旧版采集配置不是 JSON 对象：{configPath}");
        string db = ReadString(root, "db") ?? DefaultDatabasePath;
        string campaign = ReadString(root, "campaign") ?? "未命名档案";
        string? exe = ReadString(root, "exe");
        bool captureHook = root.TryGetProperty("capture_hook", out var hook) &&
                           hook.ValueKind == JsonValueKind.True;
        return RecordCaptureOptionsValidator.Validate(
            new RecordCaptureOptions(db, campaign, captureHook, exe), installDirectory);
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}

/// <summary>
/// 旧版记录引擎的库锁探测：engine_main.py 在 &lt;db&gt;.engine.lock 写入 PID。
/// 旧引擎仍存活时拒绝启动原生采集，避免两套引擎同时写同一数据库；PID 失效的残留锁忽略。
/// </summary>
internal static class LegacyRecorderLock
{
    public static string? DescribeActiveLock(string databasePath)
    {
        string lockPath = Path.ChangeExtension(databasePath, ".engine.lock");
        if (!File.Exists(lockPath)) return null;
        string text;
        try { text = File.ReadAllText(lockPath).Trim(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (!int.TryParse(text, out int pid) || pid <= 0) return null;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited) return null;
            return $"检测到旧版记录引擎正在运行（PID {pid}，锁文件 {lockPath}）。";
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
}

/// <summary>
/// 原生战绩采集宿主。状态机：Stopped → WaitingForGame → Running →（Faulted 可读原因）；
/// 主循环按配置间隔（默认 50ms）读取稳定快照 → SnapshotDiffEngine → OfflineEventWriter 写库，
/// 读档大跳变按旧规则写 possible_save_boundaries 并重设基线。停止时取消循环并等待其完成（常规 2 秒，启用探针时 28 秒）。
/// </summary>
internal sealed partial class RecordCaptureHost : IRecordCaptureHost
{
    private const int MaxConsecutiveReadFailures = 20;
    private const int MaxConsecutiveWriteFailures = 3;

    private readonly RecordCaptureOptions _options;
    private readonly string _databasePath;
    private readonly string _installDirectory;
    private readonly TimeSpan _pollInterval;
    private readonly TimeSpan _retryDelay;
    private readonly ICaptureSessionConnector _connector;
    private readonly object _gate = new();
    private readonly object _statusGate = new();

    private CancellationTokenSource? _lifetime;
    private Task? _loop;
    private Mutex? _instanceMutex;
    private RecordCaptureStatus _status =
        new(RecordCaptureState.Stopped, "未启动", UpdatedAt: DateTimeOffset.Now);
    private bool _stopTimedOut; // Protected by _statusGate until explicit stop or a new lifetime.
    private bool _disposed;
    private Task? _stopping;
    private Task? _disposal;

    internal RecordCaptureHost(RecordCaptureOptions options, string installDirectory,
        ICaptureSessionConnector connector)
    {
        _options = options;
        _installDirectory = installDirectory;
        _databasePath = RecordDatabase.ResolveDatabasePath(installDirectory, options.DatabasePath);
        _pollInterval = TimeSpan.FromMilliseconds(options.PollIntervalMilliseconds);
        _retryDelay = TimeSpan.FromMilliseconds(Math.Max(300, options.PollIntervalMilliseconds * 6));
        _connector = connector;
    }

    public RecordCaptureStatus Status
    {
        get { lock (_statusGate) return _status; }
    }

    public event EventHandler<RecordCaptureStatus>? StatusChanged;

    internal string DatabasePath => _databasePath;
    internal bool IsRunning
    {
        get { lock (_gate) return _loop is { IsCompleted: false }; }
    }

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RecordCaptureStatus conflict;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposal is not null || _disposed, this);
            if (_loop is { IsCompleted: false }) return Task.CompletedTask;

            // A pending stop owns its old cancellation source until Cancel returns.
            if (_stopping is null) _lifetime?.Dispose();
            _stopping = null;
            _loop = null;
            _lifetime = new CancellationTokenSource();
            lock (_statusGate) _stopTimedOut = false;
            var mutex = new Mutex(false, MutexName(_databasePath), out bool createdNew);
            if (createdNew)
            {
                _instanceMutex = mutex;
                CancellationToken token = _lifetime.Token;
                _loop = Task.Run(() => RunAsync(token), CancellationToken.None);
                return Task.CompletedTask;
            }
            mutex.Dispose();
            lock (_statusGate)
                conflict = StoreStatusLocked(RecordCaptureState.Faulted,
                    "已有战绩采集宿主在运行（同一数据库），本次启动已取消以避免重复记录。");
        }
        Notify(conflict);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        Task? loop;
        CancellationTokenSource? lifetime;
        TaskCompletionSource done;
        lock (_gate)
        {
            if (_disposed) return Task.CompletedTask;
            if (_stopping is not null) return _stopping;
            loop = _loop;
            lifetime = _lifetime;
            done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _stopping = done.Task;
        }
        _ = StopLoopAsync(loop, lifetime, done);
        return done.Task;
    }

    private async Task StopLoopAsync(Task? loop, CancellationTokenSource? lifetime, TaskCompletionSource done)
    {
        Exception? error = null;
        try
        {
            lifetime?.Cancel();
            string? failure = loop is null ? null : await WaitForLoopAsync(loop).ConfigureAwait(false);
            RecordCaptureStatus? status = null;
            lock (_gate)
            {
                if (ReferenceEquals(loop, _loop) && ReferenceEquals(lifetime, _lifetime))
                    status = FinishStop(failure);
            }
            if (status is not null) Notify(status);
        }
        catch (Exception failure)
        {
            error = failure;
        }
        lock (_gate)
        {
            if (!ReferenceEquals(lifetime, _lifetime)) lifetime?.Dispose();
            if (ReferenceEquals(_stopping, done.Task)) _stopping = null;
            if (error is null) done.SetResult();
            else done.SetException(error);
        }
    }

    private async Task<string?> WaitForLoopAsync(Task loop)
    {
        try
        {
            // Probe detach and independent guard readback can take up to 20 seconds.
            await loop.WaitAsync(TimeSpan.FromSeconds(_options.CaptureHookEnabled ? 28 : 2))
                .ConfigureAwait(false);
        }
        catch (TimeoutException) when (!loop.IsFaulted)
        {
            return "停止超时：采集循环或探针断点恢复未完成。";
        }
        catch (OperationCanceledException) { /* 循环内部取消属于正常停止路径 */ }
        catch (Exception error)
        {
            return $"采集循环异常结束：{error.Message}";
        }
        return null;
    }

    // Caller holds _gate and has verified both identities. A timeout never frees a running loop.
    private RecordCaptureStatus? FinishStop(string? failure)
    {
        if (_loop is not { IsCompleted: false })
        {
            _loop = null;
            _lifetime = null;
            _instanceMutex?.Dispose();
            _instanceMutex = null;
        }
        lock (_statusGate)
        {
            _stopTimedOut = _loop is not null;
            if (failure is not null) return StoreStatusLocked(RecordCaptureState.Faulted, failure);
            return _status.State == RecordCaptureState.Stopped ? null : StoreStatusLocked(RecordCaptureState.Stopped, "已停止");
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        bool faulted = false;
        RecordDatabase? database = null;
        try
        {
            string? legacyLock = LegacyRecorderLock.DescribeActiveLock(_databasePath);
            if (legacyLock is not null)
            {
                faulted = true;
                SetStatus(RecordCaptureState.Faulted,
                    legacyLock + " 已拒绝写入以避免与旧版记录引擎双写同一数据库。");
                return;
            }
            try
            {
                database = new RecordDatabase(_databasePath);
            }
            catch (Exception error)
            {
                faulted = true;
                SetStatus(RecordCaptureState.Faulted, $"无法准备战绩数据库：{error.Message}");
                return;
            }

            long campaignId;
            try
            {
                campaignId = database.EnsureCampaign(_options.CampaignName);
            }
            catch (Exception error)
            {
                faulted = true;
                SetStatus(RecordCaptureState.Faulted, $"无法创建/查询战绩档案：{error.Message}");
                return;
            }

            SetStatus(RecordCaptureState.WaitingForGame,
                "等待 SAN14PK_SC 游戏进程……", campaignId: campaignId);

            faulted = await MonitorAsync(database, campaignId, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ReleaseCapture(database, faulted);
        }
    }

    private void ReleaseCapture(RecordDatabase? database, bool faulted)
    {
        try { database?.Dispose(); }
        finally
        {
            lock (_gate)
            {
                _instanceMutex?.Dispose();
                _instanceMutex = null;
            }
        }
        if (!faulted && Status.State is not (RecordCaptureState.Stopped or RecordCaptureState.Faulted))
            SetStatus(RecordCaptureState.Stopped, "已停止", campaignId: Status.CampaignId);
    }

    private async Task<bool> MonitorAsync(RecordDatabase database, long campaignId,
        CancellationToken cancellationToken)
    {
        bool faulted = false;
        while (!cancellationToken.IsCancellationRequested)
        {
            var (session, outcome) = Connect(campaignId, cancellationToken);
            if (outcome != ConnectionOutcome.Continue) return outcome == ConnectionOutcome.Failed;
            if (session is null)
            {
                await DelayAsync(_retryDelay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                await RunSessionAsync(session, database, campaignId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                faulted = true;
                SetStatus(RecordCaptureState.Faulted,
                    $"采集会话异常结束：{error.Message}", campaignId: campaignId,
                    processId: session.ProcessId, exePath: session.ExePath);
            }
            finally
            {
                session.Dispose();
            }

            if (cancellationToken.IsCancellationRequested) break;
            if (faulted || Status.State == RecordCaptureState.Faulted)
            {
                faulted = true;
                break;
            }
            SetStatus(RecordCaptureState.WaitingForGame,
                "游戏进程已断开，等待重新连接……", campaignId: campaignId);
            await DelayAsync(_retryDelay, cancellationToken).ConfigureAwait(false);
        }
        return faulted;
    }

    private enum ConnectionOutcome { Continue, Cancelled, Failed }

    private (ICaptureGameSession? Session, ConnectionOutcome Outcome) Connect(long campaignId, CancellationToken cancellationToken)
    {
        try
        {
            return (_connector.TryConnect(cancellationToken), ConnectionOutcome.Continue);
        }
        catch (OperationCanceledException)
        {
            return (null, ConnectionOutcome.Cancelled);
        }
        catch (RecordCaptureException error) when (error is UnsupportedGameVersionException
            or MultipleGameProcessesException or GameProcessMismatchException)
        {
            SetStatus(RecordCaptureState.Faulted, error.Message, campaignId: campaignId);
            return (null, ConnectionOutcome.Failed);
        }
        catch (GameNotReadyException error)
        {
            SetStatus(RecordCaptureState.WaitingForGame, error.Message, campaignId: campaignId);
        }
        catch (Exception error) when (error is RecordCaptureException or IOException or InvalidOperationException)
        {
            SetStatus(RecordCaptureState.WaitingForGame,
                $"连接游戏失败，稍后重试：{error.Message}", campaignId: campaignId);
        }
        return (null, ConnectionOutcome.Continue);
    }

    private async Task RunSessionAsync(ICaptureGameSession session, RecordDatabase database,
        long campaignId, CancellationToken cancellationToken)
    {
        var layout = session.Layout;
        DecodedSnapshot baseline;
        try
        {
            baseline = MemorySnapshotDecoder.ReadStableSnapshot(session.Memory, session.RootAddress, layout);
        }
        catch (GameProcessExitedException) { return; }
        catch (Exception error) when (error is IOException or InvalidDataException
            or OverflowException or ArgumentOutOfRangeException)
        {
            SetStatus(RecordCaptureState.WaitingForGame,
                $"已连接游戏但读取初始快照失败，等待重试：{error.Message}", campaignId: campaignId,
                processId: session.ProcessId, exePath: session.ExePath);
            return;
        }

        long sessionId;
        try
        {
            sessionId = database.StartSession(campaignId, session.ProcessId, session.ExeSha256);
        }
        catch (Exception error)
        {
            SetStatus(RecordCaptureState.Faulted, $"无法创建战绩记录会话：{error.Message}",
                campaignId: campaignId);
            return;
        }

        var capture = new CaptureSession(this, session, layout, database, campaignId, sessionId, baseline);
        await capture.RunAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try { await Task.Delay(delay, cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    private void SetStatus(RecordCaptureState state, string message, string? exePath = null,
        int? processId = null, long? campaignId = null, long? sessionId = null)
    {
        RecordCaptureStatus status;
        lock (_statusGate)
        {
            if (_stopTimedOut && state != RecordCaptureState.Faulted) return;
            status = StoreStatusLocked(state, message, exePath, processId, campaignId, sessionId);
        }
        Notify(status);
    }

    private RecordCaptureStatus StoreStatusLocked(RecordCaptureState state, string message, string? exePath = null,
        int? processId = null, long? campaignId = null, long? sessionId = null)
    {
        _status = new RecordCaptureStatus(state, message, exePath,
            processId ?? (state == RecordCaptureState.Running ? _status.ProcessId : null),
            campaignId ?? _status.CampaignId, sessionId, DateTimeOffset.Now);
        return _status;
    }

    private void Notify(RecordCaptureStatus status)
    {
        if (!ReferenceEquals(status, Status)) return;
        EventHandler<RecordCaptureStatus>? handler = StatusChanged;
        if (handler is null) return;
        try { handler(this, status); }
        catch (Exception) { /* 订阅方异常不能影响采集循环 */ }
    }

    private static string ShortHash(string hash) =>
        hash.Length <= 12 ? hash : hash[..12] + "…";

    private static string MutexName(string databasePath)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            Path.GetFullPath(databasePath).ToLowerInvariant()));
        return "Local\\LiKanhai.RecordCapture." + Convert.ToHexString(hash)[..16];
    }

    public ValueTask DisposeAsync()
    {
        TaskCompletionSource done;
        lock (_gate)
        {
            if (_disposed) return ValueTask.CompletedTask;
            if (_disposal is { IsFaulted: false }) return new ValueTask(_disposal);
            // Even a failed disposal closes admission. Only stop and disposal can be retried.
            done = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _disposal = done.Task;
        }
        _ = DisposeCoreAsync(done);
        return new ValueTask(done.Task);
    }

    private async Task DisposeCoreAsync(TaskCompletionSource done)
    {
        try
        {
            await StopAsync().ConfigureAwait(false);
            lock (_gate)
            {
                // A timed-out loop may have finished just after the timeout. Retry its cleanup explicitly.
                if (_loop is not null) throw new TimeoutException("战绩采集仍在停止。请稍候再关闭工具。");
            }
            _connector.Dispose();
            lock (_gate) _disposed = true;
            done.SetResult();
        }
        catch (Exception error)
        {
            done.SetException(error);
        }
    }
}
