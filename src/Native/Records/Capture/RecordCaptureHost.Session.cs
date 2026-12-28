using System.Buffers.Binary;
using System.Diagnostics;
using LiKanhaiTools.Native.Records.Capture.Apply;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;
using LiKanhaiTools.Native.Records.Capture.Probes;

namespace LiKanhaiTools.Native.Records.Capture;

internal sealed partial class RecordCaptureHost
{
    // 仅实机采集连接可提供娱乐功能所需的已提交事件。更换连接或读档即失效。
    internal sealed record LiveFeed(int Pid, string Exe, ulong Root, string Database, long Campaign,
        long Session, string Name, Guid Epoch, CancellationToken Stop)
    {
        internal Action<LiveFeed, IReadOnlyList<SettledDefeat>, GameSnapshot>? Subscriber;
        internal Action<LiveFeed, IReadOnlyList<RebirthCaptureEvent>>? RebirthSubscriber;
        internal long LastTick;
    }

    private static LiveFeed? _live;
    internal static LiveFeed? CurrentFeed => Volatile.Read(ref _live);
    private static LiveFeed? _liveRebirth;
    internal static LiveFeed? CurrentRebirthFeed => Volatile.Read(ref _liveRebirth);

    // 仅供 F14 AI 解说订阅的独立只读实时态势流，与 F10 娱乐功能解耦且不要求开启击破探针。
    internal sealed record CommentaryTacticalFrame(
        DateTimeOffset ObservedAt,
        string CampaignName,
        CaptureEvidenceFrame Evidence,
        GameSnapshot Snapshot,
        IReadOnlyDictionary<int, string> PersonNames,
        IReadOnlyList<DecodedGameLog> NewLogs,
        bool IsSaveBoundary);

    internal sealed record CommentaryFeedHandle(
        int Pid,
        string CampaignName,
        Guid Epoch,
        CancellationToken Stop)
    {
        internal Action<CommentaryTacticalFrame>? Subscriber;
    }

    private static CommentaryFeedHandle? _commentaryFeed;
    internal static CommentaryFeedHandle? CurrentCommentaryFeed => Volatile.Read(ref _commentaryFeed);
    internal static event Action<CommentaryFeedHandle?>? CommentaryFeedChanged;

