using LiKanhaiTools;

internal static partial class Program
{
    private static readonly DateTimeOffset Opened = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly Viewer First = new("bili", "101", "早到");
    private static readonly Viewer Linked = new("douyin", "102", "关联账号");
    private static readonly Viewer Second = new("bili", "103", "第二");
    private static readonly Viewer Third = new("bili", "104", "第三");
    private static readonly Viewer Fourth = new("bili", "105", "第四");
    private static readonly QuizQuestion Question = new("fixture-trait", "2.8", "个性",
        "盾卫减伤且增加射程，猜个性。", "清白", "本版新增", "尾字为白",
        ["缮甲", "清白", "摧城", "怖慑"], "合成来源", ["澄清"]);
    private static int _checks;

    private static async Task Main(string[] args)
    {
        CheckCatalog();
        CheckDifficultyCatalog();
        CheckMastery();
        CheckRound();
        await CheckModel();
        CheckLedger(args);
        CheckWheel();
        Console.WriteLine($"PASS {_checks} checks for 曲海问答与事件转盘");
    }

    private static void CheckCatalog()
    {
        var older = QuizCatalog.Standard("2.7").ToArray();
        var newer = QuizCatalog.Standard("2.8").ToArray();
        Require(older.Length > 5 && newer.Length > 5, "两版标准题均有独立内容");
        foreach (var (version, questions) in new[] { ("2.7", older), ("2.8", newer) })
        {
            Require(questions.Select(x => x.Id).Distinct().Count() == questions.Length, $"{version} 题号唯一");
            Require(questions.All(x => x.Version == version && !string.IsNullOrWhiteSpace(x.Source)), $"{version} 题卡注明版本与来源");
            Require(questions.All(x => x.Options.Count == 4 && x.Options.Distinct().Count() == 4
                && x.Options.Count(option => option == x.Answer) == 1), $"{version} 四个不同选项且正确项唯一");
        }
        Require(!older.Any(q => q.Answer is "清白" or "怖慑"), "2.7 不应混入两个 2.8 新增个性");
        var clear = newer.Single(q => q.Answer == "清白");
        Require(clear.Prompt.Contains("盾卫") && clear.Prompt.Contains("射程") && clear.Prompt.Contains("减伤"),
            "清白题须通过盾卫射程条件排除缮甲");
        Require(newer.Any(q => q.Answer == "靖边兴辽" && q.Prompt.Contains("政治")),
            "2.8 战法来源例题");
        Require(older.Any(q => q.Answer == "长河东流"), "2.7 更新记录来源例题");
        foreach (var (answer, before, after) in new[] { ("缮甲", "25%", "50%"), ("心学", "25%", "20%"), ("英主", "25%", "30%") })
            Require(older.Single(q => q.Answer == answer).Prompt.Contains(before)
                && newer.Single(q => q.Answer == answer).Prompt.Contains(after), $"版本差异 {answer}");
    }

