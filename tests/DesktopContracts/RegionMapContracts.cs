using LiKanhaiTools;

internal static class RegionMapContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        await SaveAndCleanup(check);
        var save = new TaskCompletionSource<RegionIncomeDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0;
        var vm = new RegionViewModel((path, _) => Task.FromResult(Document(path, 9, 5)), (_, _) =>
        {
            ++writes;
            return save.Task;
        });
        var original = await vm.LoadAsync("first", null);
        var old = original.Regions[0];
        check(vm.Selected?.Id == 9 && vm.Select(5) && vm.Selected?.Id == 5 && !vm.Select(1), "M1 non-indexed IDs");
        var next = await vm.LoadAsync("next", null);
        var selected = next.Regions[0];
        check(!vm.SelectRow(old) && !vm.Edit(old, "50", "0", "0") && !vm.Dirty, "M1 stale same ID");
        var stale = vm.Filter("5", 0);
        vm.Filter("9", 0);
        check(vm.ApplyBatch(stale, ["9", "", ""], false).Count == 0 && !vm.Dirty, "M1 expired filter");
        check(!vm.Edit(selected, "65536", "0", "0") && !vm.InputValid && !vm.Select(5) &&
            !vm.CanCompare && !vm.CanBatch && !vm.CanSave && vm.HasPendingChanges, "M2 invalid blocks transition");
        check(vm.Edit(selected, "65535", "0", "0") && vm.CanSave && vm.CanUndo, "M2 correction");
        try { await vm.SaveAsync("first"); throw new Exception("stale path accepted"); }
        catch (InvalidOperationException) { check(writes == 0 && vm.Dirty, "M3 changed path"); }
        var pending = vm.SaveAsync("next");
        check(vm.IsBusy && !vm.Select(5) && !vm.CanUndo && !vm.CanSave && !vm.CanEdit &&
            !vm.CanCompare && !vm.CanResetAll && !vm.CanBatch && !vm.Undo(), "M3 busy guards");
        try { await vm.SaveAsync("next"); throw new Exception("re-entry accepted"); }
        catch (InvalidOperationException) { check(writes == 1, "M3 no repeat write"); }
        save.SetException(new IOException("fixture-lock"));
        try { await pending; throw new Exception("write error lost"); }
        catch (IOException ex) when (ex.Message == "fixture-lock")
        {
            check(vm.Selected == selected && selected.Gold == 65535 && vm.Dirty && vm.CanUndo && vm.CanSave &&
                !vm.IsBusy && vm.Undo() && !vm.Dirty && !vm.CanUndo, "M4 failure then undo");
        }
        await Map(check);
        await StopDuringView(check);
        Console.WriteLine("PASS M1–M6 region and map contracts");
    }

    private static RegionIncomeDocument Document(string path, params int[] ids) => new()
    {
        Path = path, Terrain = [], TileRegions = [],
        Regions = ids.Select(id => new RegionIncome
        {
            Id = id, CityId = 1, Name = "合成", Center = id, OriginalGold = 0, OriginalFood = 0, OriginalTroops = 0
        }).ToArray()
    };

    private sealed class View : IDisposable
    {
        public int Calls;
        public void Dispose()
        {
            if (++Calls == 1) throw new IOException("dispose view");
        }
    }

    private static async Task SaveAndCleanup(Action<bool, string> check)
    {
        var channel = new MapChannel(new Uri(Session.Host));
        int ready = 0;
        const string begin = "MAP_SAVE_BEGIN", end = "MAP_SAVE_END";
        check(channel.Receive(begin, () => ready++) && !channel.Receive(begin, () => ready++) &&
            ready == 1 && channel.Saving, "one READY per save");
        check(channel.Receive(end) && channel.Receive(end) && !channel.Saving, "END idempotent");
        var error = new IOException("ready");
        try { channel.Receive(begin, () => throw error); throw new Exception("lost delivery error"); }
        catch (IOException e) when (e == error) { check(!channel.Saving, "delivery failure restores idle"); }
        try
        {
            channel.Receive(begin, () =>
            {
                channel.Receive(end);
                channel.Receive(begin, () => ready++);
                throw error;
            });
            throw new Exception("lost reentrant error");
        }
        catch (IOException e) when (e == error)
        {
            check(channel.Saving && ready == 2, "new save preserved");
        }

        var session = new Session { StopFailure = new IOException("stop") };
        var vm = new MapViewModel(session);
        var initial = new IOException("initial");
        var release = new IOException("release");
        int releases = 0;
        try
        {
            await vm.ReloadAsync("fake", () => Task.FromResult("0"), () => true, _ => { }, a => a(),
                (_, _, _) => throw initial, () => { if (++releases == 1) throw release; });
            throw new Exception("lost init failure");
        }
        catch (AggregateException e)
        {
            check(e.InnerExceptions.SequenceEqual([initial, release, session.StopFailure!]), "ordered cleanup failures");
        }
        session.StopFailure = null;
        vm.Stop();
        vm.Stop();
        check(releases == 2 && session.StopAttempts == 2 && vm.CanReload, "retry failed cleanup once");
        var original = new View();
        View? view = original;
        try { MapViewModel.ReleaseView(ref view, () => { }); throw new Exception("lost dispose error"); }
        catch (IOException) { check(ReferenceEquals(view, original), "retain failed view"); }
        MapViewModel.ReleaseView(ref view, () => { });
        MapViewModel.ReleaseView(ref view, () => { });
        check(view is null && original.Calls == 2, "disposed view not retried");
    }

    private sealed class Session : IMapSession
    {
        public const string Host = "http://127.0.0.1:9999/";
        public bool Running { get; private set; }
        public int Starts, Stopped;
        public int StopAttempts;
        public IOException? StopFailure;
        public bool Fail;
        public TaskCompletionSource? Gate;
        public Action? Exit;
        public Action<string>? Message;
        public void Stop()
        {
            StopAttempts++;
            if (StopFailure is not null) throw StopFailure;
            if (Running) ++Stopped;
            Running = false;
        }
        public async Task<(string EditorRoot, Uri Url)> StartAsync(string root, Action<string> report,
            Action<Action> dispatch, Action exited)
        {
            ++Starts;
            Exit = exited;
            Message = report;
            if (Gate is not null) await Gate.Task;
            Running = true;
            if (Fail) throw new IOException("start");
            return (root, new Uri(Host));
        }
    }

    private static async Task StopDuringView(Action<bool, string> check)
    {
        foreach (bool fail in new[] { false, true })
        {
            var session = new Session();
            var vm = new MapViewModel(session);
            var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int releases = 0, reports = 0;
            MapChannel? view = null;
            var opening = vm.ReloadAsync("fixture", () => Task.FromResult("0"), () => true,
                _ => ++reports, action => action(), (_, _, channel) => { view = channel; return wait.Task; },
                () => ++releases);
            var current = view ?? throw new Exception("missing view");
            check(!vm.CanReload && current.Accepts(Session.Host + "editor") &&
                !current.Accepts("http://127.0.0.1:9998/") && current.Receive("MAP_SAVE_BEGIN") && vm.IsSaving,
                "M6 only matching synthetic origin accepted during view setup");
            vm.Stop();
            session.Message!("obsolete");
            session.Exit!();
            check(!current.Accepts(Session.Host) && !current.Receive("MAP_SAVE_BEGIN") && !vm.IsSaving &&
                !vm.CanReload && reports == 0, "M6 stop invalidates pending view");
            if (fail) wait.SetException(new IOException("obsolete view"));
            else wait.SetResult();
            await opening;
            check(vm.CanReload && !vm.Running && releases == 1 && session.Stopped == 1 && reports == 0,
                $"M6 release once after late view, failure {fail}");
        }
    }

    private static async Task Map(Action<bool, string> check)
    {
        var session = new Session();
        var vm = new MapViewModel(session);
        MapChannel? channel = null;
        int confirmations = 0, releases = 0, shown = 0;
        bool approve = false, failShow = false;
        string status = "";
        Task Open(Func<Task<string>>? probe = null) => vm.ReloadAsync("fixture", probe ?? (() => Task.FromResult("2")),
            () => { ++confirmations; return approve; }, text => status = text, callback => callback(), (_, _, active) =>
            {
                channel = active;
                ++shown;
                return failShow ? Task.FromException(new IOException("view")) : Task.CompletedTask;
            }, () => ++releases);
        await Open();
        var first = channel!;
        var oldExit = session.Exit!;
        var oldMessage = session.Message!;
        await Open();
        check(confirmations == 1 && releases == 0 && session.Starts == 1 && first.Accepts(Session.Host),
            "M5 cancel preserves channel");
        try { await Open(() => Task.FromException<string>(new IOException("probe"))); throw new Exception("probe failure lost"); }
        catch (IOException ex) when (ex.Message == "probe")
        {
            check(vm.CanReload && session.Running && first.Accepts(Session.Host), "M5 probe failure retains editor");
        }
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = Open(() => pending.Task);
        first.Receive("MAP_SAVE_BEGIN");
        pending.SetResult("2");
        await delayed;
        check(confirmations == 1 && session.Starts == 1 && vm.IsSaving && first.Accepts(Session.Host),
            "M5 save while awaiting probe blocks reload");
        first.Receive("MAP_SAVE_END");
        approve = true;
        await Open();
        int priorReleases = releases;
        oldMessage("obsolete");
        oldExit();
        check(confirmations == 2 && priorReleases == 1 && releases == 1 && session.Starts == 2 && session.Stopped == 1 &&
            !first.Accepts(Session.Host) && channel!.Accepts(Session.Host) && status.Length == 0, "M5 replace and ignore late exit");
        foreach (string clean in new[] { "0", "false" })
        {
            int starts = session.Starts;
            await Open(() => Task.FromResult(clean));
            check(session.Starts == starts + 1 && confirmations == 2, "M5 skip confirmation for " + clean);
        }
        var existing = channel!;
        int beforeProbe = session.Starts;
        approve = false;
        await Open(() => Task.FromResult("null"));
        check(confirmations == 3 && session.Starts == beforeProbe && releases == beforeProbe - 1 &&
            existing.Accepts(Session.Host) && ReferenceEquals(channel, existing), "M5 null probe must prompt before replacement");
        var exit = session.Exit!;
        channel!.Receive("MAP_SAVE_BEGIN");
        int stopped = session.Stopped;
        exit();
        exit();
        check(!vm.Running && vm.CanReload && !channel.Accepts(Session.Host) && status.Contains("保存进程异常退出") &&
            session.Stopped == stopped + 1 && releases == session.Starts, "M6 exit once and release");
        session.Fail = true;
        try { await Open(); throw new Exception("startup error lost"); }
        catch (IOException ex) when (ex.Message == "start")
        {
            check(!vm.Running && vm.CanReload && session.Stopped == session.Starts && releases == session.Starts,
                "M6 failed launch cleanup");
        }
        session.Fail = false;
        failShow = true;
        try { await Open(); throw new Exception("view error lost"); }
        catch (IOException ex) when (ex.Message == "view")
        {
            check(!channel.Accepts(Session.Host) && !vm.Running && vm.CanReload && releases == session.Starts,
                "M6 view failed cleanup");
        }
        failShow = false;
        session.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int displayed = shown;
        var late = Open();
        vm.Stop();
        int started = session.Starts;
        await Open();
        check(!vm.CanReload && session.Starts == started, "M6 no replacement until late launch resolves");
        session.Gate.SetResult();
        await late;
        vm.Stop();
        check(!vm.Running && shown == displayed && releases == started && session.Stopped == started && vm.CanReload,
            "M6 delayed process released");
        await Open();
        var stopProbe = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var checking = Open(() => stopProbe.Task);
        vm.Stop();
        stopProbe.SetResult("2");
        await checking;
        check(confirmations == 3 && !vm.Running && releases == session.Starts && session.Stopped == session.Starts &&
            vm.CanReload, "M5 stopped during probe");
    }
}