    // 每次连接独立持有轮询状态。所有更新按帧顺序在同一个异步循环中执行。
    private sealed class CaptureSession(RecordCaptureHost host, ICaptureGameSession session,
        RecorderMemoryLayout layout, RecordDatabase database, long campaignId, long sessionId,
        DecodedSnapshot baseline, TimeSpan baselineSetup)
    {
        private enum TickResult { Next, Stop, Retry }

        private readonly OfflineEventWriter _writer = new(database.DatabasePath);
        private readonly DerivedEventApplier _applier = new(database.DatabasePath);
        private readonly ICaptureDerivationEvidence? _evidence = session as ICaptureDerivationEvidence;
        private readonly CaptureObservationWriter _observationWriter = new(campaignId, sessionId,
            database.DatabasePath, host._options.FullSnapshots);
        private CaptureEvidenceFrame? _latestEvidence;
        private CaptureObservationBatch? _latestObservations;
        private NativeProbeSession? _probe;
        private ProbeEventWriter? _probeWriter;
        private string _probeNote = "";
        private readonly List<ProbeEvent> _uncommittedProbeEvents = [];
        private Dictionary<int, DecodedGameLog> _previousLogs = [];
        private byte[]? _logBytes;
        private bool _logEnabled;
        private long _logSequence;
        private long _lastLogPoll;
        private long _lastDerivation;
        private GameSnapshot _previous = baseline.Snapshot;
        private GameSnapshot _previousDerivedSnapshot = baseline.Snapshot;
        private long _sequence;
        private int _failedReads;
        private int _writeFailures;
        private long _lastHeartbeat;
        private DateTimeOffset _boundary;
        private readonly List<PrisonerStatusEvidence> _recentDeaths = [];
        private string _versionNote = "";
        private string _startupNote = "";

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            var timer = Stopwatch.StartNew();
            var places = PrepareEvidence();
            var evidence = timer.Elapsed;
            database.RememberNames(campaignId, baseline.PersonNames, places);
            var names = timer.Elapsed;
            if (!await StartProbeAsync(cancellationToken).ConfigureAwait(false)) return;
            bool normalStop = false;
            try
            {
                var probe = timer.Elapsed;
                InitializeLogs();
                var logs = timer.Elapsed;
                _startupNote = $"；启动耗时（毫秒）建库 {host._databaseSetup.TotalMilliseconds:F1}，" +
                    $"基线 {baselineSetup.TotalMilliseconds:F1}，证据 {evidence.TotalMilliseconds:F1}，" +
                    $"名称 {(names - evidence).TotalMilliseconds:F1}，探针 {(probe - names).TotalMilliseconds:F1}，" +
                    $"日志 {(logs - probe).TotalMilliseconds:F1}";
                _boundary = DateTimeOffset.UtcNow;
                ReportStarted();
                _commentaryHandle = new(session.ProcessId, host._options.CampaignName, Guid.NewGuid(), cancellationToken);
                Volatile.Write(ref _commentaryFeed, _commentaryHandle);
                SafeNotifyCommentaryFeedChanged(_commentaryHandle);
                if (session is ProcessCaptureGameSession && (_logEnabled || _probe?.DefeatEnabled == true))
                {
                    _feed = new(session.ProcessId, session.ExePath, session.RootAddress, database.DatabasePath,
                        campaignId, sessionId, host._options.CampaignName, Guid.NewGuid(), cancellationToken);
                    if (_probe?.DefeatEnabled == true) Volatile.Write(ref _live, _feed);
                    if (_logEnabled) Volatile.Write(ref _liveRebirth, _feed);
                }
                await PollAsync(cancellationToken).ConfigureAwait(false);
                normalStop = cancellationToken.IsCancellationRequested && host.Status.State == RecordCaptureState.Running
                    && _failedReads == 0 && _writeFailures == 0;
            }
            finally
            {
                if (_commentaryHandle != null)
                {
                    if (Interlocked.CompareExchange(ref _commentaryFeed, null, _commentaryHandle) == _commentaryHandle)
                        SafeNotifyCommentaryFeedChanged(null);
                }
                if (_feed != null) Interlocked.CompareExchange(ref _live, null, _feed);
                if (_feed != null) Interlocked.CompareExchange(ref _liveRebirth, null, _feed);
                if (_probe is not null)
                    await _probe.StopAsync(normalStop: normalStop, allCommitted: _probeWriter != null
                        && _uncommittedProbeEvents.Count == 0 && _pendingDefeats.Count == 0 && !_skippedDefeats)
                        .ConfigureAwait(false);
            }
        }

        private LiveFeed? _feed;
        private BattlefieldRebirthCapture? _rebirthCapture;
        private DecodedSnapshot? _rebirthBefore;
        private RebirthMonth? _rebirthDate;
        private Action<LiveFeed, IReadOnlyList<RebirthCaptureEvent>>? _rebirthReceiver;
        private CommentaryFeedHandle? _commentaryHandle;
        private List<DecodedGameLog> _tickNewLogs = [];
        private readonly SettledHostilities _hostilities = new(database.DatabasePath, campaignId, sessionId, session.ProcessId);

        private static void SafeNotifyCommentaryFeedChanged(CommentaryFeedHandle? handle)
        {
            try { CommentaryFeedChanged?.Invoke(handle); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceWarning($"解说态势流状态通知异常：{error.Message}");
            }
        }

