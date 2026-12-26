using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace NativeUiLayout;

internal sealed class BiliWebLiveProbe(long room, string fixture)
{
    private static readonly TimeSpan ArmDuration = TimeSpan.FromMinutes(2);
    private readonly Application _app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    private readonly WebView2 _view = new();
    private readonly Button _arm = new() { Content = "确认已登录本人账号，并开始监听", IsEnabled = false };
    private readonly Button _back = new() { Content = "回到指定直播间", IsEnabled = false };
    private readonly TextBlock _status = new() { Text = "正在核对指定房间…", TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new() { Interval = ArmDuration };
    private readonly TaskCompletionSource _browserExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly List<(CoreWebView2DevToolsProtocolEventReceiver Receiver,
        EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> Callback)> _receivers = [];
    private string? _ownerUid;
    private string? _socket;
    private DateTimeOffset? _armedAt;
    private bool _authorized;
    private bool _ambiguous;
    private bool _accepted;
    private bool _armUsed;
    private bool _closing;
    private bool _initializing;
    private bool _roomNavigation;
    private bool _browserStarted;
    private bool _ownsProfile;
    private int _exitCode = 3;

    private string RoomUrl => $"https://live.bilibili.com/{room.ToString(CultureInfo.InvariantCulture)}";
    private string Profile => Path.Combine(fixture, "webview");

    internal static int Run(string fixture, string input)
    {
        if (!long.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out long room)
            || room != 1755346569)
        {
            Console.WriteLine("Probe refused: room is outside this pilot.");
            return 2;
        }

        try
        {
            fixture = BiliWebLiveProbeStore.ValidateFixture(fixture);
            using var gate = new Mutex(false, "Local\\KanhaiBiliWebLoginPilot");
            if (!gate.WaitOne(0)) return 2;
            try
            {
                return new BiliWebLiveProbe(room, fixture).Show();
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException
            or AbandonedMutexException)
        {
            Console.WriteLine("Probe refused: fixture path or previous session requires inspection.");
            return 2;
        }
    }

    internal static bool IsRoomPage(string? url, long room)
    {
        if (room <= 0 || !TryHttps(url, "live.bilibili.com", out var page)) return false;
        string target = "/" + room.ToString(CultureInfo.InvariantCulture);
        string beforeQuery = url!.Split('?', '#')[0];
        int start = beforeQuery.IndexOf('/', "https://".Length);
        if (start < 0) return false;
        string originalPath = beforeQuery[start..];
        return page!.AbsolutePath == originalPath && (originalPath == target || originalPath == target + "/");
    }

    internal static bool IsDanmakuSocket(string? url) => BiliWebLiveProbeStore.IsDanmakuSocket(url);

    internal static bool IsFreshOwnerQuery(string? uid, string ownerUid, string text,
        DateTimeOffset? sentAt, DateTimeOffset armedAt, DateTimeOffset now) =>
        IsUid(uid) && uid == ownerUid && BiliWebLiveProbeStore.IsQuery(text) &&
        sentAt is { } stamp && stamp > armedAt && stamp <= now && now - armedAt <= ArmDuration;

    private static bool IsUid(string? uid) =>
        ulong.TryParse(uid, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value) &&
        value > 0 && uid == value.ToString(CultureInfo.InvariantCulture);

    private static bool TryHttps(string? url, string host, out Uri? page) =>
        Uri.TryCreate(url, UriKind.Absolute, out page) && page.Scheme == "https" &&
        page.IdnHost == host && page.IsDefaultPort && page.UserInfo.Length == 0 &&
        url!.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
        !url.Contains('\\') && !url.Split('?', '#')[0].Contains('@');

    private int Show()
    {
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(_back);
        controls.Children.Add(_arm);
        var toolbar = new StackPanel { Margin = new Thickness(10) };
        toolbar.Children.Add(controls);
        toolbar.Children.Add(_status);
        var panel = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        panel.Children.Add(toolbar);
        panel.Children.Add(_view);
        var window = new Window
        {
            Title = "栗子看海工具 · B站网页登录试验",
            Width = 1150,
            Height = 820,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = panel,
        };

        _back.Click += (_, _) => _view.CoreWebView2.Navigate(RoomUrl);
        _arm.Click += (_, _) =>
        {
            if (_armUsed || !IsActiveRoom() || !_authorized || _ambiguous) return;
            _armUsed = true;
            _armedAt = DateTimeOffset.UtcNow;
            _arm.IsEnabled = false;
            _timer.Start();
            _status.Text = "已开始监听。请在下方官方网页手动发一条「我的积分」。";
            Console.WriteLine("Probe armed: user confirmed login in the test room.");
        };
        _timer.Tick += (_, _) => Disarm("当前试验已超时。请先核对网页发送状态。");
        window.Loaded += async (_, _) => await StartAsync();
        window.Closed += async (_, _) => await FinishAsync();
        _app.Run(window);
        return _exitCode;
    }

    private async Task StartAsync()
    {
        _initializing = true;
        try
        {
            if (Path.Exists(Profile) || Path.Exists(Path.Combine(fixture, "store")))
                throw new IOException("Previous probe output requires inspection.");
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
            using var response = await http.GetAsync($"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={room}");
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;
            var data = root.GetProperty("data");
            if (root.GetProperty("code").GetInt32() != 0 || data.GetProperty("room_id").GetInt64() != room
                || !IsUid(data.GetProperty("uid").ToString()))
                throw new InvalidDataException("Room metadata did not match.");
            _ownerUid = data.GetProperty("uid").ToString();
            bool live = data.GetProperty("live_status").GetInt32() == 1;
            if (_closing) return;

            Directory.CreateDirectory(fixture);
            BiliWebLiveProbeStore.ValidateFixture(fixture);
            if (Path.Exists(Profile)) throw new IOException("Probe profile already exists.");
            _ownsProfile = true;
            var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: Profile,
                options: new CoreWebView2EnvironmentOptions { ExclusiveUserDataFolderAccess = true });
            if (!string.Equals(Path.GetFullPath(environment.UserDataFolder), Profile, StringComparison.OrdinalIgnoreCase))
                throw new IOException("WebView2 profile override detected.");
            if (_closing) return;
            environment.BrowserProcessExited += (_, _) => _browserExited.TrySetResult();
            var options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            _browserStarted = true;
            await _view.EnsureCoreWebView2Async(environment, options);
            if (_closing) return;
            var core = _view.CoreWebView2;
            if (!core.Profile.IsInPrivateModeEnabled)
                throw new IOException("WebView2 InPrivate session unavailable.");
            core.IsMuted = true;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (sender, args) =>
            {
                args.Handled = true;
                if (args.IsUserInitiated && TryHttps(args.Uri, "passport.bilibili.com", out _))
                    core.Navigate(args.Uri);
            };
            core.NavigationStarting += (sender, args) =>
            {
                bool targetRoom = IsRoomPage(args.Uri, room);
                if (!targetRoom && !TryHttps(args.Uri, "passport.bilibili.com", out _))
                {
                    args.Cancel = true;
                    return;
                }
                _roomNavigation = targetRoom;
                _socket = null;
                _ambiguous = false;
                _authorized = false;
                Disarm(targetRoom
                    ? "请在官方页面登录，等待房间弹幕通道就绪。"
                    : "请完成官方登录，然后点「回到指定直播间」。");
            };
            core.SourceChanged += (_, _) =>
            {
                if (!IsActiveRoom())
                    Disarm(_status.Text);
            };
            core.ProcessFailed += (_, _) =>
            {
                _authorized = false;
                Disarm("网页运行时异常。请关闭试验窗口。");
            };
            Listen(core, "webSocketCreated", SocketCreated);
            Listen(core, "webSocketFrameReceived", FrameReceived);
            Listen(core, "webSocketClosed", SocketClosed);
            await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            if (_closing) return;
            _back.IsEnabled = true;
            core.Navigate(RoomUrl);
            Console.WriteLine($"Probe room metadata verified; live={live}.");
        }
        catch (Exception error) when (error is HttpRequestException or InvalidOperationException or IOException
            or OperationCanceledException or UnauthorizedAccessException or COMException or JsonException
            or KeyNotFoundException or FormatException or WebView2RuntimeNotFoundException)
        {
            _status.Text = "无法核对试验房间或启动隔离网页。请关闭试验窗口。";
            Console.WriteLine("Probe initialization failed.");
        }
        finally { _initializing = false; }
    }

