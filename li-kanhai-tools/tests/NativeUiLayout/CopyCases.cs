using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class CopyCases(int scenario, string directory)
{
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly string _input = Path.Combine(directory, "source.bin");
    private readonly string _output = Path.Combine(directory, "copy.bin");
    private string Report => _output + ".report.json";
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _inputs, _builds, _targets, _reports;
    private Exception? _error;

    public static void Run(string evidence, int? selectedCase)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] cases = ["cancel-source", "invalid", "cancel-target", "same", "success", "retry",
                "busy", "existing-copy", "existing-report"];
            foreach (int i in CaseSelection.Numbers(cases.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{cases[i - 1]}";
                var directory = Path.GetFullPath(Path.Combine(evidence, "fixtures", id));
                if (Directory.Exists(directory)) throw new IOException("Use fresh evidence directory");
                Directory.CreateDirectory(directory);
                new CopyCases(i, directory).Exercise(id, Path.Combine(evidence, id));
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private string? PickInput()
    {
        _ui.VerifyAccess();
        _inputs++;
        return scenario == 1 ? null : _input;
    }

    private string? PickOutput(string source)
    {
        _ui.VerifyAccess();
        _targets++;
        Assert(source == _input && _builds == _targets, "target asked before validation");
        return scenario switch { 3 => null, 4 => _input, _ => _output };
    }

    // Bridge the internal contract without exposing production internals to this WPF test project.
    private Func<string, T> MakeBuilder<T>() => path =>
    {
        Assert(!_ui.CheckAccess() && path == _input, "unexpected source or UI thread");
        Interlocked.Increment(ref _builds);
        if (scenario == 2) throw new InvalidDataException("合成输入校验失败");
        if (scenario == 7 && !_release.Task.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        Func<string, string> report = output =>
        {
            Assert(!_ui.CheckAccess() && output == _output, "unexpected report path or UI thread");
            if (Interlocked.Increment(ref _reports) == 1 && scenario == 6)
                throw new IOException("模拟报告失败");
            return "{}";
        };
        return (T)Activator.CreateInstance(typeof(T), new byte[] { 1, 2, 3 }, report)!;
    };

    private FormationEditorPage Page()
    {
        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        var constructor = typeof(FormationEditorPage).GetConstructors(hidden).Single(c => c.GetParameters().Length == 4);
        var modelType = constructor.GetParameters()[0].ParameterType;
        var create = modelType.GetConstructors().Single(c => c.GetParameters().Length == 2);
        var plan = create.GetParameters()[1].ParameterType.GenericTypeArguments[1];
        var prepare = GetType().GetMethod(nameof(MakeBuilder), hidden)!.MakeGenericMethod(plan).Invoke(this, null);
        // No scenario store calls are allowed in the copy operation.
        var model = create.Invoke([null, prepare]);
        Action<string, Exception> notify = (_, ex) => { _ui.VerifyAccess(); _error = ex; };
        return (FormationEditorPage)constructor.Invoke([model, (Func<string?>)PickInput,
            (Func<string, string?>)PickOutput, notify]);
    }

    private void Exercise(string id, string prefix)
    {
        File.WriteAllText(_input, "unchanged");
        if (scenario == 8) File.WriteAllText(_output, "existing");
        if (scenario == 9) File.WriteAllText(Report, "existing");
        var page = Page();
        var banner = new TextBlock { Margin = new Thickness(8), Text = id };
        DockPanel.SetDock(banner, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(banner);
        panel.Children.Add(page);
        var window = new Window { Content = panel, Width = 980, Height = 520, ShowActivated = false };
        var state = (TextBlock)page.FindName("StateText");
        void Capture(string path)
        {
            // Redact only the local directory after asserting the full path.
            state.Text = state.Text.Replace(directory, "<fixture>", StringComparison.OrdinalIgnoreCase);
            banner.Text = $"{id} · 输入 {_inputs} · 校验 {_builds} · 目标 {_targets} · 报告 {_reports} · " +
                (_error?.GetType().Name ?? "无异常");
            EffectCases.Capture(panel, path);
        }
        try
        {
            window.Show();
            _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var button = Program.Descendants<ButtonBase>(page).Single(x => x.Content as string == "生成属性读取补丁");
            bool Busy() => (bool)page.DataContext.GetType().GetProperty("IsBusy")!.GetValue(page.DataContext)!;
            void Click() => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            Assert(button.IsVisible && button.IsEnabled, "copy unavailable");
            Click();
            if (scenario == 7)
            {
                Until(() => Volatile.Read(ref _builds) == 1);
                Assert(Busy() && !button.IsEnabled && !page.IsEnabled, "no busy guard");
                Click();
                Assert(_inputs == 1 && _targets == 0 && _error is null, "duplicate operation during copy");
                _release.SetResult();
            }
            Until(() => !Busy() && page.IsEnabled);
            bool pair = File.Exists(_output) && File.Exists(Report);
            switch (scenario)
            {
                case 1:
                    Assert(_inputs == 1 && _builds == 0 && _targets == 0 && _error is null, id);
                    break;
                case 2:
                    Assert(_builds == 1 && _targets == 0 && _error is InvalidDataException, id);
                    break;
                case 3:
                    Assert(_builds == 1 && _targets == 1 && _error is null, id);
                    break;
                case 4:
                    Assert(_targets == 1 && _error is InvalidOperationException, id);
                    break;
                case 5:
                case 7:
                    Assert(pair && _reports == 1 && _targets == 1, id);
                    break;
                case 6:
                    Assert(_error is IOException && _reports == 1 && !File.Exists(_output) && !File.Exists(Report), id);
                    _error = null;
                    Click();
                    Until(() => !Busy() && page.IsEnabled);
                    Assert(_reports == 2 && _inputs == 2 && _targets == 2, id);
                    break;
                case 8:
                    Assert(_error is IOException && File.ReadAllText(_output) == "existing" && !File.Exists(Report), id);
                    break;
                case 9:
                    Assert(_error is IOException && File.ReadAllText(Report) == "existing" && !File.Exists(_output), id);
                    break;
            }
            Assert(button.IsEnabled && File.ReadAllText(_input) == "unchanged", "input or availability changed");
            if (scenario is 5 or 6 or 7)
                Assert(_error is null && File.ReadAllBytes(_output).SequenceEqual(new byte[] { 1, 2, 3 }) &&
                    File.ReadAllText(Report) == "{}" && state.Text.Contains(Report), "copy and report");
            else
                Assert(_reports == 0 && Directory.GetFiles(directory).Length == (scenario is 8 or 9 ? 2 : 1),
                    "unexpected output");
            Capture(prefix + ".png");
            Console.WriteLine("PASS " + banner.Text);
        }
        catch
        {
            try { Capture(prefix + "-FAIL.png"); }
            catch (Exception error) { Console.Error.WriteLine($"Screenshot {id} failed: {error.Message}"); }
            throw;
        }
        finally
        {
            _release.TrySetResult();
            window.Close();
        }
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
            if (time.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException("F04 pending");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
