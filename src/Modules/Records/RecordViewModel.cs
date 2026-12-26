using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal enum RecordChange { Events, Damage, Campaign, Repair, Compact, DeleteBackup }
internal sealed record RecordMutation(RecordChange Kind, IReadOnlyList<long>? Ids = null, RecordDamageKey? Damage = null,
    string? Backup = null, long? CampaignId = null);
internal sealed record RecordCaptureInput(string GamePath, string Database, string Campaign, bool Hook, bool FullSnapshots = false)
{
    public RecordCaptureInput Normalize() => new(GamePath.Trim(), Database.Trim(), Campaign.Trim(), Hook, FullSnapshots);
}
internal sealed record RecordDiagnosticInput(string Database, string HostStatus, bool Connected);

internal sealed partial class RecordViewModel : ObservableState
{
    private readonly IRecordSummaryReader _reader;
    public delegate Task<(Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles,
        string Note)> TableReader(string database, string campaign);

    public delegate Task<(Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles,
        string Note)> PageReader(string database, string campaign, bool battle, string page);

    private readonly PageReader? _readPage;
    private readonly Func<string, string?>? _revision;
    private (string Database, string Campaign, long Id, bool Battle, string? Page, string? Revision)? _display;
    public bool UsesPages => _readPage is not null;

    public RecordViewModel(IRecordSummaryReader summary, TableReader tables, PageReader? pages = null,
        Func<string, string?>? revision = null)
    {
        _reader = summary;
        ReadTables = tables;
        _readPage = pages;
        _revision = revision;
    }

    public Task<SummarySnapshot?> LoadSummaryAsync(RecordRequest request, string? selected,
        bool reload, CancellationToken cancellation = default) =>
        ReadSummaryAsync(request, selected, reload, cancellation, publish: true);

    private async Task<SummarySnapshot?> ReadSummaryAsync(RecordRequest request, string? selected,
        bool reload, CancellationToken cancellation = default, bool publish = false)
    {
        if (IsClosingOrClosed || !Requests.Current(request)) return null;
        cancellation.ThrowIfCancellationRequested();
        long version = _selection;
        SummarySnapshot result;
        try
        {
            result = await _reader.ReadAsync(request.Database, selected, reload, cancellation);
        }
        catch (Exception error) when (!Requests.Current(request) &&
            error is IOException or UnauthorizedAccessException or ArgumentException or RecordReadException)
        {
            return null;
        }
        cancellation.ThrowIfCancellationRequested();
        if (IsClosingOrClosed || version != _selection || !Requests.Current(request)) return null;
        ValidateCampaign(result, selected);
        if (publish) Show(result.Summary);
        return result;
    }

    public TableReader ReadTables { get; }
    public RecordRefresh Requests { get; } = new();
    private string _summary = "";
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    private (string Database, string Campaign, long Id)? _tableSource;

    public void Clear()
    {
        _tableSource = null;
        _display = null;
        Summary = "";
    }

    private void ClearOtherSource((string Database, string Campaign) target, Action? clearTables, long? id = null)
    {
        if (_tableSource is not { } source || (source.Database == target.Database &&
            source.Campaign == target.Campaign && (id is null || id == source.Id))) return;
        Clear();
        clearTables?.Invoke();
    }

    private RecordRequest? _activeRead;

