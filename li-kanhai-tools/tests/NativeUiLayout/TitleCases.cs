using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed partial class TitleCases
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private ExceptionDispatchInfo? _asyncFailure;
    private readonly TacticMakerPage _page;
    private TitleCases() : this(new TacticMakerPage(null)) { }
    private TitleCases(TacticMakerPage page) => _page = page;
    private readonly Type _type = typeof(TacticMakerPage);
    private T Control<T>(string name) => (T)_page.FindName(name);
    private object? Call(string name, params object[] args) => _type.GetMethod(name, Private)!.Invoke(_page, args);
    private void Set(string name, object value) => _type.GetField(name, Private)!.SetValue(_page, value);
    private TextBlock Info => Control<TextBlock>("PreviewInfo");
    private Image Preview => Control<Image>("PreviewImage");
    private CheckBox Apply => Control<CheckBox>("ApplyTextureCheck");
    private object Model => _page.DataContext;
    private object History => Model.GetType().GetProperty("History")!.GetValue(Model)!;
    private object Current => History.GetType().GetProperty("Current")!.GetValue(History)!;
    private byte[]? Source => (byte[]?)Model.GetType().GetProperty("ImportedTitle")!.GetValue(Model);
    private byte[]? Draft => (byte[]?)Current.GetType().GetProperty("Image")!.GetValue(Current);

    public static void Run(string directory, int? selectedCase)
    {
        // Main is STA but, unlike Application.Run, has no ambient WPF synchronization context.
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try { RunWindows(directory, selectedCase); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private static void RunWindows(string directory, int? selectedCase)
    {
        Directory.CreateDirectory(directory);
        string[] names = ["import", "invalid", "rename", "palette", "effect", "undo", "late", "pending", "late-error", "undo-palette"];
        foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
        {
            var test = new TitleCases();
            string id = $"B-E2E-{i:00}-{names[i - 1]}";
            string prefix = Path.Combine(directory, id);
            var window = new Window { Content = test._page, Width = 1120, Height = 900, ShowActivated = false };
            window.Dispatcher.UnhandledException += test.CaptureAsyncFailure;
            try
            {
                window.Show();
                string inputs = Directory.CreateDirectory(Path.Combine(directory, "inputs")).FullName;
                test.Execute(i, Path.Combine(inputs, id));
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                test._asyncFailure?.Throw();
                Assert(window.IsVisible && test._page.IsLoaded && test.Preview.IsVisible, "window not mounted");
                EffectCases.Capture(test._page, prefix + ".png");
                Console.WriteLine($"PASS {id} {test.Info.Text}");
            }
            catch
            {
                try { EffectCases.Capture(test._page, prefix + "-FAIL.png"); }
                catch (Exception error) { Console.Error.WriteLine($"Screenshot {id} failed: {error.Message}"); }
                throw;
            }
            finally
            {
                window.Dispatcher.UnhandledException -= test.CaptureAsyncFailure;
                window.Close();
            }
        }
    }

    // Defer only until the next dispatcher tick so that the failing window can be captured.
    private void CaptureAsyncFailure(object sender, DispatcherUnhandledExceptionEventArgs args)
    {
        _asyncFailure ??= ExceptionDispatchInfo.Capture(args.Exception);
        args.Handled = true;
    }

    private void MountSlot(int number, TacticFile? file = null)
    {
        Until(() => Preview.Source != null && Info.Text.Contains("1024"));
        // Mount an in-memory slot without loading any shared scenario, title resource or game data.
        Set("_loadingFields", true);
        try
        {
            var choice = _type.GetNestedType("Choice", BindingFlags.NonPublic)!;
            var slot = Activator.CreateInstance(choice, 184, "184 · 测试")!;
            var slots = Control<ComboBox>("SlotBox");
            slots.Items.Add(slot);
            slots.SelectedItem = slot;
            Set("_file", file ?? new TacticFile { Path = "", Bytes = [], Slots = [], BaseTactics = [], AllRecords = [] });
            Control<TextBox>("NameBox").Text = $"测试{number}";
            Apply.IsChecked = false;
        }
        finally { Set("_loadingFields", false); }
        Model.GetType().GetMethod("Begin")!.Invoke(Model, [Call("Snapshot")]);
    }

    private static string MakeImage(string prefix, int number, out uint color)
    {
        color = (uint)(0xff1260ac + number * 0x110000);
        var bitmap = new WriteableBitmap(32, 8, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, 32, 8), Enumerable.Repeat(color, 256).ToArray(), 128, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string path = prefix + "-input.png";
        using (var file = File.Open(path, FileMode.CreateNew)) encoder.Save(file);
        return path;
    }

    private void Execute(int number, string prefix)
    {
        MountSlot(number);
        string path = MakeImage(prefix, number, out uint color);
        byte[] bytes = File.ReadAllBytes(path);

        void Imported()
        {
            Assert(Source?.SequenceEqual(bytes) == true && Draft?.SequenceEqual(bytes) == true, "draft and source");
            Assert(Apply.IsChecked == true && Info.Text.Contains("导入"), "import label and texture");
            Assert(Preview.Source is BitmapSource { PixelWidth: 1024, PixelHeight: 256 }, "target dimensions");
            var pixels = new uint[1];
            var converted = new FormatConvertedBitmap((BitmapSource)Preview.Source, PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(new Int32Rect(512, 128, 1, 1), pixels, 4, 0);
            Assert(pixels[0] == color, "imported image center");
        }

        void Invalid()
        {
            string bad = prefix + "-corrupt.png";
            File.WriteAllBytes(bad, [1, 2, 3, 4]);
            var previous = Current;
            var displayed = Preview.Source;
            try { Call("ImportTitle", bad); throw new Exception("Corrupt image accepted"); }
            catch (TargetInvocationException error) when (error.InnerException is InvalidDataException) { }
            Assert(ReferenceEquals(Current, previous) && ReferenceEquals(Preview.Source, displayed),
                "invalid import changed history or display");
        }

        void Generated()
        {
            Until(() => Info.Text.Contains("1024") && Preview.Source != null);
            Assert(Source is null && Draft is null && Apply.IsChecked == true, "generated source and history");
        }

        if (number is not (7 or 9)) Call("ImportTitle", path);
        switch (number)
        {
            case 1:
                Imported();
                break;
            case 2:
                Invalid();
                Imported();
                break;
            case 3:
                Control<TextBox>("NameBox").Text = "改名";
                var elapsed = Stopwatch.StartNew();
                Until(() => elapsed.ElapsedMilliseconds >= 650);
                Imported();
                break;
            case 4:
                Control<ComboBox>("PaletteBox").SelectedIndex = 1;
                Generated();
                Assert(Info.Text.Contains(TacticCatalog.Palettes[1].Name), "new palette");
                break;
            case 5:
                var effect = Control<ComboBox>("TitleEffectBox");
                effect.SelectedIndex = 1;
                Generated();
                Assert(Info.Text.Contains((string)effect.SelectedItem), "new effect");
                break;
            case 6:
                Call("CaptureEdits");
                Call("CaptureEdits");
                Click(Control<ButtonBase>("RefreshPreviewButton"));
                Generated();
                var undo = Program.Descendants<ButtonBase>(_page).Single(x => x.Content as string == "撤销");
                Click(undo);
                Imported();
                break;
            case 7:
            case 9:
                var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Set("_fontTask", pending.Task);
                var late = (Task)Call("RefreshPreviewAsync", true)!;
                Assert(!late.IsCompleted, "expected blocked font preparation");
                Call("ImportTitle", path);
                if (number == 9) pending.SetException(new IOException("late font failure"));
                else pending.SetResult();
                Until(() => late.IsCompleted);
                Assert(late.IsCompletedSuccessfully, "stale preview faulted");
                Imported();
                break;
            case 10:
                Color[] Swatch() => ((LinearGradientBrush)Control<Border>("PaletteSwatch").Background)
                    .GradientStops.Select(stop => stop.Color).ToArray();
                var before = Swatch();
                var palette = Control<ComboBox>("PaletteBox");
                palette.SelectedIndex = 1;
                Generated();
                Assert(!before.SequenceEqual(Swatch()), "swatch unchanged after selecting a new palette");
                Click(Program.Descendants<ButtonBase>(_page).Single(x => x.Content as string == "撤销"));
                Imported();
                Assert(palette.SelectedIndex == 0 && before.SequenceEqual(Swatch()), "palette swatch not restored");
                break;
            case 8:
                Control<ComboBox>("PaletteBox").SelectedIndex = 2;
                Invalid();
                Generated();
                Assert(Info.Text.Contains(TacticCatalog.Palettes[2].Name), "lost pending generation");
                break;
        }
    }

    private static void Click(ButtonBase button)
    {
        button.Dispatcher.Invoke(() => { }, DispatcherPriority.DataBind);
        Assert(button.IsEnabled && button.IsVisible, "button unavailable");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
    }

    private static void Assert(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private void Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException("Preview did not settle");
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            _asyncFailure?.Throw();
        }
    }
}
