using LiKanhaiTools;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

public sealed class RecordReadFixture
{
    private sealed class Summary(RecordReadFixture owner) : IRecordSummaryReader
    {
        public async Task<SummarySnapshot> ReadAsync(string database, string? selected, bool reload,
            CancellationToken cancellation)
        {
            owner.Summaries++;
            owner.Last = (database, selected, reload);
            await owner.BeforeSummary;
            var first = new RecordCampaign(1, "测试局", null);
            var second = new RecordCampaign(2, "第二局", null);
            var campaign = selected == "第二局" ? second : first;
            return new SummarySnapshot(reload ? (owner.Mode == "switch" ? [first, second] : [first]) : null, new RecordSummary(campaign, 1, 1, 2, 2, 3, 4, 5, 6));
        }
    }

    internal readonly RecordViewModel Vm;
    public object Model => Vm;
    public readonly MutationFixture Actions = new();
    public Task BeforeSummary = Task.CompletedTask;
    public Task BeforeDetail = Task.CompletedTask;
    public string Mode = "";
    public int Summaries, Details;
    public (string Database, string? Campaign, bool Reload) Last;
    public Task SimulateCapture(bool running, Task delay, Func<bool> visible, Action refreshed) =>
        Vm.CaptureChangedAsync(running, true, () => delay, visible, () => { refreshed(); return Task.CompletedTask; });

    public bool SecondAllowed => Vm.Requests.CanModify("A.db", "第二局");
    public bool Allowed => Vm.Requests.CanModify("A.db", "测试局");
    public RecordReadFixture() => Vm = new(new Summary(this), ReadAsync);
    internal RecordReadFixture(RecordViewModel.PageReader page, Func<string, string?> revision) =>
        Vm = new(new Summary(this), ReadAsync, page, revision);

    internal static (Dictionary<string, RecordTable>, Dictionary<string, RecordTable>, string) Tables(string mode = "")
    {
        string[] pages = ["势力概况", "武将势力", "武将战绩", "战绩明细", "下城记录", "城市概况", "城市关隘伤害"];
        string[] battles = ["单挑", "抓捕", "攻城", "攻城伤害", "武将战绩"];
        RecordTable Make(string name)
        {
            object key = name == "攻城伤害" ? new RecordDamageKey("时间", 31) : 45L;
            return new RecordTable(["名称"], [new RecordFilterSpec(0, RecordFilterKind.Text, "名称")],
                Enumerable.Range(1, 51).Select(i => new RecordRow(key)
                {
                    Texts = [$"第{i:D2}行"], Numbers = [i]
                }).ToArray());
        }
        var queries = pages.ToDictionary(name => name, Make);
        var tables = battles.ToDictionary(name => name, Make);
        if (mode == "empty") return ([], [], "空");
        if (mode == "missing") queries.Remove("战绩明细");
        if (mode == "partial") tables["单挑"] = new RecordTable(["提示"], [], [new RecordRow { Texts = ["部分失败"] }]);
        if (mode == "flag") queries["武将势力"] = new RecordTable(["名称"], [], []) { ReadFailed = true };
        if (mode == "extra") queries["未知"] = Make("未知");
        return (queries, tables, mode);
    }

    private async Task<(Dictionary<string, RecordTable>, Dictionary<string, RecordTable>, string)>
        ReadAsync(string database, string campaign)
    {
        Details++;
        await BeforeDetail;
        if (Mode == "fail") throw new IOException("明细中断");
        if (Mode == "invalid") throw new InvalidOperationException("数据不可用");
        return Tables(Mode);
    }
}

