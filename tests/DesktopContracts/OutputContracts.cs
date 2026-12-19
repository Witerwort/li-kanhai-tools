using LiKanhaiTools;

internal static class OutputContracts
{
    private static TacticFile Sample(string name = "原名", string path = "input", int slot = 184, byte data = 9) =>
        new() { Path = path, Bytes = [data], Slots = [new(slot, name, true)], BaseTactics = [], AllRecords = [] };

    public static async Task Run(Action<bool, string> check)
    {
        var io = new MemoryStore();
        var vm = new TacticViewModel(io);
        var draft = vm.Snapshot(new TacticDraft { Name = "草稿", SlotId = 184 }, false, false, 0, 0);
        vm.Begin(draft);
        var imported = vm.EditTitle(draft, [1, 2]);
        async Task Reject(Func<Task> action, string id)
        {
            try { await action(); throw new Exception("unexpected acceptance " + id); }
            catch (InvalidOperationException) { check(true, id); }
        }
        static Task<string?> NoFont() => throw new Exception("unexpected font lookup");
        static Task<string?> Font() => Task.FromResult<string?>("test-font");

        foreach (var input in new[] { "   ", "一二三四五" })
            await Reject(() => vm.ExportPngAsync(input, "色", "光", NoFont, _ => throw new Exception("unexpected selection")),
                "F05 invalid export name");
        check(await vm.ExportPngAsync("名", "色", "光", NoFont, _ => null) == null && io.Exports == 0 &&
            !vm.IsOutputBusy, "F05 cancel PNG");
        await Reject(() => vm.ExportPngAsync("名", "色", "光", NoFont, _ => "unsafe.s14"),
            "F05 reject non-PNG target");
        await Reject(() => vm.ExportPngAsync("名", "色", "光", NoFont, _ => "./fixture.PNG", "fixture.png"),
            "F05 reject normalized source alias");
        check(!vm.IsOutputBusy && io.Exports == 0, "F05 no unsafe export");
        var font = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? suggested = null;
        var pending = vm.ExportPngAsync(" 名? ", "配色", "特效", () => font.Task, s => { suggested = s; return "dest.png"; });
        check(vm.IsOutputBusy && !pending.IsCompleted && vm.Undo() == null, "F05 suspended export");
        await Reject(() => vm.ExportPngAsync("名", "色", "光", NoFont, _ => throw new Exception("unexpected picker")), "F05 duplicate export");
        await Reject(() => vm.SaveTextureAsync(Sample(), 184, "色", "光", NoFont, (_, _) => true, () => true),
            "F05 conflict with texture");
        await Reject(() => vm.DeleteAsync(Sample(), 184), "F05 conflict with delete");
        await Reject(() => vm.SaveAsync(Sample(), imported, "色", "光", null), "F05 conflict with save");
        await Reject(() => { vm.Begin(draft); return Task.CompletedTask; }, "F05 conflict with switch");
        font.SetResult("f");
        check(await pending == "dest.png" && suggested == "战法-名_-配色-特效.png" && io.Exports == 1 &&
            io.Last == new TitleOptions("配色", "f", null, "特效") && io.Name == "名?" && !vm.IsOutputBusy &&
            vm.History.Current == imported, "F05 PNG retained input and ignored imported source");

        Task<string?> Write(Func<Task<string?>> getFont, Func<bool>? current = null) =>
            vm.SaveTextureAsync(Sample(), 184, "配色", "光", getFont, (_, _) => true, current ?? (() => true));
        foreach (var changed in new[] { Sample(" "), Sample("战184"), Sample("改名"), Sample(path: "other"), Sample(slot: 185), Sample(data: 8) })
        {
            io.Next = () => changed;
            await Reject(() => Write(NoFont), "F05 invalid source");
            int count = 0;
            io.Next = () => count++ == 0 ? Sample() : changed;
            await Reject(() => Write(NoFont), "F05 source changed after confirmation");
            check(count == 2 && !vm.IsOutputBusy && io.Writes == 0, "F05 recheck before write");
        }
        io.Next = () => Sample();
        bool selected = true;
        await Reject(() => vm.SaveTextureAsync(Sample(), 184, "色", "光", NoFont,
            (_, _) => { selected = false; return true; }, () => selected), "F05 selection changed during prompt");
        io.Fail = true;
        try { await Write(NoFont); throw new Exception("texture failure lost"); }
        catch (IOException)
        {
            check(!vm.IsOutputBusy && vm.History.Current == imported && vm.History.CanUndo &&
                vm.ImportedTitle!.SequenceEqual(new byte[] { 1, 2 }), "F05 write failure preserved draft");
        }
        io.Fail = false;
        check(await Write(NoFont) == "texture" && io.Writes == 2 && io.Last!.Image!.SequenceEqual(new byte[] { 1, 2 }) &&
            io.Name == "原名" && io.Last.Font == null, "F05 imported write retry");
        check(vm.Undo() == draft && !vm.History.CanUndo && !vm.History.IsDirty, "F05 output unchanged undo depth");
        var delayed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = Write(() => delayed.Task);
        check(!stale.IsCompleted && vm.IsOutputBusy, "F05 font pending");
        io.Next = () => Sample("变更");
        delayed.SetResult("font");
        await Reject(() => stale, "F05 file changed while preparing");
        check(io.Writes == 2 && !vm.IsOutputBusy, "F05 stale not written");
        io.Next = () => Sample();
        check(await Write(Font) == "texture" && io.Last == new TitleOptions("配色", "test-font", null, "光") &&
            io.Writes == 3, "F05 generated texture");
    }

    private sealed class MemoryStore : ITacticStore
    {
        internal Func<TacticFile> Next = () => Sample();
        internal int Writes, Exports;
        internal bool Fail;
        internal string? Name;
        internal TitleOptions? Last;
        public Task<TacticFile> LoadAsync(string path) => Task.FromResult(Next());
        public Task ExportPngAsync(string target, string name, TitleOptions title)
        {
            Exports++;
            if (target != "dest.png") throw new Exception("wrong target");
            (Name, Last) = (name, title);
            return Task.CompletedTask;
        }
        public Task<string> WriteTextureAsync(TacticFile file, int slot, string name, TitleOptions title)
        {
            if (file.Path != "input" || slot != 184) throw new Exception("wrong texture");
            Writes++;
            (Name, Last) = (name, title);
            return Fail ? Task.FromException<string>(new IOException("test")) : Task.FromResult("texture");
        }
        public IReadOnlyList<string> Errors(TacticDraft draft, bool keep) => throw new NotSupportedException();
        public Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TitleOptions? title) => throw new NotSupportedException();
        public Task DeleteAsync(TacticFile file, int slot) => throw new NotSupportedException();
    }
}
