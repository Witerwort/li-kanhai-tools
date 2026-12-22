using System.Collections.ObjectModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools.Native.Bili;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Overlay;
using LiKanhaiTools.Native.Records;
using Button = System.Windows.Controls.Button;
using Brushes = System.Windows.Media.Brushes;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using ComboBox = System.Windows.Controls.ComboBox;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace LiKanhaiTools.Native;

/// <summary>Native live reception, game commands and subtitle preview.</summary>
internal sealed partial class NativeBiliPreview : UserControl
{


    private static readonly (string Key, string Label)[] FeatureLabels =
    [
        ("officer", "武将查询"), ("record", "战绩查询"),
        ("troops", "弹幕加兵"), ("gold", "弹幕加钱"), ("food", "弹幕加粮"),
    ];

    private BiliDanmakuClient? _client;
    private DouyinLiveWindow? _douyin;
    private readonly ComboBox _platform = new() { MinWidth = 90, MinHeight = 34 };
    private readonly CheckBox _allowDouyinResources = new()
    {
        Content = "本次允许抖音资源指令", IsEnabled = false, Visibility = Visibility.Collapsed,
        ToolTip = "默认只查询。勾选后还需开启相应的加兵、加钱或加粮功能，断开时自动取消。",
    };
    private DateTimeOffset? _resourcesAllowedSince;
    private bool IsDouyin => _platform.SelectedIndex == 1;
    private Action? _detach;
    private readonly BiliSession _session = new();
    private readonly Func<long, Action<string>, Action<string, string>, Task>? _start;
    private readonly Func<Task>? _stop;
    private readonly Action? _save;
    private Task? _closing;
    private readonly BiliDecisions _decisions;
    private readonly Func<string, Task<string>>? _query;
    private readonly Func<int, string, Task<(string Text, bool Written)>>? _execute;
    private readonly Action? _saveCooldown;
    private readonly Func<Task<string>>? _check;
    private readonly BiliTargets _targets = new();
    private NativeOverlayWindow? _overlay;
    private readonly string _installDirectory;
    private readonly CityCooldown _cooldown = new();
    private readonly IBiliCommands<RecordCommand, DanmakuAction, LegacySettingsReader.BiliSettings, CommandExecution> _commands;
    private readonly BiliViewModel _feed = new();

