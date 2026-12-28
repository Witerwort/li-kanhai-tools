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

    private DouyinLiveWindow? _douyin;
    private BiliWebLiveWindow? _biliWeb;
    private bool _webReceiving;
    private readonly ComboBox _platform = new() { MinWidth = 90, MinHeight = 34 };
    private DateTimeOffset _resourceContextSince;
    private bool IsDouyin => _platform.SelectedIndex == 1;
    private bool IsWebLogin => _platform.SelectedIndex == 0;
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
        Text = "游戏连接：未选择进程（点“刷新进程”后选择 SAN14PK 进程）",
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
    };
    private readonly TextBlock _count = new() { Text = "已接收 0 条" };
    private readonly Button _connect = new() { Content = "连接直播间", MinWidth = 105 };
    private readonly Button _disconnect = new() { Content = "断开", MinWidth = 70, IsEnabled = false };
    private readonly Button _webRetry = new() { Content = "重试扫码连接", Visibility = Visibility.Collapsed };
    private readonly Button _douyinRoom = new() { Visibility = Visibility.Collapsed };
    private readonly Button _overlayButton = new() { Content = "打开悬浮字幕" };
    private readonly Button _settingsButton = new() { Content = "弹幕与字幕设置", Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _overlayMode = new() { MinWidth = 145, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ComboBox _games = new() { MinWidth = 210, Margin = new Thickness(8, 0, 0, 0) };
    private TextBox _testCommand = null!;
    private readonly TextBlock _queryResult = new() { TextWrapping = TextWrapping.Wrap };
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
        if (_settings.CooldownEnabled) _cooldown.Restore(_settings.CityCooldowns, Now());
        _commands = createCommands(installDirectory, _cooldown,
            detail => Ui(() => AppendLog("战绩查询诊断", detail, "【提示】")));
        _points = DesktopServices.CreatePoints(installDirectory);
        _pointService = new PointService(_points);
        BuildUi();
        _pointReady = LoadPointsAsync();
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
        void Status(string status) => Dispatch(() =>
        {
            UpdateDouyinRoomButton();
            OnStatus(version, status);
        });
        void Message(BiliDanmakuMessage message) => Dispatch(() =>
        {
            if (_douyin?.Ended != true) AddMessage(message);
        });
        if (_start is not null)
            return _start(room, Status, (user, text) => Message(new(DateTimeOffset.Now, user, text)));
        if (IsDouyin)
        {
            _douyin = new DouyinLiveWindow(room, Status, Message) { Owner = Window.GetWindow(this) };
            return _douyin.StartAsync();
        }
        _biliWeb = new BiliWebLiveWindow(room, _installDirectory, status => WebStatus(version, status), message =>
        {
            // WebView callbacks already run on the UI dispatcher. Do not queue them across a navigation.
            if (!_disposed && IsWebLogin && _session.Current(version) && _biliWeb?.IsReceiving == true)
                AddMessage(message);
        }) { Owner = Window.GetWindow(this) };
        return _biliWeb.StartAsync();
    }

    private async Task StopClientAsync()
    {
        if (_stop is not null) { await _stop(); return; }
        var web = _biliWeb;
        _biliWeb = null;
        _webReceiving = false;
        _webRetry.Visibility = Visibility.Collapsed;
        _douyinRoom.Visibility = Visibility.Collapsed;
        web?.Dispose();
        _douyin?.Dispose();
        _douyin = null;
    }

    private void UpdateDouyinRoomButton()
    {
        if (IsDouyin && _douyin is { CanToggleRoomVisibility: true } room)
        {
            _douyinRoom.Content = room.IsRoomShown ? "隐藏抖音网页" : "显示抖音网页";
            _douyinRoom.Visibility = Visibility.Visible;
        }
        else _douyinRoom.Visibility = Visibility.Collapsed;
    }

    private void WebStatus(long version, string status)
    {
        if (_disposed || !IsWebLogin || !_session.Current(version)) return;
        _webRetry.Visibility = _biliWeb?.CanRetry == true ? Visibility.Visible : Visibility.Collapsed;
        bool receiving = _biliWeb?.IsReceiving == true;
        if (_webReceiving != receiving)
        {
            _webReceiving = receiving;
            _decisions.ChangeSettings();
            InvalidatePendingResources();
            if (receiving && BiliTargets.OpenOnConnect(_settings.Features, _start is null, _overlay is not null))
                ToggleOverlay();
        }
        OnStatus(version, status);
    }

    private void OnStatus(long version, string status)
    {
        if (status.StartsWith("已连接直播间", StringComparison.Ordinal) ||
            status.StartsWith("已打开抖音弹幕通道", StringComparison.Ordinal)) SetQuizConnection(true);
        else if (status == "已断开" || status.StartsWith("连接中断", StringComparison.Ordinal) ||
            status.StartsWith("连接失败", StringComparison.Ordinal)) SetQuizConnection(false);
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
        await _pointReady;
        bool webLogin = IsWebLogin;
        if (!_session.CanConnect || _disposed || (!webLogin && !IsDouyin)) return;
        long room;
        try
        {
            if (webLogin)
            {
                if (!BiliWebSession.TryParseRoom(_room.Text, out room))
                    throw new ArgumentException("请输入 B 站直播间数字房间号，或 https://live.bilibili.com/ 开头的房间链接。");
            }
            else room = BiliInput.Room(_room.Text, DouyinRoomId.TryParse, true);
        }
        catch (ArgumentException error) { _status.Text = error.Message; return; }
        _connect.IsEnabled = _platform.IsEnabled = _room.IsEnabled = false;
        InvalidatePendingResources();
        _disconnect.IsEnabled = true;
        _targets.BeginConnection();
        _status.Text = "正在连接直播间…";
        try
        {
            if (!await _session.ConnectAsync(version => StartClientAsync(room, version))) return;
            AppendLog("直播间", webLogin ? "已打开 B 站官方扫码网页" : "开始连接抖音直播间");
            if (!webLogin && BiliTargets.OpenOnConnect(_settings.Features, _start is null, _overlay is not null))
                ToggleOverlay();
        }
        catch (Exception error)
        {
            if (_disposed) return;
            _status.Text = _start is not null ? "连接失败：" + error.Message
                : webLogin ? "连接失败：" + (error is BiliWebStartException ? error.Message : "无法启动 B 站扫码连接，请重试。")
                : "连接失败：请检查 WebView2 运行时和直播窗口后重试。";
            _disconnect.IsEnabled = false;
            AppendLog("直播间连接", webLogin ? _status.Text : error.GetType().Name, "【错误】");
            await _session.CleanupFailureAsync(_douyin is not null || _biliWeb is not null,
                () => StopAsync(preserveStatus: true));
            _connect.IsEnabled = _platform.IsEnabled = _room.IsEnabled = _session.CanConnect;
        }
    }

    private Task DisconnectAsync() => StopAsync(preserveStatus: false);

    private async Task StopAsync(bool preserveStatus)
    {
        if (!_session.CanDisconnect || _disposed) return;
        SetQuizConnection(false);
        _disconnect.IsEnabled = false;
        if (!preserveStatus) _status.Text = "正在断开…";
        long source = _session.Version;
        try
        {
            await _session.DisconnectAsync(StopClientAsync);
            if (_session.ShowDisconnect(source, _disposed, preserveStatus))
                _status.Text = "已断开";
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
        _status.Text = IsWebLogin && _stop is null ? "B 站网页连接清理失败，请再次点击断开。"
            : "断开失败，请再次点击断开重试：" + error.Message;
        AppendLog("直播间连接", IsWebLogin ? _status.Text : error.GetType().Name, "【错误】");
    }

    private void Tick()
    {
        if (_disposed) return;
        TickPoints();
        if (_overlayResults.Expire()) SyncOverlayResults();
        TickQuiz();
    }

    private OverlayStyle BuildStyle() => new(
        _settings.Overlay.Font, _settings.Overlay.HeaderSize, _settings.Overlay.ResultSize,
        _settings.Overlay.HeaderColor, _settings.Overlay.ResultColor, _settings.Overlay.Rows,
        _settings.Overlay.TopGap, _settings.Overlay.LineGap, _settings.Overlay.Columns)
    {
        Layout = _settings.Overlay.Layout == "竖向长条" ? OverlayLayout.VerticalStrip : OverlayLayout.Classic,
        VerticalBackgroundColor = _settings.Overlay.VerticalBackgroundColor,
        VerticalBackgroundOpacity = _settings.Overlay.VerticalBackgroundOpacity,
        VerticalSplitPercent = _settings.Overlay.VerticalSplitPercent,
    };

    private void ApplyOverlayDimensions(NativeOverlayWindow overlay)
    {
        bool vertical = overlay.OverlayAppearance.Layout == OverlayLayout.VerticalStrip;
        overlay.Width = vertical ? Math.Min(_settings.Overlay.VerticalWidth, overlay.MaxWidth) : _settings.Overlay.Width;
        overlay.Height = vertical ? Math.Min(_settings.Overlay.VerticalHeight, overlay.MaxHeight) : _settings.Overlay.Height;
        if (vertical)
        {
            var area = SystemParameters.WorkArea;
            overlay.Left = area.Right - overlay.Width - 12;
            overlay.Top = area.Top + 12;
        }
    }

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
            var overlay = new NativeOverlayWindow(mode, BuildStyle());
            overlay.VerticalSplitChanged += percent =>
            {
                if (_disposed || !ReferenceEquals(_overlay, overlay)) return;
                if (!PersistSettings(_settings with { Overlay = _settings.Overlay with { VerticalSplitPercent = percent } }))
                    overlay.SetStyle(BuildStyle());
            };
            ApplyOverlayDimensions(overlay);
            overlay.SetHeader(OverlayHeader());
            overlay.ShowResults(_overlayResults.Snapshot());
            bool shown = false;
            overlay.Closed += (_, _) =>
            {
                if (!ReferenceEquals(_overlay, overlay)) return;
                StopQuiz("悬浮字幕已关闭，问答已停止。");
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
        var settings = WithOverlaySize(_settings.Overlay, overlay);
        if (settings != _settings.Overlay) PersistSettings(_settings with { Overlay = settings });
    }

    private static LegacySettingsReader.LegacyOverlaySettings WithOverlaySize(
        LegacySettingsReader.LegacyOverlaySettings settings, NativeOverlayWindow overlay)
    {
        double width = overlay.Width, height = overlay.Height;
        if (overlay.OverlayAppearance.Layout == OverlayLayout.VerticalStrip)
            return width is >= 200 and <= 800 && height is >= 220 and <= 2160
                ? settings with { VerticalWidth = (int)Math.Round(width), VerticalHeight = (int)Math.Round(height) }
                : settings;
        return BiliInput.CanRememberSize(width, height)
            ? settings with { Width = (int)Math.Round(width), Height = (int)Math.Round(height) } : settings;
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
            bool layoutChanged = edited.Overlay.Layout != _settings.Overlay.Layout;
            if (layoutChanged && _overlay is not null)
                edited = edited with { Overlay = WithOverlaySize(edited.Overlay, _overlay) };
            if (!PersistSettings(edited with
            {
                DatabasePath = BiliInput.ResolveDatabase(_installDirectory, edited.DatabasePath),
            })) return;
            committed = true;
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
                if (layoutChanged) ApplyOverlayDimensions(_overlay);
                UpdateOverlayHeader();
                SyncOverlayResults();
            }
            _pointOfficer.ItemsSource = null;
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
            StopQuiz("已停止问答。");
            InvalidateQuizResource();
            _disposed = true;
            _tick.Stop();
            _tick.Tick -= OnTick;
            _connect.IsEnabled = _disconnect.IsEnabled = false;
            try { await Task.WhenAll(_session.CloseAsync(StopClientAsync), _pointReady, DrainPointsAsync(), DrainQuizAsync()); }
            finally { _overlay?.Close(); }
            completion.TrySetResult();
        }
        catch (Exception error) { completion.TrySetException(error); }
    }
}
