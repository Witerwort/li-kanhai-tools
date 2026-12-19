using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;
using Binding = System.Windows.Data.Binding;

namespace LiKanhaiTools;

internal sealed class EntertainmentPage : UserControl
{
    private sealed record Feature(string Title, string Description, string ActionLabel,
        Func<NativeGameReader, int?, FeatureResult> Apply, Func<FrameworkElement>? CreateOptions = null);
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

    public EntertainmentPage(Func<string> configuredGameExe) : this(configuredGameExe, DesktopServices.CreateLive()) { }

    internal EntertainmentPage(Func<string> configuredGameExe, ILiveSession<LiKanhaiTools.Native.Game.NativeGameReader> session)
    {
        commands = new(session, busy =>
        {
            if (busy) ClearReport();
            foreach (var button in featureButtons) button.IsEnabled = !busy;
            distance.IsEnabled = !busy;
        }, message => { ClearReport(); ShowResult(message); });
        IsVisibleChanged += (_, _) => { if (!IsVisible) InvalidateReport(); };
        Unloaded += (_, _) => InvalidateReport();
        this.configuredGameExe = configuredGameExe;
        var cards = new StackPanel();
        cards.Children.Add(new TextBlock
        {
            Text = "先载入目标存档并停在战局地图，操作完成后回游戏存档。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 2, 12)
        });
        var features = new Feature[]
        {
            new("人物关系", "亲爱和厌恶各最多 8 人，保留已有关系。未登场武将照常分配，死亡与异族武将跳过。新增人选排除异族，并从当前年份列传可显示的武将中抽取。",
                "随机补满亲爱和厌恶", FillRelationships, CreateRelationshipOptions)
        };
        foreach (var feature in features) cards.Children.Add(CreateCard(feature));
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition());
        layout.Children.Add(new ScrollViewer { Content = cards, MaxHeight = 290, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var filters = new WrapPanel { Margin = new Thickness(0, 12, 0, 10) };
        filters.Children.Add(new TextBlock { Text = "被亲爱／被厌恶名单", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        filters.Children.Add(search);
        search.ToolTip = "搜索武将编号、姓名、城市，以及名单中的武将";
        System.Windows.Automation.AutomationProperties.SetName(search, "搜索人物关系名单");
        filters.Children.Add(count);
        filters.Children.Add(new TextBlock { Text = "点击人数列标题可升序或降序排列", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetRow(filters, 1);
        layout.Children.Add(filters);

        ConfigureReport(layout);
        search.TextChanged += (_, _) => { commands.Invalidate(); reportView?.Refresh(); UpdateCount(); };
        Content = new Border
        {
            Background = System.Windows.Media.Brushes.White, CornerRadius = new CornerRadius(15),
            Padding = new Thickness(18, 14, 18, 14), Child = layout
        };
    }

    private void ConfigureReport(Grid layout)
    {
        AddColumn("编号", "Id", 65);
        AddColumn("武将", "Name", 100);
        AddColumn("所在位置", "City", 90);
        AddColumn("状态", "State", 70);
        AddColumn("被亲爱人数", "LikedCount", 100);
        AddColumn("被谁亲爱（完整名单）", "LikedBy", 320, wrap: true);
        AddColumn("被厌恶人数", "DislikedCount", 100);
        AddColumn("被谁厌恶（完整名单）", "DislikedBy", 320, wrap: true);
        report.SetValue(VirtualizingPanel.ScrollUnitProperty, ScrollUnit.Pixel);
        Grid.SetRow(report, 2);
        layout.Children.Add(report);
    }

    private Border CreateCard(Feature feature)
    {
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = feature.Title, FontSize = 18, FontWeight = FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text = feature.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 8) });
        if (feature.CreateOptions is not null) content.Children.Add(feature.CreateOptions());
        var actions = new WrapPanel();
        var button = new Button { Content = feature.ActionLabel, Margin = new Thickness(0, 0, 8, 0) };
        var refresh = new Button { Content = "读取当前关系表" };
        button.Click += async (_, _) => await RunAsync(feature.Apply, writable: true);
        refresh.Click += async (_, _) => await RunAsync((game, _) =>
            new FeatureResult("已读取当前战局的人物关系。", game.ReadOfficerRelationships().Rows), writable: false);
        featureButtons.Add(button);
        featureButtons.Add(refresh);
        actions.Children.Add(button);
        actions.Children.Add(refresh);
        content.Children.Add(actions);
        content.Children.Add(result);
        var card = new Border { Child = content, Padding = new Thickness(16) };
        card.SetResourceReference(StyleProperty, "FeatureCard");
        return card;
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
        var controls = new StackPanel();
        controls.Children.Add(options);
        controls.Children.Add(new TextBlock
        {
            Text = "同城为 0，相邻城市为 1。关隘按相邻城市计算，人数不足时保留空位。位置未知的武将仅在无限制时参与新增分配。",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
        });
        return controls;
    }

    private void InvalidateReport()
    {
        commands.Invalidate();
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

    private void AddColumn(string title, string property, double width, bool wrap = false)
    {
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.PaddingProperty, new Thickness(5)));
        if (wrap) style.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        report.Columns.Add(new DataGridTextColumn
        {
            Header = title, Binding = new Binding(property), SortMemberPath = property,
            Width = width, ElementStyle = style
        });
    }
}
