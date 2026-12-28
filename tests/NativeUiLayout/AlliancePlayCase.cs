using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal static class AlliancePlayCase
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

    private static string OutputRoot(string output)
    {
        string root = Path.GetFullPath(output);
        for (var dir = new DirectoryInfo(root); dir is not null; dir = dir.Parent)
            if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("不使用联接目录");
        string fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "fixtures"));
        if (!root.EndsWith(Path.DirectorySeparatorChar + "alliance-play", StringComparison.OrdinalIgnoreCase) ||
            !root.StartsWith(fixtures + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("试演只使用检查目录内的专用夹具路径");
        Directory.CreateDirectory(root);
        return root;
    }

    public static void Run(string output)
    {
        string root = OutputRoot(output);
        int passed = 0;
        void Check(bool ok, string description)
        {
            if (!ok) throw new InvalidOperationException(description);
            passed++;
        }

        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 7);
        int writes = 0;
        var owner = (MainWindow)ctor.Invoke([root, (Func<string, bool>)(_ => false),
            (Func<object, Task<string>>)(_ => { writes++; throw new InvalidOperationException("禁止提交"); }),
            (Func<bool>)(() => false), (Func<bool>)(() => false), (Action)(() => { }), (Action)(() => { })]);
        Window? preview = null;
        var sink = typeof(MainWindow).GetProperty("AlliancePlayPreview", Hidden)
            ?? throw new MissingMemberException("AlliancePlayPreview");
        sink.SetValue(owner, (Action<Window>)(w => preview = w));
        var entry = (ButtonBase)owner.FindName("AlliancePlayButton");
        Check(entry.IsEnabled && entry.Visibility == Visibility.Visible, "F01 入口不要求游戏运行");
        Click(entry);
        var window = preview ?? throw new InvalidOperationException("未打开归途示例");
        var text = (TextBlock)window.FindName("HomeExampleText");
        Check(window.Title=="败军归途 · 分配示例" && text is { Visibility: Visibility.Visible } &&
            text.Text.Length>30, "026 从主界面进入新版示例");
        foreach (string word in new[]{"60", "500","1000","伤兵","统率","相随",
            "战前 8 名达标者","1～3 名的范围内抽取","达标副手","2～4 名普通旧部",
            "每人独立抽取去向","情义、野心和与原君主的相性","每多一跳等一旬","到达后才入仕和增兵"})
            Check(text.Text.Contains(word), "026 默认设置与示例同步 "+word);
        Check(!text.Text.Contains("最弱") && !text.Text.Contains("流亡") && !text.Text.Contains("败者联盟"),
            "026 示例不混入旧规则");
        var view = (FrameworkElement)window.Content;
        var size = new Size(double.IsFinite(window.Width)?window.Width-20:650,
            double.IsFinite(window.Height)?window.Height-48:520);
        view.Measure(size);
        view.Arrange(new Rect(size));
        view.UpdateLayout();
        Check(text.ActualWidth>100 && text.ActualHeight>20, "026 示例如实显示文本");
        Capture(view, size, root);
        Check(writes == 0 && !owner.IsLoaded && !window.IsLoaded && !window.IsVisible,
            "无设置提交与窗口展示");
        window.Close();
        NativeSwitch(ctor, root, Check);
        Console.WriteLine($"PASS B-E2E-01-alliance-play {passed} assertions");
    }

    private static void NativeSwitch(ConstructorInfo ctor, string root, Action<bool, string> check)
    {
        int refresh = 0;
        var submitted = new List<object>();
        var owner = (MainWindow)ctor.Invoke([root, (Func<string, bool>)(_ => true),
            (Func<object, Task<string>>)(input => { submitted.Add(input); return Task.FromResult("模拟已提交"); }),
            (Func<bool>)(() => false), (Func<bool>)(() => false), (Action)(() => { }), (Action)(() => refresh++)]);
        var toggle = (FrameworkElement)owner.FindName("AllianceSwitch");
        var state = toggle.GetType().GetProperty("IsChecked")!;
        var source = owner.GetType().GetField("_source", Hidden)!.GetValue(owner)!;
        object Snapshot() => owner.GetType().GetMethod("SnapshotSettings", Hidden)!.Invoke(owner, null)!;
        bool Alliance(object draft) => (bool)draft.GetType().GetProperty("Alliance")!.GetValue(draft)!;
        void Bind(bool supported, bool enabled, string? issue = null)
        {
            owner.GetType().GetMethod("BindAlliance", Hidden)!.Invoke(owner, [supported, enabled, issue]);
            source.GetType().GetMethod("Remember")!.Invoke(source, [Snapshot()]);
            check(toggle.Visibility == Visibility.Visible && toggle.IsEnabled == supported &&
                Equals(state.GetValue(toggle), enabled) && Alliance(Snapshot()) == enabled, "开关可用性与读取结果");
        }
        check(!Alliance(Snapshot()) && !owner.IsLoaded, "无已选游戏时默认关闭且离屏创建");
        Bind(false, false);
        foreach (bool initial in new[] { false, true })
        {
            Bind(true, initial);
            int count = submitted.Count;
            state.SetValue(toggle, !initial);
            check(submitted.Count == count && Alliance(Snapshot()) != initial &&
                (bool)source.GetType().GetMethod("OnlyAllianceChanged")!.Invoke(source, [Snapshot()])!,
                "拨动只暂存本项，不写入");
            owner.GetType().GetMethod("Save_Click", Hidden)!.Invoke(owner, [owner, new RoutedEventArgs()]);
            owner.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            check(submitted.Count == count + 1 && refresh == submitted.Count &&
                Alliance(submitted[^1]) != initial && !owner.IsLoaded, "保存各一次并刷新，仅提交给合成接收端");
        }
    }

    public static void Advanced(string output)
    {
        string root = OutputRoot(output);
        int passed = 0, refresh = 0;
        Action refreshReadback = () => throw new InvalidOperationException("刷新回调未就绪");
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            passed++;
        }
        var submitted = new List<object>();
        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 7);
        var owner = (MainWindow)ctor.Invoke([root, (Func<string, bool>)(_ => true),
            (Func<object, Task<string>>)(input => { submitted.Add(input); return Task.FromResult("模拟已提交"); }),
            (Func<bool>)(() => false), (Func<bool>)(() => false), (Action)(() => { }), (Action)(() => refreshReadback())]);
        var source = owner.GetType().GetField("_source", Hidden)!.GetValue(owner)!;
        object Snapshot() => owner.GetType().GetMethod("SnapshotSettings", Hidden)!.Invoke(owner, null)!;
        void Remember() => source.GetType().GetMethod("Remember")!.Invoke(source, [Snapshot()]);
        void Bind(bool supported, bool enabled, string? issue = null) =>
            owner.GetType().GetMethod("BindAlliance", Hidden)!.Invoke(owner, [supported, enabled, issue]);
        var grid = (UniformGrid)owner.FindName("FeatureGrid");
        var systemGrid = (UniformGrid)owner.FindName("FeatureGridSystem");
        var card = (Border)owner.FindName("AllianceCard");
        var observer = (Border)owner.FindName("ObserverSaveCard");
        var entry = (ButtonBase)owner.FindName("AllianceAdvancedButton");
        var play = (ButtonBase)owner.FindName("AlliancePlayButton");
        var diagnostics = (ButtonBase)owner.FindName("AllianceDiagnosticsButton");
        var toggle = (FrameworkElement)owner.FindName("AllianceSwitch");
        int cardIndex = grid.Children.IndexOf(card);
        Check(cardIndex >= 0 && grid.Children.Count >= 2 && systemGrid.Children.IndexOf(observer) >= 0,
            "败军归途位于 AI 与战场机制分组，自动操控保存位于系统与兼容分组");
        var peer = (FrameworkElement)grid.Children[cardIndex > 0 ? cardIndex - 1 : cardIndex + 1];
        const string compatibilityIssue = "败军归途预留代码区已被占用，或备份里已经开启了归途。";
        var description = (TextBlock)owner.FindName("AllianceDescription");
        Bind(false, false, compatibilityIssue);
        Check(!entry.IsEnabled && !toggle.IsEnabled && play.IsEnabled, "未识别的版本禁用高级设置，示例保留");
        Check(description.Text == compatibilityIssue && Equals(description.ToolTip, compatibilityIssue) &&
            Equals(toggle.ToolTip, compatibilityIssue), "禁用时卡片与开关展示实际原因");
        Bind(true, false);
        Check(description.Text != compatibilityIssue && !Equals(description.ToolTip, compatibilityIssue) &&
            !Equals(toggle.ToolTip, compatibilityIssue), "重新支持后清除之前的兼容提示");
        Remember();
        Check(diagnostics.IsEnabled && diagnostics.Visibility == Visibility.Visible &&
            System.Windows.Automation.AutomationProperties.GetAutomationId(diagnostics) == "AllianceDiagnosticsButton",
            "021 诊断入口可用且可定位");
        Check(entry.IsEnabled && !string.IsNullOrWhiteSpace(toggle.ToolTip?.ToString()), "明确关闭并保存的影响");
        static void Layout(FrameworkElement view, Size size)
        {
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            view.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }
        foreach (var (name, size) in new[] { ("wide", new Size(1280, 850)), ("narrow", new Size(850, 650)) })
        {
            var content = (FrameworkElement)owner.Content;
            Layout(content, size);
            Layout(content, size);
            var delta = card.RenderSize;
            Console.WriteLine($"{name} {size} grid={grid.RenderSize} columns={grid.Columns} peer={peer.RenderSize} observer={observer.RenderSize} card={delta}");
            Check(delta.Width > 145 && delta.Height >= 46 &&
                Math.Abs(delta.Width - peer.ActualWidth) <= 1 && Math.Abs(delta.Height - peer.ActualHeight) <= 1 &&
                observer.ActualWidth > 145 && observer.ActualHeight >= 46,
                name + " 与同组相邻方格同宽同高且自动操控保存正常渲染");
            var rects = new List<Rect>();
            foreach (var item in new[] { toggle, entry, play, diagnostics })
            {
                var bounds = item.TransformToAncestor(card).TransformBounds(new Rect(item.RenderSize));
                Check(new Rect(delta).Contains(bounds) && bounds.Width >= 25 && bounds.Height >= 18,
                    $"{name} {item.Name} {bounds} 超出方格 {delta}");
                Check(!rects.Exists(r => Rect.Intersect(r, bounds) is { Width: > 1, Height: > 1 }),
                    name + " 开关、示例、高级不相互遮挡");
                rects.Add(bounds);
            }
            Capture(grid, grid.RenderSize, root, "advanced-" + name + ".png");
        }
        string[] fields = ["StarScore","MaxHops","QuotaPercent","Soldiers","Wounded"];
        string[] defaults = ["80","3","60","500","1000"];
        string[] custom = ["72","2","71","333","444"];
        string[] Values(object draft)
        {
            var options = draft.GetType().GetProperty("AllianceOptions")!.GetValue(draft)!;
            return fields.Select(f => options.GetType().GetProperty(f)!.GetValue(options)!.ToString()!).ToArray();
        }
        bool Enabled(object draft) => (bool)draft.GetType().GetProperty("Alliance")!.GetValue(draft)!;
        refreshReadback = () =>
        {
            refresh++;
            object draft = submitted[^1];
            var field = owner.GetType().GetField("_exeState", Hidden)!;
            var state = field.GetValue(owner)!;
            foreach (var key in new[] { "Alliance", "AllianceOptions" })
                state.GetType().GetProperty(key)!.SetValue(state, draft.GetType().GetProperty(key)!.GetValue(draft));
            Bind(true, Enabled(draft));
        };
        void Open(string[] expected, Action<Window, TextBox[]> edit)
        {
            bool visited = false;
            owner.GetType().GetProperty("AllianceAdvancedPreview", Hidden)!.SetValue(owner, (Action<Window>)(window =>
            {
                var inputs = fields.Select(f => (TextBox)window.FindName(f+"Box")).ToArray();
                Check(inputs.Select(b => b.Text).SequenceEqual(expected), "打开设置完整读回五项");
                Check(window.Title.Contains("败军归途") && !window.Title.Contains("败者联盟"), "026 标题更新");
                foreach (string id in new[]{"WeakPercentBox","BatchLimitBox","MinStaffBox","MinStarsBox","MinGarrisonBox",
                    "ChronicleBox","EnhancedBox","BreakoutBox","BoostButton","TroopPercentBox","LoyaltyBox","MaxCitiesBox"})
                    Check(window.FindName(id) is not FrameworkElement { Visibility: Visibility.Visible }, "026 无已弃用设置 "+id);
                edit(window, inputs);
                visited = true;
            }));
            Click(entry);
            Check(visited && !owner.IsLoaded, "离屏打开高级设置");
        }
        static ButtonBase Button(Window w, string id) => (ButtonBase)w.FindName(id+"Button");
        static void Reveal(Window window, FrameworkElement element)
        {
            for (DependencyObject? parent = element; parent is not null; parent = LogicalTreeHelper.GetParent(parent))
            {
                if (parent is not TabItem tab) continue;
                ((TabControl)window.FindName("OptionsTabs")).SelectedItem = tab;
                return;
            }
        }
        Open(defaults, (w, inputs) =>
        {
            var view = (FrameworkElement)w.Content;
            var size = new Size(double.IsFinite(w.Width)?w.Width-20:510, double.IsFinite(w.Height)?w.Height-48:430);
            foreach (var input in inputs)
            {
                Reveal(w, input);
                Layout(view, size);
                Check(input.ActualWidth >= 40 && input.ActualHeight >= 19, $"旧设置 {input.Name} 可编辑");
            }
            Capture(view, size, root, "advanced-dialog.png");
            foreach ((int index,string invalid) in new[]{(0,""),(0,"10.8"),(0,"-1"),(0,"151"),(0,"4294967296"),
                (1,"0"),(1,"51"),(2,"101"),(2,"-1"),(3,"-1"),(4,"-1"),(3,"300001"),(4,"300001")})
            {
                inputs[index].Text = invalid;
                Click(Button(w,"Confirm"));
                Check(!string.IsNullOrWhiteSpace(((TextBlock)w.FindName("ErrorText")).Text) &&
                    w.GetType().GetProperty("Result", Hidden)!.GetValue(w) is null, $"026 拒绝第{index+1}项非法值 {invalid}");
                inputs[index].Text=defaults[index];
            }
            Click(Button(w,"Cancel"));
        });
        Check(!Enabled(Snapshot()) && Values(Snapshot()).SequenceEqual(defaults), "取消不启用也不改值");
        Open(defaults, (w, inputs) =>
        {
            for (int i=0; i<inputs.Length; i++) inputs[i].Text = custom[i];
            Click(Button(w,"Confirm"));
        });
        Check(Enabled(Snapshot()) && Values(Snapshot()).SequenceEqual(custom) && submitted.Count == 0, "确认只暂存");
        Open(custom, (w, inputs) =>
        {
            Click(Button(w,"Reset"));
            Check(inputs.Select(t => t.Text).SequenceEqual(defaults), "恢复五项预设");
            Click(Button(w,"Cancel"));
        });
        Open(custom, (w, inputs) => { inputs[0].Text = "89"; w.Close(); });
        Check(Values(Snapshot()).SequenceEqual(custom) && submitted.Count == 0, "取消恢复或直接关闭均保留已有草稿");
        string example = "";
        owner.GetType().GetProperty("AlliancePlayPreview", Hidden)!.SetValue(owner,(Action<Window>)(window =>
        {
            example=((TextBlock)window.FindName("HomeExampleText")).Text;
            window.Close();
        }));
        Click(play);
        Check(custom.Where(v=>v.Length>1).All(example.Contains) && submitted.Count==0,"026 示例使用尚未提交的五项参数");
        void Save(string[] expected)
        {
            int count = submitted.Count;
            owner.GetType().GetMethod("Save_Click", Hidden)!.Invoke(owner, [owner, new RoutedEventArgs()]);
            owner.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Check(submitted.Count == count + 1 && refresh == submitted.Count && Enabled(submitted[^1]) &&
                Values(submitted[^1]).SequenceEqual(expected), "保存仅一次且完整提交五项给合成接收端");
            Check(Values(Snapshot()).SequenceEqual(expected), "026 五项读回相符");
        }
        Save(custom);
        Remember();
        Open(custom, (w, _) => { Click(Button(w,"Reset")); Click(Button(w,"Confirm")); });
        Check((bool)source.GetType().GetMethod("OnlyAllianceChanged")!.Invoke(source, [Snapshot()])!,
            "开关不变也识别参数差异");
        Save(defaults);
        var state = owner.GetType().GetField("_exeState", Hidden)!.GetValue(owner)!;
        var upgrade = state.GetType().GetProperty("AllianceUpgrade")!;
        var options = state.GetType().GetProperty("AllianceOptions")!;
        var legacy = options.PropertyType.GetField("Legacy", BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null);
        options.SetValue(state, legacy);
        upgrade.SetValue(state, true);
        Bind(true, true);
        Remember();
        string[] migrated = ["85","3","60","500","1000"];
        Open(migrated, (w, _) =>
        {
            Check(((TextBlock)w.FindName("PresetHint")).Text.Contains("只继承"), "026 旧版升级有明确提示");
            Click(Button(w,"Cancel"));
        });
        Check(Equals(options.GetValue(state), legacy), "026 取消不替换旧版");
        Save(migrated);
        var refreshed = owner.GetType().GetField("_exeState", Hidden)!.GetValue(owner)!;
        var sent = submitted[^1].GetType().GetProperty("AllianceOptions")!.GetValue(submitted[^1]);
        Check(!Equals(sent,legacy) && Equals(options.GetValue(refreshed),sent),
            "026 未另改草稿时保存可直接升级，刷新后的设置与提交一致");
        var priorHome = submitted[0].GetType().GetProperty("AllianceOptions")!.GetValue(submitted[0]);
        options.SetValue(refreshed, priorHome);
        upgrade.SetValue(refreshed, true);
        refreshed.GetType().GetProperty("AllianceRelocation")!.SetValue(refreshed,true);
        Bind(true,true);
        Remember();
        Open(custom, (w, _) =>
        {
            var hint=((TextBlock)w.FindName("PresetHint")).Text;
            Check(hint.Contains("保留") && hint.Contains("五项") && !hint.Contains("只继承"),"028 旧归途迁移提示区别于旧版");
            Click(Button(w,"Cancel"));
        });
        Check(Values(Snapshot()).SequenceEqual(custom),"028 取消仍保持旧归途自定义五项");
        Save(custom);
        var moved=owner.GetType().GetField("_exeState", Hidden)!.GetValue(owner)!;
        Check(Equals(options.GetValue(moved),priorHome),"028 不需改值即可请求迁移且五项不变");
        Bind(false, false);
        Check(!Enabled(Snapshot()) && Values(Snapshot()).SequenceEqual(defaults), "切换不支持路径不泄露参数");

        Bind(true, true);
        Remember();
        string[] tuningFields = ["EscapeUnder85", "EscapeUnder90", "EscapeUnder95", "EscapeUnder100", "EscapeAtLeast100",
            "FollowSpouseOrOath", "FollowFamily", "FollowMutual", "FollowOneWay",
            "WeightRuler", "WeightArrived", "WeightStrong", "WeightWeak",
            "TroopsUnder70", "TroopsUnder80", "TroopsUnder90", "TroopsUnder100", "TroopsUnder110", "TroopsAtLeast110"];
        int[] tuningDefaults = [40, 55, 70, 85, 90, 90, 80, 70, 40, 6, 3, 8, 4, 60, 80, 100, 140, 180, 200];
        int[] tuningCustom = [0, 13, 24, 35, 100, 100, 44, 22, 0, 20, 2, 11, 7, 0, 33, 66, 99, 132, 200];
        string[] currentHomes = Values(Snapshot());
        void AssertFrontier(object draft, int weight, bool transfer, bool combat, int[] tuning)
        {
            object settings = draft.GetType().GetProperty("AllianceOptions")!.GetValue(draft)!;
            object settingsTuning = settings.GetType().GetProperty("Tuning", Hidden)!.GetValue(settings)!;
            Check(Equals(settings.GetType().GetProperty("FrontierWeight")!.GetValue(settings), weight) &&
                Equals(settings.GetType().GetProperty("FrontierTransfer")!.GetValue(settings), transfer) &&
                Equals(settings.GetType().GetProperty("FrontierCombat")!.GetValue(settings), combat) &&
                tuningFields.Select(f => (int)settingsTuning.GetType().GetProperty(f)!.GetValue(settingsTuning)!).SequenceEqual(tuning),
                "赴边与十九项分档完整读回");
        }
        Open(currentHomes, (w, _) =>
        {
            var tabs = (TabControl)w.FindName("OptionsTabs");
            string[] pages = ["EscapeTab", "DestinationTab", "CompanionsTab", "TroopsTab", "RevengeTab"];
            Check(tabs.Items.OfType<TabItem>().Select(t => t.Name).SequenceEqual(pages), "高级设置五页顺序正确");
            var weight = (TextBox)w.FindName("FrontierWeightBox");
            var transfer = (ToggleButton)w.FindName("FrontierTransferBox");
            var combat = (ToggleButton)w.FindName("FrontierCombatBox");
            var choices = tuningFields.Select(f => (TextBox)w.FindName(f + "Box")).ToArray();
            Check(weight.Text == "2" && transfer.IsChecked == false && combat.IsChecked == true &&
                choices.Select(choice => int.Parse(choice.Text)).SequenceEqual(tuningDefaults), "赴边及分档显示现行默认");
            Reveal(w, combat);
            Layout((FrameworkElement)w.Content, new Size(510, 370));
            Check(((TabItem)tabs.SelectedItem).Name == "DestinationTab" && combat.IsEnabled &&
                combat.ActualWidth > 20 && combat.ActualHeight >= 18, "战场优先位于去向页且控件可用");
            foreach (var (input, invalid, page) in new (TextBox, string, string)[]
            {
                (weight, "11", "DestinationTab"), (choices[0], "101", "EscapeTab"),
                (choices[5], "-1", "CompanionsTab"), (choices[9], "1", "DestinationTab"),
                (choices[13], "201", "TroopsTab")
            })
            {
                string prior = input.Text;
                input.Text = invalid;
                tabs.SelectedItem = w.FindName("RevengeTab");
                Click(Button(w, "Confirm"));
                Check(((TabItem)tabs.SelectedItem).Name == page &&
                    !string.IsNullOrWhiteSpace(((TextBlock)w.FindName("ErrorText")).Text), "非法新参数定位到对应页");
                input.Text = prior;
            }
            foreach (var page in tabs.Items.OfType<TabItem>())
            {
                tabs.SelectedItem = page;
                var view = (FrameworkElement)w.Content;
                var size = new Size(510, 370);
                Layout(view, size);
                Capture(view, size, root, $"advanced-{page.Name}.png");
            }
            weight.Text = "10";
            transfer.IsChecked = true;
            combat.IsChecked = false;
            for (int i = 0; i < choices.Length; i++) choices[i].Text = tuningCustom[i].ToString();
            Click(Button(w, "Confirm"));
        });
        AssertFrontier(Snapshot(), 10, true, false, tuningCustom);
        Save(currentHomes);
        AssertFrontier(submitted[^1], 10, true, false, tuningCustom);
        Open(currentHomes, (w, _) =>
        {
            Check(((ToggleButton)w.FindName("FrontierCombatBox")).IsChecked == false, "重开显示已保存的关闭状态");
            Click(Button(w, "Reset"));
            Check(((ToggleButton)w.FindName("FrontierCombatBox")).IsChecked == true, "恢复推荐值开启战场优先");
            Click(Button(w, "Cancel"));
        });
        AssertFrontier(Snapshot(), 10, true, false, tuningCustom);
        Open(currentHomes, (w, _) =>
        {
            Click(Button(w, "Reset"));
            Click(Button(w, "Confirm"));
        });
        AssertFrontier(Snapshot(), 2, false, true, tuningDefaults);
        Save(defaults);
        AssertFrontier(submitted[^1], 2, false, true, tuningDefaults);

        void AssertRatio(object draft, int minimum, int maximum)
        {
            object settings = draft.GetType().GetProperty("AllianceOptions")!.GetValue(draft)!;
            Check(Equals(settings.GetType().GetProperty("LeaderMinPermille")!.GetValue(settings), minimum) &&
                Equals(settings.GetType().GetProperty("LeaderMaxPermille")!.GetValue(settings), maximum),
                "领队比例单独读回");
        }
        int leaderSubmissions = submitted.Count;
        Open(defaults, (w, inputs) =>
        {
            var minimum = (TextBox?)w.FindName("LeaderMinPercentBox");
            var maximum = (TextBox?)w.FindName("LeaderMaxPercentBox");
            Check(minimum != null && maximum != null, "048 高级设置有领队比例的独立上下限");
            var low = minimum!;
            var high = maximum!;
            var previewText = (TextBlock)w.FindName("LeaderRatioPreview");
            Check(low.Text == "12.5" && high.Text == "37.5" &&
                previewText.Text.Contains("8 名达标者抽 1–3 名领队") &&
                previewText.Text.Contains("16 名达标者抽 2–6 名领队"),
                "048 领队推荐项及区间提示");
            Reveal(w, low);
            Layout((FrameworkElement)w.Content, new Size(510, 370));
            var tabs = (TabControl)w.FindName("OptionsTabs");
            Check(((TabItem)tabs.SelectedItem).Name == "EscapeTab" && low.ActualWidth > 20 && high.ActualWidth > 20,
                "048 两项在逃脱规则页可用");
            foreach (var (badLow, badHigh) in new[] { ("-1","37.5"),("12.5","100.1"),
                         ("0.01","37.5"),("12.5","37.51"),("50","25"),("","37.5") })
            {
                low.Text = badLow;
                high.Text = badHigh;
                tabs.SelectedItem = w.FindName("RevengeTab");
                Click(Button(w, "Confirm"));
                Check(((TabItem)tabs.SelectedItem).Name == "EscapeTab" &&
                    !string.IsNullOrWhiteSpace(((TextBlock)w.FindName("ErrorText")).Text) &&
                    w.GetType().GetProperty("Result", Hidden)!.GetValue(w) is null,
                    $"048 拒绝比例组合 {badLow}/{badHigh}");
            }
            low.Text = "0";
            high.Text = "100";
            Check(previewText.Text.Contains("8 名达标者抽 0–8 名领队") &&
                previewText.Text.Contains("16 名达标者抽 0–16 名领队"), "048 名额预览随输入即时变化");
            Click(Button(w, "Confirm"));
            Check(inputs[2].Text == "60", "048 输入领队比例不改变全员比例");
        });
        AssertRatio(Snapshot(), 0, 1000);
        Check(submitted.Count == leaderSubmissions, "048 确认只暂存领队比例");
        Save(defaults);
        AssertRatio(submitted[^1], 0, 1000);
        Open(defaults, (w, _) =>
        {
            var low = (TextBox)w.FindName("LeaderMinPercentBox");
            var high = (TextBox)w.FindName("LeaderMaxPercentBox");
            Check(decimal.TryParse(low.Text, out var minimum) && minimum == 0 &&
                decimal.TryParse(high.Text, out var maximum) && maximum == 100, "048 重开读回零和百分百");
            low.Text = "25.0";
            high.Text = "47.5";
            Click(Button(w, "Confirm"));
        });
        AssertRatio(Snapshot(), 250, 475);
        Save(defaults);
        AssertRatio(submitted[^1], 250, 475);
        Open(defaults, (w, _) =>
        {
            Click(Button(w, "Reset"));
            Check(((TextBox)w.FindName("LeaderMinPercentBox")).Text == "12.5" &&
                ((TextBox)w.FindName("LeaderMaxPercentBox")).Text == "37.5", "048 恢复推荐比例");
            Click(Button(w, "Cancel"));
        });
        AssertRatio(Snapshot(), 250, 475);
        Open(defaults, (w, _) =>
        {
            Click(Button(w, "Reset"));
            Click(Button(w, "Confirm"));
        });
        AssertRatio(Snapshot(), 125, 375);

        string[] partyFields = ["DeputyMin", "DeputyMax", "OrdinaryMin", "OrdinaryMax"];
        string[] partyDefaults = ["1", "1", "2", "4"];
        string[] partyCustom = ["0", "5", "7", "10"];
        TextBox[] PartyInputs(Window window) => partyFields
            .Select(field => (TextBox?)window.FindName($"{field}Box")
                ?? throw new InvalidOperationException($"亲友相随缺少人数设置 {field}")).ToArray();
        void AssertParty(object draft, string[] values)
        {
            object settings = draft.GetType().GetProperty("AllianceOptions")!.GetValue(draft)!;
            var actual = partyFields.Select(field => (int)settings.GetType().GetProperty(field)!.GetValue(settings)!);
            Check(actual.SequenceEqual(values.Select(value => int.Parse(value))), "050 各队四项人数上下限状态");
        }
        int partySubmissions = submitted.Count;
        Open(defaults, (w, home) =>
        {
            var inputs = PartyInputs(w);
            Check(inputs.Select(input => input.Text).SequenceEqual(partyDefaults), "050 亲友相随显示四项推荐人数");
            var tabs = (TabControl)w.FindName("OptionsTabs");
            Reveal(w, inputs[0]);
            Layout((FrameworkElement)w.Content, new Size(510, 370));
            Check(((TabItem)tabs.SelectedItem).Name == "CompanionsTab" && inputs.All(input => input.ActualWidth > 20),
                "050 四项设置位于亲友相随页并可编辑");

            foreach (var (field, value) in new[] { (0,"-1"),(1,"6"),(2,"11"),(3,"1.5"),(0,"2"),(2,"5"),(3,"") })
            {
                string prior = inputs[field].Text;
                inputs[field].Text = value;
                tabs.SelectedItem = w.FindName("DestinationTab");
                Click(Button(w, "Confirm"));
                Check(((TabItem)tabs.SelectedItem).Name == "CompanionsTab" &&
                    !string.IsNullOrWhiteSpace(((TextBlock)w.FindName("ErrorText")).Text) &&
                    w.GetType().GetProperty("Result", Hidden)!.GetValue(w) is null,
                    $"050 拒绝非法字段 {partyFields[field]}={value}");
                inputs[field].Text = prior;
            }

            for (int index = 0; index < inputs.Length; index++) inputs[index].Text = partyCustom[index];
            Click(Button(w, "Confirm"));
            Check(home[2].Text == "60", "050 调整人数时全员比例仍是原值");
        });
        AssertParty(Snapshot(), partyCustom);
        AssertRatio(Snapshot(), 125, 375);
        Check(submitted.Count == partySubmissions, "050 确认只更新草稿");
        Save(defaults);
        AssertParty(submitted[^1], partyCustom);
        Open(defaults, (w, _) =>
        {
            var inputs = PartyInputs(w);
            Check(inputs.Select(input => input.Text).SequenceEqual(partyCustom), "050 重开显示保存的新人数");
            Click(Button(w, "Reset"));
            Check(inputs.Select(input => input.Text).SequenceEqual(partyDefaults), "050 恢复推荐重新填充四项");
            Click(Button(w, "Cancel"));
        });
        AssertParty(Snapshot(), partyCustom);
        Open(defaults, (w, _) =>
        {
            foreach (var input in PartyInputs(w)) input.Text = "0";
            Click(Button(w, "Confirm"));
        });
        AssertParty(Snapshot(), ["0", "0", "0", "0"]);
        Save(defaults);
        AssertParty(submitted[^1], ["0", "0", "0", "0"]);

        void AssertEscape(object draft, int ordinary, int influence)
        {
            object settings = draft.GetType().GetProperty("AllianceOptions")!.GetValue(draft)!;
            Check(Equals(settings.GetType().GetProperty("OrdinaryEscapePercent")!.GetValue(settings), ordinary) &&
                Equals(settings.GetType().GetProperty("EscapeInfluencePercent")!.GetValue(settings), influence),
                "053 读取普通俘虏突围率与修正强度");
        }
        int escapeSubmissions = submitted.Count;
        Open(defaults, (w, home) =>
        {
            var ordinary = (TextBox?)w.FindName("OrdinaryEscapePercentBox");
            var influence = (TextBox?)w.FindName("EscapeInfluencePercentBox");
            Check(ordinary?.Text == "50" && influence?.Text == "100", "053 新突围效果的推荐值");
            var tabs = (TabControl)w.FindName("OptionsTabs");
            Reveal(w, ordinary!);
            Layout((FrameworkElement)w.Content, new Size(510, 370));
            Check(((TabItem)tabs.SelectedItem).Name == "EscapeTab" && ordinary!.ActualWidth > 20 &&
                influence!.ActualWidth > 20, "053 两项在逃脱规则页可编辑");
            foreach (var (input, invalid) in new[] { (ordinary!, "-1"), (ordinary!, "101"),
                         (ordinary!, "50.5"), (influence!, "201"), (influence!, ""), (influence!, "-1") })
            {
                string valid = input.Text;
                input.Text = invalid;
                tabs.SelectedItem = w.FindName("DestinationTab");
                Click(Button(w, "Confirm"));
                Check(((TabItem)tabs.SelectedItem).Name == "EscapeTab" &&
                    !string.IsNullOrWhiteSpace(((TextBlock)w.FindName("ErrorText")).Text) &&
                    w.GetType().GetProperty("Result", Hidden)!.GetValue(w) is null,
                    $"053 拒绝非法突围值 {input.Name}={invalid}");
                input.Text = valid;
            }
            ordinary!.Text = "100";
            influence!.Text = "200";
            Click(Button(w, "Confirm"));
            Check(home[2].Text == "60", "053 突围参数与原全员名额独立");
        });
        AssertEscape(Snapshot(), 100, 200);
        AssertParty(Snapshot(), ["0", "0", "0", "0"]);
        Check(submitted.Count == escapeSubmissions, "053 确认仅更新草稿");
        Save(defaults);
        AssertEscape(submitted[^1], 100, 200);
        Open(defaults, (w, _) =>
        {
            var ordinary = (TextBox)w.FindName("OrdinaryEscapePercentBox");
            var influence = (TextBox)w.FindName("EscapeInfluencePercentBox");
            Check(ordinary.Text == "100" && influence.Text == "200", "053 重开显示已保存值");
            Click(Button(w, "Reset"));
            Check(ordinary.Text == "50" && influence.Text == "100", "053 恢复突围推荐值");
            Click(Button(w, "Cancel"));
        });
        AssertEscape(Snapshot(), 100, 200);
        Open(defaults, (w, _) =>
        {
            ((TextBox)w.FindName("OrdinaryEscapePercentBox")).Text = "0";
            ((TextBox)w.FindName("EscapeInfluencePercentBox")).Text = "0";
            Click(Button(w, "Confirm"));
        });
        AssertEscape(Snapshot(), 0, 0);
        Save(defaults);
        AssertEscape(submitted[^1], 0, 0);
        Console.WriteLine($"PASS B-E2E-01-alliance-advanced {passed} assertions");
    }

    private static void Click(ButtonBase button)
    {
        if (!button.IsEnabled) throw new InvalidOperationException($"不可操作 {button.Name}");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Capture(FrameworkElement view, Size size, string root, string name = "default.png")
    {
        const double scale = 1.25;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale),
            (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        if (view is UniformGrid)
        {
            var surface = new DrawingVisual();
            using (var draw = surface.RenderOpen())
            {
                draw.DrawRectangle(new SolidColorBrush(Color.FromRgb(251,247,240)), null, new Rect(size));
                draw.DrawRectangle(new VisualBrush(view) { Stretch = Stretch.None }, null, new Rect(size));
            }
            bmp.Render(surface);
        }
        else bmp.Render(view);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        var file = Path.Combine(root, name);
        if (File.Exists(file) && File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("截图不写入联接文件");
        using var output = File.Create(file);
        png.Save(output);
    }
}
