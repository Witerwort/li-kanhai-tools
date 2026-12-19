using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using LiKanhaiTools;
using NumberBox = Wpf.Ui.Controls.NumberBox;

namespace NativeUiLayout;

internal sealed partial class TitleCases
{
    public static void RunDraft(string directory, int? selectedCase)
    {
        var original = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            string[] names = ["pinyin", "empty", "pair", "undo", "rename", "palette", "effect",
                "binding", "stale", "busy"];
            string input = Directory.CreateDirectory(Path.Combine(directory, "inputs")).FullName;
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                string id = $"B-E2E-{i:00}-{names[i-1]}";
                string prefix = Path.Combine(directory, id);
                var io = new SaveFixture();
                var test = new TitleCases(io.Create());
                var host = new Window { Content = test._page, Width = 1120, Height = 900, ShowActivated = false };
                host.Dispatcher.UnhandledException += test.CaptureAsyncFailure;
                try
                {
                    host.Show();
                    test.DraftCase(i, io, Path.Combine(input, id));
                    host.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    test._asyncFailure?.Throw();
                    Assert(host.IsVisible && test._page.IsLoaded && test._page.IsVisible, "draft window missing");
                    Assert(io.Error == null && io.Writes == (i == 10 ? 1 : 0) && io.Deletes == 0,
                        $"unexpected submission {io.Error}");
                    EffectCases.Capture(test._page, prefix + ".png");
                    Console.WriteLine($"PASS {id} loads={io.Loads} writes={io.Writes} texture={test.Apply.IsChecked} imported={test.Source != null}");
                }
                catch
                {
                    try { EffectCases.Capture(test._page, prefix + "-FAIL.png"); }
                    catch (Exception error) { Console.Error.WriteLine("Capture failure " + error.Message); }
                    throw;
                }
                finally
                {
                    io.Wait?.TrySetResult();
                    host.Dispatcher.UnhandledException -= test.CaptureAsyncFailure;
                    host.Close();
                }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(original); }
    }

    private void DraftCase(int i, SaveFixture io, string input)
    {
        var name = Control<TextBox>("NameBox");
        var pinyin = Control<TextBox>("PinyinBox");
        var summary = Control<TextBlock>("PreviewSummary");
        var palette = Control<ComboBox>("PaletteBox");
        var effect = Control<ComboBox>("TitleEffectBox");
        TacticDraft Read() => (TacticDraft)Call("BuildDraft")!;
        TacticDraft Captured() => (TacticDraft)Current.GetType().GetProperty("Draft")!.GetValue(Current)!;
        bool Dirty() => (bool)History.GetType().GetProperty("IsDirty")!.GetValue(History)!;
        void Undo() => Click(Program.Descendants<ButtonBase>(_page).Single(b => Equals(b.Content, "撤销")));
        void Choose(string key, int id)
        {
            var box = Control<ComboBox>(key);
            box.SelectedItem = box.Items.Cast<object>().Single(x => (int)x.GetType().GetProperty("Id")!.GetValue(x)! == id);
        }

        Until(() => Preview.Source != null && Info.Text.Contains("1024"));
        if (i == 1)
        {
            pinyin.Text = "  abc  ";
            summary.BringIntoView();
            Assert(Read().Pinyin == "abc" && summary.Text.Contains("拼音：abc"), "pinyin summary not synchronized");
            return;
        }
        if (i == 2)
        {
            foreach (string field in new[] { "CategoryBox", "AbilityBox", "Effect1Box", "Effect2Box",
                "Effect1RangeBox", "Effect2RangeBox" }) Control<ComboBox>(field).SelectedIndex = -1;
            Assert(Read() is { SlotId: 0, BaseTacticId: 0, Category: 5, Ability: 2, Effect1Id: 0,
                Effect2Id: 0, Effect1Range: 0, Effect2Range: 0 } &&
                summary.Text.Contains("效果1：无") && summary.Text.Contains("效果2：无"), "empty field defaults");
            summary.BringIntoView();
            return;
        }
        var load = (Task)Call("LoadFileAsync", "memory.s14", false)!;
        Until(() => load.IsCompleted);
        Assert(load.IsCompletedSuccessfully && io.Error == null && Read().SlotId == 184 &&
            !Dirty() && Apply.IsChecked == false, $"load draft {io.Error}");
        if (i == 3)
        {
            Choose("SlotBox", 185);
            Until(() => name.Text == "乙" && Preview.Source != null);
            Choose("BaseTacticBox", 49);
            Choose("Effect2Box", 6);
            Choose("Effect1RangeBox", 2);
            Choose("Effect2RangeBox", 3);
            Control<NumberBox>("Effect1DurationBox").Value = 63;
            Control<NumberBox>("Effect2DurationBox").Value = 7;
            var amount = Control<NumberBox>("Effect2ValueBox");
            amount.Value = 255;
            amount.BringIntoView();
            Assert(Captured() is { SlotId: 185, BaseTacticId: 49, Name: "乙", Effect1Id: 5, Effect1Value: 65,
                Effect1Duration: 63, Effect1Range: 2, Effect2Id: 6, Effect2Value: 255, Effect2Duration: 7,
                Effect2Range: 3 } && summary.Text.Contains("63天") && summary.Text.Contains("效果量255"),
                "slot/template and paired effects");
            return;
        }
        if (i == 4)
        {
            pinyin.Text = "  Ab c  ";
            Assert(Dirty() && Captured().Pinyin == "Ab c" && summary.Text.Contains("拼音：Ab c"), "edit pinyin");
            Undo();
            Assert(pinyin.Text == "" && !Dirty() && summary.Text.Contains("拼音：（可空）"), "undo pinyin");
            Until(() => Preview.Source != null && Info.Text.Contains("1024"));
            return;
        }
        if (i == 10)
        {
            name.Text = "草稿";
            io.Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Click(Control<ButtonBase>("SaveButton"));
            Until(() => io.Writes == 1 || io.Error != null);
            Assert(io.Error == null && !_page.IsEnabled, "busy save");
            var previous = Current;
            pinyin.Text = "ignored";
            Assert(ReferenceEquals(previous, Current) && Captured().Pinyin == "", "busy capture replaced draft");
            io.Wait.SetResult();
            Until(() => _page.IsEnabled && io.Loads == 2);
            Assert(!Dirty() && pinyin.Text == "" && name.Text == "草稿", "loaded snapshot after busy");
            return;
        }

        string png = MakeImage(input, i, out _);
        var bytes = File.ReadAllBytes(png);
        void Imported() => Assert(Source?.SequenceEqual(bytes) == true && Draft?.SequenceEqual(bytes) == true &&
            Info.Text.Contains("导入"), "lost import");
        if (i == 9)
        {
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Set("_fontTask", hold.Task);
            var pending = (Task)Call("RefreshPreviewAsync", true)!;
            Assert(!pending.IsCompleted, "preview did not wait");
            name.Text = "新名";
            Call("ImportTitle", png);
            var image = Preview.Source;
            hold.SetException(new IOException("obsolete"));
            Until(() => pending.IsCompleted);
            Assert(pending.IsCompletedSuccessfully && ReferenceEquals(image, Preview.Source) && Captured().Name == "新名",
                "old render overwrote new image");
            Imported();
            return;
        }
        Call("ImportTitle", png);
        Apply.IsChecked = false;
        Click(Apply);
        Imported();
        var original = Current;
        if (i == 8)
        {
            Set("_loadingFields", true);
            try
            {
                name.Text = "回填";
                pinyin.Text = "bind";
                palette.SelectedIndex = 1;
                effect.SelectedIndex = 1;
            }
            finally { Set("_loadingFields", false); }
            Assert(ReferenceEquals(original, Current) && Apply.IsChecked == false && Captured().Name == "原名",
                "binding counted as edit");
            Imported();
            return;
        }
        if (i == 5)
        {
            name.Text = "改名";
            Assert(Apply.IsChecked == true && Captured().Name == "改名", "rename didn't select texture");
            Imported();
            return;
        }
        var style = i == 6 ? palette : effect;
        style.SelectedIndex = 1;
        Until(() => Preview.Source != null && Info.Text.Contains("1024"));
        Assert(Source == null && Draft == null && Apply.IsChecked == true, "style did not select generated source");
        Undo();
        Assert(style.SelectedIndex == 0 && Apply.IsChecked == false && original.Equals(Current), "undo style");
        Imported();
    }
}
