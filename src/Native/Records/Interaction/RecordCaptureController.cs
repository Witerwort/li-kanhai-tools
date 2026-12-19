using System.Runtime.CompilerServices;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Records.Interaction;

internal sealed record RecordCaptureSnapshot(RecordCaptureState? State, string StatusText,
    bool Starting = false, long RunVersion = 0)
{
    public bool Running => State == RecordCaptureState.Running;
    public bool Waiting => Starting || State == RecordCaptureState.WaitingForGame;
}

internal sealed class RecordCaptureController(string installDirectory) : IAsyncDisposable
{
    // A factory may return the same host again. A delegate captured before detach belongs to its old subscription.
    private sealed class Subscription(RecordCaptureController owner, IRecordCaptureHost host)
    {
        public IRecordCaptureHost Host { get; } = host;

        public void Changed(object? sender, RecordCaptureStatus status)
        {
            if (sender is null || ReferenceEquals(sender, Host)) owner.Publish(this, Describe(status));
        }
    }

    private readonly object _gate = new();
    private readonly ConditionalWeakTable<IRecordCaptureHost, object> _seenHosts = new();
    private Subscription? _active;
    private RecordCaptureSnapshot _snapshot = new(null, "未连接采集宿主");
    private IRecordCaptureHostFactory? _factory;
    private bool _starting;

    public event Action? Changed;

    public RecordCaptureSnapshot Snapshot { get { lock (_gate) return _snapshot; } }
    public bool IsCurrent(RecordCaptureSnapshot snapshot) => ReferenceEquals(Snapshot, snapshot);
    public string StatusText => Snapshot.StatusText;
    public RecordCaptureState? State => Snapshot.State;
    public bool Connected { get { lock (_gate) return _active is not null; } }
    public bool FactoryAvailable => _factory is not null || RecordCaptureHosts.TryResolve(out _);

    public Task<bool> StartAsync(RecordCaptureOptions options) => StartAsync(options, () => true);

    public async Task<bool> StartAsync(RecordCaptureOptions options, Func<bool> current)
    {
        if (!current()) return false;
        lock (_gate)
        {
            if (_starting || _snapshot.Starting) return false;
            _starting = true;
        }
        Subscription? subscription = null;
        try
        {
            _factory ??= RecordCaptureHosts.Resolve();
            if (_factory is null)
            {
                RecordCaptureHosts.TryResolve(out string reason);
                Publish(null, new(null, $"未连接采集宿主：{reason}"));
                return false;
            }
            if (Connected) await DisposeAsync();
            if (!current()) return false;
            var host = _factory.Create(options, installDirectory);
            subscription = new Subscription(this, host);
            lock (_gate)
            {
                _active = subscription;
                _snapshot = new(null, "正在启动采集，等待宿主报告状态。", true, _snapshot.RunVersion);
            }
            host.StatusChanged += subscription.Changed;
            Changed?.Invoke();
            var previous = PreviousStatus(host);
            if (!current() || !Connected)
            {
                await DisposeAsync();
                return false;
            }
            await host.StartAsync();
            return ReadStatus(subscription, previous);
        }
        catch (OperationCanceledException)
        {
            Publish(subscription, new(RecordCaptureState.Faulted, "启动采集已取消。"));
            throw;
        }
        catch (Exception error)
        {
            Publish(subscription, new(RecordCaptureState.Faulted, "启动采集失败：" + error.Message));
            return false;
        }
        finally
        {
            lock (_gate) _starting = false;
        }
    }

