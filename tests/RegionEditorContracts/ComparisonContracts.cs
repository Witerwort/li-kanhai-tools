using LiKanhaiTools;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

internal static class ComparisonContracts
{
    private static RegionIncome Row(int id, int city, int gold)
    {
        var row = new RegionIncome { Id = id, Name = $"府{id}", CityId = city, Center = 0,
            Gold = gold, OriginalGold = gold, OriginalFood = 0, OriginalTroops = 0 };
        typeof(RegionIncome).GetProperty(nameof(RegionIncome.CityName))!.SetValue(row, city == 1 ? "甲" : "乙");
        return row;
    }

    private static RegionIncomeDocument Doc(params RegionIncome[] rows) =>
        new() { Path = "memory", Regions = rows, Terrain = [], TileRegions = [] };

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException("F06 " + reason);
    }

    public static void Run()
    {
        var doc = Doc(Row(4, 2, 20), Row(2, 1, 10), Row(1, 1, 30));
        var view = new RegionCityComparisonWindow(doc, 1);
        try { Exercise(view, doc); }
        finally { view.Close(); }
    }

    private static void Exercise(RegionCityComparisonWindow view, RegionIncomeDocument doc)
    {
        T Get<T>(string name) => (T)view.FindName(name);
        bool Detached() => !view.IsVisible && !view.IsLoaded && new WindowInteropHelper(view).Handle == IntPtr.Zero;
        Check(Detached(), "no native window");
        var a = Get<ComboBox>("CityABox");
        var b = Get<ComboBox>("CityBBox");
        var left = Get<DataGrid>("LeftGrid");
        var right = Get<DataGrid>("RightGrid");
        var totals = Get<DataGrid>("TotalsGrid");
        RegionCityComparisonWindow.SummaryRow Gold() => (RegionCityComparisonWindow.SummaryRow)totals.Items[1];
        Check(a.SelectedIndex == 0 && b.SelectedIndex == 1 && left.Items.Count == 2 &&
            ((RegionIncome)left.Items[0]).Id == 1, "initial selection and order");
        Check(Gold().A == "40" && Gold().B == "20" && Gold().Difference == "+20", "totals");
        var swap = Get<Button>("SwapButton");
        swap.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, swap));
        Check(a.SelectedIndex == 1 && b.SelectedIndex == 0 && Gold().Difference == "-20", "swap");
        b.SelectedIndex = 1;
        Check(Gold().Difference == "0" && Get<TextBlock>("ComparisonNote").Text.Contains("同一座"), "same city");
        doc.Regions[0].Gold = 0;
        Check(Gold().Ratio == "—" && Get<TextBlock>("LeftHeading").Text.Contains("1府已修改"), "zero and edit");
        view.UpdateDocument(Doc(Row(7, 1, 21)));
        var last = totals.ItemsSource;
        doc.Regions[0].Gold = 10;
        Check(ReferenceEquals(last, totals.ItemsSource) && Gold().A == "21", "old document detached");
        view.UpdateDocument(Doc());
        Check(a.SelectedIndex == -1 && b.SelectedIndex == -1 && left.Items.Count == 0 &&
            right.Items.Count == 0 && totals.Items.Count == 0, "clear empty rows");
        Check(Get<TextBlock>("LeftHeading").Text.Length == 0 && Get<TextBlock>("RightHeading").Text.Length == 0 &&
            Get<TextBlock>("ComparisonNote").Text.Length == 0 && Equals(totals.Columns[1].Header, "城市 A") &&
            Equals(totals.Columns[2].Header, "城市 B"), "clear empty captions");
        view.UpdateDocument(doc);
        Check(left.Items.Count == 2 && totals.Items.Count == 4 && Gold().B == "10" && Detached(), "repopulate");
    }
}
