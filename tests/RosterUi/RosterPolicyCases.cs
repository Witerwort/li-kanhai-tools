using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

internal static partial class Program
{
    private static void RunPolicyCases(string shared, string profiles, string evidence, Type sourceType)
    {
        Directory.CreateDirectory(evidence);
        Check(!Directory.EnumerateFileSystemEntries(profiles).Any() &&
            !Directory.EnumerateFileSystemEntries(evidence).Any(), "Empty directories required");
        string[] names = ["custom50", "old50", "new50", "readonly", "repeat", "notify",
            "defaults", "formation", "hearts", "version", "affinity", "scenario"];
        var type = typeof(LiKanhaiTools.App).Assembly.GetType("LiKanhaiTools.RosterPage", true)!;
        var failed = new List<string>();
        for (int i = 0; i < names.Length; i++)
        {
            string id = $"B-E2E-P{i+1:D2}-{names[i]}";
            string directory = Directory.CreateDirectory(Path.Combine(profiles, id)).FullName;
            string profile = Directory.CreateDirectory(Path.Combine(directory, "profile")).FullName;
            string fixedFile = Path.Combine(directory, "fixdataex.s14");
            var data = File.ReadAllBytes(shared);
            if (i is 1 or 2)
            {
                // Use a disposable version marker, never alter the shared input file.
                var marker = data.AsSpan(0x407b1 + 256 * 0xa9, 12);
                marker.Clear();
                if (i == 2) System.Text.Encoding.Unicode.GetBytes("测试").CopyTo(marker);
                int first = 0x407b1 + 0xa9;
                data[first + 0x94] = 0;
                data[first + 0xa9 + 0x94] = 50;
                LiKanhaiTools.TacticDataService.WriteChecksum(data);
            }
            File.WriteAllBytes(fixedFile, data);
            string scenario = Path.Combine(directory, "scedaex01.s14");
            if (i >= 6) File.Copy(Path.Combine(Path.GetDirectoryName(shared)!, "scedaex01.s14"), scenario);
            static byte[] Hash(string file) => SHA256.HashData(File.ReadAllBytes(file));
            var scenarioHash = i >= 6 ? Hash(scenario) : null;
            var source = Activator.CreateInstance(sourceType, (Func<string>)(() => fixedFile))!;
            Check((bool)Call(source, "ConfigureFiles", null, profile)!, "Profile rejected");
            var page = (FrameworkElement)Activator.CreateInstance(type, source, i >= 6)!;
            var banner = new TextBlock { Text = id, Margin = new Thickness(4) };
            DockPanel.SetDock(banner, Dock.Top);
            var panel = new DockPanel { Background = System.Windows.Media.Brushes.White };
            panel.Children.Add(banner);
            panel.Children.Add(page);
            var window = new Window { Content = panel, Width = 1310, Height = 930, ShowActivated = false };
            try
            {
                window.Show();
                Settle(page);
                Check(page.IsVisible && page.IsLoaded, "Page not mounted");
                if (i < 6) TraitPolicy(page, source, profile, names[i]);
                else OfficerPolicy(page, names[i]);
                Settle(page);
                Check(data.SequenceEqual(File.ReadAllBytes(fixedFile)), "Shared file changed");
                if (scenarioHash != null) Check(Hash(scenario).SequenceEqual(scenarioHash), "Scenario changed");
                if (i != 5) Check(!Directory.EnumerateFiles(profile).Any(), "Unexpected profile write");
                Capture(panel, Path.Combine(evidence, id + ".png"));
                Console.WriteLine("PASS " + id);
            }
            catch (Exception error)
            {
                failed.Add(id);
                Console.Error.WriteLine($"FAIL {id} {error}");
                Capture(panel, Path.Combine(evidence, id + "-FAIL.png"));
            }
            finally { window.Close(); }
        }
        Check(failed.Count == 0, string.Join(", ", failed));
    }

