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

internal sealed partial class NativeBiliPreview
{
    private void BuildUi()
    {
        ThemeBrush.Bind(this, ForegroundProperty, "KanhaiTextBrush");

        var root = new Grid { Margin = new Thickness(12, 10, 12, 12), MinWidth = 460 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Content = root;

        AddConnection(root);
        var tabs = new System.Windows.Controls.TabControl { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);

        AddMessagesTab(tabs);
        AddGameTab(tabs);
        AddOverlayTab(tabs);
        AddLogTab(tabs);
        AddPointTab(tabs);
        AddQuizTab(tabs);
        _games.SelectionChanged += (_, _) => UpdateGameStatus();
    }

    private enum CompactRole { Primary, Secondary, Danger, Ghost }

    private static SolidColorBrush Ink(uint rgb) =>
        new(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));

    private static void CompactButton(Button button, uint fill, bool icon = false)
    {
        CompactRole role = fill switch
        {
            0xa33b36 or 0x9e342f or 0xb83a28 => CompactRole.Danger,
            0x17559c or 0x186760 or 0xb95b20 => CompactRole.Primary,
            _ => CompactRole.Secondary
        };
        CompactButton(button, role, icon);
    }

    private static void CompactButton(Button button, CompactRole role, bool icon = false)
    {
        string styleKey = role switch
        {
            CompactRole.Primary => "KanhaiPrimaryButton",
            CompactRole.Danger => "KanhaiDangerButton",
            CompactRole.Ghost => "KanhaiGhostButton",
            _ => "KanhaiSecondaryButton"
        };
        if (System.Windows.Application.Current?.TryFindResource(styleKey) is Style)
        {
            button.SetResourceReference(StyleProperty, styleKey);
            button.Padding = new Thickness(icon ? 0 : 10, 0, icon ? 0 : 10, 0);
        }
        button.FontSize = icon ? 15 : 13;
        button.MinWidth = 0;
        button.Height = button.MinHeight = 30;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Cursor = System.Windows.Input.Cursors.Hand;
    }

