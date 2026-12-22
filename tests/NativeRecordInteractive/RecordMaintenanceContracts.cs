using LiKanhaiTools;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;

internal static class RecordMaintenanceContracts
{
    public static void Run(string root, string battles, Action<bool, string> check)
    {
        string path = Path.Combine(root, "history.sqlite3");
        Fx.CreateFixture(path);
        var service = new RecordMaintenanceService(path);
        void Reject(Action action, string label)
        {
            try { action(); }
            catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException or
                                         InvalidDataException or RecordReadException or RecordWriteException or
                                         UnauthorizedAccessException)
            {
                check(true, label);
                return;
            }
            throw new Exception("应拒绝 " + label);
        }
        var legacy = File.ReadAllBytes(path);
        Reject(() => service.Compact("测试局", true, false), "不支持快照的旧库拒绝清理");
        check(legacy.SequenceEqual(File.ReadAllBytes(path)), "不支持清理的旧库保持原样");
        Fx.Exec(path, battles + Snapshots);
        VerifyRefresh(path, Path.Combine(root, "reply.sqlite3"), check);
        var before = File.ReadAllBytes(path);
        var metrics = Evidence(path);
        Reject(() => service.Compact("测试局", false, false), "未确认");
        Reject(() => service.Compact("测试局", true, true), "仍在采集");
        using (var capture = new Mutex(true, CaptureDatabaseLock.MutexName(path), out bool created))
        {
            if (!created) throw new IOException("测试库意外被占用");
            try
            {
                Task.Factory.StartNew(() => Reject(() => service.Compact("测试局", true, false), "其他实例正在采集同库"),
                        CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                    .GetAwaiter().GetResult();
            }
            finally { capture.ReleaseMutex(); }
        }
        Reject(() => service.Compact("不存在的局", true, false), "无此存档");
        Reject(() => service.Compact("", true, false), "空局名");
        Reject(() => service.Compact("测试局", true, false, expectedId: 1), "同名存档编号已变");
        check(before.SequenceEqual(File.ReadAllBytes(path)), "拒绝操作不改原库");
        Fx.Exec(path, """
            CREATE TRIGGER stop_compact BEFORE DELETE ON city_observations
            BEGIN SELECT RAISE(ABORT,'synthetic compact failure'); END;
            """);
        Reject(() => service.Compact("测试局", true, false), "拒绝快照表上的自定义触发器");
        Fx.Exec(path, """
            DROP TRIGGER stop_compact;
            CREATE TABLE city_reference(id INTEGER REFERENCES city_observations(id) ON DELETE RESTRICT);
            INSERT INTO city_reference VALUES(1);
            """);
        int prior = service.ListBackups().Count;
        Reject(() => service.Compact("测试局", true, false), "城市快照受约束时中途回滚");
        check(service.ListBackups().Count == prior + 1, "删除阶段出错仍保留已成功验证的备份");
        check(Count(path, "unit_observations") == 1001 && Count(path, "city_observations") == 501 &&
            Evidence(path) == metrics, "清理事务失败不留部分删除");
        Fx.Exec(path, "DROP TABLE city_reference");
        foreach (string table in new[] { "unit_observations", "city_observations" })
        foreach (string action in new[] { "CASCADE", "SET DEFAULT", "SET NULL" })
        {
            Fx.Exec(path, $"""
                CREATE TABLE extra_link(campaign_id INTEGER,id INTEGER REFERENCES {table}(id) ON DELETE {action});
                INSERT INTO extra_link VALUES(1,10);
                """);
            Reject(() => service.Compact("测试局", true, false), "拒绝会连带修改其他表的外键 " + action);
            check(Count(path, "extra_link WHERE campaign_id=1 AND id=10") == 1 &&
                Count(path, table + " WHERE campaign_id=2 AND id=10") == 1,
                "其他局的外部引用原样保留 " + table + action);
            Fx.Exec(path, "DROP TABLE extra_link");
        }
        string unrelated = path + ".compact-" + new string('0', 32) + ".bak";
        Fx.CreateFixture(unrelated);
        check(!service.ListBackups().Contains(unrelated), "同名规则的其他库不出现在备份列表");
        Reject(() => service.DeleteBackup(unrelated, true, false), "无备份标记禁止删除");
        check(File.Exists(unrelated), "未标记的库保持原样");
        var backupList = service.ListBackups().ToArray();
        var result = service.Compact("测试局", true, false);
        string backup = result.BackupPath;
        check(result.Units == 998 && result.Cities == 500 && result.Reclaimed &&
              new FileInfo(path).Length < before.Length, "按局回收空间，仅移除未引用快照");
        check(service.ListBackups().Except(backupList).SequenceEqual([backup]) &&
            Path.GetDirectoryName(backup) == root && File.Exists(backup), "备份位于原库旁且可管理");
        check(Count(backup, "unit_observations") == 1001 && Count(backup, "city_observations") == 501 &&
            Evidence(backup) == metrics, "备份可独立读取且含原始快照和战果");
        check(Count(path, "unit_observations WHERE campaign_id=1") == 1 &&
              Count(path, "city_observations WHERE campaign_id=1") == 1, "另一局观测完好");
        check(Count(path, "unit_target_observations t JOIN unit_observations u ON u.id=t.source_observation_id " +
                "WHERE u.source_key='u2'") == 1 &&
              Count(path, "battle_units b JOIN unit_observations u ON u.id=b.source_observation_id " +
                "WHERE u.source_key='u1'") == 1, "战绩和目标的不同快照来源均可回查");
        check(Evidence(path) == metrics, "精简前后战果、参与人、采集证据和汇总逐项一致");
        Reject(() => service.DeleteBackup(path, true, false), "不能把原库当作备份删除");
        string adjacent = Path.Combine(root, "reply.sqlite3");
        Reject(() => service.DeleteBackup(adjacent, true, false), "不能删除同目录另一库");
        Reject(() => new RecordMaintenanceService(adjacent).DeleteBackup(backup, true, false), "备份仅限所属库");
        Reject(() => service.DeleteBackup(backup, false, false), "删除备份也需要确认");
        Reject(() => service.DeleteBackup(backup, true, true), "采集中禁止删除备份");
        using (var reserved = new Mutex(false, CaptureDatabaseLock.MutexName(backup), out bool createdBackupLock))
        {
            if (!createdBackupLock) throw new IOException("测试备份意外被占用");
            Reject(() => service.DeleteBackup(backup, true, false), "备份本身作为记录库使用时也拒绝删除");
        }
        check(File.Exists(path) && File.Exists(adjacent) && File.Exists(backup), "拒绝操作不删任何文件");
        service.DeleteBackup(backup, true, false);
        check(!File.Exists(backup) && service.ListBackups().Order().SequenceEqual(backupList.Order()) &&
            Evidence(path) == metrics, "仅删除已确认的本库备份");
        Console.WriteLine($"compact units={result.Units} cities={result.Cities} bytes={before.Length}/{new FileInfo(path).Length}");
    }

