using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace NativeUiLayout;

internal sealed class RecordCommandCases(int scenario)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private const string Campaign = "测试局";
    private const string Database = "fixture.db";
    private const string Output = "test-report.xlsx";
    private int _pickers, _writes, _opens;
    private readonly TaskCompletionSource _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FrameworkElement _page = null!;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;

    public static void Run(string evidence, int? selectedCase)
    {
        var previous = SynchronizationContext.Current;
        var previousDirectory = Environment.CurrentDirectory;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] names = ["unread", "cancel", "export", "switch-db", "switch-campaign",
                "reload", "retry", "busy", "late-close", "early-close"];
            string root = Path.GetFullPath(evidence);
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i - 1]}";
                string directory = Path.Combine(root, "fixtures", id);
                if (Directory.Exists(directory)) throw new IOException("Use fresh evidence directory");
                Directory.CreateDirectory(directory);
                Environment.CurrentDirectory = directory;
                new RecordCommandCases(i).Exercise(directory, id, Path.Combine(root, id));
            }
        }
        finally
        {
            Environment.CurrentDirectory = previousDirectory;
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private T Field<T>(string name) => (T)_page.GetType().GetField(name, Hidden)!.GetValue(_page)!;
    private TextBox Db => Field<TextBox>("_database");
    private ComboBox Selected => Field<ComboBox>("_campaigns");
    private Button Export => Field<Button>("_export");
    private TextBlock Status => Field<TextBlock>("_status");
    private DispatcherTimer Poll => Field<DispatcherTimer>("_liveRefresh");

    private Task Close() => (Task)_page.GetType().GetMethod("CloseAsync", Hidden)!.Invoke(_page, null)!;

    private void Read()
    {
        var reads = _page.GetType().GetProperty("_reads", Hidden)!.GetValue(_page)!;
        var request = reads.GetType().GetMethod("Begin")!.Invoke(reads, [Db.Text]);
        reads.GetType().GetMethod("Complete")!.Invoke(reads, [request, Campaign]);
    }

    private string? Pick(string name)
    {
        _ui.VerifyAccess();
        _pickers++;
        Assert(name == "战报-测试局.xlsx", "unexpected file name");
        switch (scenario)
        {
            case 2: return null;
            case 4: Db.Text = "b.db"; Db.Text = Database; Selected.Text = Campaign; break;
            case 5: Selected.Text = "另一局"; Selected.Text = Campaign; break;
            case 6: Read(); break;
        }
        return Output;
    }

    private Task Write(string db, string campaign, string output)
    {
        _writes++;
        Assert((db, campaign, output) == (Database, Campaign, Output), "wrong export input");
        if (scenario == 7 && _writes == 1) return Task.FromException(new IOException("模拟写入失败"));
        return scenario is 8 or 9 ? _pending.Task : Task.CompletedTask;
    }

    private void Open(string path)
    {
        _ui.VerifyAccess();
        Assert(path == Output, "wrong open path");
        _opens++;
    }

    private void Exercise(string directory, string id, string prefix)
    {
        var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools.Native.NativeRecordPreview", true)!;
        var create = type.GetConstructors(Hidden).Single(c => c.GetParameters().Length == 5);
        _page = (FrameworkElement)create.Invoke([directory, "", (Func<string, string?>)Pick,
            (Action<string>)Open, (Func<string, string, string, Task>)Write]);
        Db.Text = Database;
        var banner = new TextBlock { Margin = new Thickness(8), Text = id };
        DockPanel.SetDock(banner, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(banner);
        panel.Children.Add(_page);
        var window = new Window { Content = panel, Width = 1040, Height = 720, ShowActivated = false };
        void Click() => Export.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, Export));
        void Capture(string file)
        {
            banner.Text = $"{id} · 选择 {_pickers} · 写入 {_writes} · 打开提示 {_opens} · 轮询 {Poll.IsEnabled}";
            EffectCases.Capture(panel, file);
        }
        try
        {
            window.Show();
            Assert(Export.IsVisible, "page not visible");
            if (scenario == 10)
            {
                if (!_page.IsLoaded) _page.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent, _page));
                Shutdown();
                var deadline = Stopwatch.StartNew();
                Until(() => deadline.ElapsedMilliseconds >= 300);
                Assert(!Poll.IsEnabled && !_page.IsEnabled && _writes == 0, "old Loaded restarted polling");
            }
            else
            {
                Until(() => Poll.IsEnabled);
                Selected.Text = Campaign;
                if (scenario != 1) Read();
                Assert(Export.IsEnabled, "export disabled before action");
                Click();
                if (scenario is 8 or 9)
                {
                    Until(() => _writes == 1);
                    Assert(!Export.IsEnabled, "export enabled during write");
                    Click();
                    Assert(!Export.IsEnabled && _writes == 1 && _pickers == 1, "nested click");
                    if (scenario == 9)
                    {
                        var one = Close();
                        var two = Close();
                        Assert(!one.IsCompleted && !two.IsCompleted && !Poll.IsEnabled && !_page.IsEnabled,
                            "close must stop timer and await export");
                        _pending.SetResult();
                        Await(Task.WhenAll(one, two));
                        Assert(_opens == 0 && !Poll.IsEnabled && !_page.IsEnabled, "late callback");
                    }
                    else _pending.SetResult();
                }
                if (scenario != 9) Until(() => Export.IsEnabled);
                if (scenario == 7)
                {
                    Assert(_writes == 1 && _opens == 0 && Status.Text.Contains("模拟写入失败"), "no failure detail");
                    Click();
                    Until(() => Export.IsEnabled);
                }
                switch (scenario)
                {
                    case 1: Assert(_pickers == 0 && _writes == 0 && _opens == 0, id); break;
                    case 2 or 4 or 5 or 6: Assert(_pickers == 1 && _writes == 0 && _opens == 0, id); break;
                    case 3 or 7 or 8:
                        int expected = scenario == 7 ? 2 : 1;
                        Assert(_pickers == expected && _writes == expected && _opens == 1 &&
                            Status.Text.Contains(Campaign) && Status.Text.Contains(Output), id);
                        break;
                }
            }
            Assert(_page.IsLoaded, "page not mounted");
            Capture(prefix + ".png");
            Console.WriteLine($"PASS {banner.Text}");
        }
        catch
        {
            try { Capture(prefix + "-FAIL.png"); }
            catch (Exception error) { Console.Error.WriteLine($"Screenshot {id} failed: {error.Message}"); }
            throw;
        }
        finally
        {
            _pending.TrySetResult();
            try { Shutdown(); } finally { window.Close(); }
        }
    }

    private void Shutdown()
    {
        Await(Close());
        Await(Close());
        Assert(!Poll.IsEnabled && !_page.IsEnabled, "polling or command after close");
        var capture = Field<object>("_capture");
        var listeners = (Delegate?)capture.GetType().GetField("Changed", Hidden)!.GetValue(capture);
        Assert(listeners is null || listeners.GetInvocationList().All(x => x.Target != _page), "capture still subscribed");
    }

    private static void Await(Task task)
    {
        Until(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    private static void Assert(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
    }

    private static void Until(Func<bool> ready)
    {
        var time = Stopwatch.StartNew();
        while (!ready())
        {
            if (time.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException("F03 pending");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