    private static void CheckRound()
    {
        DateTimeOffset At(double seconds) => Opened.AddSeconds(seconds);
        var stages = new QuizRound(Question, Opened, true);
        foreach (var (time, stage, reward) in new[] { (0d, 0, 5), (19.999, 0, 5), (20, 1, 4),
                     (34.999, 1, 4), (35, 2, 3), (47.999, 2, 3), (48, 3, 2), (59.999, 3, 2) })
        {
            var round = new QuizRound(Question, Opened, true);
            Require(round.Stage(At(time)) == stage, $"第 {time}s 提示阶段");
            round.ShowStage(stage, At(time));
            Require(round.Answer(First, First.Key, "first", "　答：清白！　", At(time)), "全角前缀和句末标点");
            Require(round.Winners.Single().Points == reward, $"第 {time}s 首答奖励");
        }
        Require(stages.Ready(At(60)) && stages.Stage(At(60)) == 4, "无人答对时 60 秒揭晓");
        Require(!stages.Answer(First, First.Key, "late", "答清白", At(60)), "关闭边界拒绝答案");
        var delayed = new QuizRound(Question, Opened, true);
        delayed.ShowStage(1, At(21));
        delayed.Answer(First, First.Key, "before-visible", "清白", At(20.5));
        Require(delayed.Winners.Single().Points == 5, "提示真正显示前不降分");

        var roundWithWrongAnswer = new QuizRound(Question, Opened, true);
        Require(!roundWithWrongAnswer.Answer(First, First.Key, "pre", "清白", At(-1)), "拒绝开题前消息");
        Require(!roundWithWrongAnswer.IsGuess("查询战绩：清白", At(1))
            && !roundWithWrongAnswer.IsGuess("我的积分", At(1)), "已有查询不能误分流为抢答");
        roundWithWrongAnswer.Answer(First, First.Key, "early-choice", "Ｂ", At(1));
        roundWithWrongAnswer.Answer(Second, Second.Key, "prose", "清白还是缮甲", At(1));
        Require(roundWithWrongAnswer.Winners.Count == 0, "选项未发布且多答案不命中");
        Require(roundWithWrongAnswer.Answer(First, First.Key, "wrong", "答：缮甲", At(2)), "错误但明确的答题应占本阶段名额");
        roundWithWrongAnswer.Answer(Linked, First.Key, "linked", "清白", At(3));
        Require(roundWithWrongAnswer.Winners.Count == 0, "关联账号同阶段共享名额");
        roundWithWrongAnswer.ShowStage(1, At(20));
        roundWithWrongAnswer.Answer(Linked, First.Key, "linked", "清白", At(20));
        Require(roundWithWrongAnswer.Winners.Count == 0, "同平台消息重放不能重答");
        Require(roundWithWrongAnswer.Answer(Linked, First.Key, "linked-next", "澄清", At(20.1)), "新阶段允许确认过的别名");
        Require(roundWithWrongAnswer.Winners.Single().Owner == First.Key, "以主账号记奖");

        var follow = new QuizRound(Question, Opened, true);
        follow.ShowStage(3, At(48));
        follow.Answer(First, First.Key, "first", "答Ｂ", At(59));
        Require(follow.Winners.Count == 1 && follow.Winners[0].Points == 2, "选项发布后认可全角字母");
        Require(!follow.Ready(At(60)), "第 59 秒首答仍保留完整 5 秒");
        follow.Answer(Linked, First.Key, "same-owner", "清白", At(60.1));
        follow.Answer(Second, Second.Key, "first-follow", "清白", At(61));
        follow.Answer(Third, Third.Key, "second-follow", "B", At(62));
        follow.Answer(Fourth, Fourth.Key, "third-follow", "清白", At(63));
        Require(follow.Winners.Select(x => x.Owner).SequenceEqual(new[] { First.Key, Second.Key, Third.Key })
            && follow.Winners.Select(x => x.Points).SequenceEqual(new[] { 2, 1, 1 }), "到达顺序与两名跟答上限");
        Require(!follow.Ready(At(63.999)) && follow.Ready(At(64)), "跟答结束边界");
        follow.DisableScoring();
        Require(!follow.Scoring, "中途关闭积分使当前轮保持停发");

        var pure = new QuizRound(Question, Opened, false);
        var anonymous = new Viewer("douyin", "", "补读昵称");
        Require(pure.Answer(anonymous, "", "anonymous", "答清白", At(1)) && pure.HasAnonymousGuess
            && pure.Winners.Count == 0, "昵称补读显示参与但不占首答");
        pure.Answer(First, First.Key, "native", "清白", At(2));
        Require(!pure.Scoring && pure.Winners.Count == 1, "纯娱乐问答仍可展示实名胜者");

        var numeric = new QuizRound(Question with { Answer = "50%", Aliases = ["50"] }, Opened, true);
        numeric.Answer(First, First.Key, "numeric", "答５０", At(1));
        Require(numeric.Winners.Single().Points == 5, "百分比题的受控数字别名");

        var easy = new QuizRound(Question, Opened, true);
        easy.StartWithChoices();
        Require(easy.Stage(At(0)) == 3 && easy.CaptionText(3).Contains(Question.Prompt)
            && easy.CaptionText(3).Contains("D "), "四选一开场同时保留问题和选项");
        easy.ShowStage(3, At(0));
        easy.Answer(First, First.Key, "easy", "B", At(1));
        Require(easy.Winners.Single().Points == 2, "四选一从开场固定首答两分");
        var easyText = new QuizRound(Question, Opened, true);
        easyText.StartWithChoices();
        easyText.Answer(First, First.Key, "easy-text-before-options", "清白", At(1));
        Require(easyText.Winners.Single().Points == 2 && easyText.Stage(At(2)) == 3,
            "尚未轮播到选项时直接答对也按易题发两分并保留选项");

        var narrow = new QuizRound(Question, Opened, true);
        narrow.RequireVisibleChoices();
        Require(!narrow.Ready(At(60)) && !narrow.Ready(At(63)), "最后字幕页被普通查询轮播延迟时，不按裸六十秒揭晓");
        narrow.Answer(First, First.Key, "not-shown", "B", At(63));
        Require(narrow.Winners.Count == 0, "完整选项显示前的字母不参与判分");
        narrow.ShowStage(3, At(64));
        Require(!narrow.Ready(At(71.999)) && narrow.Ready(At(72)), "完整选项公布后保留八秒可答时间");
        narrow.Answer(First, First.Key, "shown", "B", At(71));
        Require(narrow.Winners.Single().Points == 2 && !narrow.Ready(At(75.999)) && narrow.Ready(At(76)),
            "真正显示后的字母有效，最后时刻首答仍有完整跟答时间");
        var hidden = new QuizRound(Question, Opened, true);
        hidden.RequireVisibleChoices();
        Require(hidden.Ready(At(90)), "永久不可见的最后页不会无限延长题目");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _checks++;
    }
}
