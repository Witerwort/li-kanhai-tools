using LiKanhaiTools;

internal static class SessionAccessContracts
{
    private sealed class Session : ILiveSession<int>
    {
        public int Calls;
        public (string Path, bool Writable)? Target;
        public Task<T> ReadAsync<T>(int pid, Func<int, T> read) { Calls++; return Task.FromResult(read(pid)); }
        public Task<T> WriteAsync<T>(int pid, Func<int, T> write) { Calls++; return Task.FromResult(write(pid)); }
        public Task<T> ForGameAsync<T>(string path, bool writable, Func<int, T> apply)
        {
            Target = (path, writable);
            return Task.FromResult(apply(1));
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        foreach (var (path, writable) in new[] { ("", false), ("  ", true) })
        {
            var session = new Session();
            List<string> errors = [];
            var live = new LiveCommands<int>(session, _ => { }, errors.Add);
            int published = 0;
            bool done = await live.RelationshipsAsync(() => path, writable, 50, (reader, _) => reader, n => published += n);
            check(done && session.Target == (path, writable) && published == 1 && errors.Count == 0,
                $"F10 automatic target writable={writable}");
        }
        foreach (int pid in new[] { 0, -1 })
        {
            var session = new Session();
            List<string> errors = [];
            var live = new LiveCommands<int>(session, _ => { }, errors.Add);
            bool read = await live.ReadAsync(pid, x => x, () => true, _ => { });
            bool write = await live.WriteAsync(pid, x => x, () => true, _ => { });
            check(!read && !write && session.Calls == 0 && errors.Count == 2 &&
                errors.All(e => e.Any(c => c >= '\u4e00' && c <= '\u9fff')), $"F11 invalid pid={pid}");
        }
        await Invalidation(check);
        await Broadcast(check);
        await CaptureAndMap(check);
    }

    private static async Task Invalidation(Action<bool, string> check)
    {
        var session = new Session();
        List<string> errors = [];
        var live = new LiveCommands<int>(session, _ => { }, errors.Add);
        int outputs = 0;
        bool read = await live.ReadAsync(7, x => x, () =>
        {
            live.Invalidate();
            throw new IOException("obsolete");
        }, _ => outputs++);
        check(!read && session.Calls == 0 && errors.Count == 0 && outputs == 0 && !live.IsBusy,
            "F11 stale current exception");
        errors.Clear();
        var target = new OfficerTarget<int>(1, 2);
        bool write = await live.WriteVerifiedAsync(7, _ => target, () => true, target, value =>
        {
            live.Invalidate();
            return value;
        }, _ => outputs++);
        check(!write && session.Calls == 1 && errors.Count == 0 && outputs == 0 && !live.IsBusy,
            "F11 stale identify result");
    }

    private static async Task CaptureAndMap(Action<bool, string> check)
    {
        var record = new RecordViewModel(new FakeSummary(), (_, _) => throw new InvalidOperationException());
        var input = new RecordCaptureInput("  ", " A.db ", " first ", false);
        RecordCaptureInput? submitted = null;
        await record.StartCaptureAsync(input, value =>
        {
            submitted = value;
            return Task.CompletedTask;
        }, message => throw new Exception(message));
        check(submitted == new RecordCaptureInput("", "A.db", "first", false), "F03 automatic game path");

        var session = new FakeMapSession();
        var map = new MapViewModel(session);
        int probes = 0;
        await map.OpenAsync("A", _ => { }, action => action(), (_, _, _) => Task.CompletedTask);
        bool rejected = false;
        try
        {
            await map.ReloadAsync("  ", () => { probes++; return Task.FromResult("0"); }, () => true,
                _ => { }, action => action(), (_, _, _) => Task.CompletedTask, () => { });
        }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected && probes == 0 && session.Starts == 1 && map.Running && map.CanReload,
            "F07 reject blank root before touching active map");
        map.Stop();
    }

    private static async Task Broadcast(Action<bool, string> check)
    {
        foreach (var (pid, target) in new[] { (0, "A"), (-1, "A"), (7, " "), (7, "") })
        {
            int writes = 0, commits = 0, records = 0;
            List<string> output = [], errors = [];
            var model = new BiliDecisions(new BiliSession());
            await model.DispatchAsync([
                new BiliAction(false, target, _ => { writes++; return Task.FromResult(("game", true)); }),
                new BiliAction(true, "", process =>
                {
                    if (process is null) records++;
                    return Task.FromResult(("record", false));
                })], pid, () => commits++, (text, _) => output.Add(text), errors.Add, errors.Add, (_, _, _) => { });
            check(writes == 0 && commits == 0 && records == 1 && output.SequenceEqual(["record"]) &&
                errors.Count == 1 && !errors[0].Contains("Invalid session"), $"F02 isolated record pid={pid} length={target.Length}");
        }
    }
}

