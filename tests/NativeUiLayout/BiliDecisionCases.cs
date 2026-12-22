using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class BiliDecisionCases(int scenario)
{
    private const BindingFlags Members = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private readonly TaskCompletionSource<string> _check = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<(string, bool)> _game = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FrameworkElement _page = null!;
    private int _queries, _executions, _saves, _cooldowns, _checks;
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, Members)!.GetValue(owner)!;
    private static T Property<T>(object owner, string name) =>
        (T)owner.GetType().GetProperty(name, Members)!.GetValue(owner)!;
    private T Get<T>(string name) => Field<T>(_page, name);
    private string Status => Get<TextBlock>("_status").Text;
    private string Log => Get<TextBox>("_log").Text;
    private string Result => Get<TextBlock>("_queryResult").Text;
    private long Revision => Property<long>(Get<object>("_decisions"), "SettingsVersion");
    private bool Checking => Property<bool>(Get<object>("_decisions"), "IsChecking");

    private Task<string> Query(string name)
    {
        _queries++;
        Require(name == "赵云", "unexpected record request");
        return Task.FromResult("合成战绩已返回");
    }

    private Task<(string, bool)> Execute(int pid, string city)
    {
        _executions++;
        Require(pid == 42 && city == "福州", "wrong synthetic game target");
        return scenario == 4 ? _game.Task : Task.FromResult(("合成写入已回读", true));
    }

    private void Save()
    {
        _saves++;
        if (scenario is 5 or 11) throw new IOException("fixture-save");
    }

    private void Cooldown()
    {
        _cooldowns++;
        if (scenario == 3) throw new IOException("fixture-cooldown");
    }

    private Task<string> Check()
    {
        _checks++;
        return scenario switch
        {
            7 => Task.FromResult("fixture-check-ok"),
            8 => Task.FromException<string>(new IOException("fixture-check-error")),
            _ => _check.Task
        };
    }

    public static void Run(string evidence, int? selectedCase)
    {
        string root = Path.GetFullPath(evidence);
        string[] names = ["no-game", "record", "committed", "obsolete", "reset-failed", "reset",
            "check-ok", "check-error", "closed", "cancel", "edit-failed", "edit", "check-stale", "douyin"];
        var previous = SynchronizationContext.Current;
        string start = Environment.CurrentDirectory;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i-1]}";
                string folder = Path.Combine(root, "fixtures", id);
                if (i == 14) BiliPageCases.CheckDualFixture(folder, Path.Combine("fixtures", id));
                else if (Directory.Exists(folder)) throw new IOException("Require unused fixture path");
                Environment.CurrentDirectory = Directory.CreateDirectory(folder).FullName;
                new BiliDecisionCases(i).RunCase(folder, id, Path.Combine(root, id));
            }
        }
        finally
        {
            Environment.CurrentDirectory = start;
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private void RunCase(string folder, string id, string prefix)
    {
        var type = typeof(App).Assembly.GetType("LiKanhaiTools.Native.NativeBiliPreview", true)!;
        _page = (FrameworkElement)Activator.CreateInstance(type, Members, null,
            [folder, (Func<string,Task<string>>)Query, (Func<int,string,Task<(string,bool)>>)Execute,
                (Action)Save, (Action)Cooldown, (Func<Task<string>>)Check], null)!;
        var host = new Window { Content = _page, Width = 1060, Height = 780, ShowActivated = false };
        try
        {
            host.Show();
            Idle();
            Verify(host, prefix);
            Require(_page.IsVisible && _page.IsLoaded && host.IsVisible, "missing WPF rendering");
            EffectCases.Capture(_page, prefix + ".png");
            Console.WriteLine($"PASS {id} queries={_queries} game={_executions} settings={_saves} cooldown={_cooldowns} checks={_checks} version={Revision}");
        }
        catch
        {
            try { EffectCases.Capture(_page, prefix + "-FAIL.png"); }
            catch (Exception error) { Console.Error.WriteLine("Failure image: " + error.Message); }
            throw;
        }
        finally
        {
            _game.TrySetResult(("cleanup", false));
            _check.TrySetResult("cleanup");
            try { ClosePage(); }
            finally { host.Close(); }
        }
    }

    private void Verify(Window host, string prefix)
    {
        if (scenario <= 6) Tab(1);
        switch (scenario)
        {
            case 1:
                Send("查询今日牢房：赵云");
                Require(Result.Contains("尚未连接") && _executions == 0 && _queries == 0 &&
                    Log.Contains("未选择游戏进程"), "game unavailable");
                break;
            case 2:
                Send("查询战绩：赵云");
                Until(() => Result.Contains("合成战绩已返回"));
                Require(_queries == 1 && _executions == 0 && _cooldowns == 0, "record route");
                break;
            case 3 or 4:
                var games = Get<ComboBox>("_games");
                var item = _page.GetType().GetNestedType("GameProcess", BindingFlags.NonPublic)!;
                object Target(int pid) => Activator.CreateInstance(item, Members, null, [pid, "fixture"], null)!;
                games.ItemsSource = new[] { Target(42), Target(43) };
                games.SelectedIndex = 0;
                Send("增加金钱：福州");
                Until(() => _executions == 1);
                if (scenario == 3)
                {
                    Until(() => Result.Contains("合成写入已回读"));
                    Require(Status.Contains("冷却") && Status.Contains("fixture-cooldown") &&
                        Log.Contains("fixture-cooldown") && _cooldowns == 1 && _executions == 1, "committed feedback");
                    break;
                }
                Send("增加金钱：福州");
                games.SelectedIndex = 1;
                games.SelectedIndex = 0;
                Send("查询战绩：赵云");
                Until(() => Result.Contains("合成战绩已返回"));
                _game.SetResult(("obsolete", true));
                Until(() => _cooldowns == 1);
                Idle();
                Require(_queries == 1 && _executions == 1 && _cooldowns == 1 && Result.Contains("合成战绩已返回"),
                    "old notice overwrote new query or old action replayed");
                break;
            case 5 or 6:
                var data = Get<object>("_cooldown");
                double now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
                data.GetType().GetMethod("Mark", Members)!.Invoke(data, [2, 5, now, "gold"]);
                int Left() => (int)data.GetType().GetMethod("Remaining", Members)!.Invoke(data, [2, now, "gold"])!;
                Require(Left() == 300, "cooldown fixture");
                Click("重置冷却");
                Require(_saves == 1 && (scenario == 5
                    ? Left() == 300 && Revision == 0 && Status.Contains("fixture-save")
                    : Left() == 0 && Revision == 1 && Status.Contains("已重置")), "reset transaction");
                break;
            case 7 or 8 or 9 or 13:
                Tab(3);
                Click("重新自检");
                if (scenario is 9 or 13)
                {
                    Require(Checking, "missing pending check");
                    Click("重新自检");
                    if (scenario == 9) ClosePage();
                    else
                    {
                        Tab(1);
                        var feature = Get<Dictionary<string, CheckBox>>("_featureBoxes")["gold"];
                        feature.IsChecked = false;
                        Require(Revision == 1 && _saves == 1, "setting did not change");
                        Tab(3);
                    }
                    _check.SetResult("fixture-late");
                }
                Until(() => !Checking);
                Require(_checks == 1 && scenario switch
                {
                    7 => Log.Contains("fixture-check-ok"),
                    8 => Log.Contains("fixture-check-error") && Log.Contains("【错误】"),
                    _ => !Log.Contains("fixture-late")
                }, "self check result");
                if (scenario == 8)
                {
                    int ErrorCount() => Log.Split("fixture-check-error", StringSplitOptions.None).Length - 1;
                    Click("重新自检");
                    Until(() => !Checking);
                    Require(_checks == 2 && ErrorCount() == 1, "duplicate diagnostic was published");
                }
                break;
            case 10 or 11 or 12:
                Tab(2);
                Edit(host, prefix);
                break;
            case 14:
                VerifyDouyin();
                break;
        }
    }

    private void VerifyDouyin()
    {
        var platform = Get<ComboBox>("_platform");
        var allow = Get<CheckBox>("_allowDouyinResources");
        var selected = Get<ComboBox>("_games");
        var target = _page.GetType().GetNestedType("GameProcess", BindingFlags.NonPublic)!;
        selected.ItemsSource = new[] { Activator.CreateInstance(target, Members, null, [42, "fixture"], null)! };
        selected.SelectedIndex = 0;
        var add = _page.GetType().GetMethod("AddMessage", Members)!;
        var message = add.GetParameters()[0].ParameterType;
        void Deliver(string text, bool queryOnly = false)
        {
            var row = Activator.CreateInstance(message, Members, null, [DateTimeOffset.Now, "观众甲", text], null);
            if (queryOnly) message.GetProperty("QueryOnly", Members)!.SetValue(row, true);
            add.Invoke(_page, [row]);
            Idle();
        }

        platform.SelectedIndex = 1;
        Get<TextBox>("_room").Text = "456";
        Click("连接直播间");
        Require(!platform.IsEnabled && allow.IsEnabled && allow.IsChecked != true, "Douyin safe default");

        // Plain WebcastChatMessage, room 65, time 22s, ID 2, user 甲, 查询战绩：赵云.
        var bytes = Convert.FromHexString("423e0a3c0a1257656263617374436861744d65737361676512260a0610021841"
            + "201612051a03e794b21a15e69fa5e8afa2e68898e7bba9efbc9ae8b5b5e4ba91");
        var codecType = message.Assembly.GetType("LiKanhaiTools.Native.Bili.DouyinPacketCodec", true)!;
        var codec = Activator.CreateInstance(codecType, Members, null, [65L, DateTimeOffset.UnixEpoch], null)!;
        var window = typeof(App).Assembly.GetType("LiKanhaiTools.Native.DouyinLiveWindow", true)!;
        var decode = window.GetMethod("Decode", Members | BindingFlags.Static)!;
        void Receive(string requestId, int opcode)
        {
            string frame = System.Text.Json.JsonSerializer.Serialize(new
            {
                requestId, response = new { opcode, payloadData = Convert.ToBase64String(bytes) }
            });
            var rows = (System.Collections.IEnumerable)decode.Invoke(null, [frame, "active", codec])!;
            foreach (object item in rows) add.Invoke(_page, [item]);
            Idle();
        }
        Receive("other", 2);
        Receive("active", 1);
        Require(_queries == 0 && Get<DataGrid>("_table").Items.Count == 0, "Foreign socket or text frame accepted");
        for (int i = 0; i < 2; i++)
            Receive("active", 2);
        Until(() => Result.Contains("合成战绩已返回"));
        Require(_queries == 1 && Get<DataGrid>("_table").Items.Count == 1, "Douyin query or replay");
        const string gold = "增加金钱：福州";
        Deliver(gold);
        Deliver("增加兵力：福州");
        Deliver("增加粮草：福州");
        Require(_executions == 0 && _cooldowns == 0, "Unapproved Douyin resource write");
        Tab(1);
        Send(gold);
        Until(() => _cooldowns == 1);
        Require(_executions == 1, "Manual command unexpectedly blocked");
        allow.IsChecked = true;
        Deliver("查询战绩：赵云", true);
        Until(() => _queries == 2);
        Deliver(gold, true);
        Deliver("增加兵力：福州", true);
        Deliver("增加粮草：福州", true);
        Require(_executions == 1 && _cooldowns == 1, "DOM resource reached the game after socket authorization");
        var feature = Get<Dictionary<string, CheckBox>>("_featureBoxes")["gold"];
        feature.IsChecked = false;
        Deliver(gold);
        Require(_executions == 1 && _cooldowns == 1, "Disabled resource executed");
        feature.IsChecked = true;
        selected.SelectedIndex = -1;
        Deliver(gold);
        Require(_executions == 1 && _cooldowns == 1, "Missing game target accepted");
        selected.SelectedIndex = 0;
        Deliver(gold);
        Until(() => _cooldowns == 2);
        Require(_executions == 2, "Allowed Douyin action not executed once");
        Click("断开");
        Require(allow.IsChecked != true && platform.IsEnabled, "Disconnect left resource permission active");
        Click("连接直播间");
        Deliver(gold);
        Require(!platform.IsEnabled && allow.IsChecked != true && _executions == 2 && _cooldowns == 2,
            "Reconnected Douyin reused permission");
        Click("断开");
        platform.SelectedIndex = 0;
        Get<TextBox>("_room").Text = "456";
        Click("连接直播间");
        Deliver(gold);
        Until(() => _cooldowns == 3);
        Require(_executions == 3, "Bilibili command compatibility");
    }

    private void Edit(Window host, string prefix)
    {
        var before = Get<object>("_settings");
        Exception? failure = null;
        bool edited = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                var dialog = host.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                Field<TextBox>(dialog, "_gold").Text = " 100000 ";
                Field<TextBox>(dialog, "_width").Text = "520";
                Field<TextBox>(dialog, "_rows").Text = "10";
                Field<CheckBox>(dialog, "_twoColumns").IsChecked = true;
                Field<TextBox>(dialog, "_width").BringIntoView();
                EffectCases.Capture((FrameworkElement)dialog.Content, prefix + "-form.png");
                var confirm = Program.Descendants<Button>(dialog).Single(b => Equals(b.Content,
                    scenario == 10 ? "取消" : "保存设置"));
                Require(confirm.IsEnabled && confirm.IsVisible, "dialog action unavailable");
                edited = true;
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, confirm));
            }
            catch (Exception error)
            {
                failure = error;
                foreach (var child in host.OwnedWindows.Cast<Window>().ToArray()) child.Close();
            }
        };
        timer.Start();
        try { Click("弹幕与字幕设置"); }
        finally { timer.Stop(); }
        if (failure is not null) throw failure;
        var after = Get<object>("_settings");
        Require(edited && _saves == (scenario == 10 ? 0 : 1), "editor action count");
        if (scenario == 12)
        {
            var overlay = Property<object>(after, "Overlay");
            Require(Revision == 1 && Property<int>(after, "GoldAmount") == 100000 &&
                Property<int>(overlay, "Width") == 520 && Property<int>(overlay, "Rows") == 10 &&
                Property<int>(overlay, "Columns") == 2 && Status.Contains("已保存并应用"), "committed settings");
        }
        else Require(ReferenceEquals(before, after) && Revision == 0 && (scenario == 10 || Status.Contains("fixture-save")),
            "failed edit published candidate");
    }

    private void Send(string command)
    {
        Get<TextBox>("_testCommand").Text = command;
        Click("执行");
    }

    private void Click(string label)
    {
        var button = Program.Descendants<Button>(_page).Single(b => Equals(b.Content, label));
        button.BringIntoView();
        Idle();
        Require(button.IsEnabled && button.IsVisible, "button disabled " + label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Idle();
    }

    private void Tab(int index)
    {
        ((Grid)((UserControl)_page).Content).Children.OfType<TabControl>().Single().SelectedIndex = index;
        Idle();
    }

    private void ClosePage()
    {
        var task = (Task)_page.GetType().GetMethod("CloseAsync", Members)!.Invoke(_page, null)!;
        Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private void Idle() => _page.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private void Until(Func<bool> done)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(7)) throw new TimeoutException("Bili decision pending");
            Idle();
        }
        Idle();
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
