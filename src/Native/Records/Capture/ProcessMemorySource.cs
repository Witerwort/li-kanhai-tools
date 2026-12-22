using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using LiKanhaiTools.Native.Records.Engine;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using Microsoft.Win32.SafeHandles;

namespace LiKanhaiTools.Native.Records.Capture;

internal sealed record GameProcessCandidate(int ProcessId, string ProcessName, string? ExePath);

/// <summary>
/// 只读进程发现。名称变体按旧版 monitor.py 的规则：以 SAN14PK_SC 开头的进程名（忽略大小写），
/// 排除 editor（剧本编辑器）与当前进程自身。配置的 EXE 路径仅用于优先选择进程。
/// </summary>
internal static class GameProcessDiscovery
{
    public const string GameProcessPrefix = "SAN14PK_SC";
    private static readonly string[] ExcludedNameFragments = ["editor", "编辑器"];

    public static IReadOnlyList<GameProcessCandidate> FindCandidates(string? preferredExePath = null)
    {
        string? preferredName = null;
        if (!string.IsNullOrWhiteSpace(preferredExePath))
        {
            preferredName = Path.GetFileNameWithoutExtension(preferredExePath);
            if (string.IsNullOrWhiteSpace(preferredName)) preferredName = null;
        }

        var found = new List<GameProcessCandidate>();
        int self = Environment.ProcessId;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (process.Id == self || process.Id <= 4) continue;
                string name;
                try { name = process.ProcessName; }
                catch (Exception) { continue; }
                if (!MatchesName(name, preferredName)) continue;
                if (IsExcluded(name)) continue;
                string? exePath = null;
                try { exePath = process.MainModule?.FileName; }
                catch (Exception) { /* 权限不足时按名称匹配，连接后再校验路径 */ }
                found.Add(new GameProcessCandidate(process.Id, name, exePath));
            }
        }
        found.Sort(static (a, b) => a.ProcessId.CompareTo(b.ProcessId));
        return found;
    }

    /// <summary>返回唯一候选；0 个返回 null；多个抛可读异常（与旧版“请用 --pid 指定”一致）。</summary>
    public static GameProcessCandidate? SelectSingle(IReadOnlyList<GameProcessCandidate> candidates,
        string? preferredExePath)
    {
        if (candidates.Count == 0) return null;
        if (!string.IsNullOrWhiteSpace(preferredExePath))
        {
            string expected = SafeFullPath(preferredExePath);
            var exact = candidates
                .Where(c => c.ExePath is not null && string.Equals(SafeFullPath(c.ExePath), expected,
                    StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exact.Count == 1) return exact[0];
            if (exact.Count > 1)
                throw new MultipleGameProcessesException(
                    $"找到多个使用指定 EXE 的游戏进程：{Describe(exact)}；请关闭多余实例后重试。");
            // 启动器可能替换或改名 EXE；唯一候选仍由后续二进制与运行时布局探测确认。
            if (candidates.Count == 1) return candidates[0];
            throw new MultipleGameProcessesException(
                $"找到多个 SAN14PK_SC 游戏进程，且没有与配置 EXE 完全匹配的实例：{Describe(candidates)}；" +
                "请关闭多余实例或指定正确的游戏主程序。");
        }
        if (candidates.Count == 1) return candidates[0];
        throw new MultipleGameProcessesException(
            $"找到多个 SAN14PK_SC 游戏进程：{Describe(candidates)}；请只保留一个游戏实例后重试。");
    }

    public static string Describe(IEnumerable<GameProcessCandidate> candidates) =>
        string.Join("；", candidates.Select(c => $"PID {c.ProcessId} {c.ProcessName}" +
            (string.IsNullOrWhiteSpace(c.ExePath) ? "" : $"（{c.ExePath}）")));

    private static bool MatchesName(string processName, string? preferredName) =>
        processName.StartsWith(GameProcessPrefix, StringComparison.OrdinalIgnoreCase) ||
        (preferredName is not null &&
         processName.StartsWith(preferredName, StringComparison.OrdinalIgnoreCase));

    private static bool IsExcluded(string processName) =>
        ExcludedNameFragments.Any(fragment =>
            processName.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception) { return path; }
    }
}

