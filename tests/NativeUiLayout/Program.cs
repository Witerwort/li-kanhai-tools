using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NativeUiLayout;

internal static class Program
{
    private const double PageWidth = 590;
    private const double PageHeight = 530;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--bili-web-live-probe", var probeFixture, var room])
            return BiliWebLiveProbe.Run(probeFixture, room);
        if (args is ["--bili-web-live-probe-contracts", var probeContractsFixture])
        {
            BiliWebLiveProbeContracts.Run(probeContractsFixture);
            return 0;
        }
        if (args is ["--city-shuffle-toggle-contracts"])
        {
            var offline = CreateOfflineApp();
            offline.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            LivePageCases.RunCityShuffleToggleContracts();
            offline.Shutdown();
            return 0;
        }
        if (args is ["--compact-legion-card"])
        {
            var offline = CreateOfflineApp();
            offline.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            LegionSettingsCase.RunCompactCard();
            offline.Shutdown();
            return 0;
        }
        if (!CaseSelection.TryRead(args, out int? selectedCase)) return 2;
        if (selectedCase.HasValue) args = args[..2];
        if (args.Length == 1 && args[0].StartsWith("--", StringComparison.Ordinal)
            && args[0] != "--startup-only") return 2;
        var app = CreateOfflineApp();
        if (args is ["--startup-only"]) return 0;
        if (args is ["--bili-open-live", var openLiveEvidence])
        {
            if (selectedCase != 1) return 2;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            OpenLiveCases.Run(openLiveEvidence);
            return 0;
        }
        if (args is ["--quhai-quiz", var quizEvidence])
        {
            if (selectedCase != 1) return 2;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            QuizCases.Run(quizEvidence);
            return 0;
        }
        if (args is ["--model-connections", var modelEvidence])
        {
            if (selectedCase != 1) return 2;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ModelConnectionCases.Run(modelEvidence);
            return 0;
        }
        if (args is ["--legion-settings", _] && selectedCase == 1)
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            LegionSettingsCase.Run();
            return 0;
        }
        if (args is ["--alliance-advanced", var advancedEvidence])
        {
            if (selectedCase != 1) return 2;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            AlliancePlayCase.Advanced(advancedEvidence);
            return 0;
        }
        if (args is ["--alliance-play", var allianceEvidence])
        {
            if (selectedCase != 1) return 2;
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            AlliancePlayCase.Run(allianceEvidence);
            return 0;
        }
        if (args is ["--effect-tags", var folder] && selectedCase == 1)
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            EffectTagCase.Run(folder);
            return 0;
        }
        if (args is ["--settings", var settings])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SettingsCases.Run(settings, selectedCase);
            return 0;
        }
        if (args is ["--settings-commands", var settingsCommands])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            SettingsCommandCases.Run(settingsCommands, selectedCase);
            return 0;
        }
        if (args is ["--policy-editor", var policyEditor])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            PolicyEditorCases.Run(policyEditor, selectedCase);
            return 0;
        }
        if (args is ["--bili-pages", var biliPages])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            BiliPageCases.Run(biliPages, selectedCase);
            return 0;
        }
        if (args is ["--live-pages", var livePages])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            LivePageCases.Run(livePages, selectedCase);
            return 0;
        }
        if (args is ["--bili-decisions", var biliDecisions])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            BiliDecisionCases.Run(biliDecisions, selectedCase);
            return 0;
        }
        if (args is ["--live-decisions", var liveDecisions])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            LiveDecisionCases.Run(liveDecisions, selectedCase);
            return 0;
        }
        if (args is ["--regions", var regions])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RegionMapCases.Run(regions, selectedCase);
            return 0;
        }
        if (args is ["--shell-updates", var updates])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ShellUpdateCases.Run(updates, selectedCase);
            return 0;
        }
        if (args is ["--record-read", var recordRead])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RecordReadCases.Run(recordRead, selectedCase);
            return 0;
        }
        if (args is ["--tactic-draft", var tacticDraft])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            TitleCases.RunDraft(tacticDraft, selectedCase);
            return 0;
        }
        if (args is ["--tactic-save", var tacticSave])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            TitleCases.RunSave(tacticSave, selectedCase);
            return 0;
        }
        if (args is ["--record-mutations", var mutations])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RecordMutationCases.Run(mutations, selectedCase);
            return 0;
        }
        if (args is ["--outputs", var outputs])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            TitleCases.RunOutputs(outputs, selectedCase);
            return 0;
        }
        if (args is ["--record-commands", var records])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            RecordCommandCases.Run(records, selectedCase);
            return 0;
        }
        if (args is ["--copies", var copies])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            CopyCases.Run(copies, selectedCase);
            return 0;
        }
        if (args is ["--titles", var titles])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            TitleCases.Run(titles, selectedCase);
            return 0;
        }
        if (args is ["--effects", var evidence])
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            EffectCases.Run(evidence, selectedCase);
            return 0;
        }
        if (args.Length > 1) return 2;
        var shell = new LiKanhaiTools.MainWindow();
        CheckShell(shell);
        foreach (FrameworkElement view in new FrameworkElement[] { new LiKanhaiTools.FormationEditorPage(),
                     new LiKanhaiTools.TacticMakerPage(), new LiKanhaiTools.RegionIncomePage() })
        {
            if (view.DataContext?.GetType().Assembly.GetName().Name != "Kanhai.Application")
                throw new Exception("窗口未绑定应用层 " + view.GetType().Name);
        }
        Console.WriteLine("PASS C02 三种编辑器构造及应用层绑定");
        // S10 left its shell disabled. Keep this one unshown so Loaded cannot start updates.
        CheckBattleWarnings(new LiKanhaiTools.MainWindow(), args.SingleOrDefault());
        var assembly = Assembly.Load("🌰看海工具");
        CheckPage(assembly, "LiKanhaiTools.Native.NativeBiliPreview", [AppContext.BaseDirectory]);
        CheckPage(assembly, "LiKanhaiTools.Native.NativeRecordPreview", [AppContext.BaseDirectory, ""]);
        CheckRecordFilterUi(assembly);
        Console.WriteLine("PASS: 两个原生页在 850×650 主窗口的右侧空间中，所有当前标签的按钮均在可见区域内。");
        return 0;
    }

    private static void CheckBattleWarnings(LiKanhaiTools.MainWindow shell, string? supportedExe)
    {
        void Refresh()
        {
            var button = (ButtonBase)shell.FindName("RefreshStateButton");
            var page = (FrameworkElement)shell.FindName("GamePage");
            if (!button.IsEnabled || !page.IsEnabled) throw new Exception("刷新前设置页不可用");
            var previous = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(shell.Dispatcher));
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
                var timer = System.Diagnostics.Stopwatch.StartNew();
                while (!page.IsEnabled)
                {
                    if (timer.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("设置刷新未完成");
                    shell.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                }
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        const BindingFlags instance = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = shell.GetType();
        var settings = (FrameworkElement)shell.FindName("GamePage");
        if (shell.IsLoaded || settings.Visibility != Visibility.Visible || !settings.IsEnabled)
            throw new Exception("刷新夹具应处于未加载窗口的初始设置页");
        var root = Directory.CreateTempSubdirectory("kanhai-warning-");
        string exe = Path.Combine(root.FullName, "SAN14PK_SC-test.exe");
        try
        {
            type.GetField("_root", instance)!.SetValue(shell, root.FullName);
            type.GetField("_exe", instance)!.SetValue(shell, exe);
            Refresh();
            foreach (string name in new[] { "SpeedFourSwitch", "DamageRepairSwitch" })
            {
                var feature = (FrameworkElement)shell.FindName(name);
                var card = (Grid)feature.Parent;
                if (feature.IsEnabled || !card.Children.OfType<TextBlock>().Any(text =>
                    text.Visibility == Visibility.Visible && text.Text.Contains("请先选择游戏主程序")))
                    throw new Exception("缺少 EXE 时应在禁用的功能卡片内显示原因");
            }
            File.WriteAllText(exe, "unrecognized file content");
            Refresh();
            if (!((FrameworkElement)shell.FindName("SpeedFourSwitch")).IsEnabled ||
                !((FrameworkElement)shell.FindName("DamageRepairSwitch")).IsEnabled)
                throw new Exception("界面不应按 EXE 文件内容锁住两个开关");
            if (supportedExe is not null)
            {
                type.GetField("_exe", instance)!.SetValue(shell, Path.GetFullPath(supportedExe));
                Refresh();
                foreach (string name in new[] { "SpeedFourSwitch", "DamageRepairSwitch" })
                {
                    var feature = (FrameworkElement)shell.FindName(name);
                    if (!feature.IsEnabled || ((Grid)feature.Parent).Children.OfType<TextBlock>().Any(text =>
                        text.Visibility == Visibility.Visible && text.Text.StartsWith("⚠ ")))
                        throw new Exception("通过校验的原始 EXE 应允许开启四档和伤害修复");
                }
                var state = type.GetField("_exeState", instance)!.GetValue(shell)!;
                foreach (string name in new[] { "Hook", "Yangping", "Heart", "Policy", "Gate", "Tooltip" })
                    if (state.GetType().GetProperty(name)!.GetValue(state) is true)
                        throw new Exception("原始 EXE 不应触发旧补丁迁移：" + name);
                Console.WriteLine("PASS: 原始 EXE 上两个开关均可操作，且无需迁移旧 EXE 补丁。");
            }
        }
        finally
        {
            File.Delete(exe);
            root.Delete();
        }
        Console.WriteLine("PASS: 两个开关不受 EXE 文件指纹限制，缺少文件时显示提示。");
    }

    private static void CheckRecordFilterUi(Assembly assembly)
    {
        var pageType = assembly.GetType("LiKanhaiTools.Native.NativeRecordPreview+RecordPage", true)!;
        var tableType = System.Reflection.Assembly.Load("Kanhai.Contracts").GetType("LiKanhaiTools.Native.Records.Interaction.RecordTable", true)!;
        var rowType = System.Reflection.Assembly.Load("Kanhai.Contracts").GetType("LiKanhaiTools.Native.Records.Interaction.RecordRow", true)!;
        var filterType = System.Reflection.Assembly.Load("Kanhai.Contracts").GetType("LiKanhaiTools.Native.Records.Interaction.RecordFilterSpec", true)!;
        var kindType = System.Reflection.Assembly.Load("Kanhai.Contracts").GetType("LiKanhaiTools.Native.Records.Interaction.RecordFilterKind", true)!;
        var page = Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, args: [null], culture: null)!;
        var filters = Array.CreateInstance(filterType, 2);
        filters.SetValue(Activator.CreateInstance(filterType, 0, Enum.Parse(kindType, "Text"), "武将", null), 0);
        filters.SetValue(Activator.CreateInstance(filterType, 1, Enum.Parse(kindType, "NumberRange"), "伤害", null), 1);
        var rows = Array.CreateInstance(rowType, 2);
        for (int i = 0; i < 2; i++)
        {
            var row = Activator.CreateInstance(rowType, [null])!;
            rowType.GetProperty("Texts")!.SetValue(row, i == 0 ? ["栗子", "100"] : new[] { "曹操", "50" });
            rows.SetValue(row, i);
        }
        var table = Activator.CreateInstance(tableType, [new[] { "武将", "伤害" }, filters, rows])!;
        pageType.GetMethod("Load")!.Invoke(page, [table, null, false]);
        var root = (FrameworkElement)pageType.GetProperty("Root")!.GetValue(page)!;
        root.Measure(new Size(900, 500));
        root.Arrange(new Rect(0, 0, 900, 500));
        root.UpdateLayout();
        var boxes = Descendants<TextBox>(root).ToArray();
        var grid = Descendants<DataGrid>(root).Single();
        var scroller = Descendants<ScrollViewer>(root).First();
        if (boxes.Length != 3 || boxes[0].ActualWidth < 140 || boxes[1].ActualWidth < 80 ||
            boxes[2].ActualWidth < 80 || scroller.MaxHeight < 180)
            throw new Exception("战绩筛选输入框或筛选区仍过窄");
        if (grid.Items.Count != 2) throw new Exception("战绩筛选初始行数异常");
        boxes[0].Text = "栗子";
        if (grid.Items.Count != 1) throw new Exception("武将文本搜索未即时筛选");
        boxes[1].Text = "101";
        if (grid.Items.Count != 0) throw new Exception("伤害下限筛选未即时生效");
        boxes[1].Text = "80";
        if (grid.Items.Count != 1) throw new Exception("组合筛选未即时更新");
        Console.WriteLine("PASS: 战绩筛选输入框可见，文本和数值搜索即时生效。");

        pageType.GetMethod("Clear")!.Invoke(page, null);
        if (grid.Items.Count != 0 || grid.Columns.Count != 0 || Descendants<TextBox>(root).Any())
            throw new Exception("切换数据库后仍保留旧战绩或条件");
        pageType.GetMethod("Load")!.Invoke(page, [table, null, false]);
        if (grid.Items.Count != 2) throw new Exception("清空后无法重新载入战绩");
        Console.WriteLine("PASS B03 切库清空和重新载入");

        var many = Array.CreateInstance(rowType, 51);
        for (int i = 0; i < many.Length; i++)
        {
            var row = Activator.CreateInstance(rowType, [null])!;
            rowType.GetProperty("Texts")!.SetValue(row, new[] { "人物" + i, i.ToString() });
            many.SetValue(row, i);
        }
        var large = Activator.CreateInstance(tableType, [new[] { "武将", "伤害" }, filters, many])!;
        pageType.GetMethod("Load")!.Invoke(page, [large, null, false]);
        root.UpdateLayout();
        var size = Descendants<ComboBox>(root).Single(x => x.Items.Contains("50 条"));
        size.SelectedIndex = 1;
        if (grid.Items.Count != 50) throw new Exception("分页首屏行数错误");
        var next = Descendants<Button>(root).Single(x => x.Content is "下一页");
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (grid.Items.Count != 1) throw new Exception("分页末页行数错误");
        Descendants<TextBox>(root).First().Text = "人物0";
        if (grid.Items.Count != 1 || next.IsEnabled) throw new Exception("分页筛选未复位");
        Console.WriteLine("PASS C04 51 条战绩翻页和筛选复位");

        var compact = Activator.CreateInstance(pageType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, args: ["武将战绩"], culture: null)!;
        pageType.GetMethod("Load")!.Invoke(compact, [table, null, false]);
        var compactRoot = (FrameworkElement)pageType.GetProperty("Root")!.GetValue(compact)!;
        void LayoutCompact()
        {
            compactRoot.Measure(new Size(900, 500));
            compactRoot.Arrange(new Rect(0, 0, 900, 500));
            compactRoot.UpdateLayout();
        }
        LayoutCompact();
        var compactGrid = Descendants<DataGrid>(compactRoot).Single();
        var nameBox = Descendants<TextBox>(compactRoot).Single();
        if (!Descendants<TextBlock>(compactRoot).Any(text => text.Text == "武将姓名"))
            throw new Exception("武将战绩未默认显示武将姓名条件");
        nameBox.Text = "栗子";
        if (compactGrid.Items.Count != 1) throw new Exception("默认武将姓名条件未生效");
        var add = Descendants<Button>(compactRoot).Single(button => button.Content is "＋ 添加条件");
        var damageOption = add.ContextMenu!.Items.OfType<MenuItem>()
            .Single(option => option.Header is "伤害");
        damageOption.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        LayoutCompact();
        var activeBoxes = Descendants<TextBox>(compactRoot).ToArray();
        if (activeBoxes.Length != 3 || activeBoxes[0].Text != "栗子")
            throw new Exception("添加条件时丢失了已输入的武将姓名");
        activeBoxes[1].Text = "101";
        if (compactGrid.Items.Count != 0) throw new Exception("新增条件未与武将姓名组合筛选");
        var removeButtons = Descendants<Button>(compactRoot).Where(button => button.Content is "×").ToArray();
        removeButtons[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        LayoutCompact();
        if (Descendants<TextBox>(compactRoot).Count() != 1 || compactGrid.Items.Count != 1)
            throw new Exception("移除条件后没有恢复剩余筛选结果");
        Descendants<Button>(compactRoot).Single(button => button.Content is "×")
            .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        LayoutCompact();
        if (Descendants<TextBox>(compactRoot).Any() || compactGrid.Items.Count != 2)
            throw new Exception("移除全部条件后没有显示完整表格");
        Console.WriteLine("PASS: 武将战绩默认单条件，可添加组合筛选并逐项移除。");
    }

    private static void CheckShell(LiKanhaiTools.MainWindow window)
    {
        var navigate = typeof(LiKanhaiTools.MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        string[] hosts = ["GamePage", "BiliPage", "RecordPage", "FormationPage", "TacticPage",
            "RegionIncomeHost", "MapTerrainHost", "PersonalityHost", "OfficerHost", "EntertainmentHost", "LiveOfficerHost", "ModelConnectionsHost"];
        string[] titles = ["游戏主程序", "弹幕查询", "战绩监控", "阵型编辑器", "战法制作",
            "府域产出", "地图修改", "个性编辑", "武将编辑", "娱乐功能", "战局实时编辑", "模型接入"];
        for (int i = 0; i < hosts.Length; i++)
        {
            navigate.Invoke(window, [i]);
            for (int j = 0; j < hosts.Length; j++)
                if ((((FrameworkElement)window.FindName(hosts[j])!).Visibility == Visibility.Visible) != (i == j))
                    throw new Exception($"S01 导航 {i} 显示了错误的页面 {hosts[j]}");
            if (((TextBlock)window.FindName("PageTitle")!).Text != titles[i])
                throw new Exception("S01 标题不一致");
        }
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var shell = window.GetType();
        shell.GetField("_saving", flags)!.SetValue(window, true);
        shell.GetField("_closingPrograms", flags)!.SetValue(window, true);
        var closing = new System.ComponentModel.CancelEventArgs();
        shell.GetMethod("OnClosing", flags | BindingFlags.DeclaredOnly)!.Invoke(window, [window, closing]);
        shell.GetField("_saving", flags)!.SetValue(window, false);
        shell.GetField("_closingPrograms", flags)!.SetValue(window, false);
        if (!closing.Cancel || !((TextBlock)window.FindName("Notice")!).Text.Contains("保存"))
            throw new Exception("S10 保存阶段必须提示等待");
        Console.WriteLine("PASS S01 12 hosts and S10 save guard");
        foreach (int index in new[] { 1, 2 })
        {
            navigate.Invoke(window, [index]);
            var heading = (FrameworkElement)window.FindName("GamePageHeading")!;
            if (heading.Visibility != Visibility.Collapsed)
                throw new Exception("原生页面仍显示重复的主窗口页头");
            string pageName = index == 1 ? "BiliPage" : "RecordPage";
            if (((FrameworkElement)window.FindName(pageName)!).Visibility != Visibility.Visible)
                throw new Exception($"{pageName} 没有显示");
            string initializer = index == 1 ? "EnsureBiliPage" : "EnsureRecordPage";
            typeof(LiKanhaiTools.MainWindow).GetMethod(initializer, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);
            string slotName = index == 1 ? "NativeBiliSlot" : "NativeRecordSlot";
            if (((ContentControl)window.FindName(slotName)!).Content is null)
                throw new Exception($"{slotName} 没有加载原生页面");
        }
    }

    private static void CheckPage(Assembly assembly, string typeName, object[] arguments)
    {
        var type = assembly.GetType(typeName, throwOnError: true)!;
        var page = (FrameworkElement)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null, args: arguments, culture: null)!;
        Layout(page);
        var tabs = Descendants<TabControl>(page).FirstOrDefault()
            ?? throw new Exception($"{typeName}: 找不到标签页");
        for (int index = 0; index < tabs.Items.Count; index++)
        {
            tabs.SelectedIndex = index;
            Layout(page);
            CheckVisibleButtons(page, $"{type.Name} 标签 {index}");
            if (type.Name == "NativeBiliPreview" && index == 0)
            {
                var grid = Descendants<DataGrid>(page).First();
                if (grid.Columns.Last().ActualWidth < 200)
                    throw new Exception($"弹幕内容列过窄：{grid.Columns.Last().ActualWidth:0}");
            }
            if (type.Name == "NativeRecordPreview" && index < 2)
            {
                var grid = Descendants<DataGrid>(page).FirstOrDefault();
                if (grid is null || grid.ActualHeight < 240)
                    throw new Exception($"战绩标签 {index} 的表格区域被挤压：{grid?.ActualHeight:0}");
                foreach (var tabSet in Descendants<TabControl>(page))
                    CheckTabBorders(tabSet, page);
                if (index == 0)
                {
                    var nestedTabs = Descendants<TabControl>(page).Skip(1).First();
                    nestedTabs.SelectedIndex = 5;
                    Layout(page);
                    SaveSnapshot(page, "NativeRecordPreview-query-selected.png");
                }
            }
            if (index == 0 || index == tabs.Items.Count - 1)
                SaveSnapshot(page, $"{type.Name}-{index}.png");
        }
    }

    private static void CheckTabBorders(TabControl tabSet, FrameworkElement page)
    {
        Rect? previous = null;
        foreach (TabItem item in tabSet.Items)
        {
            var chrome = Descendants<Border>(item).FirstOrDefault();
            if (chrome is null) throw new Exception($"标签 {item.Header} 没有边框");
            if (item.ActualWidth - chrome.ActualWidth < 3 || item.ActualHeight - chrome.ActualHeight < 3)
                throw new Exception($"标签 {item.Header} 的边框会被相邻区域覆盖");
            Rect bounds = chrome.TransformToAncestor(page)
                .TransformBounds(new Rect(0, 0, chrome.ActualWidth, chrome.ActualHeight));
            if (previous is { } last && bounds.Top == last.Top && bounds.Left - last.Right < 3)
                throw new Exception($"标签 {item.Header} 与相邻标签之间没有足够间距");
            previous = bounds;
        }
    }

    private static void SaveSnapshot(FrameworkElement page, string fileName)
    {
        string directory = Path.Combine(Environment.CurrentDirectory, "outputs", "kanhai-ui-redesign-preview");
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap((int)PageWidth, (int)PageHeight, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var drawing = background.RenderOpen())
            drawing.DrawRectangle(Brushes.White, null, new Rect(0, 0, PageWidth, PageHeight));
        bitmap.Render(background);
        bitmap.Render(page);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(directory, fileName));
        encoder.Save(output);
    }

    private static void Layout(FrameworkElement page)
    {
        page.Measure(new Size(PageWidth, PageHeight));
        page.Arrange(new Rect(0, 0, PageWidth, PageHeight));
        page.UpdateLayout();
    }

    private static void CheckVisibleButtons(FrameworkElement page, string label)
    {
        var buttons = Descendants<Button>(page).Where(button => button.Visibility == Visibility.Visible).ToArray();
        if (buttons.Length == 0) throw new Exception($"{label}: 找不到可见按钮");
        foreach (var button in buttons)
        {
            if (button.ActualWidth < 16 || button.ActualHeight < 16)
                throw new Exception($"{label}: 按钮没有正常尺寸：{button.Content}");
            Rect bounds = button.TransformToAncestor(page)
                .TransformBounds(new Rect(0, 0, button.ActualWidth, button.ActualHeight));
            if (bounds.Left < -1 || bounds.Top < -1 || bounds.Left >= PageWidth || bounds.Top >= PageHeight)
                throw new Exception($"{label}: 按钮完全位于窗口外：{button.Content}，{bounds}");
        }
    }

    internal static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match) yield return match;
            foreach (var descendant in Descendants<T>(child)) yield return descendant;
        }
    }

    // Keep the production resource assembly. Only automatic shell launch is disabled.
    private static LiKanhaiTools.App CreateOfflineApp()
    {
        var constructor = typeof(LiKanhaiTools.App).GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(bool)], null)
            ?? throw new MissingMethodException("Missing isolated App constructor");
        var app = (LiKanhaiTools.App)constructor.Invoke([false]);
        int startups = 0;
        app.Startup += (_, _) => startups++;
        app.InitializeComponent();
        app.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        if (startups != 1 || app.MainWindow is not null || app.Windows.Count != 0 || !app.Resources.Contains("Ink"))
            throw new InvalidOperationException("Test startup must load resources without opening the shell");
        Console.WriteLine("PASS isolated WPF startup without shell");
        return app;
    }
}
