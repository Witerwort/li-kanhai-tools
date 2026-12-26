using System.ComponentModel;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools.Native.Bili;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Button = System.Windows.Controls.Button;

namespace LiKanhaiTools.Native;

internal sealed class BiliWebLiveWindow : Window, IDisposable
{
    private const int MaxEventChars = 1024 * 1024;
    private readonly long _requestedRoom;
    private readonly string _profile;
    private readonly Action<string> _status;
    private readonly Action<BiliDanmakuMessage> _message;
    private readonly CancellationTokenSource _stop = new();
    private readonly WebView2 _view = new();
    private readonly Button _refresh = new() { Content = "返回指定直播间", Visibility = Visibility.Collapsed };
    private readonly TextBlock _hint = new() { Text = "正在核对 B 站直播间…", TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<(CoreWebView2DevToolsProtocolEventReceiver Receiver,
        EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> Callback)> _receivers = [];
    private CoreWebView2? _core;
    private BiliWebSession? _session;
    private long _room;
    private ulong? _navigationId;
    private ulong? _loginReloadNavigationId;
    private bool _expectLoginReload;
    private bool _documentCommitted;
    private long _loginCheckGeneration;
    private bool _checkingLogin;
    private DateTimeOffset _nextLoginCheck;
    private DateTimeOffset? _unconfirmedSince;
    private DateTimeOffset? _waitingSince;
    private bool _hasStartedReceiving;
    private bool _autoRepairUsed;
    private bool _retryShowsWindow;
    private bool _disposed;
    private bool _closing;

    internal bool IsReceiving => _session?.IsReceiving == true;
    internal bool CanRetry { get; private set; }
    private string RoomUri => "https://live.bilibili.com/" + _room.ToString(CultureInfo.InvariantCulture);

    public BiliWebLiveWindow(long room, string installDirectory, Action<string> status, Action<BiliDanmakuMessage> message)
    {
        (_requestedRoom, _status, _message) = (room, status, message);
        _profile = Path.GetFullPath(Path.Combine(installDirectory, "features", "bili", "WebView2"));
        Title = "B站官方扫码登录";
        Width = 1050;
        Height = 750;
        MinWidth = 560;
        MinHeight = 430;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeBrush.ThemeWindow(this);
        ThemeBrush.ApplyStyle(_refresh, "KanhaiSecondaryButton");
        ThemeBrush.Bind(_hint, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");

        var buttons = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(_refresh);
        var toolbar = new StackPanel { Margin = new Thickness(12) };
        toolbar.Children.Add(_hint);
        toolbar.Children.Add(buttons);
        var panel = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        panel.Children.Add(toolbar);
        panel.Children.Add(_view);
        Content = panel;

        _refresh.Click += (_, _) => Retry();
        _timer.Tick += CheckConnection;
    }

    public async Task StartAsync()
    {
        Show();
        try
        {
            _room = await BiliWebSession.ResolveRoomAsync(_requestedRoom, _stop.Token);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or OperationCanceledException)
        {
            if (_disposed) return;
            throw new BiliWebStartException("无法核对 B 站直播间。请检查网络和房间号后重试。", error);
        }
        if (_disposed) return;
        _session = new BiliWebSession(_room);
        Report("正在打开 B 站官方直播间，请在网页内扫码登录。");
        try
        {
            CheckProfilePath();
            DesktopWebView.ConfigureLoader(Path.Combine(AppContext.BaseDirectory, "map-editor"));
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: _profile,
                options: new CoreWebView2EnvironmentOptions { ExclusiveUserDataFolderAccess = true });
            if (_disposed) return;
            if (!string.Equals(Path.GetFullPath(environment.UserDataFolder), _profile, StringComparison.OrdinalIgnoreCase))
                throw new IOException("WebView2 returned a different profile folder.");
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await _view.EnsureCoreWebView2Async(environment, options);
            if (_disposed) return;
            var core = _view.CoreWebView2;
            if (!core.Profile.IsInPrivateModeEnabled)
                throw new IOException("WebView2 InPrivate was not enabled.");
            Attach(core);
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            if (_disposed) return;
            _timer.Start();
            NavigateToRoom();
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or
            COMException or WebView2RuntimeNotFoundException or OperationCanceledException)
        {
            if (_disposed) return;
            throw new BiliWebStartException("无法启动隔离网页。请检查 WebView2 运行时和工具目录权限，再重新连接。", error);
        }
    }

    private void CheckProfilePath()
    {
        for (DirectoryInfo? directory = new(_profile); directory is not null; directory = directory.Parent)
        {
            if (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("WebView2 profile path contains a link.");
        }
    }

    private void Attach(CoreWebView2 core)
    {
        _core = core;
        core.IsMuted = true;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.DownloadStarting += DownloadStarting;
        core.PermissionRequested += PermissionRequested;
        core.NewWindowRequested += NewWindowRequested;
        core.NavigationStarting += NavigationStarting;
        core.FrameNavigationStarting += FrameNavigationStarting;
        core.ContentLoading += ContentLoading;
        core.SourceChanged += SourceChanged;
        core.NavigationCompleted += NavigationCompleted;
        core.ProcessFailed += ProcessFailed;
        Listen(core, "webSocketCreated", SocketCreated);
        Listen(core, "webSocketFrameReceived", FrameReceived);
        Listen(core, "webSocketClosed", SocketClosed);
    }

    private void Listen(CoreWebView2 core, string name,
        EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> callback)
    {
        var receiver = core.GetDevToolsProtocolEventReceiver("Network." + name);
        receiver.DevToolsProtocolEventReceived += callback;
        _receivers.Add((receiver, callback));
    }

    internal void Retry()
    {
        if (_disposed || _core is null || !CanRetry) return;
        if (_retryShowsWindow)
        {
            if (!IsVisible) Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        }
        _autoRepairUsed = false;
        NavigateToRoom();
    }

    private void NavigateToRoom(bool afterLogin = false)
    {
        if (_disposed || _core is null) return;
        InvalidateRoom();
        _navigationId = null;
        _expectLoginReload = afterLogin;
        Report(afterLogin ? "连接中断：正在连接已登录的 B 站直播间…" : "连接中断：正在打开 B 站官方直播间…");
        _waitingSince = DateTimeOffset.UtcNow;
        NavigateBrowser(RoomUri);
    }

    private void NavigateBrowser(string uri)
    {
        try { _core?.Navigate(uri); }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            ReportBrowserFailure();
        }
    }

    private void InvalidateRoom()
    {
        _documentCommitted = false;
        _session!.Navigate(null);
        InvalidateLoginCheck();
        _waitingSince = null;
    }

    private void InvalidateLoginCheck()
    {
        _loginCheckGeneration++;
        _nextLoginCheck = DateTimeOffset.MinValue;
        _unconfirmedSince = null;
    }

    private static void DownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs args) => args.Cancel = true;