    public async Task<bool> RefreshAsync(Func<(string Database, string Campaign)> selection, bool reload,
        Action<SummarySnapshot> bindSummary, Action<bool, string, RecordTable> bindTable,
        Action<bool> busy, Action<string> status, Action? clearTables = null,
        bool battle = false, string? page = null, bool automatic = false)
    {
        if (IsClosingOrClosed) return false;
        var target = selection();
        var stamp = _readPage is not null ? _revision?.Invoke(target.Database) : null;
        if (automatic && !reload && stamp is not null && _tableSource is { } source &&
            _display == (target.Database, target.Campaign, source.Id, battle, page, stamp) &&
            Requests.CanModify(target.Database, target.Campaign)) return true;
        var request = Requests.Begin(target.Database);
        if (request.Blocked) return false;
        _activeRead = request;
        long version = _selection;
        string? displayed = null;
        bool details = false;
        bool Current() => !IsClosingOrClosed && version == _selection && Requests.Current(request);
        bool Showing(string name) => Current() && selection() == (request.Database, name);
        try
        {
            busy(true);
            status("正在读取战绩数据库…");
            if (!Showing(target.Campaign)) return false;
            ClearOtherSource(target, clearTables);
            if (!Showing(target.Campaign)) return false;
            var result = await ReadSummaryAsync(request, target.Campaign, reload);
            if (!CanBindSummary(result, target.Campaign, Showing)) return false;
            var campaign = result.Summary.Campaign;
            ClearOtherSource((target.Database, campaign.Name), clearTables, campaign.Id);
            if (!Showing(target.Campaign)) return false;
            bindSummary(result);
            if (!Showing(campaign.Name)) return false;
            _tableSource = (target.Database, campaign.Name, campaign.Id);
            Show(result.Summary);
            if (!Showing(campaign.Name)) return false;
            details = true;
            if (_readPage is not null && page is not null)
            {
                status($"正在读取“{campaign.Name}”的{page}…");
                if (!Showing(campaign.Name)) return false;
                var payload = await _readPage(request.Database, campaign.Name, battle, page);
                if (!Showing(campaign.Name)) return false;
                if ((battle ? payload.Queries : payload.Battles).Count != 0 ||
                    !RecordPages.HasPages(battle ? payload.Battles : payload.Queries, [page]))
                    throw new InvalidDataException("战绩页不匹配，请重新读取。");
                var table = (battle ? payload.Battles : payload.Queries)[page];
                if (table.CampaignId.HasValue && table.CampaignId != campaign.Id)
                    throw new InvalidDataException("存档已更换，请重新读取。");
                bindTable(battle, page, table);
                if (!Showing(campaign.Name)) return false;
                if (RecordPages.Failed(table)) throw new InvalidDataException(payload.Note);
                displayed = campaign.Name;
                if (stamp is not null && stamp == _revision?.Invoke(target.Database))
                    _display = (target.Database, campaign.Name, campaign.Id, battle, page, stamp);
                else _display = null;
                status($"已读取“{campaign.Name}”的{page}。" + payload.Note +
                    (page == RecordPageNames.BattleDetails ? " 显示最近一万条关键战绩。" : ""));
            }
            else if (_readPage is not null)
            {
                status($"已读取“{campaign.Name}”的摘要。");
                return true;
            }
            else
            {
                status($"已读取“{campaign.Name}”，正在加载七页查询…");
                if (!Showing(campaign.Name)) return false;
                var payload = await ReadTables(request.Database, campaign.Name);
                displayed = BindPages(payload, campaign.Name, Showing, bindTable, status);
            }
        }
        catch (Exception error)
        {
            if (Current()) status(ReadFailure(details, error));
        }
        finally { FinishRead(request, displayed, busy); }
        return displayed is not null && Showing(displayed);
    }

    private static bool CanBindSummary([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] SummarySnapshot? result,
        string campaign, Func<string, bool> showing) => result is not null && showing(campaign);

    private static void ValidateCampaign(SummarySnapshot result, string? selected)
    {
        var campaign = result.Summary.Campaign;
        var expected = selected;
        if (result.Campaigns is { } all)
        {
            if (!all.Any(item => item.Id == campaign.Id && item.Name == campaign.Name))
                throw new InvalidDataException("战绩摘要与存档列表不符，请重新读取。");
            // 全量重读时已删除的存档按读取器约定回退到列表首项。
            if (!all.Any(item => item.Name == selected)) expected = all[0].Name;
        }
        if (string.IsNullOrWhiteSpace(campaign.Name) ||
            !string.IsNullOrWhiteSpace(expected) && campaign.Name != expected)
            throw new InvalidDataException("战绩摘要与所选存档不符，请重新读取。");
    }

    private static string? BindPages((Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles,
        string Note) payload, string name, Func<string, bool> showing, Action<bool, string, RecordTable> bindTable,
        Action<string> status)
    {
        if (!showing(name)) return null;
        if (!RecordPages.HasPages(payload.Queries, RecordPages.Queries) ||
            !RecordPages.HasPages(payload.Battles, RecordPages.Battles))
            throw new InvalidDataException("缺少查询页或战绩表，请重新读取。");

        var pages = RecordPages.Queries.Select(name => (Battle: false, Name: name, Table: payload.Queries[name]))
            .Concat(RecordPages.Battles.Select(name => (Battle: true, Name: name, Table: payload.Battles[name]))).ToArray();
        foreach (var page in pages)
        {
            if (!showing(name)) return null;
            bindTable(page.Battle, page.Name, page.Table);
        }
        if (!showing(name)) return null;
        if (pages.Any(page => RecordPages.Failed(page.Table)))
        {
            status("读取明细失败：部分页面无法读取，暂不可修改。" + payload.Note);
            return null;
        }
        status($"已读取“{name}”的七页查询与战绩表。{payload.Note}");
        return showing(name) ? name : null;
    }

