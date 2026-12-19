using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;
using State = LiKanhaiTools.Native.Records.Capture.RecordCaptureState;

internal static class CaptureControllerCases
{
    private static readonly RecordCaptureOptions Options = new("synthetic", "测试", false);
    private static int checks;

    private sealed class Factory(Host host) : IRecordCaptureHostFactory
    {
        public IRecordCaptureHost Create(RecordCaptureOptions options, string installDirectory) => host;
    }

    private sealed class Host : IRecordCaptureHost
    {
        private RecordCaptureStatus current = new(State.Stopped, "未启动");
        public event EventHandler<RecordCaptureStatus>? StatusChanged;
        public EventHandler<RecordCaptureStatus>? Subscription => StatusChanged;
        public bool Reenter, FailStart, FailStop;
        public Action? DuringStart;
        public void Silent(State state, string text) => current = new(state, text);
        public OperationCanceledException? Cancellation;
        public int Starts;
        public Task Cleanup = Task.CompletedTask;

        public RecordCaptureStatus Status
        {
            get
            {
                var saved = current;
                if (Reenter)
                {
                    Reenter = false;
                    Raise(State.Running, "callback");
                }
                return saved;
            }
        }

        public void Raise(State state, string text)
        {
            current = new(state, text);
            StatusChanged?.Invoke(null, current);
        }

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            Starts++;
            DuringStart?.Invoke();
            if (Cancellation is not null) return Task.FromException(Cancellation);
            return FailStart ? Task.FromException(new IOException("start-error")) : Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            if (FailStop) return Task.FromException(new IOException("stop-error"));
            Raise(State.Stopped, "stop");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => new(Cleanup);
    }

