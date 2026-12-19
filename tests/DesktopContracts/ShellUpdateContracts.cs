using LiKanhaiTools;

internal static class ShellUpdateContracts
{
    private static async Task VerifyPartialClose(Action<bool, string> check)
    {
        bool record = true, bili = true;
        int recordStops = 0, biliStops = 0;
        var error = new IOException("disconnect");
        Task Stop() => ShellViewModel.CleanupProgramsAsync(
            () => record ? () => { recordStops++; return Task.CompletedTask; } : null,
            () => bili ? () => ++biliStops == 1 ? Task.FromException(error) : Task.CompletedTask : null,
            _ => { }, () => record = false, () => bili = false);
        try { await Stop(); throw new Exception("missing disconnect failure"); }
        catch (IOException caught) when (ReferenceEquals(caught, error)) { }
        check(!record && bili && recordStops == 1 && biliStops == 1, "U7 clear only closed page");
        await Stop();
        check(!record && !bili && recordStops == 1 && biliStops == 2, "U7 retry only open page");
    }
    private static async Task ClosingMap(Action<bool, string> check, string phase)
    {
        const string begin = "MAP_SAVE_BEGIN", end = "MAP_SAVE_END";
        var vm = new ShellViewModel();
        var channel = new MapChannel(new Uri("http://127.0.0.1:19171/"));
        var pause = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int discarded = 0, cleaned = 0, sent = 0, released = 0;
        var update = new ShellUpdate("test", false, () => { }, (_, _) => Task.FromResult("job"), _ => discarded++);
        check(await vm.CheckUpdatesAsync(true, () => Task.FromResult<ShellUpdate?>(update), _ => ShellUpdateChoice.Install)
            && await vm.DownloadUpdateAsync(false, () => false, error => throw new Exception(error)), $"U7 prepare {phase}");
        CloseState Read() => new(MapBusy: channel.Saving);
        void Block(bool blocked) => channel.BlockNewSaves = blocked;
        void Send(string job)
        {
            if (released != 1 || !channel.BlockNewSaves || job != "job") throw new InvalidOperationException("unexpected handoff");
            sent++;
            if (phase == "helper") throw new IOException("helper");
        }
        check(vm.CanStartClose(Read(), () => phase != "confirm" || channel.Receive(begin)), $"U7 confirm {phase}");
        void ReleaseMap()
        {
            if (!channel.BlockNewSaves || channel.Saving) throw new Exception("unsafe release");
            released++;
            if (phase == "release") throw new IOException("release");
        }
        int prompts = 0;
        Task<bool> ConfirmMap()
        {
            if (!channel.BlockNewSaves || released != 0) throw new Exception("invalid map confirmation order");
            prompts++;
            return Task.FromResult(phase != "discard-cancel");
        }
        var closing = vm.CloseWhenReadyAsync(Read, () => { cleaned++; return pause.Task; }, Send, Block, ReleaseMap, ConfirmMap);
        if (phase != "confirm")
        {
            check(!closing.IsCompleted && !vm.CanStartClose(Read(), () => true) && !channel.BlockNewSaves,
                $"U7 waiting {phase}");
            if (phase is "saving" or "ended") check(channel.Receive(begin) && channel.Saving, $"U7 begin {phase}");
            if (phase == "ended") check(channel.Receive(end) && !channel.Saving, "U7 save finished");
        }
        if (phase == "cleanup") pause.SetException(new IOException("cleanup"));
        else pause.SetResult();
        bool success = phase == "ended";
        check(await closing == success && cleaned == (phase == "confirm" ? 0 : 1)
            && sent == (phase is "ended" or "helper" ? 1 : 0) && discarded == (success ? 0 : 1),
            $"U7 close result {phase}");
        check(prompts == (phase is "ended" or "release" or "helper" or "discard-cancel" ? 1 : 0), $"U7 map confirmation {phase}");
        check(released == (phase is "ended" or "release" or "helper" ? 1 : 0), $"U7 release map {phase}");
        if (success)
        {
            check(channel.BlockNewSaves && !channel.Receive(begin) && !channel.Saving && channel.Receive(end),
                "U7 late save refused through final close");
            return;
        }
        check(!channel.BlockNewSaves && channel.Receive(end) && channel.Receive(begin) && channel.Saving &&
            channel.Receive(end), $"U7 unlock {phase}");
        int before = sent;
        check(vm.CanStartClose(Read(), () => true) &&
            await vm.CloseWhenReadyAsync(Read, () => Task.CompletedTask, Send, Block) &&
            sent == before && discarded == 1, $"U7 retry without stale job {phase}");
    }

