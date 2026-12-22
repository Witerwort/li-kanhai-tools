using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>原生战绩采集宿主的对外契约。UI 与发布层只依赖本文件，不依赖具体内存/进程实现。</summary>
internal enum RecordCaptureState
{
    Stopped,
    WaitingForGame,
    Running,
    Faulted,
}

internal sealed record RecordCaptureStatus(
    RecordCaptureState State,
    string Message,
    string? GameExePath = null,
    int? ProcessId = null,
    long? CampaignId = null,
    long? SessionId = null,
    DateTimeOffset? UpdatedAt = null);

/// <summary>采集设置，字段与旧版 features/records/config.json 对齐。</summary>
internal sealed record RecordCaptureOptions(
    string DatabasePath,
    string CampaignName,
    bool CaptureHookEnabled,
    string? GameExePath = null,
    int PollIntervalMilliseconds = 50,
    bool FullSnapshots = false);

/// <summary>
/// 采集宿主：负责发现/等待 SAN14PK_SC、校验版本、0.05s 主循环、快照解码、事件归因、
/// 写库、状态心跳与安全停止。实现必须保证：停止后不残留进程/线程/文件句柄；
/// 数据库不可写或版本不支持时进入 Faulted 并给出可读原因，不得静默继续。
/// </summary>
internal interface IRecordCaptureHost : IAsyncDisposable
{
    RecordCaptureStatus Status { get; }

    event EventHandler<RecordCaptureStatus>? StatusChanged;

    /// <summary>异步启动（等待游戏进程在后台进行）；重复调用应幂等。</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>请求停止并等待主循环、探针边界与写库事务安全退出。</summary>
    Task StopAsync(CancellationToken cancellationToken = default);
}

/// <summary>宿主工厂。UI 在每个页面会话创建一次，销毁页面时 Dispose。</summary>
internal interface IRecordCaptureHostFactory
{
    IRecordCaptureHost Create(RecordCaptureOptions options, string installDirectory);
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

/// <summary>采集与手动维护共用同库互斥体。句柄存续期间，其他实例不能开始记录。</summary>
internal static class CaptureDatabaseLock
{
    public static string MutexName(string databasePath)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(
            Path.GetFullPath(databasePath).ToLowerInvariant()));
        return "Local\\LiKanhai.RecordCapture." + Convert.ToHexString(hash)[..16];
    }

    public static Mutex ReserveMaintenance(string databasePath)
    {
        if (LegacyRecorderLock.DescribeActiveLock(databasePath) is string reason)
            throw new InvalidOperationException(reason);
        var mutex = new Mutex(false, MutexName(databasePath), out bool created);
        if (created) return mutex;
        mutex.Dispose();
        throw new InvalidOperationException("本库正在采集或维护，请等待结束。");
    }
}
