using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

// 本文件只包含采集宿主内部类型：可读异常、进程会话抽象与连接器抽象。
// 这些类型不属于 CaptureContracts.cs 的对外契约，UI/发布域不应直接依赖。

/// <summary>采集链路可读错误基类；Retryable 表示宿主可退回等待/重连而无需进入 Faulted。</summary>
internal class RecordCaptureException : Exception
{
    public RecordCaptureException(string message, bool retryable = false, Exception? inner = null)
        : base(message, inner)
    {
        Retryable = retryable;
    }

    public bool Retryable { get; }
}

/// <summary>实际运行 EXE 的布局无法确认；避免用猜测的偏移读取游戏内存。</summary>
internal sealed class UnsupportedGameVersionException(string message, Exception? inner = null)
    : RecordCaptureException(message, retryable: false, inner);

/// <summary>找到多个游戏进程，无法安全选择。</summary>
internal sealed class MultipleGameProcessesException(string message)
    : RecordCaptureException(message, retryable: false);

/// <summary>已找到进程，但 EXE 路径与用户配置不一致。</summary>
internal sealed class GameProcessMismatchException(string message)
    : RecordCaptureException(message, retryable: false);

/// <summary>进程存在但尚未进入可读取的剧本（根指针/数组校验失败）；等待后可重试。</summary>
internal sealed class GameNotReadyException(string message, Exception? inner = null)
    : RecordCaptureException(message, retryable: true, inner);

/// <summary>游戏进程已退出；宿主应关闭会话并回到 WaitingForGame。</summary>
internal sealed class GameProcessExitedException(string message, Exception? inner = null)
    : IOException(message, inner);

/// <summary>ReadProcessMemory 失败但进程仍存活；属于可重试读取错误。</summary>
internal sealed class GameMemoryReadException(string message, Exception? inner = null)
    : IOException(message, inner);

/// <summary>一个已定位（已校验版本/布局/根指针）的游戏内存会话。</summary>
internal interface ICaptureGameSession : IDisposable
{
    int ProcessId { get; }
    string ExePath { get; }
    string ExeSha256 { get; }
    string VersionName { get; }
    bool VersionVerified { get; }
    RecorderMemoryLayout Layout { get; }
    ulong RootAddress { get; }
    IGameMemorySource Memory { get; }
    bool IsAlive { get; }
}

/// <summary>把“发现进程→打开句柄→版本/布局/根指针校验”封装成一个可重试的步骤。</summary>
internal interface ICaptureSessionConnector : IDisposable
{
    /// <summary>返回 null 表示当前没有游戏进程；抛出 RecordCaptureException/IO 异常表示已发现但连接失败。</summary>
    ICaptureGameSession? TryConnect(CancellationToken cancellationToken);
}
