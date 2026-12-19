using LiKanhaiTools;
using LiKanhaiTools.Native.Game;

// A test-only implementation in the existing friend assembly. Reader delegates are never invoked.
public static class SyntheticLiveSession
{
    public static object Create(Func<Type, bool, Task<object>> reply) => new Fake(reply);

    private sealed class Fake(Func<Type, bool, Task<object>> reply) : ILiveSession<NativeGameReader>
    {
        public async Task<T> ReadAsync<T>(int processId, Func<NativeGameReader,T> read) =>
            (T)await reply(typeof(T), false);

        public async Task<T> WriteAsync<T>(int processId, Func<NativeGameReader,T> write) =>
            (T)await reply(typeof(T), true);

        public async Task<T> ForGameAsync<T>(string path, bool writable, Func<NativeGameReader,T> apply) =>
            (T)await reply(typeof(T), writable);
    }
}

internal static class LivePageContracts
{
    private sealed record Row(int Id, string Name);

    private sealed class Session : ILiveSession<int>
    {
        public TaskCompletionSource<int> Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads;
        public async Task<T> ForGameAsync<T>(string path, bool writable, Func<int, T> apply)
        {
            if (path != "A" || writable) throw new Exception("wrong source");
            Reads++;
            return apply(await Gate.Task);
        }
        public Task<T> ReadAsync<T>(int id, Func<int,T> read) => throw new NotSupportedException();
        public Task<T> WriteAsync<T>(int id, Func<int,T> write) => throw new NotSupportedException();
    }

    private static void ChoiceContracts(Action<bool,string> check)
    {
        foreach (var separator in new[] { ",", "，", "、", " ", "\t" })
        {
            string text = "1" + separator + "2";
            var pair = LiveRules.OfficerChoices(text, 1, 2, [1, 2]);
            check(LiveRules.OfficerError("编号", text, false, 2, 1, 2) is null &&
                LiveRules.OfficerTokens(text).SequenceEqual(["1", "2"]) &&
                pair.Current.SequenceEqual([1, 2]), $"F11 separator U+{(int)separator[0]:X4}");
        }
        var mixed = LiveRules.OfficerChoices("0 1\t2、99，99", 1, 5, [0, 1, 2]);
        check(mixed.Current.SequenceEqual([1, 2, 99, 99]) && mixed.Additional.SequenceEqual([99]) &&
            !mixed.IncludeZero, "F11 minimum and unknown choices");
        var zero = LiveRules.OfficerChoices("0", 0, 1, [0, 1]);
        check(zero.IncludeZero && zero.Current.SequenceEqual([0]) && zero.Additional.Length == 0, "F11 single zero");
        check(LiveRules.OfficerSelection("7", 1, 0, []) == "0" &&
            LiveRules.OfficerSelection("7", 1, 1, []) == "7" &&
            LiveRules.OfficerSelection("7", 1, 1, [3]) == "3" &&
            LiveRules.OfficerSelection("7", 3, 1, [2, 1]) == "2, 1", "F11 selection text");
    }

    private static void VerifyIdentity(Action<bool, string> check)
    {
        void Reject(Action attempt, string reason)
        {
            try { attempt(); throw new Exception("accepted " + reason); }
            catch (InvalidDataException e)
            {
                check(e.Message.Contains(reason) && e.Message.Contains("重新读取"), "identity " + reason);
            }
        }
        var officer = new OfficerTarget<string>(1, "A");
        LiveRules.RequireProcess(10, 10);
        LiveRules.RequireOfficer(officer, officer);
        LiveRules.RequireCategory(2, Array.Empty<int>());
        LiveRules.RequireCategory(2, new[] { 2, 2 });
        Reject(() => LiveRules.RequireProcess(10, 11), "进程不符");
        Reject(() => LiveRules.RequireOfficer(officer, new OfficerTarget<string>(2, "A")), "战局或武将不符");
        Reject(() => LiveRules.RequireOfficer(officer, new OfficerTarget<string>(1, "B")), "战局或武将不符");
        Reject(() => LiveRules.RequireCategory(2, new[] { 2, 3 }), "类别不符");
    }

