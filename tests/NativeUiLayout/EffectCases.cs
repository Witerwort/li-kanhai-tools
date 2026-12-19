using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;
using NumberBox = Wpf.Ui.Controls.NumberBox;

namespace NativeUiLayout;

internal static class EffectCases
{
    public static void Run(string evidence, int? selectedCase)
    {
        Directory.CreateDirectory(evidence);
        Console.WriteLine($"Evidence {Path.GetFileName(evidence)}");
        string[] names = ["none", "default", "limit", "clear", "status", "independent", "busy-restore"];
        foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
        {
            string id = $"B-E2E-{i:00}";
            string prefix = Path.Combine(evidence, $"{id}-{names[i - 1]}");
            var page = new TacticMakerPage(null);
            var window = new Window { Content = page, Width = 1120, Height = 900, ShowActivated = false };
            try
            {
                window.Show();
                var left = new Group(page, 1);
                var right = new Group(page, 2);
                right.Range.BringIntoView();
                page.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                switch (i)
                {
                    case 1:
                        left.Select(5);
                        left.Select(0);
                        left.Expect(0, 0, false, false, false, false);
                        break;
                    case 2:
                        left.Select(1);
                        left.Select(5);
                        left.Expect(5, 6, true, true, true, true);
                        break;
                    case 3:
                        left.Select(5);
                        left.Days.Value = 63;
                        left.Select(6);
                        left.Expect(6, 63, true, true, true, true);
                        break;
                    case 4:
                        left.Select(5);
                        left.Days.Value = 11;
                        left.Select(1);
                        left.Expect(1, 0, true, true, false, true);
                        break;
                    case 5:
                        left.Select(1);
                        left.Select(2);
                        left.Expect(2, 6, false, false, true, true);
                        break;
                    case 6:
                        left.Select(5);
                        left.Amount.Value = 255;
                        left.Days.Value = 12;
                        left.Range.SelectedIndex = 2;
                        right.Select(6);
                        right.Select(19);
                        right.Expect(19, 0, false, true, false, true);
                        left.Expect(5, 12, true, true, true, true);
                        if (left.Amount.Value != 255 || left.Range.SelectedIndex != 2)
                            throw new Exception("Second group changed first group amount or range");
                        break;
                    case 7:
                        FillWhileBusy(page, left);
                        left.Expect(5, 0, true, true, true, true);
                        right.Expect(2, 0, false, false, true, true);
                        if (left.Amount.Value != 41) throw new Exception("Loaded amount changed");
                        break;
                }
                page.UpdateLayout();
                if (!window.IsVisible || !page.IsLoaded || !left.Kind.IsVisible || !right.Kind.IsVisible)
                    throw new Exception("Effects not mounted");
                Capture(page, prefix + ".png");
                Console.WriteLine($"PASS {id}: {left.Kind.Text} {left.Days.Value} / {right.Kind.Text} {right.Days.Value}");
            }
            catch
            {
                try { Capture(page, prefix + "-FAIL.png"); }
                catch (Exception error) { Console.Error.WriteLine($"Screenshot {id} failed: {error.Message}"); }
                throw;
            }
            finally { window.Close(); }
        }
    }

    internal static void Capture(FrameworkElement page, string path)
    {
        page.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)page.ActualWidth, (int)page.ActualHeight,
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(page);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Open(path, FileMode.CreateNew);
        png.Save(stream);
    }

    // Mirror LoadFileAsync and LoadSelectedTacticAsync without file or title IO.
    private static void FillWhileBusy(TacticMakerPage page, Group left)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = page.GetType();
        var busy = type.GetField("_busy", flags)!;
        var loading = type.GetField("_loadingFields", flags)!;
        var update = type.GetMethod("UpdateActionStates", flags)!;
        var draft = new TacticDraft
        {
            Effect1Id = 5, Effect1Duration = 0, Effect1Value = 41,
            Effect2Id = 2, Effect2Duration = 0
        };
        try
        {
            busy.SetValue(page, true);
            update.Invoke(page, null);
            if (page.IsEnabled || left.Kind.IsEnabled) throw new Exception("Busy page still enabled");
            loading.SetValue(page, true);
            type.GetMethod("FillEffects", flags)!.Invoke(page, [draft]);
        }
        finally
        {
            loading.SetValue(page, false);
            busy.SetValue(page, false);
            update.Invoke(page, null);
        }
        if (!page.IsEnabled) throw new Exception("Page not restored");
    }

    private sealed class Group(TacticMakerPage page, int index)
    {
        public ComboBox Kind { get; } = (ComboBox)page.FindName($"Effect{index}Box");
        public ComboBox Range { get; } = (ComboBox)page.FindName($"Effect{index}RangeBox");
        public NumberBox Amount { get; } = (NumberBox)page.FindName($"Effect{index}ValueBox");
        public NumberBox Days { get; } = (NumberBox)page.FindName($"Effect{index}DurationBox");
        private TextBlock AmountDash { get; } = (TextBlock)page.FindName($"Effect{index}ValueDash");
        private TextBlock DaysDash { get; } = (TextBlock)page.FindName($"Effect{index}DurationDash");

        public void Select(int id) =>
            Kind.SelectedItem = Kind.Items.Cast<TacticEffectOption>().Single(x => x.Id == id);

        public void Expect(int id, int days, bool amountVisible, bool amountEnabled, bool duration, bool range)
        {
            if (Kind.SelectedItem is not TacticEffectOption option || option.Id != id || Days.Value != days ||
                Days.IsEnabled != duration || Amount.IsEnabled != amountEnabled || Range.IsEnabled != range ||
                Days.Visibility != (duration ? Visibility.Visible : Visibility.Hidden) ||
                Amount.Visibility != (amountVisible ? Visibility.Visible : Visibility.Hidden) ||
                AmountDash.Visibility != (amountVisible ? Visibility.Collapsed : Visibility.Visible) ||
                DaysDash.Visibility != (duration ? Visibility.Collapsed : Visibility.Visible))
                throw new Exception($"Effect {id}: days={Days.Value}, enabled={Days.IsEnabled}, " +
                    $"amount={Amount.Visibility}/{Amount.IsEnabled}, range={Range.IsEnabled}");
        }
    }
}
