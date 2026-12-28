using System.Text.Json;
using System.Windows;
using LiKanhaiTools.Native.Bili;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace LiKanhaiTools.Native;

/// <summary>A user-controlled room window. The site owns its connection and login UI.</summary>
internal sealed class DouyinLiveWindow : Window, IDisposable
{
    private readonly WebView2 _view = new();
    private readonly long _room;
    private readonly Action<string> _status;
    private readonly Action<BiliDanmakuMessage> _message;
    private readonly Queue<(string Json, DateTimeOffset Arrived)> _pending = [];
    private readonly DouyinChatFeed _feed = new();
    private readonly System.Windows.Threading.DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<CoreWebView2DevToolsProtocolEventReceiver> _receivers = [];
    private string? _socket;
    private bool _ended;
    private bool _closed;
    private bool _disposed;
    private bool _decoding;
    private bool _hasConfirmedChat;
    private bool _navigating;
    private bool _parked;
    private Rect _roomBounds;
    private WindowState _roomState;
    private Window? _roomOwner;
    private int _queuedChars;
    private DouyinPacketCodec? _codec;

    internal bool Ended => _ended;
    internal bool CanToggleRoomVisibility => !_ended && _hasConfirmedChat;
    internal bool IsRoomShown => IsVisible && !_parked;

    public DouyinLiveWindow(long room, Action<string> status, Action<BiliDanmakuMessage> message)
    {
        (_room, _status, _message) = (room, status, message);
        Title = "抖音直播间 · 关闭此窗口将断开弹幕";
        Width = 900;
        Height = 620;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeBrush.ThemeWindow(this);
        Content = _view;
        _poll.Tick += PollChat;
        Closed += (_, _) =>
        {
            _closed = true;
            End();
        };
    }

    public async Task StartAsync()
    {
        Show();
        await InitializeAsync(Path.Combine(AppContext.BaseDirectory, "抖音直播缓存"));
        if (_ended) return;
        _status("请在抖音网页按提示播放或验证。收到首条新弹幕后会自动隐藏网页。");
        _navigating = true;
        _view.CoreWebView2.Navigate($"https://live.douyin.com/{_room}");
    }

    internal void ToggleRoomVisibility()
    {
        if (!CanToggleRoomVisibility) return;
        if (!_parked)
        {
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
                Activate();
            }
            else ParkRoom();
            return;
        }