    private static string ReadFailure(bool details, Exception error) =>
        details ? "读取明细失败：" + error.Message :
        error is RecordReadException ? error.Message : "无法读取数据库：" + error.Message;

    private void FinishRead(RecordRequest request, string? displayed, Action<bool> busy)
    {
        if (Requests.Current(request)) Requests.Complete(request, displayed);
        if (ReferenceEquals(_activeRead, request))
        {
            _activeRead = null;
            if (!IsClosingOrClosed) busy(false);
        }
    }

    private readonly LatestRequest _captureRefresh = new();
    private bool _running;
    private long _captureRun;

    // 折叠不代表停止采集。保留运行边沿，返回后同一会话的心跳不再触发首次刷新。
    public void InvalidateCaptureRefresh() => _captureRefresh.Invalidate();

    public void StopPolling()
    {
        InvalidateCaptureRefresh();
        _running = false;
        InvalidateReports();
    }

    public Task CaptureChangedAsync(bool running, bool loaded, Func<Task> delay, Func<bool> eligible,
        Func<Task> refresh) => CaptureSnapshotChangedAsync(_captureRun, running, loaded, delay, eligible, refresh);

    public async Task CaptureSnapshotChangedAsync(long runVersion, bool running, bool loaded, Func<Task> delay,
        Func<bool> eligible, Func<Task> refresh)
    {
        if (IsClosingOrClosed || runVersion < _captureRun || (runVersion == _captureRun && _running == running)) return;
        _captureRun = runVersion;
        _running = running;
        long version = _captureRefresh.Begin();
        if (!running || !loaded) return;
        long revision = Requests.Revision;
        long choice = _selection;
        await delay();
        if (!IsClosingOrClosed && _captureRefresh.Current(version) && choice == _selection &&
            revision == Requests.Revision && Requests.ShouldPoll(eligible(), _running))
            await refresh();
    }

    private readonly LatestRequest _reports = new();
    private long _selection;
    private TaskCompletionSource? _saving;
    private TaskCompletionSource? _mutation;
    private TaskCompletionSource? _writing;
    private TaskCompletionSource? _captureCommand;
    private Task? _closing;
    private bool _detached;

    public bool IsClosingOrClosed { get; private set; }
    public static string SelectedCampaignName(RecordCampaign? selected, string text) =>
        selected?.Name ?? text.Trim();

    public bool EditCampaignText(bool binding, RecordCampaign? selected, string text)
    {
        if (binding || IsClosingOrClosed) return false;
        // WPF 选中后还会同步文本。仅完全相同的选中项回显免于使新请求失效。
        if (selected is not null && selected.Name == text) return false;
        InvalidateCampaign();
        return true;
    }

    public void InvalidateCampaign()
    {
        CampaignEdited();
        Requests.Invalidate();
    }

    public void CampaignEdited()
    {
        _selection++;
        InvalidateReports();
    }

    public void InvalidateReports() => _reports.Invalidate();

    public async Task DiagnoseAsync<T>(RecordDiagnosticInput input, Func<RecordDiagnosticInput, Task<T>> inspect,
        Action<T> show, Action<string> status)
    {
        if (IsClosingOrClosed) return;
        var version = _reports.Begin();
        input = input with { Database = input.Database.Trim() };
        if (input.Database.Length == 0) { status("数据库路径不能为空。"); return; }
        status("正在读取数据库自检、状态与日志…");
        try
        {
            var result = await inspect(input);
            if (!IsClosingOrClosed && _reports.Current(version)) show(result);
        }
        catch (Exception error)
        {
            if (!IsClosingOrClosed && _reports.Current(version)) status("读取诊断失败：" + error.Message);
        }
    }

