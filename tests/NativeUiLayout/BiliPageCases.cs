using System.Diagnostics;
using System.IO;
using System.Reflection;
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
                break;
        }
    }

    // Reuse only this suite's known synthetic log and private blank WebView profile.
    internal static void CheckDualFixture(string folder, string relative)
    {
        if (!Directory.Exists(folder)) return;
        string checks = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
        string expected = Path.Combine(checks, "fixtures", "dual-live", relative);
        if (!checks.EndsWith(@"\outputs\dev\栗子看海工具\2.0.0\checks", StringComparison.OrdinalIgnoreCase) ||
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
        var window = (Window)Activator.CreateInstance(type, Members, null, [456L, (Action<string>)statuses.Add, null], null)!;
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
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
            window.Close();
            Require(statuses.SequenceEqual(new[] { "已断开" }), "Window closure did not stop session");
        }
        finally { ((IDisposable)window).Dispose(); }
        Wait(exited.Task, 15);
        Require(!window.IsVisible && Field<System.Collections.ICollection>(window, "_receivers").Count == 0,
            "Browser event receiver retained");
    }

    public static void Run(string path, int? selectedCase)
    {
        Directory.CreateDirectory(path);
        string[] names = ["host", "url", "retry", "cancel", "reconnect", "rollback", "persist", "filter", "close",
            "platform", "browser"];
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
