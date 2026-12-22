using System.Xml.Linq;
using LiKanhaiTools;
using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

internal static class BattleEventContracts
{
    public static readonly string[] Columns = ["击破敌队", "自队覆灭", "助攻", "出征次数", "擒王", "灭国",
        "净伤害", "战损比", "单挑胜率", "最长连胜", "击破对手", "击破比", "击破排名"];
    public static readonly string[] Types = ["全部", "单挑", "抓捕", "攻城", "死亡", "击破", "灭国"];

    public static void Run(string root)
    {
        int tests = 0;
        void Check(bool pass, string name)
        {
            if (!pass) throw new Exception("战绩扩展断言失败：" + name);
            tests++;
        }
        var path = Path.Combine(root, "battle.sqlite3");
        Fx.CreateFixture(path);
        var query = new RecordQueryPageService(path);
        var legacyBytes = File.ReadAllBytes(path);
        var legacy = query.GetBattlePerformance("测试局");
        var previous = legacy.Single(x => x.OfficerId == 10);
        Check(previous.Defeats == null && previous.Defeated == null && previous.Sorties == null &&
            previous.Assists == null && previous.RulerCaptures == null && previous.ForceKills == null,
            "旧库无新证据应保留未记录语义");
        Check(previous.DamageDone == 30 && previous.DamageTaken == 0 && previous.NetDamage == 30 &&
            previous.BestDuelStreak == 1 && previous.DuelWinRate == 100, "旧局有证据可直接统计");
        Check(legacy.Single(x => x.OfficerId == 20).DuelWinRate == null, "无单挑不算零胜率");
        Check(legacyBytes.SequenceEqual(File.ReadAllBytes(path)), "旧库只读查询不迁移");
        Fx.Exec(path, """
            INSERT INTO events VALUES
                (104,2,1,'2026-02-04T00:00:00+00:00','coverage_defeat',NULL,NULL,NULL,NULL,NULL,NULL,'d'),
                (105,2,1,'2026-02-04T00:00:00+00:00','coverage_sortie',NULL,NULL,NULL,NULL,NULL,NULL,'s');
            """);
        var covered = query.GetBattlePerformance("测试局").Single(x => x.OfficerId == 10);
        Check(covered.Defeats == 0 && covered.Defeated == 0 && covered.Sorties == 0, "有采集覆盖且未发生时显示零");
        var replyPath = Path.Combine(root, "reply.sqlite3");
        Fx.CreateFixture(replyPath);
        BiliReplyContracts.Run(replyPath);
        VerifyPartialCoverage(Check, replyPath, root);
        Fx.Exec(path, MoreBattles);
        var before = File.ReadAllBytes(path);
        var results = query.GetBattlePerformance("测试局");
        var zhao = results.Single(x => x.OfficerId == 10);
        Check(zhao.Defeats == 2 && zhao.Defeated == 1 && zhao.Sorties == 1 &&
            zhao.RulerCaptures == 1 && zhao.ForceKills == 1, "击破、覆灭、出征、擒王、灭国按当前局统计");
        Check(zhao.Kills == 1 && zhao.Deaths == 0, "部队击破与武将生死独立");
        Check(zhao.NetDamage == 15 && zhao.DamageRatio == 2, "仅按野战伤害 30/15 计算");
        Check(zhao.BestDuelStreak == 2 && zhao.DuelWinRate == 75, "胜胜负胜的最长连胜和胜率");
        Check(results.Single(x => x.OfficerId == 11).Assists == 1, "攻城辅助与击破助攻分开");
        Check(results.Single(x => x.OfficerId == 33).Defeats == 1, "同名武将编号不同，不混算");
        Check(results.Single(x => x.OfficerId == 13).Defeated == 3, "无来源的覆灭仍计败方");
        Check(query.GetBattlePerformance("旧局").Single(x => x.OfficerId == 10).Defeats == 1,
            "换局隔离");
        var table = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.PersonBattle, results,
            new Dictionary<long, string> { [1] = "曹操军", [2] = "刘备军" });
        var row = table.Rows.Single(x => x.Tag is 10L);
        Check(table.Columns.Skip(12).SequenceEqual(Columns) && table.Filters.Count == 26 && row.Texts.Length == 25,
            "日常战绩隐藏单次出征和势力交战两列与对应筛选");
        Check(row.Texts[22].Contains("吕布") && row.Texts[22].Contains("关羽") && row.Texts[24] == "1",
            "击破对手与排行");
        Check(row.Texts[23].Contains('2') && row.Texts[15] == "1" && table.Views.Keys.SequenceEqual(["击破排行"]),
            "保留击破比、出征次数和排行，隐藏出征明细与势力交战");
        for (int index = 13; index < table.Filters.Count; index++)
        {
            var field = table.Filters[index];
            var state = new RecordFilterState();
            int column = index - 1;
            Check(field.Column == column, "筛选列 " + column);
            if (field.Kind == RecordFilterKind.NumberRange)
            {
                string value = (row.Numbers[column] ?? row.Texts[column]).ToString()!;
                state.SetLow(index, value);
                state.SetHigh(index, value);
            }
            else state.SetText(index, row.Texts[column].Split('，')[0]);
            Check(RecordTableModel.Filter(table, state).Any(i => table.Rows[i].Tag is 10L), "筛选 " + field.Label);
            state.SetLow(index, "9999999");
            state.SetText(index, "不存在字段");
            Check(RecordTableModel.Filter(table, state).Count == 0, "排除 " + field.Label);
        }
        var details = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.BattleDetails,
            new RecordDetailService(path).GetBattleDetails("测试局"));
        Check(details.Filters[0].Choices!.SequenceEqual(Types) && details.Filters.Count == 5, "明细新类型");
        Check(!details.Rows.Any(x => x.Tag is 20L or 28L || x.Texts[1] is "出征" or "归队") &&
            details.Rows.Any(x => x.Tag is 21L), "出征、归队不再挤占战绩明细位置");
        VerifyPage(Check, path);
        var career = new RecordFilterState();
        career.SetChoice(0, "击破");
        career.SetText(4, "张飞");
        Check(RecordTableModel.Filter(details, career).Select(i => details.Rows[i].Tag).SequenceEqual([21L]),
            "生涯可查助攻");
        career.SetText(4, "吕布");
        Check(RecordTableModel.Filter(details, career).Count == 3, "生涯可查败方");
        career.SetText(4, "关羽");
        Check(RecordTableModel.Filter(details, career).Count == 2, "生涯同时包括击破与被击破");
        VerifyViews(Check, table, details);
        var export = Path.Combine(root, "battle.xlsx");
        new RecordExcelExportService(path).Export("测试局", export);
        var xml = XDocument.Parse(Fx.ZipText(export, "xl/worksheets/sheet5.xml"));
        var rows = xml.Descendants().Where(x => x.Name.LocalName == "row").ToList();
        Check(Columns.Concat(["单次出征", "势力交战"]).All(c => rows[0].Elements().Any(x => x.Value == c)),
            "Excel 仍保留原战绩列");
        var zhaoExcel = rows.Skip(1).Single(r => r.Elements().First().Value == "10");
        Check(zhaoExcel.Elements().Any(x => x.Attribute("r")!.Value.StartsWith('J') && x.Value == "2"), "Excel 赵云击破两队");
        var reply = new NativeRecordQueryService(root).Query(DanmakuCommands.ParseRecordCommand("查询战绩：张飞")!,
            path, "测试局");
        Check(reply.Contains("助攻1") && reply.Contains("击破"), "弹幕新战绩");
        Check(before.SequenceEqual(File.ReadAllBytes(path)), "查询、弹幕和导出均不写入数据库");
        Fx.Exec(path, """
            CREATE TABLE possible_save_boundaries(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,observed_at TEXT);
            INSERT INTO possible_save_boundaries VALUES(1,2,1,'2026-02-05T00:00:02+00:00');
            """);
        var prior = query.GetBattlePerformance("测试局").Single(x => x.OfficerId == 10).Career.Expeditions.Single();
        Check(prior.Defeats == 1 && prior.Captures == 0 && !prior.Lost && prior.EndTime.Length == 0,
            "读档后的战果、被灭和归队不归到旧出征");
        var deleted = new RecordDeleteService(path).DeleteBattleEvents([21]);
        Check(deleted.DeletedEvents == 1 && File.Exists(deleted.BackupPath), "击破事件有备份并可删除");
        using var db = new RecordReadService(path).Open();
        using var statement = db.Prepare("SELECT COUNT(*) FROM battle_participants WHERE battle_event_id=21");
        Check(statement.Step() && statement.Int64(0) == 0, "删除击破同步清理助攻");
        RecordMaintenanceContracts.Run(root, MoreBattles, Check);
        Console.WriteLine($"PASS {tests} checks record-battle-events");
    }

    private static void VerifyPartialCoverage(Action<bool, string> check, string path, string root)
    {
        Fx.Exec(path, """
            DELETE FROM battle_events;
            DELETE FROM battle_participants;
            DELETE FROM capture_hook_observations;
            DELETE FROM siege_damage_observations WHERE id<>3;
            ALTER TABLE siege_damage_observations ADD COLUMN attacker_force_id INTEGER;
            ALTER TABLE siege_damage_observations ADD COLUMN leader_force_id INTEGER;
            UPDATE siege_damage_observations SET attacker_force_id=2,leader_force_id=1;
            INSERT INTO events VALUES
                (104,2,1,'2026-02-04T00:00:00+00:00','coverage_sortie',NULL,NULL,NULL,NULL,NULL,NULL,'s');
            INSERT INTO battle_events VALUES
                (20,2,1,'2026-02-03T00:00:00+00:00','sortie',NULL,10,NULL,NULL,2,'start',NULL);
            """);
        var results = new RecordQueryPageService(path).GetBattlePerformance("测试局");
        var table = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.PersonBattle, results);
        var row = table.Rows.Single(x => x.Tag is 10L);
        check(row.Texts[15] == "1" && row.Texts[18] == "30", "仅出征与伤害的已采集值仍可用");
        check(row.Texts[12] == "-" && row.Texts[13] == "-" && row.Texts[14] == "-" && row.Texts[16] == "-" &&
            row.Texts[17] == "-", "只采出征不能推定已采击破、助攻、擒王或灭国");
        var trip = results.Single(x => x.OfficerId == 10).Career.Expeditions.Single();
        check(trip.RecordedDefeats == null && trip.RecordedAssists == null, "出征汇总未知数不得写零");
        string report = Path.Combine(root, "battle.xlsx");
        new RecordExcelExportService(path).Export("测试局", report);
        var xml = XDocument.Parse(Fx.ZipText(report, "xl/worksheets/sheet5.xml"));
        var person = xml.Descendants().Single(x => x.Name.LocalName == "row" && x.Elements().First().Value == "10");
        check(!person.Elements().Any(x => "JKLNO".Contains(x.Attribute("r")!.Value[0]) && x.Value == "0") &&
            !person.Value.Contains("击破0") && !person.Value.Contains("助攻0"), "Excel 零值和缺证分开");
        var reply = new NativeRecordQueryService(root).Query(DanmakuCommands.ParseRecordCommand("查询战绩：赵云")!,
            path, "测试局");
        check(reply.Contains("出征1") && !reply.Contains("击破0") && !reply.Contains("助攻0") &&
            !reply.Contains("擒王0") && !reply.Contains("灭国0") && !reply.Contains("覆灭0"), "弹幕仅展示有证据的计数");
        Fx.Exec(path, """
            INSERT INTO events VALUES
                (105,2,1,'2026-02-03T00:00:00+00:00','coverage_defeat',NULL,NULL,NULL,NULL,NULL,NULL,'d');
            """);
        var covered = RecordQueryTableBuilder.Build(RecordQueryTableBuilder.PersonBattle,
            new RecordQueryPageService(path).GetBattlePerformance("测试局"));
        var coveredRow = covered.Rows.Single(x => x.Tag is 10L);
        check(coveredRow.Texts.Skip(12).Take(3).All(x => x == "0"), "有采集覆盖时保留实测零值");
        new RecordExcelExportService(path).Export("测试局", report);
        var confirmed = XDocument.Parse(Fx.ZipText(report, "xl/worksheets/sheet5.xml")).Descendants()
            .Single(x => x.Name.LocalName == "row" && x.Elements().First().Value == "10");
        check(confirmed.Elements().Count(x => "JKL".Contains(x.Attribute("r")!.Value[0]) && x.Value == "0") == 3,
            "有击破覆盖时 Excel 保留击破、覆灭、助攻零值");
        var response = new NativeRecordQueryService(root).Query(DanmakuCommands.ParseRecordCommand("查询战绩：赵云")!,
            path, "测试局");
        check(response.Contains("击破0") && response.Contains("覆灭0") && response.Contains("助攻0"),
            "有击破覆盖时弹幕显示已确认零值");
    }

    private static void VerifyViews(Action<bool, string> check, RecordTable table, RecordTable details)
    {
        var panel = new RecordTableViewModel(true);
        panel.Load(table, false);
        panel.AddFilter(13);
        panel.Filters.SetLow(13, "2");
        check(panel.Rows() is [{ Tag: 10L }], "桌面击破次数下限");
        var ranking = table.Views["击破排行"];
        check(!panel.Load(ranking, true) && panel.Active.SequenceEqual([0]) && panel.Rows().Count == 3,
            "切到排行清理战绩筛选");
        check(panel.Rows().Select(x => x.Texts[2]).SequenceEqual(["1", "2", "2"]) &&
            panel.Rows()[0].Texts[1] == "10", "排行按击破次数并列计名次");
        panel.Filters.SetText(0, "赵云");
        panel.AddFilter(1);
        panel.Filters.SetLow(1, "33");
        check(panel.Rows() is [{ Texts: ["赵云", "33", "2", "1", ..] }], "桌面按编号筛选同名武将");
        panel.Sort(3);
        panel.Sort(3);
        check(panel.Load(ranking, true) && panel.Descending && panel.Rows().Count == 1,
            "刷新相同排行时保留筛选和排序");
        panel.Load(details, true);
        panel.Filters.SetChoice(0, "抓捕");
        panel.Filters.SetText(4, "赵云");
        check(panel.Rows() is [{ Tag: 26L }] && panel.Rows()[0].Texts[5].Contains("君主") &&
            panel.Rows()[0].Texts[5].Contains("处决"), "生涯明细中可查立即处决的君主");
        panel.Filters.SetChoice(0, "击破");
        panel.Filters.SetText(4, "#10");
        check(panel.Rows().Select(x => x.Tag).SequenceEqual([27L, 22L, 21L]),
            "生涯按编号检索，排除同名武将");
        panel.Filters.SetText(4, "#11");
        check(panel.Rows() is [{ Tag: 21L }], "生涯编号检索包括助攻");
        panel.Filters.SetText(4, "#1");
        check(panel.Rows().Count == 0, "生涯编号不按前缀模糊命中");
        panel.Clear();
        check(panel.Rows().Count == 0 && !panel.Load(ranking, true) && panel.Rows().Count == 3,
            "切局清空生涯并重建排行");
    }

    private static void VerifyPage(Action<bool, string> check, string path)
    {
        var workspace = new RecordWorkspace();
        var all = workspace.TablesAsync(path, "测试局").GetAwaiter().GetResult();
        foreach (var battle in new[] { false, true })
        foreach (var (page, expected) in battle ? all.Battles : all.Queries)
        {
            var result = workspace.PageAsync(path, "测试局", battle, page).GetAwaiter().GetResult();
            var single = (battle ? result.Battles : result.Queries).Single();
            check(single.Key == page && (battle ? result.Queries : result.Battles).Count == 0 &&
                !single.Value.ReadFailed && single.Value.Columns.SequenceEqual(expected.Columns) &&
                single.Value.Rows.Select(x => string.Join('|', x.Texts))
                    .SequenceEqual(expected.Rows.Select(x => string.Join('|', x.Texts))), "仅刷新当前页 " + page);
        }
    }

    private const string MoreBattles = """
        INSERT INTO entities VALUES (2,'person',33,'赵云'),(1,'person',10,'赵云'),(1,'person',20,'旧将');
        INSERT INTO person_forces VALUES(2,33,1),(1,10,2),(1,20,1);
        INSERT INTO battle_events VALUES
            (19,1,1,'2026-02-05T00:00:00+00:00','unit_defeat',NULL,10,20,1,2,'old',NULL),
            (20,2,1,'2026-02-05T00:00:00+00:00','sortie',NULL,10,NULL,NULL,2,'start',NULL),
            (21,2,1,'2026-02-05T00:00:01+00:00','unit_defeat',NULL,10,13,1,2,'defeat1',NULL),
            (22,2,1,'2026-02-05T00:00:02+00:00','unit_defeat',NULL,10,12,1,2,'defeat2',NULL),
            (23,2,1,'2026-02-05T00:00:03+00:00','duel',NULL,10,13,NULL,2,'duel_result',NULL),
            (24,2,1,'2026-02-05T00:00:04+00:00','duel',NULL,12,10,NULL,1,'duel_result',NULL),
            (25,2,1,'2026-02-05T00:00:05+00:00','duel',NULL,10,13,NULL,2,'duel_result',NULL),
            (26,2,1,'2026-02-05T00:00:06+00:00','capture',NULL,10,13,1,2,'capture_hook;executed;ruler',NULL),
            (27,2,1,'2026-02-05T00:00:07+00:00','unit_defeat',NULL,12,10,2,1,'defeat3',NULL),
            (28,2,1,'2026-02-05T00:00:08+00:00','sortie_end',NULL,10,NULL,NULL,2,'end',NULL),
            (29,2,1,'2026-02-05T00:00:09+00:00','unit_defeat',NULL,NULL,13,1,NULL,'defeat4',NULL),
            (30,2,1,'2026-02-05T00:00:10+00:00','unit_defeat',NULL,33,13,2,1,'defeat5',NULL),
            (31,2,1,'2026-02-05T00:00:11+00:00','force_fall',1,10,NULL,1,2,'fall',NULL);
        INSERT INTO battle_participants VALUES (21,11,'unit_assist',NULL);
        INSERT INTO siege_damage_observations VALUES
            (6,2,'2026-02-05T00:00:05+00:00',1,'unit',15,'12',12,10,NULL);
        ALTER TABLE siege_damage_observations ADD COLUMN attacker_force_id INTEGER;
        ALTER TABLE siege_damage_observations ADD COLUMN leader_force_id INTEGER;
        UPDATE siege_damage_observations SET attacker_force_id=2,leader_force_id=1 WHERE id=3;
        UPDATE siege_damage_observations SET attacker_force_id=1,leader_force_id=2 WHERE id=6;
        """;
}