    public async Task SaveSettingsAsync(RecordCaptureInput input, string fallback, Func<RecordCaptureInput, Task> save,
        Action<RecordCaptureInput> saved, Action<string> status)
    {
        if (IsClosingOrClosed || _saving is not null) return;
        input = input.Normalize();
        if (input.Database.Length == 0) { status("数据库路径不能为空。"); return; }
        if (input.Campaign.Length == 0) input = input with { Campaign = fallback };
        long version = _selection;
        var done = _saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            try { await save(input); }
            catch (Exception error)
            {
                if (!IsClosingOrClosed && version == _selection) status("保存采集设置失败：" + error.Message);
                return;
            }
            if (IsClosingOrClosed || version != _selection) return;
            saved(input);
            status("已保存采集设置（exe / db / campaign / capture_hook / full_snapshots，相对路径按旧版语义写入；"
                + "原文件已备份为 config.json.kanhai-native-backup）。");
        }
        finally
        {
            _saving = null;
            done.SetResult();
        }
    }

    public (bool Start, bool Stop) CaptureAvailability(bool running, bool waiting, bool faulted = false)
    {
        if (IsClosingOrClosed || _captureCommand is not null || _captureExcluded) return (false, false);
        return running || waiting ? (false, true) : (true, faulted);
    }

    public Task StopCaptureAsync(bool running, bool waiting, Func<Task> stop, bool faulted = false) =>
        CaptureAvailability(running, waiting, faulted).Stop ? ChangeCaptureAsync(stop) : Task.CompletedTask;

    private long _captureTarget;
    public void CaptureTargetChanged() => _captureTarget++;

    public Task StartCaptureAsync(RecordCaptureInput input, Func<RecordCaptureInput, Task> start,
        Action<string> status, bool running = false, bool waiting = false) =>
        StartCaptureCheckedAsync(input, (value, _) => start(value), status, running, waiting);

    public async Task StartCaptureCheckedAsync(RecordCaptureInput input, Func<RecordCaptureInput, Func<bool>, Task> start,
        Action<string> status, bool running = false, bool waiting = false)
    {
        if (!CaptureAvailability(running, waiting).Start) return;
        input = input.Normalize();
        if (input.Database.Length == 0) { status("数据库路径不能为空。"); return; }
        if (input.Campaign.Length == 0) { status("请选择存档。"); return; }
        long version = _selection;
        long target = _captureTarget;
        bool Current() => !IsClosingOrClosed && _selection == version && target == _captureTarget;
        try
        {
            using var access = GameAccess.For(GameCapability.Capture,
                () => new SessionKey(0, $"{_selection}/{input.Campaign}", input.Database),
                () => Current() ? null : "战绩目标已切换。");
            var ticket = access.Begin(GameCapability.Capture);
            await ChangeCaptureAsync(() => access.Submit(ticket, () => start(input, Current)));
        }
        catch (Exception error)
        {
            if (Current()) status("开始记录失败：" + error.Message);
        }
    }

    // Starting can rebuild the host. Never dispose it concurrently with a start or stop.
    public async Task ChangeCaptureAsync(Func<Task> change)
    {
        if (IsClosingOrClosed || _captureCommand is not null || _captureExcluded) return;
        _captureRefresh.Invalidate();
        var done = _captureCommand = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try { await change(); }
        finally
        {
            _captureCommand = null;
            done.SetResult();
        }
    }

    public Task CloseAsync(Action detach, Func<Task> dispose)
    {
        if (_closing is not null) return _closing;
        IsClosingOrClosed = true;
        StopPolling();
        Requests.Invalidate();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _closing = completion.Task;
        _ = FinishCloseAsync(detach, dispose, completion);
        return completion.Task;
    }

    private async Task FinishCloseAsync(Action detach, Func<Task> dispose, TaskCompletionSource completion)
    {
        try
        {
            if (!_detached)
            {
                detach();
                _detached = true;
            }
            if (_captureCommand is { } command) await command.Task;
            if (_mutation is { } mutation) await mutation.Task;
            if (_saving is { } saving) await saving.Task;
            try { await dispose(); }
            finally { if (_writing is { } report) await report.Task; }
            completion.SetResult();
        }
        catch (Exception error)
        {
            // Stay inactive after failure. The shell may retry cleanup without resubscribing.
            _closing = null;
            completion.SetException(error);
        }
    }

    private void Show(RecordSummary data) =>
            Summary = $"单挑 {data.Duels}（已知胜者 {data.DuelWins}）　"
                + $"抓捕 {data.Captures}（已知抓捕者 {data.IdentifiedCaptors}）　"
                + $"城市易主 {data.CityFalls}\n"
                + $"攻城伤害观测 {data.SiegeDamageObservations}　武将 {data.Officers}　状态事件 {data.StateEvents}";
}
