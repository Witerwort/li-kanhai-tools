using LiKanhaiTools;

internal static class RosterSourceContracts
{
    private sealed record Scenario(string Path);

    private static void Picker(Action<bool, string> check)
    {
        var first = new Scenario("A");
        var items = new[] { first, new Scenario("a") };
        var found = RosterCommands.MatchScenario(items, item => item.Path, "a");
        check(ReferenceEquals(first, found) &&
              RosterCommands.MatchScenario(items, item => item.Path, "B") is null, "R1 first match by path");
        check(RosterCommands.SameScenario(false, "A", "a") &&
              !RosterCommands.SameScenario(true, "A", "a") &&
              !RosterCommands.SameScenario(false, "A", "B"), "R1 custom source not suppressed");
        var calls = new List<string>();
        bool Exists(string path) { calls.Add("exists " + path); return path == "B"; }
        var extra = new Scenario("B");
        Scenario Read(string path) { calls.Add("read " + path); return extra; }
        check(RosterCommands.ExtraScenario<Scenario>(true, null, "B", Exists, Read) is null &&
              RosterCommands.ExtraScenario(false, found, "A", Exists, Read) is null &&
              calls.Count == 0, "R1 custom and known paths skip lookup");
        check(RosterCommands.ExtraScenario<Scenario>(false, null, "missing", Exists, Read) is null &&
              calls.SequenceEqual(["exists missing"]), "R1 missing path not read");
        calls.Clear();
        check(ReferenceEquals(extra, RosterCommands.ExtraScenario<Scenario>(false, null, "B", Exists, Read)) &&
              calls.SequenceEqual(["exists B", "read B"]), "R1 manual scenario outside catalog");
    }

    private static void Search(Action<bool, string> check)
    {
        var commands = new RosterCommands();
        check(commands.BoundSearch == "", "R search starts empty");
        const string original = " 甲 ";
        commands.SearchBound(original);
        string text = "乙";
        int commits = 0, applied = 0, writes = 0, reloads = 0;
        bool Accept() { commits++; return true; }
        void Filter() { applied++; commands.SearchBound(text); }
        void Echo(string value)
        {
            writes++;
            text = value;
            commands.SearchChanged(Accept, Filter, _ => throw new Exception("recursive echo"));
        }
        commands.SearchChanged(() => commands.AllowChange(true), Filter, Echo);
        check(text == original && writes == 1 && applied == 0 && commits == 0, "R dirty restores exact search");
        text = "乙";
        commands.SearchChanged(() => { commits++; return false; }, Filter, Echo);
        check(text == original && writes == 2 && applied == 0 && commits == 1, "R invalid cell commits once");
        commands.ReadSource(true, () =>
        {
            text = "丙";
            commands.SearchChanged(Accept, Filter, Echo);
            return text;
        }, restored => check(restored == original, "R busy restored"), () => { }, () => { }, e => throw e);
        check(writes == 3 && applied == 0 && commits == 1, "R busy skips commit");
        text = " 乙 ";
        commands.SearchChanged(Accept, Filter, Echo);
        check(commands.BoundSearch == text && applied == 1 && commits == 2, "R valid draft filters once");
        commands.OfficerSaved(Echo, () =>
        {
            reloads++;
            check(text == "" && applied == 1, "R clear before reloading without stale filter");
            Filter();
        });
        check(commands.BoundSearch == "" && reloads == 1 && writes == 4 && applied == 2 && commits == 2,
            "R save rebinds once");
        commands.Close();
        text = "丙";
        commands.SearchChanged(Accept, Filter, Echo);
        check(text == "" && writes == 5 && applied == 2 && commits == 2, "R closed skips commit");
    }