    private static void PermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs args) =>
        args.State = CoreWebView2PermissionState.Deny;

    private void NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        if (!_disposed && args.IsUserInitiated && BiliWebSession.IsLoginPage(args.Uri)) NavigateBrowser(args.Uri);
    }

    private void NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        bool roomPage = BiliWebSession.IsRoomPage(args.Uri, _room);
        if (_disposed || !roomPage && !BiliWebSession.IsLoginPage(args.Uri))
        {
            args.Cancel = true;
            return;
        }
        // WebView2 counts navigation started by the host API as user initiated.
        bool afterLogin = roomPage && (_loginReloadNavigationId == args.NavigationId ||
            _expectLoginReload && !args.IsRedirected && args.IsUserInitiated && args.Uri == RoomUri);
        _expectLoginReload = false;
        InvalidateRoom();
        _navigationId = args.NavigationId;
        _loginReloadNavigationId = afterLogin ? args.NavigationId : null;
        if (roomPage)
        {
            _waitingSince = DateTimeOffset.UtcNow;
            Report(afterLogin ? "连接中断：正在重新建立已登录的 B 站弹幕连接。"
                : "连接中断：正在载入指定直播间。");
        }
        else
        {
            Report("连接中断：请完成 B 站网页上的登录。", canRetry: true, showWindowOnRetry: true);
        }
    }

    private void FrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (args.Uri != "about:blank" && !BiliWebSession.IsRoomPage(args.Uri, _room) &&
            !BiliWebSession.IsLoginPage(args.Uri)) args.Cancel = true;
    }

    private void ContentLoading(object? sender, CoreWebView2ContentLoadingEventArgs args)
    {
        if (_disposed || args.NavigationId != _navigationId || args.IsErrorPage || _core is not { } core) return;
        string source = core.Source;
        if (!BiliWebSession.IsRoomPage(source, _room) && !BiliWebSession.IsLoginPage(source)) return;
        _session!.Navigate(source, afterLoginReload: _loginReloadNavigationId == args.NavigationId);
        _documentCommitted = true;
    }

    private void SourceChanged(object? sender, CoreWebView2SourceChangedEventArgs args)
    {
        if (_disposed || _core is null || args.IsNewDocument || BiliWebSession.IsRoomPage(_core.Source, _room) ||
            BiliWebSession.IsLoginPage(_core.Source)) return;
        _navigationId = null;
        InvalidateRoom();
        Report("连接中断：页面已离开指定直播间。", canRetry: true, showWindowOnRetry: IsVisible);
    }

    private void NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (_disposed || args.NavigationId != _navigationId || args.IsSuccess) return;
        _navigationId = null;
        InvalidateRoom();
        Report("连接失败：B 站网页未能载入，请检查网络后重试。", canRetry: true);
    }

    private void ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs args)
    {
        if (args.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited or
            CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            ReportBrowserFailure();
    }

    private void ReportBrowserFailure()
    {
        if (_disposed) return;
        _expectLoginReload = false;
        _navigationId = null;
        InvalidateRoom();
        _timer.Stop();
        Report("连接失败：B 站网页运行异常，请断开后重新连接。");
    }

    private void SocketCreated(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_disposed || _core is null || !string.IsNullOrEmpty(args.SessionId) ||
            !BiliWebSession.IsRoomPage(_core.Source, _room) || args.ParameterObjectAsJson.Length > MaxEventChars) return;
        try
        {
            using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
            var data = json.RootElement;
            _session!.SocketCreated(_core.Source, ReadString(data, "requestId"), ReadString(data, "url"), Initiator(data));
            if (_session.NeedsReload) ReportReloadRequired();
        }
        catch (JsonException) { }
    }

    private void SocketClosed(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_disposed || _core is null || !string.IsNullOrEmpty(args.SessionId) ||
            !BiliWebSession.IsRoomPage(_core.Source, _room) || args.ParameterObjectAsJson.Length > MaxEventChars) return;
        try
        {
            using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
            string? socket = ReadString(json.RootElement, "requestId");
            if (!_session!.MatchesSocket(_core.Source, socket)) return;
            _session.SocketClosed(socket);
            InvalidateLoginCheck();
            _waitingSince = DateTimeOffset.UtcNow;
            Report("连接中断：弹幕通道已关闭，等待 B 站网页自动重连。");
        }
        catch (JsonException) { }
    }

    private void FrameReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_disposed || _core is null || !string.IsNullOrEmpty(args.SessionId) ||
            !BiliWebSession.IsRoomPage(_core.Source, _room)) return;
        string wire = args.ParameterObjectAsJson;
        if (wire.Length > MaxEventChars) return;
        try
        {
            using var json = JsonDocument.Parse(wire);
            var data = json.RootElement;
            string? socket = ReadString(data, "requestId");
            string source = _core.Source;
            if (!_session!.MatchesSocket(source, socket) || !data.TryGetProperty("response", out var response) ||
                response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("opcode", out var opcode) ||
                opcode.ValueKind != JsonValueKind.Number || !opcode.TryGetInt32(out int operation) || operation != 2)
                return;
            if (ReadString(response, "payloadData") is not { } payload) return;
            bool wasReceiving = _session.IsReceiving;
            var messages = _session.Receive(source, socket, Convert.FromBase64String(payload), DateTimeOffset.UtcNow);
            if (_session.NeedsReload) ReportReloadRequired();
            else if (!wasReceiving && _session.IsReceiving) ReportReceiving();
            foreach (var message in messages)
            {
                if (_disposed || !_session.IsReceiving || !_session.MatchesSocket(_core?.Source, socket)) break;
                _message(message);
            }
        }
        catch (JsonException) { }
        catch (FormatException)
        {
            _session!.RequireReload();
            ReportReloadRequired();
        }
    }

    private static string? ReadString(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static string? Initiator(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("initiator", out var request) ||
            request.ValueKind != JsonValueKind.Object) return null;
        if (ReadString(request, "url") is { Length: > 0 } url) return url;
        if (!request.TryGetProperty("stack", out var stack) || stack.ValueKind != JsonValueKind.Object ||
            !stack.TryGetProperty("callFrames", out var frames) || frames.ValueKind != JsonValueKind.Array) return null;
        foreach (var frame in frames.EnumerateArray())
            if (ReadString(frame, "url") is { Length: > 0 } script) return script;
        return null;
    }

    private async void CheckConnection(object? sender, EventArgs args)
    {
        if (_disposed) return;
        var now = DateTimeOffset.UtcNow;
        if (_session!.CheckTimeout(now)) ReportReloadRequired();
        else if (_waitingSince is { } started && now - started > TimeSpan.FromSeconds(20))
        {
            _waitingSince = null;
            Report("连接中断：尚未完成房间弹幕握手，可重试扫码连接。", canRetry: true);
        }
        if (_checkingLogin || now < _nextLoginCheck || !_documentCommitted || _core is not { } core) return;
        _checkingLogin = true;
        try
        {
            string source = core.Source;
            bool isPassport = BiliWebSession.IsLoginPage(source);
            if (!isPassport && !BiliWebSession.IsRoomPage(source, _room)) return;
            long generation = _loginCheckGeneration;
            bool? isLoggedIn = await CheckLoginAsync(core, isPassport);
            if (_disposed || generation != _loginCheckGeneration || source != core.Source) return;
            ApplyLoginCheck(source, isLoggedIn, DateTimeOffset.UtcNow);
        }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            ReportBrowserFailure();
        }
        finally { _checkingLogin = false; }
    }

    private async Task<bool?> CheckLoginAsync(CoreWebView2 core, bool isPassport)
    {
        string origin = isPassport ? "https://passport.bilibili.com" : "https://live.bilibili.com";
        string path = "/" + _room.ToString(CultureInfo.InvariantCulture);
        string pathCheck = isPassport ? "" :
            $"if (location.pathname !== '{path}' && location.pathname !== '{path}/') return null;";
        var parameters = JsonSerializer.Serialize(new
        {
            expression = $$"""
                (async () => {
                    try {
                        if (window !== window.top || location.origin !== '{{origin}}') return null;
                        {{pathCheck}}
                        const response = await fetch('https://api.bilibili.com/x/web-interface/nav', {
                            credentials: 'include', cache: 'no-store', redirect: 'error',
                            signal: AbortSignal.timeout(5000)
                        });
                        if (!response.ok) return null;
                        const status = await response.json();
                        if (status?.code === 0 && status.data?.isLogin === true) return true;
                        if (status?.code === -101 && status.data?.isLogin === false) return false;
                        return null;
                    } catch { return null; }
                })()
                """,
            awaitPromise = true,
            returnByValue = true,
            silent = true,
            allowUnsafeEvalBlockedByCSP = false,
        });
        try
        {
            var result = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", parameters)
                .WaitAsync(TimeSpan.FromSeconds(8), _stop.Token);
            return ReadLoginCheck(result);
        }
        catch (Exception error) when (error is InvalidOperationException or COMException or
            TimeoutException or OperationCanceledException)
        {
            return null;
        }
    }

    internal static bool? ReadLoginCheck(string json)
    {
        if (json.Length > 1024) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.TryGetProperty("exceptionDetails", out _) ||
                !root.TryGetProperty("result", out var result) || ReadString(result, "type") != "boolean" ||
                !result.TryGetProperty("value", out var value) ||
                value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            return value.GetBoolean();
        }
        catch (JsonException) { return null; }
    }

    private void ApplyLoginCheck(string source, bool? isLoggedIn, DateTimeOffset now)
    {
        bool wasReceiving = IsReceiving;
        _nextLoginCheck = now + (wasReceiving ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(3));
        if (_session!.ApplyLoginCheck(source, isLoggedIn, now))
        {
            NavigateToRoom(afterLogin: true);
            return;
        }
        if (isLoggedIn == false)
        {
            _waitingSince = _unconfirmedSince = null;
            if (_hasStartedReceiving)
                Report("连接中断：B 站登录已退出，请重新扫码。", canRetry: true, showWindowOnRetry: true);
            else if (BiliWebSession.IsLoginPage(source))
                Report("请在 B 站官方网页扫码登录，确认后会自动返回直播间。", canRetry: true, showWindowOnRetry: true);
            else
                Report("请在 B 站官方网页扫码登录，确认后会自动接收弹幕。");
        }
        else if (isLoggedIn is null)
        {
            if (wasReceiving) return;
            _unconfirmedSince ??= now;
            if (now - _unconfirmedSince.Value > TimeSpan.FromSeconds(12))
                Report("连接中断：暂时无法确认 B 站登录状态，正在重试。", canRetry: true,
                    showWindowOnRetry: _retryShowsWindow || BiliWebSession.IsLoginPage(source));
        }
        else
        {
            _unconfirmedSince = null;
            if (_session.NeedsReload) ReportReloadRequired();
            if (!wasReceiving && IsReceiving) ReportReceiving();
            else if (!IsReceiving && CanRetry && !_retryShowsWindow && _hasStartedReceiving && !_autoRepairUsed)
            {
                _autoRepairUsed = true;
                NavigateToRoom(afterLogin: true);
            }
            else if (!IsReceiving && !CanRetry)
                Report("连接中断：已确认 B 站登录，等待弹幕握手。");
        }
    }

    private void ReportReceiving()
    {
        _waitingSince = _unconfirmedSince = null;
        _hasStartedReceiving = true;
        _autoRepairUsed = false;
        if (IsVisible) Hide();
        Report("已连接直播间，正在接收新弹幕。");
    }

    private void ReportReloadRequired()
    {
        const string text = "连接中断：无法确认当前弹幕通道，可重试扫码连接。";
        if (_hint.Text != text) InvalidateLoginCheck();
        _waitingSince = null;
        Report(text, canRetry: true);
    }

    private void Report(string text, bool canRetry = false, bool showWindowOnRetry = false)
    {
        if (_hint.Text == text && CanRetry == canRetry && _retryShowsWindow == showWindowOnRetry) return;
        CanRetry = canRetry;
        _retryShowsWindow = showWindowOnRetry;
        _refresh.Visibility = canRetry ? Visibility.Visible : Visibility.Collapsed;
        _hint.Text = text;
        _status(text);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
        if (e.Cancel) _closing = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        bool notify = !_disposed;
        Dispose();
        if (notify) _status("已断开");
        base.OnClosed(e);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _session?.Dispose();
        _waitingSince = null;
        _stop.Cancel();
        _stop.Dispose();
        _timer.Stop();
        _timer.Tick -= CheckConnection;
        foreach (var (receiver, callback) in _receivers) receiver.DevToolsProtocolEventReceived -= callback;
        _receivers.Clear();
        if (_core is { } core)
        {
            core.DownloadStarting -= DownloadStarting;
            core.PermissionRequested -= PermissionRequested;
            core.NewWindowRequested -= NewWindowRequested;
            core.NavigationStarting -= NavigationStarting;
            core.FrameNavigationStarting -= FrameNavigationStarting;
            core.ContentLoading -= ContentLoading;
            core.SourceChanged -= SourceChanged;
            core.NavigationCompleted -= NavigationCompleted;
            core.ProcessFailed -= ProcessFailed;
            _core = null;
        }
        _view.Dispose();
        if (!_closing) Close();
    }
}

internal sealed class BiliWebStartException(string message, Exception inner) : Exception(message, inner);
