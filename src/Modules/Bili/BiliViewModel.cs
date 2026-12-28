using System.Collections.ObjectModel;

namespace LiKanhaiTools;

internal sealed record DisplayMessage(string Time, string User, string Text);

internal sealed class BiliViewModel : ObservableState
{
    private readonly List<DisplayMessage> _all = [];
    private string _filter = "";
    private int _received;
    public ObservableCollection<DisplayMessage> Visible { get; } = [];
    public IReadOnlyList<DisplayMessage> All => _all;
    public string Summary => _received == 0 ? "已接收 0 条" : $"已接收 {_received} 条（保留最近 {_all.Count} 条）";

    public static void OpenOverlay(Action show, Action start, Action release)
    {
        try
        {
            show();
            start();
        }
        catch (Exception error)
        {
            try { release(); }
            catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
            throw;
        }
    }

    public bool CanExport => _all.Count != 0;

    // 选择保存位置期间仍可能收到消息，确认后才读取全部保留行。
    public int ExportCsv(string path, Action<string, IEnumerable<(string Time, string User, string Text)>> write)
    {
        write(path, _all.Select(row => (row.Time, row.User, row.Text)));
        return _all.Count;
    }

    public bool Add(DisplayMessage row)
    {
        _all.Add(row);
        _received++;
        if (_all.Count > 5000)
        {
            var oldest = _all[0];
            _all.RemoveAt(0);
            if (Visible.Count > 0 && ReferenceEquals(Visible[0], oldest)) Visible.RemoveAt(0);
        }
        Notify(nameof(Summary));
        if (!Matches(row)) return false;
        Visible.Add(row);
        return true;
    }

    private bool Matches(DisplayMessage row) => MessageRules.Matches(row.User, row.Text, _filter);

    public void Filter(string text)
    {
        _filter = text.Trim();
        Visible.Clear();
        foreach (var row in _all.Where(Matches)) Visible.Add(row);
    }

    public void Clear()
    {
        _all.Clear();
        Visible.Clear();
        _received = 0;
        Notify(nameof(Summary));
    }
}

internal static class BiliInput
{
    public delegate bool TryRoom(string? input, out long id);

    public static bool CurrentResources(bool douyin, DateTimeOffset contextSince, DateTimeOffset received,
        bool fromPage, bool unconfirmedHistory) =>
        !unconfirmedHistory && (douyin ? received >= contextSince : !fromPage);

    public static bool CurrentWebResources(bool identified, DateTimeOffset contextSince, DateTimeOffset? sentAt) =>
        identified && sentAt >= contextSince;

    public static long Room(string input, TryRoom parse, bool douyin = false) => parse(input, out long id) && id > 0
        ? id : throw new ArgumentException(douyin ? "请输入抖音直播间号或 live.douyin.com 数字房间链接。"
            : "请输入直播间号或 live.bilibili.com 链接。");

    public static int Number(string text, string label, int low, int high)
    {
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out int value) || value < low || value > high)
            throw new ArgumentException($"{label}应为 {low}–{high} 的整数。");
        return value;
    }

    public static string Font(string text) => string.IsNullOrWhiteSpace(text)
        ? throw new ArgumentException("请选择或输入字体名称。") : text.Trim();

    public static string Color(string text, string label)
    {
        string value = text.Trim();
        if (value.Length != 7 || value[0] != '#' || value.Skip(1).Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException($"{label}应为 #RRGGBB 格式。");
        return value;
    }

    public static int Seconds(string? text) => text switch { "15秒" => 15, "45秒" => 45, "1分钟" => 60, _ => 30 };

    public static int Amount(string text, string label) => Number(text, label, 1, 100000);
    public static int Minutes(string text) => Number(text, "城市资源冷却", 0, 1440);
    public static int CooldownSeconds(string text) => Number(text, "城市资源冷却（秒）", 0, 86400);
    public static int Width(string text) => Number(text, "字幕宽度", 520, 3840);
    public static int Height(string text) => Number(text, "字幕高度", 220, 2160);
    public static int HeaderSize(string text) => Number(text, "提示字号", 8, 48);
    public static int ResultSize(string text) => Number(text, "结果字号", 8, 64);
    public static int Rows(string text) => Number(text, "显示行数", 1, 10);
    public static int TopGap(string text) => Number(text, "提示与结果间距", 0, 160);
    public static int LineGap(string text) => Number(text, "结果行距", 0, 60);
    public static int Capacity(int rows, int columns) => (int)Math.Clamp((long)rows * columns, 1, 20);
    public static bool CanRememberSize(double width, double height) =>
        double.IsFinite(width) && double.IsFinite(height) && width >= 520 && height >= 220;

    public static string ResolveDatabase(string directory, string path) =>
        path.Length == 0 ? "" : Path.GetFullPath(Path.IsPathRooted(path)
            ? path : Path.Combine(directory, "features", "bili", path));

    public static T Commit<T>(T candidate, Action<T> write)
    {
        write(candidate);
        return candidate;
    }
}

