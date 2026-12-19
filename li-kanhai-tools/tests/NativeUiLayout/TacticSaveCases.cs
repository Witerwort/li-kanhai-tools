using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiKanhaiTools;

namespace NativeUiLayout;

internal sealed partial class TitleCases
{
    private sealed class SaveFixture
    {
        public int Loads, Writes, Deletes, Confirms;
        public bool Discard = true, AcceptDelete, FailWrite, FailRead, FailAfter;
        public Exception? Error;
        public TaskCompletionSource? Wait;
        public string Name = "原名";
        public Task<TacticFile> Load(string path)
        {
            Loads++;
            if (FailRead || (FailAfter && Writes + Deletes > 0)) throw new IOException("模拟重读失败");
            return Task.FromResult(new TacticFile { Path = path, Bytes = [],
                Slots = [new(185, "乙", true), new(184, Name, true)],
                BaseTactics = [new(49, "模板", "", 5)], AllRecords = [] });
        }
        public TacticDraft Read(TacticFile file, int slot) => new() { SlotId = slot, BaseTacticId = slot,
            Category = 5, Name = slot == 184 ? Name : slot == 185 ? "乙" : "模板",
            Effect1Id = 5, Effect1Duration = 6, Effect1Value = slot == 49 ? 65 : 12 };
        public async Task Write(TacticFile file, TacticDraft draft, bool keep)
        {
            Writes++;
            if (FailWrite) throw new IOException("模拟写入失败");
            if (Wait != null) await Wait.Task;
            Name = draft.Name;
        }
        public Task Delete(TacticFile file, int slot)
        {
            Assert(slot == 184, "wrong delete target");
            Deletes++;
            Name = "战184";
            return Task.CompletedTask;
        }
        public TacticMakerPage Create()
        {
            var ctor = typeof(TacticMakerPage).GetConstructors(Private).Single(c => c.GetParameters().Length == 9);
            return (TacticMakerPage)ctor.Invoke([null, (Func<string, Task<TacticFile>>)Load,
                (Func<TacticFile, int, TacticDraft>)Read, (Func<TacticFile, TacticDraft, bool, Task>)Write,
                (Func<TacticFile, int, Task>)Delete, (Func<bool>)(() => Discard),
                (Func<int, string, bool>)((id, _) => { Confirms++; return id == 184 && AcceptDelete; }),
                (Action<string, Exception>)((_, error) => Error = error),
                (Func<string, int, Task<BitmapSource?>>)((_, _) => Task.FromResult<BitmapSource?>(null))]);
        }
    }

