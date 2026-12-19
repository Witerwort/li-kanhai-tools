using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NativeUiLayout;

internal static class LiveDecisionCases
{
    public static void Run(string evidence, int? selectedCase)
    {
        Directory.CreateDirectory(evidence);
        if (Directory.EnumerateFileSystemEntries(evidence).Any()) throw new IOException("Need empty evidence");
        string[] names = ["identity", "injected", "missing", "unchanged", "retry", "stale",
            "range", "formation", "dirty", "city", "locked", "officer", "battle", "placement", "category", "record-id"];
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        List<string> failed = [];
        try
        {
            foreach (int n in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-L{n:D2}-{names[n-1]}";
                try { new LivePageCases(n).Decision(evidence, id); }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"FAIL {id} {error}");
                    failed.Add(id);
                }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
        if (failed.Count > 0) throw new InvalidOperationException(string.Join(", ", failed));
    }
}

internal sealed partial class LivePageCases
{
    private bool IsRecordDecision => scenario <= 6 || scenario >= 15;

    private object Battle(int year = 200) => New("LiveBattle", 101, 0L, 0L, 0L, 0L, 0L, (ushort)year);

    private object TableRow(bool after)
    {
        var field = New("LiveRecordField", "资金", scenario == 4 ? "999" : "25", 1L, 1, 0U, 100U, false);
        var fixedField = New("LiveRecordField", "标签", "只读", 0L, 0, 0U, 0U, false);
        return New("LiveRecordRow", Enum.Parse(Nested("LiveCategory"), after && scenario == 15 ? "City" : "Global"),
            after && scenario == 16 ? 2 : 1, after ? "确认样本" : "初始样本",
            after && scenario == 1 ? 12L : 11L, (ushort)0, List("LiveRecordField", field, fixedField));
    }

    private async Task<object> ReplyDecision(Type type, bool write)
    {
        if (write)
        {
            ++_writes;
            if (scenario is 5 or 6 && _writes == 1) await _gate.Task;
            if (scenario == 5 && _writes == 1) throw new IOException("合成提交失败");
        }
        else ++_reads;
        if (IsRecordDecision) return write ? TableRow(true) : List("LiveRecordRow", TableRow(false));
        return New("LiveOfficerSnapshot", Battle(write && scenario == 13 ? 201 : 200), (ushort)1, new byte[4096]);
    }

    private FrameworkElement DecisionPage()
    {
        var type = Assembly.Load("🌰看海工具").GetType("LiKanhaiTools." +
            (IsRecordDecision ? "LiveRecordsPage" : "LiveOfficerPage"), true)!;
        var ctor = type.GetConstructors(Hidden).Single(c => c.GetParameters().Length == (IsRecordDecision ? 3 : 2));
        _reader = ctor.GetParameters().Single(p => p.ParameterType.Name.StartsWith("ILiveSession"))
            .ParameterType.GenericTypeArguments.Single();
        var fake = SyntheticLiveSession.Create(ReplyDecision);
        object[] args = IsRecordDecision
            ? [Battle(), (Func<ushort,Task>)(_ => throw new Exception("Unexpected navigation")), fake]
            : [fake, (Func<(int,string)[]>)(() => [(101, "离线")])];
        return (FrameworkElement)ctor.Invoke(args);
    }

    private void TableDecision()
    {
        var save = Field<Button>("save");
        var status = Field<TextBlock>("status");
        var list = Field<ListBox>("records");
        Wait(() => _reads == 1 && save.IsEnabled);
        object original = list.SelectedItem;
        var inputs = Field<Dictionary<string, Func<string>>>("inputs");
        var amount = Program.Descendants<TextBox>(Field<StackPanel>("fields")).Single();
        if (scenario == 2) inputs.Add("标签", () => "改写");
        if (scenario == 3) inputs.Remove("资金");
        if (scenario != 4) amount.Text = "28";
        Click(save);
        if (scenario is 5 or 6)
        {
            Check(_writes == 1 && !save.IsEnabled, "Pending save not gated");
            Click(save);
            if (scenario == 6) Field<TextBox>("search").Text = "不存在";
            _gate.SetResult();
        }
        Wait(() => Button("重新读取").IsEnabled);
        if (scenario is 1 or 15 or 16)
            Check(_writes == 1 && ReferenceEquals(original, list.SelectedItem) && status.Text.Contains("身份不符")
                && !status.Text.Contains("已写入"), "Wrong identity " + status.Text);
        else if (scenario is 2 or 3)
            Check(_writes == 0 && ReferenceEquals(original, list.SelectedItem), $"Invalid keys wrote {_writes}");
        else if (scenario == 6)
            Check(_writes == 1 && list.Items.Count == 0 && !status.Text.Contains("已写入"), "Stale publication");
        else
        {
            if (scenario == 5)
            {
                Check(_writes == 1 && amount.Text == "28" && status.Text.Contains("合成提交失败") && save.IsEnabled,
                    "Failure recovery");
                Click(save);
                Wait(() => Button("重新读取").IsEnabled);
            }
            Check(_writes == (scenario == 5 ? 2 : 1) && status.Text.Contains("确认样本"), "Table result " + status.Text);
        }
    }