        SystemParameters.StaticPropertyChanged -= ResizeDesktop;
        Owner = _roomOwner is { IsLoaded: true } owner ? owner : null;
        _roomOwner = null;
        var desktop = VirtualDesktop();
        bool onDesktop = desktop.IntersectsWith(_roomBounds);
        Left = onDesktop ? _roomBounds.Left : SystemParameters.WorkArea.Left;
        Top = onDesktop ? _roomBounds.Top : SystemParameters.WorkArea.Top;
        WindowState = _roomState;
        _parked = false;
        Activate();
    }

    private void ParkRoom()
    {
        if (_parked || !IsVisible) return;
        _roomBounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        _roomState = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        _roomOwner = Owner;
        bool wasActive = IsActive;
        _parked = true;
        // A hidden HWND also hides the WebView's document. Keep it shown outside
        // the virtual desktop and detach it so minimizing the owner cannot hide it.
        Owner = null;
        WindowState = WindowState.Normal;
        MoveBeyondDesktop();
        SystemParameters.StaticPropertyChanged += ResizeDesktop;
        if (wasActive && _roomOwner is { IsVisible: true, WindowState: not WindowState.Minimized } owner)
            owner.Activate();
    }

    private static Rect VirtualDesktop() => new(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
        SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);

    private void MoveBeyondDesktop()
    {
        var desktop = VirtualDesktop();
        Left = desktop.Right + 32;
        Top = desktop.Top;
    }

    private void ResizeDesktop(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(SystemParameters.VirtualScreenLeft)
            or nameof(SystemParameters.VirtualScreenTop) or nameof(SystemParameters.VirtualScreenWidth)
            or nameof(SystemParameters.VirtualScreenHeight))) return;
        _ = Dispatcher.InvokeAsync(() => { if (_parked && !_ended) MoveBeyondDesktop(); });
    }

    internal async Task InitializeAsync(string profile)
    {
        DesktopWebView.ConfigureLoader(Path.Combine(AppContext.BaseDirectory, "map-editor"));
        var environmentOptions = new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = "--disable-background-timer-throttling --disable-backgrounding-occluded-windows --disable-renderer-backgrounding",
        };
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: profile, options: environmentOptions);
        if (_ended) return;
        var options = environment.CreateCoreWebView2ControllerOptions();
        options.IsInPrivateModeEnabled = true;
        await _view.EnsureCoreWebView2Async(environment, options);
        if (_ended) return;
        var core = _view.CoreWebView2;
        core.IsMuted = true;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.NavigationStarting += (_, e) =>
        {
            if (!_navigating && e.Uri == "about:blank") return;
            if (DouyinRoomId.IsPage(e.Uri, _room) && _socket is null) return;
            e.Cancel = true;
            End("网页尝试重新载入或切换房间，请重新连接抖音。");
        };
        core.SourceChanged += (_, _) =>
        {
            if (_navigating && !_ended && !DouyinRoomId.IsPage(core.Source, _room)) End("抖音房间已变更，请重新连接。");
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (_navigating && !e.IsSuccess) End($"抖音直播间加载失败（{e.WebErrorStatus}），请重新连接。");
        };
        core.ProcessFailed += (_, _) => End("抖音直播窗口异常，请重新连接。");
        Listen("webSocketCreated", Created);
        Listen("webSocketFrameReceived", Frame);
        Listen("webSocketClosed", SocketClosed);
        await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");

        void Listen(string name, EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> callback)
        {
            var receiver = core.GetDevToolsProtocolEventReceiver("Network." + name);
            receiver.DevToolsProtocolEventReceived += callback;
            _receivers.Add(receiver);
        }
    }

    private void Created(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (!OnPage()) return;
        using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
        var data = json.RootElement;
        if (!data.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String
            || !DouyinRoomId.TrySocket(url.GetString(), out long room)
            || !data.TryGetProperty("requestId", out var id) || id.ValueKind != JsonValueKind.String
            || string.IsNullOrEmpty(id.GetString())) return;
        if (_socket is not null)
        {
            End("抖音弹幕通道已变更，请重新连接。");
            return;
        }
        _socket = id.GetString();
        _codec = new DouyinPacketCodec(room, DateTimeOffset.UtcNow);
        _poll.Start();
        _status("已打开抖音弹幕通道，等待当前房间的新文字弹幕…");
    }

    // Read only rendered chat rows. No page-to-host messaging, scripts or account data are accepted.
    private const string ReadChatScript = """
        (() => {
          const list = document.querySelector('.webcast-chatroom___list');
          if (!list) return null;
          const rows = [];
          for (const item of [...list.querySelectorAll('[data-index]')].slice(-192)) {
            const raw = item.dataset.index;
            if (!/^\d{1,10}$/.test(raw)) continue;
            const text = item.querySelector('.webcast-chatroom___item-wrapper span.webcast-chatroom___content-with-emoji-text');
            if (!text || !text.getClientRects().length) continue;
            const body = text.parentElement;
            const author = body.previousElementSibling;
            if (body.tagName !== 'SPAN' || author?.tagName !== 'SPAN') continue;
            const label = author.innerText.trim();
            if (!/[:：]$/.test(label)) continue;
            const name = label.slice(0, -1).trim(), content = body.innerText.trim();
            if (name.length && name.length <= 128 && content.length && content.length <= 1024)
              rows.push([Number(raw), name, content]);
          }
          return rows.sort((a, b) => a[0] - b[0]);
        })()
        """;

    private async void PollChat(object? sender, EventArgs args)
    {
        _poll.Stop();
        try
        {
            if (!OnPage()) return;
            var sampledAt = DateTimeOffset.Now;
            string json = await _view.CoreWebView2.ExecuteScriptAsync(ReadChatScript);
            if (!OnPage()) return;
            foreach (var message in _feed.Page(json, sampledAt)) Deliver(message);
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException
            or OperationCanceledException)
        {
            if (!_ended) _status("抖音网页暂时无法读取，仍在等待直播推送。");
        }
        finally { if (!_ended) _poll.Start(); }
    }

    private void SocketClosed(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_ended || _socket is null) return;
        using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
        if (json.RootElement.TryGetProperty("requestId", out var id) && id.ValueKind == JsonValueKind.String
            && _socket == id.GetString())
            End("抖音弹幕连接中断，请重新连接。");
    }

    private bool OnPage() => !_ended && DouyinRoomId.IsPage(_view.CoreWebView2.Source, _room);

    private async void Frame(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_codec is not { } codec || !OnPage()) return;
        string json = args.ParameterObjectAsJson;
        if (json.Length > 2 * DouyinPacketCodec.MaxFrame) return;
        if (_pending.Count >= 128 || _queuedChars + json.Length > 4 * DouyinPacketCodec.MaxFrame)
        {
            End("抖音弹幕积压过多，已停止接收，请重新连接。");
            return;
        }
        _pending.Enqueue((json, DateTimeOffset.Now));
        _queuedChars += json.Length;
        if (_decoding) return;
        _decoding = true;
        try
        {
            while (OnPage() && _pending.TryDequeue(out var next))
            {
                _queuedChars -= next.Json.Length;
                string? socket = _socket;
                var messages = await Task.Run(() => Decode(next.Json, socket, codec, next.Arrived));
                if (!OnPage() || messages.Count == 0) continue;
                foreach (var message in messages)
                {
                    if (MergeForDelivery(_feed, message, out var merged)) Deliver(merged);
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidDataException or IOException)
        {
            End("抖音弹幕格式异常，请重新连接或检查网页版本。");
        }
        finally { _decoding = false; }
    }

    internal void Deliver(BiliDanmakuMessage message)
    {
        if (_ended) return;
        if (message.UnconfirmedHistory && !_hasConfirmedChat)
            _status("网页首批消息可能是历史记录，仅可查询。请重新发送加兵、加钱或加粮指令。");
        _message(message);
        if (_ended || _hasConfirmedChat || !IsConfirmedChat(message)) return;

        _hasConfirmedChat = true;
        ParkRoom();
        _status("已连接直播间（抖音），网页已隐藏，正在接收新弹幕。");
    }

    private static bool IsConfirmedChat(BiliDanmakuMessage message)
    {
        if (message.UnconfirmedHistory || message.HistoryAlreadyDisplayed || message.LateIdentity
            || message.GiftId is not null || string.IsNullOrWhiteSpace(message.Text)) return false;
        if (!message.IdentityOnly)
        {
            return message.FromPage || message.SentAt is not null
                || !string.IsNullOrEmpty(message.MessageId)
                && new Viewer("douyin", message.UserId ?? "", message.UserName).Identified;
        }

        // These room-validated pushes are displayed for exact balance queries even without a timestamp.
        return !message.FromPage && message.SentAt is null && !string.IsNullOrEmpty(message.MessageId)
            && PointService.IsQuery(message.Text)
            && new Viewer("douyin", message.UserId ?? "", message.UserName).Identified;
    }

    internal static bool MergeForDelivery(DouyinChatFeed feed, BiliDanmakuMessage message,
        out BiliDanmakuMessage merged)
    {
        // Keep ordinary DOM commands eligible for their existing page delivery.
        if (!message.IdentityOnly || PointService.IsQuery(message.Text)) return feed.Push(message, out merged);
        merged = message;
        return true;
    }

    private static IReadOnlyList<BiliDanmakuMessage> Decode(string json, string? socket, DouyinPacketCodec codec,
        DateTimeOffset receivedAt)
    {
        using var document = JsonDocument.Parse(json);
        var data = document.RootElement;
        if (socket is null || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("requestId", out var id) || id.ValueKind != JsonValueKind.String
            || socket != id.GetString() || !data.TryGetProperty("response", out var response)
            || response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("opcode", out var opcode)
            || opcode.ValueKind != JsonValueKind.Number || opcode.GetDouble() != 2
            || !response.TryGetProperty("payloadData", out var payload) || payload.ValueKind != JsonValueKind.String
            || !payload.TryGetBytesFromBase64(out var bytes)) return [];
        return codec.ParseAt(bytes, receivedAt);
    }

    private void End(string? error = null)
    {
        if (_ended) return;
        _ended = true;
        _poll.Stop();
        SystemParameters.StaticPropertyChanged -= ResizeDesktop;
        if (error is not null) _status("连接失败：" + error);
        _status("已断开");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _ended = true;
        SystemParameters.StaticPropertyChanged -= ResizeDesktop;
        _poll.Stop();
        _poll.Tick -= PollChat;
        _pending.Clear();
        _view.Dispose();
        _receivers.Clear();
        if (!_closed) Close();
        _disposed = true;
    }
}
