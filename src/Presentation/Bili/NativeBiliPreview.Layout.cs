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
        var ink = new SolidColorBrush(Color.FromRgb(45, 38, 31));
        var muted = new SolidColorBrush(Color.FromRgb(130, 113, 96));
        var accent = new SolidColorBrush(Color.FromRgb(185, 91, 32));
        var pale = new SolidColorBrush(Color.FromRgb(255, 248, 240));

        var root = new Grid { Margin = new Thickness(12, 10, 12, 12), MinWidth = 460 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Content = root;

        AddConnection(root, pale, ink, muted);
        var tabs = new System.Windows.Controls.TabControl { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);

        AddMessagesTab(tabs, accent, muted, pale);
        AddGameTab(tabs, ink);
        AddOverlayTab(tabs, ink, muted);
        AddLogTab(tabs, ink);
        _games.SelectionChanged += (_, _) => UpdateGameStatus();
    }

    private void AddConnection(Grid root, SolidColorBrush pale, SolidColorBrush ink, SolidColorBrush muted)
    {
        var connection = new Border
        {
            Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 10),
            Background = pale, BorderBrush = new SolidColorBrush(Color.FromRgb(242, 226, 208)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
        };
        root.Children.Add(connection);
        var connectionBody = new StackPanel();
        connection.Child = connectionBody;
        var connectRow = new WrapPanel { Orientation = Orientation.Horizontal };
        connectionBody.Children.Add(connectRow);
        connectRow.Children.Add(new TextBlock
        {
            Text = "直播间", FontSize = 14, FontWeight = FontWeights.SemiBold,
            Foreground = ink, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        });
        _platform.ItemsSource = new[] { "B站", "抖音" };
        _platform.SelectedIndex = 0;
        System.Windows.Automation.AutomationProperties.SetAutomationId(_platform, "DanmakuPlatform");
        System.Windows.Automation.AutomationProperties.SetName(_platform, "直播平台");
        _platform.Margin = new Thickness(0, 0, 8, 0);
        connectRow.Children.Add(_platform);
        _platform.SelectionChanged += (_, _) =>
        {
            _allowDouyinResources.Visibility = IsDouyin ? Visibility.Visible : Visibility.Collapsed;
            _room.ToolTip = IsDouyin ? "抖音直播间号或 live.douyin.com 链接" : "B站直播间号或 live.bilibili.com 链接";
            _status.Text = IsDouyin ? "连接将打开抖音直播窗口。请只连接本人或已获授权的直播间。" : "未连接";
            UpdateOverlayHeader();
        };
        _room.MinHeight = 34;
        _room.Width = 180;
        _room.ToolTip = "B站直播间号或 live.bilibili.com 链接";
        connectRow.Children.Add(_room);
        _connect.Margin = new Thickness(8, 0, 0, 0);
        _disconnect.Margin = new Thickness(8, 0, 0, 0);
        _connect.MinHeight = _disconnect.MinHeight = 34;
        connectRow.Children.Add(_connect);
        connectRow.Children.Add(_disconnect);
        var helpButton = new Button { Content = "ⓘ", ToolTip = "查看命令格式", Width = 36, FontSize = 16,
            MinHeight = 34, Margin = new Thickness(8, 0, 0, 0) };
        helpButton.Click += (_, _) => ShowCommandHelp?.Invoke();
        connectRow.Children.Add(helpButton);
        var refreshButton = new Button { Content = "⟳", ToolTip = "刷新弹幕页", Width = 36, FontSize = 16,
            MinHeight = 34, Margin = new Thickness(6, 0, 0, 0) };
        refreshButton.Click += (_, _) => RefreshPage?.Invoke();
        connectRow.Children.Add(refreshButton);
        _allowDouyinResources.Margin = new Thickness(0, 8, 0, 0);
        connectionBody.Children.Add(_allowDouyinResources);
        _allowDouyinResources.Checked += (_, _) =>
        {
            if (_allowDouyinResources.IsEnabled) _resourcesAllowedSince = DateTimeOffset.Now;
            UpdateOverlayHeader();
        };
        _allowDouyinResources.Unchecked += (_, _) =>
        {
            _resourcesAllowedSince = null;
            _decisions.ChangeSettings();
            UpdateOverlayHeader();
        };
        _connect.Click += async (_, _) => await ConnectAsync();
        _disconnect.Click += async (_, _) => await DisconnectAsync();
        _room.KeyDown += async (_, eventArgs) =>
        {
            if (eventArgs.Key == System.Windows.Input.Key.Return && _connect.IsEnabled)
                await ConnectAsync();
        };
        _status.Margin = new Thickness(0, 8, 0, 0);
        _status.Foreground = muted;
        connectionBody.Children.Add(_status);
    }

    private void AddMessagesTab(System.Windows.Controls.TabControl tabs, SolidColorBrush accent,
        SolidColorBrush muted, SolidColorBrush pale)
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
        _count.Foreground = accent;
        toolbar.Children.Add(_count);
        toolbar.Children.Add(new TextBlock { Text = "筛选", Foreground = muted,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 8, 0) });
        _filter.MinHeight = 34;
        _filter.Width = 220;
        toolbar.Children.Add(_filter);
        _filter.TextChanged += (_, _) => RefreshFiltered();
        var clear = new Button { Content = "清空", MinHeight = 34, Margin = new Thickness(8, 0, 0, 0) };
        clear.Click += (_, _) => ClearMessages();
        toolbar.Children.Add(clear);
        var export = new Button { Content = "导出 CSV", MinHeight = 34, Margin = new Thickness(8, 0, 0, 0) };
        export.Click += (_, _) => ExportCsv();
        toolbar.Children.Add(export);
        AddMessageTable(messagesGrid, pale);
    }

    private void AddMessageTable(Grid messagesGrid, SolidColorBrush pale)
    {
        _table.ItemsSource = _feed.Visible;
        _count.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(BiliViewModel.Summary)) { Source = _feed });
        _table.MinHeight = 180;
        _table.BorderThickness = new Thickness(1);
        _table.BorderBrush = new SolidColorBrush(Color.FromRgb(241, 228, 215));
        _table.RowBackground = Brushes.White;
        _table.AlternatingRowBackground = pale;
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

    private void AddGameTab(System.Windows.Controls.TabControl tabs, SolidColorBrush ink)
    {
        var gameTab = new TabItem { Header = "游戏与指令" };
        tabs.Items.Add(gameTab);
        var gameScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        gameTab.Content = gameScroll;
        var gameBody = new StackPanel { Margin = new Thickness(2, 14, 12, 10) };
        gameScroll.Content = gameBody;
        gameBody.Children.Add(SectionTitle("功能开关", ink));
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

        gameBody.Children.Add(SectionTitle("游戏进程", ink));
        var gameRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        gameBody.Children.Add(gameRow);
        gameRow.Children.Add(new TextBlock { Text = "游戏进程", VerticalAlignment = VerticalAlignment.Center });
        _games.MinHeight = 34;
        gameRow.Children.Add(_games);
        var refreshGames = new Button { Content = "刷新进程", MinHeight = 34, Margin = new Thickness(8, 0, 0, 0) };
        refreshGames.Click += (_, _) => RefreshGames();
        gameRow.Children.Add(refreshGames);
        gameBody.Children.Add(_gameStatus);
        _queryResult.Margin = new Thickness(0, 6, 0, 0);
        gameBody.Children.Add(_queryResult);
        AddCommandTools(gameBody, ink);
    }

    private void AddCommandTools(StackPanel gameBody, SolidColorBrush ink)
    {
        gameBody.Children.Add(SectionTitle("本地指令测试", ink, new Thickness(0, 24, 0, 0)));
        var utilityRow = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        gameBody.Children.Add(utilityRow);
        _testCommand = new TextBox { Width = 260, MinHeight = 34,
            VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "输入弹幕指令测试" };
        utilityRow.Children.Add(_testCommand);
        var runTest = new Button { Content = "执行", MinHeight = 34, Margin = new Thickness(8, 0, 0, 0) };
        runTest.Click += (_, _) =>
        {
            string text = _testCommand.Text.Trim();
            if (text.Length == 0) return;
            _queryResult.Text = "本地测试：" + text;
            AppendLog("本地测试", text);
            _ = HandleCommandAsync(text);
        };
        utilityRow.Children.Add(runTest);
        var showCooldowns = new Button { Content = "查看城市冷却", MinHeight = 34,
            Margin = new Thickness(16, 0, 0, 0) };
        showCooldowns.Click += (_, _) => ShowCooldowns();
        utilityRow.Children.Add(showCooldowns);
        var resetCooldowns = new Button { Content = "重置冷却", MinHeight = 34,
            Margin = new Thickness(8, 0, 0, 0) };
        resetCooldowns.Click += (_, _) => ResetCooldowns();
        utilityRow.Children.Add(resetCooldowns);
    }

    private void AddOverlayTab(System.Windows.Controls.TabControl tabs, SolidColorBrush ink, SolidColorBrush muted)
    {
        var overlayTab = new TabItem { Header = "悬浮字幕" };
        tabs.Items.Add(overlayTab);
        var overlayBody = new StackPanel { Margin = new Thickness(2, 14, 12, 10) };
        overlayTab.Content = new ScrollViewer { Content = overlayBody,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        overlayBody.Children.Add(SectionTitle("悬浮字幕", ink));
        overlayBody.Children.Add(new TextBlock { Text = "选择捕获方式，再打开悬浮字幕。外观及弹幕规则可在设置中调整。",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 16) });
        var overlayRow = new WrapPanel();
        overlayBody.Children.Add(overlayRow);
        _overlayButton.MinHeight = _settingsButton.MinHeight = 36;
        _settingsButton.Margin = new Thickness(8, 0, 0, 0);
        _overlayMode.MinHeight = 36;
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

    private void AddLogTab(System.Windows.Controls.TabControl tabs, SolidColorBrush ink)
    {
        var logTab = new TabItem { Header = "运行日志" };
        tabs.Items.Add(logTab);
        var logGrid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        logTab.Content = logGrid;
        var diagnosticHeader = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        logGrid.Children.Add(diagnosticHeader);
        diagnosticHeader.Children.Add(new TextBlock { Text = "运行日志与启动自检",
            FontWeight = FontWeights.SemiBold, Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) });
        var recheck = new Button { Content = "重新自检", MinHeight = 34, Margin = new Thickness(0, 0, 6, 0) };
        recheck.Click += async (_, _) => await RunSelfChecksAsync();
        diagnosticHeader.Children.Add(recheck);
        var openLogs = new Button { Content = "日志目录", MinHeight = 34, Margin = new Thickness(0, 0, 6, 0) };
        openLogs.Click += (_, _) => OpenLogDirectory();
        diagnosticHeader.Children.Add(openLogs);
        var clearLog = new Button { Content = "清空日志", MinHeight = 34 };
        clearLog.Click += (_, _) => { _logLines.Clear(); _log.Text = ""; };
        diagnosticHeader.Children.Add(clearLog);
        _log.Height = double.NaN;
        _log.MinHeight = 180;
        Grid.SetRow(_log, 1);
        logGrid.Children.Add(_log);
    }

    private static TextBlock SectionTitle(string title, System.Windows.Media.Brush color, Thickness? margin = null) => new()
    {
        Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold,
        Foreground = color, Margin = margin ?? new Thickness(0),
    };
}