        private void NotifyCommentary(bool saveBoundary, DecodedSnapshot current)
        {
            var handle = _commentaryHandle;
            if (handle is null || handle.Stop.IsCancellationRequested) return;
            var subscriber = Volatile.Read(ref handle.Subscriber);
            if (subscriber is null) return;
            var evidence = _latestEvidence ?? CaptureEvidenceFrame.Empty(DateTimeOffset.UtcNow);
            IReadOnlyList<DecodedGameLog> logs = _tickNewLogs.Count == 0
                ? Array.Empty<DecodedGameLog>()
                : _tickNewLogs.ToArray();
            var frame = new CommentaryTacticalFrame(
                DateTimeOffset.UtcNow,
                handle.CampaignName,
                evidence,
                current.Snapshot,
                current.PersonNames,
                logs,
                saveBoundary);
            try { subscriber(frame); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceWarning($"解说实时态势消费异常（已隔离）：{error.Message}");
            }
        }
        private bool Subscribed => _feed != null && Volatile.Read(ref _feed.Subscriber) != null;

        // 娱乐功能消费的是副本。核验失败不应让已提交的 F03 事务重试。
        private void ObserveExtras(Action observe)
        {
            try { observe(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceWarning($"附加战绩核验失败：{error.Message}");
                _hostilities.Clear();
            }
        }

        private long _nextPulse;

        private void NotifyDefeats(bool boundary)
        {
            if (_feed is null || _feed.Stop.IsCancellationRequested) return;
            if (boundary)
            {
                _hostilities.Clear();
                var next = _feed with { Epoch = Guid.NewGuid(), Subscriber = null, RebirthSubscriber = null };
                Interlocked.CompareExchange(ref _live, next, _feed);
                Interlocked.CompareExchange(ref _liveRebirth, next, _feed);
                _feed = next;
            }
            if (!_logEnabled) Interlocked.CompareExchange(ref _liveRebirth, null, _feed);
            long now = Environment.TickCount64;
            Volatile.Write(ref _feed.LastTick, now);
            var callback = Volatile.Read(ref _feed.Subscriber);
            if (callback == null) { _hostilities.Clear(); return; }
            IReadOnlyList<SettledDefeat> extra = [];
            ObserveExtras(() => extra = _hostilities.Drain(DateTimeOffset.UtcNow, _boundary));
            var defeats = _observationWriter.LastDefeats;
            if (now < _nextPulse && defeats.Count == 0 && extra.Count == 0) return;
            _nextPulse = now + 2500;
            var feed = _feed;
            ObserveExtras(() => callback(feed, extra.Count == 0 ? defeats :
                defeats.Concat(extra).OrderBy(x => x.ObservedAt).ToArray(), _previousDerivedSnapshot));
        }

        private Dictionary<int, string> PrepareEvidence()
        {
            // Existing databases may contain game_logs from an older native build which did not
            // project their user-facing log_events rows. Backfill once before the live poll.
            _applier.ProjectPendingLogEvents(campaignId);
            if (_evidence is not null)
            {
                _latestEvidence = _evidence.ReadFrame(DateTimeOffset.UtcNow);
                _latestObservations = _observationWriter.WriteFrame(_latestEvidence);
            }
            var placeNames = _latestEvidence?.CityNames.ToDictionary(x => x.Key, x => x.Value)
                ?? new Dictionary<int, string>();
            foreach (var (gateId, gateName) in GateRosterDeriver.GateNames)
                placeNames.TryAdd(gateId, gateName);
            return placeNames;
        }

        private async Task<bool> StartProbeAsync(CancellationToken cancellationToken)
        {
            if (!host._options.CaptureHookEnabled) return true;
            if (session is not ProcessCaptureGameSession realSession ||
                _latestEvidence?.UnitsValid != true)
            {
                _probeNote = "；抓捕/单挑探针未启动（部队数组未通过验证）";
                return true;
            }
            try
            {
                ulong firstUnit = BinaryPrimitives.ReadUInt64LittleEndian(
                    session.Memory.Read(checked(session.RootAddress + 0x7DF60), 8));
                string hostExe = Environment.ProcessPath ?? "";
                _probe = await NativeProbeSession.StartAsync(new ProbeSessionOptions(
                    session.ProcessId, session.ExePath, realSession.ModuleBase, firstUnit,
                    sessionId, database.DatabasePath, hostExe, session.VersionVerified), cancellationToken)
                    .ConfigureAwait(false);
                _probeWriter = new ProbeEventWriter(campaignId, sessionId, database.DatabasePath);
                _probeNote = _probe.DefeatEnabled ? "；抓捕/单挑/击破探针运行中" : "；抓捕/单挑探针运行中，当前版本不支持击破";
            }
            catch (AggregateException error)
            {
                host.SetStatus(RecordCaptureState.Faulted,
                    $"探针启动及断点恢复均失败，请先检查游戏与守护日志：{error.Message}",
                    campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId);
                return false;
            }
            catch (Exception error)
            {
                _probeNote = $"；抓捕/单挑探针未启动：{error.Message}";
            }
            return true;
        }

        private void InitializeLogs(bool reset = false)
        {
            try
            {
                var startupLogs = MemorySnapshotDecoder.ReadGameLogs(session.Memory, session.RootAddress,
                    null, null, null, out _logBytes);
                _previousLogs = new Dictionary<int, DecodedGameLog>(startupLogs);
                _logEnabled = true;
                if (reset)
                {
                    _lastLogPoll = Environment.TickCount64;
                    return;
                }
                // 与旧版一致：启动时把最近 500 条含文本历史日志入库（序号与实时日志错开）。
                long baselineSequence = 100000;
                var baselineLogs = new List<GameLogWrite>();
                foreach (var (_, item) in startupLogs.OrderBy(x => x.Key).TakeLast(500))
                {
                    if (string.IsNullOrEmpty(item.FirstText) && string.IsNullOrEmpty(item.SecondText)) continue;
                    baselineSequence++;
                    baselineLogs.Add(new GameLogWrite(DateTimeOffset.UtcNow, item.Slot,
                        item.FirstText, item.SecondText, item.CodesHex, $"{sessionId}:{baselineSequence}"));
                }
                _applier.AppendGameLogs(campaignId, sessionId, baselineLogs);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
            {
                _logEnabled = false; // 旧版日志布局未验证时跳过日志采集，不影响快照记录
            }
            _lastLogPoll = Environment.TickCount64;
        }

        private void ReportStarted()
        {
            _lastHeartbeat = Environment.TickCount64;
            _versionNote = session.VersionVerified ? "" : "（该版本仅静态匹配，尚未实机验证）";
            host.SetStatus(RecordCaptureState.Running,
                $"记录中：PID {session.ProcessId}；{session.VersionName}；EXE 哈希 {ShortHash(session.ExeSha256)}；" +
                $"城市 {baseline.Snapshot.Cities.Count}，武将 {baseline.Snapshot.People.Count}{_versionNote}{_probeNote}{_startupNote}",
                campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId,
                exePath: session.ExePath);
        }

        private async Task PollAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(host._pollInterval, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }

                TickResult result = ReadSnapshot(out var current);
                if (result == TickResult.Stop) return;
                if (result == TickResult.Retry) continue;
                if (ProcessSnapshot(current!) == TickResult.Stop) return;
            }
        }

