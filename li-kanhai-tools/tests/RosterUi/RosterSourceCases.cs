using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

internal static partial class Program
{
    private static void RunSourceCases(string shared, string profiles, string evidence, Type sourceType)
    {
        Check(!Directory.EnumerateFileSystemEntries(profiles).Any(), "Empty profile required");
        Directory.CreateDirectory(evidence);
        Check(!Directory.EnumerateFileSystemEntries(evidence).Any(), "Empty evidence required");
        var pageType = typeof(LiKanhaiTools.App).Assembly.GetType("LiKanhaiTools.RosterPage", true)!;
        string[] names = ["reload", "rollback", "closed", "source", "veto", "copy", "scenario", "traits", "shared", "conflict", "recover"];
        var files = new[] {shared, Path.Combine(Path.GetDirectoryName(shared)!, "scedaex01.s14"),
            Path.Combine(Path.GetDirectoryName(shared)!, "scedaex02.s14")};
        static byte[] Hash(string file) => SHA256.HashData(File.ReadAllBytes(file));
        var hashes = files.Select(Hash).ToArray();
        List<string> failures = [];
        for (int i = 0; i < names.Length; i++)
        {
            string id = $"B-E2E-R{i+1:D2}-{names[i]}";
            string profile = Directory.CreateDirectory(Path.Combine(profiles, id)).FullName;
            var source = Activator.CreateInstance(sourceType, (Func<string>)(() => shared))!;
            Check((bool)Call(source, "ConfigureFiles", null, profile)!, "Profile rejected");
            FrameworkElement Page(bool officer) => (FrameworkElement)Activator.CreateInstance(pageType, source, officer)!;
            var page = Page(i != 7 && i < 9);
            var window = new Window { Content = page, Width = 1320, Height = 930, ShowActivated = false };
            Window? other = null;
            try
            {
                window.Show();
                Settle(page);
                Check(page.IsLoaded && page.IsVisible, "Page not mounted");
                var list = (ListBox)Field(page, "list");
                var mode = (ComboBox)Field(page, "source");
                var picker = (ComboBox)Field(page, "scenarioPicker");
                var status = (TextBlock)Field(page, "status");
                var search = (TextBox)Field(page, "search");
                var original = Field(page, "current");
                if (i != 7 && i < 9)
                {
                    Until(page, () => picker.IsEnabled);
                    Check(list.Items.Count >= 2 && picker.Items.Count >= 2, "Need two officers and scenarios");
                }
                switch (names[i])
                {
                    case "reload":
                        var ids = list.Items.Cast<object>().Select(Id).ToArray();
                        search.Text = ids[1].ToString("D4");
                        Check(Id(list.SelectedItem) == ids[1], "D4");
                        search.Text = "";
                        list.SelectedIndex = 1;
                        Click(page, "重新载入");
                        Until(page, () => !ReferenceEquals(original, Field(page, "current")));
                        Check(list.SelectedItem != null && Id(list.SelectedItem) == ids[1] &&
                            list.Items.Cast<object>().Select(Id).SequenceEqual(ids), "Reload lost selected ID or order");
                        break;
                    case "rollback":
                        File.WriteAllBytes(Path.Combine(profile, "editdataexSC.s14"), [1, 2]);
                        mode.SelectedIndex = 1;
                        Settle(page);
                        Check(mode.SelectedIndex == 0 && ReferenceEquals(original, Field(page, "current")) &&
                            list.Items.Count > 1 && status.Text.Contains("长度异常"), "Corrupt profile replaced source");
                        break;
                    case "closed":
                    case "veto":
                    case "shared":
                        var second = Page(false);
                        other = new Window { Content = second, Width = 1040, Height = 760, ShowActivated = false };
                        other.Show();
                        Settle(second);
                        var fixedDoc = Field(second, "current");
                        if (names[i] == "shared")
                        {
                            Check((bool)Call(source, "ConfigureFiles", Path.Combine(profile, "missing.s14"), null)!,
                                "Changing source rejected");
                            Settle(second);
                            Check(Field(page, "current") == null && Field(second, "current") == null &&
                                list.Items.Count == 0 && ((DataGrid)Field(second, "traits")).Items.Count == 0 &&
                                status.Text.Contains("找不到"), "A failed shared source retained stale rows");
                            break;
                        }
                        var editor = Field(page, "editor");
                        var input = Input((FrameworkElement)editor, "统率");
                        input.Text = input.Text == "91" ? "90" : "91";
                        Check(Dirty(editor), "No draft");
                        if (names[i] == "closed")
                        {
                            window.Close();
                            Settle(second);
                            Click(second, "重新载入");
                            Until(second, () => !ReferenceEquals(fixedDoc, Field(second, "current")));
                            fixedDoc = Field(second, "current");
                            Check((bool)Call(source, "CanChangeConfiguredRoot")!, "Closed page vetoed source");
                            Check((bool)Call(source, "ConfigureFiles", null, profile)!, "Closed draft still vetoes");
                            Settle(second);
                            Check(!ReferenceEquals(fixedDoc, Field(second, "current")), "Open page not refreshed");
                            Capture(second, Path.Combine(evidence, id + ".png"));
                        }
                        else
                        {
                            mode.SelectedIndex = 1;
                            Check(mode.SelectedIndex == 0 && !(bool)Call(source, "ConfigureFiles", null, profile)! &&
                                ReferenceEquals(fixedDoc, Field(second, "current")) && Dirty(editor) &&
                                ReferenceEquals(editor, Field(page, "editor")) && status.Text.Contains("保存"), "Draft veto lost");
                        }
                        break;
                    case "source":
                        mode.SelectedIndex = 1;
                        Settle(page);
                        Check(picker.Visibility == Visibility.Collapsed && ((Button)Field(page, "create")).IsEnabled &&
                            list.Items.Count == 0, "Custom source");
                        mode.SelectedIndex = 0;
                        Settle(page);
                        Check(picker.IsVisible && !((Button)Field(page, "create")).IsEnabled &&
                            list.Items.Count > 1, "Scenario source");
                        break;
                    case "copy":
                        var manual = Descendants<Button>(page).Single(b => Equals(b.Content, "手动配置"));
                        foreach (string prefix in new[]{"导入", "导出"})
                        {
                            Click(page, "手动配置");
                            var item = manual.ContextMenu!.Items.Cast<MenuItem>().Single(m =>
                                m.Header.ToString()!.StartsWith(prefix, StringComparison.Ordinal));
                            Check(item.IsEnabled && manual.ContextMenu.IsOpen, "Menu unavailable");
                            status.Text = "";
                            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
                            manual.ContextMenu.IsOpen = false;
                            Check(status.Text.Contains("自建武将") && ReferenceEquals(original, Field(page, "current")),
                                "Scenario copy must be denied");
                        }
                        break;
                    case "scenario":
                        var secondChoice = picker.Items.Cast<object>().Single(item => Id(item) == 2);
                        var sorted = picker.Items.Cast<object>().Select(Id).ToArray();
                        Check(sorted.Order().SequenceEqual(sorted), "Scenario order");
                        picker.SelectedItem = secondChoice;
                        Settle(page);
                        Check(picker.SelectedItem == secondChoice && ((TextBlock)Field(page, "path")).Text.EndsWith(
                            "scedaex02.s14", StringComparison.OrdinalIgnoreCase) && list.Items.Count > 1, "Scenario path");
                        break;
                    case "conflict":
                        var commands = Field(page, "_commands");
                        bool Blocked() => (bool)pageType.GetProperty("BlocksFixedUpdate", Instance)!.GetValue(page)!;
                        Check(!Blocked() && (bool)Call(page, "IsEditingFixedFile", shared)!, "Wrong fixed file");
                        using (var gate = new ManualResetEventSlim())
                        {
                            int bound = 0;
                            Exception? failure = null;
                            Func<int> read = () => gate.Wait(TimeSpan.FromSeconds(10)) ? 1 : -1;
                            var task = (Task)commands.GetType().GetMethod("ReloadAsync", Instance)!.MakeGenericMethod(typeof(int))
                                .Invoke(commands, [read, (Func<bool>)(() => true), (Action<int>)(v => bound = v),
                                    (Action<Exception>)(error => failure = error), shared])!;
                            try
                            {
                                mode.SelectedIndex = 1;
                                Settle(page);
                                Check(Blocked() && mode.SelectedIndex == 0 && ReferenceEquals(original, Field(page, "current"))
                                    && !task.IsCompleted && status.Text.Contains("稍候"), "040 conflict not blocked");
                            }
                            finally { gate.Set(); }
                            Until(page, () => task.IsCompleted);
                            Check(task.IsCompletedSuccessfully && failure == null && bound == 1 && !Blocked(),
                                "040 conflict did not release");
                        }
                        break;
                    case "recover":
                        string recovered = Path.Combine(profile, "fixed", "fixdataex.s14");
                        Check((bool)Call(source, "ConfigureFiles", recovered, null)! &&
                            Field(page, "current") == null && !(bool)Call(page, "IsEditingFixedFile", recovered)!, "Need missing source");
                        Directory.CreateDirectory(Path.GetDirectoryName(recovered)!);
                        File.Copy(shared, recovered);
                        var reload = Descendants<Button>(page).Single(b => Equals(b.Content, "重新载入"));
                        Check(reload.IsEnabled && reload.IsVisible, "Reload unavailable");
                        reload.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, reload));
                        bool busy = (bool)pageType.GetProperty("BlocksFixedUpdate", Instance)!.GetValue(page)!;
                        bool target = (bool)Call(page, "IsEditingFixedFile", recovered)!;
                        bool unrelated = (bool)Call(page, "IsEditingFixedFile", shared)!;
                        Until(page, () => page.IsEnabled);
                        Check(busy && target && !unrelated, $"040 recovery busy={busy} target={target} other={unrelated}");
                        Check(Field(page, "current") != null && (bool)Call(page, "IsEditingFixedFile", recovered)!
                            && !(bool)pageType.GetProperty("BlocksFixedUpdate", Instance)!.GetValue(page)!
                            && Hash(recovered).SequenceEqual(hashes[0]), "Recovered source did not release");
                        break;
                    case "traits":
                        mode.SelectedIndex = 1;
                        Click(page, "新建个性");
                        var grid = (DataGrid)Field(page, "traits");
                        var row = grid.SelectedItem;
                        grid.CancelEdit(DataGridEditingUnit.Cell);
                        Edit(grid, row, "名称", "测试", true);
                        mode.SelectedIndex = 0;
                        Click(page, "重新载入");
                        Check(mode.SelectedIndex == 1 && grid.Items.Count == 1 && Equals(Item(row, "名称"), "测试")
                            && status.Text.Contains("保存"), "Trait draft lost");
                        break;
                }
                Settle(page);
                if (names[i] != "closed") Capture(page, Path.Combine(evidence, id + ".png"));
                Check(Directory.EnumerateFiles(profile).Count() == (i == 1 ? 1 : 0), "Unexpected profile write");
                if (i == 1) Check(File.ReadAllBytes(Path.Combine(profile, "editdataexSC.s14"))
                    .SequenceEqual(new byte[] {1, 2}), "Malformed profile overwritten");
                Console.WriteLine("PASS " + id);
            }
            catch (Exception ex)
            {
                failures.Add(id);
                Console.Error.WriteLine($"FAIL {id} {ex}");
                var visible = window.IsVisible ? window : other!;
                Capture(visible, Path.Combine(evidence, id + "-FAIL.png"));
            }
            finally
            {
                other?.Close();
                if (window.IsVisible) window.Close();
                for (int j = 0; j < files.Length; j++)
                    Check(hashes[j].SequenceEqual(Hash(files[j])), "Source bytes changed");
            }
        }
        Check(failures.Count == 0, string.Join(",", failures));
    }

    private static void Until(FrameworkElement page, Func<bool> ready)
    {
        var elapsed = Stopwatch.StartNew();
        while (!ready())
        {
            Check(elapsed.Elapsed < TimeSpan.FromSeconds(20), "UI timeout");
            Settle(page);
        }
    }
}

