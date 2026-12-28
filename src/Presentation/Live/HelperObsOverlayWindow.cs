using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Brushes = System.Windows.Media.Brushes;
using Button = System.Windows.Controls.Button;
using ContextMenu = System.Windows.Controls.ContextMenu;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using MenuItem = System.Windows.Controls.MenuItem;
using Orientation = System.Windows.Controls.Orientation;

namespace LiKanhaiTools;

internal sealed class HelperObsOverlayWindow : Window
{
    internal sealed record DeathOverlayItem(string Name, int Leadership, int Strength, bool Notable);
    internal sealed record PowerOverlayItem(int Rank, string Name, int Count, int Maximum);

    private readonly bool _deaths;
    private readonly TextBlock _stateText = new() { FontSize = 11, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _kpiLine = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel _rows = new();
    private readonly Border _shell;
    private bool _translucent;

    internal HelperObsOverlayWindow(
        bool deaths,
        double initialWidth,
        double initialOpacity,
        bool initialTopmost,
        Action onStart,
        Action onStop,
        Action onClear,
        Action<double, double, bool> onLayoutChanged)
    {
        _deaths = deaths;
        Title = deaths ? "OBS 浮窗 · 名将死亡统计" : "OBS 浮窗 · 势力武将 Top 10";
        Width = Math.Clamp(initialWidth, 240, 760);
        Height = deaths ? 360 : 410;
        MinWidth = 240;
        MinHeight = 200;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        Topmost = initialTopmost;
        ShowInTaskbar = true;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        _translucent = initialOpacity < 0.98;
        Opacity = Math.Clamp(initialOpacity, 0.45, 1.0);

        _shell = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1.5),
            Padding = new Thickness(12, 10, 12, 12)
        };
        ThemeBrush.Bind(_shell, Border.BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(_shell, Border.BorderBrushProperty, "KanhaiBorderActiveBrush");

        var root = new DockPanel { LastChildFill = true };

        // 顶部极简标题条（支持拖拽）
        var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var titleBlock = new TextBlock
        {
            Text = deaths ? "名将死亡统计" : "势力武将 Top 10",
            FontSize = 14, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 8, 0)
        };
        ThemeBrush.Bind(titleBlock, TextBlock.ForegroundProperty, "KanhaiAccentBrush");
        ThemeBrush.Bind(_stateText, TextBlock.ForegroundProperty, "KanhaiTealBrush");
        _stateText.Text = "等待统计";
        _stateText.VerticalAlignment = VerticalAlignment.Center;
        titleStack.Children.Add(titleBlock);
        titleStack.Children.Add(_stateText);
        head.Children.Add(titleStack);