    private static void TraitPolicy(FrameworkElement page, object source, string profile, string mode)
    {
        var grid = (DataGrid)Field(page, "traits");
        bool fixedTable = mode is "old50" or "new50";
        if (!fixedTable)
        {
            ((ComboBox)Field(page, "source")).SelectedIndex = 1;
            Settle(page);
            Click(page, "新建个性");
            grid.CancelEdit(DataGridEditingUnit.Cell);
        }
        var row = fixedTable ? grid.Items.Cast<object>().First(r =>
            Id(r.GetType().GetProperty("Entry")!.GetValue(r)!) != 0 && (int)Item(r, "触发条件 1") != 50)
            : grid.SelectedItem;
        grid.SelectedItem = row;
        Settle(page);
        if (mode.EndsWith("50", StringComparison.Ordinal))
        {
            var column = (DataGridComboBoxColumn)grid.Columns.Single(c => Equals(c.Header, "触发条件 1"));
            if (fixedTable)
            {
                var old = grid.Items.Cast<object>().First(r => (int)Item(r, "触发条件 1") == 50);
                SetItem(old, "触发条件 1", 50);
                Check((int)Item(old, "触发条件 1") == 50, "Lost historical condition");
            }
            var before = Item(row, "触发条件 1");
            bool blocked = false;
            try { SetItem(row, "触发条件 1", 50); }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { blocked = true; }
            bool supported = mode == "new50";
            Check(supported ? !blocked && (int)Item(row, "触发条件 1") == 50 :
                Equals(Item(row, "触发条件 1"), before), "Unexpected condition 50 mutation " + mode);
            Check(column.ItemsSource.Cast<object>().Any(c => Id(c) == 50 && !Name(c).Contains("原值")) == supported,
                "Condition 50 picker version");
            return;
        }
        if (mode == "readonly")
        {
            string label = "条件 2 扩展（只读）";
            var column = grid.Columns.Single(c => Equals(c.Header, label));
            grid.ScrollIntoView(row, column);
            Settle(page);
            object before = Item(row, label);
            SetItem(row, label, "812");
            Check(column.IsReadOnly && Equals(Item(row, label), before) &&
                grid.Columns.All(c => !Equals(c.Header, "类型") && !Equals(c.Header, "适用标志")), "Custom read-only");
            return;
        }
        Edit(grid, row, "名称", "合成", true);
        if (mode == "repeat")
        {
            Click(page, "新建个性");
            grid.CancelEdit(DataGridEditingUnit.Cell);
            Check(grid.Items.Count == 1 && ReferenceEquals(row, grid.SelectedItem) &&
                Equals(Item(row, "名称"), "合成"), "New slot duplicated");
            ((ComboBox)Field(page, "source")).SelectedIndex = 0;
            Check(((ComboBox)Field(page, "source")).SelectedIndex == 1, "Unsubmitted draft lost");
            Click(page, "还原改动");
            Check(grid.Items.Count == 0, "Failed to clear new slot");
            return;
        }
        int notified = 0;
        var saved = source.GetType().GetEvent("PersonalitiesSaved", Instance)!;
        Action callback = () => notified++;
        saved.AddEventHandler(source, callback);
        try
        {
            Click(page, "保存到文件");
            string file = Path.Combine(profile, "editpersonalitySC.s14");
            Check(notified == 1 && File.Exists(file) && grid.Items.Count == 1 &&
                Equals(Item(grid.Items[0], "名称"), "合成"), "Write or refresh failed " + ((TextBlock)Field(page, "status")).Text);
            var original = File.ReadAllBytes(file);
            Click(page, "保存到文件");
            Check(notified == 1 && File.ReadAllBytes(file).SequenceEqual(original), "Unchanged draft replayed");
        }
        finally { saved.RemoveEventHandler(source, callback); }
    }

    private static void OfficerPolicy(FrameworkElement page, string mode)
    {
        var source = (ComboBox)Field(page, "source");
        if (mode != "scenario")
        {
            source.SelectedIndex = 1;
            Settle(page);
            Click(page, "新建武将");
        }
        var editor = (FrameworkElement)Field(page, "editor");
        var tabs = (TabControl)Field(editor, "sections");
        tabs.SelectedIndex = mode switch
        {
            "formation" => 0,
            "version" or "scenario" => 2,
            _ => 1
        };
        Settle(editor);
        switch (mode)
        {
            case "defaults":
                Check(Input(editor, "生年").Text == "170" && Input(editor, "卒年").Text == "239" &&
                    !Descendants<TextBox>(editor).Any(c => AutomationProperties.GetName(c) == "登场年"), "Year defaults");
                break;
            case "formation":
                var boxes = Descendants<CheckBox>(editor).Where(b => b.Content is string).ToArray();
                Check(boxes.Length == 10 && boxes[0].IsChecked == true, "Formation defaults");
                boxes[1].BringIntoView();
                boxes[1].IsChecked = true;
                Check(Dirty(editor) && Descendants<TextBlock>(editor).Any(t => t.Text == "已选 2 / 10"), "Formation count");
                break;
            case "hearts":
                var enable = Descendants<CheckBox>(editor).Single(b => Equals(b.Content, "保存固定内心"));
                var material = Descendants<ComboBox>(editor).Single(b => AutomationProperties.GetName(b) == "物资偏好");
                Check(!material.IsEnabled && enable.IsChecked == false, "Heart initial");
                enable.IsChecked = true;
                Check(material.IsEnabled && material.SelectedIndex == 0, "Heart enable");
                material.SelectedIndex = 2;
                Check(Dirty(editor) && Equals(material.SelectedItem, "士兵"), "Heart material");
                break;
            case "version":
                var version = Input(editor, "记录格式版本");
                Check(version.IsReadOnly && version.Text == "4" && Input(editor, "列传").MaxLength == 500,
                    "New officer version");
                break;
            case "affinity":
                tabs.SelectedIndex = 0;
                Settle(page);
                Input(editor, "姓").Text = "甲";
                tabs.SelectedIndex = 1;
                Settle(page);
                var affinity = Input(editor, "相性");
                affinity.Text = "150";
                Click(editor, "保存到文件");
                string error = ((TextBlock)Field(editor, "status")).Text;
                Check(error.Contains("149") && affinity.Text == "150" && Dirty(editor), "Affinity validation " + error);
                source.SelectedIndex = 0;
                Check(source.SelectedIndex == 1 && ReferenceEquals(editor, Field(page, "editor")), "Draft source switch");
                break;
            case "scenario":
                var state = Input(editor, "身份码");
                state.Text = "10";
                Click(editor, "保存到文件");
                Check(Dirty(editor) && state.Text == "10" &&
                    ((TextBlock)Field(editor, "status")).Text.Contains("身份码须为 0–9"), "Scenario range");
                break;
        }
    }
}

