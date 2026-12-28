using System.Diagnostics;
using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;
using Microsoft.Web.WebView2.Wpf;

namespace NativeUiLayout;

internal sealed class BiliPageCases
{
    private readonly FrameworkElement _page;
    private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    private readonly List<long> _rooms = [];
    private readonly List<Action<string>> _statuses = [];
    private readonly List<Action<string, string>> _messages = [];
    private TaskCompletionSource? _opening;
    private int _saves;
    private bool _failSave, _failStart;
    private static T Field<T>(object owner, string name) => (T)owner.GetType().GetField(name, Members)!.GetValue(owner)!;
    private T Get<T>(string name) => Field<T>(_page, name);
    private string Status => Get<TextBlock>("_status").Text;
    private DataGrid Table => Get<DataGrid>("_table");
    private Button Connect => Get<Button>("_connect");
    private Button Disconnect => Get<Button>("_disconnect");
    private Window? Overlay => Get<Window?>("_overlay");

    private BiliPageCases(string directory)
    {
        var type = typeof(App).Assembly.GetType("LiKanhaiTools.Native.NativeBiliPreview", true)!;
        Func<long, Action<string>, Action<string, string>, Task> start = (id, state, message) =>
        {
            _rooms.Add(id);
            _statuses.Add(state);
            _messages.Add(message);
            if (_failStart) return Task.FromException(new IOException("fixture-start"));
            if (_opening != null) return _opening.Task;
            state("已连接直播间 " + id);
            return Task.CompletedTask;
        };
        Func<Task> stop = () => Task.CompletedTask;
        Action save = () =>
        {
            ++_saves;
            if (_failSave) throw new IOException("fixture-save");
        };
        _page = (FrameworkElement)Activator.CreateInstance(type, Members, null, [directory, start, stop, save], null)!;
    }

    private static void Require(bool condition, string why)
    {
        if (!condition) throw new InvalidOperationException(why);
    }

    private void Pump()
    {
        _page.UpdateLayout();
        _page.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        _page.UpdateLayout();
    }