        private TickResult ReadSnapshot(out DecodedSnapshot? current)
        {
            current = null;
            try
            {
                var subscriber = _feed is null ? null : Volatile.Read(ref _feed.RebirthSubscriber);
                if (!ReferenceEquals(subscriber, _rebirthReceiver))
                {
                    _rebirthBefore = null;
                    _rebirthCapture = subscriber is null ? null : new BattlefieldRebirthCapture();
                    _rebirthReceiver = subscriber;
                }
                _rebirthDate = subscriber is null ? null : BattlefieldRebirthCapture.ReadMonth(session.Memory, session.RootAddress);
                current = MemorySnapshotDecoder.ReadStableSnapshot(session.Memory, session.RootAddress, layout,
                    keepRawPeople: subscriber != null);
                if (_rebirthDate != null && _rebirthDate != BattlefieldRebirthCapture.ReadMonth(session.Memory, session.RootAddress))
                    _rebirthDate = null;
            }
            catch (GameProcessExitedException) { return TickResult.Stop; }
            catch (Exception error) when (error is IOException or InvalidDataException
                or OverflowException or ArgumentOutOfRangeException)
            {
                _failedReads++;
                if (!session.IsAlive) return TickResult.Stop;
                if (_failedReads >= MaxConsecutiveReadFailures)
                {
                    host.SetStatus(RecordCaptureState.WaitingForGame,
                        $"连续 {_failedReads} 次读取游戏内存失败，重置连接：{error.Message}",
                        campaignId: campaignId);
                    return TickResult.Stop;
                }
                return TickResult.Retry;
            }
            _failedReads = 0;
            return TickResult.Next;
        }

