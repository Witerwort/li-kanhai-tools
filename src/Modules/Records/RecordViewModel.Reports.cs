using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal sealed partial class RecordViewModel
{
    public async Task ExportAsync(Func<(string Database, string Campaign)> selection,
        Func<string, string?> chooseOutput, Func<string, string, string, Task> export,
        Action<string> status, Action<string> open, Func<string, bool>? confirmOpen = null)
    {
        if (IsClosingOrClosed || _writing is not null) return;
        var (database, campaign) = selection();
        using var source = Requests.TryReserve(database, campaign);
        if (source is null || MissingSelection(database, campaign))
        {
            status("请先读取战绩并选择存档。");
            return;
        }

        long version = _selection;
        bool Current()
        {
            if (IsClosingOrClosed || _selection != version) return false;
            var now = selection();
            return source.Matches(now.Database, now.Campaign);
        }

        try
        {
            string? output = ChooseReportPath(database, campaign, chooseOutput, Current, status);
            if (output is null) return;
            status("正在导出 Excel 战报…");
            if (!Current()) return;
            await WriteReportAsync(() => export(database, campaign, output));
            if (!Current()) return;
            OpenReport(campaign, output, Current, status, open, confirmOpen);
        }
        catch (Exception error) when (error is RecordReadException or IOException or UnauthorizedAccessException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            if (Current()) status("导出失败：" + error.Message);
        }
    }

    private string? ChooseReportPath(string database, string campaign, Func<string, string?> chooseOutput,
        Func<bool> current, Action<string> status)
    {
        string? output = chooseOutput($"战报-{campaign}.xlsx");
        if (string.IsNullOrWhiteSpace(output)) return null;
        if (!current())
        {
            if (!IsClosingOrClosed) status("战绩来源或列表已变化，本次导出已取消。请重新确认。");
            return null;
        }
        if (string.Equals(Path.GetFullPath(output), Path.GetFullPath(database), StringComparison.OrdinalIgnoreCase))
        {
            status("导出失败：不能覆盖战绩数据库。");
            return null;
        }
        return output;
    }

    private static void OpenReport(string campaign, string output, Func<bool> current,
        Action<string> status, Action<string> open, Func<string, bool>? confirmOpen)
    {
        status($"已导出“{campaign}”：{output}");
        if (!current() || confirmOpen?.Invoke(output) == false || !current()) return;
        try { open(output); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException
            or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            if (current()) status("已导出，但无法自动打开：" + error.Message);
        }
    }

    private async Task WriteReportAsync(Func<Task> write)
    {
        var done = _writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try { await write(); }
        finally
        {
            _writing = null;
            done.SetResult();
        }
    }

    private static (string Title, string Message) Confirmation(RecordMutation change, string campaign) =>
        change.Kind switch
        {
            RecordChange.Events => ("删除记录", $"删除选中的 {change.Ids!.Count} 条战绩记录？\n（数据库同步删除，删除前自动备份，删除后不可恢复）"),
            RecordChange.Damage => ("删除伤害记录", $"删除 {change.Damage!.ObservedAt} 城市/关隘 {change.Damage.CityId} 的攻城伤害记录？\n（删除前自动备份）"),
            RecordChange.Campaign => ("确认删除整局", $"删除存档「{campaign}」的全部记录？\n（会清空该存档在所有表中的数据并删除同名监控日志；删除前自动备份）"),
            RecordChange.Compact => ("确认精简战绩库", $"为整库创建备份后，移除「{campaign}」未被引用的部队和城市快照，回收数据库空间？\n" +
                "保留战绩、伤害、目标与关联来源。备份会额外占用磁盘空间，核验后可在管理菜单单独删除。"),
            RecordChange.DeleteBackup => ("确认删除精简备份", $"永久删除这份整库备份？\n{change.Backup}"),
            RecordChange.Repair => ("确认修复战绩", $"修复存档「{campaign}」？\n\n"
                + "1. 回删城陷瞬间误记的「抓捕」记录；\n"
                + "2. 按攻城伤害观测重算辅佐攻城武将；\n"
                + "3. 用日志攻方势力重写缺失的 new_force。\n\n"
                + "不运行 correlate_city_falls 重建（日志关联器尚未迁移），因此不会删除既有城陷参与者。\n"
                + "操作前自动备份，全部改动在一个事务内完成。"),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };

    private static async Task<string> CommitAsync(RecordMutation change, IRecordActions actions,
        string database, string campaign)
    {
        if (change.Kind == RecordChange.Compact)
            return await actions.CompactAsync(database, campaign, change.CampaignId!.Value);
        if (change.Kind == RecordChange.DeleteBackup)
        {
            await actions.DeleteBackupAsync(database, change.Backup!);
            return "已删除选定的精简备份。";
        }
        if (change.Kind == RecordChange.Repair)
        {
            var result = await actions.RepairAsync(database, campaign);
            return $"修复完成：回删 {result.RemovedCaptures} 条城陷误记抓捕，"
                + $"补记 {result.AssistsAdded} 名辅佐，重写 {result.ForceRowsFixed} 条攻城势力"
                + $"（共 {result.CityFallRows} 条攻城）。备份：{result.BackupPath}";
        }
        var deleted = change.Kind switch
        {
            RecordChange.Events => await actions.DeleteEventsAsync(database, change.Ids!),
            RecordChange.Damage => await actions.DeleteDamageAsync(database, change.Damage!),
            RecordChange.Campaign => await actions.DeleteCampaignAsync(database, campaign),
            _ => throw new ArgumentOutOfRangeException(nameof(change))
        };
        string message = change.Kind switch
        {
            RecordChange.Events => $"已删除 {deleted.DeletedEvents} 条战绩（{deleted.DeletedRows} 行）。",
            RecordChange.Damage => $"已删除 {deleted.DeletedRows} 行攻城伤害。",
            _ => $"已删除存档「{campaign}」：{deleted.DeletedEvents} 条战绩，{deleted.DeletedRows} 行数据。"
        };
        return message + $"备份：{deleted.BackupPath}";
    }

    private static bool MissingSelection(string database, string campaign) =>
        string.IsNullOrWhiteSpace(database) || string.IsNullOrWhiteSpace(campaign);

    private static bool MissingRows(RecordMutation change) =>
        change.Kind == RecordChange.Events && change.Ids is not { Count: > 0 } ||
        change.Kind == RecordChange.Damage && change.Damage is null;

    private bool _captureExcluded;

    public async Task MutateAsync(RecordMutation change, IRecordActions actions,
        Func<(string Database, string Campaign)> selection, Func<string, string, bool> confirm,
        Func<bool, Task<bool>> refresh, Action<string> status, Func<bool>? stopped = null)
    {
        if (IsClosingOrClosed || _mutation is not null) return;
        bool maintenance = change.Kind is RecordChange.Compact or RecordChange.DeleteBackup;
        bool campaign = change.Kind == RecordChange.Campaign;
        bool Ready()
        {
            if ((!maintenance && !campaign) || (_captureCommand is null && stopped?.Invoke() == true)) return true;
            status(campaign ? "请先停止记录，等待停止完成后再删除整局战绩。" : "请先停止记录，等待停止完成后再维护战绩库。");
            return false;
        }
        if (!Ready()) return;
        change = change with { Ids = change.Ids?.ToArray() };
        if (MissingRows(change)) return;
        var target = selection();
        using var source = Requests.TryReserve(target.Database, target.Campaign);
        if (source is null || MissingSelection(target.Database, target.Campaign))
        {
            status("请等待当前操作完成并重新读取数据库和存档，再执行修改。");
            return;
        }

        long version = _selection;
        bool Current() => !IsClosingOrClosed && version == _selection && selection() == target &&
            source.Matches(target.Database, target.Campaign);
        if (maintenance)
        {
            if (_tableSource is not { } loaded || loaded.Database != target.Database ||
                loaded.Campaign != target.Campaign) return;
            change = change with { CampaignId = loaded.Id };
        }
        var prompt = Confirmation(change, target.Campaign);
        if (change.Kind is RecordChange.Events or RecordChange.Damage or RecordChange.Campaign or RecordChange.Repair)
            prompt.Message += "\n删除和修复共用最近 3 份自动备份。";
        // The modal confirmation can run nested dispatcher callbacks. Block capture
        // before opening it, then check the selected source and actual state again.
        _captureExcluded = campaign;
        TaskCompletionSource? done = null;
        try
        {
            if (!confirm(prompt.Title, maintenance || campaign ? prompt.Message + "\n数据库 " + target.Database : prompt.Message)
                || !Current() || !Ready()) return;
            _captureExcluded = maintenance || campaign;
            InvalidateReports();
            done = _mutation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await ApplyChangeAsync(change, actions, source, target, version, Current, selection, refresh, status);
        }
        finally
        {
            _captureExcluded = false;
            _mutation = null;
            done?.SetResult();
        }
    }

    private async Task ApplyChangeAsync(RecordMutation change, IRecordActions actions,
        RecordRefresh.Reservation source, (string Database, string Campaign) target, long version, Func<bool> currentSource,
        Func<(string Database, string Campaign)> selection, Func<bool, Task<bool>> refresh, Action<string> status)
    {
        string result;
        try
        {
            result = await source.CommitAsync(() => CommitAsync(change, actions, target.Database, target.Campaign));
        }
        catch (Exception error)
        {
            if (currentSource()) status((change.Kind switch
            {
                RecordChange.Repair => "修复失败：",
                RecordChange.Compact or RecordChange.DeleteBackup => "维护失败：",
                _ => "删除失败：",
            }) + error.Message);
            return;
        }
        bool current = currentSource();
        // Revoke the pre-write rows even after a selection edit. Never invalidate another database.
        if (source.Matches(target.Database, target.Campaign)) Requests.Invalidate();
        if (!current) return;
        await ReadAfterCommitAsync(change.Kind == RecordChange.Campaign, result, target, version,
            selection, refresh, status);
    }

    private async Task ReadAfterCommitAsync(bool reload, string result, (string Database, string Campaign) target,
        long version, Func<(string Database, string Campaign)> selection, Func<bool, Task<bool>> refresh, Action<string> status)
    {
        bool success;
        string detail = "";
        Task<bool> reading;
        try { reading = refresh(reload); }
        catch (Exception error) { reading = Task.FromException<bool>(error); }
        long revision = Requests.Revision;
        try { success = await reading; }
        catch (Exception error) { success = false; detail = error.Message; }
        if (!CanPublishChange(reload, target, version, revision, selection)) return;
        if (!success) Requests.Invalidate();
        status(success ? result : result + "。回读失败，请重新读取战绩，勿重复提交。" + detail);
    }

    private bool CanPublishChange(bool reload, (string Database, string Campaign) target,
        long version, long revision, Func<(string Database, string Campaign)> selection)
    {
        if (IsClosingOrClosed || version != _selection || revision != Requests.Revision) return false;
        var now = selection();
        if (now.Database != target.Database || (!reload && now.Campaign != target.Campaign)) return false;
        return true;
    }

    public async Task AuditAsync(IRecordActions actions, Func<(string Database, string Campaign)> selection,
        Action<string, string> show, Action<string> status)
    {
        if (IsClosingOrClosed || _mutation is not null) return;
        long version = _reports.Begin();
        long revision = Requests.Revision;
        var target = selection();
        bool Current() => !IsClosingOrClosed && _reports.Current(version) &&
            revision == Requests.Revision && selection() == target;
        if (string.IsNullOrWhiteSpace(target.Campaign) || string.IsNullOrWhiteSpace(target.Database))
        {
            status("请先读取战绩并选择存档。");
            return;
        }
        status("正在审计证据链…");
        try
        {
            var result = await actions.AuditAsync(target.Database, target.Campaign);
            if (!Current()) return;
            ShowAudit(result, target.Campaign, show);
            if (Current()) status(result.Passed ? "审计通过。" : $"审计发现 {result.Problems.Count} 个问题（只读，不修改数据库）。");
        }
        catch (Exception error)
        {
            if (Current()) status("审计失败：" + error.Message);
        }
    }

    private static void ShowAudit(RecordAuditResult result, string campaign, Action<string, string> show)
    {
        var lines = new List<string>
        {
            $"== 审计 {result.CampaignName} ==",
            result.Passed
                ? $"审计通过：{campaign}，战绩 {string.Join("，", result.BattleCounts.Select(pair => $"{pair.Key}={pair.Value}"))}"
                : $"发现 {result.Problems.Count} 个问题：",
        };
        lines.AddRange(result.Problems.Select(problem => " - " + problem));
        lines.Add("");
        lines.Add("（审计只读，不修改数据库）");
        show(string.Join(Environment.NewLine, lines), result.Passed
            ? "审计通过：证据链一致。" : $"审计发现 {result.Problems.Count} 个问题，见下方明细。");
    }
}
