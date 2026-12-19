namespace LiKanhaiTools;

internal sealed class ConnectionState
{
    private DateTimeOffset? _lastHeartbeat;
    private bool _warned;
    private bool _logged;
    public string? LastError { get; set; }
    public const string Connected = "已连接，正在接收弹幕";

    public void Begin()
    {
        _lastHeartbeat = null;
        LastError = null;
        _warned = _logged = false;
    }

    public string Status(string status, DateTimeOffset now)
    {
        if (status.StartsWith("已连接直播间", StringComparison.Ordinal))
        {
            LastError = null;
            _lastHeartbeat = now;
            _warned = false;
            return Connected;
        }
        if (status == "已断开")
        {
            string message = LastError is { } error ? "连接失败：" + error : status;
            Begin();
            return message;
        }
        const string failure = "连接失败：";
        if (status.StartsWith(failure, StringComparison.Ordinal))
            LastError ??= status[failure.Length..];
        return status;
    }

    public bool Heartbeat(DateTimeOffset now)
    {
        _lastHeartbeat = now;
        _warned = false;
        bool first = !_logged;
        _logged = true;
        return first;
    }

    public bool Warn(bool running, DateTimeOffset now)
    {
        if (!running || _warned || _lastHeartbeat is not { } last || now - last <= TimeSpan.FromSeconds(70))
            return false;
        _warned = true;
        return true;
    }
}
