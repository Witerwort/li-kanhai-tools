using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;

internal static partial class Program
{
    private static void CommonOfficers(string shared, string profile, Type sourceType)
    {
        string folder = Path.GetDirectoryName(shared)!;
        string file = Path.Combine(profile, "edithpdataexSC.s14");
        string[] others = [shared, Path.Combine(folder, "scedaex01.s14"), Path.Combine(folder, "scedaex02.s14"),
            Path.Combine(profile, "editdataexSC.s14")];
        foreach (string path in others.Append(file))
            Check(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint), "Linked roster fixture");
        var snapshots = others.Select(File.ReadAllBytes).ToArray();
        var before = File.ReadAllBytes(file);
        Check(Convert.ToHexString(SHA256.HashData(before)) == "F5A669251984443FC4A27FD21D19CBEA1F47F6E6863448CE293A73F09E2C6D81",
            "Expected original 67 overrides");
        var source = Activator.CreateInstance(sourceType, (Func<string>)(() => shared))!;
        Check((bool)Call(source, "ConfigureFiles", null, profile)!, "Profile rejected");
        var page = (FrameworkElement)Activator.CreateInstance(typeof(App).Assembly.GetType("LiKanhaiTools.RosterPage", true)!,
            source, true)!;
        var window = new Window { Content = page, Width = 1320, Height = 930, ShowActivated = false };
        try
        {
            window.Show();
            var mode = (ComboBox)Field(page, "source");
            var picker = (ComboBox)Field(page, "scenarioPicker");
            var list = (ListBox)Field(page, "list");
            Until(page, () => picker.IsEnabled && picker.Items.Count == 2);
            Check(mode.Items.Count == 3 && Equals(mode.Items[2], "通用武将"), "common source missing");
            void SwitchSource(int index)
            {
                mode.SelectedIndex = index;
                Settle(page);
                Check(mode.SelectedIndex == index && list.Items.Count > 0, $"source switch failed: {index}");
                Check(index == 0 ? picker.IsVisible && picker.IsEnabled :
                    picker.Visibility == Visibility.Collapsed && !picker.IsVisible,
                    $"unexpected scenario picker visibility in source {index}: {picker.Visibility}");
            }
            SwitchSource(0);
            SwitchSource(2);
            SwitchSource(1);
            SwitchSource(0);
            SwitchSource(2);
            FrameworkElement SelectOfficer()
            {
                Check(mode.SelectedIndex == 2 && picker.Visibility == Visibility.Collapsed, "common source or picker changed");
                list.SelectedItem = list.Items.Cast<object>().Single(row => Id(row) == 147);
                Settle(page);
                return (FrameworkElement)Field(page, "editor");
            }
            var editor = SelectOfficer();
            var input = Input(editor, "统率");
            var strength = Input(editor, "武力");
            Settle(page);
            Check(strength.Text == "101" && strength.IsVisible && strength.ViewportWidth > 0 &&
                strength.ExtentWidth <= strength.ViewportWidth + 0.5 && strength.HorizontalOffset < 0.5 &&
                !strength.GetRectFromCharacterIndex(2, true).IsEmpty,
                $"three-digit value clipped: {strength.Text}, content {strength.ExtentWidth}, visible {strength.ViewportWidth}");
            Check(input.Text == "96" && Descendants<Button>(editor).Any(b => Equals(b.Content, "还原通用设置")),
                "expected existing override and reset option");
            input.Text = "256";
            Click(editor, "保存到文件");
            Check(Dirty(editor) && ((TextBlock)Field(editor, "status")).Text.Contains("255") &&
                File.ReadAllBytes(file).AsSpan().SequenceEqual(before), "common ability range");
            input.Text = "95";
            Click(editor, "保存到文件");
            var expected = before.ToArray();
            expected[146 * 152 + 110] = 95;
            Check(File.ReadAllBytes(file).AsSpan().SequenceEqual(expected), "single field update");
            SwitchSource(0);
            picker.SelectedItem = picker.Items.Cast<object>().Single(item => Id(item) == 2);
            Settle(page);
            Check(Id(picker.SelectedItem) == 2 && picker.IsVisible, "scenario selection lost");
            SwitchSource(2);
            editor = SelectOfficer();
            Check(Input(editor, "统率").Text == "95" && Id(picker.SelectedItem) == 2,
                "reference scenario did not retain the common value");
            Check(others.Select((p, i) => File.ReadAllBytes(p).AsSpan().SequenceEqual(snapshots[i])).All(x => x),
                "common save changed another source");
            string evidence = Path.Combine(Path.GetDirectoryName(folder)!, "common-officers.png");
            if (File.Exists(evidence) && !File.GetAttributes(evidence).HasFlag(FileAttributes.ReparsePoint))
                File.Delete(evidence);
            Capture(page, evidence);
            Click(editor, "还原通用设置");
            Check(Dirty(editor) && File.ReadAllBytes(file).AsSpan().SequenceEqual(expected), "reset must be staged");
            Click(editor, "还原表单");
            editor = SelectOfficer();
            Check(!Dirty(editor) && Input(editor, "统率").Text == "95", "cancel pending reset");
            Click(editor, "还原通用设置");
            Click(editor, "保存到文件");
            var cleared = expected.AsSpan(146 * 152, 152);
            cleared.Clear();
            cleared[2] = 4;
            cleared.Slice(110, 5).Fill(50);
            Check(File.ReadAllBytes(file).AsSpan().SequenceEqual(expected), "reset one common override");
            Check(others.Select((p, i) => File.ReadAllBytes(p).AsSpan().SequenceEqual(snapshots[i])).All(x => x),
                "reset changed another source");
            Console.WriteLine("PASS TC-F09-001 common source, bounds, exact save and scenario change");
            Console.WriteLine("PASS TC-F09-003 scenario picker visible only for scenario officers");
        }
        finally
        {
            window.Close();
            if (!File.ReadAllBytes(file).AsSpan().SequenceEqual(before)) File.WriteAllBytes(file, before);
        }
    }

    private static void RunCases(string shared, string profiles, string evidence, Type sourceType)
    {
        string scenario = Path.Combine(Path.GetDirectoryName(shared)!, "scedaex01.s14");
        Check(!Directory.EnumerateFileSystemEntries(profiles).Any(), "Profiles must be empty");
        Directory.CreateDirectory(evidence);
        Check(!Directory.EnumerateFileSystemEntries(evidence).Any(), "Evidence folder must be empty");
        byte[] sharedHash = SHA256.HashData(File.ReadAllBytes(shared));
        byte[] scenarioHash = SHA256.HashData(File.ReadAllBytes(scenario));
        var pageType = typeof(App).Assembly.GetType("LiKanhaiTools.RosterPage", true)!;
        string[] scenarios = ["search", "slider", "stat", "policy", "birth", "surname", "trait-name",
            "short", "int", "mask", "refresh", "unknown"];
        for (int n = 1; n <= scenarios.Length; ++n)
        {
            string id = $"B-E2E-{n:D2}-{scenarios[n-1]}";
            string profile = Directory.CreateDirectory(Path.Combine(profiles, id)).FullName;
            var source = Activator.CreateInstance(sourceType, (Func<string>)(() => shared))!;
            Check((bool)Call(source, "ConfigureFiles", null, profile)!, "Profile rejected");
            FrameworkElement Page(bool officers) => (FrameworkElement)Activator.CreateInstance(pageType, source, officers)!;
            var page = Page(n <= 6 || n > 10);
            var window = new Window { Content = page, Width = 1320, Height = 930, ShowActivated = false };
            try
            {
                window.Show();
                Settle(page);
                if (n <= 6 || n == 12) OfficerCase(page, n);
                else if (n == 11) RefreshCase(page, Page(false), window, profile);
                else TraitCase(page, n);
                Settle(page);
                Check(window.IsVisible && page.IsLoaded && page.IsVisible, "Roster not mounted");
                Check(SHA256.HashData(File.ReadAllBytes(shared)).SequenceEqual(sharedHash) &&
                    SHA256.HashData(File.ReadAllBytes(scenario)).SequenceEqual(scenarioHash), "Fixture source changed");
                if (n != 11) Check(!Directory.EnumerateFiles(profile).Any(), "Unexpected profile write");
                Capture(page, Path.Combine(evidence, id + ".png"));
                Console.WriteLine($"PASS {id}");
            }
            catch
            {
                try { Capture(window, Path.Combine(evidence, id + "-FAIL.png")); }
                catch (Exception error) { Console.Error.WriteLine("Capture failure " + error.Message); }
                throw;
            }
            finally { window.Close(); }
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var other in Descendants<T>(child)) yield return other;
        }
    }

    private static void Settle(FrameworkElement page)
    {
        page.UpdateLayout();
        page.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        page.UpdateLayout();
    }

    private static TextBox Input(FrameworkElement form, string label)
    {
        var input = Descendants<TextBox>(form).Single(i => AutomationProperties.GetName(i) == label);
        input.BringIntoView();
        return input;
    }

    private static void Click(FrameworkElement page, string caption)
    {
        var button = Descendants<Button>(page).Single(b => Equals(b.Content, caption));
        Check(button.IsVisible && button.IsEnabled, "Inactive button " + caption);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Settle(page);
    }

    private static void Capture(FrameworkElement visual, string path)
    {
        var image = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        encoder.Save(stream);
    }

    private static bool Dirty(object editor) => (bool)editor.GetType().GetProperty("IsDirty", Instance)!.GetValue(editor)!;
    private static ComboBox Picker(object editor) => ((IEnumerable<ComboBox>)Field(editor, "personalityPickers")).First();

    private static void OfficerCase(FrameworkElement page, int n)
    {
        if (n == 1)
        {
            var list = (ListBox)Field(page, "list");
            var search = (TextBox)Field(page, "search");
            var ids = list.Items.Cast<object>().Select(Id).ToArray();
            search.Text = " " + ids[1].ToString("D4") + " ";
            Check(Id(list.SelectedItem!) == ids[1], "ID search");
            search.Text = "";
            Check(ids.SequenceEqual(list.Items.Cast<object>().Select(Id)), "source order");
            Call(page, "Load", ids[1]);
            Check(Id(list.SelectedItem!) == ids[1], "reload");
            search.Text = ids[0].ToString("D4");
            Call(page, "Load", ids[1]);
            Check(list.SelectedItem is null, "stale selection");
            return;
        }
        if (n == 6)
        {
            ((ComboBox)Field(page, "source")).SelectedIndex = 1;
            Settle(page);
            Click(page, "新建武将");
        }
        var editor = (FrameworkElement)Field(page, "editor");
        var tabs = (TabControl)Field(editor, "sections");
        if (n == 2)
        {
            var stat = Input(editor, "统率");
            var slider = Descendants<Slider>((DependencyObject)stat.Parent).Single();
            string initial = stat.Text;
            stat.Text = "255";
            Check(slider.Value == 255, "255 slider");
            slider.Value = 0;
            Check(stat.Text == "0" && Dirty(editor), "0 value");
            Click(editor, "还原表单");
            var reset = (FrameworkElement)Field(page, "editor");
            Check(!Dirty(reset) && Input(reset, "统率").Text == initial, "reset lost initial value");
            return;
        }
        if (n == 12)
        {
            var picker = Picker(editor);
            picker.SelectedIndex = picker.SelectedIndex == 1 ? 2 : 1;
            int before = Id(picker.SelectedItem);
            var empty = Array.CreateInstance(picker.SelectedItem.GetType(), 0);
            Call(editor, "RefreshPersonalityChoices", (object)empty);
            Check(Id(picker.SelectedItem) == before && Name(picker.SelectedItem) == "现有值" && Dirty(editor),
                "unknown ID silently dropped");
            picker.BringIntoView();
            return;
        }
        if (n is 5 or 6)
        {
            tabs.SelectedIndex = 1;
            Settle(page);
            if (n == 6)
            {
                Check(Input(editor, "生年").Text == "170", "new officer birth");
                tabs.SelectedIndex = 0;
                Settle(page);
            }
        }
        (string field, string invalid, string error) = n switch
        {
            3 => ("统率", "256", "统率须为 0–255"),
            4 => ("施政等级", "7", "施政等级须为 0–6"),
            5 => ("生年", "351", "生年须为 0–350"),
            _ => ("姓", "  ", "请填写姓")
        };
        var text = Input(editor, field);
        text.Text = invalid;
        Click(editor, "保存到文件");
        string actual = ((TextBlock)Field(editor, "status")).Text;
        Check(actual.Contains(error) && text.Text == invalid && Dirty(editor) && ReferenceEquals(editor, Field(page, "editor")),
            $"Draft mismatch {field}: {actual}");
    }

    private static object Item(object row, string column) => row.GetType().GetProperty("Item")!.GetValue(row, [column])!;
    private static void SetItem(object row, string column, object value) =>
        row.GetType().GetProperty("Item")!.SetValue(row, value, [column]);

    private static void Edit(DataGrid grid, object row, string name, string value, bool valid)
    {
        var column = grid.Columns.Single(c => Equals(c.Header, name));
        grid.ScrollIntoView(row, column);
        grid.CurrentCell = new DataGridCellInfo(row, column);
        Settle(grid);
        grid.Focus();
        Check(grid.BeginEdit(), $"Cannot edit {name}");
        Settle(grid);
        var text = (TextBox)column.GetCellContent(row);
        text.Text = value;
        bool committed = grid.CommitEdit(DataGridEditingUnit.Cell, true);
        Check(committed == valid, $"Unexpected cell commit {name} {value} {committed}");
        if (!valid)
        {
            Check(Validation.GetHasError(text), "Expected DataGrid validation");
            grid.CancelEdit(DataGridEditingUnit.Cell);
        }
        else Check(grid.CommitEdit(DataGridEditingUnit.Row, true), "Row did not commit");
        Settle(grid);
    }

    private static void TraitCase(FrameworkElement page, int n)
    {
        var grid = (DataGrid)Field(page, "traits");
        if (n == 7)
        {
            ((ComboBox)Field(page, "source")).SelectedIndex = 1;
            Settle(page);
            Click(page, "新建个性");
            grid.CancelEdit(DataGridEditingUnit.Cell);
            Click(page, "保存到文件");
            Check(((TextBlock)Field(page, "status")).Text.Contains("填写名称") && grid.Items.Count == 1,
                "Blank trait should not be saved");
            Check(grid.Columns.Single(c => Equals(c.Header, "条件 2 扩展（只读）")).IsReadOnly, "Read-only extension");
            return;
        }
        object row = grid.Items.Cast<object>().First(r => Id(r.GetType().GetProperty("Entry")!.GetValue(r)!) != 0);
        grid.SelectedItem = row;
        (string name, string invalid, string good) = n switch
        {
            8 => ("数值 1", "32768", "-32768"),
            9 => ("条件 1 扩展", "2147483648", "-2147483648"),
            _ => ("适用标志", "0xGG", "0xA5")
        };
        object before = Item(row, name);
        Edit(grid, row, name, invalid, false);
        Check(Equals(before, Item(row, name)), "Rejected edit changed row");
        Edit(grid, row, name, good, true);
        Check(Equals(Item(row, name), good), "Corrected value");
        if (n == 10)
        {
            for (int bit = 0; bit < 8; ++bit)
                Check((int)Item(row, $"标志 {bit + 1}") == ((0xA5 >> bit) & 1), "Mask display");
            SetItem(row, "标志 2", 1);
            Check(Equals(Item(row, name), "0xA7"), "Mask bit preservation");
        }
    }

    private static void RefreshCase(FrameworkElement page, FrameworkElement gridPage, Window window, string profile)
    {
        var editor = Field(page, "editor");
        var picker = Picker(editor);
        picker.SelectedIndex = picker.SelectedIndex == 1 ? 2 : 1;
        int number = Id(picker.SelectedItem);
        window.Content = gridPage;
        Settle(gridPage);
        ((ComboBox)Field(gridPage, "source")).SelectedIndex = 1;
        Settle(gridPage);
        Click(gridPage, "新建个性");
        var grid = (DataGrid)Field(gridPage, "traits");
        object row = grid.SelectedItem;
        grid.CancelEdit(DataGridEditingUnit.Cell);
        Edit(grid, row, "名称", "各个", true);
        SetItem(row, "触发条件 2", 20);
        SetItem(row, "条件 1 扩展", "6000");
        SetItem(row, "效果 1", 5);
        SetItem(row, "数值 1", "2");
        string preview = ((TextBlock)Field(gridPage, "customTraitPreview")).Text;
        Check(preview.Contains("兵力低于 6000 人") && preview.Contains("攻军 +10%"), "Trait preview");
        Click(gridPage, "保存到文件");
        Check(File.Exists(Path.Combine(profile, "editpersonalitySC.s14")), ((TextBlock)Field(gridPage, "status")).Text);
        window.Content = page;
        Settle(page);
        Check(ReferenceEquals(editor, Field(page, "editor")) && Dirty(editor) && Id(picker.SelectedItem) == number,
            "Officer draft reset on refresh");
        var added = picker.Items.Cast<object>().Single(c => Name(c) == "各个");
        Check(Id(added) >= 256, "Newly persisted custom ID");
    }
}