        private TickResult ProcessSnapshot(DecodedSnapshot current)
        {
            var decision = SnapshotDiffEngine.Evaluate(_previous, current.Snapshot);
            var tickStatusEvents = new List<PrisonerStatusEvidence>();
            var status = WriteStatusChanges(decision, tickStatusEvents);
            if (status != TickResult.Next) return status;
            if (decision.PossibleSaveBoundary)
            {
                _rebirthCapture = null;
                _rebirthBefore = null;
            }
            else if (_rebirthCapture is { } rebirth)
            {
                if (_rebirthDate is { } date && _rebirthBefore is { } before && tickStatusEvents.Count != 0)
                    ObserveRebirth(() => rebirth.Observe(before, current, date, tickStatusEvents));
                _rebirthBefore = current;
            }
            _previous = current.Snapshot;

            if (!ReadProbe(out bool probeChanged)) return TickResult.Stop;
            var observations = WriteObservations(decision, current.Snapshot);
            if (observations != TickResult.Next) return observations;
            long derivationClock = Environment.TickCount64;
            _tickNewLogs.Clear();
            bool logsChanged = !decision.PossibleSaveBoundary && PollLogs(derivationClock);
            if (decision.PossibleSaveBoundary)
            {
                _recentDeaths.Clear();
                _lastDerivation = 0;
                _followups = 0;
                _pendingDamage = false;
                _roster.Clear();
                // 即使本帧尚未到 200ms 的轮询间隔，下一帧也不能把存档旧日志当作刚发生。
                InitializeLogs(reset: true);
                _boundary = DateTimeOffset.UtcNow;
            }
            NotifyCommentary(decision.PossibleSaveBoundary, current);
            if (ShouldDerive(current, decision, tickStatusEvents.Count, logsChanged, probeChanged, derivationClock))
            {
                TickResult derived;
                do { derived = Derive(current, tickStatusEvents, derivationClock); }
                while (derived == TickResult.Retry);
                if (derived == TickResult.Stop) return derived;
            }

            ReportProgress(decision, current);
            return TickResult.Next;
        }

        private TickResult WriteStatusChanges(SnapshotDecision decision, List<PrisonerStatusEvidence> tickStatusEvents)
        {
            if (!decision.PossibleSaveBoundary && decision.StatusChanges.Count == 0) return TickResult.Next;
            string token = $"{sessionId}:{_sequence + 1}";
            try
            {
                _writer.Write(campaignId, sessionId, token, DateTimeOffset.UtcNow, decision);
                _sequence++;
                _writeFailures = 0;
                if (!decision.PossibleSaveBoundary)
                    CollectStatusEvents(decision, token, tickStatusEvents);
                return TickResult.Next;
            }
            catch (Exception error)
            {
                // 写入失败时保留上一份快照，按 source_key 幂等重试。
                return WriteFailure("写入战绩数据库失败", error);
            }
        }

