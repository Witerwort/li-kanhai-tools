using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

internal sealed class CityShuffleBridge : IAsyncDisposable
{
    private const uint Magic = 0x31534643;
    private const int ReadCursor = 24;
    private const int RequestTable = 56;
    private const int RequestSlots = 16;
    private const int RequestSize = 24;
    private const int PageCursor = 28;
    private const int PageOffset = 440;
    private const int PageSize = 3536;
    private const int CampaignEpochOffset = PageOffset + PageSize;
    private const int MailboxSize = CampaignEpochOffset + sizeof(ulong);
    private const int ViewStatusOffset = MailboxSize;
    private const int ViewTickOffset = 3992;
    private const int StatusMailboxSize = ViewTickOffset + sizeof(long);
    internal const int MapOffset = StatusMailboxSize;
    internal const int MapCellsOffset = MapOffset + 16;
    internal const int MapCellCount = 48400;
    internal const ushort MapCityAnchorMask = 64;
    internal const int MapMailboxSize = MapCellsOffset + MapCellCount * sizeof(ushort);
    private const int MapCityCount = 52;
    private const int MapLabelBytes = 192;
    private const int MapLabelsOffset = MapMailboxSize;
    private const int FullMapMailboxSize = MapLabelsOffset + MapCityCount * MapLabelBytes;
    internal const int MapLockCapabilityOffset = FullMapMailboxSize;
    internal const int MapLockCapability = 0x4B4C4F43;
    internal const int PreviewRecoveryCapabilityOffset = MapLockCapabilityOffset + sizeof(int);
    internal const int PreviewRecoveryEpochOffset = PreviewRecoveryCapabilityOffset + sizeof(int);
    internal const int PreviewRecoveryCapability = 0x52535431;
    private const string UpgradeBeforeWriting = "当前组件仅可预览。退出游戏后，在游戏主程序页点击「保存并应用」更新随机换城组件。";
    private const string PreviewRecoveryRequired = "上次换国预览未确认回退。请重新读档；若仍提示，请退出游戏并重新启动。";
    private const int RowSize = 392;
    private const int RowsPerPage = 6;
    private const int TextBytes = 384;
    private const uint Result = 16;
    private const uint RetryConfirmation = 32;
    private const uint RefreshTerritory = 64;

    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private readonly Action<string> _report;
    private readonly Action<string> _reportStatus;
    private readonly Action<string> _reportWarning;
    private readonly WarningFilter _warnings = new();
    private int _disposing;

    internal enum Command : uint
    {
        Open = 1, Factions, Wanderers, Previous, Next, DrawCurrent, DrawAll, Confirm, Cancel, ToggleLock, ToggleEmpty, ToggleMapFaction, ToggleAvoidOriginal
    }

    internal sealed record Request(ulong Generation, uint Revision, Command Command, int RowId);
    internal sealed class MailboxStartingException(string message, Exception? inner = null) : IOException(message, inner);
    internal sealed class WarningFilter
    {
        private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

        internal bool ShouldReport(string warning) => _reported.Add(warning);
    }

    private sealed record DisplayRow(int Id, bool CanLock, string Text);

    private CityShuffleBridge(string executable, Action<string> report, Action<string> reportStatus,
        Action<string>? reportWarning = null)
    {
        _report = report;
        _reportStatus = reportStatus;
        _reportWarning = reportWarning ?? reportStatus;
        _worker = Task.Run(() => Run(executable));
    }

    internal static Task<CityShuffleBridge> StartAsync(string executable, Action<string> report, Action<string> reportStatus,
        Action<string>? reportWarning = null)
    {
        if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
            throw new InvalidOperationException("请先在游戏主程序页选择有效的目标游戏。");
        return Task.FromResult(new CityShuffleBridge(Path.GetFullPath(executable), report, reportStatus, reportWarning));
    }

    public async ValueTask DisposeAsync()
    {
        bool first = Interlocked.Exchange(ref _disposing, 1) == 0;
        if (first)
            _stop.Cancel();
        await _worker;
        if (first)
            _stop.Dispose();
    }

    private void Run(string executable)
    {
        try
        {
            MonitorTarget(executable, () => GameProcessDiscovery.FindCandidates(executable),
                target => RunTarget(target, executable), _reportStatus,
                token => token.WaitHandle.WaitOne(750), _stop.Token, ReportWarning);
        }
        catch (Exception error) when (IsConnectionError(error))
        {
            if (!_stop.IsCancellationRequested)
                _report(error.Message);
        }
    }

    private void ReportWarning(string message)
    {
        if (_warnings.ShouldReport(message))
            _reportWarning(message);
    }

    internal static void MonitorTarget(string executable, Func<IReadOnlyList<GameProcessCandidate>> discover,
        Action<GameProcessCandidate> connectUntilExit, Action<string> reportStatus,
        Func<CancellationToken, bool> wait, CancellationToken stop, Action<string>? reportWarning = null)
    {
        string? lastStatus = null;
        while (!stop.IsCancellationRequested)
        {
            var candidates = discover();
            if (stop.IsCancellationRequested)
                return;
            var matches = candidates.Where(candidate =>
                string.Equals(executable, candidate.ExePath, StringComparison.OrdinalIgnoreCase)).ToArray();
            if (stop.IsCancellationRequested)
                return;
            if (matches.Length == 1)
            {
                connectUntilExit(matches[0]);
                lastStatus = null;
            }
            else
            {
                string? warning = matches.Length > 1
                    ? "所选游戏有多个运行实例。请只保留一个，工具会继续等待。"
                    : candidates.Any(candidate => candidate.ExePath is null &&
                        string.Equals(candidate.ProcessName, Path.GetFileNameWithoutExtension(executable), StringComparison.OrdinalIgnoreCase))
                        ? "无法核对游戏主程序路径。请检查游戏与工具的运行权限。"
                        : null;
                string status = warning ?? "已开启。正在等待所选游戏启动。";
                if (lastStatus != status)
                {
                    lastStatus = status;
                    if (warning is null)
                        reportStatus(status);
                    else
                        (reportWarning ?? reportStatus)(warning);
                }
            }

            if (stop.IsCancellationRequested || wait(stop))
                return;
        }
    }