    public static async Task Run(Action<bool, string> check)
    {
        Picker(check);
        Search(check);
        string shared = "first";
        int calls = 0;
        var source = new RosterSource(() => { calls++; return shared; });
        check(source.ConfigureFiles(null, "profile-1"), "R1 configure first profile");
        long version = source.Version;
        var snapshot = source.Snapshot();
        shared = "second";
        check(source.ConfigureFiles(null, "profile-2") && source.Version > version, "R1 change advances version");
        check(snapshot.Shared == "first" && snapshot.Profile("test") == "profile-1" && calls == 1,
            "R1 snapshot never calls original getter after capture");
        source.CanChange += () => false;
        version = source.Version;
        check(!source.ConfigureFiles(null, "third") && source.Version == version &&
            source.Profile("test") == "profile-2", "R3 veto retains source and version");
        var commands = new RosterCommands();
        check(commands.AllowChange(false) && !commands.AllowChange(true), "R3 dirty");
        var steps = new List<string>();
        void Switch(bool reversible) => commands.ReadSource<int>(reversible, () => throw new IOException("failed"),
            _ => steps.Add("bound"), () => steps.Add("restore"), () => steps.Add("clear"), e => steps.Add(e.Message));
        Switch(true);
        Switch(false);
        check(steps.SequenceEqual(["restore", "failed", "clear", "failed"]) && !commands.IsBusy,
            "R3 reversible failure restores, changed shared source clears");
        commands.ReadSource(true, () => { Switch(false); return 7; }, n => steps.Add(n.ToString()),
            () => steps.Add("restore"), () => steps.Add("clear"), e => steps.Add(e.Message));
        check(steps.Count == 5 && steps.Last() == "7", "R1 bind once, no nested source");
        var values = new List<int>();
        var errors = new List<string>();
        void Error(Exception error) => errors.Add(error.Message);
        var old = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = commands.RefreshAsync(() => old.Task, values.Add, Error);
        var next = commands.RefreshAsync(() => stale.Task, values.Add, Error);
        await commands.RefreshAsync(() => Task.FromResult(3), values.Add, Error);
        old.SetResult(1);
        stale.SetException(new IOException("stale"));
        await Task.WhenAll(first, next);
        check(values.SequenceEqual([3]) && errors.Count == 0, "R4 old result and error ignored");
        await commands.RefreshAsync(() => Task.FromException<int>(new IOException("new")), values.Add, Error);
        check(errors.SequenceEqual(["new"]), "R4 current catalog error");

        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        bool valid = true;
        var pending = commands.ReloadAsync(() =>
        {
            Interlocked.Increment(ref reads);
            started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
            return 4;
        }, () => valid, values.Add, Error, "fixed.s14");
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            check(commands.IsEditingFixedFile(null, "./FIXED.s14") && !commands.IsEditingFixedFile(null, "other.s14"), "R4 target pending");
            check(commands.IsBusy && !commands.AllowChange(false), "R4 busy");
            await commands.ReloadAsync(() => ++reads, () => true, values.Add, Error);
            check(!commands.TryExchange(true, false, () => "copy", () => true, () => true, _ => ++reads)
                && reads == 1, "R4 no duplicate command");
            valid = false;
        }
        finally { release.Set(); }
        await pending;
        check(!commands.IsEditingFixedFile(null, "fixed.s14"), "R4 stale source released");
        check(!commands.IsBusy && values.SequenceEqual([3]) && errors.Count == 1, "R4 outdated read");
        await commands.ReloadAsync<int>(() => throw new IOException("invalid"), () => true, values.Add, Error, "missing.s14");
        check(!commands.IsEditingFixedFile(null, "missing.s14"), "R4 failure released");
        check(!commands.IsBusy && errors.SequenceEqual(["new", "invalid"]), "R3 failed read");
        await commands.ReloadAsync(() => 5, () => true, values.Add, Error);
        check(values.SequenceEqual([3, 5]), "R1 retry");

        var writes = new List<string>();
        int dialogs = 0;
        bool Confirm() { dialogs++; return true; }
        bool rejected = false;
        try { commands.TryExchange(false, true, () => "x", Confirm, () => true, writes.Add); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected && dialogs == 0 && !commands.IsBusy, "R5 scenario rejected");
        check(!commands.TryExchange(true, true, () => null, Confirm, () => true, writes.Add) && dialogs == 0,
            "R5 picker cancelled");
        check(!commands.TryExchange(true, true, () => "x", () => false, () => true, writes.Add),
            "R5 confirmation cancelled");
        valid = true;
        check(!commands.TryExchange(true, true, () => "x", () => { valid = false; return true; },
            () => valid, writes.Add) && writes.Count == 0 && !commands.IsBusy, "R5 changed before import");
        string file = "selected";
        bool nested = true;
        check(commands.TryExchange(true, true, () => file, () =>
        {
            file = "new";
            nested = commands.TryExchange(true, false, () => file, Confirm, () => true, writes.Add);
            return true;
        }, () => true, writes.Add) && !nested && writes.SequenceEqual(["selected"]), "R5 snapshot");
        check(commands.TryExchange(true, false, () => file, Confirm, () => true, writes.Add)
            && dialogs == 0 && writes.SequenceEqual(["selected", "new"]), "R5 export");
        bool failed = false;
        try
        {
            commands.TryExchange(true, false, () => file, Confirm, () => true, _ => throw new IOException("occupied"));
        }
        catch (IOException error) when (error.Message == "occupied") { failed = true; }
        check(failed && !commands.IsBusy, "R5 failure release");
        int guarded = 0;
        int cleared = 0;
        bool Clear(bool supported, Func<bool> confirm) => commands.TryClear(supported, () => guarded++,
            confirm, () => valid, () => cleared++);
        valid = true;
        check(!Clear(false, Confirm) && guarded == 0, "R5 unsupported");
        check(!Clear(true, () => { valid = false; return true; }) && guarded == 1 && cleared == 0, "R5 stale clear");
        valid = true;
        check(Clear(true, Confirm) && guarded == 2 && cleared == 1 && dialogs == 1, "R5 authorized clear");

        var late = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = commands.RefreshAsync(() => late.Task, values.Add, Error);
        check(!commands.TryExchange(true, true, () => file, () => { commands.Close(); return true; },
            () => true, writes.Add) && writes.Count == 2, "R6 close during confirmation");
        commands.Close();
        check(!commands.IsEditingFixedFile("fixed.s14", "fixed.s14"), "R6 closed source released");
        late.SetResult(6);
        await delayed;
        await commands.ReloadAsync(() => ++reads, () => true, values.Add, Error);
        check(commands.IsClosed && !commands.AllowChange(false) && !commands.IsBusy && reads == 1
            && values.SequenceEqual([3, 5]) && errors.Count == 2, "R6 late bind and reload after close");
    }
}

