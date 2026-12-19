using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class SettingsCases(int scenario)
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly TaskCompletionSource<string> _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _writes, _traits, _refresh;
    private object? _draft;

    public static void Run(string evidence, int? selectedCase)
    {
        var previous = SynchronizationContext.Current;
        var original = Environment.CurrentDirectory;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] names = ["weights", "mufu", "cancel", "curve", "invalid", "reset", "conflict",
                "missing", "retry", "repeated", "switch", "readback"];
            string root = Path.GetFullPath(evidence);
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i-1]}";
                string folder = Path.Combine(root, "fixtures", id);
                if (Directory.Exists(folder)) throw new IOException("Expected fresh evidence directory");
                Directory.CreateDirectory(folder);
                Environment.CurrentDirectory = folder;
                new SettingsCases(i).Exercise(id, Path.Combine(root, id));
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Environment.CurrentDirectory = original;
        }
    }

    private Task<string> Apply(object draft)
    {
        _draft = draft;
        _writes++;
        return scenario switch
        {
            9 when _writes == 1 => Task.FromException<string>(new IOException("合成写入失败")),
            10 or 11 => _pending.Task,
            _ => Task.FromResult("模拟成功")
        };
    }

    private void Refresh()
    {
        _refresh++;
        if (scenario == 12) throw new IOException("合成回读失败");
    }

    private void Exercise(string id, string prefix)
    {
        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 7);
        var owner = (MainWindow)ctor.Invoke(["isolated", (Func<string,bool>)(_ => scenario != 8),
            (Func<object,Task<string>>)Apply, (Func<bool>)(() => scenario == 7), (Func<bool>)(() => true),
            (Action)(() => _traits++), (Action)Refresh]);
        owner.Width = 1120;
        owner.Height = 820;
        owner.ShowActivated = false;
        try
        {
            owner.Show();
            _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            if (scenario <= 6) ExerciseDialog(owner, prefix);
            else ExerciseSave(owner, prefix);
            Assert(!Directory.EnumerateFiles(Environment.CurrentDirectory, "*", SearchOption.AllDirectories).Any(),
                "unexpected files");
            Console.WriteLine($"PASS {id} writes={_writes} traits={_traits} refresh={_refresh}");
        }
        catch
        {
            try { EffectCases.Capture((FrameworkElement)owner.Content, prefix + "-FAIL.png"); }
            catch (Exception error) { Console.Error.WriteLine("Failed to capture: " + error.Message); }
            throw;
        }
        finally
        {
            _pending.TrySetCanceled();
            owner.Close();
            Until(() => !owner.IsVisible);
        }
    }

    private void ExerciseDialog(MainWindow owner, string prefix)
    {
        bool weights = scenario <= 3;
        string type = weights ? "PolicyWeightsWindow" : "FakeNewsCurveWindow";
        var edit = typeof(MainWindow).Assembly.GetType("LiKanhaiTools." + type)!.GetMethod("Edit")!;
        var original = new Dictionary<int,int> { [1] = 37, [43] = 44, [999] = 17 };
        int[] curve = [3, 7, 9, 21, 38, 99];
        Exception? error = null;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                var dialog = Application.Current.Windows.OfType<Window>().Single(w => w.Owner == owner && w.IsVisible);
                var fields = Program.Descendants<TextBox>(dialog).ToArray();
                var panel = (FrameworkElement)dialog.Content;
                var buttons = Program.Descendants<Button>(dialog).Where(b => b.Content is string).ToArray();
                void Press(string label) => Click(buttons.Single(b => Equals(b.Content, label)));
                Assert(fields.Length == (weights ? scenario == 2 ? 32 : 31 : 6), "field count");
                switch (scenario)
                {
                    case 1:
                        fields[0].Text = " 0 ";
                        fields[1].Text = "100";
                        break;
                    case 2:
                        fields[^1].Text = "75";
                        fields[^1].BringIntoView();
                        break;
                    case 3:
                        fields[0].Text = "88";
                        break;
                    case 4:
                        fields[0].Text = "1";
                        fields[^1].Text = "100";
                        break;
                    case 5:
                        fields[2].Text = "101";
                        Assert(fields[2].Text == "101" && fields[2].BorderBrush is SolidColorBrush brush &&
                            brush.Color == Colors.Red, "invalid point not preserved or highlighted");
                        break;
                    case 6:
                        fields[0].Text = "0";
                        Press("恢复默认");
                        Assert(fields.All(x => int.TryParse(x.Text, out int value) && value is >= 1 and <= 100),
                            "default curve");
                        break;
                }
                EffectCases.Capture(panel, prefix + ".png");
                if (scenario == 3) dialog.Close();
                else Press(scenario == 5 ? "取消" : weights ? "确定" : "使用此曲线");
            }
            catch (Exception ex)
            {
                error = ex;
                foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w.Owner == owner).ToArray())
                    w.Close();
            }
        };
        timer.Start();
        object? result;
        try { result = edit.Invoke(null, weights ? [owner, original, scenario == 2] : [owner, curve]); }
        finally { timer.Stop(); }
        if (error is not null) throw error;
        Assert(original[1] == 37 && original[43] == 44 && curve.SequenceEqual([3,7,9,21,38,99]), "source mutated");
        switch (scenario)
        {
            case 1 or 2:
                var saved = (Dictionary<int,int>)result!;
                Assert(saved[999] == 17 && (scenario == 1
                    ? saved[1] == 0 && saved[2] == 100 && saved[43] == 44
                    : saved[43] == 75), "weight value or hidden/unknown loss");
                break;
            case 3 or 5:
                Assert(result is null, "cancel retained a draft result");
                break;
            case 4: Assert(((int[])result!).SequenceEqual([1,7,9,21,38,100]), "curve limits"); break;
            case 6: Assert(result is int[] { Length: 6 }, "reset"); break;
        }
    }

    private void ExerciseSave(MainWindow owner, string prefix)
    {
        var save = Program.Descendants<ButtonBase>(owner).Single(b => Equals(b.Content, "保存并应用"));
        var panel = (Border)owner.FindName("GamePage");
        var notice = (TextBlock)owner.FindName("Notice");
        var toggle = (ToggleButton)owner.FindName("PercentDamageReductionSwitch");
        toggle.BringIntoView();
        toggle.IsChecked = true;
        var weights = (Dictionary<int,int>)owner.GetType().GetField("_policyWeights", Hidden)!.GetValue(owner)!;
        var curve = (int[])owner.GetType().GetField("_fakeNewsPoints", Hidden)!.GetValue(owner)!;
        weights[1] = 19;
        curve[0] = 12;
        Assert(save.IsVisible && save.IsEnabled, "save not available");
        Click(save);
        if (scenario is 10 or 11)
        {
            Until(() => _writes == 1);
            Assert(!panel.IsEnabled && !save.IsEnabled, "save enabled while busy");
            Click(save);
            Assert(_writes == 1 && !panel.IsEnabled, "nested save");
            if (scenario == 10)
            {
                weights[1] = 78;
                curve[0] = 42;
                var snapshot = _draft!;
                var pendingWeights = (Dictionary<int,int>)snapshot.GetType().GetProperty("Weights")!.GetValue(snapshot)!;
                var pendingCurve = (int[])snapshot.GetType().GetProperty("Curve")!.GetValue(snapshot)!;
                Assert(pendingWeights[1] == 19 && pendingCurve[0] == 12, "mutable save request");
            }
            else owner.GetType().GetField("_exe", Hidden)!.SetValue(owner, "other");
            _pending.SetResult("模拟成功");
        }
        Until(() => panel.IsEnabled);
        _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        switch (scenario)
        {
            case 7: Assert(_writes == 0 && notice.Text.Contains("040"), "040 protection"); break;
            case 8: Assert(_writes == 0 && notice.Text.Contains("主程序"), "missing path"); break;
            case 9:
                Assert(_writes == 1 && _traits == 0 && _refresh == 0 && notice.Text.Contains("合成写入失败") &&
                    weights[1] == 19 && curve[0] == 12 && toggle.IsChecked == true, "failure lost draft");
                Click(save);
                Until(() => panel.IsEnabled);
                Assert(_writes == 2 && _traits == 1 && _refresh == 1, "retry");
                break;
            case 10: Assert(_writes == 1 && _traits == 1 && _refresh == 1, "repeat changed counts"); break;
            case 11: Assert(_writes == 1 && _traits == 0 && _refresh == 0, "stale refresh"); break;
            case 12:
                Assert(_writes == 1 && notice.Text.Contains("已保存") && notice.Text.Contains("合成回读失败"),
                    "refresh failure incorrectly treated as write failure");
                Click(save);
                _ui.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert(_writes == 1 && notice.Text.Contains("重新读取"), "refuse save until reload");
                break;
        }
        EffectCases.Capture((FrameworkElement)owner.Content, prefix + ".png");
    }

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));

    private static void Until(Func<bool> done)
    {
        var elapsed = Stopwatch.StartNew();
        while (!done())
        {
            if (elapsed.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException("F01 pending");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static void Assert(bool value, string label)
    {
        if (!value) throw new Exception(label);
    }
}