    private static void CompactInput(System.Windows.Controls.Control control)
    {
        control.MinHeight = 0;
        control.Height = 30;
        control.FontSize = 13;
        control.Padding = new Thickness(6, 0, 4, 0);
        control.VerticalContentAlignment = VerticalAlignment.Center;
        control.VerticalAlignment = VerticalAlignment.Center;
        ThemeBrush.Bind(control, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(control, BackgroundProperty, "KanhaiInputBgBrush");
        ThemeBrush.Bind(control, BorderBrushProperty, "KanhaiBorderBrush");
    }

    private void AddConnection(Grid root)
    {
        var connection = new Border
        {
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 6),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
        };
        ThemeBrush.Bind(connection, Border.BackgroundProperty, "KanhaiCardElevatedBrush");
        ThemeBrush.Bind(connection, Border.BorderBrushProperty, "KanhaiBorderBrush");
        root.Children.Add(connection);
        var connectionBody = new StackPanel();
        connection.Child = connectionBody;
        var connectRow = new WrapPanel { Orientation = Orientation.Horizontal };
        connectionBody.Children.Add(connectRow);
        var roomHeading = new TextBlock
        {
            Text = "直播间", FontSize = 14, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        ThemeBrush.Bind(roomHeading, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        connectRow.Children.Add(roomHeading);
        _platform.ItemsSource = new[] { "B站（扫码登录）", "抖音" };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_platform, "DanmakuPlatform");
        System.Windows.Automation.AutomationProperties.SetName(_platform, "直播平台");
        _platform.Margin = new Thickness(0, 0, 8, 0);
        connectRow.Children.Add(_platform);
        _platform.SelectionChanged += async (_, _) =>
        {
            if ((!IsWebLogin && _biliWeb is not null) || (!IsDouyin && _douyin is not null))
                await StopAsync(preserveStatus: true);
            _room.ToolTip = IsDouyin ? "抖音直播间号或 live.douyin.com 链接"
                : "B 站直播间数字房间号或 https://live.bilibili.com/ 房间链接";
            _connect.Content = IsDouyin ? "连接直播间" : "扫码并连接";
            _status.Text = IsDouyin ? "请只连接本人或已获授权的直播间。抖音新弹幕会按「游戏与指令」的开关直接加兵、加钱、加粮。"
                : "请输入本人或已获授权的 B 站直播间，在官方网页扫码后自动接收。";
            UpdateOverlayHeader();
        };
        _platform.SelectedIndex = 0;
        CompactInput(_platform);
        CompactInput(_room);
        _room.Width = 220;
        connectRow.Children.Add(_room);
        _connect.Margin = new Thickness(8, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_connect, "DanmakuConnect");
        _disconnect.Margin = new Thickness(8, 0, 0, 0);
        CompactButton(_connect, CompactRole.Primary);
        CompactButton(_disconnect, CompactRole.Danger);
        connectRow.Children.Add(_connect);
        connectRow.Children.Add(_disconnect);
        _webRetry.Margin = new Thickness(8, 0, 0, 0);
        CompactButton(_webRetry, CompactRole.Secondary);
        _webRetry.Click += (_, _) => _biliWeb?.Retry();
        connectRow.Children.Add(_webRetry);
        _douyinRoom.Margin = new Thickness(8, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_douyinRoom, "DanmakuDouyinRoom");
        CompactButton(_douyinRoom, CompactRole.Secondary);
        _douyinRoom.Click += (_, _) =>
        {
            _douyin?.ToggleRoomVisibility();
            UpdateDouyinRoomButton();
        };
        connectRow.Children.Add(_douyinRoom);
        var helpButton = new Button { Content = "ⓘ", ToolTip = "查看命令格式", Margin = new Thickness(8, 0, 0, 0) };
        CompactButton(helpButton, CompactRole.Ghost, icon: true);
        helpButton.Width = 30;
        helpButton.Click += (_, _) => ShowCommandHelp?.Invoke();
        connectRow.Children.Add(helpButton);
        var refreshButton = new Button { Content = "⟳", ToolTip = "刷新弹幕页", Margin = new Thickness(4, 0, 0, 0) };
        CompactButton(refreshButton, CompactRole.Ghost, icon: true);
        refreshButton.Width = 30;
        refreshButton.Click += (_, _) => RefreshPage?.Invoke();
        connectRow.Children.Add(refreshButton);
        _connect.Click += async (_, _) => await ConnectAsync();
        _disconnect.Click += async (_, _) => await DisconnectAsync();
        _room.KeyDown += async (_, eventArgs) =>
        {
            if (eventArgs.Key == System.Windows.Input.Key.Return && _connect.IsEnabled)
                await ConnectAsync();
        };
        _status.Margin = new Thickness(0, 4, 0, 0);
        _status.FontSize = 12;
        ThemeBrush.Bind(_status, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        connectionBody.Children.Add(_status);
    }

    private void AddMessagesTab(System.Windows.Controls.TabControl tabs)
    {
        var messagesTab = new TabItem { Header = "弹幕消息" };
        tabs.Items.Add(messagesTab);
        var messagesGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        messagesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        messagesGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        messagesTab.Content = messagesGrid;

        var toolbar = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        messagesGrid.Children.Add(toolbar);
        _count.VerticalAlignment = VerticalAlignment.Center;
        ThemeBrush.Bind(_count, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        toolbar.Children.Add(_count);
        var filterLabel = new TextBlock
        {
            Text = "筛选", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(20, 0, 8, 0),
        };
        ThemeBrush.Bind(filterLabel, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        toolbar.Children.Add(filterLabel);
        _filter.MinHeight = 32;
        _filter.Width = 220;
        toolbar.Children.Add(_filter);
        _filter.TextChanged += (_, _) => RefreshFiltered();
        var clear = new Button { Content = "清空", Margin = new Thickness(8, 0, 0, 0) };
        ThemeBrush.ApplyStyle(clear, "KanhaiSecondaryButton");
        clear.Click += (_, _) => ClearMessages();
        toolbar.Children.Add(clear);
        var export = new Button { Content = "导出 CSV", Margin = new Thickness(8, 0, 0, 0) };
        ThemeBrush.ApplyStyle(export, "KanhaiSecondaryButton");
        export.Click += (_, _) => ExportCsv();
        toolbar.Children.Add(export);
        AddMessageTable(messagesGrid);
    }

    private void AddMessageTable(Grid messagesGrid)
    {
        _table.ItemsSource = _feed.Visible;
        _count.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(BiliViewModel.Summary)) { Source = _feed });
        _table.MinHeight = 180;
        _table.BorderThickness = new Thickness(1);
        ThemeBrush.Bind(_table, BorderBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(_table, BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(_table, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(_table, DataGrid.RowBackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(_table, DataGrid.AlternatingRowBackgroundProperty, "KanhaiTableAltRowBrush");
        _table.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        Grid.SetRow(_table, 1);
        messagesGrid.Children.Add(_table);
        _table.Columns.Add(new DataGridTextColumn
        {
            Header = "接收时间", Binding = new System.Windows.Data.Binding(nameof(DisplayMessage.Time)), Width = 160,
        });
        _table.Columns.Add(new DataGridTextColumn
        {
            Header = "观众", Binding = new System.Windows.Data.Binding(nameof(DisplayMessage.User)), Width = 140,
        });
        _table.Columns.Add(new DataGridTextColumn
        {
            Header = "弹幕内容", Binding = new System.Windows.Data.Binding(nameof(DisplayMessage.Text)),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 220,
        });
    }

    private void AddGameTab(System.Windows.Controls.TabControl tabs)
    {
        var gameTab = new TabItem { Header = "游戏与指令" };
        tabs.Items.Add(gameTab);
        var gameScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        gameTab.Content = gameScroll;
        var gameBody = new StackPanel { Margin = new Thickness(2, 14, 12, 10) };
        gameScroll.Content = gameBody;
        gameBody.Children.Add(SectionTitle("功能开关"));
        var featureRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 22) };
        gameBody.Children.Add(featureRow);
        foreach (var (key, label) in FeatureLabels)
        {
            var box = new CheckBox
            {
                Content = label, IsChecked = BiliTargets.Feature(_settings.Features, key),
                Margin = new Thickness(0, 0, 22, 10), VerticalAlignment = VerticalAlignment.Center,
            };
            box.Checked += (_, _) => FeatureChanged(key, true);
            box.Unchecked += (_, _) => FeatureChanged(key, false);
            _featureBoxes[key] = box;
            featureRow.Children.Add(box);
        }

        gameBody.Children.Add(SectionTitle("游戏进程"));
        var gameRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        gameBody.Children.Add(gameRow);
        var gameLabel = new TextBlock { Text = "游戏进程", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        ThemeBrush.Bind(gameLabel, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        gameRow.Children.Add(gameLabel);
        _games.MinHeight = 32;
        gameRow.Children.Add(_games);
        var refreshGames = new Button { Content = "刷新进程", Margin = new Thickness(8, 0, 0, 0) };
        ThemeBrush.ApplyStyle(refreshGames, "KanhaiSecondaryButton");
        refreshGames.Click += (_, _) => RefreshGames();
        gameRow.Children.Add(refreshGames);
        ThemeBrush.Bind(_gameStatus, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        ThemeBrush.Bind(_queryResult, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        gameBody.Children.Add(_gameStatus);
        _queryResult.Margin = new Thickness(0, 6, 0, 0);
        gameBody.Children.Add(_queryResult);
        AddCommandTools(gameBody);
    }

    private void AddCommandTools(StackPanel gameBody)
    {
        gameBody.Children.Add(SectionTitle("本地指令测试", new Thickness(0, 24, 0, 0)));
        var utilityRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        gameBody.Children.Add(utilityRow);
        _testCommand = new TextBox
        {
            Width = 260, MinHeight = 32,
            VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "输入弹幕指令测试（如 查询关系网：赵云）"
        };
        utilityRow.Children.Add(_testCommand);
        var runTest = new Button { Content = "执行", Margin = new Thickness(8, 0, 0, 0) };
        ThemeBrush.ApplyStyle(runTest, "KanhaiPrimaryButton");
        runTest.Click += (_, _) =>
        {
            string text = _testCommand.Text.Trim();
            if (text.Length == 0) return;
            _queryResult.Text = "本地测试：" + text;
            AppendLog("本地测试", text);
            _ = HandleCommandAsync(text);
        };
        utilityRow.Children.Add(runTest);
        var showCooldowns = new Button { Content = "查看城市冷却", Margin = new Thickness(16, 0, 0, 0) };
        ThemeBrush.ApplyStyle(showCooldowns, "KanhaiSecondaryButton");
        showCooldowns.Click += (_, _) => ShowCooldowns();
        utilityRow.Children.Add(showCooldowns);
        var resetCooldowns = new Button { Content = "重置冷却", Margin = new Thickness(8, 0, 0, 0) };
        ThemeBrush.ApplyStyle(resetCooldowns, "KanhaiDangerButton");
        resetCooldowns.Click += (_, _) => ResetCooldowns();
        utilityRow.Children.Add(resetCooldowns);
    }

    private void AddOverlayTab(System.Windows.Controls.TabControl tabs)
    {
        var overlayTab = new TabItem { Header = "悬浮字幕" };
        tabs.Items.Add(overlayTab);
        var overlayBody = new StackPanel { Margin = new Thickness(2, 14, 12, 10) };
        overlayTab.Content = new ScrollViewer
        {
            Content = overlayBody,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        overlayBody.Children.Add(SectionTitle("悬浮字幕"));
        var overlayDesc = new TextBlock
        {
            Text = "选择捕获方式，再打开悬浮字幕。外观及弹幕规则可在设置中调整。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 16)
        };
        ThemeBrush.Bind(overlayDesc, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        overlayBody.Children.Add(overlayDesc);
        var overlayRow = new WrapPanel();
        overlayBody.Children.Add(overlayRow);
        ThemeBrush.ApplyStyle(_overlayButton, "KanhaiPrimaryButton");
        ThemeBrush.ApplyStyle(_settingsButton, "KanhaiSecondaryButton");
        _overlayButton.MinHeight = _settingsButton.MinHeight = 34;
        _settingsButton.Margin = new Thickness(8, 0, 0, 0);
        _overlayMode.MinHeight = 34;
        _overlayMode.Margin = new Thickness(8, 0, 0, 0);
        _overlayMode.ItemsSource = new[] { "桌面透明悬浮", "直播姬透明捕获", "直播姬实底捕获" };
        _overlayMode.SelectedItem = _settings.Overlay.Mode;
        overlayRow.Children.Add(_overlayButton);
        overlayRow.Children.Add(_overlayMode);
        overlayRow.Children.Add(_settingsButton);
        _overlayButton.Click += (_, _) => ToggleOverlay();
        _settingsButton.Click += (_, _) => EditSettings();
        _overlayMode.SelectionChanged += (_, _) => OverlayModeChanged();
    }

    private void AddLogTab(System.Windows.Controls.TabControl tabs)
    {
        var logTab = new TabItem { Header = "运行日志" };
        tabs.Items.Add(logTab);
        var logGrid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        logTab.Content = logGrid;
        var diagnosticHeader = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        logGrid.Children.Add(diagnosticHeader);
        var logTitle = new TextBlock
        {
            Text = "运行日志与启动自检",
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0)
        };
        ThemeBrush.Bind(logTitle, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        diagnosticHeader.Children.Add(logTitle);
        var recheck = new Button { Content = "重新自检", Margin = new Thickness(0, 0, 6, 0) };
        ThemeBrush.ApplyStyle(recheck, "KanhaiSecondaryButton");
        recheck.Click += async (_, _) => await RunSelfChecksAsync();
        diagnosticHeader.Children.Add(recheck);
        var openLogs = new Button { Content = "日志目录", Margin = new Thickness(0, 0, 6, 0) };
        ThemeBrush.ApplyStyle(openLogs, "KanhaiSecondaryButton");
        openLogs.Click += (_, _) => OpenLogDirectory();
        diagnosticHeader.Children.Add(openLogs);
        var clearLog = new Button { Content = "清空日志" };
        ThemeBrush.ApplyStyle(clearLog, "KanhaiGhostButton");
        clearLog.Click += (_, _) => { _logLines.Clear(); _log.Text = ""; };
        diagnosticHeader.Children.Add(clearLog);
        _log.Height = double.NaN;
        _log.MinHeight = 180;
        ThemeBrush.Bind(_log, BackgroundProperty, "KanhaiInputBgBrush");
        ThemeBrush.Bind(_log, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(_log, BorderBrushProperty, "KanhaiBorderBrush");
        Grid.SetRow(_log, 1);
        logGrid.Children.Add(_log);
    }

    private static TextBlock SectionTitle(string title, Thickness? margin = null)
    {
        var block = new TextBlock
        {
            Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold,
            Margin = margin ?? new Thickness(0),
        };
        ThemeBrush.Bind(block, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        return block;
    }
}
