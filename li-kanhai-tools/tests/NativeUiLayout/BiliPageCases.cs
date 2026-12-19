using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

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

    private void Wait(Task task)
    {
        var clock = Stopwatch.StartNew();
        while (!task.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(5)) Pump();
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

    private void Execute(int n)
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
        }
    }

    public static void Run(string path, int? selectedCase)
    {
        Directory.CreateDirectory(path);
        string[] names = ["host", "url", "retry", "cancel", "reconnect", "rollback", "persist", "filter", "close"];
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            foreach (int n in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{n:D2}-{names[n - 1]}";
                string prefix = Path.Combine(path, id);
                var test = new BiliPageCases(Directory.CreateDirectory(Path.Combine(path, "config", id)).FullName);
                var window = new Window { Content = test._page, Width = 1060, Height = 780, ShowActivated = false };
                try
                {
                    window.Show();
                    test.Pump();
                    test.Execute(n);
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
