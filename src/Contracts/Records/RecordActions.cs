namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>Delete key of one aggregated 攻城伤害 row (observed minute + city/gate id).</summary>
internal sealed record RecordDamageKey(string ObservedAt, long CityId);

internal sealed record RecordAuditResult(string CampaignName, IReadOnlyList<string> Problems,
    IReadOnlyDictionary<string, long> BattleCounts)
{
    public bool Passed => Problems.Count == 0;
}

internal sealed record RecordDeleteResult(int DeletedEvents, int DeletedRows, string? BackupPath);

internal sealed record RecordRepairResult(int RemovedCaptures, int AssistsAdded, int ForceRowsFixed,
    int CityFallRows, string? BackupPath);

internal sealed record RecordBackupInfo(string Path, long Bytes, DateTime Created, bool Managed);

internal interface IRecordActions
{
    Task<RecordDeleteResult> DeleteEventsAsync(string database, IReadOnlyList<long> ids);
    Task<RecordDeleteResult> DeleteDamageAsync(string database, RecordDamageKey key);
    Task<RecordDeleteResult> DeleteCampaignAsync(string database, string name);
    Task ExportAsync(string database, string campaign, string output);
    Task<string> CompactAsync(string database, string campaign, long id) => throw new NotSupportedException();
    Task<IReadOnlyList<RecordBackupInfo>> BackupsAsync(string database) => throw new NotSupportedException();
    Task DeleteBackupAsync(string database, string path) => throw new NotSupportedException();
    Task<RecordAuditResult> AuditAsync(string database, string campaign);
    Task<RecordRepairResult> RepairAsync(string database, string campaign);
}