        var closeBtn = new Button
        {
            Content = "✕", Width = 24, Height = 24, Padding = new Thickness(0), MinHeight = 24, FontSize = 11
        };
        ThemeBrush.ApplyStyle(closeBtn, "KanhaiGhostButton");
        closeBtn.Click += (_, _) => Close();
        Grid.SetColumn(closeBtn, 1);
        head.Children.Add(closeBtn);

        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        if (deaths)
        {
            ThemeBrush.Bind(_kpiLine, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
            _kpiLine.Text = "现有 — · 死亡 — · 名将 —";
            DockPanel.SetDock(_kpiLine, Dock.Top);
            root.Children.Add(_kpiLine);
        }

        var footerHint = new TextBlock
        {
            Text = "右键菜单可调宽度 / 半透明 / 置顶 / 启停",
            FontSize = 10.5, Margin = new Thickness(0, 8, 0, 0)
        };
        ThemeBrush.Bind(footerHint, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
        DockPanel.SetDock(footerHint, Dock.Bottom);
        root.Children.Add(footerHint);

        var scroll = new ScrollViewer
        {
            Content = _rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(scroll);

        _shell.Child = root;
        Content = _shell;

        // 拖动窗体
        MouseLeftButtonDown += (_, args) =>
        {
            if (args.ButtonState == MouseButtonState.Pressed) DragMove();
        };

        // 右键菜单（完整还原并增强原 V1.06 右键操作）
        var menu = new ContextMenu();
        menu.Items.Add(MakeItem("开始统计", onStart));
        menu.Items.Add(MakeItem("停止统计", onStop));
        menu.Items.Add(MakeItem("清除显示", onClear));
        menu.Items.Add(new Separator());
        foreach (int presetWidth in new[] { 280, 334, 420, 520 })
        {
            int w = presetWidth;
            menu.Items.Add(MakeItem($"窗体宽度：{w} px", () =>
            {
                Width = w;
                onLayoutChanged(Width, Opacity, Topmost);
            }));
        }
        menu.Items.Add(new Separator());
        var opacityItem = new MenuItem { Header = "半透明背景", IsCheckable = true, IsChecked = _translucent };
        opacityItem.Click += (_, _) =>
        {
            _translucent = opacityItem.IsChecked;
            Opacity = _translucent ? 0.82 : 1.0;
            onLayoutChanged(Width, Opacity, Topmost);
        };
        menu.Items.Add(opacityItem);

        var topItem = new MenuItem { Header = "窗口置顶", IsCheckable = true, IsChecked = Topmost };
        topItem.Click += (_, _) =>
        {
            Topmost = topItem.IsChecked;
            onLayoutChanged(Width, Opacity, Topmost);
        };
        menu.Items.Add(topItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("关闭浮窗", Close));
        ContextMenu = menu;

        SizeChanged += (_, _) => onLayoutChanged(Width, Opacity, Topmost);
    }

    internal void SetRunning(bool running)
    {
        _stateText.Text = running ? "● 统计中" : "○ 已暂停";
        ThemeBrush.Bind(_stateText, TextBlock.ForegroundProperty, running ? "KanhaiTealBrush" : "KanhaiTextMutedBrush");
    }

    internal void UpdateDeaths(int alive, int dead, int notableCount, IReadOnlyList<DeathOverlayItem> items)
    {
        if (!_deaths) return;
        _kpiLine.Text = $"现有 {alive} · 死亡 {dead} · 名将 {notableCount}";
        _rows.Children.Clear();
        var shown = items.Where(x => x.Notable).ToArray();
        if (shown.Length == 0)
        {
            var empty = new TextBlock { Text = "暂无达到阈值的名将死亡记录", FontSize = 12 };
            ThemeBrush.Bind(empty, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
            _rows.Children.Add(empty);
            return;
        }
        foreach (var item in shown)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock { Text = item.Name, FontSize = 13, FontWeight = FontWeights.SemiBold };
            ThemeBrush.Bind(name, TextBlock.ForegroundProperty, "KanhaiTextBrush");
            row.Children.Add(name);

            var stats = new TextBlock { Text = $"统 {item.Leadership} · 武 {item.Strength}", FontSize = 12 };
            ThemeBrush.Bind(stats, TextBlock.ForegroundProperty, "KanhaiDangerBrush");
            Grid.SetColumn(stats, 1);
            row.Children.Add(stats);

            _rows.Children.Add(row);
        }
    }

    internal void UpdatePowers(IReadOnlyList<PowerOverlayItem> items)
    {
        if (_deaths) return;
        _rows.Children.Clear();
        if (items.Count == 0)
        {
            var empty = new TextBlock { Text = "暂无势力数据", FontSize = 12 };
            ThemeBrush.Bind(empty, TextBlock.ForegroundProperty, "KanhaiTextMutedBrush");
            _rows.Children.Add(empty);
            return;
        }
        foreach (var item in items)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 7) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

            var rank = new TextBlock
            {
                Text = item.Rank.ToString(), FontSize = 11.5, FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            };
            ThemeBrush.Bind(rank, TextBlock.ForegroundProperty, item.Rank <= 3 ? "KanhaiAccentBrush" : "KanhaiTextMutedBrush");
            row.Children.Add(rank);

            var name = new TextBlock
            {
                Text = item.Name, FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            ThemeBrush.Bind(name, TextBlock.ForegroundProperty, "KanhaiTextBrush");
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var track = new Border { Height = 11, CornerRadius = new CornerRadius(5.5), VerticalAlignment = VerticalAlignment.Center };
            ThemeBrush.Bind(track, Border.BackgroundProperty, "KanhaiSubtleBgBrush");
            var barGrid = new Grid();
            double ratio = item.Maximum <= 0 ? 0 : Math.Clamp((double)item.Count / item.Maximum, 0.05, 1.0);
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1.0 - ratio), GridUnitType.Star) });
            var fill = new Border { CornerRadius = new CornerRadius(5.5) };
            ThemeBrush.Bind(fill, Border.BackgroundProperty, "KanhaiAccentBrush");
            barGrid.Children.Add(fill);
            track.Child = barGrid;
            Grid.SetColumn(track, 2);
            row.Children.Add(track);

            var count = new TextBlock
            {
                Text = $"{item.Count}", FontSize = 12.5, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center
            };
            ThemeBrush.Bind(count, TextBlock.ForegroundProperty, "KanhaiTextBrush");
            Grid.SetColumn(count, 3);
            row.Children.Add(count);

            _rows.Children.Add(row);
        }
    }

    private static MenuItem MakeItem(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }
}