        private void CollectStatusEvents(SnapshotDecision decision, string token,
            List<PrisonerStatusEvidence> tickStatusEvents)
        {
            // 把刚写入的状态变化事件 id 交给派生管线（抓捕/死亡归因需要 source_state_event_id）。
            foreach (var change in decision.StatusChanges)
            {
                long? stateEventId = _applier.FindEventId(campaignId,
                    $"native-status:{sessionId}:{token}:{change.PersonId}");
                if (stateEventId is not long id) continue;
                tickStatusEvents.Add(new PrisonerStatusEvidence(id, sessionId,
                    change.PersonId, change.OldForceId, change.NewForceId,
                    DateTimeOffset.UtcNow, change.OldStatus, change.NewStatus));
            }
        }

        private readonly List<DefeatProbeEvent> _pendingDefeats = [];
        private bool _skippedDefeats;

        private TickResult WriteObservations(SnapshotDecision decision, GameSnapshot snapshot)
        {
            if (_evidence is null) return TickResult.Next;
            try
            {
                _latestEvidence = _evidence.ReadFrame(DateTimeOffset.UtcNow);
                if (_latestEvidence.RawDamageEvents.Count > 0)
                    _latestEvidence = _latestEvidence with
                    {
                        PersonForces = _latestEvidence.RawDamageEvents
                            .SelectMany(d => new[] { d.AttackerId ?? 0, d.LeaderId }).Where(id => id > 0).Distinct()
                            .ToDictionary(id => id, id => _previousDerivedSnapshot.People.GetValueOrDefault(id)?.ForceId ?? 0),
                    };
                if (_probe?.Ready == true)
                    _latestEvidence = _latestEvidence with { CaptureEnabled = true };
                if (_probe?.DefeatEnabled == true)
                {
                    int? Force(int? person) => person is int id &&
                        (_previousDerivedSnapshot.People.GetValueOrDefault(id) ?? snapshot.People.GetValueOrDefault(id))
                            is { ForceId: > 0 } row ? row.ForceId : null;
                    _latestEvidence = _latestEvidence with
                    {
                        DefeatEnabled = true,
                        Defeats = _pendingDefeats.Where(x => x.ObservedAt >= _boundary)
                            .Select(x => new UnitDefeatEvidence(x.SourceKey, x.ObservedAt, x.VictimSlot,
                                x.VictimId, x.ActorId, Force(x.VictimId), Force(x.ActorId))).ToArray()
                    };
                }
                // 读环游标已推进。可重试错误必须先重写同一帧，禁止跳到下一帧。
                while (true)
                {
                    try
                    {
                        _latestObservations = _observationWriter.WriteFrame(_latestEvidence,
                            saveBoundary: decision.PossibleSaveBoundary);
                        break;
                    }
                    catch (Exception error)
                    {
                        if (WriteFailure("部队/伤害证据写入失败", error) == TickResult.Stop) return TickResult.Stop;
                    }
                }
                if (_pendingDefeats.Count != 0 && (decision.PossibleSaveBoundary || _probe?.DefeatEnabled != true
                    || _pendingDefeats.Any(item => item.ObservedAt < _boundary || item.VictimId is <= 0 or >= 5000))) _skippedDefeats = true;
                _pendingDefeats.Clear();
                NotifyDefeats(decision.PossibleSaveBoundary);
                _writeFailures = 0;
                return TickResult.Next;
            }
            catch (Exception error)
            {
                // 观测写入器保留上次已提交的基线，整帧成功后再继续派生。
                return WriteFailure("部队/伤害证据写入失败", error);
            }
        }

        private TickResult WriteFailure(string message, Exception error)
        {
            _writeFailures++;
            if (_writeFailures < MaxConsecutiveWriteFailures) return TickResult.Retry;
            host.SetStatus(RecordCaptureState.Faulted,
                $"{message}（已重试 {_writeFailures} 次）：{error.Message}",
                campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId);
            return TickResult.Stop;
        }

