using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Apply;
using LiKanhaiTools.Native.Records.Capture.Correlators;

static void Check(bool value, string description)
{
    if (!value) throw new Exception("断言失败：" + description);
}

string tempRoot = Path.GetFullPath(Path.GetTempPath());
string directory = Path.GetFullPath(Path.Combine(tempRoot,
    "kanhai-native-log-events-" + Guid.NewGuid().ToString("N")));
Directory.CreateDirectory(directory);
try
{
    string path = Path.Combine(directory, "records.sqlite3");
    long campaign, session;
    using (var database = new RecordDatabase(path))
    {
        campaign = database.EnsureCampaign("测试存档");
        session = database.StartSession(campaign, 1234, new string('a', 64));
    }

    var applier = new DerivedEventApplier(path);
    var at = new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
    long siegeId = applier.AppendGameLog(campaign, session, at, 8,
        "^05曹操军的^02张辽队^00压制了^05洛阳。", "", "00121a", $"{session}:1");
    using (var verify = new SqliteConnection(path))
    using (var row = verify.Prepare("SELECT campaign_id,session_id,kind,subject,text,source_log_id FROM log_events"))
    {
        Check(row.ReadRow(), "已识别游戏日志同步投影");
        Check(row.ColumnInt64(0) == campaign && row.ColumnInt64(1) == session,
            "日志归属档案和真实会话");
        Check(row.ColumnText(2) == "siege" && row.ColumnText(3) == "张辽" &&
              row.ColumnText(4) == "曹操军的张辽队压制了洛阳。" && row.ColumnInt64(5) == siegeId,
            "旧版 kind/subject/text 口径及来源日志关联");
        Check(!row.ReadRow(), "只写一条结构化日志");
    }

    long duplicate = applier.AppendGameLog(campaign, session, at.AddSeconds(1), 9,
        "孙权军的新君主是孙策。", "", "", $"{session}:1");
    Check(duplicate == siegeId, "相同 source_key 返回原日志 id");
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarLong("SELECT COUNT(*) FROM log_events") == 1 &&
              verify.ScalarLong("SELECT COUNT(*) FROM game_logs") == 1,
            "重复源键不会改写原结构化日志");

    applier.AppendGameLog(campaign, session, at.AddSeconds(2), 10,
        "普通通知，不属于战绩事件", "", "", $"{session}:2");
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarLong("SELECT COUNT(*) FROM log_events") == 1,
            "未识别日志只保留原始 game_logs");

    using (var raw = new SqliteConnection(path))
    using (var insert = raw.Prepare("""
        INSERT INTO game_logs(campaign_id,session_id,observed_at,slot,first_text,second_text,codes_hex,source_key)
        VALUES (?1,?2,?3,?4,?5,?6,?7,?8)
        """))
    {
        insert.Bind(1, campaign);
        insert.Bind(2, session);
        insert.Bind(3, at.AddSeconds(3).ToString("O"));
        insert.Bind(4, 11);
        insert.Bind(5, "^05袁绍军灭亡了。");
        insert.Bind(6, "");
        insert.Bind(7, "");
        insert.Bind(8, "legacy:1");
        insert.Execute();
    }
    Check(applier.ProjectPendingLogEvents(campaign) == 1, "旧库未投影日志回填一条");
    Check(applier.ProjectPendingLogEvents(campaign) == 0, "回填幂等");
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarLong("SELECT COUNT(*) FROM log_events WHERE kind='force_destroyed'") == 1,
            "旧版灭亡日志类型回填");

    var batch = applier.AppendGameLogs(campaign, session,
    [
        new GameLogWrite(at.AddSeconds(4), 12, "孙权军的新君主是孙策。", "", "", "batch:1"),
        new GameLogWrite(at.AddSeconds(5), 13, "张辽病死。", "", "", "batch:2"),
        new GameLogWrite(at.AddSeconds(6), 14, "不应覆盖原文", "", "", "batch:1"),
    ]);
    Check(batch.Count == 3 && batch[0] == batch[2] && batch[0] != batch[1],
        "启动基线批量插入按输入顺序返回新增和既有 id");
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarLong("SELECT COUNT(*) FROM game_logs WHERE source_key LIKE 'batch:%'") == 2 &&
              verify.ScalarLong("SELECT COUNT(*) FROM log_events WHERE kind='succession' OR kind='death_plain'") == 2,
            "批量插入只保存两条唯一日志并同步投影");

    using (var raw = new SqliteConnection(path))
    {
        raw.Exec("BEGIN IMMEDIATE");
        using (var insert = raw.Prepare("""
            INSERT INTO game_logs(campaign_id,session_id,observed_at,slot,first_text,second_text,codes_hex,source_key)
            VALUES (?1,?2,?3,?4,?5,?6,?7,?8)
            """))
        {
            for (int index = 0; index < 505; index++)
            {
                insert.Reset();
                insert.Bind(1, campaign);
                insert.Bind(2, session);
                insert.Bind(3, at.AddSeconds(7).ToString("O"));
                insert.Bind(4, index);
                insert.Bind(5, index % 50 == 0 ? "张辽病死。" : $"普通通知 {index}");
                insert.Bind(6, "");
                insert.Bind(7, "");
                insert.Bind(8, $"page:{index}");
                insert.Execute();
            }
        }
        raw.Exec("COMMIT");
    }
    Check(applier.ProjectPendingLogEvents(campaign) == 11,
        "跨过 500 行分页后仍处理后续可识别日志");
    Check(applier.ProjectPendingLogEvents(campaign) == 0, "分页回填重复运行幂等");
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarLong("""
            SELECT COUNT(*) FROM log_events e JOIN game_logs g ON g.id=e.source_log_id
            WHERE g.source_key='page:500'
            """) == 1, "最后一页识别结果落库");

    using (var setup = new SqliteConnection(path))
        setup.Exec("CREATE TRIGGER reject_log_event BEFORE INSERT ON log_events BEGIN SELECT RAISE(ABORT,'reject'); END");
    bool failed = false;
    try
    {
        applier.AppendGameLog(campaign, session, at.AddSeconds(4), 12,
            "曹操军的张辽队压制了洛阳。", "", "00121a", "rollback:1");
    }
    catch (InvalidOperationException) { failed = true; }
    Check(failed, "结构化日志写入失败向调用者报告");
    using (var verify = new SqliteConnection(path))
    {
        Check(verify.ScalarLong("SELECT COUNT(*) FROM game_logs WHERE source_key='rollback:1'") == 0,
            "结构化日志失败时原始日志也回滚");
        verify.Exec("DROP TRIGGER reject_log_event");
        verify.Exec("CREATE TABLE blob_fixture(data BLOB NOT NULL)");
        using var blob = verify.Prepare("INSERT INTO blob_fixture(data) VALUES (?1)");
        blob.Bind(1, new byte[] { 0x00, 0x7F, 0xFF });
        blob.Execute();
        blob.Reset();
        blob.Bind(1, Array.Empty<byte>());
        blob.Execute();
        Check(verify.ScalarText("SELECT hex(data) FROM blob_fixture LIMIT 1") == "007FFF" &&
              verify.ScalarLong("SELECT COUNT(*) FROM blob_fixture WHERE typeof(data)='blob' AND length(data)=0") == 1,
            "SQLite 原始快照 BLOB 与空 BLOB 绑定");
    }
    foreach (int cities in new[] { 2, 5, 1 })
        applier.Apply(campaign, session, [new DerivedEvent(DerivedEventKind.ForceRoster, DerivedAction.Upsert)
        {
            ForceId = 1, ForceName = "测试势力", Color = 1, Destroyed = false,
            CurrentCities = cities, MaxCities = cities, ObservedAt = at,
        }]);
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarLong("SELECT current_cities FROM forces WHERE campaign_id=1 AND force_id=1") == 1 &&
              verify.ScalarLong("SELECT max_cities FROM forces WHERE campaign_id=1 AND force_id=1") == 5,
            "势力当前城池随快照更新，历史最大城池不回退");
    applier.Apply(campaign, session, [new DerivedEvent(DerivedEventKind.ForceTitle, DerivedAction.Upsert)
    {
        ForceId = 1, TitleName = "皇帝", CountryName = "蔡", ObservedAt = at,
    }]);
    using (var verify = new SqliteConnection(path))
        Check(verify.ScalarText("SELECT country_name FROM forces WHERE force_id=1") == "蔡" &&
              verify.ScalarText("SELECT title FROM forces WHERE force_id=1") == "皇帝",
            "定国号和称号持久入库");
    Check(applier.LoadForces(campaign).Single().CountryName == "蔡",
        "新一轮采集可读取持久国号");
    Console.WriteLine("PASS: log_events 原子写入、批量基线、旧字段、幂等、分页回填；BLOB 绑定；势力城池计数");
}
finally
{
    if (!directory.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) ||
        !Path.GetFileName(directory).StartsWith("kanhai-native-log-events-", StringComparison.Ordinal))
        throw new InvalidOperationException("测试目录超出临时目录，拒绝清理");
    Directory.Delete(directory, recursive: true);
}
