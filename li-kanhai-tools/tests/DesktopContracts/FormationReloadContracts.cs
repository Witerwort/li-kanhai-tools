using LiKanhaiTools;

internal static class FormationReloadContracts
{
    private enum Failure { Switch, Reload, Readback, Project, Write, WrongPath, OldValue }

    public static async Task Run(Action<bool, string> check)
    {
        await VerifyDiscard(check);
        await VerifyPath(check);
        await VerifyCallback(check, false);
        await VerifyCallback(check, true);
        foreach (var failure in Enum.GetValues<Failure>())
        foreach (bool undo in new[] { false, true })
            await VerifyFailure(failure, undo, check);
    }

    private static async Task VerifyDiscard(Action<bool, string> check)
    {
        var model = new FormationViewModel(new MemoryStore());
        static bool Unexpected() => throw new Exception("Unexpected discard callback");
        check(model.ConfirmDiscard(Unexpected, Unexpected), "F04 empty skips commit and confirmation");
        await model.LoadAsync("A");
        check(model.ConfirmDiscard(() => true, Unexpected), "F04 clean skips confirmation");
        check(!model.ConfirmDiscard(() => false, () => false), "F04 invalid clean edit asks before discard");
        string order = "";
        bool proceed = model.PrepareLoad("B", () =>
        {
            order += model.RequestedPath;
            model.Rows.Single().Values["mobility"] = "12";
            return true;
        }, () =>
        {
            if (model.History.IsDirty) order += "dirty";
            return false;
        });
        check(!proceed && order == "Bdirty" && !model.CanSave && model.Path == "A" && model.History.CanUndo,
            "F04 path before commit, capture before cancel");
        check(model.PrepareLoad("A", () => true, () => true) && model.CanSave, "F04 approve original path");
        bool blocked = false;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.IsBusy) && model.IsBusy)
                blocked = !model.PrepareLoad("B", Unexpected, Unexpected) && model.RequestedPath == "A";
        };
        await model.LoadAsync("A");
        check(blocked, "F04 busy refuses path and callbacks");
    }

    private static async Task VerifyPath(Action<bool, string> check)
    {
        var store = new MemoryStore();
        var model = new FormationViewModel(store);
        check(!model.CanSave && !model.CanReload, "F04 initial");
        await model.LoadAsync("A");
        Edit(model, "12");
        model.RequestedPath = "B";
        check(model.CanReload && !model.CanSave, "F04 pending switch");
        await ExpectBlocked(model, store, 0, "F04 pending", check);
        model.RequestedPath = " ";
        check(!model.CanReload && !model.CanSave, "F04 empty");
        model.RequestedPath = " \"A\" ";
        check(model.CanSave, "F04 normalized path");
        store.Fail = Failure.Switch;
        try { await model.LoadAsync("B"); }
        catch (IOException ex) when (ex == store.Error) { }
        model.RequestedPath = "A";
        await ExpectBlocked(model, store, 0, "F04 restore locked path", check);
        check(!model.CanSave && model.History.IsDirty, "F04 lock remains");
        store.Fail = null;
        await model.LoadAsync("A");
        check(model.CanSave && !model.History.IsDirty, "F04 same path reload");
    }

    private static async Task VerifyCallback(Action<bool, string> check, bool history)
    {
        var store = new MemoryStore();
        var model = new FormationViewModel(store);
        await model.LoadAsync("A");
        Edit(model, "12");
        ObservableState source = history ? model.History : model;
        source.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.IsBusy) && model.IsBusy) model.RequestedPath = "B";
        };
        await ExpectBlocked(model, store, 0, $"F04 changed in notification history={history}", check);
    }

    private static async Task VerifyFailure(Failure failure, bool undo, Action<bool, string> check)
    {
        var store = new MemoryStore();
        var model = new FormationViewModel(store);
        await model.LoadAsync("A");
        Edit(model, "12");
        Edit(model, "14");
        string label = $"F04 {failure} undo={undo}";
        string draft = model.History.Current;
        var availability = new List<bool>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.CanSave)) availability.Add(model.CanSave);
        };
        await CheckFailure(model, store, failure, label, check);
        VerifyDraft(model, draft, failure, label, check);
        check(availability.Last() == model.CanSave, label + " notify after failure");
        if (undo)
        {
            model.Undo();
            check(model.Rows.Single().Values["mobility"] == "12" && model.History.IsDirty, label + " undo");
        }
        store.Fail = null;
        int before = store.Writes.Count;
        if (failure == Failure.Write)
        {
            await model.SaveAsync();
            check(store.Writes.Last() == (undo ? "A=12" : "A=14") && !model.History.IsDirty, label + " retry");
        }
        else await ExpectBlocked(model, store, before, label, check);
        availability.Clear();
        await model.LoadAsync("B");
        check(availability.Last(), label + " notify after recovery");
        await VerifyReload(model, store, label, check);
    }

    private static void VerifyDraft(FormationViewModel model, string draft, Failure failure,
        string label, Action<bool, string> check)
    {
        check(!model.IsBusy && !model.History.IsBusy && model.Ready && model.Path == "A", label + " idle");
        check(model.CanReload && model.CanSave == (failure == Failure.Write), label + " availability");
        check(model.History.IsDirty && model.History.CanUndo && model.History.Current == draft, label + " history");
        check(model.Rows.Single().Values["mobility"] == "14", label + " draft");
    }

    private static async Task CheckFailure(FormationViewModel model, MemoryStore store,
        Failure failure, string label, Action<bool, string> check)
    {
        store.Fail = failure;
        Exception? error = null;
        try
        {
            if (failure is Failure.Switch or Failure.Reload)
                await model.LoadAsync(failure == Failure.Switch ? "B" : "A");
            else await model.SaveAsync();
        }
        catch (Exception ex) { error = ex; }
        check(failure switch
        {
            Failure.WrongPath or Failure.OldValue => error is IOException { InnerException: not null },
            Failure.Project => error is IOException { InnerException: KeyNotFoundException },
            Failure.Readback => ReferenceEquals(error?.InnerException, store.Error),
            _ => ReferenceEquals(error, store.Error)
        }, label + " original error");
    }

    private static void Edit(FormationViewModel model, string value)
    {
        model.Rows.Single().Values["mobility"] = value;
        model.Capture();
    }

    private static async Task ExpectBlocked(FormationViewModel model, MemoryStore store, int writes,
        string label, Action<bool, string> check)
    {
        bool denied = false;
        try { await model.SaveAsync(); }
        catch (InvalidOperationException) { denied = true; }
        check(denied && store.Writes.Count == writes, label + " stale save rejected");
    }

    private static async Task VerifyReload(FormationViewModel model, MemoryStore store, string label,
        Action<bool, string> check)
    {
        check(model.Path == "B" && !model.History.IsDirty && !model.History.CanUndo, label + " new baseline");
        Edit(model, "23");
        check(await model.SaveAsync() == 1 && store.Writes.Last() == "B=23", label + " B only");
        check(!model.History.IsDirty && model.Rows.Single().Values["mobility"] == "23", label + " saved");
    }

    private sealed record Document(string InputPath, int Value, bool Invalid) : IFormationDocument
    {
        public int ByteCount => 123;
        public IReadOnlyList<FormationData> Formations => [new(1, "测试", "T", 1, "示例", Invalid
            ? new Dictionary<string, int> { ["mobility"] = Value } : new Dictionary<string, int> { ["mobility"] = Value, ["ranged"] = 0 })];
    }

    private sealed class MemoryStore : IFormationStore
    {
        private readonly Dictionary<string, int> values = new() { ["A"] = 10, ["B"] = 20 };
        internal Failure? Fail;
        internal readonly IOException Error = new("synthetic");
        internal readonly List<string> Writes = [];

        public IFormationDocument Load(string path)
        {
            if (Fail is Failure.Switch or Failure.Reload or Failure.Readback) throw Error;
            return new Document(Fail == Failure.WrongPath ? "B" : path, Fail == Failure.OldValue ? 10 : values[path], Fail == Failure.Project);
        }

        public int Save(IFormationDocument source, Dictionary<int, IReadOnlyDictionary<string, int>> changes)
        {
            int value = changes[1]["mobility"];
            Writes.Add($"{source.InputPath}={value}");
            if (Fail == Failure.Write) throw Error;
            values[source.InputPath] = value;
            return 1;
        }

        public string Label(string key) => key;
        public bool Valid(string key, int value) => key == "mobility" && value is >= 1 and <= 30;
    }
}
