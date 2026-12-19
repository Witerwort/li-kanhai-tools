using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class ShellUpdateCases(int scenario)
{
    private const string Version = "9.8.7";
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly TaskCompletionSource<(string?, bool)> _query = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string> _job = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _checks, _prompts, _ignores, _preparations, _handoffs;
    private string? _error;
    private bool _staleProgress;
    private IProgress<int>? _progress;
    private CancellationToken _token;
    private MainWindow _window = null!;
    private Button Check => (Button)_window.FindName("CheckUpdateButton");
    private Button Install => (Button)_window.FindName("InstallUpdateButton");
    private Border Game => (Border)_window.FindName("GamePage");
    private TextBlock Hint => (TextBlock)_window.FindName("UpdateHint");
    private TextBlock Notice => (TextBlock)_window.FindName("Notice");

    public static void Run(string evidence, int? selectedCase)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        string previousDirectory = Environment.CurrentDirectory;
        try
        {
            string root = Path.GetFullPath(evidence);
            string[] names = ["current", "failed-query", "ignored-auto", "ignored-manual", "ignore", "later",
                "saving", "occupied", "cancel", "failed-download", "repeat", "late-query", "handoff"];
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i - 1]}";
                string folder = Path.Combine(root, "fixtures", id);
                if (Directory.Exists(folder)) throw new IOException("Use a fresh output path");
                Directory.CreateDirectory(folder);
                Environment.CurrentDirectory = folder;
                new ShellUpdateCases(i).Exercise(folder, id, Path.Combine(root, id));
            }
        }
        finally
        {
            Environment.CurrentDirectory = previousDirectory;
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private Task<(string?, bool)> Query()
    {
        _checks++;
        return scenario switch
        {
            1 => Task.FromResult<(string?, bool)>((null, false)),
            2 => Task.FromException<(string?, bool)>(new IOException("合成查询失败")),
            12 => _query.Task,
            _ => Task.FromResult<(string?, bool)>((Version, scenario is 3 or 4))
        };
    }

    private int Prompt(string version)
    {
        _ui.VerifyAccess();
        Assert(version == Version, "prompt version");
        _prompts++;
        return scenario switch { 5 => 2, 13 => 1, _ => 0 };
    }

    private Task<string> Prepare(string version, IProgress<int> progress, CancellationToken token)
    {
        Assert(version == Version, "wrong prepared version");
        _preparations++;
        _token = token;
        _progress = progress;
        return _job.Task;
    }

    private void Exercise(string folder, string id, string prefix)
    {
        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 8);
        _window = (MainWindow)ctor.Invoke([folder, (Func<Task<(string?, bool)>>)Query, (Func<string, int>)Prompt,
            (Action<string>)(version => { Assert(version == Version, "ignore version"); _ignores++; }),
            (Func<bool>)(() => scenario == 8), (Func<string, IProgress<int>, CancellationToken, Task<string>>)Prepare,
            (Action<string>)(job => { Assert(job == "fake-job", "handoff mismatch"); _handoffs++; }),
            (Action<string>)(error =>
            {
                _error = error;
                if (scenario != 10) return;
                _progress!.Report(91);
                _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                _staleProgress = Hint.Text.Contains("91%");
            })]);
        _window.Width = 1060;
        _window.Height = 740;
        _window.ShowActivated = false;
        var content = (FrameworkElement)_window.Content;
        void SetSaving(bool value) => typeof(MainWindow).GetField("_saving", Hidden)!.SetValue(_window, value);
        void Capture(string filename)
        {
            _window.Title = id;
            _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            EffectCases.Capture(content, filename);
        }
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        try
        {
            _window.Show();
            _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert(_window.IsVisible && Check.IsVisible && _checks == 0, "shell not isolated");
            if (scenario is 3 or 4)
            {
                var auto = (Task)typeof(MainWindow).GetMethod("CheckUpdatesAsync", Hidden)!.Invoke(_window, [false])!;
                Until(() => auto.IsCompleted);
                auto.GetAwaiter().GetResult();
                Assert(_checks == 1 && _prompts == 0 && !Install.IsVisible && Hint.Text.Contains("已忽略"), "auto ignore");
            }
            Task? slow = null;
            if (scenario == 12)
                slow = (Task)typeof(MainWindow).GetMethod("CheckUpdatesAsync", Hidden)!.Invoke(_window, [true])!;
            else if (scenario != 3) Click(Check);
            _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            switch (scenario)
            {
                case 1:
                    Assert(!Install.IsVisible && Hint.Text.Contains("最新") && _prompts == 0, id);
                    break;
                case 2:
                    Assert(!Install.IsVisible && Notice.Text.Contains("合成查询失败") &&
                        Hint.ToolTip?.ToString()?.Contains("合成查询失败") == true, id);
                    break;
                case 3:
                    Assert(_ignores == 0 && _preparations == 0, id);
                    break;
                case 4:
                case 6:
                    Assert(_checks == (scenario == 4 ? 2 : 1) && _prompts == 1 && Install.IsVisible &&
                        Hint.Text.Contains(Version) && _ignores == 0 && _preparations == 0, id);
                    break;
                case 5:
                    Assert(!Install.IsVisible && _ignores == 1 && Hint.Text.Contains("已忽略"), id);
                    break;
                case 7:
                    SetSaving(true);
                    Click(Install);
                    _window.Close();
                    Assert(_window.IsVisible && _preparations == 0 && Notice.Text.Contains("保存"), id);
                    SetSaving(false);
                    break;
                case 8:
                    Click(Install);
                    Assert(_preparations == 0 && _error?.Contains("游戏") == true && Game.IsEnabled && Check.IsEnabled, id);
                    break;
                case 9 or 10 or 11 or 13:
                    if (scenario != 13) Click(Install);
                    Until(() => _preparations == 1);
                    _progress!.Report(43);
                    Until(() => Hint.Text.Contains("43%"));
                    Assert(!Game.IsEnabled && !Install.IsEnabled && !Check.IsEnabled, "busy controls");
                    if (scenario == 11)
                    {
                        Click(Install);
                        Click(Check);
                        Assert(_checks == 1 && _preparations == 1 && _prompts == 1, id);
                    }
                    if (scenario == 13)
                    {
                        Assert(_handoffs == 0, "handoff before download");
                        Capture(prefix + ".png");
                        _job.SetResult("fake-job");
                        Until(() => !_window.IsVisible);
                        Assert(_handoffs == 1, "no handoff on successful close");
                        break;
                    }
                    if (scenario == 10) _job.SetException(new IOException("合成下载失败"));
                    else
                    {
                        _window.Close();
                        Assert(_window.IsVisible && _token.IsCancellationRequested, "close failed to cancel");
                        _job.SetResult("must-not-start");
                    }
                    Until(() => Game.IsEnabled && Check.IsEnabled);
                    _progress.Report(91);
                    _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Assert(_window.IsVisible && Install.IsEnabled && _handoffs == 0 &&
                        (scenario == 10 ? !_staleProgress && _error == "合成下载失败" && Hint.Text.Contains("未完成") : Hint.Text.Contains("取消")), id);
                    break;
                case 12:
                    Assert(!Check.IsEnabled && _checks == 1, id);
                    Click(Check);
                    Assert(_checks == 1, "duplicate check");
                    Capture(prefix + ".png");
                    _window.Close();
                    Until(() => !_window.IsVisible);
                    _query.SetResult((Version, false));
                    Until(() => slow!.IsCompleted);
                    slow!.GetAwaiter().GetResult();
                    Assert(_prompts == 0 && _preparations == 0 && _handoffs == 0, "late prompt");
                    break;
            }
            if (scenario is not (12 or 13)) Capture(prefix + ".png");
            Assert(_checks == (scenario == 4 ? 2 : 1) && _handoffs == (scenario == 13 ? 1 : 0), "unexpected side effect");
            Assert(!Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(), "unexpected fixture write");
            Console.WriteLine($"PASS {id} checks={_checks} prompts={_prompts} ignore={_ignores} prepare={_preparations} handoff={_handoffs}");
        }
        catch
        {
            try { EffectCases.Capture(content, prefix + "-FAIL.png"); }
            catch (Exception error) { Console.Error.WriteLine($"Screenshot {id} failed: {error.Message}"); }
            throw;
        }
        finally
        {
            SetSaving(false);
            _job.TrySetCanceled();
            _query.TrySetResult((null, false));
            if (_window.IsVisible)
            {
                _window.Close();
                Until(() => !_window.IsVisible);
            }
        }
    }

    private static void Assert(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static void Until(Func<bool> done)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException("F12 pending");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }
}
