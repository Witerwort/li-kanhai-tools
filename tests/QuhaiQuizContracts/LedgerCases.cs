using System.Buffers.Binary;
using System.Text;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;
using RulerSwitch;

internal static partial class Program
{
    private static void CheckLedger(string[] args)
    {
        string root = Path.GetFullPath(args is [var directory] ? directory : Environment.CurrentDirectory);
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        if (checks?.Name != "checks" || checks.Parent?.Parent?.Name != "栗子看海工具"
            || !root.StartsWith(Path.Combine(checks.FullName, "fixtures") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Quiz ledger requires a folder under the fixed checks/fixtures path.");
        for (DirectoryInfo? parent = new(root); parent is not null; parent = parent.Parent)
            if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Fixture paths cannot use junctions or symbolic links.");
        string fixture = Path.Combine(root, "quiz-ledger");
        if (Directory.Exists(fixture)) throw new IOException("Expected unused quiz ledger folder.");
        Directory.CreateDirectory(fixture);
        string path = Path.Combine(fixture, "danmaku-points.sqlite3");
        try
        {
            CheckDifficultySettings(fixture);
            CheckScenario(fixture);
            var store = new PointStore(fixture);
            var ledger = (IQuizLedger)store;
            Require(ledger.QuizOwner(First) == First.Key && !File.Exists(path), "读取新账号归属不创建账本");
            store.Save(new PointRules { Enabled = true });
            store.Adjust(First, 30, "合成余额");
            store.Adjust(Linked, 1, "合成关联账号");
            store.Link(store.PreviewLink(First, Linked));
            Require(ledger.QuizOwner(Linked) == First.Key, "复用现有积分主账号");
            long firstBalance = store.Balance(First);

            QuizCredit[] credits = [new(First, 5), new(Linked, 1), new(Second, 1)];
            var one = Task.Run(() => ledger.AwardQuiz("fixture-session-round-1", credits));
            var two = Task.Run(() => ledger.AwardQuiz("fixture-session-round-1", credits));
            Task.WaitAll(one, two);
            Require(one.Result.SequenceEqual(two.Result) && one.Result.Count == 2
                && store.Balance(Linked) == firstBalance + 5 && store.Balance(Second) == 1,
                "并发重复结算仅入账一次且关联账号合并");
            Require(store.History(First).Count(line => line.Contains("fixture-session-round-1")) == 1,
                "答题流水可按场次题号追查");
            store.Save(new PointRules());
            Require(ledger.AwardQuiz("fixture-disabled", [new(Third, 5)]).Count == 0 && store.Balance(Third) == 0,
                "积分关闭时结算拒绝发奖");
            store.Save(new PointRules { Enabled = true });

            using (var db = new SqliteConnection(path))
                db.Exec("""
                    CREATE TRIGGER fixture_fail_reward BEFORE INSERT ON quiz_awards
                    WHEN NEW.uid='bili/104' BEGIN SELECT RAISE(ABORT,'synthetic write error'); END;
                    """);
            Reject(() => ledger.AwardQuiz("fixture-session-rollback", [new(Second, 5), new(Third, 1)]), "注入后半段写入错误");
            Require(store.Balance(Second) == 1 && store.Balance(Third) == 0, "奖励流水与全部赢家在事务内回滚");
            using (var db = new SqliteConnection(path)) db.Exec("DROP TRIGGER fixture_fail_reward");
            Require(ledger.AwardQuiz("fixture-session-rollback", [new(Second, 5), new(Third, 1)]).Count == 2
                && store.Balance(Second) == 6 && store.Balance(Third) == 1, "恢复后同号重试一次结算");

            string owner = ledger.QuizOwner(First);
            long before = store.Balance(First);
            Require(ledger.ReserveQuiz(Second, "fixture-low", Second.Key, 10, "转盘").HoldId == 0
                && store.Balance(Second) == 6, "余额不足时没有扣分");
            Reject(() => ledger.ReserveQuiz(Linked, "fixture-stale-owner", Linked.Key, 10, "转盘"), "关联过期后停止预留");
            var spin = ledger.ReserveQuiz(First, "fixture-spin", owner, 10, "转盘");
            Require(spin.HoldId > 0 && spin.Balance == before - 10, "预留降低可用余额");
            var replay = ledger.ReserveQuiz(Linked, "fixture-spin", owner, 10, "转盘");
            Require(replay.Duplicate && replay.HoldId == 0, "已预留的同消息不能再次扣分");
            Reject(() => ledger.ReserveQuiz(Linked, "fixture-pending-conflict", owner, 5, "点题"), "共享账号的未决预留阻止新消费");
            Require(ledger.FinishQuiz(spin.HoldId, false) == before
                && ledger.FinishQuiz(spin.HoldId, false) == before, "确定未写入时释放预留且重试幂等");
            Reject(() => ledger.FinishQuiz(spin.HoldId, true), "拒绝用不同结果重放旧预留");

            spin = ledger.ReserveQuiz(Linked, "fixture-partial-refund", owner, 10, "转盘");
            Require(ledger.FinishQuiz(spin.HoldId, true, 5) == before - 5
                && ledger.FinishQuiz(spin.HoldId, true, 5) == before - 5, "返还五分按单笔结算");
            Require(ledger.ReserveQuiz(First, "fixture-partial-refund", owner, 10, "转盘").Duplicate,
                "结束后重放仍无法重复抽奖");
            var invalidated = ledger.ReserveQuiz(Linked, "fixture-invalidated-entitlement", owner, 10, "转盘");
            Require(ledger.FinishQuiz(invalidated.HoldId, true) == before - 15, "已完成消费但权益尚未提交");
            Require(ledger.CancelQuiz(invalidated.HoldId) == before - 5
                && ledger.CancelQuiz(invalidated.HoldId) == before - 5
                && ledger.ReserveQuiz(Linked, "fixture-invalidated-entitlement", owner, 10, "转盘").Duplicate,
                "场外权益失效后仅退回本次费用并继续拒绝重放");
            var uncertain = ledger.ReserveQuiz(First, "fixture-uncertain-write", owner, 10, "转盘");
            var restarted = (IQuizLedger)new PointStore(fixture);
            Require(uncertain.HoldId > 0 && store.Balance(First) == before - 15
                && restarted.ReserveQuiz(First, "fixture-uncertain-write", owner, 10, "转盘").Duplicate,
                "未确认写入保留预留，重建对象后仍拒绝重复抽奖");
        }
        finally
        {
            foreach (string file in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
                if (File.Exists(file) && !new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    File.Delete(file);
            Directory.Delete(fixture);
        }
    }

    private static void CheckScenario(string fixture)
    {
        const int offset = 0xABE8, stride = 363, rows = 1651;
        byte[] body = new byte[offset + stride * rows + 4];
        body[0] = 92;
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(offset - 4), rows);
        body[^4] = 11;
        var roster = new (int Id, string Name, byte[] Stats)[]
        {
            (1, "甲将", [81, 79, 80, 70, 74]), (2, "乙将", [82, 78, 79, 75, 76]),
            (3, "丙将", [78, 78, 80, 70, 76]), (4, "丁将", [77, 79, 79, 75, 74]),
            (5, "重名", [68, 69, 70, 71, 72]), (6, "重名", [65, 69, 70, 71, 72]),
            (7, "同值甲", [60, 61, 62, 63, 64]), (8, "同值乙", [60, 61, 62, 63, 64]),
            (3001, "自建", [96, 96, 96, 96, 96]), (10, "空五维", [0, 0, 0, 0, 0]),
            (11, "单线特解", [90, 80, 75, 60, 53]),
        };
        for (int i = 0; i < roster.Length; i++)
        {
            int at = offset + stride * i;
            var row = roster[i];
            BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(at + 0xCE), checked((ushort)row.Id));
            Encoding.Unicode.GetBytes(row.Name).CopyTo(body, at);
            row.Stats.CopyTo(body, at + 0xDE);
        }
        byte[] header = new byte[0x2F2];
        header[0] = 92;
        "SN14SCEXVER0001"u8.CopyTo(header.AsSpan(4));
        Encoding.Unicode.GetBytes("合成剧本").CopyTo(header, 0x1A6);
        string path = Path.Combine(fixture, "scedaex001.s14");
        try
        {
            File.WriteAllBytes(path, [.. header, .. LwcCodec.Compress(body)]);
            var layout = new OfficerLayout(false, 0, false);
            var offsets = OfficerLayout.Abilities.Select(name => layout[name].Offset).ToArray();
            var scenario = QuizScenarioReader.ReadAsync(path, "2.8", offsets, default).GetAwaiter().GetResult();
            Require(scenario.IsCurrent() && scenario.Title == "合成剧本"
                && scenario.Questions.Count(q => q.Difficulty == QuizDifficulty.Normal) == 5
                && scenario.Questions.All(q => q.Version == "2.8" && q.IsLocal && q.Options.Count == 4
                    && q.Source.Contains("合成剧本") && q.Answer is "甲将" or "乙将" or "丙将" or "丁将" or "单线特解"),
                "剧本读取只纳入名字和五维均唯一的非自建武将");
            foreach (var tier in new[] { QuizDifficulty.Hard, QuizDifficulty.Expert })
            {
                var questions = scenario.Questions.Where(q => q.Difficulty == tier).ToArray();
                Require(questions.Length > 0 && questions.All(q => q.Evidence is { } proof
                    && proof.Conditions.Count >= 3 && proof.Conditions.All(condition => q.Prompt.Contains(condition))
                    && proof.Candidates.Where(candidate => candidate.Matches.All(match => match)).Select(candidate => candidate.Answer)
                        .SequenceEqual(new[] { q.Answer })), $"{tier} 本地武将题保留可核对的唯一解条件");
                if (tier == QuizDifficulty.Expert)
                {
                    Require(questions.All(card => card.Answer != "单线特解"), "单一计算可猜出的武将不能混入极难");
                    foreach (var card in questions)
                    {
                        var proof = card.Evidence ?? throw new InvalidOperationException("本地极难题缺少候选证据");
                        Require(Enumerable.Range(0, proof.Conditions.Count)
                            .All(i => proof.Candidates.Count(candidate => candidate.Matches[i]) > 1),
                            $"{card.Id} 本地极难题所有数值单独判断均存在多个候选");
                    }
                }
            }
            var localFacts = scenario.ModelFacts ?? throw new InvalidOperationException("本地剧本未提供可选事实表");
            var standard = QuizFactBuilder.Standard("2.8");
            Require(localFacts.IsLocal && standard.All(table => !table.IsLocal)
                && standard.SelectMany(table => table.Subjects).All(subject => subject.Name is not ("甲将" or "单线特解")),
                "本地事实表与默认模型资料隔离");
            string authorizedPrompt = QuizModel.Prompt([localFacts], QuizDifficulty.Hard);
            Require(!QuizModel.Prompt([localFacts], QuizDifficulty.Expert).Contains("甲将"),
                "极难机制使用公共资料，即使允许本地剧本也不发送旧式本地事实");
            Require(authorizedPrompt.Contains("甲将") && !authorizedPrompt.Contains(path)
                && !authorizedPrompt.Contains("scedaex001", StringComparison.OrdinalIgnoreCase),
                "显式选择的本地事实也仅含最小资料，不发送剧本路径");
            using (var append = File.Open(path, FileMode.Append)) append.WriteByte(0);
            Require(!scenario.IsCurrent(), "剧本变化后旧题作废");
        }
        finally { File.Delete(path); }
    }

    private static void Reject(Action attempt, string description)
    {
        Exception? failure = null;
        try { attempt(); }
        catch (Exception error) when (error is InvalidOperationException or IOException) { failure = error; }
        Require(failure is not null, description);
    }
}
