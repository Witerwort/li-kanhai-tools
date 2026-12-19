using System.Text.Json;

namespace LiKanhaiTools;

internal sealed class MapViewModel(IMapSession session)
{
    private readonly LatestRequest _requests = new();
    private MapChannel? _channel;
    public bool Running => session.Running;
    public bool IsBusy { get; private set; }
    public bool IsSaving => _channel?.Saving == true;
    public bool CanReload => !IsBusy && !IsSaving && !_stopping;
    private bool _stopping;

    private Action? _release;
    private bool _ownsSession;
    private long _generation;

    public static bool RequiresConfirmation(string? counts)
    {
        if (counts is null) return true;
        try
        {
            using var document = JsonDocument.Parse(counts);
            var values = document.RootElement;
            return values.ValueKind != JsonValueKind.Array || values.GetArrayLength() != 3 ||
                !values.EnumerateArray().All(IsZero);
        }
        catch (Exception error) when (error is JsonException or ArgumentException) { return true; }
    }

    // 直接检查合法 JSON 数字的尾数，避免极小的非零值转成浮点数后下溢为零。
    private static bool IsZero(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.GetRawText()
            .TakeWhile(c => c is not ('e' or 'E')).All(c => c is '-' or '0' or '.');

    public void BlockNewSaves(bool block)
    {
        if (_channel is not null) _channel.BlockNewSaves = block;
    }

    public Task OpenAsync(string root, Action<string> report, Action<Action> dispatch,
        Func<Uri, string, MapChannel, Task> show) =>
        ReloadAsync(root, () => Task.FromResult("unknown"), () => false, report, dispatch, show, () => { });

    public async Task ReloadAsync(string root, Func<Task<string>> pending, Func<bool> confirm,
        Action<string> report, Action<Action> dispatch, Func<Uri, string, MapChannel, Task> show, Action release)
    {
        if (!CanReload) return;
        if (string.IsNullOrWhiteSpace(root)) throw new InvalidOperationException("地图目录不能为空。");
        IsBusy = true;
        try
        {
            // 原会话的退出回调在探测和确认期间仍然有效。
            if (_channel is not null)
            {
                long previous = _generation;
                string state;
                try { state = await pending(); }
                catch (Exception) when (!_requests.Current(previous)) { return; }
                if (!CanReplace(previous)) return;
                if (state is not ("0" or "false") && !confirm()) return;
                if (!CanReplace(previous)) return;
            }
            await StartSessionAsync(root, report, dispatch, show, release);
        }
        finally { IsBusy = false; }
    }

    private bool CanReplace(long previous) => _requests.Current(previous) && !IsSaving;

    private async Task StartSessionAsync(string root, Action<string> report, Action<Action> dispatch,
        Func<Uri, string, MapChannel, Task> show, Action release)
    {
        Stop();
        long request = _generation = _requests.Begin();
        _ownsSession = true;
        _release = release;
        try
        {
            using var access = GameAccess.For(GameCapability.Map, () => new SessionKey(0, _generation.ToString(), root),
                () => _requests.Current(request) && _ownsSession ? null : "地图会话已失效。");
            var (folder, url) = await access.Submit(access.Begin(GameCapability.Map), () =>
                session.StartAsync(root, message => { if (_requests.Current(request)) report(message); },
                    dispatch, () => Exited(request, report)));
            if (!_requests.Current(request)) return;
            var channel = new MapChannel(url);
            if (!channel.Accepts(url.AbsoluteUri)) throw new IOException("地图服务地址无效。");
            _channel = channel;
            await show(url, folder, channel);
            if (_requests.Current(request) && !session.Running)
                throw new IOException("地图服务在视图初始化时退出。");
        }
        catch (Exception) when (!_requests.Current(request)) { return; }
        catch (Exception startError)
        {
            try { Stop(); }
            catch (Exception cleanupError) { throw Combine(startError, cleanupError); }
            throw;
        }
        finally
        {
            // Only a late launch after a completed stop needs another cleanup attempt.
            if (!_requests.Current(request) && !_ownsSession && session.Running)
            {
                _ownsSession = true;
                StopSession();
            }
        }
    }

    private void Exited(long request, Action<string> report)
    {
        if (!_requests.Current(request)) return;
        bool saving = IsSaving;
        try { Stop(); }
        catch (Exception ex)
        {
            report("地图服务退出后清理失败：" + ex.Message);
            return;
        }
        report(saving ? "保存进程异常退出。请检查地图导出目录中的临时生成结果。"
                      : "三维编辑器进程已退出。可重新打开地图。");
    }

    public void Invalidate() => Stop();

    public void Stop()
    {
        if (_stopping) return;
        _stopping = true;
        try { StopCore(); }
        finally { _stopping = false; }
    }

    private void StopCore()
    {
        _requests.Invalidate();
        _channel?.Stop();
        _channel = null;
        try
        {
            _release?.Invoke();
            _release = null;
        }
        catch (Exception releaseError)
        {
            try { StopSession(); }
            catch (Exception stopError) { throw Combine(releaseError, stopError); }
            throw;
        }
        StopSession();
    }

    private void StopSession()
    {
        if (!_ownsSession) return;
        session.Stop();
        _ownsSession = false;
    }

    public static void ReleaseView<T>(ref T? view, Action detach) where T : class, IDisposable
    {
        try { detach(); }
        catch (Exception detachError)
        {
            try { DisposeView(ref view); }
            catch (Exception disposeError) { throw Combine(detachError, disposeError); }
            throw;
        }
        DisposeView(ref view);
    }

    private static void DisposeView<T>(ref T? view) where T : class, IDisposable
    {
        view?.Dispose();
        view = null;
    }

    private static AggregateException Combine(Exception first, Exception second)
    {
        static IEnumerable<Exception> Causes(Exception error) =>
            error is AggregateException aggregate ? aggregate.InnerExceptions : [error];
        return new AggregateException(Causes(first).Concat(Causes(second)));
    }
}
