using LiKanhaiTools;

internal static class TitleContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        var store = new NoFileStore();
        var vm = new TacticViewModel(store);
        var draft = new TacticDraft { SlotId = 101, Name = "内存" };
        var empty = vm.Snapshot(draft, false, false, 0, 0);
        vm.Begin(empty);
        var imported = vm.EditTitle(empty, [10, 20]);
        check(imported.Title && vm.History.Current == imported && vm.HasImportedTitle, "F05 import atomic");
        var refreshed = vm.EditTitle(imported, null);
        check(refreshed.Title && refreshed.Image is null && !vm.HasImportedTitle, "F05 refresh atomic");
        check(vm.Undo() == imported && vm.HasImportedTitle, "F05 restore image after refresh");
        var stale = vm.Snapshot(new TacticDraft { SlotId = 102 }, false, false, 0, 0);
        try { vm.EditTitle(stale, null); throw new Exception("stale edit accepted"); }
        catch (InvalidOperationException) { check(vm.History.Current == imported && vm.HasImportedTitle, "F05 stale edit"); }
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var save = vm.History.SaveAsync(async value => { await blocked.Task; return value; });
        try { vm.EditTitle(imported, null); throw new Exception("busy edit accepted"); }
        catch (InvalidOperationException) { check(vm.History.Current == imported && vm.HasImportedTitle, "F05 busy edit"); }
        try
        {
            foreach (Action attempt in new Action[] { () => vm.Begin(stale), () => vm.ImportTitle([99]), vm.UseGeneratedTitle })
            {
                try { attempt(); throw new Exception("busy mutation accepted"); }
                catch (InvalidOperationException)
                {
                    check(vm.Slot == 101 && vm.History.Current == imported &&
                        vm.ImportedTitle!.SequenceEqual(new byte[] { 10, 20 }), "F05 busy state preserved");
                }
            }
        }
        finally { blocked.SetResult(); await save; }
        vm.Begin(empty);
        // One imported image, failed submission and exactly one undo back to the untouched baseline.
        var beforeFailure = vm.EditTitle(empty, [12, 34]);
        var file = new TacticFile { Path = "", Bytes = [], Slots = [], BaseTactics = [], AllRecords = [] };
        var failedSave = vm.SaveAsync(file, beforeFailure, "test", "none", null);
        check(vm.History.IsBusy, "F05 save pending");
        try { vm.EditTitle(beforeFailure, null); throw new Exception("F05 pending edit accepted"); }
        catch (InvalidOperationException) { check(vm.History.Current == beforeFailure, "F05 pending draft"); }
        store.Complete.SetException(new IOException("simulated failure"));
        try { await failedSave; throw new Exception("F05 failure lost"); }
        catch (IOException error) when (error.Message == "simulated failure")
        {
            check(!vm.History.IsBusy && vm.History.IsDirty && vm.History.CanUndo &&
                vm.History.Current == beforeFailure && vm.ImportedTitle!.SequenceEqual(new byte[] { 12, 34 }),
                "F05 failed save preserves source and history");
        }
        check(vm.Undo() == empty && !vm.History.CanUndo && !vm.History.IsDirty &&
            !vm.HasImportedTitle && vm.Undo() is null, "F05 failed save keeps exactly one undo");
        byte[] data = [1, 2, 3];
        vm.ImportTitle(data);
        var image = vm.Snapshot(draft, false, true, 0, 0);
        vm.Capture(image);
        data[0] = 9;
        vm.ImportedTitle![1] = 9;
        image.Image![2] = 9;
        check(vm.ImportedTitle!.SequenceEqual(new byte[] { 1, 2, 3 }), "F05 isolated input and output");
        check(image.Image!.SequenceEqual(new byte[] { 1, 2, 3 }), "F05 immutable snapshot");
        check(!vm.SchedulePreview(), "F05 rename does not queue when imported");
        bool invoked = false;
        var hidden = await vm.GenerateAsync(() => { invoked = true; return Task.CompletedTask; },
            () => { invoked = true; return Task.FromResult("unexpected"); });
        check(!invoked && hidden is null, "F05 imported image prevents generation");
        vm.ImportTitle([1, 2, 3]);
        vm.Capture(vm.Snapshot(draft, false, true, 0, 0));
        vm.Capture(vm.Snapshot(draft, false, true, 0, 0));
        check(vm.Undo() == empty && !vm.History.CanUndo && !vm.HasImportedTitle, "F05 no duplicate undo");
        check(vm.Undo() is null, "F05 no history");
        vm.Begin(image);
        vm.UseGeneratedTitle();
        vm.Capture(empty);
        check(vm.Undo() == image && vm.ImportedTitle!.SequenceEqual(image.Image!), "F05 undo restores source");

        foreach (string action in new[] { "slot", "import", "undo", "newer" })
        foreach (bool fail in new[] { true, false })
        {
            vm.Begin(image);
            vm.UseGeneratedTitle();
            vm.Capture(empty);
            var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var old = vm.GenerateAsync(() => Task.CompletedTask, () => pending.Task);
            switch (action)
            {
                case "slot":
                    vm.Begin(vm.Snapshot(new TacticDraft { SlotId = 102 }, false, false, 0, 0));
                    break;
                case "import":
                    vm.ImportTitle([4]);
                    break;
                case "undo":
                    vm.Undo();
                    break;
                case "newer":
                    check(await vm.GenerateAsync(() => Task.CompletedTask, () => Task.FromResult("new")) == "new",
                        "F05 latest result");
                    break;
            }
            if (fail) pending.SetException(new IOException("old"));
            else pending.SetResult("old");
            check(await old is null, $"F05 obsolete render {action}, fail={fail}");
        }

        foreach (bool fail in new[] { true, false })
        {
            vm.Begin(empty);
            var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var preparing = vm.GenerateAsync(() => wait.Task, () => ThrowIfCalled());
            vm.ImportTitle([5]);
            if (fail) wait.SetException(new IOException("obsolete font"));
            else wait.SetResult();
            check(await preparing is null && !invoked, $"F05 obsolete preparation, fail={fail}");
        }
        vm.Begin(empty);
        try
        {
            await vm.GenerateAsync(() => Task.CompletedTask, () => Task.FromException<string>(new IOException("latest")));
            throw new Exception("F05 current error lost");
        }
        catch (IOException ex) { check(ex.Message == "latest", "F05 current failure propagated"); }

        var rendered = vm.GenerateAsync(() => Task.CompletedTask, () => Task.FromResult("ready"), out long version);
        check(await rendered == "ready" && vm.IsPreviewCurrent(version), "F05 ready for publishing");
        vm.ImportTitle([8]);
        check(!vm.IsPreviewCurrent(version), "F05 recheck just before publishing");
        vm.Begin(empty);
        var fault = vm.GenerateAsync(() => Task.CompletedTask,
            () => Task.FromException<string>(new IOException("late")), out long errorVersion);
        vm.SchedulePreview();
        try { await fault; throw new Exception("expected captured error"); }
        catch (IOException) { check(!vm.IsPreviewCurrent(errorVersion), "F05 stale error before publishing"); }

        Task<string> ThrowIfCalled()
        {
            invoked = true;
            throw new Exception("stale render should not start");
        }
    }

    private sealed class NoFileStore : ITacticStore
    {
        public TaskCompletionSource Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<string> Errors(TacticDraft draft, bool keep) => [];
        public Task<TacticFile> LoadAsync(string path) => throw new NotSupportedException();
        public Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TitleOptions? title) => Complete.Task;
        public Task DeleteAsync(TacticFile file, int slot) => throw new NotSupportedException();
    }
}
