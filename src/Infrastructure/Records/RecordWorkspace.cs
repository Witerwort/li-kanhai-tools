using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

namespace LiKanhaiTools;

internal sealed class RecordWorkspace : IRecordActions
{
    public Task<(Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles, string Note)>
        TablesAsync(string database, string name) => Task.Run(() => LoadTables(database, name));

    public Task<RecordDeleteResult> DeleteEventsAsync(string database, IReadOnlyList<long> ids) =>
        Task.Run(() => new RecordDeleteService(database).DeleteBattleEvents(ids));

    public Task<RecordDeleteResult> DeleteDamageAsync(string database, RecordDamageKey key) =>
        Task.Run(() => new RecordDeleteService(database).DeleteSiegeDamageRows([(key.ObservedAt, key.CityId)]));

    public Task<RecordDeleteResult> DeleteCampaignAsync(string database, string name) =>
        Task.Run(() => new RecordDeleteService(database).DeleteCampaign(name));

    public Task ExportAsync(string database, string campaign, string output) =>
        Task.Run(() => new RecordExcelExportService(database).Export(campaign, output));

    public Task<RecordAuditResult> AuditAsync(string database, string campaign) =>
        Task.Run(() => new RecordAuditService(database).Audit(campaign));

    public Task<RecordRepairResult> RepairAsync(string database, string campaign) =>
        Task.Run(() => new RecordRepairService(database).Repair(campaign));

    private static (Dictionary<string, RecordTable> Queries, Dictionary<string, RecordTable> Battles, string Note)
        LoadTables(string database, string campaign)
    {
        var queries = new Dictionary<string, RecordTable>();
        var battles = new Dictionary<string, RecordTable>();
        var notes = new List<string>();
        var query = new RecordQueryPageService(database);
        var details = new RecordDetailService(database);
        var forces = LoadForceNames(query, campaign, notes);
        void Build(string page, Func<object> rows) =>
            AddTable(queries, page, () => RecordQueryTableBuilder.Build(page, rows(), forces), notes);
        void BuildBattle(string table, Func<RecordTable> build) =>
            AddTable(battles, table, build, notes);

        Build(RecordQueryTableBuilder.ForceSummary, () => query.GetForces(campaign));
        Build(RecordQueryTableBuilder.PersonForces, () => query.GetOfficers(campaign));
        Build(RecordQueryTableBuilder.PersonBattle, () => query.GetBattlePerformance(campaign));
        Build(RecordQueryTableBuilder.BattleDetails, () => details.GetBattleDetails(campaign));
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