    public async Task<bool> StopAsync()
    {
        Subscription? subscription;
        lock (_gate) subscription = _active;
        if (subscription is null)
        {
            Publish(null, new(null, "未连接采集宿主，没有正在运行的采集。"));
            return false;
        }
        try
        {
            await subscription.Host.StopAsync();
            return ReadStatus(subscription, stopping: true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Publish(subscription, new(RecordCaptureState.Faulted, "停止采集失败：" + error.Message));
            return false;
        }
    }

    private RecordCaptureStatus? PreviousStatus(IRecordCaptureHost host)
    {
        // Only a reused instance can still expose the previous session's last heartbeat.
        if (_seenHosts.TryGetValue(host, out _)) return host.Status;
        _seenHosts.Add(host, new object());
        return null;
    }

    private bool ReadStatus(Subscription subscription, RecordCaptureStatus? previous = null, bool stopping = false)
    {
        var before = Snapshot;
        // A notification during start wins. A notification during the getter invalidates the expected snapshot.
        if (stopping || before.Starting)
        {
            var status = subscription.Host.Status;
            bool unchanged = previous is null ? status.State == RecordCaptureState.Stopped : status == previous;
            if (stopping || !unchanged) Publish(subscription, Describe(status), before);
        }
        lock (_gate) return ReferenceEquals(subscription, _active) && _snapshot.State != RecordCaptureState.Faulted;
    }

    private static RecordCaptureSnapshot Describe(RecordCaptureStatus status)
    {
        string label = status.State switch
        {
            RecordCaptureState.Stopped => "已停止",
            RecordCaptureState.WaitingForGame => "等待游戏进程",
            RecordCaptureState.Running => "正在记录",
            RecordCaptureState.Faulted => "故障",
            _ => status.State.ToString(),
        };
        return new(status.State, string.IsNullOrWhiteSpace(status.Message) ? label : $"{label}：{status.Message}");
    }

    private void Publish(Subscription? subscription, RecordCaptureSnapshot next,
        RecordCaptureSnapshot? expected = null, bool detach = false)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(subscription, _active) ||
                (expected is not null && !ReferenceEquals(expected, _snapshot))) return;
            if (detach) _active = null;
            long version = _snapshot.RunVersion;
            if (next.Running && !_snapshot.Running) version++;
            _snapshot = next with { RunVersion = version };
        }
        if (detach && subscription is not null) subscription.Host.StatusChanged -= subscription.Changed;
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        Subscription? subscription;
        lock (_gate) subscription = _active;
        if (subscription is null) return;
        try
        {
            await subscription.Host.DisposeAsync();
        }
        catch (Exception error)
        {
            Publish(subscription, new(RecordCaptureState.Faulted, "释放采集宿主失败：" + error.Message));
            throw;
        }
        Publish(subscription, new(RecordCaptureState.Stopped, "已停止"), detach: true);
    }
}

/// <summary>
/// Resolves the capture host factory without faking it. Integration code may call
/// <see cref="Register"/>; otherwise concrete implementations living in the production
/// LiKanhaiTools namespaces are discovered when they appear, so the page starts working as soon
/// as the capture layer lands without editing the page again.
/// </summary>
internal static class RecordCaptureHosts
{
    private static IRecordCaptureHostFactory? _registered;

    public static void Register(IRecordCaptureHostFactory factory) => _registered = factory;

    public static bool TryResolve(out string reason)
    {
        reason = "";
        if (Resolve() is not null) return true;
        reason = "采集核心未注册或加载失败；请确认 Native/Records/Capture 的 IRecordCaptureHostFactory 实现已编入本程序。";
        return false;
    }

    internal static IRecordCaptureHostFactory? Resolve()
    {
        if (_registered is not null) return _registered;
        try
        {
            var assembly = typeof(IRecordCaptureHostFactory).Assembly;
            foreach (var type in assembly.GetTypes())
            {
                if (!IsHostFactory(type)) continue;
                try
                {
                    if (Activator.CreateInstance(type, nonPublic: true) is IRecordCaptureHostFactory factory)
                        return _registered = factory;
                }
                catch (Exception error) when (error is MissingMethodException or MemberAccessException
                    or System.Reflection.TargetInvocationException or ArgumentException)
                {
                    // A factory requiring constructor arguments is not auto-wired.
                }
            }
        }
        catch (Exception error) when (error is System.Reflection.ReflectionTypeLoadException
            or NotSupportedException)
        {
            return null;
        }
        return null;
    }

    // Only production namespaces; test fakes are registered explicitly via Register().
    private static bool IsHostFactory(Type type) =>
        !type.IsAbstract && !type.IsInterface && !type.IsGenericTypeDefinition &&
        typeof(IRecordCaptureHostFactory).IsAssignableFrom(type) &&
        type.Namespace is not null && type.Namespace.StartsWith("LiKanhaiTools.Native.", StringComparison.Ordinal);
}
