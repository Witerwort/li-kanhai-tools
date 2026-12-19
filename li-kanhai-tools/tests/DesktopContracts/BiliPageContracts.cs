using LiKanhaiTools;

internal static class BiliPageContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        void Invalid(Action input)
        {
            try { input(); throw new Exception("B4 invalid setting accepted"); }
            catch (ArgumentException) { check(true, "B4 invalid setting rejected"); }
        }
        check(BiliInput.Number(" 520 ", "宽度", 520, 3840) == 520 &&
            BiliInput.Number("3840", "宽度", 520, 3840) == 3840, "B4 width endpoints");
        Invalid(() => BiliInput.Number("519", "宽度", 520, 3840));
        Invalid(() => BiliInput.Number("1441", "冷却", 1, 1440));
        Invalid(() => BiliInput.Number("999999999999", "兵力", 1, 100000));
        Invalid(() => BiliInput.Color("##12345", "颜色"));
        Invalid(() => BiliInput.Color("#AAGGFF", "颜色"));
        Invalid(() => BiliInput.Font("  "));
        check(BiliInput.Font(" 甲 ") == "甲" && BiliInput.Color(" #a0BCf9 ", "颜色") == "#a0BCf9",
            "B4 trimmed values");
        int settings = 11;
        try { settings = BiliInput.Commit(12, _ => throw new IOException("fixture-commit")); }
        catch (IOException error) when (error.Message == "fixture-commit") { }
        check(settings == 11 && BiliInput.Commit(12, _ => { }) == 12, "B4 write before apply");

        var vm = new BiliSession();
        var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0, stopped = 0;
        Task Start(long id, long version)
        {
            ++started;
            return started == 1 ? first.Task : Task.CompletedTask;
        }
        Task Stop() { ++stopped; return Task.CompletedTask; }
        check(!await vm.ConnectAsync(0, Start) && started == 0, "B1 no client for invalid ID");
        var old = vm.ConnectAsync(9, Start);
        long oldVersion = vm.Version;
        check(!await vm.ConnectAsync(9, Start) && started == 1 && !vm.CanConnect && vm.CanDisconnect,
            "B2 duplicate start");
        await vm.DisconnectAsync(Stop);
        check(await vm.ConnectAsync(9, Start), "B2 reconnect");
        first.SetException(new IOException("obsolete"));
        check(!await old && !vm.Current(oldVersion) && !vm.End(oldVersion) && vm.Current(vm.Version) &&
            started == 2 && stopped == 1, "B3 late failure cannot close reconnection");

        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        int executed = 0, committed = 0, published = 0;
        Task<CommandQueue.Outcome> Send(bool record = false) => vm.RunAsync(record, () => true,
            () => { Interlocked.Increment(ref executed); return result.Task; }, _ => Interlocked.Increment(ref committed), _ => Interlocked.Increment(ref published));
        var live = Send();
        var queued = Send();
        await vm.DisconnectAsync(Stop);
        await vm.ConnectAsync(9, Start);
        result.SetResult(123);
        check(await live == CommandQueue.Outcome.Completed && await queued == CommandQueue.Outcome.Stale &&
            (executed, committed, published) == (1, 1, 0), "B3 queued request follows source generation");

        foreach (bool failureAtCommit in new[] { true, false })
        {
            int writes = 0, commits = 0, shows = 0;
            try
            {
                await vm.RunAsync(false, () => true, () => Task.FromResult(++writes), _ =>
                {
                    ++commits;
                    if (failureAtCommit) throw new IOException("cooldown");
                }, _ => { ++shows; throw new IOException("display"); });
                throw new Exception("B6 missing failure");
            }
            catch (InvalidOperationException ex) when (ex.InnerException is IOException)
            {
                check(ex.Message.Contains("指令已执行") && writes == 1 && commits == 1 &&
                    shows == (failureAtCommit ? 0 : 1), "B6 no replay after committed failure");
            }
        }
        result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var game = Send();
        var record = Send(true);
        var backlog = Send(true);
        var closing = vm.CloseAsync(Stop);
        var again = vm.CloseAsync(Stop);
        check(ReferenceEquals(closing, again) && !closing.IsCompleted && stopped == 3 &&
            !vm.CanConnect && !vm.CanDisconnect && vm.Closed, "B5 single drain");
        result.SetResult(7);
        await Task.WhenAll(game, record, backlog, closing).WaitAsync(TimeSpan.FromSeconds(5));
        check(await backlog == CommandQueue.Outcome.Closed && await Send() == CommandQueue.Outcome.Closed &&
            !await vm.ConnectAsync(9, Start) && (executed, committed, published) == (3, 3, 0),
            "B5 queued cancelled and late overlay suppressed");

        var slow = new BiliSession();
        await slow.ConnectAsync(1, Start);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ending = slow.DisconnectAsync(() => gate.Task);
        var dispose = slow.CloseAsync(Stop);
        check(!dispose.IsCompleted && !ending.IsCompleted && !slow.CanConnect, "B5 stop in progress");
        gate.SetResult();
        await Task.WhenAll(ending, dispose).WaitAsync(TimeSpan.FromSeconds(5));
        check(stopped == 3 && slow.Closed, "B5 no double stop");
        var retry = new BiliSession();
        await retry.ConnectAsync(7, Start);
        long failedVersion = retry.Version;
        int stops = 0;
        Task Cleanup() => ++stops == 1 ? Task.FromException(new IOException("fixture-disconnect")) : Task.CompletedTask;
        try { await retry.DisconnectAsync(Cleanup); throw new Exception("Expected disconnect failure"); }
        catch (IOException ex) when (ex.Message == "fixture-disconnect") { }
        check(!retry.CanConnect && retry.CanDisconnect && !retry.Current(failedVersion) &&
            !await retry.ConnectAsync(8, Start), "B2 failed cleanup must block reconnect");
        await retry.DisconnectAsync(Cleanup);
        check(stops == 2 && retry.CanConnect && !retry.CanDisconnect && await retry.ConnectAsync(8, Start),
            "B2 cleanup retry enables reconnect");
        await retry.CloseAsync(Cleanup);
        var target = new BiliSession();
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        int gameWrites = 0, gameShown = 0, recordShown = 0;
        Task<CommandQueue.Outcome> TargetGame() => target.RunAsync(false, () => true,
            () => { Interlocked.Increment(ref gameWrites); return release.Task; }, _ => { },
            _ => Interlocked.Increment(ref gameShown));
        var pendingGame = TargetGame();
        var queuedGame = TargetGame();
        var pendingRecord = target.RunAsync(true, () => true, () => release.Task, _ => { },
            _ => Interlocked.Increment(ref recordShown));
        target.ChangeTarget(); // A → B
        target.ChangeTarget(); // B → A
        release.SetResult(4);
        await Task.WhenAll(pendingGame, queuedGame, pendingRecord).WaitAsync(TimeSpan.FromSeconds(5));
        check(await pendingGame == CommandQueue.Outcome.Completed && await queuedGame == CommandQueue.Outcome.Stale &&
            gameWrites == 1 && gameShown == 0, "B3 game A-B-A invalidates queued work and late display");
        check(await pendingRecord == CommandQueue.Outcome.Completed && recordShown == 1,
            "B3 game change leaves records valid");
        await target.CloseAsync(Stop);
        await RetryClose(check);
        Console.WriteLine("PASS B1–B6 isolated live-page contracts");
    }

    private static async Task RetryClose(Action<bool, string> check)
    {
        var session = new BiliSession();
        await session.ConnectAsync(7, (_, _) => Task.CompletedTask);
        long version = session.Version;
        int calls = 0;
        Task Stop() => ++calls == 1 ? Task.FromException(new IOException("stop")) : Task.CompletedTask;
        try { await session.CloseAsync(Stop); throw new Exception("missing stop failure"); }
        catch (IOException error) when (error.Message == "stop")
        {
            check(calls == 1 && session.Closed && !session.Current(version) && !session.CanConnect,
                "B5 failed close rejects stale callbacks");
        }
        var retry = session.CloseAsync(Stop);
        await retry;
        check(ReferenceEquals(retry, session.CloseAsync(Stop)) && calls == 2, "B5 one retry after failed close");
    }
}
