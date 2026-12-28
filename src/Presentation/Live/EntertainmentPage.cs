using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Binding = System.Windows.Data.Binding;

namespace LiKanhaiTools;

internal sealed partial class EntertainmentPage : UserControl
{
    private sealed record FeatureResult(string Message, IReadOnlyList<NativeGameReader.RelationshipReportRow>? Rows = null);
    private readonly Func<string> configuredGameExe;
    private readonly List<Button> featureButtons = [];
    private readonly Slider distance = new() { Minimum = 0, Maximum = 51, Value = 51, TickFrequency = 1, IsSnapToTickEnabled = true, MinWidth = 160 };
    private readonly TextBlock distanceLabel = new() { MinWidth = 100, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox search = new() { MinWidth = 220, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock count = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly DataGrid report = new()
    {
        AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
        EnableRowVirtualization = true, EnableColumnVirtualization = true,
        HeadersVisibility = DataGridHeadersVisibility.Column, FrozenColumnCount = 2,
        SelectionMode = DataGridSelectionMode.Single, RowHeight = double.NaN
    };
    private ICollectionView? reportView;

    private readonly LiveCommands<NativeGameReader> commands;
    private readonly TextBlock result = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };

    public EntertainmentPage(Func<string> configuredGameExe) : this(configuredGameExe, DesktopServices.CreateLive(), null) { }

    internal EntertainmentPage(Func<string> configuredGameExe, ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> session,
        Action? openHelper106 = null)
    {
        commands = new(session, busy =>
        {
            if (busy) { ClearReport(); _feedback.Text = ""; }
            foreach (var button in featureButtons) button.IsEnabled = !busy;
            distance.IsEnabled = !busy;
            _randomControls.IsEnabled = !busy;
            search.IsEnabled = !busy || !_randomizing;
        }, message =>
        {
            ClearReport();
            if (_randomizing) _feedback.Text = message;
            else ShowResult(message);
        });
        IsVisibleChanged += (_, _) => { if (!IsVisible) InvalidateReport(); };
        Unloaded += (_, _) => InvalidateReport();
        this.configuredGameExe = configuredGameExe;
        var cards = new StackPanel();
        var assistantRow = new StackPanel();
        var assistantHint = new TextBlock
        {
            Text = "集成原看海助手 V1.06 全部实时能力：看海设置、游戏设置、剧本设定、一键批量内心、变更/随机君主、3D 模型与名将死亡/势力情报实时看板。",
            TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 0, 0, 10)
        };
        ThemeBrush.Bind(assistantHint, TextBlock.ForegroundProperty, "KanhaiTextSecondaryBrush");
        var assistant = new Button { Content = "打开看海助手", HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        ThemeBrush.ApplyStyle(assistant, "KanhaiPrimaryButton");
        System.Windows.Automation.AutomationProperties.SetAutomationId(assistant, "Helper106Open");
        assistant.Click += (_, _) =>
        {
            if (openHelper106 is not null) { openHelper106(); return; }
            new Helper106Window(configuredGameExe, DesktopServices.CreateHelperLive())
            {
                Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner
            }.Show();
        };
        assistantRow.Children.Add(assistantHint);
        assistantRow.Children.Add(assistant);
        cards.Children.Add(Section("看海助手", assistantRow, true, "读取、观察及调整当前战局。"));
        cards.Children.Add(Section("人物全随机", CreateRandomControls(), true, RandomTip));
        cards.Children.Add(CreateRebirthSection());
        cards.Children.Add(Section("人物关系", CreateRelationships(), false, RelationTip));
        cards.Children.Add(Section("因果与复仇", KarmaCard(), false, ""));
        Content = new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private const string MapTip = "先载入目标存档并停在战局地图。操作完成后回游戏存档。";
    private const string RelationTip = MapTip + "\n亲爱、厌恶各最多 8 人，保留已有关系。未登场武将照常分配，跳过死亡与异族武将。\n新增人选排除异族，从当前年份列传可显示的武将中抽取。";

    private static T Hint<T>(T element, string text) where T : FrameworkElement
    {
        if (text.Length == 0) return element;
        element.ToolTip = text;
        ToolTipService.SetInitialShowDelay(element, 900);
        ToolTipService.SetBetweenShowDelay(element, 0);
        ToolTipService.SetShowDuration(element, 30000);
        return element;
    }

    private static Border Section(string title, FrameworkElement body, bool expanded, string description)
    {
        var section = Hint(new Expander
        {
            Header = title, IsExpanded = expanded, Content = body, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch,
            FontSize = 16, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 8, 12, 10),
            Background = System.Windows.Media.Brushes.Transparent
        }, description);
        body.SetValue(TextBlock.FontWeightProperty, FontWeights.Normal);
        body.SetValue(TextBlock.FontSizeProperty, 14.0);
        section.SetResourceReference(ForegroundProperty, "KanhaiTextBrush");
        var frame = new Border
        {
            Child = section, CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 5, 8, 6), Margin = new Thickness(2, 1, 3, 12),
            BorderThickness = new Thickness(4, 1, 1, 1)
        };
        ThemeBrush.Bind(frame, Border.BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(frame, Border.BorderBrushProperty, "KanhaiAccentBrush");
        return frame;
    }

    private Grid CreateRelationships()
    {
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(CreateRelationshipActions());

        var filters = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
        filters.Children.Add(new TextBlock { Text = "被亲爱／被厌恶名单", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(search);
        Hint(search, "搜索武将编号、姓名、城市，以及名单中的武将");
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索人物关系名单");
        filters.Children.Add(count);
        Hint(filters, "点击人数列标题可升序或降序排列。");
        Grid.SetRow(filters, 1);
        layout.Children.Add(filters);

        ConfigureReport(layout);
        search.TextChanged += (_, _) => { commands.Invalidate(); reportView?.Refresh(); UpdateCount(); };
        return layout;
    }

    private void ConfigureReport(Grid layout)
    {
        AddColumn(report, "编号", "Id", 68, 1);
        AddColumn(report, "武将", "Name", 76, 1.2);
        AddColumn(report, "所在位置", "City", 94, 1.35);
        AddColumn(report, "状态", "State", 68, 1);
        AddColumn(report, "被亲爱人数", "LikedCount", 110, 1.6);
        AddColumn(report, "被谁亲爱（完整名单）", "LikedBy", 184, 3.2);
        AddColumn(report, "被厌恶人数", "DislikedCount", 110, 1.6);
        AddColumn(report, "被谁厌恶（完整名单）", "DislikedBy", 184, 3.2);
        Hint(report, "点击人数列标题可升序或降序排列。");
        var viewport = ConfigureGrid(report, 380);
        Grid.SetRow(viewport, 2);
        layout.Children.Add(viewport);
    }

    private StackPanel CreateRelationshipActions()
    {
        var content = new StackPanel();
        content.Children.Add(CreateRelationshipOptions());
        var actions = new WrapPanel();
        var button = Hint(new Button { Content = "随机补满亲爱和厌恶", FontSize = 13, Margin = new Thickness(0, 0, 8, 0) }, RelationTip);
        var refresh = Hint(new Button { Content = "读取当前关系表", FontSize = 13 }, MapTip + "\n仅读取当前关系，不修改战局。");
        button.Click += async (_, _) => await RunAsync(FillRelationships, writable: true);
        refresh.Click += async (_, _) => await RunAsync((game, _) =>
            new FeatureResult("已读取当前战局的人物关系。", game.ReadOfficerRelationships().Rows), writable: false);
        featureButtons.Add(button);
        featureButtons.Add(refresh);
        actions.Children.Add(button);
        actions.Children.Add(refresh);
        content.Children.Add(actions);
        content.Children.Add(result);
        return content;
    }

    private FrameworkElement CreateRelationshipOptions()
    {
        var options = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        options.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        options.ColumnDefinitions.Add(new ColumnDefinition());
        options.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        options.Children.Add(new TextBlock { Text = "城市距离上限", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(distance, 1);
        options.Children.Add(distance);
        Grid.SetColumn(distanceLabel, 2);
        distanceLabel.Margin = new Thickness(12, 0, 0, 0);
        options.Children.Add(distanceLabel);
        void ShowDistance() => distanceLabel.Text = distance.Value >= 51 ? "无限制" : $"{(int)distance.Value} 城以内";
        distance.ValueChanged += (_, _) => ShowDistance();
        ShowDistance();
        return Hint(options, "同城为 0，相邻城市为 1。关隘按相邻城市计算，人数不足时保留空位。\n位置未知的武将仅在无限制时参与新增分配。");
    }

    private void InvalidateReport()
    {
        commands.Invalidate();
        _feedback.Text = "";
        ClearReport();
    }

    private void ClearReport()
    {
        reportView = null;
        report.ItemsSource = null;
        UpdateCount();
        result.Text = "";
        result.Visibility = Visibility.Collapsed;
    }

    private void ShowResult(string message)
    {
        result.Text = message;
        result.Visibility = Visibility.Visible;
    }

    private Task RunAsync(Func<NativeGameReader, int?, FeatureResult> apply, bool writable) =>
        commands.RelationshipsAsync(configuredGameExe, writable, distance.Value, apply, response =>
        {
            ShowResult(response.Message);
            if (response.Rows is null) return;
            reportView = CollectionViewSource.GetDefaultView(response.Rows);
            reportView.Filter = item => item is NativeGameReader.RelationshipReportRow row &&
                RelationshipReport.Matches(row.SearchText, search.Text);
            reportView.SortDescriptions.Clear();
            reportView.SortDescriptions.Add(new SortDescription("LikedCount", ListSortDirection.Descending));
            report.ItemsSource = reportView;
            UpdateCount();
        });

    private static FeatureResult FillRelationships(NativeGameReader game, int? selectedHops)
    {
        var result = game.FillOfficerRelationships(selectedHops);
        string message = $"已检查 {result.Officers} 名武将，更新 {result.Changed} 人。新增亲爱 {result.Likes} 条、厌恶 {result.Dislikes} 条。"
            + (result.Empty > 0 ? $"范围内人选不足，剩余 {result.Empty} 个空位。" : "")
            + (result.Hidden > 0 ? $"保留 {result.Hidden} 条列传可能隐藏的已有关系。" : "")
            + (result.Changed > 0 ? "请在游戏里存档。" : "");
        return new FeatureResult(message, result.Rows);
    }

    private void UpdateCount() => count.Text = reportView is null ? "" : $"共 {reportView.Cast<object>().Count()} 人";

    private static ScrollViewer ConfigureGrid(DataGrid grid, double maxHeight)
    {
        grid.MaxHeight = maxHeight;
        grid.RowHeight = double.NaN;
        grid.FontSize = 12;
        grid.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        grid.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        grid.SetValue(VirtualizingPanel.ScrollUnitProperty, ScrollUnit.Pixel);
        var header = new Style(typeof(DataGridColumnHeader), grid.TryFindResource(typeof(DataGridColumnHeader)) as Style);
        header.Setters.Add(new Setter(DataGridColumnHeader.PaddingProperty, new Thickness(8, 5, 5, 5)));
        header.Setters.Add(new Setter(DataGridColumnHeader.ForegroundProperty, new DynamicResourceExtension("KanhaiTextSecondaryBrush")));
        header.Setters.Add(new Setter(DataGridColumnHeader.BackgroundProperty, new DynamicResourceExtension("KanhaiTableHeaderBrush")));
        header.Setters.Add(new Setter(DataGridColumnHeader.FontSizeProperty, 12.0));
        header.Setters.Add(new Setter(DataGridColumnHeader.FontWeightProperty, FontWeights.SemiBold));
        header.Setters.Add(new Setter(DataGridColumnHeader.BorderThicknessProperty, new Thickness(0, 0, 1, 1)));
        header.Setters.Add(new Setter(DataGridColumnHeader.BorderBrushProperty, new DynamicResourceExtension("KanhaiBorderBrush")));
        grid.ColumnHeaderStyle = header;
        ThemeBrush.Bind(grid, BackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(grid, ForegroundProperty, "KanhaiTextBrush");
        ThemeBrush.Bind(grid, DataGrid.RowBackgroundProperty, "KanhaiCardBrush");
        ThemeBrush.Bind(grid, DataGrid.AlternatingRowBackgroundProperty, "KanhaiTableAltRowBrush");
        ThemeBrush.Bind(grid, DataGrid.HorizontalGridLinesBrushProperty, "KanhaiBorderBrush");

        // WPF 空表没有行可供计算横滚范围。此时只滚动表头，有数据后交还原生滚动与冻结列。
        var viewport = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = grid };
        void Adapt()
        {
            double minimum = grid.Columns.Sum(c => c.Width.IsStar ? c.MinWidth : Math.Max(c.MinWidth, c.ActualWidth));
            viewport.HorizontalScrollBarVisibility = !grid.HasItems && viewport.ActualWidth < minimum
                ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        }
        viewport.SizeChanged += (_, _) => Adapt();
        grid.ItemContainerGenerator.ItemsChanged += (_, _) => Adapt();
        return viewport;
    }

    // 表头与排序标记始终有空间。剩余宽度按内容类型分配，空表和短行也沿用同一布局。
    private static void AddColumn(DataGrid grid, string title, string property, double minimum, double weight, Action<Style>? customize = null)
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(3, 2, 3, 2)));
        style.Setters.Add(new Setter(TextBlock.FontSizeProperty, 12.0));
        style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        style.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
        customize?.Invoke(style);
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(property), SortMemberPath = property,
            MinWidth = minimum, Width = new DataGridLength(weight, DataGridLengthUnitType.Star),
            ElementStyle = style
        });
    }
}
