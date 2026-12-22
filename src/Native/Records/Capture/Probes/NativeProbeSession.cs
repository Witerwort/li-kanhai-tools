using System.Diagnostics;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

internal sealed record ProbeSessionOptions(
    int GamePid,
    string GameExePath,
    ulong ModuleBase,
    ulong UnitArrayFirst,
    long SessionId,
    string DatabasePath,
    string HostExecutablePath, bool VerifiedSimplified = false);

/// <summary>
/// One native probe session. Two child processes are instances of the same
/// packaged host EXE: the debugger worker and an independent cleanup guard.
/// No old Python runtime or CaptureHook.exe is required.
/// </summary>
internal sealed class NativeProbeSession : IAsyncDisposable
{
    private readonly ProbeSessionOptions _options;
    private readonly ProbePlan _plan;
    private readonly ProbeEventReader _reader;
    private Process? _worker;
    private Process? _guard;
    private bool _ready;
    private bool _stopped;

    private NativeProbeSession(ProbeSessionOptions options, ProbePlan plan)
    {
        _options = options;
        _plan = plan;
        string db = Path.GetFullPath(options.DatabasePath);
        string directory = Path.GetDirectoryName(db)!;
        string stem = Path.GetFileNameWithoutExtension(db);
        string token = Guid.NewGuid().ToString("N")[..8];
        JsonlPath = Path.Combine(directory,
            $"{stem}.session-{options.SessionId}.{Environment.ProcessId}-{token}.capture-hooks.jsonl");
        StopPath = Path.ChangeExtension(JsonlPath, ".stop");
        StartSignalPath = Path.ChangeExtension(JsonlPath, ".go");
        WorkerLogPath = Path.ChangeExtension(JsonlPath, ".helper.log");
        GuardLogPath = Path.ChangeExtension(JsonlPath, ".guard.log");
        _reader = new ProbeEventReader(JsonlPath, options.GamePid, options.UnitArrayFirst);
    }

    internal string JsonlPath { get; }
    internal string StopPath { get; }
    internal string StartSignalPath { get; }
    internal string WorkerLogPath { get; }
    internal string GuardLogPath { get; }
    internal IReadOnlyList<string> ParseErrors => _reader.Errors;
    internal bool Ready => _ready;
    internal bool DefeatEnabled => _plan.Defeat is not null;

    internal static async Task<NativeProbeSession> StartAsync(ProbeSessionOptions options,
        CancellationToken cancellationToken = default)
    {
        if (options.GamePid <= 0 || options.SessionId <= 0 || options.UnitArrayFirst < 0x10000 ||
            string.IsNullOrWhiteSpace(options.HostExecutablePath) || !File.Exists(options.HostExecutablePath))
            throw new ArgumentException("探针会话缺少有效游戏进程、部队数组或主程序路径。");
        if (!Directory.Exists(Path.GetDirectoryName(Path.GetFullPath(options.DatabasePath))))
            throw new DirectoryNotFoundException("探针战绩数据库所在目录不存在。");
        ProbePlan plan = ProbePlanner.Create(options.GameExePath, options.ModuleBase);
        if (!options.VerifiedSimplified) plan = plan with { Defeat = null };
        ProbePreflight.CheckAndRepair(options.GamePid, options.GameExePath, options.ModuleBase, plan);
        var session = new NativeProbeSession(options, plan);
        try
        {
            await session.StartCoreAsync(cancellationToken);
            return session;
        }
        catch (Exception startError)
        {
            try { await session.StopAsync(); }
            catch (Exception cleanupError) { throw new AggregateException("探针启动失败且协作清理未完成。", startError, cleanupError); }
            throw;
        }
    }