    private static RecordCaptureController Controller(Host host)
    {
        RecordCaptureHosts.Register(new Factory(host));
        return new("synthetic");
    }

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
        checks++;
    }

    public static async Task Run()
    {
        await Sessions();
        await ReusedStatus();
        await TargetChanged();
        await Errors();
        await CancellationAndObserver();
        await Cleanup();
        Console.WriteLine($"PASS capture-controller {checks}");
    }

    private static async Task Sessions()
    {
        var host = new Host();
        var controller = Controller(host);
        Check(await controller.StartAsync(Options), "start");
        var initial = controller.Snapshot;
        Check(initial is { State: null, Starting: true, Waiting: true, Running: false }
            && initial.StatusText.Contains("正在启动"), "initial stopped getter is not a stop event");
        Check(!await controller.StartAsync(Options) && host.Starts == 1, "duplicate start");
        Check(await controller.StopAsync() && !controller.Snapshot.Starting && controller.State == State.Stopped,
            "stop during startup");
        Check(await controller.StartAsync(Options), "restart");
        host.Raise(State.Running, "first");
        var first = controller.Snapshot;
        Check(first.Running && !first.Starting && !controller.IsCurrent(initial), "null sender");
        host.Raise(State.Running, "heartbeat");
        Check(controller.Snapshot.RunVersion == first.RunVersion, "heartbeat");
        var stale = host.Subscription ?? throw new Exception("subscription");
        await controller.DisposeAsync();
        Check(!controller.Connected && controller.State == State.Stopped && host.Subscription is null, "detached");
        Check(await controller.StartAsync(Options), "reuse host");
        host.Raise(State.Running, "second");
        var second = controller.Snapshot;
        Check(second.RunVersion > first.RunVersion, "new run");
        stale(host, new(State.Faulted, "old"));
        stale(null, new(State.Stopped, "old"));
        Check(controller.IsCurrent(second) && controller.StatusText.Contains("second"), "retired subscription");
        await controller.DisposeAsync();
    }

    private static async Task TargetChanged()
    {
        var host = new Host();
        var c = Controller(host);
        await c.StartAsync(Options);
        host.Raise(State.Stopped, "old");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Cleanup = gate.Task;
        bool current = true;
        var pending = c.StartAsync(Options, () => current);
        Check(!pending.IsCompleted && host.Starts == 1, "await old disposal");
        current = false;
        gate.SetResult();
        Check(!await pending && host.Starts == 1 && !c.Connected, "stale target after disposal");
        Check(await c.StartAsync(Options, () => true) && host.Starts == 2, "retry current target");
        await c.DisposeAsync();
    }

    private static async Task ReusedStatus()
    {
        foreach (var previous in new[] { State.Running, State.Faulted, State.WaitingForGame })
        {
            var host = new Host();
            var c = Controller(host);
            await c.StartAsync(Options);
            host.Raise(previous, "heartbeat");
            long version = c.Snapshot.RunVersion;
            await c.DisposeAsync();
            Check(await c.StartAsync(Options) && c.Snapshot is { Starting: true, State: null, Running: false }
                && !c.StatusText.Contains("heartbeat") && c.Snapshot.RunVersion == version, "ignore old " + previous);
            await c.DisposeAsync();
            host.DuringStart = () => host.Silent(State.Running, "fresh");
            Check(await c.StartAsync(Options) && c.Snapshot.Running && c.StatusText.Contains("fresh")
                && c.Snapshot.RunVersion == version + 1, "changed getter after " + previous);
            await c.DisposeAsync();
        }

        var source = new Host();
        var controller = Controller(source);
        source.DuringStart = () =>
        {
            source.Raise(State.Running, "event");
            source.Silent(State.Faulted, "stale getter");
        };
        Check(await controller.StartAsync(Options) && controller.Snapshot.Running
            && controller.StatusText.Contains("event"), "start event wins over getter");
        await controller.DisposeAsync();
    }

    private static async Task Errors()
    {
        var host = new Host { Reenter = true };
        var controller = Controller(host);
        Check(await controller.StartAsync(Options) && controller.Snapshot.Running
            && controller.StatusText.Contains("callback"), "getter reentry");
        await controller.DisposeAsync();
        foreach (bool start in new[] { true, false })
        {
            var failing = new Host { FailStart = start, FailStop = !start };
            var c = Controller(failing);
            var events = new List<(State?, string)>();
            c.Changed += () => events.Add((c.State, c.StatusText));
            bool accepted = await c.StartAsync(Options);
            if (!start)
            {
                failing.Raise(State.Running, "active");
                accepted = await c.StopAsync();
            }
            string error = start ? "start-error" : "stop-error";
            Check(!accepted && c.State == State.Faulted && c.StatusText.Contains(error), error);
            Check(events.Where(e => e.Item2.Contains(error)).Select(e => e.Item1).SequenceEqual([State.Faulted]),
                "failure visible atomically");
            await c.DisposeAsync();
        }
    }

    private static async Task CancellationAndObserver()
    {
        var cancellation = new OperationCanceledException("fixture");
        var host = new Host { Cancellation = cancellation };
        var c = Controller(host);
        try { await c.StartAsync(Options); throw new Exception("expected cancellation"); }
        catch (OperationCanceledException e) { Check(ReferenceEquals(e, cancellation), "original cancellation"); }
        Check(!c.Snapshot.Starting && c.State == State.Faulted && c.StatusText.Contains("取消"), "cancelled");
        host.Cancellation = null;
        Check(await c.StartAsync(Options) && host.Starts == 2, "retry after cancellation");
        host.Raise(State.Running, "active");
        var observer = new InvalidOperationException("observer");
        bool notified = false;
        c.Changed += () => { notified = true; throw observer; };
        try { await c.DisposeAsync(); }
        catch (InvalidOperationException e) when (ReferenceEquals(e, observer)) { }
        Check(notified && !c.Connected && c.State == State.Stopped && host.Subscription is null, "observer cleanup");
    }

    private static async Task Cleanup()
    {
        var host = new Host();
        var c = Controller(host);
        await c.StartAsync(Options);
        host.Cleanup = Task.FromException(new TimeoutException("fixture"));
        try { await c.DisposeAsync(); throw new Exception("expected timeout"); }
        catch (TimeoutException) { }
        Check(c.Connected && c.State == State.Faulted && host.Subscription is not null, "timeout retains ownership");
        host.Cleanup = Task.CompletedTask;
        await c.DisposeAsync();
        Check(!c.Connected && c.State == State.Stopped, "retry");
        await c.StartAsync(Options);
        host.Raise(State.Stopped, "stopped");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Cleanup = gate.Task;
        var prior = c.DisposeAsync().AsTask();
        Check(!prior.IsCompleted && c.Connected, "pending cleanup");
        host.Cleanup = Task.CompletedTask;
        var next = c.StartAsync(Options);
        gate.SetResult();
        await prior;
        Check(await next || await c.StartAsync(Options), "restart or retry after busy");
        host.Raise(State.Running, "active");
        Check(c.Connected && c.Snapshot.Running && c.StatusText.Contains("active"), "late cleanup isolated");
        await c.DisposeAsync();
    }
}
