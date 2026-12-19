using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace NativeUiLayout;

internal sealed partial class LivePageCases(int scenario)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private FrameworkElement _page = null!;
    private Type _reader = null!;
    private int _reads, _writes;
    private string _source = "A";

    public static void Run(string evidence, int? selectedCase)
    {
        string[] names = ["sort", "reentry", "filter", "source", "retry", "cancel",
            "readonly", "no-selection", "snapshot", "stale-row", "reload", "empty-source", "aba", "hidden", "invalid", "late-save", "probe-retry", "probe-empty"];
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            Directory.CreateDirectory(evidence);
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
                new LivePageCases(i).Exercise(evidence, $"B-E2E-{i:00}-{names[i - 1]}");
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private T Field<T>(string name) => (T)_page.GetType().GetField(name, Hidden)!.GetValue(_page)!;
    private Button Button(string name) => Program.Descendants<Button>(_page).Single(b => Equals(b.Content, name));
    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, b));
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    private static void Wait(Func<bool> done)
    {
        var time = Stopwatch.StartNew();
        while (!done())
        {
            if (time.Elapsed.TotalSeconds > 8) throw new TimeoutException("live page still pending");
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        }
    }

    private Type Nested(string name) => _reader.GetNestedType(name, BindingFlags.NonPublic | BindingFlags.Public)!;
    private object New(string name, params object[] values) => Activator.CreateInstance(Nested(name), values)!;
    private Array List(string name, params object[] items)
    {
        var result = Array.CreateInstance(Nested(name), items.Length);
        for (int i = 0; i < items.Length; i++) result.SetValue(items[i], i);
        return result;
    }

    private object Record(string name)
    {
        var field = New("LiveRecordField", "资金", "25", scenario == 7 ? 0L : 1L, 1, 0U, 100U, false);
        return New("LiveRecordRow", Enum.Parse(Nested("LiveCategory"), "Global"), 1, name, 0L, (ushort)0,
            List("LiveRecordField", field));
    }

    private async Task<object> Reply(Type type, bool write)
    {
        int count = write ? ++_writes : ++_reads;
        if (scenario is 2 or 3 or 4 or 13 or 14 || scenario is 9 or 16 && write || scenario == 11 && count == 1)
            await _gate.Task;
        if ((scenario == 5 && count == 1) || scenario == 13) throw new IOException("合成错误");
        if (scenario == 6) throw new OperationCanceledException("取消不作错误");
        if (scenario <= 6 || scenario == 14)
        {
            var rows = List("RelationshipReportRow",
                New("RelationshipReportRow", 1, "甲", "甲城", "合成", 1, "一", 0, ""),
                New("RelationshipReportRow", 2, "乙", "乙城", "合成", 3, "二三四", 0, ""));
            return Activator.CreateInstance(type, "合成完成", rows)!;
        }
        if (scenario is 12 or 13 or 17 or 18) throw new IOException("意外读取");
        return write ? Record("回读") : List("LiveRecordRow", Record("样例"));
    }

    private int probes;
    private (int,string)[] Probe()
    {
        probes++;
        if ((scenario == 17 && probes == 1) || (scenario == 18 && probes == 2))
            throw new IOException("合成探测失败");
        return scenario == 18 && probes >= 3 ? [] : [(101, "甲"), (102, "乙")];
    }

    private FrameworkElement Create()
    {
        string name = scenario switch
        {
            <= 6 or 14 => "EntertainmentPage",
            <= 11 or 15 or 16 => "LiveRecordsPage",
            _ => "LiveOfficerPage"
        };
        var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools." + name, true)!;
        var constructor = type.GetConstructors(Hidden).Single(c =>
            c.GetParameters().Length == (name == "LiveRecordsPage" ? 3 : 2));
        var contract = constructor.GetParameters().Single(p => p.ParameterType.Name.StartsWith("ILiveSession")).ParameterType;
        _reader = contract.GenericTypeArguments.Single();
        var fake = SyntheticLiveSession.Create(Reply);
        Check(contract.IsInstanceOfType(fake), "wrong synthetic session");
        object[] args = name switch
        {
            "EntertainmentPage" => [(Func<string>)(() => _source), fake],
            "LiveOfficerPage" => [fake, (Func<(int,string)[]>)Probe],
            _ => [New("LiveBattle", 101, 0L, 0L, 0L, 0L, 0L, (ushort)200),
                (Func<ushort,Task>)(_ => throw new Exception("unexpected navigation")), fake]
        };
        return (FrameworkElement)constructor.Invoke(args);
    }

    private void Relationships()
    {
        var read = Button("读取当前关系表");
        var write = Button("随机补满亲爱和厌恶");
        var report = Field<DataGrid>("report");
        var slider = Field<Slider>("distance");
        var result = Field<TextBlock>("result");
        var search = Field<TextBox>("search");
        slider.Value = 50;
        Check(Field<TextBlock>("distanceLabel").Text.Contains("50"), "distance 50");
        slider.Value = 51;
        Check(Field<TextBlock>("distanceLabel").Text == "无限制", "distance 51");
        Click(read);
        if (scenario is 2 or 3 or 4 or 14)
        {
            Check(!read.IsEnabled && !write.IsEnabled && !slider.IsEnabled, "pending controls");
            if (scenario == 2) { Click(read); Click(write); }
            if (scenario == 3) search.Text = "甲";
            if (scenario == 4) _source = "B";
            if (scenario == 14) { _page.Visibility = Visibility.Hidden; _page.Visibility = Visibility.Visible; }
            _gate.SetResult();
        }
        Wait(() => read.IsEnabled);
        Check(_reads == 1 && _writes == 0 && write.IsEnabled && slider.IsEnabled, "duplicate or stuck");
        if (scenario is 3 or 4 or 6 or 14)
        {
            Check(report.Items.Count == 0 && string.IsNullOrEmpty(result.Text), "stale or canceled result");
            return;
        }
        if (scenario == 5)
        {
            Check(result.Text.Contains("合成错误"), "failure missing");
            Click(read);
            Wait(() => read.IsEnabled);
            Check(_reads == 2, "retry");
        }
        Check(result.Text == "合成完成" && report.Items.Count == 2 &&
            (string)Nested("RelationshipReportRow").GetProperty("Name")!.GetValue(report.Items[0])! == "乙",
            "report sorting");
        if (scenario == 2)
        {
            search.Text = " 甲 ";
            Check(report.Items.Count == 1 && Field<TextBlock>("count").Text == "共 1 人", "relationship filter");
        }
    }

    private void Records()
    {
        var list = Field<ListBox>("records");
        var search = Field<TextBox>("search");
        var save = Field<Button>("save");
        var refresh = Button("重新读取");
        var status = Field<TextBlock>("status");
        Wait(() => _reads > 0);
        if (scenario == 11)
        {
            search.Text = "样例";
            _gate.SetResult();
            Wait(() => refresh.IsEnabled);
            Check(list.Items.Count == 0 && !save.IsEnabled, "stale records");
            Click(refresh);
            Wait(() => refresh.IsEnabled);
            Check(_reads == 2 && list.Items.Count == 1 && save.IsEnabled, "reload filtered");
            return;
        }
        Wait(() => refresh.IsEnabled);
        Check(list.Items.Count == 1 && list.SelectedIndex == 0, "missing record");
        if (scenario == 7)
            Check(!save.IsEnabled && status.Text.Contains("查看"), "readonly");
        else
            Check(save.IsEnabled, "expected editable");
        if (scenario == 8) { search.Text = "无匹配"; Check(list.SelectedIndex == -1 && !save.IsEnabled, "selection"); }
        if (scenario == 10)
        {
            list.ItemsSource = List("LiveRecordRow", Record("替换"));
            list.SelectedIndex = 0;
        }
        if (scenario is 9 or 15 or 16)
        {
            var input = Program.Descendants<TextBox>(Field<StackPanel>("fields")).Single();
            input.Text = scenario == 15 ? "101" : "26";
            Click(save);
            if (scenario == 15)
            {
                Check(_writes == 0 && status.Text.Contains("100") && input.Text == "101", "invalid value");
                return;
            }
            Check(!save.IsEnabled && _writes == 1, "commit not gated");
            Click(save);
            if (scenario == 16) search.Text = "无匹配";
            _gate.SetResult();
            Wait(() => refresh.IsEnabled);
            if (scenario == 16)
            {
                Check(_writes == 1 && !status.Text.Contains("回读") && list.Items.Count == 0, "stale commit");
                return;
            }
            Check(_writes == 1 && status.Text.Contains("回读") &&
                (string)Nested("LiveRecordRow").GetProperty("Name")!.GetValue(list.SelectedItem)! == "回读",
                "wrong commit or returned row");
            return;
        }
        Click(save);
        Check(_writes == 0 && _reads == 1, "invalid record submitted");
    }

    private void Officers()
    {
        var choices = Field<ComboBox>("processes");
        var load = Button("读取战局");
        var status = Field<TextBlock>("status");
        if (scenario is 17 or 18)
        {
            var refresh = Button("刷新进程");
            if (scenario == 18)
            {
                Check(choices.Items.Count == 2, "missing initial sources");
                choices.SelectedIndex = 0;
                Click(refresh);
            }
            Check(choices.Items.Count == 0 && choices.SelectedIndex == -1 &&
                status.Text.Contains("合成探测失败"), "probe failure retains selection or hides error");
            Click(load);
            Check(_reads == 0, "invalid source submitted");
            Click(refresh);
            Check(choices.Items.Count == (scenario == 17 ? 2 : 0) && choices.SelectedIndex == -1 &&
                !status.Text.Contains("合成探测失败"), "retry did not reset source");
            Click(load);
            Check(_reads == 0 && status.Text.Contains("选择"), "empty source submitted after retry");
            return;
        }
        Check(choices.Items.Count == 2 && choices.SelectedIndex == -1, "unexpected source");
        if (scenario == 12)
        {
            Click(load);
            Check(_reads == 0 && status.Text.Contains("选择"), "empty source");
            return;
        }
        choices.SelectedIndex = 0;
        Click(load);
        Click(load);
        choices.SelectedIndex = 1;
        choices.SelectedIndex = 0;
        _gate.SetResult();
        Wait(() => load.IsEnabled);
        Check(_reads == 1 && !status.Text.Contains("合成错误") && Field<ListBox>("people").Items.Count == 0,
            "stale source error or duplicate load");
    }

    private void Exercise(string evidence, string id)
    {
        _page = Create();
        var title = new TextBlock { Margin = new Thickness(8), Text = id };
        DockPanel.SetDock(title, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(title);
        panel.Children.Add(_page);
        var window = new Window { Content = panel, Width = 1080, Height = 780, ShowActivated = false };
        void Capture(string suffix)
        {
            title.Text = $"{id} · 合成会话 · 读取 {_reads} · 提交 {_writes}";
            EffectCases.Capture(panel, Path.Combine(evidence, id + suffix + ".png"));
        }
        try
        {
            window.Show();
            Wait(() => _page.IsLoaded && _page.IsVisible);
            if (scenario <= 6 || scenario == 14) Relationships();
            else if (scenario is <= 11 or 15 or 16) Records();
            else Officers();
            Capture("");
            Console.WriteLine("PASS " + title.Text);
        }
        catch
        {
            try { Capture("-FAIL"); } catch (Exception e) { Console.Error.WriteLine(e.Message); }
            throw;
        }
        finally { _gate.TrySetResult(); window.Close(); }
    }
}
