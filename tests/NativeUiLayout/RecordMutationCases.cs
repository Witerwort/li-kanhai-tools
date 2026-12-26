using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeUiLayout;

internal static class RecordMutationCases
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    public static void Run(string evidence, int? selectedCase)
    {
        string root = Path.GetFullPath(evidence), previous = Environment.CurrentDirectory;
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] names = ["unread", "cancel", "campaign-aba", "repair", "readback", "busy-close",
                "audit-switch", "audit-error", "audit-current", "write-switch", "manual-read"];
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i - 1]}";
                string directory = Path.Combine(root, "fixtures", id);
                if (Directory.Exists(directory)) throw new IOException("Use fresh evidence directory");
                Directory.CreateDirectory(directory);
                Environment.CurrentDirectory = directory;
                Exercise(directory, root, id, i);
            }
        }
        finally
        {
            Environment.CurrentDirectory = previous;
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private static void Exercise(string directory, string root, string id, int scenario)
    {
        var f = new MutationFixture { FailTables = scenario == 5 };
        var gate = new TaskCompletionSource();
        if (scenario is 6 or 10 or 11) f.Write = gate.Task;
        if (scenario is 7 or 8) f.Audit = gate.Task;
        var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools.Native.NativeRecordPreview", true)!;
        var create = type.GetConstructors(Hidden).Single(c => c.GetParameters().Length == 6);
        int confirms = 0, reports = 0;
        string audit = "", confirmation = "";
        FrameworkElement page = null!;
        T Field<T>(string name) => (T)type.GetField(name, Hidden)!.GetValue(page)!;
        Task Close() => (Task)type.GetMethod("CloseAsync", Hidden)!.Invoke(page, null)!;
        bool Confirm(string title, string message)
        {
            confirms++;
            confirmation = message;
            if (scenario == 3)
            {
                Field<ComboBox>("_campaigns").Text = "别局";
                Field<ComboBox>("_campaigns").Text = "测试局";
            }
            return scenario != 2;
        }
        void Show(string report, string conclusion) { reports++; audit = report + conclusion; }
        page = (FrameworkElement)create.Invoke([directory, "", f.Model, f.Actions,
            (Func<string, string, bool>)Confirm, (Action<string, string>)Show]);
        var db = Field<TextBox>("_database");
        var status = Field<TextBlock>("_status");
        var banner = new TextBlock { Margin = new Thickness(8), Text = id };
        DockPanel.SetDock(banner, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(banner);
        panel.Children.Add(page);
        var window = new Window { Content = panel, Width = 1040, Height = 720, ShowActivated = false };
        void Capture(string suffix)
        {
            banner.Text = $"{id} · 确认 {confirms} · 写入 {f.Writes} · 回读 {f.Reads} · 审计 {f.Audits} · 展示 {reports}";
            EffectCases.Capture(panel, Path.Combine(root, id + suffix + ".png"));
        }
        void Require(bool value, string label)
        {
            if (!value) throw new Exception($"{id} {label} [{status.Text}]");
        }
        void Drain() => page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        void Await(Task task)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!task.IsCompleted && clock.Elapsed < TimeSpan.FromSeconds(8)) Drain();
            Require(task.IsCompleted, "close timeout");
            task.GetAwaiter().GetResult();
        }
        try
        {
            window.Show();
            Drain();
            db.Text = "A.db";
            Field<ComboBox>("_campaigns").Text = "测试局";
            if (scenario != 1) f.Read();
            var manage = Program.Descendants<Button>(page).Single(button => Equals(button.Content, "管理 ▾"));
            Require(manage.IsVisible && manage.IsEnabled, "management unavailable");
            string header = scenario switch { 4 or 6 or 10 or 11 => "修复战绩…", 7 or 8 or 9 => "运行审计", _ => "删除整局…" };
            var command = manage.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, header));
            void Click()
            {
                command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, command));
                Drain();
            }
            if (scenario == 2)
            {
                f.ProvideBackupList = true;
                manage.ContextMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent, manage.ContextMenu));
                Drain();
                var menu = manage.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "管理数据库备份"));
                var entries = menu.Items.OfType<MenuItem>().ToArray();
                Require(entries.Length == 2 &&
                    entries.Any(item => !item.IsEnabled && Equals(item.ToolTip, "automatic.sqlite3") &&
                        ToolTipService.GetShowOnDisabled(item) && item.Header?.ToString()?.Contains("只读") == true) &&
                    entries.Any(item => item.IsEnabled && Equals(item.ToolTip, "compact.bak") &&
                        item.Header?.ToString()?.Contains("删除精简备份") == true),
                    "automatic backups read-only, compact backups separately managed");
                Console.WriteLine("PASS automatic backup read-only submenu and compact backup action");
                var capture = Field<object>("_capture");
                var snapshot = capture.GetType().GetField("_snapshot", Hidden)!;
                var state = Nullable.GetUnderlyingType(snapshot.FieldType.GetProperty("State")!.PropertyType)!;
                void Simulate(string value, bool starting) => snapshot.SetValue(capture,
                    Activator.CreateInstance(snapshot.FieldType, [Enum.Parse(state, value), value, starting, 1L]));
                foreach (string value in new[] { "Stopped", "WaitingForGame", "Running", "Faulted" })
                {
                    Simulate(value, value == "Stopped");
                    status.Text = "";
                    Click();
                    Require(confirms == 0 && f.Writes == 0 && f.Reads == 0 &&
                        status.Text.Contains("请先停止记录") && status.Text.Contains("删除整局"), value);
                }
                Capture("-blocked");
                Simulate("Stopped", false);
            }
            Click();
            switch (scenario)
            {
                case 1:
                    Require(confirms == 0 && f.Writes == 0 && status.Text.Contains("读取"), "unread write");
                    break;
                case 2 or 3:
                    Require(confirms == 1 && f.Writes == 0 && f.Reads == 0, "unsafe confirmation");
                    if (scenario == 2)
                    {
                        Require(confirmation.Contains("删除和修复共用最近 3 份自动备份") &&
                            confirmation.Contains("测试局"), "campaign and automatic backup retention notice");
                        Console.WriteLine("PASS campaign confirmation: automatic backup retention");
                    }
                    break;
                case 4:
                    Require(f.Target == "repair:A.db:测试局" && f.Writes == 1 && f.Reads == 1 &&
                        status.Text.Contains("修复完成") && status.Text.Contains("copy.bak"), "repair result");
                    break;
                case 5:
                    Require(status.Text.Contains("已删除") && status.Text.Contains("回读失败") &&
                        status.Text.Contains("copy.bak"), "missing committed result");
                    Click();
                    Require(confirms == 1 && f.Target == "campaign:A.db:测试局" && f.Writes == 1 && f.Reads == 1, "replay");
                    break;
                case 6:
                    Click();
                    var first = Close();
                    var second = Close();
                    Require(!first.IsCompleted && !second.IsCompleted && !page.IsEnabled && confirms == 1 && f.Writes == 1, "busy close");
                    gate.SetResult();
                    Await(Task.WhenAll(first, second));
                    Require(f.Reads == 0 && !status.Text.Contains("修复完成"), "late refresh after close");
                    break;
                case 7 or 8 or 10:
                    Require(scenario == 10 ? f.Writes == 1 : f.Audits == 1, "command never started");
                    db.Text = "B.db";
                    string current = status.Text;
                    if (scenario == 8) gate.SetException(new IOException("旧库错误"));
                    else gate.SetResult();
                    Drain();
                    Require(reports == 0 && f.Reads == 0 && status.Text == current && current.Contains("路径已更改"), "late callback");
                    break;
                case 11:
                    var refresh = Field<Button>("_refresh");
                    Require(f.Writes == 1 && !gate.Task.IsCompleted, "repair not submitted");
                    if (refresh.IsEnabled)
                        refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, refresh));
                    Drain();
                    f.FailTables = true;
                    gate.SetResult();
                    Drain();
                    Require(status.Text.Contains("修复完成") && status.Text.Contains("回读失败") &&
                        status.Text.Contains("copy.bak"), "stale read displaced write");
                    Click();
                    Require(f.Writes == 1 && confirms == 1, "stale read authorized replay");
                    break;
                case 9:
                    Require(f.Audits == 1 && reports == 1 && audit.Contains("攻城=7") && audit.Contains("只读") &&
                        status.Text.Contains("审计通过") && f.Writes == 0, "audit not published");
                    break;
            }
            Capture("");
            Console.WriteLine($"PASS {banner.Text}");
        }
        catch
        {
            try { Capture("-FAIL"); } catch (Exception error) { Console.Error.WriteLine(error.Message); }
            throw;
        }
        finally
        {
            gate.TrySetResult();
            try { Await(Close()); } finally { window.Close(); }
        }
    }
}
