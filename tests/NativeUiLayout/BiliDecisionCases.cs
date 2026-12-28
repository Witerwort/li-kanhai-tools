using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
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
    private delegate byte[] EncodePacket(int operation, ReadOnlySpan<byte> body);
    private delegate void ParsePacket(ReadOnlySpan<byte> bytes);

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
        using var fixture = new DanmakuPointsContracts.PageFixture(folder);
        var host = new Window { Content = _page, Width = 1060, Height = 780, ShowActivated = false };
        if (scenario == 14)
        {
            // Match the content pane after excluding the shell navigation and title bar.
            host.Width = 1040;
            host.Height = 800;
            ((UserControl)_page).Background = Brushes.White;
        }
        try
        {
            host.Show();
            Idle();
            Verify(host, prefix);
            if (scenario == 14) VerifyPoints(fixture.Initialize(), fixture.AddConfirmedSlay, prefix);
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
                Tab(scenario == 12 ? 1 : 2);
                Edit(host, prefix);
                break;
            case 14:
                VerifyDouyin();
                break;
        }
    }

    private void VerifyDouyin()
    {
        Until(() => Get<Task>("_pointReady").IsCompletedSuccessfully);
        var platform = Get<ComboBox>("_platform");
        var selected = Get<ComboBox>("_games");
        var target = _page.GetType().GetNestedType("GameProcess", BindingFlags.NonPublic)!;
        selected.ItemsSource = new[] { Activator.CreateInstance(target, Members, null, [42, "fixture"], null)! };
        selected.SelectedIndex = 0;
        var add = _page.GetType().GetMethod("AddMessage", Members)!;
        var message = add.GetParameters()[0].ParameterType;
        void Deliver(string text)
        {
            var row = Activator.CreateInstance(message, Members, null, [DateTimeOffset.Now, "观众甲", text], null);
            add.Invoke(_page, [row]);
            Idle();
        }
        Action PendingPage(string text, bool emptyFirst = false, bool followWithPush = false)
        {
            var feedType = message.Assembly.GetType("LiKanhaiTools.Native.Bili.DouyinChatFeed", true)!;
            var feed = Activator.CreateInstance(feedType, nonPublic: true)!;
            var page = feedType.GetMethod("Page", Members)!;
            object[] Read(string json, DateTimeOffset now) =>
                ((System.Collections.IEnumerable)page.Invoke(feed, [json, now])!).Cast<object>().ToArray();
            var start = DateTimeOffset.Now;
            Until(() => DateTimeOffset.Now > start);
            var seen = DateTimeOffset.Now;
            string json = System.Text.Json.JsonSerializer.Serialize(new object[][] { [1, "观众甲", text] });
            Require(Read(emptyFirst ? "[]" : """[[0,"观众乙","历史"]]""", seen).Length == 0 &&
                Read(json, seen).Length == 0, "Page command before push wait");
            Until(() => DateTimeOffset.Now > seen);
            return () =>
            {
                object row = Read(json, seen.AddSeconds(3)).Single();
                Require(Property<bool>(row, "FromPage") && Property<DateTimeOffset>(row, "ReceivedAt") == seen,
                    "Lost source or initial observation time");
                add.Invoke(_page, [row]);
                Idle();
                if (!followWithPush) return;
                var live = Activator.CreateInstance(message, Members, null, [seen.AddSeconds(4), "观众甲", text], null);
                object?[] args = [live, null];
                Require((bool)feedType.GetMethod("Push", Members)!.Invoke(feed, args)! &&
                    Property<bool>(args[1]!, "HistoryAlreadyDisplayed"), "Lost confirmed push after initial history");
                add.Invoke(_page, [args[1]]);
                Idle();
                string copy = System.Text.Json.JsonSerializer.Serialize(new object[][] { [2, "观众甲", text] });
                Require(Read(copy, seen.AddSeconds(5)).Length == 0 && Read(copy, seen.AddSeconds(8)).Length == 0,
                    "Page copy replayed after confirmed push");
            };
        }
        void Page(string text) => PendingPage(text)();

        platform.SelectedIndex = 1;
        Get<TextBox>("_room").Text = "456";
        Click("连接直播间");
        Require(!platform.IsEnabled && !Program.Descendants<CheckBox>(_page).Any(box =>
            box.Content?.ToString()?.Contains("本次允许抖音") == true), "Unexpected platform-only authorization");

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
            var rows = (System.Collections.IEnumerable)decode.Invoke(null, [frame, "active", codec, DateTimeOffset.Now])!;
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
        const string troops = "增加兵力:福州", food = "增加粮草：福州";
        var switches = Get<Dictionary<string, CheckBox>>("_featureBoxes");
        switches["gold"].IsChecked = switches["troops"].IsChecked = switches["food"].IsChecked = true;
        foreach (var text in new[] { gold, troops, food })
            PendingPage(text, emptyFirst: true)();
        Page("查询战绩：赵云");
        Until(() => _queries == 2);
        Require(_executions == 0 && _cooldowns == 0, "Unconfirmed initial page issued a write");
        Tab(1);
        Send(gold);
        Until(() => _cooldowns == 1);
        Require(_executions == 1, "Manual command unexpectedly blocked");
        PendingPage("查询战绩：赵云", emptyFirst: true)();
        Until(() => _queries == 3);
        foreach (var (key, text) in new[] { ("gold", gold), ("troops", troops), ("food", food) })
        {
            var pending = PendingPage(text);
            switches[key].IsChecked = false;
            Deliver(text);
            Page(text);
            var disabled = PendingPage(text);
            switches[key].IsChecked = true;
            pending();
            disabled();
            Require(_executions == 1 && _cooldowns == 1, $"Disabled or obsolete resource executed: {key}");
        }
        selected.SelectedIndex = -1;
        Deliver(gold);
        Page(gold);
        Page(food);
        var noTarget = PendingPage(food);
        Require(_executions == 1 && _cooldowns == 1, "Missing game target accepted");
        selected.SelectedIndex = 0;
        noTarget();
        Require(_executions == 1 && _cooldowns == 1, "Pending resource switched game target");
        Deliver(gold);
        Until(() => _cooldowns == 2);
        Require(_executions == 2, "Native Douyin action not executed once");
        Page(gold);
        Require(_executions == 3 && _cooldowns == 3, "Page gold not executed exactly once");
        Page(troops);
        Require(_executions == 4 && _cooldowns == 4, "Page troops not executed exactly once");
        Page(food);
        Require(_executions == 5 && _cooldowns == 5, "Page food not executed exactly once");
        var fromPreviousRoom = PendingPage(gold);
        Click("断开");
        Require(platform.IsEnabled, "Disconnect did not release platform");
        Get<TextBox>("_room").Text = "789";
        Click("连接直播间");
        fromPreviousRoom();
        Require(_executions == 5 && _cooldowns == 5, "Previous room issued a stale resource write");
        Page("增加金钱:福州");
        Page("增加兵力：福州");
        Page("增加粮草:福州");
        Require(_executions == 8 && _cooldowns == 8, "Alternate colon page commands failed");
        Deliver(troops);
        Deliver(food);
        Require(!platform.IsEnabled && _executions == 10 && _cooldowns == 10,
            "Reconnected Douyin did not honor common resource switches");
        var table = Get<DataGrid>("_table");
        int count = table.Items.Count;
        PendingPage(gold, emptyFirst: true, followWithPush: true)();
        Require(table.Items.Count == count + 2 && _executions == 11 && _cooldowns == 11,
            "New gold after history must be visible and execute once");
        PendingPage("查询战绩：赵云", emptyFirst: true, followWithPush: true)();
        Until(() => _queries >= 4);
        Require(table.Items.Count == count + 3 && _queries == 4 && _executions == 11 && _cooldowns == 11,
            "Read-only query repeated after matching push");
        Click("断开");
        platform.SelectedIndex = 0;
        Get<TextBox>("_room").Text = "456";
        Click("扫码并连接");
        Deliver(gold);
        Until(() => _cooldowns == 12);
        Require(_executions == 12 && _queries == 4, "Bilibili command compatibility");
    }

    private void VerifyPoints(Func<long> balance, Action addSlay, string prefix)
    {
        var tabs = ((Grid)((UserControl)_page).Content).Children.OfType<TabControl>().Single();
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(x => Equals(x.Header, "水友积分"));
        Idle();
        var enable = Get<CheckBox>("_pointEnabled");
        var rules = Get<Dictionary<string, ComboBox>>("_pointFields");
        Require(enable.IsVisible && enable.IsChecked == false && rules["Soldiers"].Text == "1000" &&
            rules["Award"].Text == "1" && rules["Troops"].IsEditable && rules["Food"].IsEditable, "points defaults");
        var slay = rules["Slay"];
        Require(slay.IsVisible && slay.IsEnabled && slay.IsEditable && slay.ActualWidth >= 55 &&
            slay.Text == "10" && slay.Items.Contains("0") && slay.Items.Contains("10"),
            "editable slay default and disable option");
        var mode = Get<ComboBox>("_giftMode");
        var advanced = Get<Expander>("_pointAdvanced");
        var giftSwitch = Get<CheckBox>("_giftEnabled");
        var progress = Get<TextBlock>("_giftProgress");
        var history = Get<ListBox>("_pointHistory");
        var accounts = Get<DataGrid>("_accounts");
        void SettlePoints()
        {
            // WPF transitions and layout invalidation may outlive DispatcherPriority.ApplicationIdle.
            var timer = Stopwatch.StartNew();
            long lastChange = 0;
            var previous = Array.Empty<double>();
            Until(() =>
            {
                double[] current = [_page.ActualWidth, _page.ActualHeight, accounts.ActualHeight,
                    advanced.ActualHeight, advanced.TranslatePoint(new Point(), _page).Y, history.ActualHeight];
                if (!current.SequenceEqual(previous)) lastChange = timer.ElapsedMilliseconds;
                previous = current;
                return timer.ElapsedMilliseconds >= 300 && timer.ElapsedMilliseconds - lastChange >= 100;
            });
        }
        Require(advanced.IsVisible && Equals(advanced.Header, "高级选项") && !advanced.IsExpanded &&
            giftSwitch.IsChecked == true && !giftSwitch.IsVisible && !mode.IsVisible && !history.IsVisible &&
            !progress.IsVisible && !rules["Gift"].IsVisible && !rules["BiliAward"].IsVisible &&
            accounts.IsVisible && accounts.ActualHeight >= 175 && accounts.Columns.Count == 3 &&
            accounts.Columns.Cast<DataGridTextColumn>().Select(c => ((System.Windows.Data.Binding)c.Binding).Path.Path)
                .SequenceEqual(new[] { "Label", "Balance", "Officer" }), "default compact points view");
        DependencyObject? ancestor = VisualTreeHelper.GetParent(advanced);
        while (ancestor != null && ancestor is not ScrollViewer) ancestor = VisualTreeHelper.GetParent(ancestor);
        var scroll = ancestor as ScrollViewer ?? throw new Exception("missing roster viewport");
        bool InRosterViewport(FrameworkElement control)
        {
            var p = control.TranslatePoint(new Point(), scroll);
            return InBounds(control) && p.X >= -1 && p.Y >= -1 &&
                p.X + control.ActualWidth <= scroll.ViewportWidth + 1 &&
                p.Y + control.ActualHeight <= scroll.ViewportHeight + 1;
        }
        void CheckRosterFit()
        {
            SettlePoints();
            double bottom = advanced.TranslatePoint(new Point(0, advanced.ActualHeight), scroll).Y;
            double blank = scroll.ViewportHeight - bottom;
            Console.WriteLine($"roster viewport={scroll.ViewportHeight:F1} grid={accounts.ActualHeight:F1} blank={blank:F1}");
            Require(scroll.ViewportHeight > 0 && bottom > 0 && blank <= 32,
                $"unused space below collapsed advanced section: {blank:F1}");
        }
        CheckRosterFit();
        T ActionControl<T>(string id) where T : FrameworkElement =>
            Program.Descendants<T>(_page).Single(e => AutomationProperties.GetAutomationId(e) == id);
        string[] actionIds = ["PointAdjust", "PointBind", "PointLink"];
        string[] titles = ["调整积分", "绑定武将", "跨平台关联"];
        string[][] operations = [["加分", "减分"], ["读取武将", "选择自建档", "读取本局武将", "绑定", "长期绑定", "解绑"], ["关联账号", "解除关联"]];
        var menu = accounts.ContextMenu ?? throw new Exception("missing account context menu");
        var close = ActionControl<Button>("PointActionClose");
        var forms = actionIds.Select(id => ActionControl<WrapPanel>(id + "Form")).ToArray();
        var target = ActionControl<TextBlock>("PointActionTarget");
        var hint = ActionControl<TextBlock>("PointMenuHint");
        void VerifyActions(int selected)
        {
            for (int i = 0; i < titles.Length; i++)
            {
                Require(forms[i].IsVisible == (selected == i), "point action state " + titles[i]);
                foreach (var operation in operations[i])
                    Require(Program.Descendants<Button>(_page).Single(b => Equals(b.Content, operation)).IsVisible == (selected == i),
                        "point action visibility " + operation);
            }
            Require(close.IsVisible == (selected >= 0) && target.IsVisible == (selected >= 0), "form header visibility");
            if (selected >= 0)
                Require(accounts.SelectedItem != null && target.Text.Contains(Property<string>(accounts.SelectedItem, "Label")),
                    "point action target " + target.Text);
        }
        void VerifyClosed()
        {
            VerifyActions(-1);
            Require(!menu.IsOpen && !Program.Descendants<ButtonBase>(_page).Any(b =>
                b.IsVisible && b.Content is string text && titles.Contains(text)), "permanent action buttons");
            Require(hint.IsVisible && hint.Text.Contains("右键"), "missing right-click hint");
        }
        void CloseAction()
        {
            Require(close.IsVisible && close.IsEnabled, "missing close action");
            close.BringIntoView();
            Idle();
            Require(InRosterViewport(close), "close clipped");
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, close));
            SettlePoints();
            VerifyClosed();
        }
        // Route events only through the fixture. Never move the desktop pointer or send system input.
        bool RequestMenu(FrameworkElement source, bool keyboard = false, object? expected = null)
        {
            Require(!menu.IsOpen, "previous account menu still open");
            if (!keyboard)
            {
                source.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
                    { RoutedEvent = Mouse.PreviewMouseDownEvent });
                Idle();
                if (expected != null)
                    Require(Equals(accounts.SelectedItem, expected), "right click did not first select the requested account");
            }
            double coordinate = keyboard ? -1 : 5;
            var opening = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs), Members,
                null, [source, true, coordinate, coordinate], null)!;
            source.RaiseEvent(opening);
            Idle();
            return !opening.Handled;
        }
        MenuItem[] OpenMenu(object account, bool keyboard = false)
        {
            accounts.ScrollIntoView(account);
            accounts.BringIntoView();
            Idle();
            var row = (DataGridRow)accounts.ItemContainerGenerator.ContainerFromItem(account);
            var cell = Program.Descendants<DataGridCell>(row).First(c => c.IsVisible);
            Require(RequestMenu(keyboard ? accounts : cell, keyboard, account) &&
                Equals(accounts.SelectedItem, account), "row menu rejected");
            // Synthetic routed events skip the OS input manager, so show its approved WPF popup here.
            menu.PlacementTarget = cell;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
            Until(() => menu.IsVisible && menu.ActualWidth > 0 && menu.ActualHeight > 0);
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Require(items.Length == titles.Length + 3 && items.Select(i => i.Header)
                    .SequenceEqual(titles.Concat(["清除该水友积分", "删除用户", "加入黑名单"])) &&
                items.Select(AutomationProperties.GetAutomationId)
                    .SequenceEqual(actionIds.Select(id => id + "Action").Concat(["PointClearAction", "PointDeleteAction", "PointBlockAction"])) &&
                items.Take(titles.Length).All(i => i.IsEnabled && i.IsVisible && i.ActualHeight > 0) &&
                items[^1].IsVisible && items[^1].ActualHeight > 0, "account menu entries");
            return items;
        }
        void PickAction(MenuItem item, int i)
        {
            bool wasAdvanced = advanced.IsExpanded;
            typeof(MenuItem).GetMethod("OnClick", Members)!.Invoke(item, null);
            SettlePoints();
            Require(!menu.IsOpen && advanced.IsExpanded == wasAdvanced, "menu did not close or changed advanced");
            VerifyActions(i);
        }
        void SelectAction(int i)
        {
            if (!forms[i].IsVisible) PickAction(OpenMenu(accounts.SelectedItem!)[i], i);
            VerifyActions(i);
        }
        VerifyClosed();
        Require(accounts.SelectedItem == null && !RequestMenu(accounts) && !RequestMenu(accounts, keyboard: true)
            && balance() == 0 && accounts.Items.Count == 0, "empty roster exposed a target");
        var add = _page.GetType().GetMethod("AddMessage", Members)!;
        var message = add.GetParameters()[0].ParameterType;
        var codecType = message.Assembly.GetType("LiKanhaiTools.Native.Bili.BiliPacketCodec", true)!;
        var codec = Activator.CreateInstance(codecType, nonPublic: true)!;
        var danmaku = codecType.GetEvent("Danmaku")!;
        danmaku.AddEventHandler(codec, add.CreateDelegate(danmaku.EventHandlerType!, _page));
        var encode = codecType.GetMethod("Encode")!.CreateDelegate<EncodePacket>();
        var parse = codecType.GetMethod("Parse")!.CreateDelegate<ParsePacket>(codec);
        void DeliverChat(string name, string text, string? uid)
        {
            object?[] metadata = new object?[16];
            if (uid != null) metadata[15] = new { user = new { uid } };
            var body = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                cmd = "DANMU_MSG",
                info = new object[] { metadata, text, new object[] { 0, name } }
            });
            parse(encode(5, body));
            Idle();
        }
        var feed = Get<DataGrid>("_table");
        void WaitForFeed(string text) =>
            Until(() => feed.Items.Cast<object>().Any(row => Property<string>(row, "Text") == text));
        DeliverChat("甲***", "开关关闭时的合成发言", "123");
        WaitForFeed("开关关闭时的合成发言");
        Require(accounts.Items.Count == 0, "points disabled: ordinary chat added an account");
        VerifyClosed();
        Console.WriteLine("PASS no permanent actions, empty roster and keyboard without selection blocked");
        advanced.IsExpanded = true;
        SettlePoints();
        Require(giftSwitch.IsVisible && mode.IsVisible && history.IsVisible && progress.IsVisible,
            "advanced gift settings missing");
        Require(mode.SelectedIndex == 0 && rules["DouyinCoins"].Text == "10" && rules["BiliCoins"].Text == "10" &&
            rules["DouyinAward"].Text == "1" && rules["BiliAward"].Text == "1", "default value exchange");
        enable.IsChecked = true;
        mode.SelectedIndex = 1;
        Idle();
        rules["Gift"].Text = "3";
        rules["Gold"].Text = "9";
        slay.SelectedItem = "0";
        Idle();
        Click("保存规则");
        Until(() => Property<bool>(Get<object>("_pointRules"), "Enabled"));
        Require(Property<int>(Get<object>("_pointRules"), "Slay") == 0, "zero slay reward saved independently");
        Require(accounts.Items.Count == 0, "enabling points replayed old chat");
        DeliverChat("甲***", "启用后的普通合成弹幕", "123");
        WaitForFeed("启用后的普通合成弹幕");
        Until(() => accounts.Items.Count == 1);
        var viewer = Property<object>(accounts.Items[0], "Viewer");
        Require(Property<string>(viewer, "Platform") == "bili" && Property<string>(viewer, "UserId") == "123" &&
            Property<string>(viewer, "Name") == "甲***" && Property<long>(accounts.Items[0], "Balance") == 0 &&
            Property<string>(accounts.Items[0], "Officer") == "未绑定",
            "masked Bili sender not auto-registered as an unbound account");
        accounts.SelectedIndex = 0;
        SelectAction(0);
        var renameDraft = forms[0].Children.OfType<TextBox>().ToArray();
        renameDraft[0].Text = "18";
        renameDraft[1].Text = "改名时保留";
        // This quiz command is consumed before the feed, and has no receipt ID to purchase a title.
        DeliverChat("甲", "兑换军师", "123");
        Until(() => accounts.SelectedItem is not null &&
            Property<string>(Property<object>(accounts.SelectedItem, "Viewer"), "Name") == "甲");
        Require(accounts.Items.Count == 1 && forms[0].IsVisible &&
            renameDraft[0].Text == "18" && renameDraft[1].Text == "改名时保留",
            "auto refresh changed the target or cleared the adjustment draft");
        DeliverChat("甲***", "缺 UID 的弹幕", null);
        WaitForFeed("缺 UID 的弹幕");
        DeliverChat("甲", "查询积分", null);
        Until(() => Result.Contains("无法查询个人积分"));
        var rosterStatus = ActionControl<TextBlock>("PointRosterStatus");
        Require(rosterStatus.IsVisible && rosterStatus.Text.Contains("待识别") &&
            rosterStatus.Text.Contains("账号"), "missing inline status for chat without UID");
        var unidentified = ActionControl<Expander>("PointUnidentified");
        Require(unidentified.IsVisible && !unidentified.IsExpanded &&
            unidentified.Content is ListBox, "unidentified panel should default to collapsed");
        var unidentifiedRows = (ListBox)unidentified.Content;
        unidentified.IsExpanded = true;
        Until(() => unidentifiedRows.IsVisible && unidentifiedRows.Items.Count >= 2);
        Require(ReferenceEquals(ActionControl<ListBox>("PointUnidentifiedMessages"), unidentifiedRows),
            "unidentified rows absent from the expanded panel");
        Require(unidentifiedRows.Items.Cast<string>().Any(row =>
            System.Text.RegularExpressions.Regex.IsMatch(row, @"^\d{2}:\d{2}:\d{2}\s+B站\s+甲\*\*\*$")) &&
            !Program.Descendants<Button>(unidentified).Any(),
            "unidentified masked chat must remain visible without account actions");
        unidentified.IsExpanded = false;
        Require(accounts.Items.Count == 1 && Property<string>(Property<object>(accounts.Items[0], "Viewer"), "Name") == "甲" &&
            balance() == 0, "missing Bili UID claimed a same-name sender");
        CloseAction();
        var originalRow = accounts.SelectedItem!;
        _ = OpenMenu(originalRow);
        DeliverChat("甲新名", "连续合成弹幕一", "123");
        DeliverChat("甲最终名", "连续合成弹幕二", "123");
        WaitForFeed("连续合成弹幕二");
        SettlePoints();
        Require(menu.IsOpen && ReferenceEquals(accounts.SelectedItem, originalRow),
            "live roster replaced the pending context-menu target");
        menu.IsOpen = false;
        Until(() => accounts.SelectedItem is not null &&
            Property<string>(Property<object>(accounts.SelectedItem, "Viewer"), "Name") == "甲最终名");
        DeliverChat("甲", "恢复回归样本昵称", "123");
        Until(() => accounts.SelectedItem is not null &&
            Property<string>(Property<object>(accounts.SelectedItem, "Viewer"), "Name") == "甲");
        accounts.SelectedIndex = -1;
        Console.WriteLine("PASS Bili ordinary chat and quiz routing, renames retain drafts and wait for menu close, no-UID notice is read-only");
        void Deliver(string text, bool gift = false, long value = 0, string? id = null)
        {
            var row = Activator.CreateInstance(message, Members, null, [DateTimeOffset.Now, "甲", text], null);
            message.GetProperty("UserId", Members)!.SetValue(row, "123");
            if (gift)
            {
                message.GetProperty("GiftId", Members)!.SetValue(row, id ?? (value > 0 ? "fixture02" : "fixture01"));
                message.GetProperty("GiftCount", Members)!.SetValue(row, 3);
                message.GetProperty("GiftValue", Members)!.SetValue(row, value);
            }
            add.Invoke(_page, [row]);
            Idle();
        }
        giftSwitch.IsChecked = false;
        Require(Property<bool>(Get<object>("_pointRules"), "GiftEnabled"), "unsaved gift draft applied");
        Click("保存规则");
        Until(() => !Property<bool>(Get<object>("_pointRules"), "GiftEnabled") && giftSwitch.IsEnabled);
        Deliver("赠送礼物 × 3", true, id: "off");
        Deliver("查询积分");
        Until(() => Result.Contains("可用积分 0 分"));
        Require(enable.IsChecked == true && balance() == 0, "disabled gift changed balance or master");
        giftSwitch.IsChecked = true;
        Click("保存规则");
        Until(() => Property<bool>(Get<object>("_pointRules"), "GiftEnabled") && giftSwitch.IsEnabled);
        Deliver("赠送礼物 × 3", true, id: "off");
        Deliver("赠送礼物 × 3", true);
        Deliver("赠送礼物 × 3", true);
        Deliver("增加金钱：福州");
        Until(() => _cooldowns == 13);
        Require(_executions == 13 && balance() == 0, "verified write must spend all nine points");
        Deliver("增加金钱：福州");
        Until(() => Result.Contains("积分不足"));
        Require(_executions == 13 && _cooldowns == 13 && balance() == 0, "insufficient funds reached adapter");
        Deliver("查询战绩：赵云");
        Until(() => Result.Contains("合成战绩已返回"));
        Require(_queries == 5 && _executions == 13 && balance() == 0, "free record query blocked");
        Deliver("我的积分");
        Until(() => Result.Contains("积分") && Result.Contains('0'));
        Require(_queries == 5 && _cooldowns == 13 && balance() == 0, "points query must stay local and free");
        Until(() => accounts.Items.Count == 1);
        accounts.SelectedIndex = 0;
        Until(() => Get<ListBox>("_pointHistory").Items.Count == 2);
        Require(progress.Text.Contains("电池"), "Bilibili remainder missing");
        advanced.IsExpanded = false;
        SettlePoints();
        Require(history.Items.Count == 0 && !history.IsVisible && !progress.IsVisible,
            $"closed panel items={history.Items.Count} history={history.IsVisible} progress={progress.IsVisible}");
        advanced.IsExpanded = true;
        SettlePoints();
        Until(() => history.Items.Count == 2);
        Require(Property<long>(accounts.SelectedItem!, "Balance") == 0, "account and history refresh");
        mode.SelectedIndex = 0;
        Idle();
        foreach (var (field, value) in new[] { ("DouyinCoins", "7"), ("DouyinAward", "4"),
                     ("BiliCoins", "5"), ("BiliAward", "3") })
        {
            var box = rules[field];
            Require(box.IsEditable && box.IsVisible && box.IsEnabled && box.ActualWidth >= 55, "editable " + field);
            box.Text = value;
        }
        slay.Text = "17";
        Click("保存规则");
        Until(() => Property<bool>(Get<object>("_pointRules"), "ByValue"));
        var active = Get<object>("_pointRules");
        Require(Property<int>(active, "Slay") == 17 && Property<int>(active, "Award") == 1,
            "custom slay price distinct from troop points");
        Require(Property<int>(active, "BiliCoins") == 5 && Property<int>(active, "BiliAward") == 3 &&
            Property<int>(active, "DouyinCoins") == 7 && Property<int>(active, "DouyinAward") == 4,
            "both exchange rates saved");
        Deliver("赠送礼物 × 3", true, 1500);
        Deliver("赠送礼物 × 3", true, 1500);
        Deliver("查询积分");
        Until(() => Result.Contains('9') && Result.Contains("积分"));
        Require(balance() == 9 && _queries == 5 && _cooldowns == 13, "15 batteries, 5 for 3, replay ignored");
        Click("刷新名单");
        Until(() => accounts.Items.Count == 1 && Property<long>(accounts.Items[0], "Balance") == 9);
        accounts.SelectedIndex = 0;
        Until(() => Get<ListBox>("_pointHistory").Items.Count == 3);
        SelectAction(0);
        AnswerPointDialog("加分", false);
        Require(balance() == 9 && history.Items.Count == 3, "cancelled adjustment changed ledger");
        SelectAction(1);
        Click("读取本局武将");
        var picker = Get<ComboBox>("_pointOfficer");
        Until(() => picker.Items.Count == 1 && picker.IsEnabled);
        Require(Property<int>(picker.Items[0], "Id") == 3001, "synthetic custom officer");
        picker.SelectedIndex = 0;
        Idle();
        Click("长期绑定");
        Until(() => accounts.IsEnabled && accounts.Items.Count == 1 &&
            Property<string>(accounts.Items[0], "Officer").Contains("长期"));
        var assignment = Property<string>(accounts.Items[0], "Officer");
        Require(assignment.Contains("山海") && assignment.Contains("3001") && balance() == 9,
            "permanent assignment keeps points and exposes selected identity");
        AnswerPointDialog("解绑", false);
        Require(Property<string>(accounts.Items[0], "Officer") == assignment, "cancelled unbind changed assignment");
        Click("断开");
        Get<ComboBox>("_platform").SelectedIndex = 1;
        Get<TextBox>("_room").Text = "456";
        Click("连接直播间");
        Deliver("查询积分");
        Until(() => Result.Contains("可用积分 0 分") && accounts.Items.Count == 2);
        Require(accounts.Items.Cast<object>().Any(row =>
            Property<string>(Property<object>(row, "Viewer"), "Platform") == "douyin" &&
            Property<long>(row, "Balance") == 0), "first points query did not register Douyin sender");
        Console.WriteLine("PASS Douyin first points query adds a separate zero-balance UID automatically");
        Deliver("赠送礼物 × 3", true, 21);
        Deliver("查询积分");
        Until(() => Result.Contains("可用积分 12 分"));
        Click("刷新名单");
        Until(() => accounts.Items.Count == 2 && accounts.IsEnabled);
        string Platform(object row) => Property<string>(Property<object>(row, "Viewer"), "Platform");
        object Account(string platform) => accounts.Items.Cast<object>().Single(row => Platform(row) == platform);
        var partner = Get<ComboBox>("_linkPartner");
        var split = Get<TextBox>("_linkShare");
        accounts.SelectedItem = Account("bili");
        SelectAction(0);
        var draft = forms[0].Children.OfType<TextBox>().ToArray();
        Require(draft.Length == 2 && draft[0].Text == "10", "adjustment inputs");
        draft[0].Text = "17";
        draft[1].Text = "合成备注";
        SelectAction(1);
        picker.SelectedIndex = 0;
        Idle();
        Require(picker.SelectedIndex == 0, "missing officer draft");
        SelectAction(2);
        partner.SelectedIndex = 0;
        Idle();
        Require(partner.SelectedItem != null,
            $"missing partner draft, count={partner.Items.Count} enabled={partner.IsEnabled} target={target.Text}");
        Click("刷新名单");
        Until(() => accounts.IsEnabled);
        Require(draft[0].Text == "17" && draft[1].Text == "合成备注" && picker.SelectedIndex == 0 &&
            partner.SelectedItem != null, "refresh discarded drafts for same account");
        Require(!RequestMenu(accounts) &&
            !RequestMenu(Program.Descendants<DataGridColumnHeader>(accounts).First(h => h.IsVisible)),
            "blank/header exposed previous target");
        var stale = OpenMenu(Account("douyin"))[0];
        VerifyActions(-1);
        Require(draft[0].Text == "10" && draft[1].Text == "" && picker.SelectedIndex == -1 &&
            picker.Text == "" && partner.SelectedItem == null && balance() == 9,
            "another account inherited drafts or switching posted an adjustment");
        Console.WriteLine("PASS account refresh retains own drafts, switching clears target-specific inputs");
        accounts.SelectedItem = Account("bili");
        Idle();
        VerifyClosed();
        var live = OpenMenu(Account("douyin"));
        stale.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, stale));
        Idle();
        VerifyActions(-1);
        Require(menu.IsOpen, "stale click affected new menu");
        SettlePoints();
        // Render the fixture's popup root so the theme's shadow offset does not clip the final item.
        var popup = (FrameworkElement)PresentationSource.FromVisual(menu)!.RootVisual;
        Require(!ReferenceEquals(popup, Window.GetWindow(_page)) && popup.IsAncestorOf(menu) &&
            live.All(item => new Rect(popup.RenderSize).Contains(
                item.TransformToAncestor(popup).TransformBounds(new Rect(item.RenderSize)))), "menu capture clipped");
        EffectCases.Capture(popup, prefix + "-menu.png");
        PickAction(live[0], 0);
        EffectCases.Capture(_page, prefix + "-adjust.png");
        Require(Platform(accounts.SelectedItem!) == "douyin", "right click selected the wrong platform");
        draft[0].Text = "1";
        AnswerPointDialog("加分", true);
        Until(() => Property<long>(Account("douyin"), "Balance") == 13);
        Require(balance() == 9, "right click adjusted old account");
        AnswerPointDialog("减分", true);
        Until(() => Property<long>(Account("douyin"), "Balance") == 12);
        Require(balance() == 9, "wrong account after restoring synthetic adjustment");
        CloseAction();
        var cancelled = OpenMenu(Account("douyin"), keyboard: true)[1];
        menu.IsOpen = false;
        Idle();
        cancelled.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, cancelled));
        Idle();
        VerifyClosed();
        var outdated = OpenMenu(Account("douyin"))[0];
        Click("刷新名单");
        Until(() => accounts.IsEnabled && !menu.IsOpen);
        var current = OpenMenu(Account("douyin"), keyboard: true);
        outdated.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, outdated));
        Idle();
        VerifyActions(-1);
        PickAction(current[2], 2);
        accounts.SelectedItem = null;
        Idle();
        VerifyClosed();
        Require(!RequestMenu(accounts, keyboard: true), "keyboard targeted lost selection");
        Console.WriteLine("PASS row right click switched Bili to Douyin, only Douyin 12 -> 13 -> 12, stale menu, keyboard, blank/header");
        void ChoosePartner()
        {
            accounts.SelectedItem = Account("douyin");
            Idle();
            SelectAction(2);
            Require(partner.IsEnabled && !partner.IsEditable && !split.IsEnabled && partner.Items.Count == 1 &&
                Platform(partner.Items[0]) == "bili", "only unlinked opposite platform offered");
            partner.SelectedIndex = 0;
            Idle();
        }
        bool Linked(long points) => accounts.Items.Count == 2 && accounts.IsEnabled && !partner.IsEnabled &&
            split.IsEnabled && accounts.Items.Cast<object>().All(row => Property<long>(row, "Balance") == points &&
                Property<string>(row, "Officer").Contains("3001"));
        ChoosePartner();
        AnswerPointDialog("关联账号", false);
        Require(balance() == 9 && partner.IsEnabled && !split.IsEnabled, "cancel must keep separate accounts");
        ChoosePartner();
        AnswerPointDialog("关联账号", true);
        Until(() => Linked(21));
        Require(split.Text == "0" && Platform(partner.SelectedItem!) == "bili" &&
            Property<bool>(Account("douyin"), "IsSecondary"), "bound partner is main, default split is zero");
        Deliver("我的积分");
        Until(() => Result.Contains("可用积分 21 分"));
        Deliver("增加金钱：福州");
        Until(() => _cooldowns == 14);
        Require(balance() == 12 && _queries == 5 && _executions == 14, "secondary spends against shared funds");
        split.Text = "5";
        AnswerPointDialog("解除关联", true);
        Until(() => partner.IsEnabled && accounts.Items.Count == 2 && Property<long>(Account("bili"), "Balance") == 7 &&
            Property<long>(Account("douyin"), "Balance") == 5);
        Deliver("查询积分");
        Until(() => Result.Contains("可用积分 5 分"));
        Require(balance() == 7 && Property<string>(Account("douyin"), "Officer") == "未绑定", "split conserves funds");
        ChoosePartner();
        AnswerPointDialog("关联账号", true);
        Until(() => Linked(12));
        Deliver("查询积分");
        Until(() => Result.Contains("可用积分 12 分"));
        addSlay();
        Until(() => Get<TextBlock>("_pointBattleStatus").Text.Contains("1 位水友"));
        Deliver("我的积分");
        Until(() => Result.Contains("可用积分 29 分"));
        Click("刷新名单");
        Until(() => Linked(29) && Get<ListBox>("_pointHistory").Items.Cast<string>().Any(text => text.Contains("阵斩")));
        var offset = slay.TranslatePoint(new Point(0, 0), _page);
        Require(balance() == 29 && offset.X >= 0 && offset.X + slay.ActualWidth <= _page.ActualWidth &&
            offset.Y >= 0 && offset.Y + slay.ActualHeight <= _page.ActualHeight,
            "one confirmed slay shared by both accounts, controls remain in bounds");
        Console.WriteLine("PASS slay UI 10 -> 0 -> 17, 12 + 17 = 29 shared points");
        CheckPointButtons(label =>
        {
            int group = Array.FindIndex(operations, labels => labels.Contains(label));
            if (group >= 0) SelectAction(group);
        });
        CloseAction();
        accounts.SelectedItem = Account("douyin");
        Until(() => progress.Text.Contains("抖币") && history.Items.Count > 0);
        var host = Window.GetWindow(_page)!;
        var save = Program.Descendants<Button>(_page).Single(b => Equals(b.Content, "保存规则"));
        bool InBounds(FrameworkElement element)
        {
            var p = element.TranslatePoint(new Point(), _page);
            return element.IsVisible && element.ActualWidth > 0 && element.ActualHeight > 0 &&
                p.X >= -1 && p.Y >= -1 && p.X + element.ActualWidth <= _page.ActualWidth + 1 &&
                p.Y + element.ActualHeight <= _page.ActualHeight + 1;
        }
        host.Width = 880;
        host.Height = 680;
        SettlePoints();
        history.BringIntoView();
        SettlePoints();
        Require(InBounds(save) && InBounds(history) && InBounds(progress), "small points history clipped");
        EffectCases.Capture(_page, prefix + "-advanced.png");
        giftSwitch.BringIntoView();
        SettlePoints();
        Require(InBounds(giftSwitch) && InBounds(mode) && InBounds(save), "small gift controls clipped");
        advanced.IsExpanded = false;
        SettlePoints();
        Require(InBounds(accounts) && InBounds(save) && !history.IsVisible && !mode.IsVisible,
            "small collapsed roster clipped");
        CheckRosterFit();
        VerifyClosed();
        EffectCases.Capture(_page, prefix + "-compact.png");
        for (int i = 0; i < titles.Length; i++)
        {
            SelectAction(i);
            foreach (var label in operations[i])
            {
                var button = Program.Descendants<Button>(_page).Single(b => Equals(b.Content, label));
                button.BringIntoView();
                Idle();
                Require(InRosterViewport(button) && InBounds(save), "small action clipped " + label);
            }
            if (i == 1) EffectCases.Capture(_page, prefix + "-binding.png");
            CloseAction();
        }
        Require(balance() == 29 && Linked(29), "switching actions changed linked balance or binding");
        Console.WriteLine("PASS small viewport action buttons, selected target, adjustment and unbind cancellation");
        host.Width = 1040;
        host.Height = 800;
        SettlePoints();
        Require(InBounds(accounts) && InBounds(advanced), "default roster or advanced entry clipped");
        CheckRosterFit();
        VerifyClosed();
        Console.WriteLine("PASS collapsed roster, advanced gift switch, history and small viewport");

        var clearAll = ActionControl<Button>("PointClearAll");
        Require(InBounds(clearAll) && Equals(clearAll.Content, "清除全部积分"), "missing global clear entry");
        void ClearSelected(bool accept)
        {
            var entry = OpenMenu(Account("douyin")).Single(item => AutomationProperties.GetAutomationId(item) == "PointClearAction");
            Require(entry.IsEnabled, "personal clear entry disabled for funded wallet");
            AnswerPointDialog("清除该水友积分", accept,
                () => typeof(MenuItem).GetMethod("OnClick", Members)!.Invoke(entry, null), defaultCancel: true);
        }
        ClearSelected(false);
        Require(balance() == 29 && Linked(29), "cancelled personal clear wrote to the ledger");
        ClearSelected(true);
        Until(() => balance() == 0 && Linked(0));
        Require(Property<bool>(Account("douyin"), "IsSecondary"), "personal clear removed linkage");
        Deliver("赠送礼物 × 3", true, 7, id: "gift-after-personal-clear");
        Until(() => balance() == 4 && Linked(4));
        Deliver("赠送礼物 × 3", true, 1, id: "gift-carry-before-global-clear");
        Until(() => Property<long>(Account("douyin"), "GiftRemainder") == 1);
        string[] roundScope = ["可用积分", "杀敌余数", "礼物余值", "账号关联", "武将绑定"];
        AnswerPointDialog("清除全部积分", false, defaultCancel: true, expectedScope: roundScope);
        Require(balance() == 4 && Linked(4) && Property<long>(Account("douyin"), "GiftRemainder") == 1,
            "cancelled global clear wrote to the ledger or gift remainder");
        AnswerPointDialog("清除全部积分", true, defaultCancel: true, expectedScope: roundScope);
        Until(() => balance() == 0 && Linked(0) && Property<long>(Account("douyin"), "GiftRemainder") == 0);
        Console.WriteLine("PASS personal and global clear require confirmation, default to cancel, preserve link and keep new gifts active");

        MenuItem DeleteEntry() => OpenMenu(Account("douyin"))
            .Single(item => AutomationProperties.GetAutomationId(item) == "PointDeleteAction");
        accounts.SelectedItem = Account("bili");
        var staleDelete = DeleteEntry();
        menu.IsOpen = false;
        Idle();
        staleDelete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, staleDelete));
        Require(Linked(0), "dismissed deletion menu changed the shared account");
        var entry = DeleteEntry();
        AnswerPointDialog("删除用户", false,
            () => typeof(MenuItem).GetMethod("OnClick", Members)!.Invoke(entry, null), defaultCancel: true);
        Require(Linked(0), "cancelled user deletion changed the shared account");
        entry = DeleteEntry();
        AnswerPointDialog("删除用户", true,
            () => typeof(MenuItem).GetMethod("OnClick", Members)!.Invoke(entry, null), defaultCancel: true);
        Until(() => accounts.Items.Count == 1 && Platform(accounts.Items[0]) == "bili");
        var survivorOfficer = Property<string>(Account("bili"), "Officer");
        Require(survivorOfficer.Contains("山海"), "deleting the selected secondary account lost the survivor binding");
        Click("刷新名单");
        Until(() => accounts.IsEnabled && accounts.Items.Count == 1);
        Deliver("我的积分");
        Until(() => accounts.Items.Count == 2 && Property<long>(Account("douyin"), "Balance") == 0 &&
            Property<string>(Account("douyin"), "Officer") == "未绑定");
        Require(Property<string>(Account("bili"), "Officer") == survivorOfficer,
            "valid re-registration inherited or modified the remaining platform's binding");
        Console.WriteLine("PASS confirmed selected user deletion and same UID fresh re-registration");
        void BlockSelected(bool accept)
        {
            var item = OpenMenu(Account("douyin"))
                .Single(candidate => AutomationProperties.GetAutomationId(candidate) == "PointBlockAction");
            AnswerPointDialog("加入黑名单", accept,
                () => typeof(MenuItem).GetMethod("OnClick", Members)!.Invoke(item, null), defaultCancel: true);
        }
        BlockSelected(false);
        Require(accounts.Items.Count == 2 && Property<string>(Account("bili"), "Officer") == survivorOfficer,
            "cancelled block changed the roster or survivor binding");
        BlockSelected(true);
        Until(() => accounts.Items.Count == 1 && Platform(accounts.Items[0]) == "bili");
        Deliver("我的积分");
        Deliver("赠送礼物 × 3", true, 70, id: "gift-while-blacklisted");
        Click("刷新名单");
        Until(() => accounts.IsEnabled);
        Require(accounts.Items.Count == 1 && Platform(accounts.Items[0]) == "bili" &&
            Property<string>(Account("bili"), "Officer") == survivorOfficer,
            "blocked UID chat/gift rejoined or touched the other platform");
        Exception? managementFailure = null;
        bool removedFromBlacklist = false;
        var managementClock = Stopwatch.StartNew();
        var management = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        management.Tick += (_, _) =>
        {
            var dialog = host.OwnedWindows.Cast<Window>().SingleOrDefault(candidate => candidate.Title == "积分黑名单");
            if (dialog?.IsVisible != true)
            {
                if (managementClock.Elapsed < TimeSpan.FromSeconds(6)) return;
                management.Stop();
                managementFailure = new TimeoutException("Blacklist management did not open from the points page");
                foreach (var unexpected in host.OwnedWindows.Cast<Window>().ToArray()) unexpected.Close();
                return;
            }
            management.Stop();
            try
            {
                var list = Program.Descendants<ListBox>(dialog)
                    .Single(element => AutomationProperties.GetAutomationId(element) == "PointBlockedUsers");
                var unblock = Program.Descendants<Button>(dialog)
                    .Single(element => AutomationProperties.GetAutomationId(element) == "PointUnblockAction");
                Until(() => list.Items.Count == 1);
                list.SelectedIndex = 0;
                AnswerPointDialog("移出黑名单", false, () => unblock.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),
                    defaultCancel: true, confirmationOwner: dialog);
                Require(list.Items.Count == 1, "cancelled blacklist removal changed the blocked list");
                AnswerPointDialog("移出黑名单", true, () => unblock.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),
                    defaultCancel: true, confirmationOwner: dialog);
                Until(() => list.Items.Count == 0);
                removedFromBlacklist = true;
            }
            catch (Exception error) { managementFailure = error; }
            finally { dialog.Close(); }
        };
        management.Start();
        Click("黑名单");
        Until(() => removedFromBlacklist || managementFailure is not null);
        management.Stop();
        if (managementFailure is not null) throw managementFailure;
        Require(removedFromBlacklist && accounts.Items.Count == 1, "unblocking should wait for a new chat before re-registration");
        Deliver("我的积分");
        Until(() => accounts.Items.Count == 2 && Property<long>(Account("douyin"), "Balance") == 0);
        Console.WriteLine("PASS selected account blacklist confirmation and repeated blocked chat/gift");
    }

    // Reply solely to the synthetic host's own OK/Cancel message box, never a foreground window.
    private void AnswerPointDialog(string operation, bool accept, Action? invoke = null, bool defaultCancel = false,
        string[]? expectedScope = null, Window? confirmationOwner = null)
    {
        string title = operation switch
        {
            "加分" or "减分" => "手动调整积分",
            "解绑" when !accept => "解绑武将",
            "关联账号" or "解除关联" or "清除该水友积分" or "清除全部积分" or "删除用户" or "加入黑名单" or "移出黑名单" => operation,
            _ => throw new InvalidOperationException("unexpected confirmation " + operation)
        };
        var pageHost = Window.GetWindow(_page)!;
        var host = confirmationOwner ?? pageHost;
        var owner = new System.Windows.Interop.WindowInteropHelper(host).Handle;
        uint thread = GetWindowThreadProcessId(owner, out uint pid);
        Require(scenario == 14 && pageHost.Content == _page && (host == pageHost || host.Owner == pageHost) &&
            thread != 0 && pid == Environment.ProcessId,
            "unexpected synthetic host");
        bool yesNo = operation is "删除用户" or "加入黑名单" or "移出黑名单";
        int yesId = yesNo ? 6 : 1, noId = yesNo ? 7 : 2;
        var response = Task.Run(() =>
        {
            var timer = Stopwatch.StartNew();
            var text = new StringBuilder(128);
            while (timer.Elapsed < TimeSpan.FromSeconds(6))
            {
                Thread.Sleep(15);
                var matches = new List<nint>();
                EnumThreadWindows(thread, (candidate, _) =>
                {
                    if (candidate != owner && IsWindowVisible(candidate) && GetWindow(candidate, 4) == owner &&
                        GetWindowThreadProcessId(candidate, out uint dialogPid) == thread && dialogPid == pid &&
                        GetClassName(candidate, text, text.Capacity) > 0 && text.ToString() == "#32770" &&
                        GetWindowText(candidate, text, text.Capacity) > 0 && text.ToString() == title &&
                        GetDlgItem(candidate, yesId) != 0 && GetDlgItem(candidate, noId) != 0)
                        matches.Add(candidate);
                    return true;
                }, 0);
                if (matches.Count != 1) continue;
                var dialog = matches[0];
                int action = accept ? yesId : noId;
                bool defaultIsCancel = !defaultCancel || (SendMessage(dialog, 0x0400, 0, 0).ToInt64() & 0xffff) == noId;
                bool describesScope = true;
                if (expectedScope != null)
                {
                    describesScope = false;
                    var body = new StringBuilder(1024);
                    for (var child = GetWindow(dialog, 5); child != 0; child = GetWindow(child, 2))
                    {
                        if (GetClassName(child, text, text.Capacity) != 0 && text.ToString() == "Static" &&
                            GetWindowText(child, body, body.Capacity) != 0 &&
                            expectedScope.All(field => body.ToString().Contains(field)))
                        {
                            describesScope = true;
                            break;
                        }
                    }
                }
                return PostMessage(dialog, 0x0111, action, GetDlgItem(dialog, action)) && defaultIsCancel && describesScope;
            }
            return false;
        });
        if (invoke == null) Click(operation);
        else invoke();
        Until(() => response.IsCompleted && (confirmationOwner is not null || Get<DataGrid>("_accounts").IsEnabled));
        Require(response.GetAwaiter().GetResult(), "missing confirmation for " + title);
    }

    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    private delegate bool ThreadWindowCallback(nint hwnd, nint state);
    [DllImport("user32.dll")] private static extern bool EnumThreadWindows(uint thread, ThreadWindowCallback callback, nint state);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll")] private static extern nint GetDlgItem(nint hwnd, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hwnd, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool PostMessage(nint hwnd, uint message, nint command, nint button);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessage(nint hwnd, uint message, nint command, nint data);

    private void CheckPointButtons(Action<string> reveal)
    {
        static Color Composite(SolidColorBrush brush, Color below)
        {
            float opacity = (float)brush.Opacity * brush.Color.ScA;
            return Color.FromScRgb(1,
                brush.Color.ScR * opacity + below.ScR * (1 - opacity),
                brush.Color.ScG * opacity + below.ScG * (1 - opacity),
                brush.Color.ScB * opacity + below.ScB * (1 - opacity));
        }

        static Color Backdrop(DependencyObject? element)
        {
            if (element is null)
                return SystemColors.WindowColor;
            var brush = element switch
            {
                Panel panel => panel.Background,
                Border border => border.Background,
                Control control => control.Background,
                _ => null
            } as SolidColorBrush;
            if (brush is { Opacity: 1, Color.A: 255 }) return brush.Color;
            var below = Backdrop(VisualTreeHelper.GetParent(element));
            return brush is null ? below : Composite(brush, below);
        }

        static double Light(Color color) => 0.2126 * color.ScR + 0.7152 * color.ScG + 0.0722 * color.ScB;

        var colors = new Dictionary<string, Color>();
        foreach (string label in new[] { "连接直播间", "断开", "ⓘ", "⟳", "保存规则", "刷新名单", "加分", "减分",
            "读取武将", "选择自建档", "读取本局武将", "绑定", "长期绑定", "解绑", "关联账号", "解除关联" })
        {
            reveal(label);
            var button = Program.Descendants<Button>(_page).Single(b => Equals(b.Content, label));
            Require(button.IsVisible && button.ActualHeight is >= 24 and <= 31 && button.ActualWidth >= 24,
                "compact button " + label);
            var background = Backdrop(button);
            var foreground = Composite((SolidColorBrush)button.Foreground, background);
            double text = Light(foreground), surface = Light(background);
            double contrast = (Math.Max(text, surface) + 0.05) / (Math.Min(text, surface) + 0.05);
            Require(contrast >= 4.5, $"button contrast {label} {contrast:F2} ({foreground} over {background})");
            colors[label] = background;
        }
        Require(colors.Values.Distinct().Count() >= 3 && colors["加分"] != colors["减分"] &&
            colors["绑定"] != colors["解绑"] && !Get<Button>("_connect").IsEnabled, "action and disabled colors");
        Console.WriteLine($"PASS linked accounts UI {_page.ActualWidth:F0}x{_page.ActualHeight:F0}, 14 compact buttons, {colors.Values.Distinct().Count()} colors");
    }

    private void Edit(Window host, string prefix)
    {
        var before = Get<object>("_settings");
        var cooldown = Get<object>("_cooldown");
        var clockMethod = cooldown.GetType().GetMethod("Mark", Members)!;
        var remainingMethod = cooldown.GetType().GetMethod("Remaining", Members)!;
        double writtenAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
        foreach (string resource in new[] { "troops", "gold", "food" })
            clockMethod.Invoke(cooldown, [2, Property<int>(before, "CooldownMinutes"), writtenAt, resource]);
        int Remaining(string resource) => (int)remainingMethod.Invoke(cooldown, [2, writtenAt + 1, resource])!;
        Exception? failure = null;
        bool edited = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                var dialog = host.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                Field<TextBox>(dialog, "_troops").Text = " 1200 ";
                Field<TextBox>(dialog, "_gold").Text = " 100000 ";
                Field<TextBox>(dialog, "_food").Text = "3400";
                Field<TextBox>(dialog, "_width").Text = "520";
                Field<TextBox>(dialog, "_rows").Text = "10";
                Field<CheckBox>(dialog, "_twoColumns").IsChecked = true;
                TextBox CooldownInput(string resource) => Program.Descendants<TextBox>(dialog)
                    .Single(box => AutomationProperties.GetAutomationId(box) == $"Bili{resource}CooldownSeconds");
                var preset = Program.Descendants<Button>(dialog)
                    .Single(button => AutomationProperties.GetAutomationId(button) == "BiliCooldownPreset");
                preset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, preset));
                Require(CooldownInput("Troop").Text == "30" && CooldownInput("Gold").Text == "10" &&
                    CooldownInput("Food").Text == "20", "30/10/20 second example fills the three editable inputs");
                CooldownInput("Troop").Text = "41";
                CooldownInput("Gold").Text = "0";
                CooldownInput("Food").Text = "86400";
                var layout = Program.Descendants<ComboBox>(dialog)
                    .Single(box => AutomationProperties.GetAutomationId(box) == "BiliOverlayLayout");
                layout.SelectedItem = "竖向长条";
                var customRules = Program.Descendants<TextBox>(dialog)
                    .Single(box => AutomationProperties.GetAutomationId(box) == "BiliOverlayVerticalRules");
                customRules.Text = "增加兵力：洛阳\n增加粮草：成都";
                var color = Program.Descendants<TextBox>(dialog).Single(box =>
                    AutomationProperties.GetAutomationId(box) == "BiliOverlayVerticalBackgroundColor");
                var opacity = Program.Descendants<Slider>(dialog).Single(slider =>
                    AutomationProperties.GetAutomationId(slider) == "BiliOverlayVerticalBackgroundOpacity");
                Require(color.IsEnabled && opacity.IsEnabled && opacity.Value == 0,
                    "vertical color and opacity are editable with transparent default");
                color.Text = "#204060";
                opacity.Value = 40;
                if (scenario == 12)
                {
                    CooldownInput("Troop").BringIntoView();
                    Idle();
                    EffectCases.Capture((FrameworkElement)dialog.Content, prefix + "-cooldown-seconds.png");
                }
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
        try { Click(scenario == 12 ? "调整冷却" : "弹幕与字幕设置"); }
        finally { timer.Stop(); }
        if (failure is not null) throw failure;
        var after = Get<object>("_settings");
        Require(edited && _saves == (scenario == 10 ? 0 : 1), "editor action count");
        if (scenario == 12)
        {
            var overlay = Property<object>(after, "Overlay");
            Require(Revision == 1 && Property<int>(after, "TroopAmount") == 1200 &&
                Property<int>(after, "GoldAmount") == 100000 && Property<int>(after, "FoodAmount") == 3400 &&
                Property<int>(overlay, "Width") == 520 && Property<int>(overlay, "Rows") == 10 &&
                Property<int>(overlay, "Columns") == 2 && Property<string>(overlay, "Layout") == "竖向长条" &&
                Property<string>(overlay, "VerticalRules").Contains("增加粮草：成都") &&
                Property<string>(overlay, "VerticalBackgroundColor") == "#204060" &&
                Property<int>(overlay, "VerticalBackgroundOpacity") == 40 &&
                Status.Contains("已保存并应用"), "committed quantities and vertical subtitle settings");
            Require(Remaining("troops") == 40 && Remaining("gold") == 0 && Remaining("food") == 86399,
                "saved cooldown edits shorten, clear or extend each existing timer without changing its starting point");
        }
        else Require(ReferenceEquals(before, after) && Revision == 0 && (scenario == 10 || Status.Contains("fixture-save")) &&
            new[] { "troops", "gold", "food" }.All(resource => Remaining(resource) == Property<int>(before, "CooldownMinutes") * 60 - 1),
            "cancelled or failed settings save changed active cooldowns");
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
