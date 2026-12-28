using LiKanhaiTools;

internal static class BiliDecisionContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        foreach (string stage in new[] { "show", "start", "ready" })
        {
            var trace = new List<string>();
            var injected = new IOException(stage);
            void Step(string name)
            {
                trace.Add(name);
                if (name == stage) throw injected;
            }
            Exception? failure = null;
            try { BiliViewModel.OpenOverlay(() => Step("show"), () => Step("start"), () => Step("release")); }
            catch (IOException error) { failure = error; }
            string expected = stage switch { "show" => "show release", "start" => "show start release", _ => "show start" };
            check(string.Join(" ", trace) == expected && ReferenceEquals(failure, stage == "ready" ? null : injected),
                "B6 overlay lifetime " + stage);
        }

        static bool Rejected(Func<int> parse)
        {
            try { parse(); return false; }
            catch (ArgumentException) { return true; }
        }
        (Func<string,int> Parse, int Min, int Max)[] ranges =
        [
            (v => BiliInput.Amount(v, "金钱"), 1, 100000), (BiliInput.Minutes, 0, 1440),
            (BiliInput.CooldownSeconds, 0, 86400),
            (BiliInput.Width, 520, 3840), (BiliInput.Height, 220, 2160),
            (BiliInput.HeaderSize, 8, 48), (BiliInput.ResultSize, 8, 64),
            (BiliInput.Rows, 1, 10), (BiliInput.TopGap, 0, 160), (BiliInput.LineGap, 0, 60)
        ];
        foreach (var (parse, min, max) in ranges)
        {
            check(parse($" {min} ") == min && parse(max.ToString()) == max, $"B6 endpoints {max}");
            check(Rejected(() => parse((min - 1).ToString())) && Rejected(() => parse((max + 1).ToString()))
                && Rejected(() => parse("1.2")), $"B6 reject out of range {max}");
        }
        check(BiliInput.Capacity(2, 1) == 2 && BiliInput.Capacity(10, 2) == 20 &&
            BiliInput.Capacity(0, 2) == 1 && BiliInput.Capacity(11, 2) == 20, "B6 result slots");

        var session = new BiliSession();
        var model = new BiliDecisions(session);
        var deadlines = new Dictionary<string,double> { ["gold:2"] = 100 };
        int writes = 0;
        int Persist(bool reset, bool enabled, bool fail) => model.Persist(enabled, reset, () => deadlines,
            items => items.Count, _ =>
            {
                writes++;
                if (fail) throw new IOException("write failed");
            });
        try { Persist(true, true, true); throw new Exception("missing error"); }
        catch (IOException error) when (error.Message == "write failed") { }
        check(writes == 1 && deadlines.Count == 1 && model.CanApply(0), "B4 failed reset preserves revision");
        check(Persist(false, true, false) == 1 && !model.CanApply(0) && model.CanApply(1),
            "B4 successful change invalidates old editor");
        check(Persist(false, false, false) == 0 && Persist(true, true, false) == 0 && writes == 4 &&
            deadlines.Count == 1 && model.SettingsVersion == 3, "B4 clear candidate only on disable/reset");
        var output = new List<string>();
        var logs = new List<string>();
        int calls = 0, commits = 0;
        var pending = new TaskCompletionSource<(string, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task Dispatch(bool record = false, int? pid = 7, bool failSave = false) =>
            model.DispatchAsync([new BiliAction(record, "目标", _ => { calls++; return pending.Task; })], pid,
                () => { commits++; if (failSave) throw new IOException("cooldown-failed"); },
                (text, isRecord) => output.Add($"{isRecord}/{text}"), output.Add, output.Add,
                (feature, detail, error) => logs.Add($"{error}/{feature}/{detail}"));
        await Dispatch(pid: null);
        check(calls == 0 && output.Single().Contains("未连接") && logs.Count > 0, "B1 missing game");
        output.Clear();
        var recordRequest = Dispatch(true, null);
        session.ChangeTarget();
        pending.SetResult(("record", false));
        await recordRequest;
        check(output.SequenceEqual(["True/record"]) && commits == 0 && calls == 1, "B1 record independent");
        output.Clear();
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Dispatch();
        var next = Dispatch();
        session.ChangeTarget();
        session.ChangeTarget();
        output.Add("new");
        pending.SetResult(("late", true));
        await Task.WhenAll(first, next).WaitAsync(TimeSpan.FromSeconds(5));
        check(calls == 2 && commits == 1 && output.SequenceEqual(["new"]), "B2 obsolete queued notice");
        output.Clear();
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = Dispatch(true);
        model.ChangeSettings();
        pending.SetException(new IOException("old DB"));
        await stale;
        check(output.Count == 0 && calls == 3, "B2 changed settings ignore failed record");
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await session.ConnectAsync(1, (_, _) => Task.CompletedTask);
        var disconnected = Dispatch();
        await session.DisconnectAsync(() => Task.CompletedTask);
        pending.SetResult(("old", false));
        await disconnected;
        check(output.Count == 0 && calls == 4, "B2 disconnected session");
        logs.Clear();
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.SetResult(("committed", true));
        await Dispatch(failSave: true);
        check(calls == 5 && commits == 2 && output.Contains("False/committed") &&
            output.Any(t => t.Contains("cooldown-failed")) && logs.Any(t => t.Contains("cooldown-failed")),
            "B3 committed resource not retried");
        output.Clear();
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = Enumerable.Range(0, 65).Select(_ => Dispatch(true)).ToList();
        await Dispatch(true).WaitAsync(TimeSpan.FromSeconds(3));
        check(calls == 6 && output.Single().Contains("排队已满"), "B1 64 waiting record limit");
        model.ChangeSettings();
        pending.SetResult(("old DB", true));
        await Task.WhenAll(queue).WaitAsync(TimeSpan.FromSeconds(5));
        check(output.Count == 1 && calls == 6 && commits == 2, "B2 obsolete records cannot write or publish");
        output.Clear();
        int starts = 0;
        var gate = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task SelfCheck() => model.CheckAsync(() => { starts++; return gate.Task; }, output.Add,
            ex => output.Add(ex.Message));
        var running = SelfCheck();
        await SelfCheck().WaitAsync(TimeSpan.FromSeconds(3));
        check(starts == 1 && model.IsChecking, "B5 single check");
        model.ChangeSettings();
        gate.SetResult("old");
        await running;
        check(!model.IsChecking && output.Count == 0, "B5 ignore old check after setting change");
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = SelfCheck();
        session.ChangeTarget();
        gate.SetException(new IOException("stale"));
        await running;
        check(!model.IsChecking && output.Count == 0 && starts == 2, "B5 ignore old check failure after target change");
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        running = SelfCheck();
        await session.CloseAsync(() => Task.CompletedTask);
        gate.SetException(new IOException("closed"));
        await running;
        await SelfCheck();
        check(!model.IsChecking && output.Count == 0 && starts == 3, "B5 no check after close");
        Console.WriteLine("PASS B1-B6 command decisions");
    }
}
