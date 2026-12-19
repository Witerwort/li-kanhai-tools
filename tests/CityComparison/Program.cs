using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;

internal static class Program
{
    static void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); Console.WriteLine("PASS: " + label); }
    static RegionIncome Region(int id, int city, int gold, int food, int troops) => new()
    { Id = id, CityId = city, Name = "test" + id, Center = id, OriginalGold = gold, OriginalFood = food, OriginalTroops = troops, Gold = gold, Food = food, Troops = troops };
    static RegionIncomeDocument Sample()
    {
        var rows = Enumerable.Range(1, 13).Select(i => Region(i, i <= 8 ? 2 : 33, i * 100, 7, 8)).ToArray();
        foreach (var row in rows)
            typeof(RegionIncome).GetProperty(nameof(RegionIncome.CityName))!.SetValue(row, row.CityId == 2 ? "甲" : "乙");
        return new() { Path = "memory", Regions = rows, Terrain = [], TileRegions = [] };
    }
    static bool Detached(Window view) =>
        !view.IsVisible && !view.IsLoaded && new System.Windows.Interop.WindowInteropHelper(view).Handle == IntPtr.Zero;

    [STAThread] static int Main(string[] args)
    {
        bool show = args is ["--window", "--case", "1"];
        if (!show && args.Length != 0) return 2;
        var sample = new[] { Region(1, 1, 100, 200, 300), Region(2, 1, 0, 300, 65535), Region(3, 2, 300, 0, 0), Region(4, 2, 100, 0, 5) };
        var totals = RegionCityComparison.Totals(sample.Take(2));
        Check(totals == new RegionCityTotals(2, 100, 500, 65835), "independent multi-region totals and zero values");
        Check(RegionCityComparison.Totals([]) == new RegionCityTotals(0, 0, 0, 0), "empty set totals");
        var large = Enumerable.Range(1, 363).Select(i => Region(i, 1, 65535, 65535, 65535));
        Check(RegionCityComparison.Totals(large).Gold == 23789205L, "aggregate handles every region at max value");
        var document = Sample();
        byte[] Snapshot() => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            document.Regions.Select(r => new { r.Id, r.CityId, r.OriginalGold, r.OriginalFood, r.OriginalTroops }));
        byte[] hash = SHA256.HashData(Snapshot());
        Check(RegionCityComparison.Regions(document, 2).Count == 8 && RegionCityComparison.Regions(document, 33).Count == 5, "different city region counts");
        var window = new RegionCityComparisonWindow(document, 2);
        string output = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/city-comparison-te"));
        async Task Exercise()
        {
            var a = (ComboBox)window.FindName("CityABox"); var b = (ComboBox)window.FindName("CityBBox");
            var left = (DataGrid)window.FindName("LeftGrid"); var right = (DataGrid)window.FindName("RightGrid"); var grid = (DataGrid)window.FindName("TotalsGrid");
            a.SelectedItem = a.Items.Cast<RegionCityOption>().Single(c => c.Id == 2);
            b.SelectedItem = b.Items.Cast<RegionCityOption>().Single(c => c.Id == 33);
            Check(left.Items.Count == 8 && right.Items.Count == 5, "WPF city selectors and full per-region lists");
            long before = RegionCityComparison.Totals(RegionCityComparison.Regions(document, 2)).Gold;
            var changed = document.Regions.First(r => r.CityId == 2); int old = changed.Gold; changed.Gold += 321;
            var gold = (RegionCityComparisonWindow.SummaryRow)grid.Items[1];
            Check(gold.A == (before + 321).ToString("N0"), "unsaved edit updates totals immediately");
            Check(((TextBlock)window.FindName("LeftHeading")).Text.Contains("1府已修改"), "modified region count");
            changed.Gold = old;
            ((Button)window.FindName("SwapButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(left.Items.Count == 5 && right.Items.Count == 8, "swap preserves complete lists");
            foreach (var r in document.Regions.Where(r => r.CityId == 2)) r.Gold = 0;
            Check(((RegionCityComparisonWindow.SummaryRow)grid.Items[1]).Ratio == "—", "zero denominator is displayed safely");
            var fresh = Sample(); window.UpdateDocument(fresh, 2);
            b.SelectedItem = b.Items.Cast<RegionCityOption>().Single(c => c.Id == 33);
            string current = ((RegionCityComparisonWindow.SummaryRow)grid.Items[1]).A;
            changed.Gold = old + 111;
            Check(((RegionCityComparisonWindow.SummaryRow)grid.Items[1]).A == current, "reload detaches stale document listeners");
            Check(SHA256.HashData(Snapshot()).AsSpan().SequenceEqual(hash), "comparison leaves synthetic source values unchanged");
            if (!show) return;
            await Task.Delay(250); window.UpdateLayout();
            Capture(window, Path.Combine(output, "city-comparison.png"));
            window.Width = 900; window.Height = 620; window.UpdateLayout(); await Task.Delay(250); window.UpdateLayout();
            Check(left.Columns.Sum(c => c.ActualWidth) <= left.ActualWidth + 2 && right.Columns.Sum(c => c.ActualWidth) <= right.ActualWidth + 2,
                "all per-region columns fit compact window");
            Capture(window, Path.Combine(output, "city-comparison-compact.png"));
        }
        if (!show)
        {
            try
            {
                Check(Detached(window), "detached before exercise");
                Exercise().GetAwaiter().GetResult();
                Check(Detached(window), "detached after exercise");
            }
            finally { window.Close(); }
            return 0;
        }
        if (new DirectoryInfo(output).Parent?.Name != "fixtures" ||
            new DirectoryInfo(output).Parent?.Parent?.Name != "checks")
            throw new InvalidOperationException("Use the project checks artifacts directory.");
        Directory.CreateDirectory(output);
        window.Loaded += async (_, _) =>
        {
            try { await Exercise(); }
            catch (Exception error) { Console.WriteLine(error); Environment.ExitCode = 1; }
            finally { window.Close(); Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        };
        window.Show();
        Dispatcher.Run();
        return Environment.ExitCode;
    }
    private static void Capture(Window window, string path)
    {
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