    private void Listen(CoreWebView2 core, string name,
        EventHandler<CoreWebView2DevToolsProtocolEventReceivedEventArgs> callback)
    {
        var receiver = core.GetDevToolsProtocolEventReceiver("Network." + name);
        receiver.DevToolsProtocolEventReceived += callback;
        _receivers.Add((receiver, callback));
    }

    private bool IsActiveRoom() =>
        !_closing && _roomNavigation && IsRoomPage(_view.CoreWebView2?.Source, room);

    private void SocketCreated(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (!IsActiveRoom() || _accepted) return;
        using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
        var data = json.RootElement;
        if (!IsDanmakuSocket(data.GetProperty("url").GetString()) ||
            data.GetProperty("requestId").GetString() is not { Length: > 0 } id) return;
        if (_socket is not null)
        {
            _ambiguous = true;
            Disarm("同时发现多个弹幕通道。请回到指定直播间后重试。");
            return;
        }
        _socket = id;
    }

    private void SocketClosed(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (_socket is null || _accepted) return;
        using var json = JsonDocument.Parse(args.ParameterObjectAsJson);
        if (json.RootElement.GetProperty("requestId").GetString() != _socket) return;
        _socket = null;
        _authorized = false;
        Disarm("弹幕通道已断开，等待官方网页重新连接。");
    }