    private async Task StartCoreAsync(CancellationToken cancellationToken)
    {
        var worker = StartChild(ProbeCommandLine.WorkerSwitch, [
            WorkerLogPath,
            StartSignalPath,
            StopPath,
            _options.GamePid.ToString(),
            Hex(_plan.Capture.Address),
            JsonlPath,
            "86400",
            StopPath,
            Hex(_plan.DuelStart.Address),
            Hex(_plan.DuelResult.Address),
            .. _plan.Defeat is { } point ? new[] { Hex(point.Address), Hex(_options.UnitArrayFirst) } : Array.Empty<string>(),
        ]);
        _worker = worker;
        _guard = StartChild(ProbeCommandLine.GuardSwitch, [
            GuardLogPath,
            _options.GamePid.ToString(),
            worker.Id.ToString(),
            Environment.ProcessId.ToString(),
            StopPath,
            _options.GameExePath,
            Hex(_options.ModuleBase),
            BreakpointArg(_plan.Capture),
            BreakpointArg(_plan.DuelStart),
            BreakpointArg(_plan.DuelResult),
            .. _plan.Defeat is { } guardPoint ? new[] { BreakpointArg(guardPoint) } : Array.Empty<string>(),
        ]);
        // Both acknowledgements are mandatory. A worker READY without a live
        // guard never returns a usable session to the capture host.
        await WaitForReadyAsync(_guard, GuardLogPath, "GUARD READY", TimeSpan.FromSeconds(5), cancellationToken);
        if (_guard.HasExited || worker.HasExited)
            throw new IOException("探针或守护在调试附加前提前退出。");
        File.WriteAllText(StartSignalPath, "start\n");
        await WaitForReadyAsync(worker, WorkerLogPath, "READY capture=1 duel=1", TimeSpan.FromSeconds(8), cancellationToken);
        if (_guard.HasExited || worker.HasExited)
            throw new IOException("探针或守护在握手后提前退出。");
        _ready = true;
    }

    internal IReadOnlyList<ProbeEvent> ReadPending()
    {
        if (!_ready || _stopped) return [];
        if (_guard?.HasExited != false)
        {
            RequestStop("guard-exited");
            throw new IOException("探针守护已退出，已请求工作进程安全解除调试附加。");
        }
        if (_worker?.HasExited != false)
            throw new IOException($"探针工作进程意外退出（代码 {_worker?.ExitCode}）；等待守护检查断点。");
        return _reader.ReadPending();
    }

    internal async Task StopAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken; // Safe detach has its own mandatory timeout.
        if (_stopped) return;
        _ready = false;
        if (_worker is { HasExited: false })
        {
            RequestStop("stop");
            await WaitForExitAsync(_worker, TimeSpan.FromSeconds(15), "探针工作进程");
        }
        if (_guard is not null)
        {
            await WaitForExitAsync(_guard, TimeSpan.FromSeconds(5), "探针守护");
            if (_guard.ExitCode != 0 || !ReadLogTail(GuardLogPath).Contains("GUARD COMPLETE", StringComparison.Ordinal))
                throw new IOException($"探针守护未确认断点恢复；日志：{GuardLogPath}\n{ReadLogTail(GuardLogPath)}");
        }
        _stopped = true;
        _worker?.Dispose();
        _guard?.Dispose();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private Process StartChild(string mode, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(_options.HostExecutablePath)
        {
            WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(_options.HostExecutablePath))!,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        info.ArgumentList.Add(mode);
        foreach (string argument in arguments) info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new IOException($"无法启动原生探针子进程 {mode}。");
    }

    private static async Task WaitForReadyAsync(Process process, string logPath, string marker,
        TimeSpan timeout, CancellationToken cancellationToken)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string log = ReadLogTail(logPath);
            if (log.Contains(marker, StringComparison.Ordinal) && !process.HasExited) return;
            if (process.HasExited)
                throw new IOException($"探针子进程提前退出（代码 {process.ExitCode}）：{log}");
            await Task.Delay(100, cancellationToken);
        }
        throw new TimeoutException($"探针子进程握手超时，未收到 {marker}；日志：{logPath}\n{ReadLogTail(logPath)}");
    }

    private static async Task WaitForExitAsync(Process process, TimeSpan timeout, string name)
    {
        if (process.HasExited) return;
        using var deadline = new CancellationTokenSource(timeout);
        try { await process.WaitForExitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"{name}在 {timeout.TotalSeconds:0} 秒内未安全退出；拒绝强制结束调试进程。");
        }
    }

    private void RequestStop(string reason)
    {
        try { File.WriteAllText(StopPath, reason + "\n"); }
        catch (IOException) { /* Exit check below still reports failure. */ }
    }

    private static string ReadLogTail(string path)
    {
        if (!File.Exists(path)) return "";
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            stream.Position = Math.Max(0, stream.Length - 12000);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    private static string Hex(ulong value) => $"0x{value:X}";
    private static string BreakpointArg(ProbeBreakpoint point) => $"{point.Address:X}:{point.Original:X2}";
}