    private static void VerifyRefresh(string path, string other, Action<bool, string> check)
    {
        var workspace = new RecordWorkspace();
        const string page = RecordQueryTableBuilder.PersonBattle;
        RecordTable Read(string database, string campaign = "测试局") =>
            workspace.PageAsync(database, campaign, false, page).GetAwaiter().GetResult().Queries[page];
        string Wins(RecordTable table) => table.Rows.Single(x => x.Tag is 10L).Texts[12];
        var first = Read(path);
        check(Wins(first) == "2" && ReferenceEquals(first, Read(path)), "无变化的武将页复用结果");
        check(Wins(Read(path, "旧局")) == "1" && Wins(Read(path)) == "2", "同库切局不串值");
        check(Wins(Read(other)) == "0" && Wins(Read(path)) == "2", "换库同名存档不串值");
        string? prior = RecordWorkspace.Revision(path);
        Fx.Exec(path, """
            INSERT INTO battle_events VALUES
                (32,2,1,'2026-02-05T00:00:12+00:00','unit_defeat',NULL,10,13,1,2,'increment',NULL);
            """);
        check(prior != null && prior != RecordWorkspace.Revision(path) && Wins(Read(path)) == "3",
            "同一局追加战果即失效重查");
    }

    private static long Count(string path, string table)
    {
        using var db = new NativeSqliteConnection(path);
        using var statement = db.Prepare("SELECT COUNT(*) FROM " + table);
        return statement.Step() ? statement.Int64(0) : -1;
    }

    private static string Evidence(string path)
    {
        var rows = new RecordQueryPageService(path).GetBattlePerformance("测试局");
        var results = string.Join('|', rows.OrderBy(x => x.OfficerId).Select(x =>
            $"{x.OfficerId}/{x.Kills}/{x.Deaths}/{x.DamageDone}/{x.DamageTaken}/{string.Join('/', x.Career.Display())}"));
        using var db = new NativeSqliteConnection(path);
        foreach (string table in new[] { "campaigns", "battle_events", "battle_participants", "battle_units",
                     "events", "unit_target_observations", "capture_hook_observations", "siege_damage_observations",
                     "game_logs", "duel_hook_observations", "duel_resolution_observations", "siege_captures" })
        {
            var fields = new List<string>();
            using (var info = db.Prepare($"PRAGMA table_info({table})"))
                while (info.Step()) fields.Add($"quote({info.Text(1)})");
            using var q = db.Prepare($"SELECT {string.Join("||','||", fields)} FROM {table} ORDER BY 1");
            while (q.Step()) results += "|" + table + "|" + q.Text(0);
        }
        return results;
    }

    private const string Snapshots = """
        ALTER TABLE battle_units ADD COLUMN source_observation_id INTEGER;
        UPDATE battle_units SET source_observation_id=1 WHERE battle_event_id=2;
        CREATE TABLE unit_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,slot INTEGER,record_data BLOB,source_key TEXT UNIQUE);
        CREATE TABLE city_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,city_id INTEGER,record_data BLOB,source_key TEXT UNIQUE);
        CREATE TABLE unit_target_observations(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
            observed_at TEXT,unit_slot INTEGER,leader_id INTEGER,target_kind TEXT,target_id INTEGER,
            target_leader_id INTEGER,source_observation_id INTEGER,source_key TEXT UNIQUE);
        WITH RECURSIVE seq(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM seq WHERE i<1000)
            INSERT INTO unit_observations SELECT i,2,2,'2026-02-04',7,zeroblob(512),'u'||i FROM seq;
        INSERT INTO city_observations SELECT id,2,2,'2026-02-04',1,zeroblob(360),'c'||id FROM unit_observations WHERE id<=500;
        INSERT INTO unit_target_observations VALUES(1,2,2,'2026-02-04',7,12,'city',1,NULL,2,'t1');
        INSERT INTO unit_observations VALUES(1001,1,1,'2026-01-01',1,zeroblob(512),'old-unit');
        INSERT INTO city_observations VALUES(1001,1,1,'2026-01-01',1,zeroblob(360),'old-city');
        """;
}