    public static void RunSave(string directory, int? selectedCase)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        try
        {
            Directory.CreateDirectory(directory);
            string[] names = ["cancel", "failed-load", "stable", "pending", "decline", "delete", "failed-write",
                "post-save", "post-delete", "template"];
            foreach (int i in CaseSelection.Numbers(names.Length, selectedCase))
            {
                var fixture = new SaveFixture();
                var test = new TitleCases(fixture.Create());
                var id = $"B-E2E-{i:00}-{names[i-1]}";
                var prefix = Path.Combine(directory, id);
                var window = new Window { Content = test._page, Width = 1120, Height = 900, ShowActivated = false };
                window.Dispatcher.UnhandledException += test.CaptureAsyncFailure;
                try
                {
                    window.Show();
                    test.RunSaveCase(i, fixture);
                    window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    test._asyncFailure?.Throw();
                    Assert(window.IsVisible && test._page.IsLoaded, "window not visible");
                    EffectCases.Capture(test._page, prefix + ".png");
                    Console.WriteLine($"PASS {id} loads={fixture.Loads} writes={fixture.Writes} deletes={fixture.Deletes} confirms={fixture.Confirms}");
                }
                catch
                {
                    try { EffectCases.Capture(test._page, prefix + "-FAIL.png"); }
                    catch (Exception ex) { Console.Error.WriteLine(ex.Message); }
                    throw;
                }
                finally
                {
                    fixture.Wait?.TrySetResult();
                    window.Dispatcher.UnhandledException -= test.CaptureAsyncFailure;
                    window.Close();
                }
            }
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private void RunSaveCase(int n, SaveFixture io)
    {
        Until(() => Preview.Source != null);
        var name = Control<TextBox>("NameBox");
        var slots = Control<ComboBox>("SlotBox");
        var save = Control<ButtonBase>("SaveButton");
        var delete = Control<ButtonBase>("DeleteSlotButton");
        var reload = Control<ButtonBase>("ReloadButton");
        int Selected() => (int)slots.SelectedItem.GetType().GetProperty("Id")!.GetValue(slots.SelectedItem)!;
        bool Flag(string prop) => (bool)Model.GetType().GetProperty(prop)!.GetValue(Model)!;
        bool Dirty() => (bool)History.GetType().GetProperty("IsDirty")!.GetValue(History)!;
        void Idle() => Until(() => _page.IsEnabled && !Flag("IsBusy"));
        var load = (Task)Call("LoadFileAsync", "memory.s14", false)!;
        Until(() => load.IsCompleted);
        Assert(load.IsCompletedSuccessfully && io.Error == null && Selected() == 184 && name.Text == "原名",
            $"initial selection {io.Error}");
        if (n is 1 or 2 or 4 or 7 or 8) name.Text = "编辑";
        var draft = Current;
        switch (n)
        {
            case 1:
            case 2:
                io.Discard = n == 2;
                io.FailRead = true;
                Click(reload);
                Idle();
                Assert(io.Loads == n && (n == 1 ? io.Error == null : io.Error is IOException) &&
                    Selected() == 184 && name.Text == "编辑" && Current.Equals(draft) && Dirty(), "T1 draft lost");
                break;
            case 3:
                slots.SelectedIndex = 0;
                Until(() => Selected() == 185 && name.Text == "乙");
                Click(reload);
                Idle();
                Assert(io.Loads == 2 && Selected() == 185 && name.Text == "乙", "T2 stable slot");
                break;
            case 4:
                io.Wait = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Click(save);
                Until(() => io.Writes == 1 || io.Error != null);
                Assert(io.Writes == 1 && io.Error == null, $"T3 submission {io.Error}");
                Assert(!_page.IsEnabled && Flag("IsBusy") && !delete.IsEnabled, "T3 not busy");
                save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, save));
                Assert(io.Writes == 1 && !_page.IsEnabled, "T3 duplicate submission");
                io.Wait.SetResult();
                Idle();
                Assert(io.Loads == 2 && name.Text == "编辑" && !Dirty() && io.Error == null, "T3 commit");
                break;
            case 5:
            case 6:
                io.AcceptDelete = n == 6;
                Click(delete);
                Idle();
                Assert(io.Confirms == 1 && io.Deletes == n - 5 && name.Text == (n == 5 ? "原名" : "战184") &&
                    io.Error == null, "T4 cancellation or deletion");
                break;
            case 7:
                io.FailWrite = true;
                Click(save);
                Idle();
                Assert(io.Error is IOException && save.IsEnabled && !Flag("RequiresReload") && Current.Equals(draft)
                    && Dirty(), "T5 precommit");
                Click(Program.Descendants<ButtonBase>(_page).Single(b => b.Content as string == "撤销"));
                Assert(name.Text == "原名" && !Dirty(), "T5 undo after failed save");
                break;
            case 8:
            case 9:
                io.AcceptDelete = io.FailAfter = true;
                Click(n == 8 ? save : delete);
                Idle();
                Assert(Control<TextBlock>("StateText").Text.Contains("已写入，重新读取失败") &&
                    io.Error is InvalidOperationException && io.Writes + io.Deletes == 1 && Flag("RequiresReload") && !save.IsEnabled && !delete.IsEnabled &&
                    !Control<ButtonBase>("SaveTextureOnlyButton").IsEnabled && reload.IsEnabled,
                    $"T5 no blind replay {io.Error}");
                break;
            case 10:
                var templates = Control<ComboBox>("BaseTacticBox");
                templates.SelectedItem = templates.Items.Cast<object>().Single(x => (int)x.GetType().GetProperty("Id")!.GetValue(x)! == 49);
                var amount = Control<Wpf.Ui.Controls.NumberBox>("Effect1ValueBox");
                amount.BringIntoView();
                Assert(amount.Value == 65 && name.Text == "原名" && Selected() == 184 && Dirty(), "T6 template");
                break;
        }
    }
}