internal static class RecordReadContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        await VisiblePage(check);
        var switched = new RecordReadFixture();
        string selectedCampaign = "测试局";
        var visible = new HashSet<(bool, string)>();
        Task<bool> ReadSelected() => switched.Vm.RefreshAsync(() => ("A.db", selectedCampaign), false,
            _ => { }, (battle, page, _) => visible.Add((battle, page)), _ => { }, _ => { }, visible.Clear);
        check(await ReadSelected() && visible.Count == 12, "R2 initial tables");
        selectedCampaign = "第二局";
        switched.Vm.InvalidateCampaign();
        switched.Mode = "fail";
        check(!await ReadSelected() && visible.Count == 0 && !switched.SecondAllowed, "R2 switch clears old tables");
        switched.Mode = "";
        check(await ReadSelected() && visible.Count == 12 && switched.SecondAllowed, "R2 switch retry");

        var mismatch = new RecordReadFixture();
        int summaries = 0;
        mismatch.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(mismatch.Vm.Summary) && mismatch.Vm.Summary.Length != 0) summaries++;
        };
        string failure = "";
        bool accepted = await mismatch.Vm.RefreshAsync(() => ("A.db", "第二局"), true,
            _ => summaries++, (_, _, _) => summaries++, _ => { }, text => failure = text);
        check(!accepted && summaries == 0 && mismatch.Vm.Summary == "" && mismatch.Details == 0 &&
            failure.Contains("存档列表不符") && !mismatch.SecondAllowed, "R2 inconsistent summary never published");
        var damage = new RecordDamageKey("时间", 31);
        foreach (bool battle in new[] {false, true})
        {
            string events = battle ? "攻城" : "战绩明细";
            string harm = battle ? "攻城伤害" : "城市关隘伤害";
            check(RecordPages.CanDelete(battle, events) && RecordPages.CanDelete(battle, harm) &&
                RecordPages.Deletion(battle, events, 8L) is { Kind: RecordChange.Events, Ids: [8] } &&
                RecordPages.Deletion(battle, harm, damage) is { Kind: RecordChange.Damage, Damage: var key } &&
                key == damage, "R3 supported keys " + battle);
            check(!RecordPages.CanDelete(!battle, events) && !RecordPages.CanDelete(!battle, harm) &&
                RecordPages.Deletion(battle, events, damage) == null && RecordPages.Deletion(battle, harm, 31L) == null &&
                RecordPages.Deletion(battle, harm, damage with { ObservedAt = " " }) == null &&
                RecordPages.Deletion(battle, "武将战绩", 8L) == null && RecordPages.Deletion(battle, "未知", 8L) == null,
                "R3 never broaden deletion " + battle);
        }

        foreach (string mode in new[] { "", "partial", "flag", "fail", "invalid", "empty", "missing", "extra",
            "bind-error", "bind-swap", "summary-swap", "close", "stale-error", "summary-error" })
        {
            var f = new RecordReadFixture { Mode = mode };
            string db = "A.db";
            var calls = new List<string>();
            var busy = new List<bool>();
            string message = "";
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (mode is "close" or "stale-error") f.BeforeDetail = gate.Task;
            if (mode == "summary-error") f.BeforeSummary = Task.FromException(
                new RecordReadException(RecordReadError.Busy, "暂时占用"));
            var operation = f.Vm.RefreshAsync(() => (db, "测试局"), true, summary =>
            {
                calls.Add(summary.Summary.Campaign.Name);
                if (mode == "summary-swap") db = "B.db";
            }, (battle, name, _) =>
            {
                calls.Add($"{battle}:{name}");
                if (mode == "bind-swap") db = "B.db";
                if (mode == "bind-error") throw new InvalidOperationException("绑定错误");
            }, busy.Add, value => message = value);
            if (mode == "close")
            {
                await f.Vm.CloseAsync(() => {}, () => Task.CompletedTask);
                gate.SetResult();
            }
            if (mode == "stale-error")
            {
                f.Vm.Requests.Invalidate();
                gate.SetException(new IOException("过期"));
            }
            bool success = await operation;
            check(success == (mode == "") && f.Allowed == success && busy.First() &&
                (mode == "close" || !busy.Last()), "R1 R2 authorization and busy " + mode);
            if (mode is "" or "partial" or "flag")
                check(calls.Count == 13 && calls[0] == "测试局" && calls.Distinct().Count() == 13 &&
                    f.Last == ("A.db", "测试局", true), "R1 bind full tables " + mode);
            if (mode is "empty" or "missing" or "extra") check(calls.Count == 1, "R2 no partial bind " + mode);
            if (mode is "partial" or "flag" or "invalid" or "fail" or "bind-error" or "missing")
                check(message.Contains("读取明细失败"), "R5 detail status " + mode);
            if (mode == "bind-swap") check(calls.Count == 2, "R2 changed while binding");
            if (mode == "summary-swap") check(f.Details == 0, "R2 stale summary");
            if (mode == "summary-error") check(message == "暂时占用" && f.Details == 0, "R5 summary error");
            if (mode == "stale-error") check(!message.Contains("过期"), "R2 late error");
        }

        var concurrent = new RecordReadFixture();
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        concurrent.BeforeDetail = held.Task;
        int binds = 0;
        var activity = new List<bool>();
        Task<bool> Read() => concurrent.Vm.RefreshAsync(() => ("A.db", "测试局"), false,
            _ => {}, (_, _, _) => binds++, activity.Add, _ => {});
        var older = Read();
        concurrent.BeforeDetail = Task.CompletedTask;
        check(!concurrent.Allowed && await Read() && concurrent.Allowed && binds == 12, "R1 newer read wins");
        held.SetResult();
        check(!await older && concurrent.Allowed && binds == 12 && activity.SequenceEqual([true, true, false]),
            "R2 stale completion cannot revoke newer read");
        using (var lease = concurrent.Vm.Requests.TryReserve("A.db", "测试局")!)
        {
            await lease.CommitAsync(async () =>
            {
                check(!await Read() && concurrent.Summaries == 2, "R6 no read inside write");
                return true;
            });
        }

        await CaptureVersions(check);
        await CaptureTargets(check);
        foreach (string mode in new[] { "normal", "stop", "restart", "close", "path", "campaign", "hidden", "unload" })
        {
            var vm = new RecordReadFixture().Vm;
            int refreshes = 0;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task Run(bool running, Task wait) => vm.CaptureChangedAsync(running, true, () => wait, () => mode != "hidden",
                () => { refreshes++; return Task.CompletedTask; });
            var old = Run(true, gate.Task);
            await Run(true, Task.CompletedTask);
            check(refreshes == 0 && !old.IsCompleted, "R4 no duplicate delay " + mode);
            if (mode is "stop" or "restart") await Run(false, Task.CompletedTask);
            if (mode == "restart") await Run(true, Task.CompletedTask);
            if (mode == "close") await vm.CloseAsync(() => {}, () => Task.CompletedTask);
            if (mode == "path") vm.Requests.Invalidate();
            if (mode == "campaign") vm.CampaignEdited();
            if (mode == "unload") vm.StopPolling();
            gate.SetResult();
            await old;
            check(refreshes == (mode is "normal" or "restart" ? 1 : 0), "R4 capture generation " + mode);
        }
    }

    private static async Task VisiblePage(Action<bool, string> check)
    {
        int reads = 0;
        string? stamp = "v1";
        long campaignId = 1;
        var visible = new List<(bool, string)>();
        var f = new RecordReadFixture((_, _, battle, name) =>
        {
            reads++;
            var (queries, battles, note) = RecordReadFixture.Tables();
            var single = (battle ? battles : queries)[name];
            single.CampaignId = campaignId;
            queries.Clear();
            battles.Clear();
            (battle ? battles : queries)[name] = single;
            return Task.FromResult((queries, battles, note));
        }, _ => stamp);
        Task<bool> Load(bool battle = false, string page = "武将战绩", bool automatic = true) =>
            f.Vm.RefreshAsync(() => ("A.db", "测试局"), false, _ => { },
                (category, name, _) => visible.Add((category, name)), _ => { }, _ => { },
                visible.Clear, battle, page, automatic);
        check(await Load() && visible.SequenceEqual([(false, "武将战绩")]) && reads == 1 &&
            f.Details == 0, "F03 visible page only");
        await Load();
        check(reads == 1 && f.Summaries == 1, "F03 unchanged auto refresh skips summary and detail");
        check(await Load(true) && visible.Last() == (true, "武将战绩") && reads == 2,
            "F03 same caption across tabs loads correct category");
        check(await Load(true, "抓捕") && reads == 3, "F03 page switch invalidates prior selection");
        stamp = "v2";
        check(await Load(true, "抓捕") && reads == 4, "F03 revision change re-reads selected page");
        check(await Load(true, "抓捕", false) && reads == 5, "F03 manual refresh bypasses automatic skip");
        stamp = null;
        check(await Load() && await Load() && reads == 7, "F03 uncertain revision never suppresses reads");
        campaignId = 2;
        int count = visible.Count;
        check(!await Load() && count == visible.Count && !f.Allowed, "F03 reject stale campaign before display");
        check(new RecordCaptureInput(" g ", " d ", " c ", true, true).Normalize().FullSnapshots,
            "F03 capture settings keep debug opt-in");
    }

    private static async Task CaptureTargets(Action<bool, string> check)
    {
        foreach (string mode in new[] { "stable", "target", "campaign", "return", "close" })
        {
            var vm = new RecordReadFixture().Vm;
            var input = new RecordCaptureInput(" game ", " db ", " name ", true);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool? currentAfter = null;
            var task = vm.StartCaptureCheckedAsync(input, async (actual, current) =>
            {
                check(actual == new RecordCaptureInput("game", "db", "name", true) && current(), "current target " + mode);
                await gate.Task;
                currentAfter = current();
            }, _ => throw new Exception("unexpected status"));
            if (mode == "campaign") vm.CampaignEdited();
            if (mode is "target" or "return") vm.CaptureTargetChanged();
            if (mode == "return") vm.CaptureTargetChanged();
            var closing = mode == "close" ? vm.CloseAsync(() => {}, () => Task.CompletedTask) : Task.CompletedTask;
            gate.SetResult();
            await Task.WhenAll(task, closing);
            check(currentAfter == (mode == "stable"), "capture freshness " + mode);
        }
    }

    private static async Task CaptureVersions(Action<bool, string> check)
    {
        var vm = new RecordReadFixture().Vm;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<long>();
        int delays = 0;
        Task Notify(long version, bool running, Task wait) =>
            vm.CaptureSnapshotChangedAsync(version, running, true, () => { delays++; return wait; },
                () => true, () => { calls.Add(version); return Task.CompletedTask; });
        var first = Notify(1, true, gate.Task);
        var second = Notify(2, true, gate.Task);
        check(!first.IsCompleted && !second.IsCompleted && delays == 2, "R4 new run before old stop arrives");
        await Notify(1, false, Task.CompletedTask);
        await Notify(2, true, Task.CompletedTask);
        check(calls.Count == 0 && delays == 2, "R4 stale stop and heartbeat ignored");
        gate.SetResult();
        await Task.WhenAll(first, second);
        check(calls.SequenceEqual([2L]), "R4 only current first refresh");
        await Notify(2, false, Task.CompletedTask);
        await Notify(3, true, Task.CompletedTask);
        await Notify(2, true, Task.CompletedTask);
        check(calls.SequenceEqual([2L, 3L]) && delays == 3, "R4 restart and late older running");
    }
}

