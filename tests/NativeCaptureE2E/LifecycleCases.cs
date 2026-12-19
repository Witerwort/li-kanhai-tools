using System.Reflection;
using LiKanhaiTools.Native.Records.Capture;

// 不启动采集。任务、取消源和匿名互斥体均由本夹具持有。
internal static class LifecycleCases
{
    private sealed class Connector : ICaptureSessionConnector
    {
        public Action OnDispose { get; set; } = () => { };
        public ICaptureGameSession? TryConnect(CancellationToken token) =>
            throw new InvalidOperationException("生命周期测试不得连接采集源。");
        public void Dispose() => OnDispose();
    }

    private static FieldInfo Field(string name) =>
        typeof(RecordCaptureHost).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
        ?? throw new MissingFieldException(name);

    private static RecordCaptureHost Make(Connector connector) =>
        new(new("synthetic.sqlite", "测试", false), AppContext.BaseDirectory, connector);

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static void Assign(RecordCaptureHost host, Task loop, CancellationTokenSource lifetime, Mutex mutex)
    {
        Field("_loop").SetValue(host, loop);
        Field("_lifetime").SetValue(host, lifetime);
        Field("_instanceMutex").SetValue(host, mutex);
        Field("_status").SetValue(host, new RecordCaptureStatus(RecordCaptureState.Running, "new"));
    }

    public static async Task Run(Action<bool, string> check)
    {
        foreach (bool fault in new[] { false, true }) await Replaced(check, fault);
        await Joined(check);
        await Retry(check);
        await Timeouts(check);
    }

    private static async Task Replaced(Action<bool, string> check, bool fault)
    {
        var host = Make(new());
        var old = Signal();
        var next = Signal();
        using var previous = new CancellationTokenSource();
        using var oldMutex = new Mutex(false);
        using var active = new CancellationTokenSource();
        using var mutex = new Mutex(false);
        Assign(host, old.Task, previous, oldMutex);
        int notices = 0;
        host.StatusChanged += (_, _) => Interlocked.Increment(ref notices);
        var stop = host.StopAsync();
        check(!stop.IsCompleted, "stop waits for old loop");
        lock (Field("_gate").GetValue(host)!)
        {
            if (fault) old.SetException(new IOException("old"));
            else old.SetResult();
            Assign(host, next.Task, active, mutex);
        }
        await stop;
        check(ReferenceEquals(Field("_loop").GetValue(host), next.Task) && host.IsRunning, "new loop retained");
        check(ReferenceEquals(Field("_lifetime").GetValue(host), active) && !active.Token.IsCancellationRequested,
            "new cancellation source retained");
        check(ReferenceEquals(Field("_instanceMutex").GetValue(host), mutex) && !mutex.SafeWaitHandle.IsClosed,
            "new mutex retained");
        check(host.Status.Message == "new" && notices == 0, "no stale completion or error");
        next.SetResult();
        await host.DisposeAsync();
    }

    private static async Task Joined(Action<bool, string> check)
    {
        var connector = new Connector();
        var host = Make(connector);
        object gate = Field("_gate").GetValue(host)!;
        var loop = Signal();
        using var lifetime = new CancellationTokenSource();
        using var mutex = new Mutex(false);
        Assign(host, loop.Task, lifetime, mutex);
        int cancellations = 0, notifications = 0, disposals = 0, locked = 0;
        void Observe()
        {
            if (Monitor.IsEntered(gate)) Interlocked.Increment(ref locked);
        }
        using var registration = lifetime.Token.Register(() => { Observe(); Interlocked.Increment(ref cancellations); });
        host.StatusChanged += (_, _) => { Observe(); Interlocked.Increment(ref notifications); };
        connector.OnDispose = () => { Observe(); Interlocked.Increment(ref disposals); };
        var all = Task.WhenAll(host.StopAsync(), host.StopAsync(), host.DisposeAsync().AsTask(), host.DisposeAsync().AsTask());
        check(!all.IsCompleted && !mutex.SafeWaitHandle.IsClosed, "retain resources while stopping");
        loop.SetResult();
        await all.WaitAsync(TimeSpan.FromSeconds(5));
        await host.DisposeAsync();
        check(cancellations == 1 && notifications == 1 && disposals == 1, "single stop and disposal");
        check(locked == 0, "callbacks outside lifecycle lock");
        check(host.Status.State == RecordCaptureState.Stopped && mutex.SafeWaitHandle.IsClosed, "released once");
    }

