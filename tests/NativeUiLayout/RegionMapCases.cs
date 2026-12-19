using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed class RegionMapCases
{
    private readonly RegionIncomePage _page;
    private int _writes;
    private bool _fail;
    private TaskCompletionSource<RegionIncomeDocument>? _pending;
    private RegionIncomeDocument Model => _page.Document ?? throw new InvalidOperationException(Status);
    private T Find<T>(string name) => (T)_page.FindName(name);
    private TextBox Gold => Find<TextBox>("GoldBox");
    private TextBox Query => Find<TextBox>("SearchBox");
    private ListBox List => Find<ListBox>("RegionList");
    private string Title => Find<TextBlock>("RegionTitle").Text;
    private string Status => Find<TextBlock>("StatusLabel").Text;
    private RegionIncomeMap Atlas => Find<RegionIncomeMap>("Atlas");
    private bool Enabled(string name) => Find<Button>(name).IsEnabled;
    private static void Assert(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }

    private static RegionIncomeDocument Rows(RegionIncomeDocument? previous = null)
    {
        var regions = new List<RegionIncome>();
        var tiles = new ushort[220 * 220];
        foreach (int id in Enumerable.Range(1, 363))
        {
            int gold = previous?.Regions.Single(r => r.Id == id).Gold ?? id;
            int position = (30 + 8 * ((id - 1) / 19)) * 220 + 30 + 8 * ((id - 1) % 19);
            regions.Add(new RegionIncome
            {
                Id = id, Name = id == 1 ? "甲府" : id == 2 ? "乙府" : $"样本{(char)(0x4e00 + id)}",
                Center = position, CityId = id % 3 + 1, Gold = gold, OriginalGold = gold,
                Food = 10, OriginalFood = 10, Troops = 20, OriginalTroops = 20
            });
            tiles[position] = (ushort)id;
        }
        if (previous != null) regions.Reverse();
        return new RegionIncomeDocument
        {
            Path = "fixture.s14", Regions = regions, Terrain = new byte[220 * 220], TileRegions = tiles
        };
    }

    private RegionMapCases()
    {
        Func<string, string?, Task<RegionIncomeDocument>> load = (_, _) => Task.FromResult(Rows());
        Func<RegionIncomeDocument, string, Task<RegionIncomeDocument>> save = (doc, path) =>
        {
            Assert(ReferenceEquals(doc, Model) && path == doc.Path, "Unexpected document");
            ++_writes;
            if (_fail) throw new IOException("fixture-lock");
            return _pending?.Task ?? Task.FromResult(Rows(doc));
        };
        _page = (RegionIncomePage)Activator.CreateInstance(typeof(RegionIncomePage),
            BindingFlags.NonPublic | BindingFlags.Instance, null, [null, load, save], null)!;
    }

    private void Pump()
    {
        _page.UpdateLayout();
        _page.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        _page.UpdateLayout();
    }

    private void Click(string name)
    {
        var button = Find<Button>(name);
        Assert(button.IsEnabled && button.IsVisible, "Unavailable " + name);
        button.BringIntoView();
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        Pump();
    }

    private void Execute(int n)
    {
        var load = _page.LoadFileAsync("fixture.s14");
        Pump();
        Assert(load.IsCompletedSuccessfully && Model.Regions.Count == 363 && Gold.Text == "1" &&
            !Enabled("SaveButton") && !Enabled("UndoButton"), "Initial state " + Status);
        Find<CheckBox>("MotionBox").IsChecked = false;
        switch (n)
        {
            case 1:
                List.SelectedIndex = 1;
                Query.Text = " 2 ";
                Assert(List.Items.Count == 1 && List.SelectedItem is RegionIncome { Id: 2 } &&
                    Title == "乙府" && Atlas.SelectedId == 2, "Stable selection");
                break;
            case 2:
                Gold.Text = "65536";
                List.SelectedIndex = 1;
                Assert(List.SelectedItem is RegionIncome { Id: 1 } && Atlas.SelectedId == 1 && Title == "甲府" &&
                    Gold.Text == "65536" && !Enabled("BatchButton") && !Enabled("SaveButton") &&
                    !Enabled("CompareButton") && Model.ChangedCount == 0 && _page.HasPendingChanges,
                    "Invalid selection changed target");
                break;
            case 3:
                Gold.Text = "65535";
                Assert(Enabled("SaveButton") && Enabled("ResetAllButton") && Model.Regions[0].Gold == 65535,
                    "Valid edit");
                Click("UndoButton");
                Assert(!_page.HasPendingChanges && !Enabled("UndoButton") && !Enabled("SaveButton") &&
                    Gold.Text == "1", "Undo");
                break;
            case 4:
                Query.Text = "乙府";
                var batchPanel = (StackPanel)Find<TextBox>("BatchGold").Parent;
                ((Expander)batchPanel.Parent).IsExpanded = true;
                Pump();
                Find<TextBox>("BatchGold").Text = "217";
                Click("BatchButton");
                Assert(Model.ChangedCount == 1 && Model.Regions[1].Gold == 217 && Model.Regions[0].Gold == 1 &&
                    Title == "甲府" && Gold.Text == "1" && Enabled("UndoButton"), "Filtered batch");
                break;
            case 5:
                Gold.Text = "35";
                _fail = true;
                Click("SaveButton");
                Assert(Status.Contains("fixture-lock") && _writes == 1 && Enabled("SaveButton") &&
                    Enabled("UndoButton") && Gold.Text == "35" && _page.HasPendingChanges && !_page.IsBusy, "Save failed");
                break;
            case 6:
                List.SelectedIndex = 1;
                Gold.Text = "157";
                _fail = true;
                Click("SaveButton");
                _fail = false;
                Click("SaveButton");
                Assert(_writes == 2 && Model.Regions[0].Id == 363 && List.SelectedItem is RegionIncome { Id: 2 } &&
                    Title == "乙府" && Gold.Text == "157" && !_page.HasPendingChanges &&
                    !Enabled("UndoButton") && !Enabled("SaveButton"), "Reordered readback " + Status);
                break;
            case 7:
                Gold.Text = "789";
                _pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Click("SaveButton");
                Assert(_page.IsBusy && !Gold.IsEnabled && !List.IsEnabled && !Enabled("BatchButton") &&
                    !Enabled("SaveButton") && !Enabled("UndoButton"), "Pending locks");
                var repeat = (Task)typeof(RegionIncomePage).GetMethod("SaveAsync", BindingFlags.NonPublic |
                    BindingFlags.Instance)!.Invoke(_page, [Model.Path])!;
                Assert(repeat.IsCompletedSuccessfully && _writes == 1, "Double submission");
                _pending.SetResult(Rows(Model));
                var clock = Stopwatch.StartNew();
                while (_page.IsBusy && clock.Elapsed < TimeSpan.FromSeconds(5)) Pump();
                Assert(!_page.IsBusy && Gold.IsEnabled && !Enabled("SaveButton") && _writes == 1 &&
                    Gold.Text == "789", "Busy did not clear");
                break;
            case 8:
                Query.Text = "不存在的样本";
                Assert(List.Items.Count == 0 && !Enabled("BatchButton") && Enabled("CompareButton") &&
                    Atlas.SelectedId == 1 && Title == "甲府", "Empty filter");
                break;
        }
    }

    public static void Run(string output, int? selectedCase)
    {
        Directory.CreateDirectory(output);
        string[] cases = ["filter", "invalid", "undo", "batch", "failure", "reload", "busy", "empty"];
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            foreach (int n in CaseSelection.Numbers(cases.Length, selectedCase))
            {
                var test = new RegionMapCases();
                var window = new Window { Width = 1210, Height = 960, Content = test._page, ShowActivated = false };
                string id = $"B-E2E-{n:D2}-{cases[n - 1]}";
                string target = Path.Combine(output, id);
                try
                {
                    window.Show();
                    test.Pump();
                    test.Execute(n);
                    test.Pump();
                    Assert(test._page.IsLoaded && test._page.IsVisible && window.IsVisible, "Region page not mounted");
                    EffectCases.Capture(test._page, target + ".png");
                    Console.WriteLine($"PASS {id} {test.Title} {test.Gold.Text} writes={test._writes} {test.Status}");
                }
                catch
                {
                    try { EffectCases.Capture(test._page, target + "-FAIL.png"); }
                    catch (Exception error) { Console.Error.WriteLine($"Screenshot failure: {error.Message}"); }
                    throw;
                }
                finally { window.Close(); }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