    private void Wait(Task task, int timeoutSeconds = 5)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(timeoutSeconds)) Pump();
        if (task.Exception is not null) throw task.Exception;
        Require(task.IsCompletedSuccessfully, "Bili task did not complete");
        Pump();
    }

    private Task Invoke(string method) =>
        (Task)_page.GetType().GetMethod(method, Members)!.Invoke(_page, null)!;

    private void Click(Button button)
    {
        Require(button.IsEnabled && button.IsVisible, "Inactive " + button.Content);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Pump();
    }

    private void ChooseTab(int index)
    {
        var tabs = ((Grid)((UserControl)_page).Content).Children.OfType<TabControl>().Single();
        tabs.SelectedIndex = index;
        Pump();
    }

    private void Open(string input = "987")
    {
        Get<TextBox>("_room").Text = input;
        Click(Connect);
    }

    private void Execute(int n, string folder)
    {
        switch (n)
        {
            case 1:
                Open("https://live.bilibili.com.invalid/123");
                Require(_rooms.Count == 0 && Connect.IsEnabled && Status.Contains("请输入"), "Rejected host");
                break;
            case 2:
                Open("https://live.bilibili.com/456?foo=1");
                Require(_rooms.SequenceEqual(new long[] {456}) && !Connect.IsEnabled && Disconnect.IsEnabled, "URL parse");
                break;
            case 3:
                _failStart = true;
                Open();
                Require(Connect.IsEnabled && !Disconnect.IsEnabled && Status.Contains("fixture-start"), "Failed start");
                _failStart = false;
                Open("988");
                _messages[1]("测试", "重试成功");
                Pump();
                Require(_rooms.SequenceEqual(new long[] {987, 988}) && Table.Items.Count == 1, "Retry");
                break;
            case 4:
                _opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Open();
                Require(Disconnect.IsEnabled && !Connect.IsEnabled, "Connecting controls");
                Wait(Invoke("ConnectAsync"));
                Require(_rooms.Count == 1, "Repeated start");
                Click(Disconnect);
                _opening.TrySetResult();
                _statuses[0]("已连接直播间 987");
                _messages[0]("旧观众", "迟到");
                Pump();
                Require(Table.Items.Count == 0 && Connect.IsEnabled && !Disconnect.IsEnabled &&
                    !Status.Contains("正在接收"), "Late connection after disconnect");
                break;
            case 5:
                Open();
                Click(Disconnect);
                Open();
                _messages[0]("旧观众", "旧消息");
                _statuses[0]("连接失败：旧回调");
                _statuses[0]("已断开");
                _messages[1]("测试观众", "新消息");
                Pump();
                Require(Table.Items.Count == 1 && !Connect.IsEnabled && Disconnect.IsEnabled &&
                    !Status.Contains("旧回调"), "Same room stale delivery");
                Get<TextBox>("_filter").Text = "新消息";
                Pump();
                Require(Table.Items.Count == 1, "Only current message");
                break;
            case 6:
                ChooseTab(1);
                var box = Get<Dictionary<string, CheckBox>>("_featureBoxes")["gold"];
                bool before = box.IsChecked == true;
                _failSave = true;
                box.IsChecked = !before;
                Pump();
                var settings = Get<object>("_settings");
                var features = (IReadOnlyDictionary<string, bool>)settings.GetType().GetProperty("Features")!.GetValue(settings)!;
                Require(box.IsChecked == before && features.GetValueOrDefault("gold", true) == before &&
                    _saves == 1 && Status.Contains("fixture-save"), "Feature rollback");
                break;
            case 7:
                ChooseTab(1);
                var toggle = Get<Dictionary<string, CheckBox>>("_featureBoxes")["food"];
                bool enabled = toggle.IsChecked == true;
                toggle.IsChecked = !enabled;
                Pump();
                Require(toggle.IsChecked != enabled && _saves == 1 && !Status.Contains("保存失败"), "Feature saved once");
                break;
            case 8:
                Open();
                _messages[0]("甲", "第一条");
                _messages[0]("乙", "第二条");
                Pump();
                Require(Table.Items.Count == 2, "Delivery");
                Get<TextBox>("_filter").Text = " 第二 ";
                Pump();
                Require(Table.Items.Count == 1 && Get<TextBlock>("_count").Text.Contains("已接收 2 条"), "Filtered count");
                break;
            case 9:
                Open();
                ChooseTab(2);
                Click(Get<Button>("_overlayButton"));
                var overlay = Overlay ?? throw new Exception("Missing overlay");
                Require(overlay.IsVisible && Field<DispatcherTimer>(overlay, "_headerTimer").IsEnabled &&
                    Field<DispatcherTimer>(overlay, "_lineTimer").IsEnabled && Get<DispatcherTimer>("_tick").IsEnabled,
                    "Overlay startup");
                Wait(Invoke("CloseAsync"));
                _statuses[0]("已连接直播间 987");
                _messages[0]("过期", "迟到");
                Pump();
                Require(!overlay.IsVisible && Overlay is null && !Field<DispatcherTimer>(overlay, "_headerTimer").IsEnabled &&
                    !Field<DispatcherTimer>(overlay, "_lineTimer").IsEnabled && !Get<DispatcherTimer>("_tick").IsEnabled &&
                    Table.Items.Count == 0, "Overlay cleanup");
                break;
            case 10:
                var platform = Get<ComboBox>("_platform");
                Require(platform.IsEnabled && platform.IsVisible && platform.SelectedIndex == 0 &&
                    platform.Items.Count == 2, "Bilibili default");
                Open("https://live.douyin.com/987");
                Require(_rooms.Count == 0 && Connect.IsEnabled, "Bilibili accepted a Douyin URL");
                Open("https://live.bilibili.com/987");
                Require(_rooms.Count == 1 && !platform.IsEnabled, "Bilibili did not lock platform");
                Click(Disconnect);
                Require(platform.IsEnabled, "Platform remained locked after stop");
                platform.SelectedIndex = 1;
                Pump();
                Open("https://live.bilibili.com/987");
                Open("https://live.douyin.com.invalid/987");
                Require(_rooms.Count == 1 && Connect.IsEnabled, "Douyin accepted a foreign URL");
                Open("https://live.douyin.com/987?from=live");
                Require(_rooms.SequenceEqual(new long[] {987, 987}) && !platform.IsEnabled &&
                    !Connect.IsEnabled && Disconnect.IsEnabled, "Douyin start");
                _statuses[0]("连接失败：旧回调");
                _messages[0]("观众甲", "旧弹幕");
                _messages[1]("观众乙", "当前弹幕");
                Pump();
                Require(Table.Items.Count == 1 && !Status.Contains("旧回调"), "Mixed platform callbacks");
                Get<TextBox>("_filter").Text = "观众乙";
                Pump();
                Require(Table.Items.Count == 1, "Douyin viewer filter");
                Click(Disconnect);
                platform.SelectedIndex = 0;
                Open("987");
                _messages[1]("观众乙", "抖音迟到");
                _messages[2]("观众甲", "返回B站");
                Get<TextBox>("_filter").Text = "返回B站";
                Pump();
                Require(_rooms.Count == 3 && Table.Items.Count == 1 && Disconnect.IsEnabled,
                    "Bilibili reconnect");
                Get<TextBox>("_filter").Text = "抖音迟到";
                Pump();
                Require(Table.Items.Count == 0, "Stale Douyin delivery after platform switch");
                break;
            case 11:
                VerifyBrowser(folder);
                VerifyNativePointRoster(folder);
                break;
            case 12:
                VerifyOverlayLayouts(folder);
                break;
        }
    }

    private void VerifyOverlayLayouts(string folder)
    {
        var infrastructure = Assembly.Load("Kanhai.Infrastructure");
        var styleType = infrastructure.GetType("LiKanhaiTools.Native.Overlay.OverlayStyle", true)!;
        var modeType = infrastructure.GetType("LiKanhaiTools.Native.Overlay.OverlayMode", true)!;
        var layout = infrastructure.GetType("LiKanhaiTools.Native.Overlay.OverlayLayout", true)!;
        var window = typeof(App).Assembly.GetType("LiKanhaiTools.Native.Overlay.NativeOverlayWindow", true)!;
        object Style(string name, int opacity, int split)
        {
            var style = Activator.CreateInstance(styleType, ["Microsoft YaHei UI", 20, 21, "#FFE2A0", "#FFFFFF", 4, 40, 8, 1])!;
            styleType.GetProperty("Layout", Members)!.SetValue(style, Enum.Parse(layout, name));
            styleType.GetProperty("VerticalBackgroundColor", Members)!.SetValue(style, "#204060");
            styleType.GetProperty("VerticalBackgroundOpacity", Members)!.SetValue(style, opacity);
            styleType.GetProperty("VerticalSplitPercent", Members)!.SetValue(style, split);
            return style;
        }
        Window Create(string name, int width, int height, string mode = "CaptureOpaque", int split = 58, int fontSize = 0)
        {
            var style = Style(name, 0, split);
            if (fontSize > 0)
            {
                styleType.GetProperty("HeaderSize", Members)!.SetValue(style, fontSize);
                styleType.GetProperty("ResultSize", Members)!.SetValue(style, fontSize);
            }
            var overlay = (Window)Activator.CreateInstance(window, [Enum.Parse(modeType, mode), style])!;
            overlay.Width = width;
            overlay.Height = height;
            overlay.ShowActivated = false;
            return overlay;
        }
        string[] results =
        [
            "武将查询 · 赵云\n所在城市：成都｜身份：太守\n统率 96　武力 96　智力 77",
            "资源指令 · 洛阳\n兵力 +1200　18,600 → 19,800\n扣除 3 积分，余额 42 积分",
            "资源指令 · 成都\n粮草 +3400　54,620 → 58,020",
        ];
        const string additionalRules = "弹幕规则｜每城分别计时\n"
            + "增加兵力：洛阳　每次 1200 兵\n冷却 30 秒\n"
            + "增加金钱：成都　每次 2500 金\n冷却 10 秒\n"
            + "增加粮草：许昌　每次 3400 粮\n冷却 20 秒\n"
            + "查询五维：赵云\n查询战绩：关羽\n查询积分：我的积分\n"
            + "命令中的冒号支持中英文";
        string evidence = Path.GetFullPath(Path.Combine(folder, "../.."));
        var settings = Get<object>("_settings");
        var overlaySettings = settings.GetType().GetProperty("Overlay", Members)!.GetValue(settings)!;
        var headerMethod = _page.GetType().GetMethod("OverlayHeader", Members)!;
        string Header() => (string)headerMethod.Invoke(_page, null)!;
        var classicHeader = Header();
        foreach (var (key, value) in new (string, int)[]
        {
            ("TroopAmount", 1200), ("GoldAmount", 2500), ("FoodAmount", 3400),
            ("TroopCooldownSeconds", 30), ("GoldCooldownSeconds", 10), ("FoodCooldownSeconds", 20),
        })
            settings.GetType().GetProperty(key, Members)!.SetValue(settings, value);
        overlaySettings.GetType().GetProperty("Layout", Members)!.SetValue(overlaySettings, "竖向长条");
        overlaySettings.GetType().GetProperty("VerticalRules", Members)!.SetValue(overlaySettings, additionalRules);
        var verticalHeader = Header();
        Require(verticalHeader.Contains("每次 +1200 兵力 · 冷却 30 秒") &&
            verticalHeader.Contains("每次 +2500 金钱 · 冷却 10 秒") &&
            verticalHeader.Contains("每次 +3400 粮草 · 冷却 20 秒"),
            "automatically generated rules must include the actual resource amounts and cooldowns");
        var setHeader = window.GetMethod("SetHeader", Members)!;
        var showResults = window.GetMethod("ShowResults", Members)!;
        var classic = Create("Classic", 920, 360);
        try
        {
            classic.Show();
            setHeader.Invoke(classic, [classicHeader]);
            showResults.Invoke(classic, [results]);
            Pump();
            Require(classic.ActualWidth >= 900 && !Program.Descendants<FrameworkElement>(classic).Any(
                element => System.Windows.Automation.AutomationProperties.GetAutomationId(element) == "OverlayVerticalRules"),
                "classic overlay changed after adding the optional layout");
            EffectCases.Capture((FrameworkElement)classic.Content, Path.Combine(evidence, "overlay-classic.png"));
        }
        finally { classic.Close(); }

        var vertical = Create("VerticalStrip", 360, 800, "DesktopTransparent");
        try
        {
            vertical.Show();
            setHeader.Invoke(vertical, [verticalHeader]);
            showResults.Invoke(vertical, [results]);
            Pump();
            FrameworkElement Region(string id) => Program.Descendants<FrameworkElement>(vertical).Single(
                element => System.Windows.Automation.AutomationProperties.GetAutomationId(element) == id);
            var ruleRegion = Region("OverlayVerticalRules");
            var resultRegion = Region("OverlayVerticalResults");
            Require(vertical.ActualWidth <= 370 && vertical.ActualHeight >= 780 && ruleRegion.IsVisible && resultRegion.IsVisible &&
                ruleRegion.ActualWidth > 270 && resultRegion.ActualWidth > 270 &&
                ruleRegion.TranslatePoint(new Point(0, ruleRegion.ActualHeight), vertical).Y <=
                resultRegion.TranslatePoint(new Point(), vertical).Y, "vertical rules and results should occupy clear non-overlapping regions");
            var ruleText = Program.Descendants<TextBlock>(ruleRegion).First(text => text.Text.Contains("增加兵力：洛阳"));
            var resourceResult = Program.Descendants<TextBlock>(resultRegion).First(text => text.Text.Contains("资源指令 · 洛阳"));
            Require(ruleText.Text.Contains('\n') && ruleText.FontSize >= 18 && resourceResult.IsVisible &&
                resourceResult.FontSize >= 18 && resourceResult.TextWrapping == TextWrapping.Wrap,
                "multiline rules and resource results must be readable at narrow width");
            EffectCases.Capture((FrameworkElement)vertical.Content, Path.Combine(evidence, "overlay-vertical.png"));
            System.Windows.Media.Color Card(FrameworkElement region)
            {
                var panel = (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(region);
                return ((System.Windows.Media.SolidColorBrush)((Border)System.Windows.Media.VisualTreeHelper.GetParent(panel)).Background).Color;
            }
            Require(vertical.AllowsTransparency && Card(ruleRegion).A == 0 && Card(resultRegion).A == 0,
                "desktop transparent mode must clear both actual panel backgrounds");
            var splitter = (System.Windows.Controls.Primitives.Thumb)Region("OverlayVerticalSplitter");
            var center = new Point(splitter.ActualWidth / 2, splitter.ActualHeight / 2);
            Require(splitter.InputHitTest(center) is not null && splitter.IsVisible, "transparent splitter must be hittable");
            int? committed = null;
            var splitChanged = window.GetProperty("VerticalSplitChanged", Members);
            if (splitChanged is not null)
                splitChanged.SetValue(vertical, (Action<int>)(value => committed = value));
            else
                window.GetEvent("VerticalSplitChanged", Members)!.AddMethod!.Invoke(vertical, [(Action<int>)(value => committed = value)]);
            var previousHeight = ruleRegion.ActualHeight;
            Drag(splitter, -100);
            Pump();
            Require(committed is >= 20 and < 58 && ruleRegion.ActualHeight < previousHeight,
                "vertical drag must resize rule region and commit a bounded split");
            var selected = committed!.Value;
            window.GetMethod("SetStyle", Members)!.Invoke(vertical, [Style("VerticalStrip", 40, selected)]);
            Pump();
            var tinted = Card(ruleRegion);
            Require(tinted.A == 102 && tinted.R == 32 && tinted.G == 64 && tinted.B == 96 &&
                Card(resultRegion) == tinted && ruleText.Opacity == 1 && resourceResult.Opacity == 1,
                "configured 40% fill must tint both panels while independent text stays opaque");
            EffectCases.Capture((FrameworkElement)vertical.Content, Path.Combine(evidence, "overlay-vertical-tinted.png"));
            var reopened = Create("VerticalStrip", 360, 680, split: selected);
            try
            {
                reopened.Show();
                Pump();
                var reopenedSplit = Program.Descendants<System.Windows.Controls.Primitives.Thumb>(reopened).Single(
                    item => System.Windows.Automation.AutomationProperties.GetAutomationId(item) == "OverlayVerticalSplitter");
                double ratio = reopenedSplit.TranslatePoint(new Point(), reopened).Y / reopened.ActualHeight;
                Require(!reopened.AllowsTransparency && Math.Abs(ratio - selected / 100d) < 0.065,
                    "resizing by reopening must respect the saved proportion and preserve opaque capture");
            }
            finally { reopened.Close(); }
            var ruleInitial = ruleText.TranslatePoint(new Point(), vertical);
            var resultInitial = resourceResult.TranslatePoint(new Point(), vertical);
            var scroll = vertical.GetType().GetMethod("ScrollHeader", Members)!;
            for (int step = 0; step < 55; step++) scroll.Invoke(vertical, null);
            Pump();
            var ruleMoved = ruleText.TranslatePoint(new Point(), vertical);
            var resultStill = resourceResult.TranslatePoint(new Point(), vertical);
            Require(ruleMoved.Y < ruleInitial.Y && Math.Abs(ruleMoved.X - ruleInitial.X) < 1 && resultInitial == resultStill,
                "rules must scroll vertically without moving or erasing the results");
            EffectCases.Capture((FrameworkElement)vertical.Content, Path.Combine(evidence, "overlay-vertical-scrolled.png"));
            window.GetMethod("SetStyle", Members)!.Invoke(vertical, [Style("Classic", 0, 58)]);
            Pump();
            Require(!Program.Descendants<FrameworkElement>(vertical).Any(element => element.IsVisible &&
                System.Windows.Automation.AutomationProperties.GetAutomationId(element) == "OverlayVerticalRules"),
                "switching back to the classic layout should restore the existing rendering");
        }
        finally { vertical.Close(); }

        var compact = Create("VerticalStrip", 200, 220, "DesktopTransparent", fontSize: 30);
        try
        {
            compact.Show();
            setHeader.Invoke(compact, [verticalHeader]);
            showResults.Invoke(compact, [results]);
            Pump();
            FrameworkElement CompactRegion(string id) => Program.Descendants<FrameworkElement>(compact).Single(
                item => System.Windows.Automation.AutomationProperties.GetAutomationId(item) == id);
            var thumb = (System.Windows.Controls.Primitives.Thumb)CompactRegion("OverlayVerticalSplitter");
            var ruleView = CompactRegion("OverlayVerticalRules");
            var resultView = CompactRegion("OverlayVerticalResults");
            foreach (double distance in new[] { -1000d, 1000d })
            {
                Drag(thumb, distance);
                Pump();
                Require(ruleView.ActualHeight >= 33 && resultView.ActualHeight >= 33 &&
                    Program.Descendants<TextBlock>(ruleView).Any(item => item.IsVisible && item.FontSize == 30) &&
                    Program.Descendants<TextBlock>(resultView).Any(item => item.IsVisible && item.FontSize == 30),
                    "minimum size and extreme split must preserve a readable line in both regions at large font size");
            }
        }
        finally { compact.Close(); }

        var toggleOverlay = _page.GetType().GetMethod("ToggleOverlay", Members)!;
        void Toggle()
        {
            toggleOverlay.Invoke(_page, null);
            Pump();
        }
        FrameworkElement Splitter(Window overlay) => Program.Descendants<System.Windows.Controls.Primitives.Thumb>(overlay).Single(
            item => System.Windows.Automation.AutomationProperties.GetAutomationId(item) == "OverlayVerticalSplitter");
        int StoredSplit()
        {
            var stored = Get<object>("_settings");
            var style = stored.GetType().GetProperty("Overlay", Members)!.GetValue(stored)!;
            return (int)style.GetType().GetProperty("VerticalSplitPercent", Members)!.GetValue(style)!;
        }
        Toggle();
        try
        {
            Require(Overlay is { IsVisible: true }, "page failed to start the vertical overlay");
            var original = StoredSplit();
            var before = _saves;
            var thumb = (System.Windows.Controls.Primitives.Thumb)Splitter(Overlay!);
            Drag(thumb, -90);
            Pump();
            var saved = StoredSplit();
            Require(_saves == before + 1 && saved >= 20 && saved < original,
                "completed real overlay drag must write the changed split through page settings");
            var acceptedTop = thumb.TranslatePoint(new Point(), Overlay!).Y;
            _failSave = true;
            try
            {
                Drag(thumb, 60);
                Pump();
                Require(StoredSplit() == saved && Math.Abs(thumb.TranslatePoint(new Point(), Overlay!).Y - acceptedTop) < 2,
                    "failed config write must preserve saved split and restore live layout");
            }
            finally { _failSave = false; }
            Toggle();
            Toggle();
            Require(Overlay is { IsVisible: true } &&
                Math.Abs(Splitter(Overlay).TranslatePoint(new Point(), Overlay).Y - acceptedTop) < 2,
                "reopened overlay must use the split saved by the actual drag");
        }
        finally { if (Overlay is not null) Toggle(); }
    }

    private static void Drag(System.Windows.Controls.Primitives.Thumb thumb, double pixels)
    {
        thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0)
            { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragStartedEvent });
        thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(0, pixels)
            { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(0, pixels, false)
            { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragCompletedEvent });
    }

    // Reuse only this suite's known synthetic log and private blank WebView profile.
    internal static void CheckDualFixture(string folder, string relative)
    {
        if (!Directory.Exists(folder)) return;
        string checks = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
        string expected = Path.Combine(checks, "fixtures", "dual-live", relative);
        if (!checks.EndsWith(@"\outputs\dev\栗子看海工具\2.0.5\checks", StringComparison.OrdinalIgnoreCase) ||
            !expected.Equals(folder, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Unexpected existing fixture");
        for (DirectoryInfo? node = new(folder); node != null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked fixture parent");
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new(folder));
        while (pending.TryPop(out var directory))
        {
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                string path = Path.GetRelativePath(folder, entry.FullName);
                bool report = entry is FileInfo && Path.GetDirectoryName(path) == "logs" &&
                    entry.Name.StartsWith("bili-native-", StringComparison.Ordinal) && entry.Extension == ".log";
                bool browser = relative == @"config\B-E2E-11-browser" &&
                    ((entry is DirectoryInfo && path is "blank-profile" or @"blank-profile\EBWebView") ||
                    path.StartsWith(@"blank-profile\EBWebView\", StringComparison.Ordinal));
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    !(report || browser || (entry is DirectoryInfo && path == "logs")))
                    throw new IOException("Unexpected or linked fixture content");
                if (entry is DirectoryInfo sub) pending.Push(sub);
                else File.Open(entry.FullName, FileMode.Open, FileAccess.Read, FileShare.None).Dispose();
            }
        }
    }

    private void VerifyBrowser(string folder)
    {
        var profile = Path.Combine(folder, "blank-profile");
        var map = new MapTerrainPage();
        void CheckMapView()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64");
            Require(File.Exists(Path.Combine(root, "native", "WebView2Loader.dll")), "Missing loader");
            var method = map.GetType().GetMethod("CreateEmbeddedView", Members)!;
            var view = (WebView2)method.Invoke(map, [root])!;
            Require(view.CoreWebView2 is null, "Map unexpectedly navigated");
            map.GetType().GetMethod("ReleaseView", Members)!.Invoke(map, null);
            Require(Field<WebView2?>(map, "_editorView") is null, "Map view retained");
        }

        CheckMapView();
        var type = typeof(App).Assembly.GetType("LiKanhaiTools.Native.DouyinLiveWindow", true)!;
        var statuses = new List<string>();
        var toggleButton = Get<Button>("_douyinRoom");
        var currentRoom = _page.GetType().GetField("_douyin", Members)!;
        var updateButton = _page.GetType().GetMethod("UpdateDouyinRoomButton", Members)!;
        void StatusChanged(string status)
        {
            statuses.Add(status);
            updateButton.Invoke(_page, null);
        }
        var messages = new DanmakuPointsContracts.DouyinVisibilityFixture();
        var window = (Window)Activator.CreateInstance(type, Members, null,
            [456L, (Action<string>)StatusChanged, messages.Receiver], null)!;
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = Window.GetWindow(_page)!;
        try
        {
            window.Owner = owner;
            window.ShowActivated = false;
            window.Show();
            var task = (Task)type.GetMethod("InitializeAsync", Members)!.Invoke(window, [profile])!;
            Wait(task, 30);
            var core = Field<WebView2>(window, "_view").CoreWebView2;
            core.Environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
            Require(core.Source is "" or "about:blank" && core.Profile.IsInPrivateModeEnabled && core.IsMuted,
                "Expected a muted, private, blank view");
            Require(!core.Settings.IsWebMessageEnabled && !core.Settings.IsPasswordAutosaveEnabled &&
                !core.Settings.IsGeneralAutofillEnabled && !core.Settings.AreDevToolsEnabled, "Unexpected web permissions");
            Require(Field<System.Collections.ICollection>(window, "_receivers").Count == 3 && statuses.Count == 0,
                "Missing CDP events or false connection status");
            string Script(string code)
            {
                var result = core.ExecuteScriptAsync(code);
                Wait(result);
                return result.GetAwaiter().GetResult();
            }
            Require(Script("!document.querySelector('[data-index]') && !window.name") == "true",
                "Expected new blank WebView document");
            Script("""
                document.body.innerHTML = '<div class="webcast-chatroom___list">' +
                  '<div data-index="10"><div class="webcast-chatroom___item"><div class="webcast-chatroom___item-wrapper">' +
                  '<span>测试甲：</span><span><span class="webcast-chatroom___content-with-emoji-text">查询战绩：赵云</span></span>' +
                  '</div></div></div><div data-index="11"><span>已进入直播间</span></div></div>' +
                  '<div data-index="12"><span>外部</span><span class="webcast-chatroom___content-with-emoji-text">其他</span></div>';
                """);
            var script = (string)type.GetField("ReadChatScript", Members | BindingFlags.Static)!.GetRawConstantValue()!;
            using var extracted = System.Text.Json.JsonDocument.Parse(Script(script));
            var rows = extracted.RootElement;
            Require(rows.GetArrayLength() == 1 && rows[0][0].GetInt32() == 10 &&
                rows[0][1].GetString() == "测试甲" && rows[0][2].GetString() == "查询战绩：赵云",
                "DOM fallback lost chat or matched non-chat markup");
            CheckMapView();
            Get<ComboBox>("_platform").SelectedIndex = 1;
            currentRoom.SetValue(_page, window);
            var deliver = type.GetMethod("Deliver", Members)!;
            var toggle = type.GetMethod("ToggleRoomVisibility", Members)!;
            var canToggle = type.GetProperty("CanToggleRoomVisibility", Members)!;
            void Deliver(object message) => deliver.Invoke(window, [message]);
            void Toggle() => toggle.Invoke(window, null);
            bool CanToggle() => (bool)canToggle.GetValue(window)!;

            Deliver(messages.History());
            Deliver(messages.Identity());
            Deliver(messages.Gift());
            Deliver(messages.Reconciled());
            Deliver(messages.BalanceIdentity(null));
            Require(window.IsVisible && !CanToggle() && toggleButton.Visibility == Visibility.Collapsed,
                "History, identity-only or gift hid the room or exposed the visibility button");
            Deliver(messages.Page("首次新弹幕"));
            Require(Equals(toggleButton.Content, "显示抖音网页") && CanToggle() && !exited.Task.IsCompleted &&
                ReferenceEquals(core, Field<WebView2>(window, "_view").CoreWebView2),
                "First confirmed chat failed to hide or changed the room controller");
            Require(Script("document.querySelector('[data-index]').dataset.index") == "\"10\"",
                "Hidden controller lost the same document or could no longer execute its offline poll script");
            var visibility = Script("document.visibilityState");
            Require(visibility == "\"visible\"", "Concealed WebView stopped rendering, visibility=" + visibility);
            Script("""
                window.setTimeout(() => {
                  if (document.visibilityState !== 'visible') return;
                  const fresh = document.querySelector('[data-index]').cloneNode(true);
                  fresh.dataset.index = '13';
                  fresh.querySelector('.webcast-chatroom___content-with-emoji-text').textContent = '收起后的新弹幕';
                  document.querySelector('.webcast-chatroom___list').appendChild(fresh);
                }, 100);
                """);
            var timer = Stopwatch.StartNew();
            while (Script("document.querySelector('[data-index=\"13\"]') !== null") != "true")
                Require(timer.Elapsed < TimeSpan.FromSeconds(5), "The local page did not render its next chat after concealment");
            using var nextRows = System.Text.Json.JsonDocument.Parse(Script(script));
            string next = nextRows.RootElement.EnumerateArray().Single(row => row[0].GetInt32() == 13)[2].GetString()!;
            Deliver(messages.Page(next));
            Require(Equals(toggleButton.Content, "显示抖音网页") && messages.Received.TakeLast(2).SequenceEqual(new[]
                { "首次新弹幕", "收起后的新弹幕" }), "Same hidden session stopped delivering new chat");
            Require(Equals(toggleButton.Content, "显示抖音网页"), "Hidden session has no show action");
            Click(toggleButton);
            Deliver(messages.Push("手动显示后的弹幕"));
            Require(window.IsVisible && Equals(toggleButton.Content, "隐藏抖音网页") &&
                messages.Received.Last() == "手动显示后的弹幕",
                "A later chat hid the manually reopened room");
            Click(toggleButton);
            Require(Equals(toggleButton.Content, "显示抖音网页") && Script("document.visibilityState") == "\"visible\"",
                "Manual hide stopped the room rendering after reopening");
            try
            {
                owner.WindowState = WindowState.Minimized;
                Pump();
                Require(Script("document.visibilityState") == "\"visible\"",
                    "Minimizing the main window stopped the concealed page rendering");
            }
            finally { owner.WindowState = WindowState.Normal; }
            ((IDisposable)window).Dispose();
            Deliver(messages.Push("断开后的迟到弹幕"));
            Toggle();
            Require(!window.IsVisible && !CanToggle() && messages.Received.Last() == "手动显示后的弹幕",
                "Manual disconnect did not block late messages and reopening");
        }
        finally
        {
            currentRoom.SetValue(_page, null);
            updateButton.Invoke(_page, null);
            ((IDisposable)window).Dispose();
        }
        Wait(exited.Task, 15);
        Require(!window.IsVisible && Field<System.Collections.ICollection>(window, "_receivers").Count == 0,
            "Browser event receiver retained");
        using var balanceRoom = (IDisposable)Activator.CreateInstance(type, Members, null,
            [456L, (Action<string>)statuses.Add, messages.Receiver], null)!;
        type.GetMethod("Deliver", Members)!.Invoke(balanceRoom, [messages.BalanceIdentity("101")]);
        Require((bool)type.GetProperty("CanToggleRoomVisibility", Members)!.GetValue(balanceRoom)! &&
            messages.Received.Last() == "查询积分", "Fresh UID balance query did not qualify as a received chat");

        using var timestamplessRoom = (IDisposable)Activator.CreateInstance(type, Members, null,
            [456L, (Action<string>)statuses.Add, messages.Receiver], null)!;
        var timestamplessWindow = (Window)timestamplessRoom;
        var deliverTimestampless = type.GetMethod("Deliver", Members)!;
        var canToggleTimestampless = type.GetProperty("CanToggleRoomVisibility", Members)!;
        deliverTimestampless.Invoke(timestamplessRoom, [messages.TimestamplessPush("无账号无时间戳弹幕", null, "456-98")]);
        Require(!(bool)canToggleTimestampless.GetValue(timestamplessRoom)!,
            "Unidentified timestampless WebSocket chat must not qualify as confirmed chat");
        deliverTimestampless.Invoke(timestamplessRoom, [messages.TimestamplessPush("无时间戳弹幕", "101", "456-99")]);
        Require((bool)canToggleTimestampless.GetValue(timestamplessRoom)! && !timestamplessWindow.IsVisible &&
            messages.Received.Last() == "无时间戳弹幕",
            "Identified timestampless WebSocket chat did not qualify as confirmed chat");
        deliverTimestampless.Invoke(timestamplessRoom, [messages.TimestamplessPush("隐藏后无时间戳弹幕", "101", "456-100")]);
        Require((bool)canToggleTimestampless.GetValue(timestamplessRoom)! && !timestamplessWindow.IsVisible &&
            messages.Received.Last() == "隐藏后无时间戳弹幕",
            "Hidden Douyin room stopped delivering timestampless WebSocket chat");
    }

    private void VerifyNativePointRoster(string folder)
    {
        string game = Path.Combine(folder, "synthetic-profile");
        string shared = Path.Combine(game, "0010_SC", "fixdataex.s14");
        string saves = Directory.CreateDirectory(Path.Combine(game, "Profile", "fixture-account", "Saves")).FullName;
        string roster = Path.Combine(saves, "editdataexSC.s14");
        const int recordSize = 1153;
        var bytes = new byte[150 * recordSize];
        for (int i = 0; i < 150; i++) bytes[i * recordSize + 2] = 4;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, 3001);
        Encoding.Unicode.GetBytes("山").CopyTo(bytes, 4);
        Encoding.Unicode.GetBytes("海").CopyTo(bytes, 22);
        File.WriteAllBytes(roster, bytes);

        var sourceProperty = _page.GetType().GetProperty("PointRosterSource", Members)!;
        var source = Activator.CreateInstance(sourceProperty.PropertyType, Members, null, [(Func<string>)(() => shared)], null);
        sourceProperty.SetValue(_page, source);

        Wait(Get<Task>("_pointReady"));
        var store = Get<object>("_points");
        var storeType = store.GetType();
        var rules = storeType.GetMethod("Settings")!.Invoke(store, null)!;
        rules.GetType().GetProperty("Enabled")!.SetValue(rules, true);
        storeType.GetMethod("Save")!.Invoke(store, [rules]);
        var remember = storeType.GetMethod("Remember")!;
        var viewer = Activator.CreateInstance(remember.GetParameters()[0].ParameterType,
            ["bili", "12345", "合成水友"]);
        remember.Invoke(store, [viewer, true]);

        var tabs = Program.Descendants<TabControl>(_page).Single();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(item => Equals(item.Header, "水友积分"));
        Pump();
        var accounts = Get<DataGrid>("_accounts");
        var picker = Get<ComboBox>("_pointOfficer");
        var clock = Stopwatch.StartNew();
        void Until(Func<bool> ready, string failure)
        {
            clock.Restart();
            while (!ready() && clock.Elapsed.TotalSeconds < 5) Pump();
            Require(ready(), failure);
        }
        Button Action(string label) => Program.Descendants<Button>(_page).Single(b => Equals(b.Content, label));
        Until(() => accounts.Items.Count == 1 && accounts.IsEnabled, "Synthetic viewer was not loaded");
        accounts.SelectedIndex = 0;
        var menu = accounts.ContextMenu!;
        var opening = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), Members,
            null, [accounts, true, -1d, -1d], null)!;
        accounts.RaiseEvent(opening);
        Require(!opening.Handled, "Synthetic point roster context menu was rejected");
        menu.PlacementTarget = accounts;
        menu.IsOpen = true;
        var bindForm = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "绑定武将"));
        typeof(MenuItem).GetMethod("OnClick", Members)!.Invoke(bindForm, null);
        Pump();

        Click(Action("读取武将"));
        Until(() => picker.Items.Count == 1 && picker.IsEnabled, "Configured account roster did not load without a campaign");
        picker.SelectedIndex = 0;
        Pump();
        Require(picker.Text.Contains("山海") && picker.Text.Contains("3001"), "Native roster picker lost ID or name");
        Click(Action("长期绑定"));
        var note = Get<TextBlock>("_pointNote");
        Until(() => accounts.IsEnabled && note.Text.Contains("等待战绩确认"),
            "Native file selection did not produce a pending permanent binding without a battle database");
        Require(File.ReadAllBytes(roster).SequenceEqual(bytes), "WPF native roster path changed the source bytes");
    }

    public static void Run(string path, int? selectedCase)
    {
        Directory.CreateDirectory(path);
        string[] names = ["host", "url", "retry", "cancel", "reconnect", "rollback", "persist", "filter", "close",
            "platform", "browser", "overlay-layout"];
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            foreach (int n in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{n:D2}-{names[n - 1]}";
                string prefix = Path.Combine(path, id);
                if (n is 10 or 11)
                    CheckDualFixture(Path.GetFullPath(Path.Combine(path, "config", id)), Path.Combine("config", id));
                var folder = Directory.CreateDirectory(Path.Combine(path, "config", id)).FullName;
                var test = new BiliPageCases(folder);
                var window = new Window { Content = test._page, Width = 1060, Height = 780, ShowActivated = false };
                try
                {
                    window.Show();
                    test.Pump();
                    test.Execute(n, folder);
                    Require(window.IsVisible && test._page.IsLoaded && test._page.IsVisible, "Unloaded page");
                    EffectCases.Capture(test._page, prefix + ".png");
                    Console.WriteLine($"PASS {id} start={test._rooms.Count} saves={test._saves} {test.Status}");
                }
                catch
                {
                    try { EffectCases.Capture(test._page, prefix + "-FAIL.png"); }
                    catch (Exception error) { Console.Error.WriteLine($"Screenshot failure: {error.Message}"); }
                    throw;
                }
                finally
                {
                    try { test._opening?.TrySetResult(); test.Wait(test.Invoke("CloseAsync")); }
                    finally { window.Close(); }
                }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
