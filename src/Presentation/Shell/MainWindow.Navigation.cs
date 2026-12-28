using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiKanhaiTools.Native;

namespace LiKanhaiTools;

public partial class MainWindow
{
    private sealed record Route(FrameworkElement Host, System.Windows.Controls.Button Button);
    private readonly Route[] _routes;
    private const int ModelConnectionsIndex = 11;
    private const int CommentaryIndex = 12;
    private const int Helper106Index = 13;

    private Route[] CreateRoutes()
    {
        Route[] routes =
        [
            new(GamePage, GameNav), new(BiliPage, BiliNav), new(RecordPage, RecordNav),
            new(FormationPage, FormationNav), new(TacticPage, TacticNav),
            new(RegionIncomeHost, RegionIncomeNav), new(MapTerrainHost, MapTerrainNav),
            new(PersonalityHost, PersonalityNav), new(OfficerHost, OfficerNav),
            new(EntertainmentHost, EntertainmentNav), new(LiveOfficerHost, LiveOfficerNav),
            new(ModelConnectionsHost, ModelConnectionsNav), new(CommentaryHost, CommentaryNav),
            new(Helper106Host, Helper106Nav)
        ];
        if (routes.Length != PageCatalog.All.Count)
            throw new InvalidOperationException("导航与页面定义数量不一致。");
        return routes;
    }