    private void OfficerDecision()
    {
        var row = New("LiveOfficerRow", (ushort)1, "合成甲", scenario == 11 ? (byte)1 : (byte)7, 1, "甲城");
        var rows = List("LiveOfficerRow", row);
        var cities = List("LiveCity", New("LiveCity", 1, "甲城", 1, 1), New("LiveCity", 2, "乙城", 2, 2));
        var data = New("LiveOfficerCatalog", Battle(), rows, cities);
        data.GetType().GetProperty("Forces")!.SetValue(data, List("LiveForce", New("LiveForce", 1, "甲方")));
        _page.GetType().GetField("catalog", Hidden)!.SetValue(_page, data);
        var people = Field<ListBox>("people");
        people.ItemsSource = rows;
        people.SelectedIndex = 0;
        var apply = Field<Button>("apply");
        var status = Field<TextBlock>("status");
        var place = Field<Button>("placement");
        Wait(() => _page.IsEnabled && apply.IsEnabled);
        Check(_reads == 1, "Expected synthetic read");
        var fields = Field<IDictionary>("inputs");
        var key = fields.Keys.Cast<object>().Single(k => (string)k.GetType().GetProperty("Name")!.GetValue(k)! == "统率");
        var ability = (TextBox)fields[key]!;
        var formations = Field<Dictionary<int, CheckBox>>("formations");
        Check(formations.Count == 10, "Formation checkboxes");
        switch (scenario)
        {
            case 7:
                ability.Text = "256";
                Click(apply);
                Check(_writes == 0 && status.Text.Contains("255") && ability.Text == "256", "Out of range");
                break;
            case 8:
                formations.Remove(1);
                Click(apply);
                Check(_writes == 0, "Incomplete formations");
                break;
            case 9:
                Check(place.IsEnabled, "Placement unavailable");
                formations[1].IsChecked = !formations[1].IsChecked;
                Click(place);
                Check(_writes == 0 && status.Text.Contains("先应用"), "Dirty formation ignored");
                break;
            case 10:
                var city = Field<ComboBox>("returnCity");
                var force = Field<ComboBox>("returnForce");
                Check(force.SelectedIndex == 0 && city.SelectedIndex == 0, "Missing initial free placement");
                Check(city.Items.Count == 2, "Missing cities");
                var foreign = city.Items[1];
                force.SelectedIndex = 1;
                Check(city.Items.Count == 1, "Force filter");
                city.ItemsSource = new[] { foreign };
                city.SelectedIndex = 0;
                Click(place);
                Check(_writes == 0, "Foreign city accepted");
                break;
            case 11:
                Check(!place.IsVisible && Field<TextBlock>("placementHint").IsVisible, "Locked status");
                Click(place);
                Check(_writes == 0, "Hidden placement ran");
                break;
            case 12:
            case 13:
                ability.Text = "255";
                Click(apply);
                Wait(() => _page.IsEnabled);
                Check(_writes == 1 && (scenario == 12 ? status.Text.Contains("已写入") :
                    status.Text.Contains("身份不符") && !status.Text.Contains("已写入")), "Officer result " + status.Text);
                break;
            case 14:
                Check(place.IsEnabled, "No placement");
                Click(place);
                Wait(() => _page.IsEnabled);
                Check(_writes == 1 && status.Text.Contains("甲城") && status.Text.Contains("在野"), "Placement result " + status.Text);
                break;
        }
    }

    internal void Decision(string evidence, string id)
    {
        _page = DecisionPage();
        var title = new TextBlock { Text = id };
        DockPanel.SetDock(title, Dock.Top);
        var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
        panel.Children.Add(title);
        panel.Children.Add(_page);
        var window = new Window { Content = panel, Width = 1130, Height = 850, ShowActivated = false };
        void CaptureResult(string suffix)
        {
            title.Text = $"{id} · 合成会话 · 读取 {_reads} · 提交 {_writes}";
            EffectCases.Capture(panel, Path.Combine(evidence, id + suffix + ".png"));
        }
        try
        {
            window.Show();
            Wait(() => _page.IsLoaded && _page.IsVisible);
            if (IsRecordDecision) TableDecision();
            else OfficerDecision();
            CaptureResult("");
            Console.WriteLine("PASS " + title.Text);
        }
        catch
        {
            CaptureResult("-FAIL");
            throw;
        }
        finally { _gate.TrySetResult(); window.Close(); }
    }
}

