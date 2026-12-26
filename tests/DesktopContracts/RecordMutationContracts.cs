using LiKanhaiTools;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

// The WPF runner consumes this fixture without needing access to internal application types.
public sealed class MutationFixture
{
    internal readonly RecordViewModel Vm;
    internal readonly IRecordActions Commands;
    public object Model => Vm;
    public object Actions => Commands;
    public int Writes, Reads, Audits;
    public bool FailTables;
    public bool ProvideBackupList;
    public Task Write = Task.CompletedTask, Audit = Task.CompletedTask;
    public string Target = "";

    public MutationFixture()
    {
        var fake = new Fake(this);
        Commands = fake;
        Vm = new(fake, (_, _) => FailTables ? throw new IOException("明细中断") :
            Task.FromResult(RecordReadFixture.Tables()));
    }

    public void Read() => Vm.Requests.Complete(Vm.Requests.Begin("A.db"), "测试局");

    private sealed class Fake(MutationFixture f) : IRecordActions, IRecordSummaryReader
    {
        public Task<SummarySnapshot> ReadAsync(string database, string? selected, bool reload, CancellationToken cancellation)
        {
            f.Reads++;
            return Task.FromResult(new SummarySnapshot(null, new RecordSummary(new RecordCampaign(1, "测试局", null),
                0, 0, 0, 0, 0, 0, 0, 0)));
        }

        private async Task<RecordDeleteResult> Delete(string target)
        {
            f.Writes++;
            f.Target = target;
            await f.Write;
            return new(2, 3, "copy.bak");
        }

        public Task<RecordDeleteResult> DeleteEventsAsync(string database, IReadOnlyList<long> ids) =>
            Delete($"events:{database}:{string.Join(",", ids)}");
        public Task<RecordDeleteResult> DeleteDamageAsync(string database, RecordDamageKey key) =>
            Delete($"damage:{database}:{key.ObservedAt}:{key.CityId}");
        public Task<RecordDeleteResult> DeleteCampaignAsync(string database, string name) =>
            Delete($"campaign:{database}:{name}");
        public Task ExportAsync(string database, string campaign, string output) => throw new NotSupportedException();
        public async Task<string> CompactAsync(string database, string campaign, long id)
        {
            await Delete($"compact:{database}:{campaign}:{id}");
            return "已备份";
        }

        public Task<IReadOnlyList<RecordBackupInfo>> BackupsAsync(string database) =>
            Task.FromResult<IReadOnlyList<RecordBackupInfo>>(f.ProvideBackupList
                ? [new("automatic.sqlite3", 2048, DateTime.UnixEpoch, false), new("compact.bak", 4096, DateTime.UnixEpoch, true)]
                : []);

        public Task DeleteBackupAsync(string database, string path) => Delete($"backup:{database}:{path}");

        public async Task<RecordRepairResult> RepairAsync(string database, string campaign)
        {
            f.Writes++;
            f.Target = $"repair:{database}:{campaign}";
            await f.Write;
            return new(1, 2, 3, 4, "copy.bak");
        }

        public async Task<RecordAuditResult> AuditAsync(string database, string campaign)
        {
            f.Audits++;
            await f.Audit;
            return new(campaign, [], new Dictionary<string, long> { ["攻城"] = 7 });
        }
    }
}

