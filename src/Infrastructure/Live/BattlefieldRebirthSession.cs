using System.Collections.Concurrent;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;
using Feed = LiKanhaiTools.Native.Records.Capture.RecordCaptureHost.LiveFeed;
using Frame = LiKanhaiTools.Native.Game.NativeGameReader.RebirthFrame;

namespace LiKanhaiTools;

internal sealed record RebirthSessionView(bool Running, string Status, RebirthEntry[] Entries);

internal sealed class BattlefieldRebirthSession(BattlefieldRebirthStore store, Func<Feed?> findFeed,
    Func<Feed, Frame> read, Func<Feed, Frame, RebirthEntry, Action, int> commit)
{
    internal BattlefieldRebirthSession(string dataRoot) : this(new(dataRoot), () => RecordCaptureHost.CurrentRebirthFeed, feed =>
    {
        using var game = new NativeGameReader(feed.Pid);
        return game.ReadRebirthFrame(feed);
    }, (feed, frame, entry, verify) =>
    {
        using var game = new NativeGameReader(feed.Pid, writable: true);
        return game.CommitRebirth(feed, frame, entry, verify);
    }) { }

    private readonly object _gate = new();
    private readonly ConcurrentQueue<(Feed Feed, RebirthCaptureEvent Event)> _captured = new();
    private readonly List<(DateTimeOffset At, RebirthSettings Settings)> _settings = [];
    private Feed? _feed;
    private Action<Feed, IReadOnlyList<RebirthCaptureEvent>>? _receiver;
    private readonly record struct QueueKey(string Scope, int Pid, long ProcessStart, ulong Root);
    private readonly Dictionary<QueueKey, RebirthEntry[]> _queues = [];
    private QueueKey? _currentQueue;
    private DateTimeOffset _enabledAt;
    private int _pauseRequested;
    private int _transientFrames;
    private volatile RebirthSessionView _view = new(false, "未启用 · 请先在战绩监控记录当前局。", []);
    internal RebirthSessionView View => _view;

    internal Task<RebirthSettings> ReadOptionsAsync(string path) => Task.Run(() =>
    {
        lock (_gate)
        {
            var feed = Target(path);
            string scope = KarmaSession.Scope(feed);
            var settings = store.ReadSettings(scope);
            if (_feed == null)
            {
                var shown = _currentQueue is { } key && key.Scope == scope && key.Pid == feed.Pid && key.Root == feed.Root
                    ? CurrentEntries : [];
                Publish(false, "已读取重生设置，尚未启用。", shown);
            }
            return settings;
        }
    });

    internal Task SaveOptionsAsync(string path, RebirthSettings options) => Task.Run(() =>
    {
        lock (_gate)
        {
            var feed = Target(path);
            options.Validate();
            if (ReferenceEquals(_feed, feed))
            {
                _ = RebirthRules.Due(read(feed).Month, options.Delay, new Random(0));
                Check(feed);
            }
            store.WriteSettings(KarmaSession.Scope(feed), options);
            if (ReferenceEquals(_feed, feed)) AddOptions(options);
            Publish(_view.Running, "已保存重生设置 · 原队列继续使用排期时的方案。", _view.Entries);
        }
    });

    internal Task StartAsync(string path, RebirthSettings options) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (_feed != null) throw new InvalidOperationException("阵亡重生已经启用，可以保存新设置或先暂停。");
            var feed = Target(path);
            var frame = read(feed);
            _ = RebirthRules.Due(frame.Month, options.Delay, new Random(0));
            options.Validate();
            string scope = KarmaSession.Scope(feed);
            _currentQueue = Key(feed, frame);
            RequireTarget(feed, frame);
            if (CurrentEntries.Any(entry => entry.State is RebirthState.Applying or RebirthState.Uncertain))
            {
                const string issue = "上一次重生的结果未确认，已停止本局自动重生。请在游戏内核对该武将。";
                Publish(false, issue, CurrentEntries);
                throw new InvalidOperationException(issue);
            }
            store.WriteSettings(scope, options);
            Check(feed);
            Remember(CurrentEntries.Select(entry => entry with { RetryTurn = null }).ToArray());
            _settings.Clear();
            _captured.Clear();
            _enabledAt = DateTimeOffset.UtcNow;
            _settings.Add((_enabledAt, options));
            _receiver = Capture;
            if (Interlocked.CompareExchange(ref feed.RebirthSubscriber, _receiver, null) != null)
                throw new InvalidOperationException("已有阵亡重生会话占用当前记录。");
            _feed = feed;
            _transientFrames = 0;
            Volatile.Write(ref _pauseRequested, 0);
            Publish(true, $"已启用 · {feed.Name} · {frame.Month}", CurrentEntries);
        }
    });

    internal Task PauseAsync()
    {
        Volatile.Write(ref _pauseRequested, 1);
        return Task.Run(() =>
        {
            lock (_gate)
            {
                string reason = "已暂停 · 队列保留";
                if (!_captured.IsEmpty && _feed is { } feed)
                {
                    try
                    {
                        Check(feed);
                        var frame = read(feed);
                        RequireTarget(feed, frame);
                        Process(feed, frame, allowWrite: false);
                    }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        reason += " · 未入账的阵亡证据无法复核：" + error.Message;
                    }
                }
                Detach(reason);
            }
        });
    }

    internal Task ObserveAsync(string path) => Task.Run(() =>
    {
        lock (_gate)
        {
            if (_feed is not { } feed || Volatile.Read(ref _pauseRequested) != 0) return;
            try
            {
                if (!string.Equals(feed.Exe, path, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("游戏主程序选择已变化。");
                Check(feed);
                Frame frame;
                try { frame = read(feed); }
                catch (NativeGameReader.RebirthTransientFrameException error) when (++_transientFrames < 3)
                {
                    Publish(true, error.Message, CurrentEntries);
                    return;
                }
                _transientFrames = 0;
                RequireTarget(feed, frame);
                Process(feed, frame, allowWrite: true);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Detach("已暂停 · " + error.Message);
            }
        }
    });

    private void Process(Feed feed, Frame frame, bool allowWrite)
    {
        var entries = CurrentEntries.ToList();
        string status = $"运行中 · {feed.Name} · {frame.Month}";
        bool changed = false;
        while (_captured.TryDequeue(out var pending))
        {
            var (source, capture) = pending;
            if (!ReferenceEquals(source, feed) || capture.At < _enabledAt ||
                !frame.People.TryGetValue(capture.Evidence.OfficerId, out var person) || person.Status != 9 ||
                person.Fingerprint != capture.Evidence.Fingerprint) continue;
            var settings = _settings.Last(item => item.At <= capture.At).Settings;
            try
            {
                var entry = RebirthRules.Schedule(entries, capture.Evidence, capture.Name, settings.Delay,
                    settings.Options, capture.Origin, Random.Shared, capture.AfterDeath);
                if (entry == null) continue;
                entries.Add(entry);
                changed = true;
            }
            catch (InvalidDataException error) { status += $" · {capture.Name}：{error.Message}"; }
        }

        for (int index = 0; index < entries.Count; index++)
        {
            var pending = entries[index];
            if (pending.State != RebirthState.Pending) continue;
            if (!frame.People.TryGetValue(pending.Death.OfficerId, out var person) || person.Fingerprint != pending.Death.Fingerprint)
            {
                entries[index] = pending with { State = RebirthState.Cancelled, Notice = "武将身份已变化" };
                changed = true;
                continue;
            }
            if (person.Status != 9)
            {
                entries[index] = pending with { State = RebirthState.Cancelled, Notice = "已通过其他方式登场" };
                changed = true;
                continue;
            }
            if (!allowWrite || Volatile.Read(ref _pauseRequested) != 0 || frame.Month.Index < pending.Due.Index ||
                frame.Turn <= pending.RetryTurn) continue;
            if (frame.Cities.Length == 0)
            {
                entries[index] = pending with { Notice = "没有可确认的普通城市", RetryTurn = frame.Turn };
                changed = true;
                continue;
            }

            int city = frame.Cities[new Random(pending.Seed ^ 0x5C127399).Next(frame.Cities.Length)];
            var applying = pending with { State = RebirthState.Applying, Notice = "正在重生", City = city };
            entries[index] = applying;
            Check(feed);
            Remember(entries.ToArray());
            if (Volatile.Read(ref _pauseRequested) != 0)
            {
                entries[index] = pending;
                Remember(entries.ToArray());
                return;
            }
            try
            {
                int result = commit(feed, frame, applying, () => Check(feed));
                entries[index] = applying with { State = RebirthState.Completed, City = result, Notice = "已在野登场" };
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (!Unchanged(feed, person, frame, error))
                {
                    entries[index] = applying with { State = RebirthState.Uncertain, Notice = error.Message };
                    Remember(entries.ToArray());
                    Detach("重生结果无法确认，已停写 · " + error.Message);
                    return;
                }
                entries[index] = pending with { Notice = error.Message, RetryTurn = frame.Turn };
            }

            if (entries[index].State == RebirthState.Completed)
            {
                var after = read(feed);
                RequireTarget(feed, after);
                if (after.Battle.Root != frame.Battle.Root || !after.People.TryGetValue(person.Id, out var returned) ||
                    returned.Status != 5 || returned.Fingerprint != person.Fingerprint)
                    throw new IOException("结算后无法确认原武将已在野，已停止本局自动重生。");
            }
            Remember(entries.ToArray());
            Publish(true, status, entries.ToArray());
            return;
        }

        if (changed) Remember(entries.ToArray());
        Publish(true, status, CurrentEntries);
    }

    private bool Unchanged(Feed feed, NativeGameReader.RebirthPerson original, Frame frame, Exception error)
    {
        if (error is NativeGameReader.LiveRosterRegistrationUncertainException) return false;
        try
        {
            Check(feed);
            var after = read(feed);
            RequireTarget(feed, after);
            return after.Battle.Root == frame.Battle.Root && after.Turn == frame.Turn && after.People.TryGetValue(original.Id, out var person) &&
                person.Fingerprint == original.Fingerprint && person.Record.AsSpan().SequenceEqual(original.Record);
        }
        catch (Exception problem) when (problem is not OutOfMemoryException) { return false; }
    }

    private void Capture(Feed feed, IReadOnlyList<RebirthCaptureEvent> events)
    {
        if (Volatile.Read(ref _pauseRequested) != 0) return;
        foreach (var item in events) _captured.Enqueue((feed, item));
    }

    private Feed Target(string path)
    {
        var feed = findFeed() ?? throw new InvalidOperationException("请先在战绩监控记录当前局并确认游戏战报可读取。");
        Check(feed);
        if (!string.Equals(feed.Exe, path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("所选游戏主程序与战绩监控的目标不符。");
        return feed;
    }

    private void Check(Feed feed)
    {
        if (!ReferenceEquals(feed, findFeed()) || feed.Stop.IsCancellationRequested ||
            Environment.TickCount64 - Volatile.Read(ref feed.LastTick) > 5000)
            throw new InvalidOperationException("战绩监控已停止、切换或读档。");
    }

    private void Detach(string reason)
    {
        Volatile.Write(ref _pauseRequested, 1);
        if (_feed is { } feed && _receiver != null) Interlocked.CompareExchange(ref feed.RebirthSubscriber, null, _receiver);
        _feed = null;
        _receiver = null;
        _captured.Clear();
        Publish(false, reason, CurrentEntries);
    }

    private void AddOptions(RebirthSettings options) => _settings.Add((DateTimeOffset.UtcNow, options));

    private static QueueKey Key(Feed feed, Frame frame) => new(KarmaSession.Scope(feed), frame.Battle.ProcessId,
        frame.Battle.ProcessStarted, (ulong)frame.Battle.Root);

    private RebirthEntry[] CurrentEntries => _currentQueue is { } key ? _queues.GetValueOrDefault(key) ?? [] : [];

    private void Remember(RebirthEntry[] entries) => _queues[_currentQueue!.Value] = entries;

    private void RequireTarget(Feed feed, Frame frame)
    {
        Check(feed);
        if (_currentQueue != Key(feed, frame) || frame.Battle.ProcessId != feed.Pid || (ulong)frame.Battle.Root != feed.Root)
            throw new InvalidOperationException("当前游戏目标已切换，请重新启用阵亡重生。");
    }

    private void Publish(bool running, string status, RebirthEntry[] entries) => _view = new(running, status, entries);

}
