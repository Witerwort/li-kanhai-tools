using System;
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
    int PollIntervalMilliseconds = 50);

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
