using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeUiLayout;

internal static class RecordReadCases
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public static void Run(string root, int? selectedCase)
    {
        root = Path.GetFullPath(root);
        Directory.CreateDirectory(root);
        if (Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException("Empty evidence required");
        string[] names = ["empty", "partial", "missing", "summary", "details", "retry", "close",
            "event", "damage", "city", "readonly", "filter", "visibility", "switch"];
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        List<string> failed = [];
        try
        {
            foreach (int number in CaseSelection.Numbers(names.Length, selectedCase))
            {
                int i = number - 1;
                string id = $"B-E2E-R{i+1:00}-{names[i]}";
                try { Exercise(root, id, names[i]); }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"FAIL {id} {error}");
                    failed.Add(id);
                }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(context); }
        if (failed.Count > 0) throw new InvalidOperationException(string.Join(", ", failed));
    }

    private static void Exercise(string root, string id, string name)
    {
        var f = new RecordReadFixture { Mode = name == "retry" ? "fail" : name };
        var gate = new TaskCompletionSource();
        var newest = new TaskCompletionSource();
        if (name == "summary") f.BeforeSummary = gate.Task;
        if (name is "details" or "close") f.BeforeDetail = gate.Task;
        int confirmations = 0;
        var dir = Directory.CreateDirectory(Path.Combine(root, "fixtures", id)).FullName;
        var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools.Native.NativeRecordPreview", true)!;
        var ctor = type.GetConstructors(Hidden).Single(c => c.GetParameters().Length == 6);
        var page = (FrameworkElement)ctor.Invoke([dir, "", f.Model, f.Actions.Actions,
            (Func<string,string,bool>)((_, _) => { confirmations++; return true; }),
            (Action<string,string>)((_, _) => throw new Exception("No audits"))]);
        T Field<T>(string field) => (T)type.GetField(field, Hidden)!.GetValue(page)!;
        var db = Field<TextBox>("_database");
        var campaign = Field<ComboBox>("_campaigns");
        var refresh = Field<Button>("_refresh");
        var status = Field<TextBlock>("_status");
        var title = new TextBlock { Text = id };
        DockPanel.SetDock(title, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(title);
        panel.Children.Add(page);
        var window = new Window { Content = panel, Width = 1100, Height = 810, ShowActivated = false };
        void Capture(string suffix)
        {
            title.Text = $"{id} · 摘要 {f.Summaries} · 明细 {f.Details} · 确认 {confirmations} · 提交 {f.Actions.Writes}";
            EffectCases.Capture(panel, Path.Combine(root, id + suffix + ".png"));
        }
        void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException($"{reason} [{status.Text}]");
        }
        void Drain() => page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        void Wait(Task task)
        {
            var clock = Stopwatch.StartNew();
            while (!task.IsCompleted && clock.Elapsed.TotalSeconds < 8) Drain();
            Require(task.IsCompleted, "pending");
            task.GetAwaiter().GetResult();
        }
        void Close() => Wait((Task)type.GetMethod("CloseAsync", Hidden)!.Invoke(page, null)!);
        void Click(Button button)
        {
            Require(button.IsEnabled && button.IsVisible, "button unavailable " + button.Content);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            Drain();
        }
        try
        {
            window.Show();
            Drain();
            db.Text = "A.db";
            campaign.Text = "测试局";
            Click(refresh);
            if (name == "switch")
            {
                Require(f.Allowed && campaign.Items.Count == 2, "Initial list");
                f.BeforeDetail = gate.Task;
                campaign.SelectedIndex = 1;
                Drain();
                Require(!f.Allowed && !f.SecondAllowed && !refresh.IsEnabled && f.Details == 2, "Pending second read");
                gate.SetResult();
                Drain();
                Require(f.SecondAllowed && !f.Allowed && status.Text.Contains("七页查询与战绩表") &&
                    status.Text.Contains("第二局") && refresh.IsEnabled, "Valid campaign switch dropped");
            }
            else if (name == "visibility")
            {
                int refreshed = 0;
                Task Signal(bool running, Task delay) => f.SimulateCapture(running, delay,
                    () => page.IsVisible && page.IsLoaded, () => refreshed++);
                Require(f.Allowed, "Initial read failed");
                var pending = Signal(true, gate.Task);
                Require(!pending.IsCompleted, "Capture delay not pending");
                page.Visibility = Visibility.Collapsed;
                Drain();
                Require(page.IsLoaded && !page.IsVisible, "Collapsed page not mounted");
                page.Visibility = Visibility.Visible;
                Drain();
                Require(page.IsVisible && page.IsLoaded, "Page not visible after restore");
                gate.SetResult();
                Wait(pending);
                Require(refreshed == 0, "Stale capture refreshed after hide and restore");
                Wait(Signal(true, Task.CompletedTask));
                Require(refreshed == 0, "Heartbeat restarted old delay");
                Wait(Signal(false, Task.CompletedTask));
                Wait(Signal(true, Task.CompletedTask));
                Require(refreshed == 1, "Restart did not refresh");
            }
            else if (name is "empty" or "partial" or "missing")
            {
                Require(f.Summaries == 1 && f.Details == 1 && !f.Allowed && refresh.IsEnabled &&
                    status.Text.Contains("读取明细失败"), $"Incomplete data authorized={f.Allowed}");
                var menu = Program.Descendants<Button>(page).Single(b => Equals(b.Content, "管理 ▾")).ContextMenu!;
                var delete = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "删除整局…"));
                delete.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, delete));
                Drain();
                Require(confirmations == 0 && f.Actions.Writes == 0, "Incomplete data allowed deletion");
            }
            else if (name is "summary" or "details" or "close")
            {
                Require(!refresh.IsEnabled && !f.Allowed && f.Summaries == 1 &&
                    f.Details == (name == "summary" ? 0 : 1), "Pending read authorized");
                if (name == "close") Close();
                else if (name == "summary") db.Text = "B.db";
                else
                {
                    campaign.Text = "切换";
                    Drain();
                    f.BeforeDetail = newest.Task;
                    campaign.Text = "测试局";
                    Drain();
                    Require(f.Summaries == 2 && f.Details == 2 && !refresh.IsEnabled, "Missing new read");
                }
                string before = status.Text;
                gate.SetResult();
                Drain();
                Require(!f.Allowed && status.Text == before && f.Actions.Writes == 0 &&
                    (name == "close" ? !page.IsEnabled : name == "details" ? !refresh.IsEnabled : refresh.IsEnabled), "Stale result bound");
                if (name == "details")
                {
                    newest.SetResult();
                    Drain();
                    Require(f.Allowed && refresh.IsEnabled && status.Text.Contains("七页查询与战绩表"), "New read lost");
                }
                if (name == "summary") Require(f.Details == 0, "Stale summary started detail");
            }
            else
            {
                if (name == "retry")
                {
                    Require(status.Text.Contains("明细中断") && refresh.IsEnabled && !f.Allowed, "Failure remained authorized");
                    f.Mode = "";
                    Click(refresh);
                    Require(f.Summaries == 2 && f.Details == 2, "Retry missing");
                }
                Require(f.Allowed && refresh.IsEnabled && status.Text.Contains("七页查询与战绩表"), "Not authorized");
                bool battle = name is "damage" or "readonly";
                string label = name switch { "damage" => "攻城伤害", "city" => "城市关隘伤害",
                    "readonly" => "抓捕", _ => "战绩明细" };
                Field<TabControl>("_tabs").SelectedIndex = battle ? 1 : 0;
                var tabs = Field<TabControl>(battle ? "_battleTabs" : "_queryTabs");
                var tab = tabs.Items.OfType<TabItem>().Single(t => Equals(t.Header, label));
                tabs.SelectedItem = tab;
                Drain();
                var view = (FrameworkElement)tab.Content;
                var grid = Program.Descendants<DataGrid>(view).Single();
                Require(grid.IsVisible && grid.Items.Count == 51, "Table not loaded");
                var remove = Program.Descendants<Button>(view).Single(b => Equals(b.Content, "删除选中记录…"));
                if (name == "filter")
                {
                    var size = Program.Descendants<ComboBox>(view).Single(b => b.Items.Contains("50 条"));
                    size.SelectedIndex = 1;
                    Drain();
                    Require(grid.Items.Count == 50, "Page size");
                    Click(Program.Descendants<Button>(view).Single(b => Equals(b.Content, "下一页")));
                    Require(grid.Items.Count == 1, "Second page");
                    var filter = Program.Descendants<TextBox>(view).Single(b => b.Width == 145);
                    filter.Text = "第03行";
                    Drain();
                    Require(grid.Items.Count == 1 && Program.Descendants<TextBlock>(grid).Any(t => t.Text == "第03行"),
                        "Filter failed to return to first page");
                }
                else if (name == "readonly")
                {
                    Require(!remove.IsVisible && f.Actions.Writes == 0, "Read-only delete visible");
                }
                else if (name != "retry")
                {
                    grid.SelectedIndex = 0;
                    Click(remove);
                    if (name == "city") Require(confirmations == 0 && f.Actions.Writes == 0, "Wrong damage key");
                    else Require(confirmations == 1 && f.Actions.Writes == 1 && f.Summaries == 2 &&
                        f.Actions.Target == (battle ? "damage:A.db:时间:31" : "events:A.db:45") &&
                        status.Text.Contains("copy.bak"), "Delete mapping or readback");
                }
            }
            Capture("");
            Console.WriteLine("PASS " + title.Text);
        }
        catch
        {
            Capture("-FAIL");
            throw;
        }
        finally
        {
            gate.TrySetResult();
            newest.TrySetResult();
            try { Close(); } finally { window.Close(); }
        }
    }
}

