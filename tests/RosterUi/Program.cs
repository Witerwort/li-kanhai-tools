using System.IO;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

internal static partial class Program
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [STAThread]
    private static void Main(string[] args)
    {
        bool common = args is ["--common-officers"];
        if (common)
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/common-officers-te"));
            if (!root.EndsWith(@"\outputs\dev\栗子看海工具\2.0.0\checks\fixtures\common-officers-te",
                StringComparison.OrdinalIgnoreCase)) throw new IOException("Expected fixed common fixture");
            args = [Path.Combine(root, "0010_SC/fixdataex.s14"), Path.Combine(root, "Profile/sample/Saves")];
            foreach (string folder in args.Select(p => Path.GetDirectoryName(p)!).Append(args[1]))
                for (var dir = new DirectoryInfo(folder); dir != null; dir = dir.Parent)
                    if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new IOException("Missing or linked fixture");
        }
        string shared = Path.GetFullPath(args[0]);
        string profile = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(profile);
        string file = Path.Combine(profile, "editpersonalitySC.s14");
        if (File.Exists(file)) throw new IOException("Use an empty regression-test profile directory.");

        var constructor = typeof(App).GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, [typeof(bool)], null)
            ?? throw new MissingMethodException("Missing isolated App constructor");
        var app = (App)constructor.Invoke([false]);
        int startups = 0;
        app.Startup += (_, _) => startups++;
        app.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;
        app.InitializeComponent();
        app.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Check(startups == 1 && app.MainWindow is null && app.Windows.Count == 0 && app.Resources.Contains("Ink"),
            "Test startup must load resources without opening the shell");
        Console.WriteLine("PASS isolated WPF startup without shell");
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
        var assembly = typeof(App).Assembly;
        var sourceType = System.Reflection.Assembly.Load("Kanhai.Infrastructure").GetType("LiKanhaiTools.RosterSource", throwOnError: true)!;
        if (common)
        {
            CommonOfficers(shared, profile, sourceType);
            return;
        }
        if (args.Length == 4 && args[3] == "--sources")
        {
            RunSourceCases(shared, profile, Path.GetFullPath(args[2]), sourceType);
            return;
        }
        if (args.Length == 4 && args[3] == "--policies")
        {
            RunPolicyCases(shared, profile, Path.GetFullPath(args[2]), sourceType);
            return;
        }
        if (args.Length == 3)
        {
            RunContracts();
            RunCases(shared, profile, Path.GetFullPath(args[2]), sourceType);
            return;
        }
        var source = Activator.CreateInstance(sourceType, (Func<string>)(() => shared))!;
        Call(source, "ConfigureFiles", null, profile);
        var pageType = assembly.GetType("LiKanhaiTools.RosterPage", throwOnError: true)!;
        var officers = Activator.CreateInstance(pageType, source, true)!;
        var traits = Activator.CreateInstance(pageType, source, false)!;

        try
        {
            var list = (ListBox)Field(officers, "list");
            var search = (TextBox)Field(officers, "search");
            Check(list.Items.Count >= 2, "Need scenario with at least two officers");
            var ids = list.Items.Cast<object>().Select(Id).ToArray();
            int target = ids[1];
            search.Text = " " + target.ToString("D4") + " ";
            Check(list.SelectedItem != null && Id(list.SelectedItem) == target, "D4 search");
            search.Text = "";
            Check(ids.SequenceEqual(list.Items.Cast<object>().Select(Id)), "source order");
            Call(officers, "Load", target);
            Check(Id(list.SelectedItem!) == target, "reload stable id");
            search.Text = ids[0].ToString("D4");
            Call(officers, "Load", target);
            Check(list.SelectedItem is null, "filtered-out id must clear");
            search.Text = "";
            Console.WriteLine("PASS F09 search, order, reload, filtered selection");
            var editor = Field(officers, "editor");
            var pickers = (IEnumerable<ComboBox>)Field(editor, "personalityPickers");
            var picker = pickers.First();
            picker.SelectedIndex = picker.SelectedIndex == 1 ? 2 : 1;
            int selectedId = Id(picker.SelectedItem);
            ((ComboBox)Field(traits, "source")).SelectedIndex = 1;
            WaitForTraitCommand(traits, "CreateTrait");
            var row = ((Array)Field(traits, "traitRows")).GetValue(0)!;
            var cell = row.GetType().GetProperty("Item")!;
            cell.SetValue(row, "各个", ["名称"]);
            cell.SetValue(row, 20, ["触发条件 2"]);
            cell.SetValue(row, "6000", ["条件 1 扩展"]);
            cell.SetValue(row, 5, ["效果 1"]);
            cell.SetValue(row, "2", ["数值 1"]);
            var preview = (TextBlock)Field(traits, "customTraitPreview");
            Check(preview.Text.Contains("兵力低于 6000 人") && preview.Text.Contains("攻军 +10%"), "Threshold and effect preview");
            cell.SetValue(row, 1, ["触发条件 1"]);
            cell.SetValue(row, 37, ["触发条件 2"]);
            cell.SetValue(row, "4", ["条件 1 扩展"]);
            Check(preview.Text.Contains("阵型为盾卫"), "Formation preview");

            WaitForTraitCommand(traits, "SaveTraits");
            Check(File.Exists(file), "Creation wrote a custom personality file");
            Check(ReferenceEquals(editor, Field(officers, "editor")), "Refresh kept the existing officer form");
            Check((bool)editor.GetType().GetProperty("IsDirty", Instance)!.GetValue(editor)!, "Unsaved officer changes survived");
            Check(Id(picker.SelectedItem) == selectedId, "Pending selection survived");
            var choice = picker.Items.Cast<object>().Single(item => Name(item) == "各个");
            picker.SelectedItem = choice;
            Check(Id(picker.SelectedItem) >= 256, "New custom personality is selectable in the open form");
            var fresh = Activator.CreateInstance(pageType, source, true)!;
            Check(((Array)Field(fresh, "personalityChoices")).Cast<object>().Any(item => Name(item) == "各个" && Id(item) == Id(choice)),
                "A newly opened page reads the saved name and ID");
            Console.WriteLine("PASS: save, refresh, selection, dirty form, reload, and preview");
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private static void WaitForTraitCommand(object traits, string command)
    {
        var operation = (Task)Call(traits, command)!;
        Until((System.Windows.FrameworkElement)traits, () => operation.IsCompleted);
        operation.GetAwaiter().GetResult();
    }

    private static object Field(object target, string name) => target.GetType().GetField(name, Instance)!.GetValue(target)!;
    private static object? Call(object target, string name, params object?[] args) => target.GetType().GetMethod(name, Instance)!.Invoke(target, args);
    private static int Id(object item) => (int)item.GetType().GetProperty("Id")!.GetValue(item)!;
    private static string Name(object item) => (string)item.GetType().GetProperty("Name")!.GetValue(item)!;
    private static void Check(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }
}
