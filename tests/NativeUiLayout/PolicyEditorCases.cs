using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class PolicyEditorCases(int scenario, string folder, string prefix)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly string _config = Path.Combine(folder, "config.json");
    private readonly string _preset = Path.Combine(folder, "personal.json");
    private readonly List<Exception> _errors = [];
    private const string Invalid = "{\"policyCapacity\":{\"Initial\":[99],\"Maximum\":[2],\"unknown\":\"safe\"},\"external\":13}";
    private static string Valid(int n, string tag) => JsonSerializer.Serialize(new
    {
        external = tag,
        policyCapacity = new { Initial = Enumerable.Repeat(n, 30), Maximum = Enumerable.Repeat(7, 30), unknown = tag }
    });

    public static void Run(string directory, int? selectedCase)
    {
        string[] names = ["priority", "fallback", "damaged-default", "personal", "built-in",
            "damaged-target", "correct", "restore", "hidden", "mufu", "legacy"];
        var start = Environment.CurrentDirectory;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            var root = Path.GetFullPath(directory);
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i-1]}";
                var path = Path.Combine(root, "fixtures", id);
                if (Directory.Exists(path)) throw new IOException("Need a new fixture");
                Environment.CurrentDirectory = Directory.CreateDirectory(path).FullName;
                var test = new PolicyEditorCases(i, path, Path.Combine(root, id));
                if (i == 11) test.Legacy();
                else test.Editor();
                Console.WriteLine($"PASS {id} expected-errors={test._errors.Count}");
            }
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Environment.CurrentDirectory = start;
        }
    }

    private void Legacy()
    {
        int reads = 0;
        void Refresh()
        {
            reads++;
            if (reads == 3) throw new IOException("合成目录读取异常");
        }
        var ctor = typeof(MainWindow).GetConstructors(Hidden).Single(c => c.GetParameters().Length == 7);
        var window = (MainWindow)ctor.Invoke([folder, (Func<string,bool>)(_ => false),
            (Func<object,Task<string>>)(_ => throw new Exception("unexpected apply")),
            (Func<bool>)(() => false), (Func<bool>)(() => false), (Action)(() => { }), (Action)Refresh]);
        window.ShowActivated = false;
        var panel = (FrameworkElement)window.Content;
        try
        {
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var notice = (TextBlock)window.FindName("Notice");
            var refresh = (Button)window.FindName("RefreshStateButton");
            var root = (StackPanel)((FrameworkElement)window.FindName("EffectPanel")).Parent;
            void Idle()
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                window.UpdateLayout();
            }
            void Reload()
            {
                Assert(refresh.IsEnabled && refresh.IsVisible, "refresh disabled");
                refresh.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, refresh));
                Idle();
            }
            void Quiet()
            {
                Assert(notice.Visibility == Visibility.Collapsed && notice.DesiredSize.Height == 0 &&
                    string.IsNullOrEmpty(notice.Text), "routine notice or empty row");
                Assert(window.FindName("LegacyHint") == null &&
                    !Program.Descendants<Expander>(window).Any(x => Equals(x.Header, "备份与兼容说明")) &&
                    !Program.Descendants<TextBlock>(window).Any(x => x.Text.Contains("检测到旧版组件") ||
                        x.Text.Contains("备份：EXE")), "legacy reminder or section");
                Assert(root.Children.Cast<UIElement>().Last() == ((TextBlock)window.FindName("EffectIssue")).Parent,
                    "unexpected footer after effect errors");
            }
            Assert(typeof(MainWindow).GetMethod("BindLegacyHint", Hidden) == null &&
                typeof(MainWindow).GetMethod("UpdateLegacyHint", Hidden) == null, "legacy scanner remains");
            Quiet();
            Reload();
            Quiet();
            foreach (var relative in new[] { "features/bili/B站今日牢房查询.exe", "features/records/WarRecordSystem.exe",
                "features/records/engine/WarRecordEngine.exe" })
            {
                string path = Path.Combine(folder, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, [0]);
            }
            typeof(MainWindow).GetMethod("UpdateRootHint", Hidden)!.Invoke(window, []);
            Reload();
            Quiet();
            Reload();
            Assert(notice.IsVisible && notice.ActualHeight > 0 && notice.Text.Contains("合成目录读取异常"),
                "read error must reach the user");
            Reload();
            Quiet();
            Assert(reads == 4, "not all refreshes reached the isolated source");
            EffectCases.Capture(panel, prefix + ".png");
        }
        catch
        {
            EffectCases.Capture(panel, prefix + "-FAIL.png");
            throw;
        }
        finally
        {
            window.Close();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert(!window.IsVisible, "host remained open");
        }
    }

    private void Editor()
    {
        bool weights = scenario is 9 or 10;
        string typeName = weights ? "PolicyWeightsWindow" : "PolicyCapacityDialog";
        var type = typeof(MainWindow).Assembly.GetType("LiKanhaiTools." + typeName, true)!;
        var method = type.GetMethod(weights ? "Edit" : "EditAt",
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)!;
        var original = new Dictionary<int,int> { [1] = 98, [43] = 88, [999] = 17 };
        string current = Valid(1, "main"), preset = scenario == 3 ? Invalid : Valid(4, "personal");
        if (!weights)
        {
            if (scenario != 2) File.WriteAllText(_config, current);
            File.WriteAllText(_preset, preset);
        }
        var owner = new Window { Content = new Grid(), Width = 900, Height = 740, ShowActivated = false, ShowInTaskbar = false };
        owner.Show();
        Exception? fault = null;
        bool visited = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Window? dialog = null;
            try
            {
                dialog = owner.OwnedWindows.Cast<Window>().Single(w => w.IsVisible);
                visited = true;
                var panel = (FrameworkElement)dialog.Content;
                void Press(string text)
                {
                    var b = Program.Descendants<Button>(dialog).Single(b => Equals(b.Content, text));
                    Assert(b.IsVisible && b.IsEnabled, "disabled " + text);
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
                    dialog.UpdateLayout();
                }
                if (weights)
                {
                    var boxes = Program.Descendants<TextBox>(dialog).ToArray();
                    Assert(boxes.Length == (scenario == 9 ? 31 : 32) && boxes[0].Text == "98", "weights layout");
                    Press("恢复默认");
                    Assert(boxes[0].Text == "10" && boxes[^1].Text == "6", "weight defaults");
                    boxes[^1].BringIntoView();
                    EffectCases.Capture(panel, prefix + ".png");
                    Press("确定");
                    return;
                }
                var grid = Program.Descendants<Grid>(dialog).Single(g => g.Children.OfType<TextBox>().Count() == 60);
                var first = grid.Children.OfType<TextBox>().Single(b => Grid.GetRow(b) == 1 && Grid.GetColumn(b) == 2);
                Assert(first.Text == (scenario == 2 ? "4" : "1"), "wrong initial source");
                switch (scenario)
                {
                    case 1: first.Text = "2"; break;
                    case 2: first.Text = "7"; break;
                    case 3:
                        Press("载入我的默认");
                        Assert(first.Text == "1" && _errors.Single() is InvalidDataException, "damaged preset");
                        break;
                    case 4:
                        first.Text = "5";
                        Press("保存为我的默认");
                        Assert(dialog.IsVisible && _errors.Count == 0, "personal save must not close editor");
                        break;
                    case 5:
                        Press("恢复内置");
                        Assert(first.Text == "3", "built-in first cell");
                        break;
                    case 6:
                        first.Text = "6";
                        File.WriteAllText(_config, Invalid);
                        Press("保存配置");
                        Assert(dialog.IsVisible && _errors.Single() is InvalidDataException &&
                            first.Text == "6", "corrupt target lost draft");
                        break;
                    case 7:
                        first.Text = "8";
                        Press("保存配置");
                        Assert(dialog.IsVisible && _errors.Single() is ArgumentException &&
                            File.ReadAllText(_config) == current, "invalid edit");
                        first.Text = "0";
                        break;
                    case 8:
                        first.Text = "2";
                        Press("载入我的默认");
                        Assert(first.Text == "4", "restore preset");
                        break;
                }
                EffectCases.Capture(panel, prefix + ".png");
                Press(scenario is 2 or 5 or 7 ? "保存配置" : "取消");
                if (dialog.IsVisible) throw new Exception($"unexpected open dialog: {_errors.LastOrDefault()}");
            }
            catch (Exception error)
            {
                fault = error;
                try { EffectCases.Capture((FrameworkElement)(dialog ?? owner).Content, prefix + "-FAIL.png"); }
                catch (Exception imageError) { Console.Error.WriteLine(imageError.Message); }
                foreach (var child in owner.OwnedWindows.Cast<Window>().ToArray()) child.Close();
            }
        };
        object? result;
        timer.Start();
        try
        {
            result = method.Invoke(null, weights ? [owner, original, scenario == 10]
                : [owner, _config, _preset, (Action<Exception>)_errors.Add]);
        }
        finally { timer.Stop(); owner.Close(); }
        if (fault != null) throw fault;
        Assert(visited && _errors.Count == (scenario is 3 or 6 or 7 ? 1 : 0), "unexpected errors");
        if (weights)
        {
            var values = (Dictionary<int,int>)result!;
            Assert(values[1] == 10 && values[43] == (scenario == 10 ? 6 : 88) &&
                values[999] == 17 && original[1] == 98 && original[43] == 88, "weight preservation");
            return;
        }
        if (scenario is 2 or 5 or 7)
        {
            Assert(result != null, "successful save missing value");
            VerifyFile(_config, scenario switch { 2 => 7, 5 => 3, _ => 0 }, scenario == 2 ? null : "main");
        }
        else Assert(result == null && File.ReadAllText(_config) == (scenario == 6 ? Invalid : current), "cancel changed main");
        if (scenario == 4) VerifyFile(_preset, 5, "personal");
        else Assert(File.ReadAllText(_preset) == preset, "personal defaults overwritten");
    }

    private static void VerifyFile(string path, int first, string? tag)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var section = doc.RootElement.GetProperty("policyCapacity");
        var initial = section.GetProperty("Initial");
        Assert(initial.GetArrayLength() == 30 && initial[0].GetInt32() == first &&
            section.GetProperty("Maximum").GetArrayLength() == 30, "wrong shape or value");
        if (tag == null) Assert(!doc.RootElement.TryGetProperty("external", out _) &&
            !section.TryGetProperty("unknown", out _), "unrelated preset metadata copied");
        else Assert(doc.RootElement.GetProperty("external").GetString() == tag &&
            section.GetProperty("unknown").GetString() == tag, "unknown fields lost");
    }

    private static void Assert(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