    private static async Task Retry(Action<bool, string> check)
    {
        var connector = new Connector();
        var host = Make(connector);
        var first = new IOException("first");
        int calls = 0;
        connector.OnDispose = () => { if (++calls == 1) throw first; };
        Exception? failure = null;
        try { await host.DisposeAsync(); }
        catch (IOException error) { failure = error; }
        check(ReferenceEquals(first, failure), "original disposal failure");
        await host.DisposeAsync();
        await host.DisposeAsync();
        check(calls == 2, "disposal retries after failure only");
    }

    private static async Task Timeouts(Action<bool, string> check)
    {
        foreach (bool pending in new[] { false, true })
        {
            var host = Make(new());
            var loop = Signal();
            using var lifetime = new CancellationTokenSource();
            using var mutex = new Mutex(false);
            Assign(host, loop.Task, lifetime, mutex);
            if (!pending) loop.SetException(new TimeoutException("loop-error"));
            await host.StopAsync().WaitAsync(TimeSpan.FromSeconds(6));
            check(host.Status.State == RecordCaptureState.Faulted && host.Status.Message.Contains(
                pending ? "停止超时" : "loop-error"), "distinguish incomplete wait from faulted loop");
            check(host.IsRunning == pending && mutex.SafeWaitHandle.IsClosed != pending, "retain only pending loop");
            if (pending)
            {
                LateMessages(host, check);
                loop.SetResult();
            }
            await host.StopAsync();
            check(!host.IsRunning && mutex.SafeWaitHandle.IsClosed && host.Status.State == RecordCaptureState.Stopped,
                "explicit stop recovers");
            if (pending) await NextSession(host, check);
            await host.DisposeAsync();
        }
    }

    private static void Publish(RecordCaptureHost host, RecordCaptureState state, string message)
    {
        var method = typeof(RecordCaptureHost).GetMethod("SetStatus", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMethodException("SetStatus");
        method.Invoke(host, [state, message, null, null, null, null]);
    }

    private static void LateMessages(RecordCaptureHost host, Action<bool, string> check)
    {
        var timeout = host.Status;
        var published = new List<RecordCaptureStatus>();
        void Capture(object? sender, RecordCaptureStatus status) => published.Add(status);
        host.StatusChanged += Capture;
        try
        {
            foreach (var state in new[] { RecordCaptureState.WaitingForGame, RecordCaptureState.Running,
                         RecordCaptureState.Stopped })
            {
                Publish(host, state, "late");
                check(host.Status == timeout && published.Count == 0, $"timeout blocks late {state}");
            }
            Publish(host, RecordCaptureState.Faulted, "cleanup-error");
            check(host.Status.State == RecordCaptureState.Faulted && host.Status.Message == "cleanup-error"
                && published.Count == 1 && published[0] == host.Status, "actual cleanup failure reported");
            Publish(host, RecordCaptureState.Stopped, "automatic");
            check(host.Status.Message == "cleanup-error" && published.Count == 1, "automatic stop keeps failure");
        }
        finally { host.StatusChanged -= Capture; }
    }

    private static async Task NextSession(RecordCaptureHost host, Action<bool, string> check)
    {
        var loop = Signal();
        using var lifetime = new CancellationTokenSource();
        using var mutex = new Mutex(false);
        Assign(host, loop.Task, lifetime, mutex);
        Publish(host, RecordCaptureState.WaitingForGame, "waiting");
        check(host.Status.State == RecordCaptureState.WaitingForGame && host.Status.Message == "waiting",
            "next session can wait");
        Publish(host, RecordCaptureState.Running, "active");
        check(host.Status.State == RecordCaptureState.Running && host.Status.Message == "active",
            "next session can run");
        loop.SetResult();
        await host.StopAsync();
    }
}