internal static class RecordMutationContracts
{
    private static async Task CampaignGuard(Action<bool, string> check)
    {
        var f = new MutationFixture();
        int prompts = 0, refreshes = 0;
        string status = "";
        f.Read();
        Task Submit(Func<bool>? stopped, Func<bool>? answer = null) =>
            f.Vm.MutateAsync(new(RecordChange.Campaign), f.Commands, () => ("A.db", "测试局"),
                (_, _) => { prompts++; return answer?.Invoke() ?? true; },
                _ => { refreshes++; return Task.FromResult(true); }, s => status = s, stopped);
        await Submit(() => false);
        check(prompts == 0 && f.Writes == 0 && refreshes == 0 && status.Contains("请先停止记录") &&
            status.Contains("删除整局"), $"active delete prompts={prompts} writes={f.Writes} reads={refreshes} status={status}");
        await Submit(null);
        var stopGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = f.Vm.ChangeCaptureAsync(() => stopGate.Task);
        await Submit(() => true);
        stopGate.SetResult();
        await stopping;
        check(prompts == 0 && f.Writes == 0, "campaign delete accepted unknown state or unfinished stop");
        int starts = 0;
        void Reenter()
        {
            Task Start() { starts++; return Task.CompletedTask; }
            var a = f.Vm.ChangeCaptureAsync(Start);
            var b = f.Vm.StartCaptureAsync(new("demo.exe", "A.db", "测试局", false), _ => Start(), _ => { });
            check(a.IsCompletedSuccessfully && b.IsCompletedSuccessfully && starts == 0 &&
                !f.Vm.CaptureAvailability(false, false).Start, "start reentered campaign deletion");
        }
        bool ready = true;
        await Submit(() => ready, () => { Reenter(); ready = false; return true; });
        check(prompts == 1 && f.Writes == 0 && f.Vm.CaptureAvailability(false, false).Start,
            "confirm returned to an active capture");
        await Submit(() => true, () => { Reenter(); return false; });
        check(prompts == 2 && f.Writes == 0 && f.Vm.CaptureAvailability(false, false).Start,
            "confirmation cancellation retained guard");
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Write = done.Task;
        Task pending = Submit(() => true, () => { Reenter(); return true; });
        Reenter();
        await Submit(() => true);
        done.SetResult();
        await pending;
        check(prompts == 3 && f.Writes == 1 && refreshes == 1 && f.Vm.CaptureAvailability(false, false).Start,
            "campaign commit missing, duplicated or locked");
        f.Read();
        f.Write = Task.FromException(new IOException("拒绝删除"));
        await Submit(() => true);
        check(status.Contains("拒绝删除") && f.Vm.CaptureAvailability(false, false).Start,
            "failed campaign commit held capture lock");
        int stops = 0;
        await f.Vm.StopCaptureAsync(false, false, () => { stops++; return Task.CompletedTask; }, true);
        check(stops == 1 && f.Vm.CaptureAvailability(false, false, true).Stop, "faulted capture cannot stop");
    }