    public static async Task Run(Action<bool, string> check)
    {
        await VerifyPartialClose(check);
        foreach (var phase in new[] { "confirm", "saving", "ended", "cleanup", "discard-cancel", "release", "helper" })
            await ClosingMap(check, phase);
        const string version = "2.0-fixture";
        var vm = new ShellViewModel();
        int prompted = 0, ignored = 0, prepared = 0, handed = 0;
        var errors = new List<string>();
        var discarded = new List<string>();
        var progressReports = new List<IProgress<int>>();
        var requests = new Queue<TaskCompletionSource<string>>();
        ShellUpdate Release(bool hidden = false) => new(version, hidden, () => ignored++, (progress, token) =>
        {
            prepared++;
            progressReports.Add(progress);
            return requests.Dequeue().Task;
        }, discarded.Add);
        Task<bool> Offer(ShellUpdateChoice choice = ShellUpdateChoice.Later, bool manual = true, bool hidden = false) =>
            vm.CheckUpdatesAsync(manual, () => Task.FromResult<ShellUpdate?>(Release(hidden)),
                name => { if (name != version) throw new Exception("wrong release"); prompted++; return choice; });
        Task<bool> Start(bool saving = false, bool occupied = false) =>
            vm.DownloadUpdateAsync(saving, () => occupied, errors.Add);
        TaskCompletionSource<string> Hold()
        {
            var request = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            requests.Enqueue(request);
            return request;
        }
        void Handoff(string job)
        {
            if (job != "job") throw new Exception("wrong job");
            handed++;
        }
        check(!await vm.CheckUpdatesAsync(true, () => Task.FromResult<ShellUpdate?>(null), _ => throw new Exception()) &&
            !vm.CanInstall && !vm.IsChecking, "U1 no release");
        check(!await Offer(ShellUpdateChoice.Install, false, true) && prompted == 0 && !vm.CanInstall,
            "U2 automatic ignore");
        check(!await Offer(ShellUpdateChoice.Later, true, true) && prompted == 1 && vm.CanInstall,
            "U2 manual bypass ignore");
        check(!await Offer(ShellUpdateChoice.Ignore) && ignored == 1 && !vm.CanInstall, "U3 ignore");
        check(await Offer(ShellUpdateChoice.Install), "U3 accept");
        check(!await Start(true) && prepared == 0, "U4 saving");
        check(!await Start(false, true) && prepared == 0 && errors.Count == 1 && !vm.IsDownloading,
            "U4 game running");
        var first = Hold();
        var downloading = Start();
        check(vm.IsDownloading && !await Start() && prepared == 1, "U6 duplicate download");
        int before = prompted;
        check(!await Offer() && prompted == before, "U6 query while preparing");
        check(vm.CancelDownload(), "U5 cancel registered");
        first.SetResult("obsolete");
        check(!await downloading && !vm.IsDownloading && vm.UpdateHint.Contains("取消"), "U5 cancel beats late success");
        check(discarded.SequenceEqual(["obsolete"]), "U5 register canceled job once");
        var second = Hold();
        var retry = Start();
        string activeHint = vm.UpdateHint;
        progressReports[0].Report(79);
        await Task.Delay(50);
        check(vm.UpdateHint == activeHint, "U5 old progress must not overwrite new attempt");
        second.SetException(new IOException("offline-test"));
        check(!await retry && errors.Last().Contains("offline-test") && !vm.IsDownloading, "U5 retry error");
        var third = Hold();
        var success = Start();
        third.SetResult("job");
        check(await success, "U7 prepared");
        check(!vm.CanStartClose(default, () => false), "U7 draft refuses close");
        check(vm.CanStartClose(default, () => true) && await vm.CloseProgramsAsync(() => Task.CompletedTask, Handoff)
            && handed == 0, "U7 ordinary close must not inherit refused job");

        vm = new ShellViewModel();
        await Offer();
        var fourth = Hold();
        var confirmed = Start();
        fourth.SetResult("job");
        check(await confirmed && vm.CanStartClose(default, () => true), "U7 ready for cleanup");
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var close = vm.CloseProgramsAsync(() => cleanup.Task, Handoff);
        check(!close.IsCompleted && handed == 0, "U7 cleanup before helper");
        cleanup.SetResult();
        check(await close && handed == 1, "U7 handoff once");

        vm = new ShellViewModel();
        await Offer();
        var fifth = Hold();
        var failed = Start();
        fifth.SetResult("job");
        check(await failed && vm.CanStartClose(default, () => true) &&
            !await vm.CloseProgramsAsync(() => Task.FromException(new IOException("fixture-cleanup")), Handoff)
            && handed == 1 && vm.Notice.Contains("fixture-cleanup"), "U7 failed cleanup no handoff");
        check(vm.CanStartClose(default, () => true) && await vm.CloseProgramsAsync(() => Task.CompletedTask, Handoff)
            && handed == 1, "U7 retry ordinary cleanup no stale job");

        vm = new ShellViewModel();
        await Offer();
        var sixth = Hold();
        var helperFailure = Start();
        sixth.SetResult("job");
        check(await helperFailure && vm.CanStartClose(default, () => true) &&
            !await vm.CloseProgramsAsync(() => Task.CompletedTask, _ => throw new IOException("helper-failure"))
            && vm.Notice.Contains("helper-failure"), "U7 helper failure recoverable");
        check(vm.CanStartClose(default, () => true) && await vm.CloseProgramsAsync(() => Task.CompletedTask, Handoff)
            && handed == 1, "U7 no duplicate helper on ordinary retry");

        vm = new ShellViewModel();
        Task<bool>? interrupted = null;
        var lateInstall = await vm.CheckUpdatesAsync(true, () => Task.FromResult<ShellUpdate?>(Release()), _ =>
        {
            interrupted = vm.CloseProgramsAsync(() => Task.CompletedTask, Handoff);
            return ShellUpdateChoice.Install;
        });
        check(interrupted is not null && await interrupted && !lateInstall && !vm.CanInstall,
            "U6 discard stale install selection after close");

        vm = new ShellViewModel();
        var nested = new TaskCompletionSource<ShellUpdate?>();
        var arriving = vm.CheckUpdatesAsync(true, () => nested.Task, _ => { prompted++; return ShellUpdateChoice.Install; });
        int beforeNested = prompted;
        bool permit = vm.CanStartClose(default, () => { nested.SetResult(Release()); return false; });
        check(!permit && !await arriving && prompted == beforeNested && !vm.IsChecking,
            "U6 stale update during discard prompt");
        check(!await Offer() && prompted == beforeNested + 1 && vm.CanInstall, "U6 recheck after declined exit");

        check(discarded.SequenceEqual(["obsolete", "job", "job", "job"]),
            "U7 discard declined, cleanup-failed and handoff-failed jobs only");
        foreach (bool fault in new[] { false, true })
        {
            vm = new ShellViewModel();
            var pending = new TaskCompletionSource<ShellUpdate?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var slow = vm.CheckUpdatesAsync(true, () => pending.Task, _ => { prompted++; return ShellUpdateChoice.Install; });
            int count = prompted;
            check(vm.IsChecking && !await Offer() && prompted == count, "U6 duplicate check");
            check(vm.CanStartClose(default, () => true) && await vm.CloseProgramsAsync(() => Task.CompletedTask, Handoff),
                "U6 close during check");
            string oldHint = vm.UpdateHint, oldNotice = vm.Notice;
            if (fault) pending.SetException(new IOException("late"));
            else pending.SetResult(Release());
            check(!await slow && prompted == count && !vm.CanInstall && vm.UpdateHint == oldHint &&
                vm.Notice == oldNotice && handed == 1, $"U6 stale query fault={fault}");
        }
    }
}