    private void RunTarget(GameProcessCandidate target, string executable)
    {
        Process game;
        try { game = Process.GetProcessById(target.ProcessId); }
        catch (ArgumentException) { return; } // Exited after discovery.

        using (game)
        {
            using var exited = new CancellationTokenSource();
            game.Exited += OnExit;
            bool watching = false;
            try
            {
                game.EnableRaisingEvents = true;
                watching = true;
                if (exited.IsCancellationRequested || _stop.IsCancellationRequested)
                    return;
                if (!string.Equals(executable, game.MainModule?.FileName, StringComparison.OrdinalIgnoreCase))
                    return;

                using var ownership = new Mutex(false, $"Local\\KanhaiCityShuffle.Tool.v1.{target.ProcessId}");
                try
                {
                    if (!ownership.WaitOne(0))
                        throw new InvalidOperationException("另一份栗子看海工具正在为本战局提供随机换城。");
                }
                catch (AbandonedMutexException)
                {
                    // The previous tool exited without clearing its client registration.
                }

                try
                {
                    using var sessionStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token, exited.Token);
                    ConnectWhenReady(() => RunMailbox(game, executable, sessionStop.Token),
                        _reportStatus, token => token.WaitHandle.WaitOne(750), sessionStop.Token,
                        token => token.WaitHandle.WaitOne(3000));
                }
                finally
                {
                    ownership.ReleaseMutex();
                }
            }
            catch (Exception error) when (IsConnectionError(error))
            {
                if (_stop.IsCancellationRequested || exited.IsCancellationRequested || game.HasExited)
                    return;
                if (!watching)
                    throw;
                ReportWarning(error.Message);
                // Do not take over a running instance after a failed attachment.
                WaitHandle.WaitAny([_stop.Token.WaitHandle, exited.Token.WaitHandle]);
            }
            finally
            {
                game.Exited -= OnExit;
            }

            void OnExit(object? sender, EventArgs args)
            {
                try { exited.Cancel(); }
                catch (ObjectDisposedException) { } // An exit callback may already be queued during teardown.
            }
        }
    }

    internal static void ConnectWhenReady(Action connect, Action<string> reportStatus,
        Func<CancellationToken, bool> wait, CancellationToken stop, Func<CancellationToken, bool>? waitLong = null)
    {
        const int slowAfterRetries = 16;
        int retries = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                connect();
                return;
            }
            catch (MailboxStartingException error)
            {
                if (stop.IsCancellationRequested)
                    return;
                if (retries == 0)
                    reportStatus("已找到所选游戏。正在等待原生组件就绪。");
                if (retries == slowAfterRetries)
                    reportStatus($"{error.Message} 工具会继续等待所选游戏的组件就绪。");
                if (stop.IsCancellationRequested ||
                    (retries >= slowAfterRetries ? waitLong ?? wait : wait)(stop))
                    return;
                if (retries <= slowAfterRetries)
                    retries++;
            }
        }
    }

    private static bool IsConnectionError(Exception error) =>
        error is IOException or InvalidDataException or InvalidOperationException or ArgumentException or
            System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException or RecordCaptureException;

    private void RunMailbox(Process game, string executable, CancellationToken sessionStop)
    {
        if (sessionStop.IsCancellationRequested)
            return;
        using var mapping = OpenMailbox(game.Id);
        using var wire = mapping.CreateViewAccessor(0, 0);
        if (wire.Capacity < MailboxSize)
            throw new InvalidOperationException("当前游戏的随机换城组件版本过旧，请重新部署。");
        long gameCreated = game.StartTime.ToFileTimeUtc();
        if (wire.ReadUInt32(0) != Magic || wire.ReadInt32(4) != game.Id || wire.ReadInt64(8) != gameCreated)
            throw new MailboxStartingException("当前游戏的随机换城运行组件尚未就绪。");
        uint cursor = wire.ReadUInt32(20);
        wire.Write(ReadCursor, cursor);
        wire.Write(32, Environment.TickCount64);
        wire.Write(16, Environment.ProcessId);
        Session? session = null;
        try
        {
            session = new Session(wire, () =>
            {
                using var reader = OpenReader(game.Id, executable, false);
                return reader.LoadCityShuffleSource();
            }, (source, draft, requireAction, requireCampaign) =>
            {
                using var reader = OpenForNewMutation();
                reader.ConfirmCityShuffle(source, draft, requireAction, requireCampaign, session!.ClearRecoveredMutation);
            }, () =>
            {
                if (sessionStop.IsCancellationRequested)
                    throw new IOException("随机换城已停用。");
            }, (source, preview, requireAction, requireCampaign) =>
            {
                using var reader = OpenForNewMutation();
                return reader.ApplyCityShuffleLivePreview(source, preview, requireAction, requireCampaign,
                    session!.ClearRecoveredMutation);
            }, (writes, requireCampaign) =>
            {
                using var reader = OpenReader(game.Id, executable, true);
                var source = session!.SourceForRestore ??
                    throw new IOException("原换城预览的战局快照已失效，无法安全回退。");
                reader.RestoreCityShuffleLivePreview(writes, requireCampaign, source);
            }, ReportWarning, source =>
            {
                try
                {
                    using var reader = OpenReader(game.Id, executable, false);
                    if (source.CityGraph?.SameAs(reader.ReadCityShuffleGraph(source.Cities)) != true)
                        throw new CityShufflePreflightException("城市邻接与预览时不同，请关闭后重新读取。");
                }
                catch (Exception error) when (error is (IOException or InvalidDataException) and not CityShufflePreflightException)
                {
                    throw new CityShufflePreflightException($"无法复核本局城市邻接。{error.Message}");
                }
            }, replaceLivePreview: (source, preview, previous, requireAction, requireCampaign) =>
            {
                try
                {
                    using var reader = OpenReader(game.Id, executable, true);
                    return reader.ReplaceCityShuffleLivePreview(source, preview, previous, requireAction, requireCampaign);
                }
                catch (Exception error) when (error is (IOException or InvalidDataException or InvalidOperationException or
                                             System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException) and
                                             not NativeGameReader.CityShufflePreviewMutationUncertainException and not CityShufflePreflightException)
                {
                    throw new CityShufflePreflightException($"{error.Message} 本次换城保留原预览。");
                }
            }, verifyAppliedPreview: (source, writes, requireCampaign) =>
            {
                using var reader = OpenReader(game.Id, executable, false);
                reader.VerifyCityShuffleLivePreview(source, writes, requireCampaign);
            });
            if (session.RecoveryBlocked)
                ReportWarning(PreviewRecoveryRequired);

            NativeGameReader OpenForNewMutation()
            {
                try { return OpenReader(game.Id, executable, true); }
                catch
                {
                    session!.ClearRecoveredMutation();
                    throw;
                }
            }
            int lastStatus = -1;
            while (!sessionStop.IsCancellationRequested)
            {
                long now = Environment.TickCount64;
                wire.Write(32, now);
                int status = ReadNativeStatus(wire, now);
                if (status != lastStatus)
                {
                    lastStatus = status;
                    if (session.RecoveryBlocked)
                        ReportWarning(PreviewRecoveryRequired);
                    else if (IsNativeViewFailure(status))
                        ReportWarning(DescribeNativeStatus(status));
                    else
                        _reportStatus(session.SupportsRecovery ? DescribeNativeStatus(status) : UpgradeBeforeWriting);
                }
                uint published = wire.ReadUInt32(20);
                if (published - cursor > RequestSlots)
                    throw new InvalidDataException("随机换城的原生指令队列无法同步，请重新启用。");
                while (cursor != published && !sessionStop.IsCancellationRequested)
                {
                    int offset = RequestTable + (int)(cursor % RequestSlots) * RequestSize;
                    var request = new Request(wire.ReadUInt64(offset), wire.ReadUInt32(offset + 8),
                        (Command)wire.ReadUInt32(offset + 12), wire.ReadInt32(offset + 16));
                    session.Handle(request);
                    wire.Write(ReadCursor, ++cursor);
                }
                sessionStop.WaitHandle.WaitOne(20);
            }
        }
        finally
        {
            try { session?.DisposeLivePreview(); }
            finally
            {
                wire.Write(16, 0);
                wire.Write(32, 0L);
            }
        }
    }

    internal static int ReadNativeStatus(MemoryMappedViewAccessor wire, long now)
    {
        if (wire.Capacity < StatusMailboxSize)
            return 0;
        int status = wire.ReadInt32(ViewStatusOffset);
        long lastTick = wire.ReadInt64(ViewTickOffset);
        if (status is >= 3 and <= 7 && (lastTick <= 0 || lastTick > now || now - lastTick > 1500))
            return 2;
        return status;
    }

    internal static bool IsNativeViewFailure(int status) => status is 3 or 4 or 6;

    internal static string DescribeNativeStatus(int status) => status switch
    {
        1 => "已连接。地图尚未就绪，请进入目标战局。",
        2 => "已连接。请回到可下达命令的玩家策略阶段。",
        3 => "已连接。暂未找到可接收点击的游戏窗口。",
        4 => "已连接。游戏未能创建随机换城入口，可重新进入战局后再试。",
        5 => "已启用。游戏右上方天平左侧的「随机换城」按钮已挂载。",
        6 => "已连接。游戏入口已挂载，名单未能打开，可重新进入战局后再试。",
        7 => "已连接。正在等待游戏地图及原生界面就绪。",
        _ => "已连接。当前组件未提供按钮状态，请退出游戏后部署新版原生组件。"
    };

    private static MemoryMappedFile OpenMailbox(int processId)
    {
        try { return MemoryMappedFile.OpenExisting($"Local\\KanhaiCityShuffle.v1.{processId}", MemoryMappedFileRights.ReadWrite); }
        catch (FileNotFoundException error)
        {
            throw new MailboxStartingException("当前游戏未加载支持随机换城的原生运行组件，请先通过工具应用新版组件并重启游戏。", error);
        }
    }

    private static NativeGameReader OpenReader(int processId, string executable, bool writable)
    {
        var reader = new NativeGameReader(processId, writable);
        if (string.Equals(reader.ExecutablePath, executable, StringComparison.OrdinalIgnoreCase))
            return reader;
        reader.Dispose();
        throw new IOException("游戏主程序已变化，请重新启用随机换城。");
    }

    internal static NativeGameReader.CityShuffleGateAssessment AssessPreviewGates(
        NativeGameReader.CityShuffleSource source, CityShufflePreview preview)
    {
        var previous = preview.Factions.SelectMany(row => row.OriginalCityIds.Select(city => (city, row.Id)))
            .ToDictionary(entry => entry.city, entry => entry.Id);
        var desired = preview.Factions.SelectMany(row => row.TargetCityIds.Select(city => (city, row.Id)))
            .ToDictionary(entry => entry.city, entry => entry.Id);
        var changes = previous.Keys.Concat(desired.Keys).Distinct().Select(city =>
            new NativeGameReader.CityShuffleOwnershipChange(city, previous.GetValueOrDefault(city),
                desired.GetValueOrDefault(city), 0, 0, 0, 0)).ToArray();
        return NativeGameReader.AssessCityShuffleGateChanges(source.Land?.Gates ?? [], changes);
    }

    internal static ushort[] BuildMapPreview(NativeGameReader.CityShuffleSource source, CityShufflePreview preview,
        NativeGameReader.CityShuffleGateAssessment? gateAssessment = null, bool includeCityAnchors = true)
    {
        var map = new ushort[MapCellCount];
        Array.Fill(map, ushort.MaxValue);
        var original = preview.Factions.SelectMany(row => row.OriginalCityIds.Select(city => (city, row.Id)))
            .ToDictionary(entry => entry.city, entry => entry.Id);
        var proposed = preview.Factions.SelectMany(row => row.TargetCityIds.Select(city => (city, row)))
            .ToDictionary(entry => entry.city, entry => entry.row);
        var gates = source.Land?.Gates.ToDictionary(gate => gate.Id) ?? new();
        var assessment = gateAssessment ?? AssessPreviewGates(source, preview);
        var gateChanges = assessment.Changes.ToDictionary(change => change.Gate.Id);
        for (int i = 0; i < map.Length; ++i)
        {
            var cell = source.MapCells[i];
            if (cell.CityId <= 0)
                continue;
            int before = original.GetValueOrDefault(cell.CityId);
            var row = proposed.GetValueOrDefault(cell.CityId);
            if (gates.TryGetValue(cell.GateId, out var gate))
            {
                if (assessment.BlockedRegions.Contains(gate.RegionId) || gate.ForceId >= 46)
                    continue;
                int next = gateChanges.TryGetValue(gate.Id, out var change) ? change.NewOwner : gate.ForceId;
                if (next != (row?.Id ?? 0))
                    continue;
                before = gate.ForceId;
            }
            if (!NativeGameReader.CanRetagCityShuffleCell(cell, before, row is not null))
                continue;
            map[i] = row is null ? (ushort)(60 << 8) : MapValue(source, row);
        }
        foreach (var (city, row) in proposed)
            if (source.MapCityAnchors.TryGetValue(city, out int cell) && cell is >= 0 and < MapCellCount &&
                source.MapCells[cell].GateId == 0)
                map[cell] = (ushort)(MapValue(source, row) | (includeCityAnchors ? MapCityAnchorMask : 0));
        return map;

        static ushort MapValue(NativeGameReader.CityShuffleSource source, CityShuffleFactionRow row) =>
            (ushort)((source.MapColors[row.Id] << 8) | (row.IsLocked ? 128 : 0) | row.Id);
    }

    internal sealed class Session(MemoryMappedViewAccessor wire,
        Func<NativeGameReader.CityShuffleSource> read,
        Action<NativeGameReader.CityShuffleSource, CityShuffleDraft, Action, Action> confirm,
        Action? requireEnabled = null,
        Func<NativeGameReader.CityShuffleSource, CityShufflePreview, Action, Action, IReadOnlyList<NativeGameReader.LiveWriteRecord>>? applyLivePreview = null,
        Action<IReadOnlyList<NativeGameReader.LiveWriteRecord>, Action>? restoreLivePreview = null,
        Action<string>? reportFailure = null,
        Action<NativeGameReader.CityShuffleSource>? verifyAdjacency = null,
        Func<NativeGameReader.CityShuffleSource, CityShufflePreview, IReadOnlyList<NativeGameReader.LiveWriteRecord>,
            Action, Action, IReadOnlyList<NativeGameReader.LiveWriteRecord>>? replaceLivePreview = null,
        Action<NativeGameReader.CityShuffleSource, IReadOnlyList<NativeGameReader.LiveWriteRecord>, Action>?
            verifyAppliedPreview = null)
    {
        private NativeGameReader.CityShuffleSource? _source;
        private CityShuffleDraft? _draft;
        private ulong _generation;
        private ulong _campaignEpoch;
        private uint _revision;
        private bool _showWanderers;
        private bool _includeEmpty;
        private bool _avoidOriginal;
        private int _page;
        private IReadOnlyList<NativeGameReader.LiveWriteRecord> _appliedWrites = [];
        private uint _appliedRevision;
        private bool _territoryPreview;
        private bool _unsafeReplacement;
        internal NativeGameReader.CityShuffleSource? SourceForRestore => _source;
        private bool _hasLivePreview;
        private bool _ownsRecoveryMark;

        internal bool SupportsRecovery =>
            wire.Capacity >= PreviewRecoveryEpochOffset + sizeof(ulong) &&
            wire.ReadInt32(PreviewRecoveryCapabilityOffset) == PreviewRecoveryCapability;

        private ulong RecoveryMark => SupportsRecovery ? wire.ReadUInt64(PreviewRecoveryEpochOffset) : 0;

        internal bool RecoveryBlocked => RecoveryMark != 0 &&
            (_unsafeReplacement || _appliedWrites.Count == 0 || _campaignEpoch != wire.ReadUInt64(CampaignEpochOffset));

        private void MarkMutation()
        {
            if (!SupportsRecovery)
                throw new CityShufflePreflightException(UpgradeBeforeWriting);
            RequireCampaign();
            if (RecoveryMark != 0)
                throw new IOException(PreviewRecoveryRequired);
            wire.Write(PreviewRecoveryEpochOffset, _campaignEpoch);
            _ownsRecoveryMark = true;
            Thread.MemoryBarrier();
            RequireCampaign();
        }

        internal void ClearRecoveredMutation()
        {
            if (_ownsRecoveryMark && _campaignEpoch != 0 && RecoveryMark == _campaignEpoch)
                wire.Write(PreviewRecoveryEpochOffset, 0UL);
            _ownsRecoveryMark = false;
        }

        private void ApplyTrackedPreview(CityShufflePreview preview)
        {
            MarkMutation();
            _appliedWrites = applyLivePreview!(_source!, preview, RequireLivePreviewAction, RequireCampaign);
            _hasLivePreview = true;
            _territoryPreview = preview.Factions.Any(row => !row.OriginalCityIds.SequenceEqual(row.TargetCityIds));
            if (_appliedWrites.Count == 0)
                ClearRecoveredMutation();
        }

        private void ReplaceTrackedPreview(CityShufflePreview preview)
        {
            RequireLivePreviewAction();
            if (_appliedWrites.Count == 0)
            {
                ApplyTrackedPreview(preview);
                return;
            }
            if (!_ownsRecoveryMark || RecoveryMark != _campaignEpoch)
                throw new NativeGameReader.CityShufflePreviewMutationUncertainException(
                    new IOException(PreviewRecoveryRequired));
            var next = replaceLivePreview!(_source!, preview, _appliedWrites, RequireLivePreviewAction, RequireCampaign);
            _appliedWrites = next;
            _territoryPreview = preview.Factions.Any(row => !row.OriginalCityIds.SequenceEqual(row.TargetCityIds));
            if (next.Count == 0)
                ClearRecoveredMutation();
        }

        internal void DisposeLivePreview()
        {
            bool restored = RestoreLivePreviewSafe();
            if (restored && _generation != 0)
                Send(_generation, 0, RefreshTerritory, "", []);
            CloseDraft();
        }

        internal void Handle(Request request)
        {
            if (request.Command == Command.Cancel)
            {
                if (_generation == request.Generation)
                {
                    bool restored = RestoreLivePreviewSafe();
                    if (_appliedWrites.Count != 0)
                        return;
                    CloseDraft();
                    if (restored)
                        Send(request.Generation, 0, RefreshTerritory, "", []);
                }
                return;
            }
            if (request.Generation == 0 || request.Generation != wire.ReadUInt64(40))
                return;

            uint extraFlags = 0;
            CityShufflePreview? beforeDraw = null;
            bool hadLivePreview = false;
            try
            {
                requireEnabled?.Invoke();
                if (request.Command == Command.Open)
                {
                    OpenDraft(request.Generation);
                    PublishPreview();
                    return;
                }
                if (_draft is null || request.Generation != _generation)
                    return;
                if (_unsafeReplacement)
                    throw new IOException(PreviewRecoveryRequired);
                if (request.Revision != _revision)
                {
                    PublishPreview(request.Command == Command.Confirm ? RetryConfirmation : 0,
                        "预览已更新，请核对目前显示的结果。");
                    return;
                }
                if (request.Command == Command.Confirm)
                {
                    if (!SupportsRecovery)
                    {
                        PublishPreview(RetryConfirmation, UpgradeBeforeWriting);
                        return;
                    }
                    var preview = _draft.Snapshot();
                    if (AssessPreviewGates(_source!, preview).BlockReason is { } conflict)
                        throw new CityShufflePreflightException(conflict);
                    bool forceMoved = preview.Factions.Any(row => !row.OriginalCityIds.SequenceEqual(row.TargetCityIds));
                    bool alreadyApplied = _hasLivePreview && _appliedRevision == _revision;
                    if (forceMoved)
                        CityShuffleDraft.ValidateFactionConnectivity(preview, _source!.CityGraph);
                    if (alreadyApplied)
                    {
                        if (verifyAppliedPreview is not null)
                            RequireConfirmAction(request.Generation);
                        if (forceMoved)
                        {
                            RequireCampaign();
                            verifyAdjacency?.Invoke(_source!);
                            requireEnabled?.Invoke();
                            RequireCampaign();
                        }
                        if (verifyAppliedPreview is not null)
                        {
                            VerifyAppliedPreview();
                            RequireConfirmAction(request.Generation);
                        }
                        _draft.Confirm(_ => { });
                        _appliedWrites = [];
                        _hasLivePreview = false;
                        _appliedRevision = 0;
                        ClearRecoveredMutation();
                    }
                    else
                    {
                        RestoreLivePreviewStrict();
                        MarkMutation();
                        ConfirmDraft(request.Generation);
                        ClearRecoveredMutation();
                    }
                    Complete(request.Generation, "已应用最后一次预览。",
                        forceMoved && (!alreadyApplied || replaceLivePreview is null) ? RefreshTerritory : 0);
                    return;
                }
                bool isDraw = request.Command is Command.DrawAll or Command.DrawCurrent;
                if (isDraw)
                {
                    beforeDraw = _draft.Snapshot();
                    hadLivePreview = _hasLivePreview;
                }
                Interact(request);
                var afterDraw = isDraw ? _draft.Snapshot() : null;
                bool factionChanged = beforeDraw is not null && afterDraw is not null &&
                    !beforeDraw.Factions.Zip(afterDraw.Factions).All(pair =>
                        pair.First.TargetCityIds.Order().SequenceEqual(pair.Second.TargetCityIds.Order()));
                bool sameDraw = beforeDraw is not null && afterDraw is not null && !factionChanged &&
                    beforeDraw.Wanderers.SequenceEqual(afterDraw.Wanderers);
                if (isDraw && SupportsRecovery && applyLivePreview is not null && restoreLivePreview is not null)
                {
                    var preview = afterDraw!;
                    if (replaceLivePreview is null && RestoreLivePreviewStrict())
                        extraFlags |= RefreshTerritory;
                    if (AssessPreviewGates(_source!, preview).BlockReason is { } conflict)
                        throw new CityShufflePreflightException(conflict);
                    if (replaceLivePreview is null)
                    {
                        ApplyTrackedPreview(preview);
                        extraFlags |= RefreshTerritory;
                    }
                    else if (!sameDraw)
                    {
                        if (_hasLivePreview)
                            ReplaceTrackedPreview(preview);
                        else
                            ApplyTrackedPreview(preview);
                        if (factionChanged)
                            extraFlags |= RefreshTerritory;
                    }
                }
                string? drawStatus = sameDraw && (replaceLivePreview is not null || _source!.CityGraph is not null)
                    ? "本次重抽未改变当前预览。" : null;
                PublishPreview(extraFlags, drawStatus);
                if (_hasLivePreview)
                    _appliedRevision = _revision;
            }
            catch (CityShufflePreflightException error)
            {
                if (_appliedWrites.Count == 0)
                    ClearRecoveredMutation();
                if (beforeDraw is not null)
                {
                    _draft!.RestoreRejectedDraw(beforeDraw);
                    if (hadLivePreview && !_hasLivePreview && applyLivePreview is not null)
                    {
                        try
                        {
                            ApplyTrackedPreview(beforeDraw);
                            extraFlags |= RefreshTerritory;
                        }
                        catch (Exception restoreError) when (restoreError is IOException or InvalidDataException or
                            InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException or
                            NotSupportedException or RecordCaptureException)
                        {
                            Complete(request.Generation, $"无法恢复上一次换国预览：{restoreError.Message}", extraFlags);
                            return;
                        }
                    }
                }
                PublishPreview(RetryConfirmation | extraFlags, error.Message);
                if (_hasLivePreview)
                    _appliedRevision = _revision;
            }
            catch (NativeGameReader.CityShufflePreviewMutationUncertainException error)
            {
                _unsafeReplacement = true;
                System.Diagnostics.Trace.WriteLine(error);
                string status = request.Command == Command.Confirm
                    ? "无法确认当前换国预览。请重新读档；若仍提示，请退出游戏并重新启动。"
                    : PreviewRecoveryRequired;
                reportFailure?.Invoke(status);
                Complete(request.Generation, status);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or
                                          System.ComponentModel.Win32Exception or UnauthorizedAccessException or NotSupportedException or
                                          RecordCaptureException)
            {
                bool restored = RestoreLivePreviewSafe();
                string message = RecoveryBlocked ? PreviewRecoveryRequired : error.Message.Contains("请重新读档", StringComparison.Ordinal)
                    ? "本次写入未能完整回退，请重新读档。" : error.Message;
                Complete(request.Generation, message, extraFlags | (restored ? RefreshTerritory : 0));
            }
        }

        private void RequireCampaign()
        {
            if (wire.ReadInt32(16) != Environment.ProcessId || _campaignEpoch == 0 ||
                wire.ReadUInt64(CampaignEpochOffset) != _campaignEpoch)
                throw new IOException("原战局已切换，无法继续写入或回退。");
        }

        private void RequireLivePreviewAction()
        {
            requireEnabled?.Invoke();
            RequireCampaign();
            if (wire.ReadUInt64(40) != _generation)
                throw new IOException("随机换城会话已失效。");
            wire.Write(32, Environment.TickCount64);
        }

        private bool RestoreLivePreviewStrict()
        {
            if (_unsafeReplacement)
                throw new IOException(PreviewRecoveryRequired);
            if (_appliedWrites.Count == 0 || restoreLivePreview is null)
            {
                _appliedWrites = [];
                _hasLivePreview = false;
                _appliedRevision = 0;
                _territoryPreview = false;
                return false;
            }
            bool territory = replaceLivePreview is null || _territoryPreview;
            restoreLivePreview(_appliedWrites, RequireCampaign);
            ClearRecoveredMutation();
            _appliedWrites = [];
            _hasLivePreview = false;
            _appliedRevision = 0;
            _territoryPreview = false;
            return territory;
        }

        private bool RestoreLivePreviewSafe()
        {
            try
            {
                return RestoreLivePreviewStrict();
            }
            catch (Exception error)
            {
                const string message = PreviewRecoveryRequired;
                System.Diagnostics.Trace.WriteLine($"{message} {error.Message}");
                reportFailure?.Invoke(message);
                return false;
            }
        }

        private void OpenDraft(ulong generation)
        {
            if (_campaignEpoch == wire.ReadUInt64(CampaignEpochOffset))
                RestoreLivePreviewStrict();
            if (RecoveryMark != 0)
                throw new IOException(PreviewRecoveryRequired);
            CloseDraft();
            _generation = generation;
            _campaignEpoch = wire.ReadUInt64(CampaignEpochOffset);
            if (_campaignEpoch == 0)
                throw new IOException("战局代次尚未就绪，请重新打开随机换城。");
            _revision = 0;
            _showWanderers = false;
            _includeEmpty = false;
            _avoidOriginal = true;
            _page = 0;
            _source = read();
            if (_campaignEpoch != wire.ReadUInt64(CampaignEpochOffset))
                throw new IOException("战局已切换，请重新打开随机换城。");
            _draft = _source.CreateDraft();
        }

        private void ConfirmDraft(ulong generation)
        {
            RequireConfirmAction(generation);
            confirm(_source!, _draft!, () => RequireConfirmAction(generation), RequireCampaign);
        }

        private void RequireConfirmAction(ulong generation)
        {
            requireEnabled?.Invoke();
            RequireCampaign();
            if (wire.ReadUInt64(40) != generation || wire.ReadUInt64(48) != generation)
                throw new IOException("随机换城确认已失效。");
            wire.Write(32, Environment.TickCount64);
        }

        private void VerifyAppliedPreview()
        {
            try
            {
                bool ownsWrites = _appliedWrites.Count != 0;
                if (ownsWrites ? !_ownsRecoveryMark || RecoveryMark != _campaignEpoch : RecoveryMark != 0)
                    throw new IOException(PreviewRecoveryRequired);
                verifyAppliedPreview!(_source!, _appliedWrites, RequireCampaign);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or
                                          System.ComponentModel.Win32Exception or UnauthorizedAccessException or
                                          NotSupportedException or RecordCaptureException)
            {
                throw new NativeGameReader.CityShufflePreviewMutationUncertainException(error);
            }
        }

        private void Interact(Request request)
        {
            var draft = _draft!;
            switch (request.Command)
            {
                case Command.Factions:
                case Command.Wanderers:
                    _showWanderers = request.Command == Command.Wanderers;
                    _page = 0;
                    break;
                case Command.Previous: _page--; break;
                case Command.Next: _page++; break;
                case Command.DrawCurrent:
                    if (_showWanderers) draft.DrawWanderers(Random.Shared);
                    else if (_source!.CityGraphIssue is { } adjacencyError)
                        throw new CityShufflePreflightException(adjacencyError);
                    else if (_source!.FactionBlockReason is null)
                        draft.DrawFactions(Random.Shared, _includeEmpty, _avoidOriginal);
                    break;
                case Command.DrawAll:
                    if (_source!.CityGraphIssue is { } graphError)
                        throw new CityShufflePreflightException(graphError);
                    if (_source.FactionBlockReason is null)
                        draft.DrawAll(Random.Shared, _includeEmpty, _avoidOriginal);
                    else
                        draft.DrawWanderers(Random.Shared);
                    break;
                case Command.ToggleEmpty:
                    if (!_showWanderers && wire.Capacity >= MapMailboxSize)
                        _includeEmpty = !_includeEmpty;
                    break;
                case Command.ToggleAvoidOriginal:
                    if (!_showWanderers && wire.Capacity >= MapMailboxSize)
                        _avoidOriginal = !_avoidOriginal;
                    break;
                case Command.ToggleMapFaction:
                    if (!_showWanderers && wire.Capacity >= MapMailboxSize &&
                        draft.Snapshot().Factions.SingleOrDefault(row => row.Id == request.RowId) is { } faction)
                        draft.SetFactionLocked(faction.Id, !faction.IsLocked);
                    break;
                case Command.ToggleLock:
                    var preview = draft.Snapshot();
                    if (_showWanderers)
                        draft.SetWandererLocked(request.RowId, !preview.Wanderers.Single(row => row.Id == request.RowId).IsLocked);
                    else
                        draft.SetFactionLocked(request.RowId, !preview.Factions.Single(row => row.Id == request.RowId).IsLocked);
                    break;
                default:
                    throw new InvalidDataException("无法识别原生随机换城指令。");
            }
        }

        private void PublishPreview(uint extra = 0, string? status = null)
        {
            var source = _source!;
            var preview = _draft!.Snapshot();
            var cityNames = source.Cities.ToDictionary(city => city.City.Id, city => city.City.Name);
            var names = source.Factions.ToDictionary(faction => faction.Id, faction => faction.Name);
            var people = source.Wanderers.ToDictionary(person => (int)person.Officer.Id, person => $"{person.Officer.Name} · {(person.Officer.Status == 8 ? "未发现" : "在野")}");
            var rows = (_showWanderers
                ? preview.Wanderers.Select(row => new DisplayRow(row.Id, true,
                    $"{(row.IsLocked ? "锁" : "　")} {row.Id:D4} {people[row.Id]} → {cityNames[row.TargetCityId]}（原{cityNames[row.OriginalCityId]}）"))
                    .Concat(Skipped(source.SkippedWanderers))
                : preview.Factions.Select(row => new DisplayRow(row.Id, true,
                    $"{names[row.Id]}　{Cities(row.OriginalCityIds)} → {Cities(row.TargetCityIds)}　{Lock(row.IsLocked)}"))
                    .Concat(Skipped(source.SkippedFactions))).ToArray();
            bool nativeMap = !_showWanderers && wire.Capacity >= MapMailboxSize &&
                source.MapCells.Length == MapCellCount && source.MapColors.Count != 0;
            if (nativeMap)
                rows = [];
            int pages = Math.Max(1, (rows.Length + RowsPerPage - 1) / RowsPerPage);
            _page = Math.Clamp(_page, 0, pages - 1);
            bool canDrawFactions = source.FactionBlockReason is null &&
                (preview.Factions.Count(row => !row.IsLocked && row.OriginalCityIds.Count > 0) >= 2 ||
                 preview.Factions.Any(row => !row.IsLocked && row.OriginalCityIds.Count > 0) && _includeEmpty && source.EmptyCityIds.Count > 0);
            bool canDrawWanderers = preview.Wanderers.Any(row => !row.IsLocked) && cityNames.Count > 0;
            bool canDrawCurrent = _showWanderers ? canDrawWanderers : canDrawFactions;
            var gateAssessment = AssessPreviewGates(source, preview);
            bool hasChanges = preview.Factions.Any(row => !row.OriginalCityIds.SequenceEqual(row.TargetCityIds)) ||
                preview.Wanderers.Any(row => row.OriginalCityId != row.TargetCityId);
            uint flags = extra | (_page > 0 ? 1u : 0u) | (_page + 1 < pages ? 2u : 0u) |
                (canDrawCurrent ? 4u : 0u) | (SupportsRecovery && hasChanges && gateAssessment.BlockReason is null ? 8u : 0u) |
                (canDrawFactions || canDrawWanderers ? 128u : 0u);
            flags |= (_includeEmpty ? 256u : 0u) | (_avoidOriginal ? 512u : 0u) | (nativeMap ? 1024u : 0u);
            int kept = preview.Factions.Where(row => !row.IsLocked)
                .Sum(row => row.TargetCityIds.Intersect(row.OriginalCityIds).Count());
            string hint = _showWanderers
                ? canDrawCurrent ? "点击名单切换锁定" : "没有可重抽的未锁定武将"
                : source.FactionBlockReason ?? (nativeMap
                    ? $"点地图锁整组 · 已锁 {preview.Factions.Count(row => row.IsLocked)} 家 · 未锁组保留 {kept} 城"
                    : "旧版组件未提供地图预览，请退出游戏并更新组件。");
            status ??= SupportsRecovery ? gateAssessment.BlockReason : UpgradeBeforeWriting;
            status ??= _showWanderers ? $"在野／未发现　{_page + 1} / {pages} 页　{hint}" : hint;
            Send(_generation, ++_revision, flags, status,
                rows.Skip(_page * RowsPerPage).Take(RowsPerPage).ToArray(),
                nativeMap ? BuildMapPreview(source, preview, gateAssessment,
                    wire.Capacity >= MapLockCapabilityOffset + sizeof(int) &&
                    wire.ReadInt32(MapLockCapabilityOffset) == MapLockCapability) : null,
                nativeMap ? BuildMapLabels(preview, cityNames, names, gateAssessment.BlockReason) : null);

            string Cities(IReadOnlyList<int> ids) => string.Join("、", ids.Select(id => cityNames[id]));
            static string Lock(bool locked) => locked ? "已锁定" : "未锁定";
            static IEnumerable<DisplayRow> Skipped(IReadOnlyList<NativeGameReader.CityShuffleSkipped> candidates) =>
                candidates.Select(row => new DisplayRow(row.Id, false, $"{row.Name}　跳过 · {row.Reason}"));
        }

        private static string[] BuildMapLabels(CityShufflePreview preview, IReadOnlyDictionary<int, string> cities,
            IReadOnlyDictionary<int, string> factions, string? gateBlockReason)
        {
            var targets = preview.Factions.SelectMany(row => row.TargetCityIds.Select(city => (city, row)))
                .ToDictionary(entry => entry.city, entry => entry.row);
            var labels = new string[MapCityCount];
            foreach (var (id, city) in cities)
            {
                if (id is <= 0 or >= MapCityCount)
                    continue;
                var row = targets.GetValueOrDefault(id);
                labels[id] = row is null ? $"{city}　换国预览：空城" :
                    $"{city}　当前归属：{factions[row.Id]}　{(row.IsLocked ? "已锁定" : "未锁定")}";
            }
            if (gateBlockReason is not null)
                for (int id = 1; id < labels.Length; ++id)
                    if (!string.IsNullOrEmpty(labels[id]))
                        labels[id] += $"　{gateBlockReason}";
            return labels;
        }

        private void Complete(ulong generation, string status, uint flags = 0)
        {
            if (_appliedWrites.Count == 0)
                CloseDraft();
            else if (!_unsafeReplacement)
                status = "本次换国预览未能回退，请重新读档。";
            Send(generation, 0, Result | flags, status, []);
        }

        private void CloseDraft()
        {
            _draft?.Cancel();
            _draft = null;
            _source = null;
            _generation = 0;
            _campaignEpoch = 0;
            _ownsRecoveryMark = false;
            _appliedWrites = [];
            _hasLivePreview = false;
            _appliedRevision = 0;
            _territoryPreview = false;
            _unsafeReplacement = false;
        }

        private void Send(ulong generation, uint revision, uint flags, string status, DisplayRow[] rows, ushort[]? map = null, string[]? mapLabels = null)
        {
            var bytes = new byte[PageSize];
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, generation);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), revision);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), flags);
            WriteText(status, bytes.AsSpan(16, TextBytes));
            for (int index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                int offset = 16 + TextBytes + index * RowSize;
                BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), row.Id);
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset + 4), row.CanLock ? 1u : 0u);
                WriteText(row.Text, bytes.AsSpan(offset + 8, TextBytes));
            }
            uint next = (wire.ReadUInt32(PageCursor) | 1u);
            wire.Write(PageCursor, next);
            Thread.MemoryBarrier();
            wire.WriteArray(PageOffset, bytes, 0, bytes.Length);
            if (wire.Capacity >= MapMailboxSize)
            {
                wire.Write(MapOffset, generation);
                wire.Write(MapOffset + 8, revision);
                wire.Write(MapOffset + 12, map?.Length ?? 0);
                if (map is not null)
                    wire.WriteArray(MapCellsOffset, map, 0, map.Length);
            }
            if (mapLabels is not null && wire.Capacity >= FullMapMailboxSize)
            {
                var labels = new byte[MapCityCount * MapLabelBytes];
                for (int index = 0; index < mapLabels.Length; ++index)
                    WriteText(mapLabels[index] ?? "", labels.AsSpan(index * MapLabelBytes, MapLabelBytes));
                wire.WriteArray(MapLabelsOffset, labels, 0, labels.Length);
            }
            Thread.MemoryBarrier();
            wire.Write(PageCursor, next + 1);
        }

        private static void WriteText(string text, Span<byte> target)
        {
            Encoding.Unicode.GetEncoder().Convert(text.AsSpan().Trim(), target[..^2], true, out _, out _, out _);
        }
    }
}