    private void Navigate(int index)
    {
        if (index != ModelConnectionsIndex && ModelConnectionsHost.Visibility == Visibility.Visible)
            (ModelConnectionsHost.Content as ModelConnectionsPage)?.Deactivate();
        if (index != CommentaryIndex && CommentaryHost.Visibility == Visibility.Visible)
            (CommentaryHost.Content as CommentaryPage)?.Deactivate();
        var definition = _model.Navigate(index);
        for (int i = 0; i < _routes.Length; i++)
        {
            var route = _routes[i];
            route.Host.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            route.Button.Tag = i == index ? "Active" : null;
        }
        GamePageHeading.Visibility = definition.ShowHeading ? Visibility.Visible : Visibility.Collapsed;
        FrameworkElement page = _routes[index].Host;
        page.Opacity = 0;
        page.RenderTransform = new TranslateTransform(0, 10);
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        ((TranslateTransform)page.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(220)));
    }
    private void FormationNav_Click(object sender, RoutedEventArgs e)
    {
        FormationSlot.Content ??= new FormationEditorPage(new FormationViewModel(_services.Formations));
        Navigate(3);
    }

    private void TacticNav_Click(object sender, RoutedEventArgs e)
    {
        TacticSlot.Content ??= new TacticMakerPage(DataPath, new TacticViewModel(_services.Tactics));
        Navigate(4);
    }

    private void RegionIncomeNav_Click(object sender, RoutedEventArgs e)
    {
        RegionIncomeSlot.Content ??= new RegionIncomePage(DataPath, new RegionViewModel(_services.Regions));
        Navigate(5);
    }

    private void MapTerrainNav_Click(object sender, RoutedEventArgs e)
    {
        MapTerrainHost.Content ??= new MapTerrainPage(() => _root, _services.Map());
        Navigate(6);
    }

    private void PersonalityNav_Click(object sender, RoutedEventArgs e)
    {
        PersonalityHost.Content ??= new RosterPage(_rosterSource ??= new RosterSource(() => DataPath, () => _exe), officers: false);
        PublishEffects();
        Navigate(7);
    }

    private void OfficerNav_Click(object sender, RoutedEventArgs e)
    {
        OfficerHost.Content ??= new RosterPage(_rosterSource ??= new RosterSource(() => DataPath, () => _exe), officers: true);
        Navigate(8);
    }

    private void EntertainmentNav_Click(object sender, RoutedEventArgs e)
    {
        EntertainmentHost.Content ??= new EntertainmentPage(() => _exe, _services.Live, () => Helper106Nav_Click(this, new RoutedEventArgs()));
        Navigate(9);
    }

    private void LiveOfficerNav_Click(object sender, RoutedEventArgs e)
    {
        LiveOfficerHost.Content ??= new LiveOfficerPage(_services.Live);
        Navigate(10);
    }

    private void Helper106Nav_Click(object sender, RoutedEventArgs e)
    {
        Helper106Host.Content ??= new Helper106Page(() => _exe, DesktopServices.CreateHelperLive(),
            AppContext.BaseDirectory, () => LiveOfficerNav_Click(this, new RoutedEventArgs()));
        Navigate(Helper106Index);
    }

    private async void ModelConnectionsNav_Click(object sender, RoutedEventArgs e)
    {
        if (_closingPrograms) return;
        var page = ModelConnectionsHost.Content as ModelConnectionsPage ?? new ModelConnectionsPage(_services.ModelConnections);
        ModelConnectionsHost.Content = page;
        Navigate(ModelConnectionsIndex);
        await page.ActivateAsync();
    }

    private async void CommentaryNav_Click(object sender, RoutedEventArgs e)
    {
        if (_closingPrograms) return;
        if (CommentaryHost.Content is not CommentaryPage page)
        {
            var subtitleSink = new WindowSubtitleSink(line => _ = Dispatcher.BeginInvoke(() => SetNotice(line)));
            var (session, viewModel) = DesktopServices.CreateCommentary(
                AppContext.BaseDirectory, _services.ModelConnections, subtitleSink);
            page = new CommentaryPage(_services.ModelConnections, session, viewModel);
            CommentaryHost.Content = page;
        }
        Navigate(CommentaryIndex);
        await page.ActivateAsync();
    }

    private sealed class WindowSubtitleSink(Action<string> publish) : ICommentarySubtitleSink
    {
        public void ShowLine(string text, CommentaryHypeBand band) => publish($"[AI解说] {text}");
        public void Clear() => publish("");
    }

    private void GameNav_Click(object sender, RoutedEventArgs e) => Navigate(0);
    private void BiliNav_Click(object sender, RoutedEventArgs e)
    {
        Navigate(1);
        EnsureBiliPage();
    }

    private void EnsureBiliPage()
    {
        if (NativeBiliSlot.Content is not null) return;
        try
        {
            NativeBiliSlot.Content = new NativeBiliPreview(AppContext.BaseDirectory)
            {
                PointRosterSource = _rosterSource ??= new RosterSource(() => DataPath, () => _exe),
                QuizModels = _services.ModelConnections,
                QuizGamePath = () => _exe,
                ShowCommandHelp = ShowBiliCommandHelp,
                RefreshPage = () => RefreshBili_Click(this, new RoutedEventArgs()),
            };
        }
        catch (Exception error) { SetNotice("原生弹幕页无法打开：" + error.Message); }
    }

    private async void RefreshBili_Click(object sender, RoutedEventArgs e)
    {
        if (_closingPrograms) return;
        if (NativeBiliSlot.Content is NativeBiliPreview native)
        {
            try { await native.CloseAsync(); }
            catch (Exception error) { SetNotice("弹幕页清理失败：" + error.Message); return; }
            if (_closingPrograms || !ReferenceEquals(NativeBiliSlot.Content, native)) return;
            NativeBiliSlot.Content = null;
        }
        EnsureBiliPage();
        SetNotice(NativeBiliSlot.Content is null ? "弹幕页刷新失败。" : "弹幕页已刷新，请重新连接直播间。");
    }

    /// <summary>命令表来自旧弹幕助手 1.5 的同一套解析规则（DanmakuCommands/DanmakuDispatcher）。</summary>
    private void ShowBiliCommandHelp()
    {
        const string help = """
弹幕指令必须写在同一行；冒号全角“：”或半角“:”均可。武将/城市/势力名按完整名称精确匹配，最多 20 字。

【查询类】
查询战绩：武将名      → 单挑、抓捕、攻城、战损四项数字
查询战损：武将名      → 造成/遭受伤害与净赚比例
查询抓捕：武将名      → 抓过谁、被谁抓
查询单挑：武将名      → 胜负次数、对手、阵斩
查询攻城：武将名      → 主攻与辅佐城市
查询官职：武将名      → 所属势力、当前官职
查询今日牢房：武将名  → 所在地、势力；阵亡显示“地府”
查询城池：城市名      → 城池换手与事件
查询势力：势力名      → 势力相关事件
查询名次             → 城池数量前三的势力（同数量同名次）

【游戏内存类（需先连接游戏进程）】
查询五维：武将名      → 统率、武力、智力、政治、魅力
查询关系网：武将名    → 配偶、义兄弟、亲爱、厌恶及被亲爱/被厌恶
查询今日牢房：武将名  → 所在地/所属势力（死亡原因读战绩库）
增加兵力：城市名      → 按设置数额增加该城兵力并回读
增加金钱：城市名      → 按设置数额增加该城金钱并回读
增加粮草：城市名      → 按设置数额增加该城粮草并回读

【规则与边界】
- 每条弹幕只执行一次命令；不支持多目标、模糊匹配或自然语言。
- 武将查询、五维、关系网、城池资源需开启“功能开关”中的对应项，且已选择游戏进程。
- 战绩查询为只读；记录器尚未写入的战绩暂时查不到，不显示为 0。
- 旧命令“查询排行：…”已取消，请改用“查询名次”。
- 城市资源按城市和资源分别冷却。「调整冷却」可填写增加数量和冷却秒数，「查看城市冷却」可按秒查看剩余时间。
""";
        var text = new TextBlock
        {
            Text = help, TextWrapping = TextWrapping.Wrap, FontSize = 13, LineHeight = 22,
            FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI"),
        };
        text.SetResourceReference(TextBlock.ForegroundProperty, "KanhaiTextBrush");
        var window = new Window
        {
            Title = "弹幕命令格式", Width = 720, Height = 620, MinWidth = 520, MinHeight = 380,
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(18),
                Content = text,
            },
        };
        window.SetResourceReference(Window.BackgroundProperty, "KanhaiCanvasBrush");
        window.SetResourceReference(Window.ForegroundProperty, "KanhaiTextBrush");
        window.ShowDialog();
    }

    private void EnsureRecordPage()
    {
        if (NativeRecordSlot.Content is not null) return;
        try
        {
            NativeRecordSlot.Content = new NativeRecordPreview(AppContext.BaseDirectory, _exe, _services.Records(), _services.Actions());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException
            or System.Text.Json.JsonException or ArgumentException)
        {
            SetNotice("原生战绩页无法打开：" + error.Message);
        }
    }

    private void RecordNav_Click(object sender, RoutedEventArgs e)
    {
        Navigate(2);
        EnsureRecordPage();
    }
}