/// <summary>
/// 只读游戏内存源：OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION)，
/// ReadProcessMemory 读取；句柄由 SafeProcessHandle 持有，Dispose 关闭。
/// 错误映射：进程退出→GameProcessExitedException（宿主回到等待）；其余读取错误→可重试 IOException。
/// </summary>
internal sealed class ProcessMemorySource : IGameMemorySource, IDisposable
{
    private const uint ProcessVmRead = 0x0010;
    private const uint ProcessQueryInformation = 0x0400;
    private const uint StillActive = 259;
    private const int ErrorPartialCopy = 299;
    private const int ErrorAccessDenied = 5;

    private readonly SafeProcessHandle _handle;
    private bool _disposed;

    public ProcessMemorySource(int processId)
    {
        ProcessId = processId;
        Process process;
        try { process = Process.GetProcessById(processId); }
        catch (ArgumentException error)
        {
            throw new GameProcessExitedException($"游戏进程 PID {processId} 不存在，可能已退出。", error);
        }
        using (process)
        {
            try
            {
                var module = process.MainModule
                    ?? throw new InvalidOperationException("无法读取游戏主模块信息。");
                ExePath = module.FileName;
                ModuleBase = unchecked((ulong)module.BaseAddress.ToInt64());
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                throw new GameMemoryReadException(
                    $"无法读取 PID {processId} 的主模块（{error.Message}）；请确认该进程是游戏主程序并以相同权限运行本工具。",
                    error);
            }
        }

        IntPtr raw = OpenProcess(ProcessVmRead | ProcessQueryInformation, false, processId);
        if (raw == IntPtr.Zero)
        {
            int code = Marshal.GetLastWin32Error();
            throw new GameMemoryReadException(
                $"无法打开游戏进程 PID {processId}（Win32 {code}：{new Win32Exception(code).Message}）；" +
                "只读采集需要读取权限，请确认游戏未被更高权限进程保护。",
                new Win32Exception(code));
        }
        _handle = new SafeProcessHandle(raw, ownsHandle: true);
    }

    public int ProcessId { get; }
    public string ExePath { get; }
    public ulong ModuleBase { get; }

    public bool IsAlive
    {
        get
        {
            if (_disposed) return false;
            if (!GetExitCodeProcess(Handle, out uint code)) return false;
            return code == StillActive;
        }
    }

    public byte[] Read(ulong address, int length)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), "读取长度必须大于 0");
        if (address > ulong.MaxValue - (ulong)length)
            throw new GameMemoryReadException($"非法读取地址 0x{address:X}+0x{length:X}");
        var buffer = new byte[length];
        bool ok = ReadProcessMemory(Handle, unchecked((IntPtr)(long)address), buffer,
            (IntPtr)length, out IntPtr read);
        if (ok && (long)read == length) return buffer;
        int code = Marshal.GetLastWin32Error();
        if (!IsAlive)
            throw new GameProcessExitedException($"游戏进程 PID {ProcessId} 已退出。");
        if (!ok || (long)read != length)
        {
            string hint = code switch
            {
                ErrorAccessDenied => "拒绝访问；请以与游戏相同的权限运行本工具。",
                ErrorPartialCopy => "只能读取部分内存；游戏可能正在读档或切换场景，稍后重试。",
                _ => new Win32Exception(code).Message,
            };
            throw new GameMemoryReadException(
                $"读取游戏内存失败 0x{address:X}+0x{length:X}（Win32 {code}：{hint}）");
        }
        return buffer;
    }

    public static string ComputeSha256(string exePath)
    {
        using var stream = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handle.Dispose();
    }

    private IntPtr Handle
    {
        get
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ProcessMemorySource));
            return _handle.DangerousGetHandle();
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr baseAddress,
        [Out] byte[] buffer, IntPtr size, out IntPtr bytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process, out uint exitCode);
}

/// <summary>真实进程连接器：发现进程 → 只读句柄 → 实际 EXE 特征探测 → 根指针定位。</summary>
internal sealed class ProcessCaptureSessionConnector : ICaptureSessionConnector
{
    private readonly RecordCaptureOptions _options;
    private ProcessCaptureGameSession? _session;
    private bool _disposed;

