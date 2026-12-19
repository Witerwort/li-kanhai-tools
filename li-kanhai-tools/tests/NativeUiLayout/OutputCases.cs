using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed partial class TitleCases
{
    public static void RunOutputs(string root, int? selectedCase)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] cases = ["export", "cancel", "retry", "placeholder", "decline", "changed", "generated", "imported", "busy", "reject-scenario"];
            foreach (int i in CaseSelection.Numbers(cases.Length, selectedCase))
            {
                var id = $"B-E2E-{i:00}-{cases[i - 1]}";
                var target = Path.GetFullPath(Path.Combine(root, "inputs", id));
                if (Directory.Exists(target)) throw new IOException("Expected fresh output");
                Directory.CreateDirectory(target);
                var io = new OutputFixture(i, target);
                var test = new TitleCases(io.Create());
                var window = new Window { Content = test._page, Width = 1120, Height = 900, ShowActivated = false };
                window.Dispatcher.UnhandledException += test.CaptureAsyncFailure;
                string prefix = Path.Combine(root, id);
                try
                {
                    window.Show();
                    test.ExerciseOutput(i, io);
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    test._asyncFailure?.Throw();
                    Assert(window.IsVisible && test._page.IsLoaded && test.Preview.IsVisible, "page not mounted");
                    EffectCases.Capture(test._page, prefix + ".png");
                    Console.WriteLine($"PASS {id} export={io.Exports} write={io.Writes} read={io.Loads} confirm={io.Confirms}");
                }
                catch
                {
                    try { EffectCases.Capture(test._page, prefix + "-FAIL.png"); }
                    catch (Exception error) { Console.Error.WriteLine($"Screenshot {id} failed: {error.Message}"); }
                    throw;
                }
                finally
                {
                    io.Pending.TrySetResult("released");
                    window.Dispatcher.UnhandledException -= test.CaptureAsyncFailure;
                    window.Close();
                }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private sealed class OutputFixture(int scenario, string folder)
    {
        public readonly string Input = Path.Combine(folder, "fixture.s14");
        public readonly string Output = Path.Combine(folder, "title.png");
        public readonly TaskCompletionSource<string> Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
        public int Loads, Exports, Writes, Selects, Confirms;
        public string? Suggested, Name, Palette, Effect, Target;
        public byte[]? Image;
        public Exception? Error;
        public TacticFile FileForSlot(bool changed = false) => new()
        {
            Path = Input, Bytes = [1, 2, changed ? (byte)4 : (byte)3], BaseTactics = [], AllRecords = [],
            Slots = [new(184, scenario == 4 ? "战184" : "原名", true)]
        };

        private Task<TacticFile> Load(string path)
        {
            Assert(path == Input, "wrong input");
            Loads++;
            return Task.FromResult(FileForSlot(scenario == 6 && Loads > 1));
        }

        private Task Export(string target, string name, string palette, string? font, string effect)
        {
            Exports++;
            (Target, Name, Palette, Effect) = (target, name, palette, effect);
            if (scenario == 3 && Exports == 1) return Task.FromException(new IOException("模拟 PNG 失败"));
            Assert(target == Output, "wrong target");
            // Render through the real output adapter into the isolated path.
            var renderer = Assembly.Load("Kanhai.Infrastructure").GetType("LiKanhaiTools.TacticTitle", true)!;
            return (Task)renderer.GetMethod("ExportAsync")!.Invoke(null, [name, palette, font, effect, target])!;
        }

        private Task<string> Write(string path, int slot, string name, string palette, string? font, byte[]? image, string effect)
        {
            Writes++;
            Assert(path == Input && slot == 184, "target changed");
            (Name, Palette, Effect, Image) = (name, palette, effect, image);
            return scenario == 9 ? Pending.Task : Task.FromResult("texture-184");
        }

        private string? Select(string suggestion)
        {
            _ui.VerifyAccess();
            Selects++;
            Suggested = suggestion;
            return scenario switch { 2 => null, 10 => Input, _ => Output };
        }

        private bool Confirm(int slot, string name)
        {
            _ui.VerifyAccess();
            Confirms++;
            Assert(slot == 184 && name == "原名", "incorrect confirmation");
            return scenario != 5;
        }

        public TacticMakerPage Create()
        {
            var ctor = typeof(TacticMakerPage).GetConstructors(Private).Single(c => c.GetParameters().Length == 7);
            return (TacticMakerPage)ctor.Invoke([null,
                (Func<string, Task<TacticFile>>)Load,
                (Func<string, string, string, string?, string, Task>)Export,
                (Func<string, int, string, string, string?, byte[]?, string, Task<string>>)Write,
                (Func<string, string?>)Select, (Func<int, string, bool>)Confirm,
                (Action<string, Exception>)((_, error) => { _ui.VerifyAccess(); Error = error; })]);
        }
    }

    private void ExerciseOutput(int scenario, OutputFixture io)
    {
        MountSlot(scenario, io.FileForSlot());
        Call("UpdateActionStates");
        var export = Control<ButtonBase>("ExportPngButton");
        var texture = Control<ButtonBase>("SaveTextureOnlyButton");
        var action = scenario is <= 3 or 10 ? export : texture;
        string palette = ((TitlePalette)Control<ComboBox>("PaletteBox").SelectedItem).Name;
        string effect = (string)Control<ComboBox>("TitleEffectBox").SelectedItem;
        byte[]? image = null;
        if (scenario is 1 or 3 or 8)
        {
            var source = MakeImage(io.Input, scenario, out _);
            image = File.ReadAllBytes(source);
            Call("ImportTitle", source);
        }
        var draft = Current;
        action.BringIntoView();
        Click(action);
        if (scenario == 9)
        {
            Until(() => io.Writes == 1);
            Assert(!_page.IsEnabled && !export.IsEnabled && !texture.IsEnabled, "busy not propagated");
            texture.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, texture));
            Assert(io.Confirms == 1 && io.Writes == 1 && !_page.IsEnabled, "overlapping request");
            io.Pending.SetResult("texture-184");
        }
        Until(() => _page.IsEnabled && action.IsEnabled);
        if (scenario == 3)
        {
            Assert(io.Error is IOException && io.Exports == 1 && !File.Exists(io.Output) && Current.Equals(draft),
                "failed export changed state");
            io.Error = null;
            Click(export);
            Until(() => _page.IsEnabled && export.IsEnabled);
        }
        var status = Control<TextBlock>("StateText").Text;
        switch (scenario)
        {
            case 1:
            case 3:
                Assert(io.Error == null && io.Selects == io.Exports && io.Exports == (scenario == 3 ? 2 : 1) &&
                    io.Target == io.Output && status.Contains(io.Output), $"export failed {io.Error}");
                Assert(io.Name == $"测试{scenario}" && io.Palette == palette && io.Effect == effect &&
                    io.Suggested == $"战法-测试{scenario}-{palette}-{effect}.png", "export input");
                using (var stream = File.OpenRead(io.Output))
                {
                    var png = new PngBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                    Assert(png.Frames[0] is { PixelWidth: 1024, PixelHeight: 256 }, "PNG dimensions");
                }
                break;
            case 2:
                Assert(io.Error == null && io.Selects == 1 && io.Exports == 0 && !File.Exists(io.Output), "cancel wrote");
                break;
            case 4:
                Assert(io.Error is InvalidOperationException && io.Confirms == 0 && io.Writes == 0, "placeholder accepted");
                break;
            case 5:
                Assert(io.Error == null && io.Confirms == 1 && io.Writes == 0, "decline wrote");
                break;
            case 6:
                Assert(io.Error is InvalidOperationException && io.Confirms == 1 && io.Loads >= 2 && io.Writes == 0,
                    "changed target accepted");
                break;
            case 10:
                Assert(io.Error is InvalidOperationException && io.Selects == 1 && io.Exports == 0,
                    "scenario path accepted as PNG");
                break;
            default:
                Assert(io.Error == null && io.Writes == 1 && io.Confirms == 1 && io.Loads >= 2 &&
                    io.Name == "原名" && io.Palette == palette && io.Effect == effect && status.Contains("texture-184"),
                    $"texture command failed {io.Error}");
                Assert(image == null ? io.Image == null : io.Image?.SequenceEqual(image) == true, "image source");
                break;
        }
        Assert(Current.Equals(draft) && !File.Exists(io.Input), "draft or input changed");
        Assert(scenario is <= 3 or 10 ? io.Writes == 0 : io.Exports == 0, "unexpected operation");
    }
}