    private readonly OverlayResultQueue _overlayResults;
    private readonly TextBox _room = new() { MinWidth = 180, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox _filter = new() { MinWidth = 180, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { Text = "未连接", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _gameStatus = new()
    {
        Text = "游戏连接：未选择进程（点“刷新进程”后选择 SAN14PK 进程）", Foreground = Brushes.DimGray,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
    };
    private readonly TextBlock _count = new() { Text = "已接收 0 条" };
    private readonly Button _connect = new() { Content = "连接直播间", MinWidth = 105 };
    private readonly Button _disconnect = new() { Content = "断开", MinWidth = 70, IsEnabled = false };
    private readonly Button _overlayButton = new() { Content = "打开悬浮字幕" };
    private readonly Button _settingsButton = new() { Content = "弹幕与字幕设置", Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _overlayMode = new() { MinWidth = 145, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _games = new() { MinWidth = 210, Margin = new Thickness(8, 0, 0, 0) };
    private TextBox _testCommand = null!;
    private readonly TextBlock _queryResult = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SaddleBrown };
    private readonly Dictionary<string, CheckBox> _featureBoxes = new(StringComparer.Ordinal);
    private readonly DataGrid _table = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false,
        HeadersVisibility = DataGridHeadersVisibility.Column, ItemsSource = null,
    };
    private readonly TextBox _log = new()
    {
        IsReadOnly = true, AcceptsReturn = true, Height = 96, FontSize = 11,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        TextWrapping = TextWrapping.NoWrap,
        Background = new SolidColorBrush(Color.FromRgb(255, 253, 248)),
        Foreground = new SolidColorBrush(Color.FromRgb(64, 55, 47)),
    };
    private readonly List<string> _logLines = [];
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private LegacySettingsReader.BiliSettings _settings;
    private bool _disposed;
    private bool _updatingFeatures;
    private bool _updatingMode;
    private ConnectionState _connection => _session.Connection;

    private string? _startupNote;

    public Action? ShowCommandHelp { get; set; }
    public Action? RefreshPage { get; set; }

    public NativeBiliPreview(string installDirectory) : this(installDirectory, DesktopServices.CreateBili) { }

    internal NativeBiliPreview(string installDirectory, Func<string, CityCooldown, Action<string>,
        IBiliCommands<RecordCommand, DanmakuAction, LegacySettingsReader.BiliSettings, CommandExecution>> createCommands)
        : this(installDirectory, createCommands, null, null, null) { }

    internal NativeBiliPreview(string installDirectory, Func<long, Action<string>, Action<string, string>, Task> start,
        Func<Task> stop, Action save) : this(installDirectory, DesktopServices.CreateBili, start, stop, save) { }

    internal NativeBiliPreview(string directory, Func<string, Task<string>> query,
        Func<int, string, Task<(string Text, bool Written)>> execute, Action save,
        Action saveCooldown, Func<Task<string>> check)
        : this(directory, (_, _, _) => Task.CompletedTask, () => Task.CompletedTask, save)
    {
        (_query, _execute, _saveCooldown, _check) = (query, execute, saveCooldown, check);
    }

    private NativeBiliPreview(string installDirectory, Func<string, CityCooldown, Action<string>,
        IBiliCommands<RecordCommand, DanmakuAction, LegacySettingsReader.BiliSettings, CommandExecution>> createCommands,
        Func<long, Action<string>, Action<string, string>, Task>? start, Func<Task>? stop, Action? save)
    {
        _installDirectory = installDirectory;
        _decisions = new BiliDecisions(_session);
        (_start, _stop, _save) = (start, stop, save);
        try
        {
            _settings = LegacySettingsReader.ReadBili(installDirectory);
        }
        catch (Exception error) when (error is System.Text.Json.JsonException or IOException
            or UnauthorizedAccessException)
        {
            // The Python assistant logged the failure and continued with defaults;
            // a corrupt personal file must not make the native page unopenable.
            _settings = LegacySettingsReader.DefaultBili();
            _startupNote = "旧 settings.json 无法读取，已按默认值继续（原文件未修改）：" + error.Message;
        }
        BiliLog.Initialize(installDirectory);
        _overlayResults = new OverlayResultQueue(BiliInput.Capacity(_settings.Overlay.Rows, _settings.Overlay.Columns));
        _cooldown.Restore(_settings.CityCooldowns, Now());
        _commands = createCommands(installDirectory, _cooldown,
            detail => Ui(() => AppendLog("战绩查询诊断", detail, "【提示】")));
        BuildUi();
        _tick.Tick += OnTick;
        _tick.Start();
        if (_start is null) RefreshGames();
        AppendLog("启动", $"原生弹幕页；安装目录={installDirectory}；日志={BiliLog.Path ?? "不可写"}");
        if (_startupNote is not null) AppendLog("个人设置", _startupNote, "【错误】");
        if (_start is null) _ = Dispatcher.BeginInvoke(new Action(() => _ = RunSelfChecksAsync()), DispatcherPriority.Background);
    }

    private static double Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private void OnTick(object? sender, EventArgs args) => Tick();

    private Task StartClientAsync(long room, long version)
    {
        void Dispatch(Action callback) => Ui(() => { if (_session.Current(version)) callback(); });
        void Status(string status) => Dispatch(() => OnStatus(version, status));
        void Message(BiliDanmakuMessage message) => Dispatch(() =>
        {
            if (_douyin?.Ended != true) AddMessage(message);
        });
        void Error(Exception error) => Dispatch(() =>
        {
            _connection.LastError = error.Message;
            _status.Text = "连接错误：" + error.Message;
            AppendLog("直播间连接", IsDouyin ? error.GetType().Name : error.ToString(), "【错误】");
        });
        void Heartbeat() => Dispatch(() =>
        {
            _status.Text = ConnectionState.Connected;
            if (_connection.Heartbeat(DateTimeOffset.Now))
                AppendLog("直播间接收链路", "已收到服务器心跳，等待新弹幕；心跳不代表已经收到观众指令。");
        });
        if (_start is not null)
            return _start(room, Status, (user, text) => Message(new(DateTimeOffset.Now, user, text)));
        if (IsDouyin)
        {
            _douyin = new DouyinLiveWindow(room, Status, Message) { Owner = Window.GetWindow(this) };
            return _douyin.StartAsync();
        }
        var client = _client = new BiliDanmakuClient();
        client.Status += Status;
        client.Error += Error;
        client.Heartbeat += Heartbeat;
        client.Danmaku += Message;
        _detach = () =>
        {
            client.Status -= Status;
            client.Error -= Error;
            client.Heartbeat -= Heartbeat;
            client.Danmaku -= Message;
        };
        return client.StartAsync(room);
    }

    private async Task StopClientAsync()
    {
        if (_stop is not null) { await _stop(); return; }
        _douyin?.Dispose();
        _douyin = null;
        _detach?.Invoke();
        _detach = null;
        if (_client is not { } client) return;
        await client.DisposeAsync();
        if (ReferenceEquals(client, _client)) _client = null;
    }

    private void OnStatus(long version, string status)
    {
        _status.Text = _connection.Status(status, DateTimeOffset.Now);
        if (_session.ShouldStopForStatus(version, status))
        {
            AppendLog("直播间", _status.Text);
            _ = StopAsync(preserveStatus: true);
        }
        else if (status.StartsWith("已连接直播间", StringComparison.Ordinal))
            AppendLog("直播间", status);
    }

    private async Task ConnectAsync()
    {
        if (!_session.CanConnect || _disposed) return;
        long room;
        try { room = BiliInput.Room(_room.Text, IsDouyin ? DouyinRoomId.TryParse : BiliRoomId.TryParse, IsDouyin); }
        catch (ArgumentException error) { _status.Text = error.Message; return; }
        _connect.IsEnabled = _platform.IsEnabled = _room.IsEnabled = false;
        _allowDouyinResources.IsChecked = false;
        _disconnect.IsEnabled = true;
        _targets.BeginConnection();
        _status.Text = "正在连接直播间…";
        try
        {
            if (!await _session.ConnectAsync(room, StartClientAsync)) return;
            _allowDouyinResources.IsEnabled = IsDouyin;
            AppendLog("直播间", IsDouyin ? "开始连接抖音直播间" : "开始连接 B 站直播间");
            if (BiliTargets.OpenOnConnect(_settings.Features, _start is null, _overlay is not null))
                ToggleOverlay();
        }
        catch (Exception error)
        {
            if (_disposed) return;
            _status.Text = IsDouyin ? "连接失败：请检查 WebView2 运行时和直播窗口后重试。" : "连接失败：" + error.Message;
            _disconnect.IsEnabled = false;
            AppendLog("直播间连接", IsDouyin ? error.GetType().Name : error.ToString(), "【错误】");
            await _session.CleanupFailureAsync(_client is not null || _douyin is not null, () => StopAsync(preserveStatus: true));
            _connect.IsEnabled = _platform.IsEnabled = _room.IsEnabled = _session.CanConnect;
        }
    }

    private Task DisconnectAsync() => StopAsync(preserveStatus: false);

    private async Task StopAsync(bool preserveStatus)
    {
        if (!_session.CanDisconnect || _disposed) return;
        _allowDouyinResources.IsEnabled = false;
        _allowDouyinResources.IsChecked = false;
        _disconnect.IsEnabled = false;
        if (!preserveStatus) _status.Text = "正在断开…";
        long source = _session.Version;
        try
        {
            await _session.DisconnectAsync(StopClientAsync);
            if (_session.ShowDisconnect(source, _disposed, preserveStatus)) _status.Text = "已断开";
        }
        catch (Exception error)
        {
            ShowDisconnectError(source, error);
        }
        finally { if (!_disposed) _connect.IsEnabled = _platform.IsEnabled = _room.IsEnabled = _session.CanConnect; }
    }

    private void ShowDisconnectError(long source, Exception error)
    {
        if (!_session.ShowDisconnect(source, _disposed, preserveStatus: false)) return;
        _disconnect.IsEnabled = _session.CanDisconnect;
        _status.Text = "断开失败，请再次点击断开重试：" + error.Message;
        AppendLog("直播间连接", IsDouyin ? error.GetType().Name : error.ToString(), "【错误】");
    }

    private void Tick()
    {
        if (_disposed) return;
        if (_overlayResults.Expire()) SyncOverlayResults();
        if (_connection.Warn(_client?.IsRunning == true, DateTimeOffset.Now))
        {
            _status.Text = "超过 70 秒未收到心跳，等待服务器响应；连接会自动重试…";
            AppendLog("直播间心跳", "超过70秒未收到心跳，等待连接重试；尚不能确认正在接收弹幕。", "【错误】");
        }
    }

    private OverlayStyle BuildStyle() => new(
        _settings.Overlay.Font, _settings.Overlay.HeaderSize, _settings.Overlay.ResultSize,
        _settings.Overlay.HeaderColor, _settings.Overlay.ResultColor, _settings.Overlay.Rows,
        _settings.Overlay.TopGap, _settings.Overlay.LineGap, _settings.Overlay.Columns);

    private void ToggleOverlay()
    {
        if (_disposed) return;
        if (_overlay is not null)
        {
            _overlay.Close();
            return;
        }
        var mode = _overlayMode.SelectedIndex switch
        {
            1 => OverlayMode.CaptureTransparent,
            2 => OverlayMode.CaptureOpaque,
            _ => OverlayMode.DesktopTransparent,
        };
        try
        {
            var overlay = new NativeOverlayWindow(mode, BuildStyle())
            {
                Width = _settings.Overlay.Width,
                Height = _settings.Overlay.Height,
            };
            overlay.SetHeader(BiliOverlayText.BuildHeader(AudienceFeatures()));
            overlay.ShowResults(_overlayResults.Snapshot());
            bool shown = false;
            overlay.Closed += (_, _) =>
            {
                if (!ReferenceEquals(_overlay, overlay)) return;
                _targets.CloseOverlay();
                _overlay = null;
                _overlayButton.Content = "打开悬浮字幕";
                if (shown && !_disposed) RememberOverlaySize(overlay);
            };
            _overlay = overlay;
            BiliViewModel.OpenOverlay(overlay.Show, () =>
            {
                if (!ReferenceEquals(_overlay, overlay)) return;
                overlay.StartTimers();
                _overlayButton.Content = "关闭悬浮字幕";
                AppendLog("悬浮字幕", $"打开字幕（{_overlayMode.SelectedItem}）");
                shown = true;
            }, () =>
            {
                overlay.StopTimers();
                if (ReferenceEquals(_overlay, overlay)) overlay.Close();
            });
        }
        catch (Exception error)
        {
            if (_overlay is not null) _targets.CloseOverlay();
            _overlay = null;
            _overlayButton.Content = "打开悬浮字幕";
            _status.Text = "字幕窗口打开失败：" + error.Message;
            AppendLog("悬浮字幕", error.ToString(), "【错误】");
        }
    }

    private void RememberOverlaySize(NativeOverlayWindow overlay)
    {
        double width = overlay.Width;
        double height = overlay.Height;
        if (!BiliInput.CanRememberSize(width, height)) return;
        PersistSettings(_settings with
        {
            Overlay = _settings.Overlay with
            {
                Width = (int)Math.Round(width),
                Height = (int)Math.Round(height),
            },
        });
    }

    private void OverlayModeChanged()
    {
        if (_updatingMode || _disposed) return;
        string mode = _overlayMode.SelectedItem as string ?? "桌面透明悬浮";
        if (!PersistSettings(_settings with { Overlay = _settings.Overlay with { Mode = mode } }))
        {
            _updatingMode = true;
            try { _overlayMode.SelectedItem = _settings.Overlay.Mode; }
            finally { _updatingMode = false; }
            return;
        }
        if (_overlay is not null)
        {
            _overlay.Close();
            ToggleOverlay();
        }
        UpdateOverlayHeader();
    }

    private void EditSettings()
    {
        if (_disposed) return;
        long version = _decisions.SettingsVersion;
        var editor = new NativeBiliSettingsWindow(_settings) { Owner = Window.GetWindow(this) };
        if (editor.ShowDialog() != true || !_decisions.CanApply(version) || editor.Result is not { } edited) return;
        bool committed = false;
        try
        {
            if (!PersistSettings(edited with
            {
                DatabasePath = BiliInput.ResolveDatabase(_installDirectory, edited.DatabasePath),
            })) return;
            committed = true;
            _cooldown.Clear();
            _cooldown.Restore(_settings.CityCooldowns, Now());
            _overlayResults.Capacity = BiliInput.Capacity(_settings.Overlay.Rows, _settings.Overlay.Columns);
            _updatingFeatures = true;
            foreach (var (key, box) in _featureBoxes)
                box.IsChecked = BiliTargets.Feature(_settings.Features, key);
            _updatingFeatures = false;
            _updatingMode = true;
            _overlayMode.SelectedItem = _settings.Overlay.Mode;
            _updatingMode = false;
            UpdateOverlayHeader();
            if (_overlay is not null)
            {
                _overlay.SetStyle(BuildStyle());
                SyncOverlayResults();
            }
            _status.Text = "弹幕与字幕设置已保存并应用。";
            AppendLog("个人设置", "设置已保存并应用。");
        }
        catch (Exception error)
        {
            _status.Text = (committed ? "设置已保存，界面更新失败：" : "设置保存失败：") + error.Message;
            AppendLog("个人设置保存", error.ToString(), "【错误】");
        }
        finally { _updatingFeatures = _updatingMode = false; }
    }

    private void OpenLogDirectory()
    {
        string? directory = BiliLog.Directory;
        if (directory is null)
        {
            AppendLog("日志目录", "日志文件不可写，无法打开目录。", "【错误】");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(directory)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception error)
        {
            AppendLog("日志目录", error.Message, "【错误】");
        }
    }

    private void AppendLog(string feature, string detail, string prefix = "【提示】")
    {
        if (_disposed) return;
        var now = DateTimeOffset.Now;
        if (!_targets.AllowLog(feature, detail, prefix == "【错误】", now)) return;
        string text = $"{prefix}[{now:HH:mm:ss}] {feature}：{detail}";
        foreach (string line in text.Split('\n'))
        {
            _logLines.Add(line.TrimEnd('\r'));
            BiliLog.Write(line.TrimEnd('\r'));
        }
        while (_logLines.Count > 500) _logLines.RemoveAt(0);
        _log.Text = string.Join(Environment.NewLine, _logLines);
        _log.ScrollToEnd();
    }

    private void Ui(Action action)
    {
        if (_disposed || Dispatcher.HasShutdownStarted) return;
        _ = Dispatcher.BeginInvoke(new Action(() => { if (!_disposed) action(); }));
    }

    public Task CloseAsync()
    {
        if (_closing is { IsFaulted: false, IsCanceled: false }) return _closing;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _closing = completion.Task;
        _ = CloseCoreAsync(completion);
        return _closing;
    }

    private async Task CloseCoreAsync(TaskCompletionSource completion)
    {
        try
        {
            AppendLog("退出清理", "停止弹幕连接、关闭悬浮字幕并等待挂起指令结束。");
            _disposed = true;
            _tick.Stop();
            _tick.Tick -= OnTick;
            _connect.IsEnabled = _disconnect.IsEnabled = false;
            try { await _session.CloseAsync(StopClientAsync); }
            finally { _overlay?.Close(); }
            completion.TrySetResult();
        }
        catch (Exception error) { completion.TrySetException(error); }
    }
}
