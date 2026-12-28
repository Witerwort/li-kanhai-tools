using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using LiKanhaiTools.Native.Game;
using static LiKanhaiTools.Native.Game.NativeGameReader;
using Binding = System.Windows.Data.Binding;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MessageBox = System.Windows.MessageBox;
using Orientation = System.Windows.Controls.Orientation;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace LiKanhaiTools;

internal sealed class Helper106Window : Window
{
    private readonly Helper106Page _page;

    internal Helper106Window(Func<string> gamePath, ILiveSession<NativeGameReader> session, Action? openLiveEditor = null)
    {
        Title = "看海助手 · 栗子看海工具";
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "Helper106Window");
        Width = 1140;
        Height = 760;
        MinWidth = 860;
        MinHeight = 600;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        ThemeBrush.ThemeWindow(this);

        _page = new Helper106Page(gamePath, session, AppContext.BaseDirectory, openLiveEditor);
        Content = _page;
        Closing += (_, args) => args.Cancel = _page.IsWriting;
        Closed += (_, _) => _page.Close();
    }
}

internal sealed partial class Helper106Page : UserControl
{
    private readonly Func<string> _gamePath;
    private readonly string _baseDirectory;
    private readonly Action? _openLiveEditor;
    private readonly LiveCommands<NativeGameReader> _commands;
    private readonly Grid _bodyHost = new();
    private readonly StackPanel _navBar = new() { Orientation = Orientation.Horizontal };
    private readonly List<(string Key, Button Button, FrameworkElement Content)> _views = [];
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
    private readonly TextBlock _gameBadgeText = new() { FontSize = 12, FontWeight = FontWeights.SemiBold };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private Helper106Prefs _prefs;
    private HelperSnapshot? _snapshot;
    private string? _snapshotPath;
    private bool _writing;
    private bool _suppressErrorClear;
    private string _activeView = "规则";

    internal bool IsWriting => _writing;

    internal Helper106Page(Func<string> gamePath, ILiveSession<NativeGameReader> session,
        string? baseDirectory = null, Action? openLiveEditor = null)
    {
        _gamePath = gamePath;
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory;
        _openLiveEditor = openLiveEditor;
        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "Helper106Page");
        ThemeBrush.Bind(this, Control.ForegroundProperty, "KanhaiTextBrush");

        try { _prefs = Helper106Preferences.Load(_baseDirectory); }
        catch { _prefs = new Helper106Prefs(); }
        _threshold.Text = _prefs.DeathThreshold.ToString();

        _commands = new(session, busy => _bodyHost.IsEnabled = !busy, message =>
        {
            if (!_suppressErrorClear)
            {
                StopTracking();
                ClearData();
            }
            SetStatus(message);
        });

        var root = new DockPanel { Margin = new Thickness(4, 0, 4, 0), LastChildFill = true };

        var topArea = BuildTopBar();
        DockPanel.SetDock(topArea, Dock.Top);
        root.Children.Add(topArea);

        var footer = BuildFooter();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        root.Children.Add(_bodyHost);
        Content = root;

        RegisterView("规则", "看海与规则", RulesWorkspace(), "Helper106Tab1");
        RegisterView("内心", "一键内心", HeartTab(), "Helper106Tab2");
        RegisterView("君主", "君主与模型", RulerAndModelWorkspace(), "Helper106Tab3");
        RegisterView("看板", "实时看板 & OBS", LiveDashboardWorkspace(), "Helper106Tab4");
        RegisterView("关于", "关于", AboutTab(), "Helper106Tab5", subtle: true);

        SelectView("规则");
        RefreshGameBadge();
        SetStatus("正在准备看海规则，启动游戏后自动同步实时值。");

