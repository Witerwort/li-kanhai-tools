using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal sealed class RecordWorkspace : IRecordActions
{
    public Task<(Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles, string Note)>
        TablesAsync(string database, string name) => Task.Run(() => LoadTables(database, name));

    private readonly object _cacheLock = new();
    private (string Database, string Campaign, string? Revision) _source;
    private readonly Dictionary<(bool Battle, string Name), (RecordTable Table, string Note)> _pages = [];

    // 普通 SQLite 以文件头第 24 字节的提交计数判变。WAL 和未完成事务不使用缓存。
    public static string? Revision(string database)
    {
        try
        {
            string path = Path.GetFullPath(database);
            if (File.Exists(path + "-wal") || File.Exists(path + "-journal")) return null;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> header = stackalloc byte[28];
            file.ReadExactly(header);
            if (header[18] != 1 || header[19] != 1) return null;
            return $"{file.Length}:{File.GetCreationTimeUtc(path).Ticks}:{File.GetLastWriteTimeUtc(path).Ticks}:" +
                Convert.ToHexString(header[24..]);
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException
            or NotSupportedException) { return null; }
    }

    public Task<(Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles, string Note)>
        PageAsync(string database, string campaign, bool battle, string page) => Task.Run(() =>
        {
            if (!(battle ? RecordPageNames.Battles : RecordPageNames.Queries).Contains(page))
                throw new ArgumentException("未知战绩页面。", nameof(page));
            var revision = Revision(database);
            var source = (database, campaign, revision);
            long ReadId()
            {
                using var connection = new RecordReadService(database).Open();
                return RecordReadService.ResolveCampaign(connection, campaign).Id;
            }
            long id = ReadId();
            lock (_cacheLock)
            {
                if (_source != source || revision is null) _pages.Clear();
                _source = source;
                if (_pages.TryGetValue((battle, page), out var hit) && hit.Table.CampaignId == id)
                {
                    var queries = new Dictionary<string, RecordTable>();
                    var battles = new Dictionary<string, RecordTable>();
                    (battle ? battles : queries)[page] = hit.Table;
                    return (queries, battles, hit.Note);
                }
            }
            var result = LoadTables(database, campaign, battle, page);
            if (ReadId() != id) throw new InvalidDataException("读取期间存档已更换，请重新读取。");
            var table = (battle ? result.Battles : result.Queries)[page];
            table.CampaignId = id;
            if (revision is not null && !table.ReadFailed && revision == Revision(database))
                lock (_cacheLock)
                    if (_source == source) _pages[(battle, page)] = (table, result.Note);
            return result;
        });

    public Task<RecordDeleteResult> DeleteEventsAsync(string database, IReadOnlyList<long> ids) =>
        Task.Run(() => new RecordDeleteService(database).DeleteBattleEvents(ids));

    public Task<RecordDeleteResult> DeleteDamageAsync(string database, RecordDamageKey key) =>
        Task.Run(() => new RecordDeleteService(database).DeleteSiegeDamageRows([(key.ObservedAt, key.CityId)]));

    public Task<RecordDeleteResult> DeleteCampaignAsync(string database, string name) =>
        Task.Run(() => new RecordDeleteService(database).DeleteCampaign(name));

    public Task ExportAsync(string database, string campaign, string output) =>
        Task.Run(() => new RecordExcelExportService(database).Export(campaign, output));

    public Task<string> CompactAsync(string database, string campaign, long id) => Task.Run(() =>
    {
        var result = new RecordMaintenanceService(database).Compact(campaign, true, false, id);
        return $"已精简部队 {result.Units} 条、城市 {result.Cities} 条。" +
            (result.Reclaimed ? "已回收数据库空间。" : "删除已提交，空间回收失败，请关闭其他数据库连接。") +
            $"整库备份保存在 {result.BackupPath}。";
    });

    public Task<IReadOnlyList<RecordBackupInfo>> BackupsAsync(string database) =>
        Task.Run<IReadOnlyList<RecordBackupInfo>>(() =>
        {
            string path = Path.GetFullPath(database);
            var managed = new RecordMaintenanceService(path).ListBackups();
            var legacy = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, "*.sqlite3")
                .Where(file => file.StartsWith(path + ".kanhai-", StringComparison.OrdinalIgnoreCase) &&
                    file.Contains("-backup-", StringComparison.OrdinalIgnoreCase));
            return managed.Concat(legacy).Concat(RecordAutomaticBackup.List(path)).Select(file => new FileInfo(file))
                .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0)
                .Select(file => new RecordBackupInfo(file.FullName, file.Length, file.LastWriteTime,
                    managed.Contains(file.FullName))).OrderByDescending(x => x.Created).ToArray();
        });

    public Task DeleteBackupAsync(string database, string path) =>
        Task.Run(() => new RecordMaintenanceService(database).DeleteBackup(path, true, false));

    public Task<RecordAuditResult> AuditAsync(string database, string campaign) =>
        Task.Run(() => new RecordAuditService(database).Audit(campaign));

    public Task<RecordRepairResult> RepairAsync(string database, string campaign) =>
        Task.Run(() => new RecordRepairService(database).Repair(campaign));

    private static (Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles, string Note)
        LoadTables(string database, string campaign, bool battle = false, string? requested = null)
    {
        var queries = new Dictionary<string, RecordTable>();
        var battles = new Dictionary<string, RecordTable>();
        var notes = new List<string>();
        var query = new RecordQueryPageService(database);
        var details = new RecordDetailService(database);
        var forces = requested is null or RecordPageNames.PersonForces or RecordPageNames.SiegeRecords
            or RecordPageNames.CitySummary ? LoadForceNames(query, campaign, notes) : null;
        void Build(string page, Func<object> rows)
        {
            if (requested is null || (!battle && requested == page))
                AddTable(queries, page, () => RecordQueryTableBuilder.Build(page, rows(), forces), notes);
        }
        void BuildBattle(string table, Func<RecordTable> build)
        {
            if (requested is null || (battle && requested == table))
                AddTable(battles, table, build, notes);
        }

        Build(RecordQueryTableBuilder.ForceSummary, () => query.GetForces(campaign));
        Build(RecordQueryTableBuilder.PersonForces, () => query.GetOfficers(campaign));
        Build(RecordQueryTableBuilder.PersonBattle, () => query.GetBattlePerformance(campaign, includeHistory: false));
        Build(RecordQueryTableBuilder.BattleDetails, () => details.GetBattleDetails(campaign, 10000));
        Build(RecordQueryTableBuilder.SiegeRecords, () => details.GetCityFalls(campaign));
        Build(RecordQueryTableBuilder.CitySummary, () => query.GetCities(campaign));
        Build(RecordQueryTableBuilder.CityHarm, () => query.GetCityHarm(campaign));
        BuildBattle("单挑", () => RecordBattleTableBuilder.Duels(details.GetDuels(campaign)));
        BuildBattle("抓捕", () => RecordBattleTableBuilder.Captures(details.GetCaptures(campaign)));
        BuildBattle("攻城", () => RecordBattleTableBuilder.CityFalls(details.GetCityFalls(campaign)));
        BuildBattle("攻城伤害", () => RecordBattleTableBuilder.SiegeDamage(details.GetSiegeDamage(campaign)));
        BuildBattle("武将战绩", () => RecordBattleTableBuilder.Officers(details.GetOfficerAggregates(campaign)));
        return (queries, battles, notes.Count == 0 ? "" : "（" + string.Join("；", notes) + "）");
    }

    private static IReadOnlyDictionary<long, string> LoadForceNames(RecordQueryPageService query,
        string campaign, List<string> notes)
    {
        try
        {
            return query.GetForces(campaign).ToDictionary(row => row.ForceId, row => row.Name);
        }
        catch (RecordReadException error) when (error.Reason == RecordReadError.UnsupportedSchema)
        {
            notes.Add("缺少 forces 表，势力名按「势力N」显示。");
            return new Dictionary<long, string>();
        }
    }

    private static void AddTable(Dictionary<string, RecordTable> tables, string table,
        Func<RecordTable> build, List<string> notes)
    {
        try
        {
            tables[table] = build();
        }
        catch (RecordReadException error)
        {
            tables[table] = FailedTable(error.Message);
            notes.Add($"{table}：{error.Message}");
        }
    }

    private static RecordTable FailedTable(string message) =>
        new(["提示"], [], [new RecordRow { Texts = [message] }]) { ReadFailed = true };
}