internal sealed class BiliPublicationException(Exception error)
    : InvalidOperationException("指令已执行，后续处理失败：" + error.Message, error);

// 连接变更、队列准入和回调发布均在所属的 UI 调度上下文执行。
internal sealed class BiliSession
{
    private bool _active;
    private bool _retryStop;
    private Task? _disconnect;
    private Task? _close;
    public long Version { get; private set; }
    public bool Closed => _close is not null;
    public bool CanConnect => !Closed && !_active && !_retryStop && _disconnect is null;
    public bool CanDisconnect => !Closed && _disconnect is null && (_active || _retryStop);
    public bool Current(long version) => !Closed && _active && version == Version;
    public long TargetVersion { get; private set; }
    public void ChangeTarget() => ++TargetVersion;
    public void RequireCleanup() => _retryStop = true;
    public CommandQueue Game { get; } = new();
    public CommandQueue Records { get; } = new(maxWaiting: 64);
    public ConnectionState Connection { get; } = new();

    public Task<bool> ConnectAsync(long room, Func<long, long, Task> start) =>
        room > 0 ? ConnectAsync(version => start(room, version)) : Task.FromResult(false);

    public async Task<bool> ConnectAsync(Func<long, Task> start)
    {
        if (!CanConnect) return false;
        long version = ++Version;
        _active = true;
        Connection.Begin();
        try
        {
            await start(version);
            return Current(version);
        }
        catch (Exception) when (!Current(version)) { return false; }
        catch
        {
            End(version);
            throw;
        }
    }

    public bool End(long version)
    {
        if (!Current(version)) return false;
        ++Version;
        _active = false;
        return true;
    }

    public bool ShouldStopForStatus(long version, string status) => status == "已断开" && Current(version);

    public Task CleanupFailureAsync(bool hasClient, Func<Task> stop)
    {
        if (!hasClient) return Task.CompletedTask;
        RequireCleanup();
        return stop();
    }

    public bool ShowDisconnect(long source, bool disposed, bool preserveStatus) =>
        !disposed && !preserveStatus && Version == source + 1;

    public Task DisconnectAsync(Func<Task> stop)
    {
        if (_disconnect is not null) return _disconnect;
        if (!CanDisconnect) return Task.CompletedTask;
        if (!End(Version)) ++Version;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _disconnect = completion.Task;
        _ = DisconnectCoreAsync(stop, completion);
        return completion.Task;
    }

    private async Task DisconnectCoreAsync(Func<Task> stop, TaskCompletionSource completion)
    {
        try { await stop(); }
        catch (Exception error)
        {
            _retryStop = true;
            _disconnect = null;
            completion.TrySetException(error);
            return;
        }
        _retryStop = false;
        _disconnect = null;
        completion.TrySetResult();
    }

    public Task<CommandQueue.Outcome> RunAsync<T>(bool record, Func<bool> current, Func<Task<T>> execute,
        Action<T> committed, Action<T> publish)
    {
        long source = Version, target = TargetVersion;
        bool Valid() => !Closed && Version == source && (record || target == TargetVersion) && current();
        return (record ? Records : Game).RunAsync(Valid, async () =>
        {
            T result = await execute();
            try
            {
                // 执行完成后的冷却和界面展示失败不得重放已提交命令。
                committed(result);
                if (Valid()) publish(result);
            }
            catch (Exception error)
            {
                throw new BiliPublicationException(error);
            }
        });
    }

    public Task CloseAsync(Func<Task> stop)
    {
        if (_close is { IsFaulted: false, IsCanceled: false }) return _close;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _close = completion.Task;
        ++Version;
        bool active = _active || _retryStop;
        _active = false;
        _ = CloseCoreAsync(active, stop, completion);
        return _close;
    }

    private async Task CloseCoreAsync(bool active, Func<Task> stop, TaskCompletionSource completion)
    {
        try
        {
            var drain = Task.WhenAll(Records.StopAsync(), Game.StopAsync());
            try
            {
                if (_disconnect is not null) await _disconnect;
                else if (active) await stop();
            }
            finally { await drain; }
            completion.TrySetResult();
        }
        catch (Exception error) { _retryStop = true; completion.TrySetException(error); }
    }
}