    private static async Task Maintenance(Action<bool, string> check)
    {
        foreach (var change in new[] { new RecordMutation(RecordChange.Compact),
                     new RecordMutation(RecordChange.DeleteBackup, Backup: "copy.bak") })
        {
            var f = new MutationFixture();
            int prompts = 0, refreshes = 0;
            bool stopped = false;
            string prompt = "";
            Task Submit(Func<bool> confirm) => f.Vm.MutateAsync(change, f.Commands, () => ("A.db", "测试局"),
                (_, text) => { prompts++; prompt = text; return confirm(); },
                _ => { refreshes++; return Task.FromResult(true); }, _ => { }, () => stopped);
            check(await f.Vm.RefreshAsync(() => ("A.db", "测试局"), false, _ => { }, (_, _, _) => { },
                _ => { }, _ => { }), "F03 maintenance loads source");
            await Submit(() => true);
            check(f.Writes == 0 && prompts == 0, "F03 maintenance unavailable during capture");
            stopped = true;
            await Submit(() => false);
            await Submit(() => { stopped = false; return true; });
            check(f.Writes == 0 && prompts == 2 && prompt.Contains("A.db") && prompt.Contains("备份"),
                "F03 maintenance cancellation and capture restart during confirmation");
            stopped = true;
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Write = gate.Task;
            var pending = Submit(() => true);
            bool blocked = !f.Vm.CaptureAvailability(false, false).Start;
            await Submit(() => true);
            gate.SetResult();
            await pending;
            string expected = change.Kind == RecordChange.Compact ? "compact:A.db:测试局:1" : "backup:A.db:copy.bak";
            check(blocked && f.Vm.CaptureAvailability(false, false).Start && refreshes == 1 &&
                f.Writes == 1 && f.Target == expected, "F03 maintenance locks capture, submits once and refreshes");
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        await CampaignGuard(check);
        await Maintenance(check);
        var ids = new List<long> { 9, 12 };
        (RecordMutation Mutation, string Target)[] changes =
        [
            (new(RecordChange.Events, ids), "events:A.db:9,12"),
            (new(RecordChange.Damage, Damage: new("时间", 31)), "damage:A.db:时间:31"),
            (new(RecordChange.Campaign), "campaign:A.db:测试局"),
            (new(RecordChange.Repair), "repair:A.db:测试局")
        ];
        static (string, string) Select() => ("A.db", "测试局");
        foreach (var (change, expected) in changes)
        {
            var f = new MutationFixture();
            int prompts = 0, reads = 0;
            bool? reload = null;
            string message = "", prompt = "";
            Task RunChange(Func<bool> confirm) => f.Vm.MutateAsync(change, f.Commands, Select,
                (_, text) => { prompts++; prompt = text; return confirm(); },
                refresh => { reads++; reload = refresh; return Task.FromResult(true); }, text => message = text,
                () => change.Kind == RecordChange.Campaign);
            await RunChange(() => true);
            check(prompts == 0 && f.Writes == 0, $"R1 unread {expected}");
            f.Read();
            await RunChange(() => false);
            await RunChange(() => { f.Read(); return true; });
            await RunChange(() => { f.Vm.CampaignEdited(); return true; });
            check(prompts == 3 && f.Writes == 0 && reads == 0, $"R1 cancellation/revision {expected}");
            await RunChange(() => { ids.Add(99); return true; });
            check(prompt.Contains('\n') && !prompt.Contains(@"\n"), $"R1 real line breaks {expected}");
            check(prompts == 4 && prompt.Contains("备份") && f.Writes == 1 && f.Target == expected &&
                reads == 1 && reload == (change.Kind == RecordChange.Campaign) && message.Contains("copy.bak"),
                $"R1 snapshot/backup/reload {expected}");
        }

        foreach (bool early in new[] { true, false })
        foreach (string database in new[] { "A.db", "a.db", @".\A.db" })
        {
            var f = new MutationFixture();
            f.Read();
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            f.Write = hold.Task;
            int readbacks = 0;
            Task Submit() => f.Vm.MutateAsync(new(RecordChange.Repair), f.Commands, Select, (_, _) => true,
                _ => { readbacks++; return Task.FromResult(false); }, _ => { });
            var write = Submit();
            var stale = f.Vm.Requests.Begin(database);
            if (early) f.Vm.Requests.Complete(stale, "测试局");
            hold.SetResult();
            await write;
            if (!early) f.Vm.Requests.Complete(stale, "测试局");
            check(readbacks == 1 && !f.Vm.Requests.CanModify(database, "测试局"), $"R2 stale manual read {database} early={early}");
            await Submit();
            check(f.Writes == 1, $"R5 no stale replay {database} early={early}");
            f.Read();
            await Submit();
            check(f.Writes == 2, $"R5 fresh read restores permission {database} early={early}");
        }

        var x = new MutationFixture();
        string status = "", db = "A.db";
        int refreshed = 0, confirms = 0;
        Task Repair() => x.Vm.MutateAsync(new(RecordChange.Repair), x.Commands, () => (db, "测试局"),
            (_, _) => { confirms++; return true; }, _ => { refreshed++; throw new IOException("回读异常"); }, s => status = s);
        x.Read();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        x.Write = gate.Task;
        var pending = Repair();
        await Repair();
        check(!pending.IsCompleted && !x.Vm.Requests.ShouldPoll(true, true) && confirms == 1 && x.Writes == 1, "R2 busy");
        db = "B.db";
        status = "新库";
        gate.SetResult();
        await pending;
        check(status == "新库" && refreshed == 0, "R2 stale commit");
        db = "A.db";
        x.Read();
        x.Write = Task.FromException(new IOException("拒绝提交"));
        await Repair();
        check(status.Contains("拒绝提交") && !status.Contains("回读") && refreshed == 0, "R5 before commit");
        x.Write = Task.CompletedTask;
        await Repair();
        check(status.Contains("copy.bak") && status.Contains("回读失败") && status.Contains("修复完成"), "R5 commit survives exception");
        await Repair();
        check(refreshed == 1 && x.Writes == 3, "R5 no replay");
        x.Read();
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        x.Write = gate.Task;
        pending = Repair();
        int detached = 0, disposed = 0;
        Task Close() => x.Vm.CloseAsync(() => detached++, () => ++disposed == 1 ?
            Task.FromException(new IOException("清理中断")) : Task.CompletedTask);
        var closing = Close();
        check(!closing.IsCompleted && closing == Close() && detached == 1 && disposed == 0, "R3 wait for submitted write");
        gate.SetResult();
        await pending;
        bool failed = false;
        try { await closing; } catch (IOException) { failed = true; }
        await Close();
        await Repair();
        check(failed && detached == 1 && disposed == 2 && refreshed == 1 && x.Writes == 4, "R3 cleanup retry only");

        var y = new MutationFixture();
        int reports = 0, inspected = 0, saved = 0, started = 0;
        Task Audit() => y.Vm.AuditAsync(y.Commands, Select, (_, _) => reports++, s => status = s);
        var input = new RecordDiagnosticInput(" A.db ", "离线", false);
        Task Diagnose(RecordDiagnosticInput data, Task<string> result) => y.Vm.DiagnoseAsync(data,
            snapshot => { inspected++; check(snapshot == input with { Database = "A.db" }, "R6 diagnostic snapshot"); return result; },
            s => status = s, s => status = s);
        await Diagnose(input with { Database = " " }, Task.FromResult("错误"));
        check(inspected == 0 && status.Contains("不能为空"), "R6 invalid diagnosis");
        gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        y.Audit = gate.Task;
        pending = Audit();
        await Diagnose(input, Task.FromResult("新诊断"));
        gate.SetResult();
        await pending;
        check(status == "新诊断" && reports == 0, "R4 diagnostics supersede audit");
        var delayed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending = Diagnose(input, delayed.Task);
        await Audit();
        delayed.SetException(new IOException("旧诊断"));
        await pending;
        check(reports == 1 && status.Contains("审计通过"), "R4 audit supersedes diagnostics");

        var capture = new RecordCaptureInput(" demo.exe ", " A.db ", " ", false);
        RecordCaptureInput? submitted = null, published = null;
        Task Save(RecordCaptureInput data) => y.Vm.SaveSettingsAsync(data, "默认",
            snapshot => { saved++; submitted = snapshot; return Task.CompletedTask; }, value => published = value, s => status = s);
        Task Start(RecordCaptureInput data) => y.Vm.StartCaptureAsync(data,
            snapshot => { started++; submitted = snapshot; return Task.CompletedTask; }, s => status = s);
        await Save(capture with { Database = "" });
        await Start(capture with { Database = " ", Campaign = "局" });
        check(saved == 0 && started == 0 && status.Contains("不能为空"), "R6 blank database");
        await Start(capture);
        check(started == 0 && status.Contains("请选择存档"), "R6 blank campaign");
        await Save(capture);
        check(saved == 1 && published == submitted && submitted == new RecordCaptureInput("demo.exe", "A.db", "默认", false)
            && status.Contains("备份"), "R6 default campaign, read-only and backup");
        await Start(capture with { Campaign = " 测试局 ", Hook = true });
        check(started == 1 && submitted == new RecordCaptureInput("demo.exe", "A.db", "测试局", true), "R6 explicit hook preserved");
    }
}
