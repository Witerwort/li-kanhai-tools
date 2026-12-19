using System.Buffers.Binary;
using LiKanhaiTools.Native.Records.Capture.Apply;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;
using LiKanhaiTools.Native.Records.Capture.Probes;

namespace LiKanhaiTools.Native.Records.Capture;

internal sealed partial class RecordCaptureHost
{
    // 每次连接独立持有轮询状态。所有更新按帧顺序在同一个异步循环中执行。
    private sealed class CaptureSession(RecordCaptureHost host, ICaptureGameSession session,
        RecorderMemoryLayout layout, RecordDatabase database, long campaignId, long sessionId,
        DecodedSnapshot baseline)
    {
        private enum TickResult { Next, Stop, Retry }

        private readonly OfflineEventWriter _writer = new(database.DatabasePath);
        private readonly DerivedEventApplier _applier = new(database.DatabasePath);
        private readonly ICaptureDerivationEvidence? _evidence = session as ICaptureDerivationEvidence;
        private readonly CaptureObservationWriter _observationWriter = new(campaignId, sessionId, database.DatabasePath);
        private CaptureEvidenceFrame? _latestEvidence;
        private CaptureObservationBatch? _latestObservations;
        private NativeProbeSession? _probe;
        private ProbeEventWriter? _probeWriter;
        private string _probeNote = "";
        private readonly List<ProbeEvent> _uncommittedProbeEvents = [];
        private Dictionary<int, DecodedGameLog> _previousLogs = [];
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
        private string _versionNote = "";

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            PrepareEvidence();
            if (!await StartProbeAsync(cancellationToken).ConfigureAwait(false)) return;
            try
            {
                InitializeLogs();
                ReportStarted();
                await PollAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (_probe is not null) await _probe.StopAsync().ConfigureAwait(false);
            }
        }

        private void PrepareEvidence()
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
            database.RememberNames(campaignId, baseline.PersonNames, placeNames);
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
                    sessionId, database.DatabasePath, hostExe), cancellationToken)
                    .ConfigureAwait(false);
                _probeWriter = new ProbeEventWriter(campaignId, sessionId, database.DatabasePath);
                _probeNote = "；抓捕/单挑探针运行中";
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

        private void InitializeLogs()
        {
            try
            {
                var startupLogs = MemorySnapshotDecoder.ReadGameLogs(session.Memory, session.RootAddress);
                _previousLogs = new Dictionary<int, DecodedGameLog>(startupLogs);
                _logEnabled = true;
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
                $"城市 {baseline.Snapshot.Cities.Count}，武将 {baseline.Snapshot.People.Count}{_versionNote}{_probeNote}",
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
                current = MemorySnapshotDecoder.ReadStableSnapshot(
                    session.Memory, session.RootAddress, layout);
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
            _previous = current.Snapshot;

            var observations = WriteObservations(decision);
            if (observations != TickResult.Next) return observations;
            if (!ReadProbe(out bool probeChanged)) return TickResult.Stop;
            long derivationClock = Environment.TickCount64;
            bool logsChanged = PollLogs(derivationClock);
            if (ShouldDerive(decision, tickStatusEvents.Count, logsChanged, probeChanged, derivationClock)
                && !Derive(current, tickStatusEvents, derivationClock))
                return TickResult.Stop;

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

        private TickResult WriteObservations(SnapshotDecision decision)
        {
            if (_evidence is null) return TickResult.Next;
            try
            {
                _latestEvidence = _evidence.ReadFrame(DateTimeOffset.UtcNow);
                _latestObservations = _observationWriter.WriteFrame(_latestEvidence,
                    saveBoundary: decision.PossibleSaveBoundary);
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
                    var currentLogs = MemorySnapshotDecoder.ReadGameLogs(session.Memory, session.RootAddress);
                    foreach (var (slot, item) in currentLogs.OrderBy(x => x.Key))
                    {
                        if (_previousLogs.TryGetValue(slot, out var old) && old == item) continue;
                        _logSequence++;
                        DateTimeOffset observedAt = DateTimeOffset.UtcNow;
                        _applier.AppendGameLog(campaignId, sessionId, observedAt, item.Slot,
                            item.FirstText, item.SecondText, item.CodesHex, $"{sessionId}:{_logSequence}");
                        changed = true;
                    }
                    _previousLogs = new Dictionary<int, DecodedGameLog>(currentLogs);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
                {
                    _logEnabled = false;
                }
            }
            return changed;
        }

        private bool ShouldDerive(SnapshotDecision decision, int statusCount, bool logsChanged,
            bool probeChanged, long derivationClock)
        {
            return !decision.PossibleSaveBoundary &&
                (statusCount > 0 || decision.ChangedCities > 0 ||
                 decision.ChangedPersonForces > 0 || logsChanged || probeChanged ||
                 derivationClock - _lastDerivation >= 1000);
        }

        private bool Derive(DecodedSnapshot current, List<PrisonerStatusEvidence> tickStatusEvents, long derivationClock)
        {
            try
            {
                ApplyDerivation(session, campaignId, sessionId, _applier, current,
                    _previousDerivedSnapshot, tickStatusEvents, _latestEvidence, _latestObservations);
                _probeWriter?.ReconcileCaptures();
                _lastDerivation = derivationClock;
                _previousDerivedSnapshot = current.Snapshot;
                return true;
            }
            catch (Exception error)
            {
                // 可重试失败仍继续本轮心跳，保留上一次成功派生的快照。
                return WriteFailure("派生战绩写入失败", error) != TickResult.Stop;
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
                    $"武将 {current.Snapshot.People.Count}；已记录状态变化 {_sequence} 次{_versionNote}{_probeNote}",
                    campaignId: campaignId, processId: session.ProcessId, sessionId: sessionId,
                    exePath: session.ExePath);
            }
        }
    }
}
