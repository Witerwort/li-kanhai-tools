using LiKanhaiTools;

internal static class TacticSaveContracts
{
    private sealed class Store : ITacticStore
    {
        public int Loads, Saves, Deletes;
        public bool FailRead, FailLoad, FailSave;
        public TacticDraft? Submitted;
        public TaskCompletionSource<TacticFile>? Pending;
        public Task<TacticFile> LoadAsync(string path)
        {
            Loads++;
            if (FailLoad) throw new IOException("load");
            return Pending?.Task ?? Task.FromResult(File(path));
        }
        public static TacticFile File(string path) => new()
        {
            Path = path, Bytes = [1], Slots = [new(185, "乙", true), new(184, "甲", true)],
            BaseTactics = [new(49, "模板", "", 5)], AllRecords = []
        };
        public TacticDraft Read(TacticFile file, int id)
        {
            if (FailRead && id == 49) throw new InvalidDataException("template");
            return new TacticDraft { SlotId = id, BaseTacticId = 49, Name = id == 184 ? "甲" : "乙",
                Category = id == 49 ? 5 : 0 };
        }
        public Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TitleOptions? title)
        {
            Saves++;
            Submitted = draft;
            return FailSave ? Task.FromException(new IOException("save")) : Task.CompletedTask;
        }
        public Task DeleteAsync(TacticFile file, int slot) { Deletes++; return Task.CompletedTask; }
        public IReadOnlyList<string> Errors(TacticDraft draft, bool keep) => [];
    }

    private static async Task TextureRefresh(Action<bool, string> check)
    {
        foreach (string phase in new[] { "cancel", "ok", "empty", "fail" })
        {
            var store = new Store();
            int writes = 0, reads = 0;
            var vm = new TacticViewModel(store, store.LoadAsync, (_, _, _) => throw new Exception("export"),
                (_, _, _, _) => { writes++; return Task.FromResult("title"); });
            var first = (await vm.OpenAsync("A", 184, () => true))!;
            var draft = vm.History.Current.Draft;
            draft.Name = "编辑";
            var changed = vm.Snapshot(draft, false, true, 0, 0);
            vm.Capture(changed);
            Task<string?> Read(string path, int slot)
            {
                reads++;
                if (path != "A" || slot != 184) throw new Exception("wrong title");
                if (phase == "fail") throw new IOException("image");
                return Task.FromResult<string?>(phase == "empty" ? null : "new");
            }
            Task<(string Path, string Image)?> Save() => vm.SaveTextureAndReadAsync<string>(first.File, 184, "色", "光",
                () => Task.FromResult<string?>(null), (_, _) => phase != "cancel", () => true, Read);
            bool failed = phase is "empty" or "fail";
            try
            {
                var output = await Save();
                check(!failed && (phase == "cancel" ? output is null : output is ("title", "new")), "T5 texture " + phase);
            }
            catch (TacticReloadException) when (failed)
            {
                try { await Save(); throw new Exception("blind rewrite"); }
                catch (InvalidOperationException) { }
            }
            check(reads == writes && writes == (phase == "cancel" ? 0 : 1) && vm.RequiresReload == failed && !vm.IsBusy,
                "T5 texture writes " + phase);
            check(vm.History.IsDirty && vm.History.Current == changed && vm.History.CanUndo,
                "T5 texture retains draft " + phase);
        }
    }

    private static void Eligibility(Action<bool, string> check)
    {
        var model = new TacticViewModel(new Store());
        var file = Store.File("A");
        var slot = new object();
        check(model.Actions(null, "A", false) == (true, false, false), "T1 no document");
        check(model.Actions(file, "A", true) == (false, false, false), "T1 busy");
        check(model.Actions(file, "B", false) == (true, true, false), "T1 pending path");
        check(model.Actions(file, "A", false) == (true, true, true), "T1 active path");
        check(model.Actions(file, "a", false) == (true, true, false) &&
              model.WriteTarget(file, "a", false, slot) is null, "T1 path is case sensitive");
        check(!model.ShouldBindDocument(file, file, false) &&
              model.ShouldBindDocument(file, file, true), "T1 busy forces same document refresh");
        check(model.ShouldBindDocument(Store.File("A"), file, false), "T1 same path, different document");
        check(model.WriteTarget(file, "A", false, slot) is { } target &&
              ReferenceEquals(target.File, file) && ReferenceEquals(target.Slot, slot), "T1 same target");
        check(model.WriteTarget(file, "A", true, slot) is null &&
              model.WriteTarget(file, "B", false, slot) is null &&
              model.WriteTarget<object>(file, "A", false, null) is null, "T1 no writable target");
        int version = model.NextSelection();
        check(model.SelectionVersion == version && model.IsCurrent(file, "A", slot, file, slot, version),
            "T1 current selection");
        check(!model.IsCurrent(Store.File("A"), "A", slot, file, slot, version) &&
              !model.IsCurrent(file, "A", new object(), file, slot, version) &&
              !model.IsCurrent(file, "B", slot, file, slot, version), "T1 stale identity");
        model.NextSelection();
        check(!model.IsCurrent(file, "A", slot, file, slot, version), "T1 stale generation");
    }

    public static async Task Run(Action<bool, string> check)
    {
        await TextureRefresh(check);
        Eligibility(check);
        await VerifyPathsAndReload(check);
        var store = new Store();
        var vm = new TacticViewModel(store);
        var first = (await vm.OpenAsync("source", 184, () => true))!;
        check(first.Slot == 184 && vm.Slot == 184, "T2 preferred id");
        var baseline = vm.History.Current;
        var draft = baseline.Draft;
        check(vm.ValidationText(null, "source", draft, false) == "载入共享剧本后可校验" &&
              vm.ValidationText(first.File, "other", draft, false).StartsWith("路径与当前文档不一致") &&
              vm.ValidationText(first.File, "source", draft, false) == "通过，可以保存", "T1 validation status");
        draft.Name = "编辑";
        var changed = vm.Snapshot(draft, false, true, 0, 0);
        vm.Capture(changed);
        check(await vm.OpenAsync("other", 185, () => false) == null && store.Loads == 1 &&
            vm.History.Current == changed, "T1 cancel");
        store.FailRead = true;
        try { await vm.OpenAsync("other", 185, () => true); throw new Exception("template failure lost"); }
        catch (InvalidDataException)
        {
            check(vm.Slot == 184 && vm.History.Current == changed && vm.History.CanUndo && !vm.IsBusy,
                "T1 reject incomplete replacement");
        }
        store.FailRead = false;
        static Task<string?> Font() => Task.FromResult<string?>("font");
        async Task Reject(Func<Task> run, string reason)
        {
            try { await run(); throw new Exception("unexpected success " + reason); }
            catch (InvalidOperationException) { check(true, reason); }
        }
        Task<TacticSelection> Save() => vm.SaveAndReloadAsync(first.File, changed, "色", "光", Font, () => true);
        Task<TacticSelection?> Delete() => vm.DeleteAndReloadAsync(first.File, 184, (_, _) => true, () => true);
        bool current = true;
        await Reject(() => vm.DeleteAndReloadAsync(first.File, 184, (_, _) => { current = false; return true; },
            () => current), "T4 stale confirmation");
        check(store.Deletes == 0 && !vm.IsBusy && vm.History.Current == changed, "T4 zero stale deletes");
        await Reject(() => vm.DeleteAndReloadAsync(first.File, 184, (_, _) =>
        {
            first.File.Bytes[0] = 2;
            return true;
        }, () => true), "T4 bytes changed during confirmation");
        first.File.Bytes[0] = 1;
        check(store.Deletes == 0 && !vm.IsBusy, "T4 no stale delete after byte change");
        store.FailSave = true;
        try { await Save(); throw new Exception("write failure lost"); }
        catch (IOException) { check(!vm.RequiresReload && vm.History.CanUndo && vm.History.Current == changed,
            "T5 retryable before commit"); }
        store.FailSave = false;
        var font = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<TacticFile>(TaskCreationOptions.RunContinuationsAsynchronously);
        store.Pending = pending;
        var active = vm.SaveAndReloadAsync(first.File, changed, "色", "光", () => font.Task, () => true);
        check(vm.IsBusy && !active.IsCompleted && store.Saves == 1, "T3 font wait");
        draft.Name = "迟到";
        await Reject(Save, "T3 double save");
        await Reject(Delete, "T3 competing delete");
        font.SetResult("font");
        for (int i = 0; i < 200 && store.Loads < 3; i++) await Task.Delay(10);
        check(vm.IsBusy && store.Saves == 2 && store.Submitted?.Name == "编辑" && store.Loads == 3,
            "T3 snapshot and readback wait");
        await Reject(Save, "T3 rejected during readback");
        pending.SetException(new IOException("readback"));
        try { await active; throw new Exception("postcommit error missing"); }
        catch (TacticReloadException) { check(vm.RequiresReload && !vm.IsBusy, "T5 committed"); }
        check(vm.ValidationText(first.File, "other", draft, true) == "已写入，需要重新载入后再操作" &&
              vm.Actions(first.File, "source", false) == (true, true, false) &&
              vm.WriteTarget(first.File, "source", false, new object()) is null, "T5 reload takes precedence");
        store.Pending = null;
        await Reject(Save, "T5 blind retry");
        await Reject(Delete, "T5 delete locked");
        await Reject(() => vm.SaveTextureAsync(first.File, 184, "色", "光", Font, (_, _) => true, () => true),
            "T5 texture locked");
        store.FailLoad = true;
        try { await vm.OpenAsync("source", 184, () => true); throw new Exception("load failure lost"); }
        catch (IOException) { check(vm.RequiresReload && store.Saves == 2 && store.Deletes == 0,
            "T5 failed reopen retains lock"); }
        store.FailLoad = false;
        var reopened = (await vm.OpenAsync("source", 184, () => true))!;
        check(!vm.RequiresReload && !vm.IsBusy, "T5 explicit reopen");
        foreach (bool fail in new[] { false, true })
        {
            var late = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var old = vm.OriginalAsync<string>(reopened, (_, _) => late.Task);
            var other = vm.SelectSlot(reopened.File, 185, () => true)!;
            reopened = vm.SelectSlot(other.File, 184, () => true)!;
            if (fail) late.SetException(new IOException("stale"));
            else late.SetResult("obsolete");
            check(await old == null && vm.Slot == 184, "T6 stale original after ABA");
        }
    }

    private static async Task VerifyPathsAndReload(Action<bool, string> check)
    {
        await RejectHistoryChange(check);
        foreach (var scenario in new[] { "save", "texture", "delete", "save-font", "texture-font",
                     "texture-confirm", "delete-confirm" })
            await RejectPathMismatch(scenario, check);
        await ConfirmAndReload(check);
    }

    private static async Task RejectPathMismatch(string scenario, Action<bool, string> check)
    {
        var store = new Store();
        var vm = new TacticViewModel(store);
        var file = (await vm.OpenAsync("A", 184, () => true))!.File;
        string input = scenario.Contains('-') ? " \"A\" " : "B";
        bool Current() => TacticInput.MatchesPath(input, file.Path);
        var draft = vm.History.Current.Draft;
        draft.Name = "编辑";
        var snapshot = vm.Snapshot(draft, false, true, 0, 0);
        vm.Capture(snapshot);
        bool Confirm(int slot, string name)
        {
            if (!Current()) throw new Exception("unexpected confirmation");
            if (scenario.EndsWith("-confirm")) input = "B";
            return true;
        }
        Task<string?> Font()
        {
            if (!Current()) throw new Exception("unexpected font");
            input = "B";
            return Task.FromResult<string?>(null);
        }
        Task action = scenario.Split('-')[0] switch
        {
            "save" => vm.SaveAndReloadAsync(file, snapshot, "色", "光", Font, Current),
            "texture" => vm.SaveTextureAsync(file, 184, "色", "光", Font, Confirm, Current),
            _ => vm.DeleteAndReloadAsync(file, 184, Confirm, Current)
        };
        try { await action; throw new Exception("F05 mismatch accepted"); }
        catch (InvalidOperationException) { check(input == "B" && !vm.IsBusy, "F05 rejected " + scenario); }
        check(store.Saves == 0 && store.Deletes == 0, "F05 no writes " + scenario);
        check(vm.History.Current == snapshot && vm.History.CanUndo, "F05 preserved " + scenario);
    }

    private static async Task RejectHistoryChange(Action<bool, string> check)
    {
        var store = new Store();
        var vm = new TacticViewModel(store);
        var opened = (await vm.OpenAsync("A", 184, () => true))!;
        var draft = vm.History.Current.Draft;
        draft.Name = "编辑";
        var edited = vm.Snapshot(draft, false, true, 0, 0);
        string path = "A";
        vm.History.PropertyChanged += (_, _) => path = "B";
        int fonts = 0;
        Task<string?> Font() { fonts++; return Task.FromResult<string?>(null); }
        bool rejected = false;
        try { await vm.SaveAndReloadAsync(opened.File, edited, "色", "光", Font, () => path == opened.File.Path); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected && fonts == 0 && store.Saves == 0, "F05 path changed in history before font");
        check(vm.History.Current == edited && vm.History.CanUndo && !vm.IsBusy, "F05 history survives");
    }

    private static async Task ConfirmAndReload(Action<bool, string> check)
    {
        var store = new Store();
        var vm = new TacticViewModel(store);
        var first = (await vm.OpenAsync("source", 184, () => true))!;
        var draft = vm.History.Current.Draft;
        draft.Name = "编辑";
        var edited = vm.Snapshot(draft, false, false, 0, 0);
        vm.Capture(edited);
        check(vm.SelectSlot(first.File, 185, () => false) is null &&
            vm.Slot == 184 && vm.History.Current == edited, "T1 cancel slot switch");
        var canceled = await vm.DeleteAndReloadAsync(first.File, 184, (_, _) => false, () => true);
        check(canceled is null && store.Deletes == 0 && store.Loads == 1 &&
            vm.History.Current == edited && !vm.IsBusy, "T4 cancel delete keeps edits");
        var saved = await vm.SaveAndReloadAsync(first.File, edited, "色", "光",
            () => throw new Exception("unexpected font request"), () => true);
        check(saved.Slot == 184 && store.Saves == 1 && store.Loads == 2 &&
            store.Submitted?.Name == "编辑" && !vm.RequiresReload, "T5 save and reload");
        var deleted = await vm.DeleteAndReloadAsync(saved.File, 184,
            (slot, name) => slot == 184 && name == "甲", () => true);
        check(deleted?.Slot == 184 && store.Deletes == 1 && store.Loads == 3 &&
            !vm.RequiresReload && !vm.IsBusy, "T4 confirm slot and reload once");
    }
}