        private bool ReadProbe(out bool probeChanged)
        {
            probeChanged = false;
            if (_probe is not null && _probeWriter is not null)
            {
                try
                {
                    _uncommittedProbeEvents.AddRange(_probe.ReadPending());
                    if (_uncommittedProbeEvents.Count > 0)
                    {
                        _probeWriter.Append(_uncommittedProbeEvents);
                        if (Subscribed) ObserveExtras(() => _hostilities.Observe(_uncommittedProbeEvents, _previousDerivedSnapshot));
                        _pendingDefeats.AddRange(_uncommittedProbeEvents.OfType<DefeatProbeEvent>());
                        _uncommittedProbeEvents.Clear();
                        probeChanged = true;
                    }
                }
                catch (Exception error)
                {
                    host.SetStatus(RecordCaptureState.Faulted,
                        $"抓捕/单挑探针读取或写入失败：{error.Message}",
                        campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId);
                    return false;
                }
            }
            return true;
        }

        private bool PollLogs(long derivationClock)
        {
            // 日志轮询（旧版每 200ms）→ 新日志入库，并驱动派生管线。
            bool changed = false;
            if (_logEnabled && derivationClock - _lastLogPoll >= 200)
            {
                _lastLogPoll = derivationClock;
                try
                {
                    var currentLogs = MemorySnapshotDecoder.ReadGameLogs(session.Memory, session.RootAddress,
                        null, _logBytes, _previousLogs, out var bytes);
                    if (ReferenceEquals(currentLogs, _previousLogs)) return false;
                    var writes = new List<GameLogWrite>();
                    foreach (var (slot, item) in currentLogs.OrderBy(x => x.Key))
                    {
                        if (_previousLogs.TryGetValue(slot, out var old) && old == item) continue;
                        _logSequence++;
                        DateTimeOffset observedAt = DateTimeOffset.UtcNow;
                        writes.Add(new GameLogWrite(observedAt, item.Slot,
                            item.FirstText, item.SecondText, item.CodesHex, $"{sessionId}:{_logSequence}"));
                        _tickNewLogs.Add(item);
                    }
                    if (writes.Count > 0)
                    {
                        _applier.AppendGameLogs(campaignId, sessionId, writes);
                        changed = true;
                    }
                    _logBytes = bytes;
                    _previousLogs = new Dictionary<int, DecodedGameLog>(currentLogs);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
                {
                    _logEnabled = false;
                }
            }
            return changed;
        }

        private int _followups;
        private bool _pendingDamage;
        private long _lastRosterCheck;
        private IReadOnlyList<ForceRosterRecord> _lastForces = [];
        private IReadOnlyList<ForceRosterRecord> CurrentForces =>
            _latestEvidence is { ForceRoster.Count: > 0 } || session is ProcessCaptureGameSession
                ? _latestEvidence?.ForceRoster ?? [] : _evidence?.ForceRoster ?? [];
        private IReadOnlyList<CaptureHookRecord> _lastHooks = [];
        private IReadOnlyDictionary<int, int>? _lastTitles;
        private readonly Dictionary<string, DerivedEvent> _roster = [];

        private bool ShouldDerive(DecodedSnapshot current, SnapshotDecision decision, int statusCount,
            bool logsChanged, bool probeChanged, long derivationClock)
        {
            if (decision.PossibleSaveBoundary) return false;
            _pendingDamage |= _latestEvidence is { RawDamageEvents.Count: > 0 };
            if (statusCount > 0 || decision.ChangedCities > 0 ||
                decision.ChangedPersonForces > 0 || logsChanged || probeChanged)
            {
                // 无日志的城池易主、城陷、灭国依次消费已提交的 ID，需保留两轮补链。
                _followups = 2;
                return true;
            }
            if (_lastDerivation == 0) return true;
            if (derivationClock - _lastRosterCheck < 1000) return false;
            _lastRosterCheck = derivationClock;
            return _pendingDamage || _followups > 0 ||
                _rebirthCapture?.HasPending == true ||
                !_lastForces.SequenceEqual(CurrentForces) ||
                !_lastHooks.SequenceEqual(_evidence?.CaptureHooks ?? []) ||
                _lastTitles is null || _lastTitles.Count != current.PersonTitleIds.Count ||
                current.PersonTitleIds.Any(x => !_lastTitles.TryGetValue(x.Key, out var title) || title != x.Value);
        }

        private TickResult Derive(DecodedSnapshot current, List<PrisonerStatusEvidence> tickStatusEvents, long derivationClock)
        {
            try
            {
                DateTimeOffset now = DateTimeOffset.UtcNow;
                _recentDeaths.RemoveAll(x => now - x.ObservedAt > TimeSpan.FromSeconds(15));
                _recentDeaths.AddRange(tickStatusEvents.Where(x => x.NewStatus == 9 &&
                    !_recentDeaths.Any(old => old.StateEventId == x.StateEventId)));
                var statuses = tickStatusEvents.Where(x => x.NewStatus != 9).Concat(_recentDeaths).ToArray();
                var forces = CurrentForces.ToArray();
                var hooks = _probeWriter?.LoadRecentCaptureHooks(now) ?? _evidence?.CaptureHooks ?? [];
                var context = ApplyDerivation(session, campaignId, sessionId, _applier, current,
                    _previousDerivedSnapshot, statuses, _latestEvidence is null ? null :
                    _latestEvidence with { ForceRoster = forces }, _latestObservations,
                    hooks.Where(h => h.SessionId == sessionId && h.ObservedAt >= _boundary).ToArray(),
                    _boundary, _roster);
                if (Subscribed) ObserveExtras(() => _hostilities.DerivedWithAssists(DateTimeOffset.UtcNow,
                    _previousDerivedSnapshot, current.Snapshot, _lastForces, forces, context.BattleEvents, context.GameLogs, statuses,
                    row => _applier.LoadSiegeAssists(campaignId, row, context.UnitObservations)));
                if (_rebirthCapture is { HasPending: true } rebirth && _feed is { } feed &&
                    _rebirthReceiver is { } receive && ReferenceEquals(receive, Volatile.Read(ref feed.RebirthSubscriber)))
                    ObserveRebirth(() =>
                    {
                        var events = rebirth.Settle(now, current.Snapshot, context);
                        if (events.Length != 0) receive(feed, events);
                    });
                if (_lastRosterCheck == derivationClock && _followups > 0) _followups--;
                _lastTitles = current.PersonTitleIds;
                _lastForces = forces;
                _lastHooks = _probeWriter is null ? hooks.ToArray() : [];
                _pendingDamage = false;
                _lastDerivation = derivationClock;
                _previousDerivedSnapshot = current.Snapshot;
                _writeFailures = 0;
                return TickResult.Next;
            }
            catch (Exception error)
            {
                // 未应用状态继续携带原始事件 ID 重试，不能因后续帧无变化而跳过。
                return WriteFailure("派生战绩写入失败", error);
            }
        }

        private void ObserveRebirth(Action action)
        {
            try { action(); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                System.Diagnostics.Trace.TraceWarning($"阵亡重生证据读取失败：{error.Message}");
                _rebirthBefore = null;
                _rebirthCapture = new BattlefieldRebirthCapture();
            }
        }

        private void ReportProgress(SnapshotDecision decision, DecodedSnapshot current)
        {
            if (decision.PossibleSaveBoundary)
            {
                _previousDerivedSnapshot = current.Snapshot;
                host.SetStatus(RecordCaptureState.Running,
                    $"识别到疑似读档边界（城市变化 {decision.ChangedCities}，武将变化 {decision.ChangedPersonStatuses}），" +
                    "已重设基线且不记战绩。",
                    campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId,
                    exePath: session.ExePath);
            }

            long now = Environment.TickCount64;
            if (now - _lastHeartbeat >= 1000)
            {
                _lastHeartbeat = now;
                host.SetStatus(RecordCaptureState.Running,
                    $"记录中：PID {session.ProcessId}；城市 {current.Snapshot.Cities.Count}，" +
                    $"武将 {current.Snapshot.People.Count}；已记录状态变化 {_sequence} 次{_versionNote}{_probeNote}{_startupNote}",
                    campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId,
                    exePath: session.ExePath);
            }
        }
    }
}