        _timer.Tick += async (_, _) => await TrackAsync();
        PreviewKeyDown += FindNext;
        Loaded += async (_, _) =>
        {
            RefreshGameBadge();
            if (_activeView == "规则") await TryAutoLoadRulesAsync(quiet: true);
        };
        IsVisibleChanged += async (_, _) =>
        {
            if (IsVisible)
            {
                RefreshGameBadge();
                if (_activeView == "规则" && _settingsByGroup.Count == 0)
                    await TryAutoLoadRulesAsync(quiet: true);
            }
        };
    }

    internal void Close()
    {
        _commands.Invalidate();
        StopTracking();
        CloseOverlays();
    }

    private void SavePrefs()
    {
        try { Helper106Preferences.Save(_baseDirectory, _prefs); }
        catch (Exception ex) { SetStatus($"偏好保存失败（已保留原文件）：{ex.Message}"); }
    }

    private StackPanel BuildTopBar()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

        var head = new Grid { Margin = new Thickness(2, 0, 2, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { Text = "看海助手", FontSize = 22, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        ThemeBrush.Bind(title, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        left.Children.Add(title);

        _gameBadgeText.FontSize = 12;
        _gameBadgeText.FontWeight = FontWeights.Normal;
        _gameBadgeText.Margin = new Thickness(12, 2, 0, 0);
        _gameBadgeText.VerticalAlignment = VerticalAlignment.Center;
        left.Children.Add(_gameBadgeText);
        head.Children.Add(left);

        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var warn = new TextBlock { Text = "实时内存操作 · 改前建议暂停存档", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        ThemeBrush.Bind(warn, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        right.Children.Add(warn);
        Grid.SetColumn(right, 1);
        head.Children.Add(right);
        stack.Children.Add(head);

        var navBorder = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 6) };
        ThemeBrush.Bind(navBorder, Border.BorderBrushProperty, "KanhaiBorderBrush");
        var navGrid = new Grid();
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        navGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        navGrid.Children.Add(_navBar);
        _syncAllBtn = Action("刷新全部规则", async (_, _) => await TryAutoLoadRulesAsync(quiet: false), "KanhaiSecondaryButton", compact: true);
        Grid.SetColumn(_syncAllBtn, 1);
        navGrid.Children.Add(_syncAllBtn);
        navBorder.Child = navGrid;
        stack.Children.Add(navBorder);

        return stack;
    }

    private Button? _syncAllBtn;

    private Grid BuildFooter()
    {
        var grid = new Grid { Margin = new Thickness(2, 8, 2, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        ThemeBrush.Bind(_status, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        _status.FontSize = 12;
        grid.Children.Add(_status);

        var hint = new TextBlock
        {
            Text = "Ctrl+F 查找 · F3 下一项",
            FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0)
        };
        ThemeBrush.Bind(hint, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        Grid.SetColumn(hint, 1);
        grid.Children.Add(hint);

        return grid;
    }

    private void RegisterView(string key, string label, FrameworkElement content, string automationId, bool subtle = false)
    {
        var button = new Button
        {
            Content = label,
            Padding = new Thickness(14, 6, 14, 6),
            MinHeight = 32,
            Margin = new Thickness(subtle ? 12 : 0, 0, 6, 0),
            FontSize = 13,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        ThemeBrush.ApplyStyle(button, "KanhaiGhostButton");
        System.Windows.Automation.AutomationProperties.SetAutomationId(button, automationId);
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => SelectView(key);

        content.Visibility = Visibility.Collapsed;
        _navBar.Children.Add(button);
        _bodyHost.Children.Add(content);
        _views.Add((key, button, content));
    }

    private void SelectView(string key)
    {
        if (_activeView == key && _views.Any(v => v.Key == key && v.Content.Visibility == Visibility.Visible)) return;
        _commands.Invalidate();
        if (_activeView == "看板" && key != "看板") StopTracking();
        ClearData();
        _activeView = key;
        foreach (var (viewKey, button, content) in _views)
        {
            bool active = viewKey == key;
            content.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            ThemeBrush.ApplyStyle(button, active ? "KanhaiSecondaryButton" : "KanhaiGhostButton");
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            if (active) ThemeBrush.Bind(button, Control.ForegroundProperty, "KanhaiAccentBrush");
            else ThemeBrush.Bind(button, Control.ForegroundProperty, "KanhaiTextSecondaryBrush");
        }
        if (_syncAllBtn is not null) _syncAllBtn.Visibility = key == "规则" ? Visibility.Visible : Visibility.Collapsed;
        RefreshGameBadge();
        if (key == "规则") _ = TryAutoLoadRulesAsync(quiet: true);
        else SetStatus("请载入目标战局，点击当前页「读取」按钮获取实时数据。");
    }

    private void RefreshGameBadge()
    {
        string path = _gamePath();
        if (string.IsNullOrWhiteSpace(path))
        {
            ThemeBrush.Bind(_gameBadgeText, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
            _gameBadgeText.Text = "未配置游戏主程序";
            return;
        }
        ThemeBrush.Bind(_gameBadgeText, TextBlock.ForegroundProperty, "KanhaiTealBrush");
        _gameBadgeText.Text = $"● {System.IO.Path.GetFileName(path)}";
    }

    private void SetStatus(string message) => _status.Text = message;

    private async Task ReadRosterAsync(Action<HelperSnapshot> publish)
    {
        RefreshGameBadge();
        await _commands.ReadScopeAsync(_gamePath, game => game.LoadHelper106(), snapshot =>
        {
            _snapshot = snapshot;
            _snapshotPath = _gamePath();
            publish(snapshot);
        });
    }

    private async Task WriteAsync(HelperSnapshot snapshot, string question, Func<NativeGameReader, int> apply) =>
        await WriteForBattleAsync(snapshot.Battle, question, apply);

    private async Task WriteForBattleAsync(LiveBattle battle, string question, Func<NativeGameReader, int> apply)
    {
        await WriteGuardedAsync(question, game =>
        {
            var current = game.LoadHelper106().Battle;
            if (current != battle) throw new IOException("游戏或战局已变化，请重新读取。");
            return new SessionKey(current.ProcessId, $"{current.Root:X}:{current.ProcessStarted}", "Helper106");
        }, apply);
    }

    private async Task WriteGuardedAsync(string question, Func<NativeGameReader, SessionKey> prepare, Func<NativeGameReader, int> apply,
        Action? completed = null, string? expectedPath = null)
    {
        if (_commands.IsBusy) return;
        string path = _gamePath();
        if (string.IsNullOrWhiteSpace(path) || !string.Equals(path, expectedPath ?? _snapshotPath, StringComparison.OrdinalIgnoreCase))
        {
            ClearData();
            SetStatus("游戏主程序已变化，请重新读取。");
            return;
        }
        _writing = true;
        try
        {
            var owner = Window.GetWindow(this);
            await _commands.RandomizeAsync(_gamePath, prepare, _ =>
                (owner is not null
                    ? MessageBox.Show(owner, question, "确认修改游戏", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel)
                    : MessageBox.Show(question, "确认修改游戏", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel)) == MessageBoxResult.OK,
                (game, _) => apply(game), changed =>
                {
                    ClearData();
                    SetStatus($"已应用并回读校验，共修改 {changed} 项。需要继续操作时请重新读取。");
                    completed?.Invoke();
                }, key => key);
        }
        finally { _writing = false; }
    }

    private void ClearData()
    {
        _snapshot = null;
        _snapshotPath = null;
        _settingsByGroup.Clear();
        _heartGrid.ItemsSource = null;
        _heartCountBadge.Text = "未读取";
        _modelGrid.ItemsSource = null;
        _randomForces.ItemsSource = null;
        ClearRandomPreview();
        _rulerForce.ItemsSource = null;
        _successor.ItemsSource = null;
        ResetRulesDisplay();
        _deathGrid.ItemsSource = null;
        _forceGrid.ItemsSource = null;
        _kpiAlive.Text = "—";
        _kpiDead.Text = "—";
        _kpiNotable.Text = "—";
        _deathSummary.Text = "尚未开始统计";
        _forceSummary.Text = "尚未开始统计";
        _deathOverlay?.UpdateDeaths(0, 0, 0, []);
        _powerOverlay?.UpdatePowers([]);
    }

    private static Border CreateCard(Thickness? padding = null, Thickness? margin = null, double radius = 13, bool elevated = false)
    {
        var border = new Border
        {
            CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(1),
            Padding = padding ?? new Thickness(15, 13, 15, 13),
            Margin = margin ?? new Thickness(0, 0, 0, 12)
        };
        ThemeBrush.Bind(border, Border.BackgroundProperty, elevated ? "KanhaiCardElevatedBrush" : "KanhaiCardBrush");
        ThemeBrush.Bind(border, Border.BorderBrushProperty, "KanhaiBorderBrush");
        return border;
    }

    private static Grid CardHeader(string title, string subtitle, string? badgeText = null, string? badgeBg = null, string? badgeFg = null, UIElement? rightElement = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
        ThemeBrush.Bind(titleBlock, TextBlock.ForegroundProperty, "KanhaiTextBrush");
        titleRow.Children.Add(titleBlock);

        if (!string.IsNullOrWhiteSpace(badgeText))
        {
            var pill = new Border
            {
                CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 2),
                Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center
            };
            ThemeBrush.Bind(pill, Border.BackgroundProperty, badgeBg ?? "KanhaiTealSoftBrush");
            var pillText = new TextBlock { Text = badgeText, FontSize = 11, FontWeight = FontWeights.SemiBold };
            ThemeBrush.Bind(pillText, TextBlock.ForegroundProperty, badgeFg ?? "KanhaiTealBrush");
            pill.Child = pillText;
            titleRow.Children.Add(pill);
        }

        left.Children.Add(titleRow);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = new TextBlock
            {
                Text = subtitle, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0)
            };
            ThemeBrush.Bind(sub, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
            left.Children.Add(sub);
        }
        grid.Children.Add(left);

        if (rightElement is not null)
        {
            Grid.SetColumn(rightElement, 1);
            if (rightElement is FrameworkElement fe) fe.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(rightElement);
        }
        return grid;
    }

    private static Border WarningBanner(string text)
    {
        var banner = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 10)
        };
        ThemeBrush.Bind(banner, Border.BackgroundProperty, "KanhaiWarningBgBrush");
        ThemeBrush.Bind(banner, Border.BorderBrushProperty, "KanhaiWarningBorderBrush");
        var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        ThemeBrush.Bind(block, TextBlock.ForegroundProperty, "KanhaiWarningTextBrush");
        banner.Child = block;
        return banner;
    }

    private static TextBlock EmptyHint(string text)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = 12.5, Margin = new Thickness(2, 6, 2, 6), TextWrapping = TextWrapping.Wrap
        };
        ThemeBrush.Bind(block, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        return block;
    }

    private static FrameworkElement Scrolling(FrameworkElement content) => new ScrollViewer
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(0, 0, 4, 0)
    };

    private static WrapPanel Row(params UIElement[] controls)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var control in controls)
        {
            if (control is FrameworkElement element)
            {
                element.Margin = new Thickness(0, 0, 8, 4);
                element.VerticalAlignment = VerticalAlignment.Center;
            }
            row.Children.Add(control);
        }
        return row;
    }

    private static TextBlock Label(string text, bool muted = false)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        ThemeBrush.Bind(block, TextBlock.ForegroundProperty, muted ? "KanhaiTextSecondaryBrush" : "KanhaiTextBrush");
        return block;
    }

    private static Button Action(string label, RoutedEventHandler click, string style = "KanhaiSecondaryButton", bool compact = false)
    {
        var control = new Button { Content = label };
        ThemeBrush.ApplyStyle(control, style);
        if (compact)
        {
            control.MinHeight = 27;
            control.Padding = new Thickness(10, 3, 10, 3);
            control.FontSize = 12;
        }
        control.Click += click;
        return control;
    }

    private static TextBox Input(string text, double width = 84)
    {
        var box = new TextBox
        {
            Text = text, Width = width, MinHeight = 30,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 3, 8, 3)
        };
        ThemeBrush.Bind(box, Control.BackgroundProperty, "KanhaiInputBgBrush");
        ThemeBrush.Bind(box, Control.ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(box, Control.BorderBrushProperty, "KanhaiBorderBrush");
        return box;
    }

    private static ComboBox Choice(string[] choices, double width = 108)
    {
        var box = new ComboBox
        {
            ItemsSource = choices, Width = width, SelectedIndex = 0, MinHeight = 30,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ThemeBrush.Bind(box, Control.ForegroundProperty, "KanhaiTextBrush");
        return box;
    }

    private static DataGrid CreateDataGrid(params (string Title, string Property, double Width)[] columns)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = false, IsReadOnly = true,
            MinHeight = 160, Height = 260,
            EnableRowVirtualization = true, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeight = 30, ColumnHeaderHeight = 32,
            BorderThickness = new Thickness(1)
        };
        ThemeBrush.Bind(grid, Control.BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(grid, Control.ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(grid, Control.BorderBrushProperty, "KanhaiBorderBrush");
        ThemeBrush.Bind(grid, DataGrid.RowBackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(grid, DataGrid.AlternatingRowBackgroundProperty, "KanhaiTableAltRowBrush");
        ThemeBrush.Bind(grid, DataGrid.HorizontalGridLinesBrushProperty, "KanhaiBorderBrush");

        var headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("KanhaiTableHeaderBrush")));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("KanhaiTextBrush")));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new DynamicResourceExtension("KanhaiBorderBrush")));
        grid.ColumnHeaderStyle = headerStyle;

        var cellStyle = new Style(typeof(DataGridCell));
        cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 0, 6, 0)));
        cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        cellStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        var selectedTrigger = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
        selectedTrigger.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("KanhaiSelectionBgBrush")));
        selectedTrigger.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("KanhaiTextBrush")));
        cellStyle.Triggers.Add(selectedTrigger);
        grid.CellStyle = cellStyle;

        foreach (var (title, property, width) in columns)
            grid.Columns.Add(new DataGridTextColumn { Header = title, Binding = new Binding(property), Width = width });
        return grid;
    }

    private static FrameworkElement AboutTab()
    {
        var stack = new StackPanel();
        var card = CreateCard();
        var inner = new StackPanel();
        inner.Children.Add(CardHeader("关于看海助手", "已完整集成 S14PK看海助手 V1.06 全部实时能力，并适配栗子看海工具暖昼宣纸 / 墨夜深色双主题", "曲海 2.7 / 2.8"));
        inner.Children.Add(Label("• 功能参考 S14 看海助手 V1.06（2025-04-02，原作者 yxbv）。原助手说明列出的来源与致谢：一名one家、lang5239、zhaihouxi、阿尔傻斯、核武修改器、werrylee。", muted: true));
        inner.Children.Add(new Border { Height = 8 });
        inner.Children.Add(Label("• 适用范围：曲海 V2.7 与 V2.8 简中主程序（均为 1.0.8.0 基线）全部 9 项能力完整可用；写入前均做布局指纹校验与写后回读校验。", muted: true));
        inner.Children.Add(new Border { Height = 8 });
        inner.Children.Add(Label("• 实时看板与 OBS 浮窗：支持弹出独立极简浮窗（右键调宽、半透明、置顶），名将阈值与浮窗偏好自动保存至 features/helper106/settings.json。", muted: true));
        inner.Children.Add(new Border { Height = 8 });
        inner.Children.Add(Label("• 快捷键：武将列表使用 VAN 物理槽号；按 Ctrl+F 聚焦查找框，按 F3 定位下一条匹配武将。", muted: true));
        card.Child = inner;
        stack.Children.Add(card);
        return Scrolling(stack);
    }
}