    private void FrameReceived(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs args)
    {
        if (!IsActiveRoom() || _socket is null || _ambiguous || _accepted ||
            (_authorized && _armedAt is null)) return;
        string wire = args.ParameterObjectAsJson;
        if (wire.Length > 1024 * 1024) return;
        try
        {
            using var json = JsonDocument.Parse(wire);
            var frame = json.RootElement;
            if (frame.GetProperty("requestId").GetString() != _socket) return;
            var response = frame.GetProperty("response");
            if (response.GetProperty("opcode").GetInt32() != 2) return;
            byte[] bytes = Convert.FromBase64String(response.GetProperty("payloadData").GetString() ?? "");
            var now = DateTimeOffset.UtcNow;
            bool matched = false;
            bool authenticated = BiliWebLiveProbeStore.Decode(bytes, (uid, text, stamp) =>
            {
                if (_armedAt is { } armed && _ownerUid is { } expected && _authorized &&
                    IsFreshOwnerQuery(uid, expected, text, stamp, armed, now)) matched = true;
            });
            if (authenticated && !_authorized)
            {
                _authorized = true;
                _arm.IsEnabled = !_armUsed;
                _status.Text = _armUsed
                    ? "官方弹幕通道已重新连接。本次试验已使用一次监听机会。"
                    : "官方弹幕通道已连接。在本窗口完成网页登录后，请确认账号并开始监听。";
            }
            if (matched && _ownerUid is { } owner) Register(owner);
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidOperationException
            or FormatException or KeyNotFoundException or UnauthorizedAccessException)
        {
            _authorized = false;
            Disarm("弹幕握手、数据格式或临时积分库异常。请关闭试验窗口。");
            Console.WriteLine("Probe observation did not complete.");
        }
    }

    private void Register(string owner)
    {
        _accepted = true;
        Disarm("已确认主播 UID 与本次指令，正在核对临时积分库。");
        var (remembered, accounts, balance) = BiliWebLiveProbeStore.Check(fixture, owner);
        if (!remembered) throw new InvalidOperationException("Probe registration was declined.");
        _exitCode = 0;
        _status.Text = $"验证成功。UID 有效并匹配本人，登记 {accounts} 条，余额 {balance}。请关闭试验窗口。";
        Console.WriteLine($"Probe passed: owner UID present and matched; accounts={accounts}; balance={balance}.");
    }

    private void Disarm(string status)
    {
        _armedAt = null;
        _timer.Stop();
        _arm.IsEnabled = !_armUsed && !_ambiguous && _authorized && IsActiveRoom();
        _status.Text = status;
    }

    private async Task FinishAsync()
    {
        _closing = true;
        Disarm(_status.Text);
        try
        {
            while (_initializing) await Task.Delay(50);
            foreach (var (receiver, callback) in _receivers)
                receiver.DevToolsProtocolEventReceived -= callback;
            _view.Dispose();
            if (_browserStarted)
                await _browserExited.Task.WaitAsync(TimeSpan.FromSeconds(12));
            if (_ownsProfile && Directory.Exists(Profile))
            {
                BiliWebLiveProbeStore.ValidateFixture(fixture);
                RequireUnlinkedTree(new DirectoryInfo(Profile));
                Directory.Delete(Profile, recursive: true);
            }
            Console.WriteLine(_exitCode == 0 ? "Probe temporary data cleaned." : "Probe ended without a verified registration.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or TimeoutException
            or InvalidOperationException or COMException)
        {
            _exitCode = 4;
            Console.WriteLine("Probe temporary data cleanup needs inspection.");
        }
        finally { _app.Shutdown(); }
    }

    private static void RequireUnlinkedTree(DirectoryInfo directory)
    {
        if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Linked probe profile directory.");
        foreach (var item in directory.EnumerateFileSystemInfos())
        {
            if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Linked probe profile entry.");
            if (item is DirectoryInfo child) RequireUnlinkedTree(child);
        }
    }
}
