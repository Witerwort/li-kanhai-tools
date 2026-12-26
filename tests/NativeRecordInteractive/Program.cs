using LiKanhaiTools;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;

if (args.Any(arg => arg.StartsWith("--record-files", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--record-files"]) return 2;
    using var filesFixture = new RecordFixtureDirectory("record-files");
    BackupFileContracts.Run(filesFixture.Root, Scalar);
    return 0;
}

if (args.Any(arg => arg.StartsWith("--campaign-transaction", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--campaign-transaction"]) return 2;
    try
    {
        using var campaignFixture = new RecordFixtureDirectory("record-campaign");
        string source = Path.Combine(campaignFixture.Root, "fixture.sqlite3");
        Fx.CreateFixture(source);
        TransactionContracts.Run(source, Scalar, campaignFixture.Root);
        return 0;
    }
    catch (Exception error) { Console.Error.WriteLine(error); return 1; }
}

if (args.Any(arg => arg.StartsWith("--battle-events", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--battle-events"]) return 2;
    using var workspace = new RecordFixtureDirectory("record-battle-events");
    BattleEventContracts.Run(workspace.Root);
    return 0;
}

if (args.Any(arg => arg.StartsWith("--records-history", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--records-history", var path]) return 2;
    return HistoryReplay.Run(path);
}

if (args.Any(arg => arg.StartsWith("--capture-controller", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--capture-controller"]) return 2;
    await CaptureControllerCases.Run();
    return 0;
}

if (args.Any(arg => arg.StartsWith("--query-filters", StringComparison.OrdinalIgnoreCase)))
{
    if (args is not ["--query-filters"]) throw new ArgumentException("Expected only --query-filters");
    QueryFilterCases.Run();
    return 0;
}

// Offline interaction tests for the native recorder page. Every database lives under
// tests/NativeRecordInteractive/obj/; no real user database is touched.
if (args.Length == 0 && !File.Exists(Path.Combine(Environment.CurrentDirectory, "tests", "NativeRecordInteractive", "NativeRecordInteractive.csproj")))
    throw new InvalidOperationException("Run the test from the repository root.");
string work = Path.GetFullPath(args.Length > 0
    ? args[0]
    : Path.Combine(Directory.GetCurrentDirectory(), "tests",
        "NativeRecordInteractive", "obj"));
Directory.CreateDirectory(work);
string fixture = Path.Combine(work, "fixture.sqlite3");
if (File.Exists(fixture)) File.Delete(fixture);
Fx.CreateFixture(fixture);
Console.WriteLine($"fixture: {fixture}");

string Copy(string name)
{
    string target = Path.Combine(work, name);
    if (File.Exists(target)) File.Delete(target);
    File.Copy(fixture, target);
    return target;
}

void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

long Scalar(string database, string sql)
{
    using var db = new RecordReadService(database).Open();
    using var query = db.Prepare(sql);
    return query.Step() ? query.Int64(0) : 0;
}

// ---------------------------------------------------------------- 1. seven query pages
var read = new RecordReadService(fixture);
var snapshot = new RecordSummaryReader().ReadAsync(fixture, "测试局", true, CancellationToken.None).GetAwaiter().GetResult();
var pages = new RecordWorkspace().TablesAsync(fixture, "测试局").GetAwaiter().GetResult();
Check(snapshot.Campaigns!.Any(c => c.Name == "测试局") && snapshot.Summary.Duels == 2,
    "S04 workspace summary");
Check(pages.Queries.Count == 7 && pages.Battles.Count == 5 && pages.Battles["单挑"].Rows.Count == 2,
    "S04 workspace pages");
Console.WriteLine("PASS workspace 7 + 5");
var beforeRestore = File.ReadAllBytes(fixture);
IRecordSummaryReader selectedReader = new RecordSummaryReader();
var migrated = selectedReader.ReadAsync(fixture, "测试局", true, CancellationToken.None).GetAwaiter().GetResult();
Func<string, RecordSummary> originalReader = read.GetSummary;
var restored = originalReader("测试局");
Check(restored == migrated.Summary && beforeRestore.SequenceEqual(File.ReadAllBytes(fixture)),
    "TC-004-03 restore original query without altering data");
Console.WriteLine("PASS TC-004-03 original reader and database bytes");
var summary = read.GetSummary("测试局");
Check(summary.Duels == 2 && summary.Captures == 4 && summary.CityFalls == 2 && summary.Officers == 5,
    "summary counts");
var query = new RecordQueryPageService(fixture);
BiliReplyContracts.Run(Copy("reply-contracts.sqlite3"));
var details = new RecordDetailService(fixture);
var forces = query.GetForces("测试局").ToDictionary(row => row.ForceId, row => row.Name);
Check(forces.Count == 3 && forces[1] == "曹操军", "force names");
string cityCountCopy = Copy("force-city-counts.sqlite3");
Fx.Exec(cityCountCopy, "INSERT INTO city_current_force(campaign_id,city_id,force_id) VALUES " +
    string.Join(",", Enumerable.Range(3, 44).Select(id => $"(2,{id},1)")));
var correctedForces = new RecordQueryPageService(cityCountCopy).GetForces("测试局");
Check(correctedForces.Single(row => row.ForceId == 1) is
    { CurrentCities: 45, MaxCities: 45 }, "complete city ownership repairs zero force counts on read");

var forcesTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.ForceSummary,
    query.GetForces("测试局"), forces);
Check(forcesTable.Columns.SequenceEqual(["势力", "君主", "官职", "当前城池", "最大城池", "状态", "君主变化链"]),
    "force summary columns");
RecordRow force1 = forcesTable.Rows.Single(row => row.Texts[0] == "曹操军");
Check(force1.Texts[3] == "1" && force1.Texts[4] == "2" && force1.Texts[5] == "存续"
    && force1.Texts[6] == "曹操→曹丕", "force summary values");
Check(forcesTable.Rows.Single(row => row.Texts[0] == "袁绍军").Texts[5] == "已灭亡", "destroyed force");

var personTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.PersonForces,
    query.GetOfficers("测试局"), forces);
Check(personTable.Columns.SequenceEqual(["ID", "武将", "现势力", "官职", "势力变化", "状态"]),
    "person force columns");
Check(personTable.Rows.Count == 5, "person force row count");
RecordRow zhaoyun = personTable.Rows.Single(row => row.Texts[1] == "赵云");
Check(zhaoyun.Texts[0] == "10" && zhaoyun.Texts[2] == "刘备军" && zhaoyun.Texts[3] == "牙门将军"
    && zhaoyun.Texts[4] == "🟥曹操军 → 🟦刘备军" && zhaoyun.Texts[5] == "在仕", "person force values");
Check(zhaoyun.Numbers[4] is 1L, "person force change count mapping");
RecordRow lvbu = personTable.Rows.Single(row => row.Texts[1] == "吕布");
Check(lvbu.Texts[5] == "被俘", "captured status");
RecordRow zhuge = personTable.Rows.Single(row => row.Texts[1] == "诸葛亮");
Check(zhuge.Texts[2] == "在野" && zhuge.Texts[5] == "-", "unaffiliated officer");

var battleTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.PersonBattle,
    query.GetBattlePerformance("测试局"));
Check(battleTable.Columns.SequenceEqual(["ID", "武将", "伤害造成", "伤害承受", "单挑对手", "总战绩",
    "抓捕", "被抓", "攻城", "攻关", "击杀", "阵亡", ..BattleEventContracts.Columns]), "person battle columns");
Check(battleTable.Filters.Count == 26, "person battle filters");
RecordRow battleZhaoyun = battleTable.Rows.Single(row => row.Texts[1] == "赵云");
Check(battleZhaoyun.Texts[2] == "30" && battleZhaoyun.Texts[3] == "-", "damage columns");
Check(battleZhaoyun.Texts[4] == "张飞（1-0）" && battleZhaoyun.Texts[5] == "1-0", "duel opponents and w-l");
Check(battleZhaoyun.Texts[6] == "-", "siege captives do not count as officer captures");
Check(battleZhaoyun.Texts[8] == "1" && battleZhaoyun.Texts[9] == "-" && battleZhaoyun.Texts[10] == "1",
    "siege/gate/kill columns");
RecordRow battleGuanyu = battleTable.Rows.Single(row => row.Texts[1] == "关羽");
Check(battleGuanyu.Texts[4] == "吕布（1-0）" && battleGuanyu.Texts[6] == "吕布（1）",
    "capture target text");
RecordRow battleLvbu = battleTable.Rows.Single(row => row.Texts[1] == "吕布");
Check(battleLvbu.Texts[7].Contains("关羽（1）") && battleLvbu.Numbers[7] is 2L && battleLvbu.Texts[11] == "1",
    "siege captives do not count in officer captured-by text");
var officerAggregates = details.GetOfficerAggregates("测试局");
Check(officerAggregates.Single(row => row.Name == "赵云").Captures == 0
    && officerAggregates.Single(row => row.Name == "吕布").CapturedTimes == 2,
    "officer aggregates exclude siege captives");

var detailTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.BattleDetails,
    details.GetBattleDetails("测试局"));
Check(detailTable.Columns.SequenceEqual(["时间", "类型", "城市", "武将甲", "武将乙", "详情"]),
    "battle detail columns");
Check(detailTable.Rows.Count == 10, "battle detail row count");
RecordRow firstDetail = detailTable.Rows[0];
Check(firstDetail.Texts[1] == "死亡" && firstDetail.Texts[5] == "吕布 被处决", "executed death detail");
RecordRow duelDetail = detailTable.Rows.Single(row => row.Tag is 1L);
Check(duelDetail.Texts[0] == "2026-02-03 08:00:00" && duelDetail.Texts[1] == "单挑"
    && duelDetail.Texts[3] == "赵云" && duelDetail.Texts[4] == "张飞"
    && duelDetail.Texts[5] == "赵云 胜 张飞（胜方体力 80，败方体力 0）", "duel detail text");
Check(detailTable.Rows.Single(row => row.Tag is 2L).Texts[0] == "2026-02-04 08:00:01",
    "战绩明细显示秒级时间");
RecordRow duelUnverified = detailTable.Rows.Single(row => row.Tag is 9L);
Check(duelUnverified.Texts[5] == "关羽 胜 吕布", "unverified duel detail without hp");
RecordRow captureDetail = detailTable.Rows.Single(row => row.Tag is 2L);
Check(captureDetail.Texts[5] == "关羽 抓获 吕布", "capture detail text");
RecordRow fallDetail = detailTable.Rows.Single(row => row.Tag is 3L);
Check(fallDetail.Texts[2] == "洛阳" &&
      fallDetail.Texts[5] == "执行：赵云；下城被俘：吕布", "city fall includes siege captives");

var siegeTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.SiegeRecords,
    details.GetCityFalls("测试局"), forces);
Check(siegeTable.Columns.SequenceEqual(["时间", "城市", "记名镇压武将", "辅佐部队", "原势力", "新势力", "抓获武将"]),
    "siege columns");
RecordRow siege3 = siegeTable.Rows.Single(row => row.Tag is 3L);
Check(siege3.Texts[1] == "洛阳" && siege3.Texts[2] == "赵云" && siege3.Texts[3] == "张飞"
    && siege3.Texts[4] == "🟥曹操军" && siege3.Texts[5] == "🟦刘备军" && siege3.Texts[6] == "吕布",
    "siege row values");
RecordRow siege5 = siegeTable.Rows.Single(row => row.Tag is 5L);
Check(siege5.Texts[2] == "关羽" && siege5.Texts[5] == "-" && siege5.Texts[3] == "-", "siege gate row");
var damageRows = RecordBattleTableBuilder.SiegeDamage(details.GetSiegeDamage("测试局")).Rows;
var gateDamage = damageRows.Single(row => row.Texts[1] == "壶关");
Check(gateDamage.Texts[0] == "2026-02-04 08:10:00" &&
    gateDamage.Tag is RecordDamageKey { ObservedAt: "2026-02-04T00:10:00", CityId: 52 },
    "siege damage shows China time and preserves the original delete key");

var cityTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.CitySummary,
    query.GetCities("测试局"), forces);
Check(cityTable.Columns.SequenceEqual(["城市", "当前所属势力", "换手次数", "势力变化链"]), "city columns");
Check(cityTable.Rows.Count == 4 && cityTable.Rows.Any(row => row.Texts[0] == "龙城"),
    "城市概况包含当前剧本中的异族城市");
RecordRow luoyang = cityTable.Rows.Single(row => row.Texts[0] == "洛阳");
Check(luoyang.Texts[1] == "刘备军" && luoyang.Texts[2] == "1"
    && luoyang.Texts[3] == "🟥曹操军 → 🟦刘备军", "city turnover and chain first item");
Check(luoyang.Numbers[2] is 1L, "city turnover mapping");
RecordRow hulao = cityTable.Rows.Single(row => row.Texts[0] == "壶关");
Check(hulao.Texts[2] == "-" && hulao.Texts[3] == "-", "gate without changes");

var harmTable = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.CityHarm,
    query.GetCityHarm("测试局"));
Check(harmTable.Columns.SequenceEqual(["城市/关隘", "受到兵力伤害", "受到耐久伤害", "造成伤害", "受伤次数"]),
    "harm columns");
RecordRow harmLuoyang = harmTable.Rows.Single(row => row.Texts[0] == "洛阳");
Check(harmLuoyang.Texts[1] == "50" && harmLuoyang.Texts[2] == "20"
    && harmLuoyang.Texts[3] == "10" && harmLuoyang.Texts[4] == "2", "city harm values");
Console.WriteLine("PASS: seven legacy query pages keep 1.1.13 columns, text and numeric semantics");
QueryFilterContracts.Run(forcesTable, personTable, battleTable, detailTable, siegeTable, cityTable, harmTable);
TransactionContracts.Run(fixture, Scalar);

// ---------------------------------------------------------------- 2. filters and sorting
var state = new RecordFilterState();
state.Reset(forcesTable.Filters);
state.SetText(0, "曹操军,刘备军");
Check(RecordTableModel.Filter(forcesTable, state).Count == 2, "text filter OR with comma");
state.SetText(0, "曹操军，刘备军");
Check(RecordTableModel.Filter(forcesTable, state).Count == 2, "text filter full-width comma");
state.SetText(0, "不存在");
Check(RecordTableModel.Filter(forcesTable, state).Count == 0, "text filter no match");
state.Reset(forcesTable.Filters);
state.SetLow(3, "2");
Check(RecordTableModel.Filter(forcesTable, state).Count == 1, "numeric range lower bound");
state.Reset(forcesTable.Filters);
state.SetHigh(3, "1");
Check(RecordTableModel.Filter(forcesTable, state).Count == 2, "numeric range upper bound");

var battleState = new RecordFilterState();
battleState.Reset(battleTable.Filters);
battleState.SetLow(3, "1");
Check(RecordTableModel.Filter(battleTable, battleState).Count == 4, "duel count range filter uses mapping");
battleState.Reset(battleTable.Filters);
battleState.SetText(4, "张飞");
Check(RecordTableModel.Filter(battleTable, battleState).Count == 1, "duel opponent text filter");

var detailState = new RecordFilterState();
detailState.Reset(detailTable.Filters);
detailState.SetChoice(0, "单挑");
Check(RecordTableModel.Filter(detailTable, detailState).Count == 2, "choice filter");
detailState.SetChoice(0, "全部");
Check(RecordTableModel.Filter(detailTable, detailState).Count == 10, "choice reset to all");

var allBattle = RecordTableModel.Filter(battleTable, new RecordFilterState());
var ascending = RecordTableModel.Sort(battleTable, allBattle, 4, false);
Check(RecordTableModel.CellText(battleTable.Rows[ascending[^1]], 4) == "-", "null-last ascending");
var descending = RecordTableModel.Sort(battleTable, allBattle, 4, true);
Check(RecordTableModel.CellText(battleTable.Rows[descending[^1]], 4) == "-", "null-last descending");
Check(RecordTableModel.CellText(battleTable.Rows[ascending[0]], 4) != "-", "non-empty first ascending");

var allHarm = RecordTableModel.Filter(harmTable, new RecordFilterState());
var harmAscending = RecordTableModel.Sort(harmTable, allHarm, 1, false);
Check(RecordTableModel.CellText(harmTable.Rows[harmAscending[0]], 1) == "0", "numeric sort ascending");
var harmDescending = RecordTableModel.Sort(harmTable, allHarm, 1, true);
Check(RecordTableModel.CellText(harmTable.Rows[harmDescending[0]], 1) == "50", "numeric sort descending");

var allSiege = RecordTableModel.Filter(siegeTable, new RecordFilterState());
var siegeDescending = RecordTableModel.Sort(siegeTable, allSiege, 5, true);
Check(RecordTableModel.CellText(siegeTable.Rows[siegeDescending[^1]], 5) == "-", "siege empty force last");
Check(!RecordTableModel.NextDescending(4, null, false) && RecordTableModel.NextDescending(4, 4, false)
    && !RecordTableModel.NextDescending(4, 4, true), "sort direction toggling");
Console.WriteLine("PASS: filters (text/range/choice/reset semantics) and null-last sorting");

// ---------------------------------------------------------------- 3. delete (transaction + backup)
string deleteCopy = Copy("delete-events.sqlite3");
var deleteService = new RecordDeleteService(deleteCopy);
var deleted = deleteService.DeleteBattleEvents([3]);
Check(deleted.DeletedEvents == 1 && deleted.BackupPath is not null && File.Exists(deleted.BackupPath),
    "delete battle event and backup");
Check(Scalar(deleteCopy, "SELECT COUNT(*) FROM battle_events WHERE id=3") == 0, "deleted battle event gone");
Check(Scalar(deleteCopy, "SELECT COUNT(*) FROM battle_participants WHERE battle_event_id=3") == 0,
    "dependent participants gone");
Check(new RecordReadService(deleted.BackupPath!).GetSummary("测试局").Duels == 2, "backup is readable");
string campaignCopy = Copy("delete-campaign.sqlite3");
File.WriteAllText(Path.Combine(work, "monitor-测试局.log"), "log");
var campaignDeleted = new RecordDeleteService(campaignCopy).DeleteCampaign("测试局");
Check(campaignDeleted.DeletedEvents == 10 && File.Exists(campaignDeleted.BackupPath), "delete campaign result");
foreach (string table in new[] { "battle_events", "entities", "events", "siege_damage_observations",
             "duel_hook_observations", "siege_captures", "forces", "person_forces", "person_status",
             "city_current_force", "game_logs", "capture_hook_observations", "force_ruler_changes" })
    Check(Scalar(campaignCopy, $"SELECT COUNT(*) FROM {table} WHERE campaign_id=2") == 0,
        $"campaign rows left in {table}");
Check(Scalar(campaignCopy, "SELECT COUNT(*) FROM campaigns") == 1, "campaign row deleted");
Check(Scalar(campaignCopy, "SELECT COUNT(*) FROM battle_units") == 0, "battle units deleted");
Check(!File.Exists(Path.Combine(work, "monitor-测试局.log")), "campaign monitor log deleted");
string harmCopy = Copy("delete-harm.sqlite3");
var harmDeleted = new RecordDeleteService(harmCopy)
    .DeleteSiegeDamageRows([("2026-02-04T00:00:00", 1L)]);
Check(harmDeleted.DeletedRows == 2, "siege damage rows deleted");
Check(Scalar(harmCopy, "SELECT COUNT(*) FROM siege_damage_observations") == 3, "other observations kept");
Console.WriteLine("PASS: delete single/campaign/siege-damage with backup and transaction");

// ---------------------------------------------------------------- 4. repair
string repairCopy = Copy("repair.sqlite3");
var repaired = new RecordRepairService(repairCopy).Repair("测试局");
Check(repaired.RemovedCaptures == 2, $"repair removes city-fall captures (got {repaired.RemovedCaptures})");
Check(repaired.AssistsAdded == 2, $"repair rebuilds assists (got {repaired.AssistsAdded})");
Check(repaired.ForceRowsFixed == 1, $"repair rewrites new_force from log force (got {repaired.ForceRowsFixed})");
Check(File.Exists(repaired.BackupPath), "repair backup exists");
Check(Scalar(repairCopy, "SELECT COUNT(*) FROM battle_events WHERE kind='capture'") == 2,
    "real captures kept");
Check(Scalar(repairCopy, "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND id=2") == 1,
    "capture with known captor kept");
Check(Scalar(repairCopy, "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND id=8") == 1,
    "far capture kept");
Check(Scalar(repairCopy, "SELECT COUNT(*) FROM siege_captures WHERE owner_event_id=100 AND person_id=20") == 1,
    "repaired capture appears under its city fall");
Check(Scalar(repairCopy, "SELECT COUNT(*) FROM battle_participants WHERE battle_event_id=3 AND role='assisted_siege' AND person_id=11") == 1,
    "event 3 assist recomputed");
Check(Scalar(repairCopy, "SELECT COUNT(*) FROM battle_participants WHERE battle_event_id=5 AND role='assisted_siege' AND person_id=10") == 1,
    "event 5 assist recomputed");
Check(Scalar(repairCopy, "SELECT new_force_id FROM battle_events WHERE id=5") == 2,
    "event 5 force rewritten from actor force");
var repairedAgain = new RecordRepairService(repairCopy).Repair("测试局");
Check(repairedAgain.RemovedCaptures == 0 && repairedAgain.AssistsAdded == 2,
    "repair is stable on a second run");
Console.WriteLine("PASS: repair removes city-fall captures, rebuilds assists and rewrites new_force");

// ---------------------------------------------------------------- 5. audit (read only)
string auditClean = Copy("audit-clean.sqlite3");
Fx.Exec(auditClean, "DELETE FROM battle_events WHERE id=9");
var cleanAudit = new RecordAuditService(auditClean).Audit("测试局");
Check(cleanAudit.Passed, "clean audit should pass: " + string.Join(" | ", cleanAudit.Problems));
var fixtureAudit = new RecordAuditService(fixture).Audit("测试局");
Check(fixtureAudit.Problems.Any(problem => problem.Contains("单挑 9")),
    "audit reports duel without resolution");
string auditCorrupt = Copy("audit-corrupt.sqlite3");
Fx.Exec(auditCorrupt, "UPDATE battle_events SET evidence='' WHERE id=1");
long beforeRows = Scalar(auditCorrupt, "SELECT COUNT(*) FROM battle_events");
var corruptAudit = new RecordAuditService(auditCorrupt).Audit("测试局");
Check(corruptAudit.Problems.Any(problem => problem.Contains("缺少证据字段")), "audit finds missing evidence");
Check(Scalar(auditCorrupt, "SELECT COUNT(*) FROM battle_events") == beforeRows, "audit does not edit");
string auditDuplicate = Copy("audit-duplicate.sqlite3");
Fx.Exec(auditDuplicate,
    "INSERT INTO events(id,campaign_id,session_id,observed_at,kind,city_id,person_id,old_force_id,new_force_id,old_status,new_status,source_key) "
    + "VALUES(999,2,1,'2026-02-06T00:00:00+00:00','city_owner_changed',1,NULL,1,2,NULL,NULL,'k100')");
Check(new RecordAuditService(auditDuplicate).Audit("测试局").Problems.Any(problem =>
    problem.Contains("source_key 重复")), "audit finds duplicate source_key");
string auditOrphan = Copy("audit-orphan.sqlite3");
Fx.Exec(auditOrphan,
    "INSERT INTO battle_events(id,campaign_id,session_id,observed_at,kind,city_id,actor_id,target_id,old_force_id,new_force_id,evidence,source_state_event_id) "
    + "VALUES(12,2,1,'2026-02-06T00:00:00+00:00','capture',NULL,12,NULL,NULL,NULL,'hook',NULL)");
Check(new RecordAuditService(auditOrphan).Audit("测试局").Problems.Any(problem =>
    problem.Contains("缺少被俘者")), "audit finds orphan capture");
Console.WriteLine("PASS: audit checks evidence chains, source_key duplicates and orphans read-only");

// ---------------------------------------------------------------- 6. settings
string install = Path.Combine(work, "install");
string featureDirectory = Path.Combine(install, "features", "records");
Directory.CreateDirectory(featureDirectory);
string configPath = Path.Combine(featureDirectory, "config.json");
File.WriteAllText(configPath, """
{
  "exe": "game/SAN14PK_SC.exe",
  "db": "data/war_records.sqlite3",
  "campaign": "旧存档",
  "capture_hook": true,
  "extra": 42
}
""");
var settings = RecordSettingsStore.Read(install, @"C:\games\SAN14PK_SC.exe");
Check(!settings.FullSnapshots, "legacy settings default to lean snapshots");
Check(settings.GamePath == Path.GetFullPath(Path.Combine(featureDirectory, "game", "SAN14PK_SC.exe")),
    "settings read relative exe");
Check(settings.DatabasePath == Path.GetFullPath(Path.Combine(featureDirectory, "data", "war_records.sqlite3")),
    "settings read relative db");
RecordSettingsStore.Save(install, new RecordFeatureSettings(
    Path.Combine(featureDirectory, "game", "SAN14PK_SC.exe"),
    Path.Combine(featureDirectory, "data", "war_records.sqlite3"), "新存档", false, FullSnapshots: true));
using (var document = JsonDocument.Parse(File.ReadAllText(configPath)))
{
    var root = document.RootElement;
    Check(root.GetProperty("exe").GetString() == "game/SAN14PK_SC.exe", "portable exe written relative");
    Check(root.GetProperty("db").GetString() == "data/war_records.sqlite3", "portable db written relative");
    Check(root.GetProperty("campaign").GetString() == "新存档", "campaign written");
    Check(root.GetProperty("capture_hook").GetBoolean() == false, "capture hook written");
    Check(root.GetProperty("extra").GetInt32() == 42, "unknown field preserved");
    Check(root.GetProperty("full_snapshots").GetBoolean() &&
        RecordSettingsStore.Read(install, "").FullSnapshots, "full snapshot opt-in round trip");
}
Check(File.Exists(configPath + ".kanhai-native-backup"), "settings backup written");
string externalDatabase = Path.Combine(work, "external", "records.sqlite3");
RecordSettingsStore.Save(install, new RecordFeatureSettings("", externalDatabase, "外部", true));
Check(!RecordSettingsStore.Read(install, "").FullSnapshots, "can switch back to lean snapshots");
using (var document = JsonDocument.Parse(File.ReadAllText(configPath)))
    Check(document.RootElement.GetProperty("db").GetString() == externalDatabase,
        "outside path stays absolute");
Console.WriteLine("PASS: capture settings keep legacy portable paths, unknown fields and backups");

// ---------------------------------------------------------------- 7. capture host contract
Check(!RecordCaptureHosts.TryResolve(out string unavailable), "no capture host implementation yet");
Check(unavailable.Contains("IRecordCaptureHostFactory"), "unavailable reason mentions the contract");
var controller = new RecordCaptureController(install);
bool startedWithoutHost = await controller.StartAsync(new RecordCaptureOptions(fixture, "测试局", true));
Check(!startedWithoutHost && controller.StatusText.Contains("未连接采集宿主"),
    "no host must show 未连接采集宿主, never fake running");
var fakeFactory = new FakeCaptureHostFactory();
RecordCaptureHosts.Register(fakeFactory);
var options = new RecordCaptureOptions(fixture, "测试局", true, @"C:\game\SAN14PK_SC.exe");
bool started = await controller.StartAsync(options);
Check(started && controller.StatusText.Contains("正在记录") && fakeFactory.LastOptions == options,
    "registered host is used with the edited options");
Check(await controller.StopAsync() && controller.StatusText.Contains("已停止"), "host stop status");
var changedOptions = options with { CampaignName = "另一局", DatabasePath = externalDatabase, FullSnapshots = true };
Check(await controller.StartAsync(changedOptions) && fakeFactory.LastOptions == changedOptions,
    "restart uses the newly selected campaign and database");
Check(await controller.StopAsync(), "restarted host stops");
var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
fakeFactory.Cleanup = cleanup.Task;
Task closing = controller.DisposeAsync().AsTask();
Check(!closing.IsCompleted && controller.Connected, "close keeps ownership while cleanup is pending");
cleanup.SetException(new TimeoutException("test cleanup timeout"));
try
{
    await closing;
    throw new InvalidOperationException("close must report incomplete cleanup");
}
catch (TimeoutException) { }
Check(controller.Connected, "cleanup timeout keeps the host for retry");
fakeFactory.Cleanup = Task.CompletedTask;
await controller.DisposeAsync();
Check(!controller.Connected, "completed cleanup releases the host");
Check(await controller.StartAsync(options), "a new capture can start after clean shutdown");
await controller.DisposeAsync();
Console.WriteLine("PASS: capture start/stop only through IRecordCaptureHost; unconnected state is explicit");

// ---------------------------------------------------------------- 8. Excel export and cells
string nativeReport = Path.Combine(work, "native-report.xlsx");
new RecordExcelExportService(fixture).Export("测试局", nativeReport);
Check(File.Exists(nativeReport) && new FileInfo(nativeReport).Length > 1000, "xlsx written");
int Rows(string entry) => Regex.Matches(Fx.ZipText(nativeReport, entry), "<row ").Count;
Check(Rows("xl/worksheets/sheet1.xml") == 11, "总览 11 rows");
Check(Rows("xl/worksheets/sheet2.xml") == 3, "单挑 header+2 rows");
Check(Rows("xl/worksheets/sheet3.xml") == 5, "抓捕 header+4 rows");
Check(Rows("xl/worksheets/sheet4.xml") == 3, "攻城 header+2 rows");
Check(Rows("xl/worksheets/sheet5.xml") == 6, "武将战绩 header+5 rows");
string styles = Fx.ZipText(nativeReport, "xl/styles.xml");
Check(styles.Contains("horizontal=\"center\"", StringComparison.Ordinal), "header centered");
string duels = Fx.ZipText(nativeReport, "xl/worksheets/sheet2.xml");
Check(duels.Contains("<c r=\"D3\"", StringComparison.Ordinal)
    && duels.Contains("<c r=\"E3\"", StringComparison.Ordinal)
    && duels.Contains("<c r=\"F3\"", StringComparison.Ordinal),
    "unverified duel keeps empty-string cells");
string capturesSheet = Fx.ZipText(nativeReport, "xl/worksheets/sheet3.xml");
Check(capturesSheet.Contains("<c r=\"D3\"", StringComparison.Ordinal), "capture slot empty-string cell");
string fallsSheet = Fx.ZipText(nativeReport, "xl/worksheets/sheet4.xml");
Check(!fallsSheet.Contains("<c r=\"F3\"", StringComparison.Ordinal), "missing new_force writes no cell");
Console.WriteLine("PASS: five-sheet Excel with centered headers, blank-cell semantics and row counts");

Console.WriteLine("ALL PASS: native record interaction tests");
return 0;

internal static class Fx
{
    private const int OpenReadWrite = 0x2;
    private const int OpenCreate = 0x4;

    public static void CreateFixture(string path)
    {
        Create(path, FixtureSchema + FixtureData);
    }

    public static void Exec(string path, string sql)
    {
        int code = sqlite3_open_v2(Utf8(path), out IntPtr db, OpenReadWrite, IntPtr.Zero);
        if (code != 0) throw new Exception($"open fixture failed: {code}");
        try
        {
            int rc = sqlite3_exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out IntPtr error);
            if (rc != 0)
            {
                string message = error == IntPtr.Zero ? "sqlite error" : Marshal.PtrToStringUTF8(error) ?? "";
                if (error != IntPtr.Zero) sqlite3_free(error);
                throw new Exception("fixture exec failed: " + message);
            }
        }
        finally { sqlite3_close(db); }
    }

    private static void Create(string path, string sql)
    {
        int code = sqlite3_open_v2(Utf8(path), out IntPtr db, OpenReadWrite | OpenCreate, IntPtr.Zero);
        if (code != 0) throw new Exception($"create fixture failed: {code}");
        try
        {
            int rc = sqlite3_exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out IntPtr error);
            if (rc != 0)
            {
                string message = error == IntPtr.Zero ? "sqlite error" : Marshal.PtrToStringUTF8(error) ?? "";
                if (error != IntPtr.Zero) sqlite3_free(error);
                throw new Exception("fixture schema failed: " + message);
            }
        }
        finally { sqlite3_close(db); }
    }

    public static string ZipText(string workbook, string entry)
    {
        using var archive = ZipFile.OpenRead(workbook);
        using var stream = archive.GetEntry(entry)!.Open();
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr memory);

    private const string FixtureSchema = """
        CREATE TABLE campaigns(id INTEGER PRIMARY KEY,name TEXT,created_at TEXT);
        CREATE TABLE entities(campaign_id INTEGER,kind TEXT,entity_id INTEGER,name TEXT);
        CREATE TABLE events(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,observed_at TEXT,
            kind TEXT,city_id INTEGER,person_id INTEGER,old_force_id INTEGER,new_force_id INTEGER,
            old_status INTEGER,new_status INTEGER,source_key TEXT);
        CREATE TABLE battle_events(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,kind TEXT,city_id INTEGER,actor_id INTEGER,target_id INTEGER,
            old_force_id INTEGER,new_force_id INTEGER,evidence TEXT,source_state_event_id INTEGER);
        CREATE TABLE battle_units(battle_event_id INTEGER,unit_slot INTEGER);
        CREATE TABLE battle_participants(battle_event_id INTEGER,person_id INTEGER,role TEXT,source_log_id INTEGER);
        CREATE TABLE duel_hook_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,first_id INTEGER,second_id INTEGER);
        CREATE TABLE duel_resolution_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,first_id INTEGER,second_id INTEGER,winner_id INTEGER,loser_id INTEGER,
            first_hp INTEGER,second_hp INTEGER);
        CREATE TABLE capture_hook_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,victim_id INTEGER,
            unit_leader_id INTEGER,observed_at TEXT,linked_battle_event_id INTEGER);
        CREATE TABLE siege_captures(campaign_id INTEGER,owner_event_id INTEGER,person_id INTEGER,observed_at TEXT);
        CREATE TABLE siege_damage_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,observed_at TEXT,
            city_id INTEGER,kind TEXT,damage INTEGER,attacker_ids TEXT,attacker_id INTEGER,
            leader_id INTEGER,attacker_city_id INTEGER);
        CREATE TABLE forces(force_id INTEGER,campaign_id INTEGER,name TEXT,color INTEGER,destroyed INTEGER,
            ruler_name TEXT,title TEXT,current_cities INTEGER,max_cities INTEGER);
        CREATE TABLE force_ruler_changes(id INTEGER PRIMARY KEY,campaign_id INTEGER,force_id INTEGER,
            old_ruler_name TEXT,new_ruler_name TEXT);
        CREATE TABLE person_forces(campaign_id INTEGER,person_id INTEGER,force_id INTEGER);
        CREATE TABLE person_status(campaign_id INTEGER,person_id INTEGER,status INTEGER,title_name TEXT);
        CREATE TABLE city_current_force(campaign_id INTEGER,city_id INTEGER,force_id INTEGER);
        CREATE TABLE game_logs(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,first_text TEXT);
        INSERT INTO campaigns VALUES(1,'旧局','2026-01-01'),(2,'测试局','2026-02-01');
        INSERT INTO forces VALUES
            (1,2,'曹操军',0,0,'曹操','丞相',1,2),
            (2,2,'刘备军',0,0,'刘备','大司马',2,4),
            (3,2,'袁绍军',0,1,'袁绍','冀州牧',0,0);
        INSERT INTO force_ruler_changes VALUES(1,2,1,'曹操','曹丕');
        INSERT INTO entities VALUES
            (2,'person',10,'赵云'),(2,'person',11,'张飞'),(2,'person',12,'关羽'),
            (2,'person',13,'吕布'),(2,'person',20,'诸葛亮'),
            (2,'city',1,'洛阳'),(2,'city',2,'长安'),(2,'city',47,'龙城'),(2,'city',52,'壶关');
        INSERT INTO person_forces VALUES(2,10,2),(2,11,2),(2,12,2),(2,13,1);
        INSERT INTO person_status VALUES(2,10,1,'牙门将军'),(2,13,6,NULL),(2,20,0,NULL);
        INSERT INTO city_current_force VALUES(2,1,2),(2,2,1);
        INSERT INTO events VALUES
            (100,2,1,'2026-02-04T00:00:00+00:00','city_owner_changed',1,NULL,1,2,NULL,NULL,'k100'),
            (101,2,1,'2026-02-04T00:00:00+00:00','person_force_changed',NULL,10,1,2,NULL,NULL,'k101'),
            (102,2,1,'2026-02-04T00:00:00+00:00','person_force_changed',NULL,11,1,2,NULL,NULL,'k102'),
            (103,2,1,'2026-02-05T00:00:00+00:00','city_owner_changed',2,NULL,2,1,NULL,NULL,'k103');
        INSERT INTO battle_events VALUES
            (1,2,1,'2026-02-03T00:00:00+00:00','duel',NULL,10,11,NULL,1,'duel_result',NULL),
            (2,2,2,'2026-02-04T00:00:01+00:00','capture',NULL,12,13,2,2,'capture_hook',NULL),
            (3,2,1,'2026-02-04T00:00:00+00:00','city_fall',1,10,NULL,1,2,'siege_log',100),
            (5,2,1,'2026-02-04T00:10:00+00:00','city_fall',52,12,NULL,1,NULL,'siege_log_only',NULL),
            (6,2,1,'2026-02-04T00:00:02+00:00','capture',NULL,NULL,13,1,2,
                'person_entered_prisoner_status_captor_unknown',NULL),
            (7,2,1,'2026-02-04T00:00:01+00:00','capture',NULL,NULL,20,1,2,
                'person_entered_prisoner_status_captor_unknown',100),
            (8,2,1,'2026-02-04T00:01:40+00:00','capture',NULL,NULL,20,1,2,
                'person_entered_prisoner_status_captor_unknown',NULL),
            (9,2,1,'2026-02-03T00:00:10+00:00','duel',NULL,12,13,NULL,2,'duel_result',NULL),
            (10,2,1,'2026-02-03T00:00:20+00:00','death',NULL,10,11,2,1,'killed',NULL),
            (11,2,1,'2026-02-03T00:00:30+00:00','death',NULL,NULL,13,1,NULL,'executed',NULL);
        INSERT INTO battle_units VALUES(2,7);
        INSERT INTO battle_participants VALUES
            (3,10,'named',300),(3,11,'assisted_siege',NULL),(5,12,'named',301);
        INSERT INTO duel_hook_observations VALUES
            (1,2,1,'2026-02-03T00:00:00+00:00',10,11),
            (2,2,1,'2026-02-03T00:00:10+00:00',12,13);
        INSERT INTO duel_resolution_observations VALUES
            (1,2,1,'2026-02-03T00:00:00+00:00',10,11,10,11,80,0);
        INSERT INTO capture_hook_observations VALUES(1,2,13,12,'2026-02-04T00:00:01+00:00',NULL);
        INSERT INTO siege_captures VALUES(2,100,13,'2026-02-04T00:00:01+00:00');
        INSERT INTO siege_damage_observations VALUES
            (1,2,'2026-02-04T00:00:00+00:00',1,'soldier',50,'10',10,NULL,NULL),
            (2,2,'2026-02-04T00:00:00+00:00',1,'durability',20,'10,11',10,11,NULL),
            (3,2,'2026-02-04T00:00:00+00:00',1,'unit',30,'10',10,11,2),
            (4,2,'2026-02-04T00:10:00+00:00',52,'soldier',5,'12,10',12,NULL,NULL),
            (5,2,'2026-02-04T00:00:00+00:00',2,'unit',10,'12',12,13,1);
        INSERT INTO game_logs VALUES
            (300,2,1,'2026-02-04T00:00:00+00:00','刘备军的赵云队压制了洛阳'),
            (301,2,1,'2026-02-04T00:10:00+00:00','刘备军的关羽队压制了壶关');
        """;

    private const string FixtureData = "";
}

/// <summary>Minimal fake used to prove the page only starts/stops through IRecordCaptureHost.</summary>
internal sealed class FakeCaptureHostFactory : IRecordCaptureHostFactory
{
    public RecordCaptureOptions? LastOptions { get; private set; }
    public Task Cleanup { get; set; } = Task.CompletedTask;

    public IRecordCaptureHost Create(RecordCaptureOptions options, string installDirectory)
    {
        LastOptions = options;
        return new FakeCaptureHost(() => Cleanup);
    }

    private sealed class FakeCaptureHost(Func<Task> cleanup) : IRecordCaptureHost
    {
        public RecordCaptureStatus Status { get; private set; } = new(RecordCaptureState.Stopped, "未启动");

        public event EventHandler<RecordCaptureStatus>? StatusChanged;

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            Status = new RecordCaptureStatus(RecordCaptureState.Running, "测试宿主正在记录");
            StatusChanged?.Invoke(this, Status);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            Status = new RecordCaptureStatus(RecordCaptureState.Stopped, "测试宿主已停止");
            StatusChanged?.Invoke(this, Status);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => new(cleanup());
    }
}
