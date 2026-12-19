using LiKanhaiTools;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

internal sealed partial class RegionPageCase
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly RegionIncomePage page;
    private readonly string id;
    private int loads, saves;
    private bool fail;
    public int Assertions { get; private set; }
    private RegionIncomeDocument Doc => page.Document!;
    private RegionIncomeMap Atlas => Get<RegionIncomeMap>("Atlas");
    private ListBox List => Get<ListBox>("RegionList");
    private TextBox Query => Get<TextBox>("SearchBox");
    private ComboBox Filter => Get<ComboBox>("CityFilter");
    private TextBlock Status => Get<TextBlock>("StatusLabel");
    private T Get<T>(string name) => (T)page.FindName(name);
    private T Field<T>(string name) => (T)typeof(RegionIncomeMap).GetField(name, Hidden)!.GetValue(Atlas)!;
    private RegionIncome Row(int key) => Doc.Regions.Single(row => row.Id == key);

    internal RegionPageCase(string id)
    {
        this.id = id;
        Func<string, string?, Task<RegionIncomeDocument>> read = Load;
        Func<RegionIncomeDocument, string, Task<RegionIncomeDocument>> write = Write;
        page = (RegionIncomePage)Activator.CreateInstance(typeof(RegionIncomePage), Hidden, null,
            [null, read, write], null)!;
        var task = page.LoadFileAsync("memory");
        Check(task.IsCompletedSuccessfully && page.Document != null, "synthetic load " + Status.Text);
        SizePage(1200);
    }

    private static RegionIncome Region(int key, string name, int city, int gold, int food, int troops)
    {
        var row = new RegionIncome
        {
            Id = key, Name = name, CityId = city, Center = 220 * 80 + 65 + key,
            Gold = gold, Food = food, Troops = troops, OriginalGold = gold, OriginalFood = food, OriginalTroops = troops
        };
        typeof(RegionIncome).GetProperty(nameof(RegionIncome.CityName))!.SetValue(row, city == 1 ? "洛阳" : "成都");
        return row;
    }

    private static RegionIncomeDocument Document(RegionIncome[] rows)
    {
        var tiles = new ushort[220 * 220];
        foreach (var row in rows) tiles[row.Center] = (ushort)row.Id;
        return new() { Path = "memory", Regions = rows, Terrain = new byte[tiles.Length], TileRegions = tiles };
    }

    private Task<RegionIncomeDocument> Load(string path, string? map)
    {
        loads++;
        if (path != "memory" || map != null) throw new Exception("real input");
        return Task.FromResult(Document([
            Region(1, "南城", 1, 5, 7, 9), Region(11, "北府", 1, 10000, 25, 900),
            Region(21, "南关", 2, 40000, 400, 30), Region(31, "西府", 2, 11, 13, 17)
        ]));
    }

    private Task<RegionIncomeDocument> Write(RegionIncomeDocument source, string path)
    {
        saves++;
        if (path != "memory" || !ReferenceEquals(source, Doc)) throw new Exception("wrong document");
        if (fail) throw new InvalidOperationException("synthetic failure");
        return Task.FromResult(Document(source.Regions.Reverse()
            .Select(r => Region(r.Id, r.Name, r.CityId, r.Gold, r.Food, r.Troops)).ToArray()));
    }

    private void SizePage(double width)
    {
        page.Measure(new Size(width, 820));
        page.Arrange(new Rect(0, 0, width, 820));
        page.UpdateLayout();
        page.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
    }

    private void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException($"{id} {reason}");
        Assertions++;
    }

    internal void Isolation()
    {
        Check(!page.IsLoaded && Window.GetWindow(page) == null && Application.Current.Windows.Count == 0, "window");
        Check(!page.IsBusy && loads == (id == "F06-026" ? 2 : 1) && saves == (id == "F06-028" ? 2 : 0), "calls");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }

    private void Click(string title)
    {
        if (title is not ("府目录" or "重新载入" or "保存到剧本" or "+" or "−" or "全图" or "定位此府"
            or "恢复此府" or "应用到筛选结果" or "撤销")) throw new Exception("unsafe action");
        if (title == "重新载入" && page.HasPendingChanges) throw new Exception("discard dialog");
        var button = Descendants<Button>(page).Single(b => Equals(b.Content, title));
        Check(button.IsEnabled, title);
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    internal void Initial()
    {
        Check(page.DataContext != null && page.MinHeight == 450, "page");
        Check(Get<TextBlock>("FileLabel").Text == "memory" && Status.Text.Contains("已载入4府"), "loaded");
        Check(Atlas.SelectedId == 1 && List.SelectedItem == Row(1), "initial selection");
        Check(!page.HasPendingChanges && !Get<Button>("SaveButton").IsEnabled, "clean");
        Scope(1,11,21,31);
    }

    internal void Directory()
    {
        var toggle = Get<Button>("DirectoryToggle");
        var panel = Get<FrameworkElement>("DirectoryPanel");
        Check(toggle.Visibility == Visibility.Collapsed && panel.Visibility == Visibility.Visible, "wide");
        SizePage(850);
        Check(toggle.Visibility == Visibility.Visible && panel.Visibility == Visibility.Collapsed, "compact");
        Click("府目录");
        Check(panel.Visibility == Visibility.Visible && panel.Width == 210, "opened");
        List.SelectedIndex = 1;
        Check(Atlas.SelectedId == 11 && panel.Visibility == Visibility.Collapsed, "close on selection");
        SizePage(1200);
        Check(panel.Visibility == Visibility.Visible && double.IsNaN(panel.Width), "wide again");
    }

    internal void Reload()
    {
        var previous = Doc;
        Query.Text = "21";
        List.SelectedIndex = 0;
        Check(Atlas.SelectedId == 21 && !page.HasPendingChanges, "ready");
        Click("重新载入");
        Check(!ReferenceEquals(previous, Doc) && Query.Text == "" && Filter.SelectedIndex == 0, "replacement");
        Check(Atlas.SelectedId == 1 && List.SelectedItem == Row(1), "reselected");
        Scope(1,11,21,31);
    }

    internal void Save()
    {
        var old = Doc;
        List.SelectedIndex = 1;
        Box(0).Text = "800";
        fail = true;
        Click("保存到剧本");
        Check(Status.Text.Contains("synthetic failure") && ReferenceEquals(old, Doc), "failure");
        Check(Row(11).Gold == 800 && page.HasPendingChanges && Get<Button>("UndoButton").IsEnabled, "retry");
        fail = false;
        Click("保存到剧本");
        Check(!ReferenceEquals(old, Doc) && Status.Text.Contains("已保存"), "saved");
        Check(Row(11).OriginalGold == 800 && Atlas.SelectedId == 11 && List.SelectedItem == Row(11), "readback");
        Check(!page.HasPendingChanges && !Get<Button>("UndoButton").IsEnabled, "history");
    }
}
