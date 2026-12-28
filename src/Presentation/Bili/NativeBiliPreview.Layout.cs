using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using LiKanhaiTools.Native.Bili;
using LiKanhaiTools.Native.Records;
using Binding = System.Windows.Data.Binding;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using DataGrid = System.Windows.Controls.DataGrid;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using TabControl = System.Windows.Controls.TabControl;
using TextBox = System.Windows.Controls.TextBox;

namespace LiKanhaiTools.Native;

internal sealed partial class NativeBiliPreview
{
    private void BuildUi()
    {
        ThemeBrush.Bind(this, ForegroundProperty, "KanhaiTextBrush");

        var root = new Grid { Margin = new Thickness(16, 12, 16, 12), MinWidth = 460 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Content = root;

        AddConnection(root);

        var tabs = BuildClassicalTabControl();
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
            button.Padding = new Thickness(icon ? 0 : 12, 0, icon ? 0 : 12, 0);
        }
        button.FontSize = icon ? 15 : 13;
        button.MinWidth = 0;
        button.Height = button.MinHeight = 31;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.Cursor = System.Windows.Input.Cursors.Hand;
    }

    private static void CompactInput(Control control)
    {
        control.MinHeight = 0;
        control.Height = 31;
        control.FontSize = 13;
        control.Padding = new Thickness(8, 0, 6, 0);
        control.VerticalContentAlignment = VerticalAlignment.Center;
        control.VerticalAlignment = VerticalAlignment.Center;
        ThemeBrush.Bind(control, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(control, BackgroundProperty, "KanhaiInputBgBrush");
        ThemeBrush.Bind(control, BorderBrushProperty, "KanhaiBorderBrush");
    }

    private static TabControl BuildClassicalTabControl()
    {
        var tabs = new TabControl
        {
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0)
        };

        var tabItemStyle = new Style(typeof(TabItem));
        tabItemStyle.Setters.Add(new Setter(Control.FontSizeProperty, 13.5));
        tabItemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 8, 14, 9)));
        tabItemStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("KanhaiTextSecondaryBrush")));
        tabItemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        tabItemStyle.Setters.Add(new Setter(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand));

        var template = new ControlTemplate(typeof(TabItem));
        var rootGrid = new FrameworkElementFactory(typeof(Grid));
        rootGrid.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 4, 0));

        var chrome = new FrameworkElementFactory(typeof(Border), "TabChrome");
        chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(7, 7, 0, 0));
        chrome.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        chrome.AppendChild(content);
        rootGrid.AppendChild(chrome);

        var underline = new FrameworkElementFactory(typeof(Border), "Underline");
        underline.SetValue(FrameworkElement.HeightProperty, 2.5);
        underline.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
        underline.SetValue(FrameworkElement.MarginProperty, new Thickness(10, 0, 10, 0));
        underline.SetValue(Border.CornerRadiusProperty, new CornerRadius(1.5));
        underline.SetValue(Border.BackgroundProperty, new DynamicResourceExtension("KanhaiAccentBrush"));
        underline.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        rootGrid.AppendChild(underline);

        template.VisualTree = rootGrid;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension("KanhaiNavHoverBrush"), "TabChrome"));
        template.Triggers.Add(hoverTrigger);

        var selectedTrigger = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "Underline"));
        selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("KanhaiAccentBrush")));
        selectedTrigger.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        template.Triggers.Add(selectedTrigger);

        tabItemStyle.Setters.Add(new Setter(Control.TemplateProperty, template));
        tabs.ItemContainerStyle = tabItemStyle;
        return tabs;
    }

    internal static Border ClassicalCard(Thickness? padding = null, Thickness? margin = null, bool elevated = false)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Padding = padding ?? new Thickness(16, 13, 16, 13),
            Margin = margin ?? new Thickness(0, 0, 0, 10)
        };
        ThemeBrush.Bind(card, Border.BackgroundProperty, elevated ? "KanhaiCardElevatedBrush" : "KanhaiCardBrush");
        ThemeBrush.Bind(card, Border.BorderBrushProperty, "KanhaiBorderBrush");
        return card;
    }

    internal static FrameworkElement ClassicalHeading(string title, string? subtitle = null, Thickness? margin = null)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = margin ?? new Thickness(0, 0, 0, 10)
        };
        var sealBar = new Border
        {
            Width = 3.5, Height = 15, CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
        };
        ThemeBrush.Bind(sealBar, Border.BackgroundProperty, "KanhaiAccentBrush");
        row.Children.Add(sealBar);

        var titleBlock = new TextBlock
        {
            Text = title, FontSize = 14.5, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center
        };
        ThemeBrush.Bind(titleBlock, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        row.Children.Add(titleBlock);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = new TextBlock
            {
                Text = subtitle, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 1, 0, 0)
            };
            ThemeBrush.Bind(sub, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
            row.Children.Add(sub);
        }
        return row;
    }

    internal static void StyleBiliDataGrid(DataGrid grid)
    {
        grid.BorderThickness = new Thickness(1);
        grid.HeadersVisibility = DataGridHeadersVisibility.Column;
        grid.GridLinesVisibility = DataGridGridLinesVisibility.Horizontal;
        grid.RowHeight = 33;
        grid.ColumnHeaderHeight = 34;
        ThemeBrush.Bind(grid, BorderBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(grid, BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(grid, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(grid, DataGrid.RowBackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(grid, DataGrid.AlternatingRowBackgroundProperty, "KanhaiTableAltRowBrush");
        ThemeBrush.Bind(grid, DataGrid.HorizontalGridLinesBrushProperty, "KanhaiBorderBrush");

        var headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 5)));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
        headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("KanhaiTableHeaderBrush")));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("KanhaiTextBrush")));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("KanhaiBorderBrush")));
        grid.ColumnHeaderStyle = headerStyle;

        var cellStyle = new Style(typeof(DataGridCell));
        cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 0, 8, 0)));
        cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        cellStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        var selectedTrigger = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("KanhaiSelectionBgBrush")));
        selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("KanhaiTextBrush")));
        cellStyle.Triggers.Add(selectedTrigger);
        grid.CellStyle = cellStyle;
    }

    private void AddConnection(Grid root)
    {
        // 主页面顶部「弹幕观海台」常驻主控卡：3 行极简紧凑排布，绝不挤压下方页签区
        var deck = ClassicalCard(padding: new Thickness(14, 10, 14, 9), margin: new Thickness(0, 0, 0, 8), elevated: true);
        root.Children.Add(deck);

        var body = new StackPanel();
        deck.Child = body;

        // 第 1 行：左侧标题，右侧字幕/设置/帮助/刷新直达
        var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        body.Children.Add(headerGrid);

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var sealBar = new Border
        {
            Width = 3.5, Height = 16, CornerRadius = new CornerRadius(2),
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center
        };
        ThemeBrush.Bind(sealBar, Border.BackgroundProperty, "KanhaiAccentBrush");
        titleStack.Children.Add(sealBar);
        var roomHeading = new TextBlock
        {
            Text = "弹幕观海台", FontSize = 15, FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center
        };
        ThemeBrush.Bind(roomHeading, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        titleStack.Children.Add(roomHeading);
        headerGrid.Children.Add(titleStack);

        var rightTools = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(rightTools, 1);
        headerGrid.Children.Add(rightTools);

        CompactButton(_overlayButton, CompactRole.Secondary);
        _overlayButton.Margin = new Thickness(0, 0, 6, 0);
        _overlayButton.Click += (_, _) => ToggleOverlay();
        rightTools.Children.Add(_overlayButton);

        CompactInput(_overlayMode);
        _overlayMode.Width = 132;
        _overlayMode.Margin = new Thickness(0, 0, 6, 0);
        _overlayMode.ItemsSource = new[] { "桌面透明悬浮", "直播姬透明捕获", "直播姬实底捕获" };
        _overlayMode.SelectedItem = _settings.Overlay.Mode;
        _overlayMode.SelectionChanged += (_, _) => OverlayModeChanged();
        rightTools.Children.Add(_overlayMode);

        CompactButton(_settingsButton, CompactRole.Secondary);
        _settingsButton.Margin = new Thickness(0, 0, 4, 0);
        _settingsButton.Click += (_, _) => EditSettings();
        rightTools.Children.Add(_settingsButton);

        var helpButton = new Button { Content = "ⓘ", ToolTip = "查看命令格式", Margin = new Thickness(2, 0, 0, 0) };
        CompactButton(helpButton, CompactRole.Ghost, icon: true);
        helpButton.Width = 30;
        helpButton.Click += (_, _) => ShowCommandHelp?.Invoke();
        rightTools.Children.Add(helpButton);

        var refreshButton = new Button { Content = "⟳", ToolTip = "刷新弹幕页", Margin = new Thickness(2, 0, 0, 0) };
        CompactButton(refreshButton, CompactRole.Ghost, icon: true);
        refreshButton.Width = 30;
        refreshButton.Click += (_, _) => RefreshPage?.Invoke();
        rightTools.Children.Add(refreshButton);

        // 第 2 行：直播间连接 + 游戏进程（单行整齐排列）
        var connectRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        body.Children.Add(connectRow);

        _platform.ItemsSource = new[] { "B站（扫码登录）", "抖音" };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_platform, "DanmakuPlatform");
        System.Windows.Automation.AutomationProperties.SetName(_platform, "直播平台");
        _platform.Margin = new Thickness(0, 0, 6, 4);
        connectRow.Children.Add(_platform);
        _platform.SelectionChanged += async (_, _) =>
        {
            if ((!IsWebLogin && _biliWeb is not null) || (!IsDouyin && _douyin is not null))
                await StopAsync(preserveStatus: true);
            _room.ToolTip = IsDouyin ? "抖音直播间号或 live.douyin.com 链接"
                : "B 站直播间数字房间号或 https://live.bilibili.com/ 房间链接";
            _connect.Content = IsDouyin ? "连接直播间" : "扫码并连接";
            _status.Text = IsDouyin ? "请只连接本人或已获授权的直播间。抖音新弹幕会按当前开关直接加兵、加钱、加粮。"
                : "请输入本人或已获授权的 B 站直播间，在官方网页扫码后自动接收。";
            UpdateOverlayHeader();
        };
        _platform.SelectedIndex = 0;
        CompactInput(_platform);
        CompactInput(_room);
        _room.Width = 175;
        _room.Margin = new Thickness(0, 0, 6, 4);
        connectRow.Children.Add(_room);

        _connect.Margin = new Thickness(0, 0, 6, 4);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_connect, "DanmakuConnect");
        _disconnect.Margin = new Thickness(0, 0, 6, 4);
        CompactButton(_connect, CompactRole.Primary);
        CompactButton(_disconnect, CompactRole.Danger);
        connectRow.Children.Add(_connect);
        connectRow.Children.Add(_disconnect);

        _webRetry.Margin = new Thickness(0, 0, 6, 4);
        CompactButton(_webRetry, CompactRole.Secondary);
        _webRetry.Click += (_, _) => _biliWeb?.Retry();
        connectRow.Children.Add(_webRetry);

        _douyinRoom.Margin = new Thickness(0, 0, 10, 4);
        System.Windows.Automation.AutomationProperties.SetAutomationId(_douyinRoom, "DanmakuDouyinRoom");
        CompactButton(_douyinRoom, CompactRole.Secondary);
        _douyinRoom.Click += (_, _) =>
        {
            _douyin?.ToggleRoomVisibility();
            UpdateDouyinRoomButton();
        };
        connectRow.Children.Add(_douyinRoom);

        var gameLabel = new TextBlock
        {
            Text = "游戏进程", FontSize = 12.5, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 4)
        };
        ThemeBrush.Bind(gameLabel, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        connectRow.Children.Add(gameLabel);
        CompactInput(_games);
        _games.Width = 170;
        _games.Margin = new Thickness(0, 0, 4, 4);
        connectRow.Children.Add(_games);
        var refreshGames = new Button { Content = "刷新", Margin = new Thickness(0, 0, 0, 4) };
        CompactButton(refreshGames, CompactRole.Ghost);
        refreshGames.Click += (_, _) => RefreshGames();
        connectRow.Children.Add(refreshGames);

        _connect.Click += async (_, _) => await ConnectAsync();
        _disconnect.Click += async (_, _) => await DisconnectAsync();
        _room.KeyDown += async (_, eventArgs) =>
        {
            if (eventArgs.Key == System.Windows.Input.Key.Return && _connect.IsEnabled)
                await ConnectAsync();
        };

        // 细线分隔
        var divider = new Border { Height = 1, Margin = new Thickness(0, 2, 0, 7) };
        ThemeBrush.Bind(divider, Border.BackgroundProperty, "KanhaiBorderBrush");
        body.Children.Add(divider);

        // 第 3 行：5 项核心功能总开关（单行平铺）
        var featureRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 5) };
        body.Children.Add(featureRow);
        foreach (var (key, label) in FeatureLabels)
        {
            var box = new CheckBox
            {
                Content = label, IsChecked = BiliTargets.Feature(_settings.Features, key),
                Margin = new Thickness(0, 0, 18, 2), VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5
            };
            box.Checked += (_, _) => FeatureChanged(key, true);
            box.Unchecked += (_, _) => FeatureChanged(key, false);
            _featureBoxes[key] = box;
            featureRow.Children.Add(box);
        }

        // 第 4 行：上下两行静谧状态提示（绝不横向互相挤压）
        _status.FontSize = 11.5;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.Margin = new Thickness(0, 1, 0, 0);
        ThemeBrush.Bind(_status, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        body.Children.Add(_status);

        _gameStatus.FontSize = 11.5;
        _gameStatus.TextWrapping = TextWrapping.Wrap;
        _gameStatus.Margin = new Thickness(0, 2, 0, 0);
        ThemeBrush.Bind(_gameStatus, TextBlock.ForegroundProperty, "KanhaiTealBrush");
        body.Children.Add(_gameStatus);
    }

    private void AddMessagesTab(TabControl tabs)
    {
        var messagesTab = new TabItem { Header = "弹幕消息" };
        tabs.Items.Add(messagesTab);
        var messagesGrid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        messagesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        messagesGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        messagesGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        messagesTab.Content = messagesGrid;

        // 顶部单行融合工具条：筛选 + 清空/导出 + 本地指令快测（关键功能留在主页面）
        var barGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        messagesGrid.Children.Add(barGrid);

        var leftBar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        barGrid.Children.Add(leftBar);
        _count.VerticalAlignment = VerticalAlignment.Center;
        _count.FontWeight = FontWeights.SemiBold;
        ThemeBrush.Bind(_count, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        leftBar.Children.Add(_count);

        var filterLabel = new TextBlock
        {
            Text = "筛选", VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 6, 0), FontSize = 12.5
        };
        ThemeBrush.Bind(filterLabel, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        leftBar.Children.Add(filterLabel);
        CompactInput(_filter);
        _filter.Width = 170;
        leftBar.Children.Add(_filter);
        _filter.TextChanged += (_, _) => RefreshFiltered();

        var clear = new Button { Content = "清空", Margin = new Thickness(6, 0, 0, 0) };
        CompactButton(clear, CompactRole.Ghost);
        clear.Click += (_, _) => ClearMessages();
        leftBar.Children.Add(clear);

        var export = new Button { Content = "导出 CSV", Margin = new Thickness(4, 0, 0, 0) };
        CompactButton(export, CompactRole.Secondary);
        export.Click += (_, _) => ExportCsv();
        leftBar.Children.Add(export);

        // 右侧：本地指令快测
        var rightBar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(rightBar, 1);
        barGrid.Children.Add(rightBar);

        _testCommand = new TextBox
        {
            Width = 220, ToolTip = "输入弹幕指令测试（如 查询关系网：赵云、查询战绩：吕布）"
        };
        CompactInput(_testCommand);
        rightBar.Children.Add(_testCommand);

        var runTest = new Button { Content = "试查指令", Margin = new Thickness(6, 0, 0, 0) };
        CompactButton(runTest, CompactRole.Primary);
        runTest.Click += (_, _) =>
        {
            string text = _testCommand.Text.Trim();
            if (text.Length == 0) return;
            _queryResult.Text = "本地测试：" + text;
            AppendLog("本地测试", text);
            _ = HandleCommandAsync(text);
        };
        rightBar.Children.Add(runTest);

        // 即时指令回执行
        _queryResult.Margin = new Thickness(2, 0, 2, 6);
        _queryResult.FontSize = 12.5;
        ThemeBrush.Bind(_queryResult, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        Grid.SetRow(_queryResult, 1);
        messagesGrid.Children.Add(_queryResult);

        AddMessageTable(messagesGrid);
    }

    private void AddMessageTable(Grid messagesGrid)
    {
        _table.ItemsSource = _feed.Visible;
        _count.SetBinding(TextBlock.TextProperty, new Binding(nameof(BiliViewModel.Summary)) { Source = _feed });
        _table.MinHeight = 180;
        StyleBiliDataGrid(_table);
        _table.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        Grid.SetRow(_table, 2);
        messagesGrid.Children.Add(_table);
        _table.Columns.Add(new DataGridTextColumn
        {
            Header = "接收时间", Binding = new Binding(nameof(DisplayMessage.Time)), Width = 155,
        });
        _table.Columns.Add(new DataGridTextColumn
        {
            Header = "观众", Binding = new Binding(nameof(DisplayMessage.User)), Width = 145,
        });
        _table.Columns.Add(new DataGridTextColumn
        {
            Header = "弹幕内容", Binding = new Binding(nameof(DisplayMessage.Text)),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 220,
        });
    }

    private void AddGameTab(TabControl tabs)
    {
        var gameTab = new TabItem { Header = "指令与冷却" };
        tabs.Items.Add(gameTab);
        var gameScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        gameTab.Content = gameScroll;
        var gameBody = new StackPanel { Margin = new Thickness(0, 12, 6, 10) };
        gameScroll.Content = gameBody;

        var cooldownCard = ClassicalCard();
        var cdBody = new StackPanel();
        cdBody.Children.Add(ClassicalHeading("城市冷却与资源规则", "游戏进程与 5 项功能开关已置顶于上方主控台，随时可见"));

        var utilityRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var showCooldowns = new Button { Content = "查看城市冷却", Margin = new Thickness(0, 0, 8, 4) };
        CompactButton(showCooldowns, CompactRole.Secondary);
        showCooldowns.Click += (_, _) => ShowCooldowns();
        utilityRow.Children.Add(showCooldowns);

        var adjustCooldown = new Button { Content = "调整数量与冷却", Margin = new Thickness(0, 0, 8, 4) };
        CompactButton(adjustCooldown, CompactRole.Primary);
        adjustCooldown.ToolTip = "分别调整加兵、加钱、加粮的数量和冷却秒数";
        System.Windows.Automation.AutomationProperties.SetAutomationId(adjustCooldown, "BiliAdjustCooldown");
        adjustCooldown.Click += (_, _) => EditSettings();
        utilityRow.Children.Add(adjustCooldown);

        var resetCooldowns = new Button { Content = "重置全部冷却", Margin = new Thickness(0, 0, 0, 4) };
        CompactButton(resetCooldowns, CompactRole.Danger);
        resetCooldowns.Click += (_, _) => ResetCooldowns();
        utilityRow.Children.Add(resetCooldowns);
        cdBody.Children.Add(utilityRow);

        var tips = new TextBlock
        {
            Text = "常用指令示例：查询战绩：赵云 · 查询五维：吕布 · 查询关系网：曹操 · 查询名次 · 增加兵力：洛阳 · 增加金钱：许昌 · 增加粮草：成都（完整指令表请点顶部 ⓘ 图标）。",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 10, 0, 0)
        };
        ThemeBrush.Bind(tips, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        cdBody.Children.Add(tips);

        cooldownCard.Child = cdBody;
        gameBody.Children.Add(cooldownCard);
    }

    private void AddOverlayTab(TabControl tabs)
    {
        var overlayTab = new TabItem { Header = "悬浮字幕" };
        tabs.Items.Add(overlayTab);
        var overlayBody = new StackPanel { Margin = new Thickness(0, 12, 6, 10) };
        overlayTab.Content = new ScrollViewer
        {
            Content = overlayBody,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        var card = ClassicalCard();
        var inner = new StackPanel();
        inner.Children.Add(ClassicalHeading("悬浮字幕外观与捕获说明", "字幕开关与捕获模式已常驻顶部主控台右侧"));
        var overlayDesc = new TextBlock
        {
            Text = "• 桌面透明悬浮：直接悬浮在桌面或全屏窗口上方，适合本机观海。\n• 直播姬透明捕获：支持 OBS / 直播姬窗口透明采集，不遮挡游戏画面。\n• 直播姬实底捕获：提供纯色底背景，便于色度键或固定区域裁切。\n• 竖向长条布局、字体字号、颜色、停留时间与补充规则均可在「功能设置」中精细调整。",
            TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 22, Margin = new Thickness(0, 2, 0, 12)
        };
        ThemeBrush.Bind(overlayDesc, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        inner.Children.Add(overlayDesc);

        var openSettings = new Button { Content = "打开完整字幕与规则设置", HorizontalAlignment = HorizontalAlignment.Left };
        CompactButton(openSettings, CompactRole.Primary);
        openSettings.Click += (_, _) => EditSettings();
        inner.Children.Add(openSettings);

        card.Child = inner;
        overlayBody.Children.Add(card);
    }

    private void AddLogTab(TabControl tabs)
    {
        var logTab = new TabItem { Header = "运行日志" };
        tabs.Items.Add(logTab);
        var card = ClassicalCard(margin: new Thickness(0, 10, 0, 0));
        logTab.Content = card;

        var logGrid = new Grid();
        logGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        logGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        card.Child = logGrid;

        var headGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        logGrid.Children.Add(headGrid);

        headGrid.Children.Add(ClassicalHeading("运行日志与启动自检", margin: new Thickness(0)));

        var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(actions, 1);
        headGrid.Children.Add(actions);

        var recheck = new Button { Content = "重新自检", Margin = new Thickness(0, 0, 6, 0) };
        CompactButton(recheck, CompactRole.Secondary);
        recheck.Click += async (_, _) => await RunSelfChecksAsync();
        actions.Children.Add(recheck);

        var openLogs = new Button { Content = "日志目录", Margin = new Thickness(0, 0, 6, 0) };
        CompactButton(openLogs, CompactRole.Secondary);
        openLogs.Click += (_, _) => OpenLogDirectory();
        actions.Children.Add(openLogs);

        var clearLog = new Button { Content = "清空日志" };
        CompactButton(clearLog, CompactRole.Ghost);
        clearLog.Click += (_, _) => { _logLines.Clear(); _log.Text = ""; };
        actions.Children.Add(clearLog);

        _log.Height = double.NaN;
        _log.MinHeight = 180;
        _log.Padding = new Thickness(10, 8, 10, 8);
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
            Text = title, FontSize = 15, FontWeight = FontWeights.Bold,
            Margin = margin ?? new Thickness(0),
        };
        ThemeBrush.Bind(block, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        return block;
    }
}