    public static async Task Run(Action<bool,string> check)
    {
        VerifyIdentity(check);
        ChoiceContracts(check);
        var command = new LiveCommand();
        var published = new List<int>();
        var errors = new List<string>();
        int calls = 0;
        int source = 1;
        var session = new Session();
        List<bool> busy = [];
        var live = new LiveCommands<int>(session, busy.Add, errors.Add);
        double slider = 50;
        string exe = "A";
        Task<bool> Read() => live.RelationshipsAsync(() => exe, false, slider,
            (reader, hops) => hops ?? -1, published.Add);
        var current = Read();
        slider = 51;
        check(!await Read() && session.Reads == 1 && busy.SequenceEqual([true]), "L3 mutual exclusion");
        session.Gate.SetResult(1);
        check(await current && await Read() && published.SequenceEqual([50, -1]) &&
            busy.SequenceEqual([true, false, true, false]), "L1 service consumes snapshot and resets busy");
        published.Clear();
        session.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        current = Read();
        exe = "B";
        session.Gate.SetResult(1);
        check(!await current && published.Count == 0 && errors.Count == 0, "L4 changed source");
        int? distance = 50;
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> Start(bool allowed = true)
        {
            int selected = source;
            int? hops = distance;
            return command.RunAsync(allowed, async () =>
            {
                calls++;
                await pending.Task;
                return hops ?? -1;
            }, () => source == selected, published.Add, errors.Add);
        }

        check(!await Start(false) && calls == 0 && !command.IsBusy, "L2 no selection");
        var first = Start();
        distance = RelationshipReport.Distance(51);
        check(command.IsBusy && !await Start() && calls == 1, "L3 no concurrent page command");
        pending.SetResult(0);
        check(await first && !command.IsBusy && published.SequenceEqual([50]), "L1 capture before await");
        check(await Start() && published.SequenceEqual([50, -1]), "L1 unlimited next request");
        published.Clear();

        foreach (var mode in new[] { "source", "aba", "error", "cancel", "retry" })
        {
            pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = Start();
            if (mode is "source" or "aba" or "error") source++;
            if (mode == "aba") { command.Invalidate(); source--; }
            if (mode == "cancel") pending.SetCanceled();
            else if (mode is "error" or "retry") pending.SetException(new IOException("合成错误"));
            else pending.SetResult(0);
            check(!await work && !command.IsBusy && published.Count == 0 &&
                  errors.Count == (mode == "retry" ? 1 : 0), "L4/L6 suppress stale or failed result " + mode);
        }
        check(errors.Single().Contains("合成错误"), "L6 show current error");
        int writes = 0;
        check(!await command.RunAsync(true, () => Task.FromResult(++writes), () => true,
            _ => throw new IOException("回显失败"), errors.Add) && writes == 1 && !command.IsBusy &&
            errors.Last().Contains("回显失败"), "L3 publish failed without retrying commit");
        pending = new();
        pending.SetResult(0);
        check(await Start() && published.SequenceEqual([-1]), "L3 recover after failure");

        var old = new Row(1, "甲");
        var latest = new Row(1, "甲");
        var list = new LiveListViewModel<Row>(row => row.Id);
        list.Records([latest], "甲", old.Id, row => row.Name);
        check(ReferenceEquals(list.Selected, latest) && !ReferenceEquals(list.Selected, old), "L2 same id refreshed");
        list.Records([latest], "乙", latest.Id, row => row.Name);
        check(list.Selected is null && list.Rows.Count == 0, "L2 hidden target removed");
        check(!LiveRules.CanSaveRecord(false, 1) && !LiveRules.CanSaveRecord(true, 0) &&
            LiveRules.CanSaveRecord(true, 1), "L2 require owned editable row");
        check(LiveRules.PlacementError(null, 1, false)?.Contains("城市") == true, "L5 require city");
        check(LiveRules.PlacementError(1, null, false)?.Contains("势力") == true, "L5 require owner");
        check(LiveRules.PlacementError(1, 1, true)?.Contains("改动") == true &&
              LiveRules.PlacementError(1, 1, false) is null, "L5 dirty placement guard");
        check(!LiveRules.AllowsCity(47, 1, 1) && !LiveRules.AllowsCity(1, 2, 1) &&
              LiveRules.AllowsCity(46, 1, 1) && LiveRules.AllowsCity(46, 2, 0), "L5 owner and city limits");
        check(LiveRules.CanPlace(4) && !LiveRules.CanPlace(3) && !LiveRules.AllowsForce(4, 0) &&
              LiveRules.AllowsForce(5, 0) && !LiveRules.AllowsForce(5, 46), "L5 status and force limits");
        var edits = new Dictionary<int,string> { [1] = "甲" };
        check(!LiveRules.Changed(edits, _ => "甲", [1], [1]) &&
            LiveRules.Changed(edits, _ => "乙", [1], [1]) &&
            LiveRules.Changed(edits, _ => "甲", [1], [2]), "L5 form and formation changes");
        check(LiveRules.RecordError("资源", "10", false, false, 0, 10, [10]) is null &&
              LiveRules.RecordError("资源", "9", false, false, 0, 10, [10]) is not null &&
              LiveRules.RecordError("资源", "11", false, false, 0, 10, null) is not null, "L5 range and choices");
        check(LiveRules.RecordError("值", "-32768", false, true, 0, 0, null) is null &&
              LiveRules.RecordError("值", "32768", false, true, 0, 0, null) is not null, "L5 signed");
        check(LiveRules.RecordError("名称", " ", true, false, 1, 2, null) is not null &&
              LiveRules.RecordError("名称", "甲\n", true, false, 1, 2, null) is not null &&
              LiveRules.RecordError("名称", "甲乙", true, false, 1, 2, null) is null, "L5 text");
        check(LiveRules.OfficerError("编号", "1，2、3", false, 3, 1, 3) is null &&
              LiveRules.OfficerError("编号", "1，2、3", false, 2, 1, 3) is not null &&
              LiveRules.OfficerError("编号", "", false, 1, 1, 3) is not null &&
              LiveRules.OfficerError("编号", "4", false, 1, 1, 3) is not null, "L5 count and separators");
        var folder = Path.Combine("合成", "游戏目录");
        check(LiveRules.SharedPath(Path.Combine(folder, "样例.exe")) ==
            Path.Combine(folder, "0010_SC", "fixdataex.s14"), "L5 resource path without disk access");
    }
}
