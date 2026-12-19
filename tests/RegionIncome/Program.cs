using System.Buffers.Binary;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using LiKanhaiTools;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string[] inputs = args.Where(arg => arg != "--interactive").ToArray();
        if (inputs.Length is < 1 or > 2) throw new ArgumentException("需要离线共享剧本，可指定夹具父目录。");
        string source = Path.GetFullPath(inputs[0]);
        string parent = inputs.Length == 2 ? Path.GetFullPath(inputs[1]) : Path.Combine(AppContext.BaseDirectory, "fixtures");
        string root = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string test = Path.Combine(root, "fixdataex.s14"); File.Copy(source, test, true);
        var original = File.ReadAllBytes(test);
        var real = RegionIncomeService.Load(source);
        Assert(real.Regions.Count == 363, "363 regions");
        Assert(real.TileRegions.Where(id => id > 0).Distinct().Count() == 363, "MapEx covers all 363 regions");
        Assert(real.Regions[129].Name == "洛阳" && real.Regions[129].Gold == 4500, "known region calibration");
        Assert(RegionIncomeService.Build(real).AsSpan().SequenceEqual(original), "no-edit byte identity");
        var doc = RegionIncomeService.Load(test);
        doc.Regions[129].Gold = 0; doc.Regions[129].Food = 65535; doc.Regions[129].Troops = 1234;
        byte[] changed = RegionIncomeService.Build(doc);
        int at = RegionIncomeService.TableOffset + 129 * RegionIncomeService.RecordSize;
        var allowed = Enumerable.Range(at + 41, 6).Concat(Enumerable.Range(0x1cf, 4)).ToHashSet();
        Assert(Enumerable.Range(0, changed.Length).All(i => changed[i] == original[i] || allowed.Contains(i)), "single-region write isolation");
        Assert(TacticDataService.VerifyChecksum(changed), "checksum regenerated");
        var existingFiles = Directory.GetFiles(root).Order().ToArray();
        RegionIncomeService.Save(doc, test, false);
        Assert(Directory.GetFiles(root).Order().SequenceEqual(existingFiles), "direct save creates no copies or temporary files");
        var reread = RegionIncomeService.Load(test);
        Assert(reread.Regions[129].Gold == 0 && reread.Regions[129].Food == 65535 && reread.Regions[129].Troops == 1234, "saved values roundtrip");
        foreach (var r in reread.Regions) { r.Gold = r.Id; r.Food = 65535 - r.Id; r.Troops = r.Id * 10; }
        RegionIncomeService.Save(reread, test, false);
        var all = RegionIncomeService.Load(test);
        Assert(all.Regions.All(r => r.Gold == r.Id && r.Food == 65535 - r.Id && r.Troops == r.Id * 10), "all363 roundtrip");
        byte[] unrelated = File.ReadAllBytes(test); int otherAt = RegionIncomeService.TableOffset + 43;
        unrelated[otherAt] ^= 1; TacticDataService.WriteChecksum(unrelated); File.WriteAllBytes(test, unrelated);
        all.Regions[129].Gold = 2200; RegionIncomeService.Save(all, test, false);
        Assert(File.ReadAllBytes(test).AsSpan(otherAt, 2).SequenceEqual(unrelated.AsSpan(otherAt, 2)), "unrelated external edits preserved");
        var conflicting = RegionIncomeService.Load(test); conflicting.Regions[129].Gold = 2300;
        byte[] external = File.ReadAllBytes(test); external[at + 41] ^= 1; TacticDataService.WriteChecksum(external); File.WriteAllBytes(test, external);
        bool conflict = false; try { RegionIncomeService.Save(conflicting, test, false); } catch (IOException) { conflict = true; }
        Assert(conflict && File.ReadAllBytes(test).AsSpan().SequenceEqual(external), "external-change rejection");
        external[at + 41] ^= 2; File.WriteAllBytes(test, external);
        bool invalid = false; try { RegionIncomeService.Load(test); } catch (InvalidDataException) { invalid = true; }
        Assert(invalid, "bad-checksum rejection");
        bool bounds = false; try { all.Regions[0].Gold = 65536; } catch (ArgumentOutOfRangeException) { bounds = true; }
        Assert(bounds, "out-of-range rejection");
        File.Copy(source, test, true);
        var app = new App(); app.InitializeComponent();
        var page = new RegionIncomePage();
        var window = new Window { Title = "栗子看海 · 府域产出预览", Width = 1450, Height = 920, Content = page, Background = new SolidColorBrush(Color.FromRgb(249, 249, 242)) };
        window.Loaded += async (_, _) =>
        {
            try
            {
                await page.LoadFileAsync(test, real.MapSource);
                Assert(page.Document?.Regions.Count == 363, "UI loaded");
                page.SelectRegion(130);
                var gold = (TextBox)page.FindName("GoldBox"); var save = (Button)page.FindName("SaveButton");
                gold.Text = "70000"; Assert(!save.IsEnabled && page.Document!.Regions[129].Gold == 4500, "invalid input blocks save");
                gold.Text = "1200"; Assert(save.IsEnabled && page.Document!.Regions[129].Gold == 1200, "live card editing");
                ((Button)page.FindName("UndoButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(page.Document!.Regions[129].Gold == 4500 && gold.Text == "4500", "UI undo");
                var search = (TextBox)page.FindName("SearchBox"); search.Text = "洛阳";
                var list = (ListBox)page.FindName("RegionList"); int batchCount = list.Items.Count;
                Assert(batchCount > 1, "city-name search includes dependent regions");
                ((TextBox)page.FindName("BatchGold")).Text = "800";
                ((Button)page.FindName("BatchButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(page.Document.Regions.Count(r => r.IsChanged) == batchCount, "batch scope matches filtered regions");
                Assert(page.Document.Regions.Where(r => r.CityName != "洛阳").All(r => !r.IsChanged), "batch excludes other cities");
                ((Button)page.FindName("UndoButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                search.Text = ""; page.SelectRegion(130);
                ((ComboBox)page.FindName("MetricBox")).SelectedIndex = 1;
                var atlas = (RegionIncomeMap)page.FindName("Atlas");
                var center = typeof(RegionIncomeMap).GetMethod("Center", BindingFlags.NonPublic | BindingFlags.Static)!;
                var project = typeof(RegionIncomeMap).GetMethod("Project", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var hit = typeof(RegionIncomeMap).GetMethod("Hit", BindingFlags.NonPublic | BindingFlags.Instance)!;
                int picked = 0;
                foreach (var r in page.Document.Regions)
                {
                    var world = center.Invoke(null, [r.Center]);
                    var point = (Point)project.Invoke(atlas, [world!])!;
                    Assert(point.X >= 0 && point.X <= atlas.ActualWidth && point.Y >= 0 && point.Y <= atlas.ActualHeight, $"府{r.Id} within full-map view");
                    if ((int)hit.Invoke(atlas, [point])! == r.Id) picked++;
                }
                Assert(picked == 363, "all363 map markers pick correct region");
                await Task.Delay(1300);
                window.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window);
                var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
                using (var output = File.Create(Path.Combine(root, "income-page.png"))) png.Save(output);
                window.Width = 850; window.UpdateLayout(); await Task.Delay(150);
                Assert(((Button)page.FindName("DirectoryToggle")).Visibility == Visibility.Visible, "compact directory control");
                Assert(((FrameworkElement)page.FindName("EditorPanel")).ActualWidth > 180 && atlas.ActualWidth >= 200, "compact map and card remain usable");
                window.Width = 1450; window.UpdateLayout();
                if (!args.Contains("--interactive"))
                {
                    window.Content = null; window.Hide();
                    var main = new MainWindow { Width = 1440, Height = 940 };
                    ((ContentControl)main.FindName("RegionIncomeSlot")).Content = page;
                    typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(main, [5]);
                    main.Show(); await Task.Delay(250); main.UpdateLayout(); atlas.Fit();
                    var mainImage = new RenderTargetBitmap((int)main.ActualWidth, (int)main.ActualHeight, 96, 96, PixelFormats.Pbgra32); mainImage.Render(main);
                    var mainPng = new PngBitmapEncoder(); mainPng.Frames.Add(BitmapFrame.Create(mainImage));
                    using (var output = File.Create(Path.Combine(root, "income-main-window.png"))) mainPng.Save(output);
                    page.SelectRegion(273, true); await Task.Delay(1100); atlas.Zoom(.6); main.UpdateLayout();
                    var mountainImage = new RenderTargetBitmap((int)main.ActualWidth, (int)main.ActualHeight, 96, 96, PixelFormats.Pbgra32); mountainImage.Render(main);
                    var mountainPng = new PngBitmapEncoder(); mountainPng.Frames.Add(BitmapFrame.Create(mountainImage));
                    using (var output = File.Create(Path.Combine(root, "income-mountain-band.png"))) mountainPng.Save(output);
                    main.Width = 850; main.Height = 650; main.UpdateLayout(); atlas.Fit();
                    Assert(((Button)page.FindName("DirectoryToggle")).Visibility == Visibility.Visible && atlas.ActualWidth >= 200, "main-window minimum size layout");
                    var compactImage = new RenderTargetBitmap((int)main.ActualWidth, (int)main.ActualHeight, 96, 96, PixelFormats.Pbgra32); compactImage.Render(main);
                    var compactPng = new PngBitmapEncoder(); compactPng.Frames.Add(BitmapFrame.Create(compactImage));
                    using (var output = File.Create(Path.Combine(root, "income-compact-window.png"))) compactPng.Save(output);
                    main.Close();
                }
                Assert(File.ReadAllBytes(source).AsSpan().SequenceEqual(original), "game source untouched");
                Console.WriteLine("PASS: WPF map, card validation, editing, undo, city search, scoped batch and screenshot");
                if (!args.Contains("--interactive")) { window.Close(); Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(root, "failure.txt"), e.ToString()); Console.WriteLine(e); Environment.ExitCode = 1; window.Close(); Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
        };
        window.Closed += (_, _) => Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
        window.Show(); Dispatcher.Run();
        VerifyDirectoryPermissions(root, source);
    }

    private static void VerifyDirectoryPermissions(string root, string source)
    {
        string restricted = Path.Combine(root, "deny-new-files"); Directory.CreateDirectory(restricted);
        string restrictedFile = Path.Combine(restricted, "fixdataex.s14"); File.Copy(source, restrictedFile, true);
        var directory = new DirectoryInfo(restricted);
        var originalAcl = directory.GetAccessControl(); var restrictedAcl = directory.GetAccessControl();
        restrictedAcl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles,
            InheritanceFlags.None, PropagationFlags.None, AccessControlType.Deny));
        try
        {
            directory.SetAccessControl(restrictedAcl);
            RegionSaveProbe.VerifyRestricted(restrictedFile, Assert);
        }
        finally { directory.SetAccessControl(originalAcl); }
    }
    private static void Assert(bool condition, string label) { if (!condition) throw new Exception("FAIL: " + label); Console.WriteLine("PASS: " + label); }
}
