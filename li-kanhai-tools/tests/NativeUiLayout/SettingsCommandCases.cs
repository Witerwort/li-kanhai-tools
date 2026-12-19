using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class SettingsCommandCases(int scenario)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private MainWindow _window = null!;
    private int _picks, _saves, _reads, _confirms, _backups, _applies;
    private bool _exists = true;
    private string _target = "", _original = "";
    private string PathText => ((TextBox)_window.FindName("ExeBox")).Text;
    private string Notice => ((TextBlock)_window.FindName("Notice")).Text;
    private bool Busy => (bool)typeof(MainWindow).GetField("_saving", Hidden)!.GetValue(_window)!;

    public static void Run(string evidence, int? selectedCase)
    {
        string root = Path.GetFullPath(evidence);
        string start = Environment.CurrentDirectory;
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] names = ["choose", "cancel", "missing", "conflict", "stale-picker", "write-failure",
                "readback", "refresh-reentry", "backup-cancel", "backup", "backup-missing", "backup-stale",
                "backup-readback", "refresh-retry"];
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i-1]}";
                string folder = Path.Combine(root, "fixtures", id);
                if (Directory.Exists(folder)) throw new IOException("Expected new fixture per scenario");
                Directory.CreateDirectory(folder);
                Environment.CurrentDirectory = folder;
                new SettingsCommandCases(i).Exercise(id, Path.Combine(root, id));
            }
        }
        finally
        {
            Environment.CurrentDirectory = start;
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    private void Invalidate()
    {
        var version = typeof(MainWindow).GetField("_settingsVersion", Hidden)!.GetValue(_window)!;
        version.GetType().GetMethod("Invalidate")!.Invoke(version, null);
    }

    private string? Pick()
    {
        _picks++;
        if (scenario == 5)
        {
            Click("重建备份", nested: true);
            Invalidate();
        }
        if (scenario == 3) _exists = false;
        return scenario == 2 ? null : _target;
    }

    private void Save(string root, string exe)
    {
        _saves++;
        Assert(!_ui.CheckAccess() && root == Path.GetDirectoryName(_target) && exe == _target, "path save input");
        if (scenario == 6) throw new IOException("合成路径拒绝");
    }

    private void Refresh()
    {
        _reads++;
        if (scenario == 8 && _reads == 1) Click("刷新状态", nested: true);
        if (scenario is 7 or 13 || scenario == 14 && _reads == 1) throw new IOException("合成读取失败");
    }

    private bool Confirm()
    {
        _confirms++;
        if (scenario == 11) _exists = false;
        if (scenario == 12) Invalidate();
        return scenario != 9;
    }

    private string Backup(string exe)
    {
        _backups++;
        Assert(!_ui.CheckAccess() && exe == _original, "backup target");
        return "模拟重建成功";
    }

    private void Exercise(string id, string prefix)
    {
        string directory = Path.GetFullPath($"old-{scenario}");
        _original = Path.Combine(directory, "SAN14PK_SC.exe");
        _target = Path.GetFullPath(Path.Combine("new", "sample.exe"));
        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 9);
        _window = (MainWindow)ctor.Invoke([directory, (Func<string,bool>)(_ => _exists), (Func<string?>)Pick,
            (Func<bool>)(() => scenario != 4), (Action<string,string>)Save, (Action)Refresh, (Func<bool>)Confirm,
            (Func<string,string>)Backup, (Func<object,Task<string>>)(_ => { _applies++; return Task.FromResult("模拟应用"); })]);
        _window.Width = 1120;
        _window.Height = 820;
        _window.ShowActivated = false;
        try
        {
            _window.Show();
            Idle();
            Assert(PathText == _original, "initial executable");
            Click(scenario switch { 8 or 14 => "刷新状态", >= 9 => "重建备份", _ => "选择 EXE" });
            Assert(PathText == (scenario is 1 or 7 ? _target : _original), "wrong published path");
            Assert(_picks == (scenario <= 7 ? 1 : 0) && _saves == (scenario is 1 or 6 or 7 ? 1 : 0),
                "picker or save count");
            Assert(_confirms == (scenario is >= 9 and <= 13 ? 1 : 0) &&
                _backups == (scenario is 10 or 13 ? 1 : 0), "backup count");
            Assert(_reads == (scenario is 1 or 7 or 8 or 10 or 13 or 14 ? 1 : 0), $"refresh count {_reads}");
            string? expected = scenario switch
            {
                3 or 11 => "主程序", 4 => "武将", 6 => "合成路径拒绝", 7 => "路径已保存",
                10 => "模拟重建成功", 13 => "备份已重建", 14 => "合成读取失败", _ => null
            };
            Assert(expected is null || Notice.Contains(expected), $"expected {expected}, got {Notice}");
            if (scenario is 7 or 13) Assert(Notice.Contains("合成读取失败"), "missing post-write detail");
            var view = (FrameworkElement)_window.Content;
            EffectCases.Capture(view, prefix + ".png");
            if (scenario is 7 or 13 or 14)
            {
                Click("保存并应用");
                Assert(_applies == 0 && Notice.Contains("重新读取"), "stale settings applied");
                if (scenario == 14)
                {
                    Click("刷新状态");
                    Click("保存并应用");
                    Assert(_applies == 1 && _reads == 3, "successful re-read did not unlock save");
                }
            }
            Assert(!Directory.EnumerateFiles(Environment.CurrentDirectory, "*", SearchOption.AllDirectories).Any(),
                "unexpected fixture write");
            Console.WriteLine($"PASS {id} picks={_picks} saves={_saves} confirms={_confirms} backups={_backups} reads={_reads} applies={_applies}");
        }
        catch
        {
            try { EffectCases.Capture((FrameworkElement)_window.Content, prefix + "-FAIL.png"); }
            catch (Exception error) { Console.Error.WriteLine("Capture failed: " + error.Message); }
            throw;
        }
        finally
        {
            _window.Close();
            Until(() => !_window.IsVisible);
        }
    }

    private void Click(string label, bool nested = false)
    {
        var button = Program.Descendants<ButtonBase>(_window).Single(b => Equals(b.Content, label));
        Assert(button.IsVisible && (nested || button.IsEnabled), "control unavailable " + label);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        if (nested) return;
        Until(() => !Busy);
        Idle();
        Assert(button.IsEnabled, "button remained disabled " + label);
    }

    private void Idle() => _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Until(Func<bool> done)
    {
        var time = Stopwatch.StartNew();
        while (!done())
        {
            if (time.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException("F01 pending");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Assert(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }
}