    public ProcessCaptureSessionConnector(RecordCaptureOptions options)
    {
        _options = options;
    }

    public ICaptureGameSession? TryConnect(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var candidates = GameProcessDiscovery.FindCandidates(_options.GameExePath);
        var selected = GameProcessDiscovery.SelectSingle(candidates, _options.GameExePath);
        if (selected is null)
        {
            ResetSession();
            return null;
        }
        if (_session is { } existing && existing.ProcessId == selected.ProcessId && existing.IsAlive)
            return existing;
        ResetSession();

        var memory = new ProcessMemorySource(selected.ProcessId);
        try
        {
            // Use the running process's actual image. A launcher may have copied or patched the
            // configured EXE; an old configured path must not block a uniquely identified game.
            var probe = GameVersionProbe.InspectFile(memory.ExePath);
            var location = GameSessionLocator.Locate(memory, memory.ModuleBase, probe);
            var session = new ProcessCaptureGameSession(memory, location, probe, _options.FullSnapshots);
            _session = session;
            return session;
        }
        catch
        {
            memory.Dispose();
            throw;
        }
    }

    private void ResetSession()
    {
        _session?.Dispose();
        _session = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ResetSession();
    }
}

internal sealed class ProcessCaptureGameSession : ICaptureGameSession, ICaptureDerivationEvidence
{
    private readonly ProcessMemorySource _source;
    private readonly GameSessionLocation _location;
    private readonly GameBinaryProbeResult _probe;
    private readonly LiveCaptureEvidence _evidence;
    private readonly object _frameLock = new();
    private CaptureEvidenceFrame? _latestFrame;
    private long _latestFrameAt;

    public ProcessCaptureGameSession(ProcessMemorySource source,
        GameSessionLocation location, GameBinaryProbeResult probe, bool fullSnapshots = false)
    {
        _source = source;
        _location = location;
        _probe = probe;
        _evidence = new LiveCaptureEvidence(source, location.RootAddress, source.ModuleBase,
            source.ExePath, location.Layout, probe.UnitVtableRva, probe.Profile.RuntimeVerified, fullSnapshots);
        // Prime the damage-ring counter before the first game event; old entries are baseline.
        _latestFrame = _evidence.ReadFrame(DateTimeOffset.UtcNow);
        _latestFrameAt = Environment.TickCount64;
    }

    public int ProcessId => _source.ProcessId;
    public string ExePath => _source.ExePath;
    public string ExeSha256 => _probe.Sha256;
    public string VersionName => _probe.Profile.Name;
    public bool VersionVerified => _probe.Profile.RuntimeVerified;
    public RecorderMemoryLayout Layout => _location.Layout;
    public ulong RootAddress => _location.RootAddress;
    internal ulong ModuleBase => _source.ModuleBase;
    public IGameMemorySource Memory => _source;
    public bool IsAlive => _source.IsAlive;

    public CaptureEvidenceFrame ReadFrame(DateTimeOffset observedAt)
    {
        lock (_frameLock)
        {
            _latestFrame = _evidence.ReadFrame(observedAt);
            _latestFrameAt = Environment.TickCount64;
            return _latestFrame;
        }
    }

    private CaptureEvidenceFrame CurrentFrame()
    {
        lock (_frameLock)
            return _latestFrame is not null && Environment.TickCount64 - _latestFrameAt < 200
                ? _latestFrame : ReadFrame(DateTimeOffset.UtcNow);
    }

    public IReadOnlyDictionary<int, string> CityNames => CurrentFrame().CityNames;
    public IReadOnlyList<UnitObservationRecord> UnitObservations => CurrentFrame().UnitObservations;
    public IReadOnlyList<SiegeDamageRecord> DamageObservations => CurrentFrame().DamageObservations;
    public IReadOnlyList<ForceRosterRecord> ForceRoster => CurrentFrame().ForceRoster;
    public IReadOnlyList<GateHitRecord> GateHits => CurrentFrame().GateHits;

    public void Dispose() => _source.Dispose();
}
