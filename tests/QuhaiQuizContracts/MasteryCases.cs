using System.Text.Json;
using System.Text.Json.Nodes;
using LiKanhaiTools;

internal static partial class Program
{
    private static void CheckMastery()
    {
        foreach (var version in new[] { "2.7", "2.8" })
        {
            var tables = QuizFactBuilder.Standard(version);
            CheckMasteryProbabilityDomain(version, tables.Single(item => item.Id == "M1"));
            CheckMasteryPolicyPlan(version, tables.Single(item => item.Id == "M5"));
            CheckMasteryKnownLiveFailures(version, tables);
            var table = tables.Single(item => item.Id == "M2");
            using var prompt = JsonDocument.Parse(QuizModel.Prompt([table], QuizDifficulty.Expert));
            var source = prompt.RootElement.GetProperty("tables")[0];
            var operations = source.GetProperty("mastery").GetProperty("operations").EnumerateArray()
                .Select(item => item.GetProperty("id").GetString()).ToHashSet();
            Require(source.GetProperty("version").GetString() == version
                && operations.IsSupersetOf(new[] { "segment", "morale_points", "loss_after_morale", "reflect" }),
                $"{version} 极难公开资料提供分步规则及版本");

            const int deployed = 7750, originalLoss = 1250, capPercent = 8, exchangePercent = 55, moraleCap = 3, reflectedPercent = 25, remainingTroops = 6500;
            const int troopsPerMorale = 50;
            int cappedLoss = Math.Min(originalLoss, deployed * capPercent / 100);
            int actualMorale = Math.Min(moraleCap, cappedLoss * exchangePercent / (100 * troopsPerMorale));
            int remainingLoss = Math.Min(remainingTroops, cappedLoss - actualMorale * troopsPerMorale);
            int final = remainingLoss * reflectedPercent / 100;
            Require((cappedLoss, actualMorale, remainingLoss, final) == (620, 3, 470, 117),
                "离线独立核算单段限制、士气抵扣和反弹的连续取整");

            const string question = "现场问答，防守部队先限制单段损兵，再兑换士气，最后能给攻击者反弹多少兵损？";
            var inputs = new[]
            {
                new { id = "p1", label = "出征兵力", value = deployed },
                new { id = "p2", label = "原始兵损", value = originalLoss },
                new { id = "p3", label = "单段上限比例", value = capPercent },
                new { id = "p4", label = "兑换比例", value = exchangePercent },
                new { id = "p5", label = "实扣士气上限", value = moraleCap },
                new { id = "p6", label = "反弹比例", value = reflectedPercent },
                new { id = "p7", label = "当前守军兵力", value = remainingTroops },
            };
            var steps = new[]
            {
                new { op = "segment", args = new[] { "p1", "p2", "p3" }, value = cappedLoss },
                new { op = "morale_points", args = new[] { "s1", "p4", "p5" }, value = actualMorale },
                new { op = "loss_after_morale", args = new[] { "s1", "s2", "p7" }, value = remainingLoss },
                new { op = "reflect", args = new[] { "s3", "p6" }, value = final },
            };
            string content = JsonSerializer.Serialize(new { questions = new[] { new
            {
                tableId = table.Id, question, inputs, steps, answer = final, options = new[] { 100, final, 126, 155 },
                hint1 = "先按单段兵损上限来算。", hint2 = "换算士气抵扣后再算反弹。",
                explanation = "先算620兵损，再实扣3点士气，剩470兵损，反弹向下取整为117。",
            } } });
            var parsed = QuizModel.ApplyDetailed([table], QuizDifficulty.Expert, content);
            var verified = parsed.Questions.Single();
            Require(verified.Mastery is not null && verified.Answer == "117" && verified.Prompt.Contains(question)
                && verified.Options.SequenceEqual(new[] { "100", "117", "126", "155" })
                && new[] { "620", "470", "117" }.All(value => verified.Explanation!.Contains(value)),
                $"{version} 核验后的四步算式、选项和答案进入正式题卡");
            Require(inputs.All(input => verified.Prompt.Contains(input.label)
                && verified.Prompt.Contains(input.value.ToString(System.Globalization.CultureInfo.InvariantCulture))),
                "实际玩家看到全部七项题设，没有后台隐藏输入");
            var round = new QuizRound(verified, Opened, true);
            round.Answer(First, First.Key, "mastery-numeric", "答１１７", Opened.AddSeconds(1));
            Require(round.Winners.Single().Points == 5, "复杂计算题沿用数字抢答与奖励");
            var choice = new QuizRound(verified, Opened, true);
            choice.ShowStage(3, Opened.AddSeconds(145));
            choice.Answer(First, First.Key, "mastery-letter", "B", Opened.AddSeconds(146));
            Require(choice.Winners.Single().Viewer == First, "极难结果对应实际四选项位置");

            string Alter(Action<JsonObject> mutate)
            {
                var root = JsonNode.Parse(content)!.AsObject();
                mutate(root["questions"]![0]!.AsObject());
                return root.ToJsonString();
            }

            var repaired = QuizModel.ApplyDetailed([table], QuizDifficulty.Expert, Alter(item =>
            {
                item["answer"] = 118;
                item["steps"]![3]!["value"] = 118;
                item["options"]![1] = 118;
            }));
            Require(repaired.Questions.Single().Answer == "117"
                && repaired.Repairs.Any(repair => repair.Reason == "mastery-step-4")
                && repaired.Repairs.Any(repair => repair.Reason == "mastery-answer"),
                "结构和资料成立时独立重算并明确记录模型错算");
            foreach (string invalid in new[]
            {
                Alter(item => item["steps"]![0]!["args"]![0] = "s4"),
                Alter(item => item["steps"]![0]!["op"] = "unknown_operation"),
                Alter(item => item["steps"]!.AsArray().RemoveAt(3)),
                Alter(item => item["inputs"]![5]!["id"] = "p1"),
                Alter(item => item["inputs"]!.AsArray().RemoveAt(4)),
                Alter(item => item["options"]![0] = 117),
                Alter(item => item["tableId"] = "private-foreign-table"),
            })
                Require(QuizModel.Apply([table], QuizDifficulty.Expert, invalid).Count == 0,
                    "错误步骤引用、重复输入选项或未知资料不能进入极难队列");
        }
    }

    private static void CheckMasteryProbabilityDomain(string version, QuizFactTable table)
    {
        var weighted = table.Mastery!.Operations.Single(operation => operation.Id == "weighted_entry_bp");
        Require(weighted.Evaluate([10_000, 300_000, 300_000]) is null
            && weighted.Evaluate([8000, 5, 14]) is null
            && weighted.Evaluate([8000, 8, 6]) is null
            && weighted.Evaluate([10_001, 6, 14]) is null,
            $"{version} 联合概率拒绝可溢出的伪造权重、非法单城权重、无效总权重与概率");
        Require(weighted.Evaluate([3850, 6, 14]) == 1650
            && weighted.Evaluate([10_000, 8, 368]) == 217
            && weighted.Evaluate([0, 2, 6]) == 0,
            $"{version} 合法权重下精确缩放并在最终一步向下取整");
    }

    private static void CheckMasteryKnownLiveFailures(string version, IReadOnlyList<QuizFactTable> tables)
    {
        QuizModelParseResult Apply(string tableId, string planId, int[] values, string question, string explanation)
        {
            var table = tables.Single(item => item.Id == tableId);
            string output = JsonSerializer.Serialize(new { questions = new[]
            {
                new { tableId, planId, values, question, hint1 = "先核对各条件。", hint2 = "再按顺序结算。", explanation },
            } });
            return QuizModel.ApplyDetailed([table], QuizDifficulty.Expert, output);
        }

        int[] rivals = [96, 88, 84, 78, 76, 118, 112, 108, 104, 100, 6, 2];
        var contradictory = Apply("M1", "escape_city_chain", rivals,
            "甲先乙后争夺唯一名额，两人均突围成功才轮到后序者抽城；乙抽中目标城且成功投效的联合概率是多少基点？",
            "先序者占位与后序者入选需要分开考虑。");
        Require(contradictory.Questions.Count == 0, $"{version} 真实回包的先后分支冲突不能上屏");
        var probability = Apply("M1", "escape_city_chain", rivals,
            "按甲先乙后争夺唯一名额，乙最终突围并投效目标城的联合概率是多少基点？",
            "先序者失败且后序者成功，然后才进入后序者抽城。");
        Require(probability.Questions.Single().Answer == "2025",
            $"{version} 不同名将分档、唯一名额竞争与抽城连续结算");

        const string redirectQuestion = "同一战法换成新承接队后，本队少损失多少兵？";
        const string redirectExplanation = "按各队能承接的容量分流，再分别核对两种情形实扣士气。";
        var equalExchange = Apply("M2", "redirect_saving", [8400, 45, 1200, 3600, 60, 5, 9000],
            redirectQuestion, redirectExplanation);
        Require(equalExchange.Questions.Count == 0
            && equalExchange.Rejections.Any(item => item.Reason == "mastery-redirect-equal-morale"),
            $"{version} 实际扣士气相同、抵扣相消的两方案不作为极难题");
        var redirect = Apply("M2", "redirect_saving", [1200, 65, 150, 700, 55, 8, 4000],
            redirectQuestion, redirectExplanation).Questions.Single();
        Require(redirect.Answer == "400" && redirect.Mastery!.Steps.Where(step => step.Operation == "morale_points")
                .Select(step => step.Value).SequenceEqual(new[] { 8, 5 }),
            $"{version} 两种承接方案分别实扣8点与5点士气，净差为400兵");
        var misleading = Apply("M5", "policy_swap", [9, 7, 2],
            "替换施政组合后，一样的瓮城筑法记录值如何变化？",
            "瓮城筑法与金城汤池都贡献瓮城筑法效果，经世济民不贡献。");
        Require(misleading.Questions.Single().Answer == "-500"
            && misleading.Repairs.Any(repair => repair.Reason == "mastery-explanation")
            && !misleading.Questions[0].Explanation!.Contains("经世济民不贡献"),
            $"{version} 实际回包错误的政策归属解说必须回填");

        Require(Apply("M3", "coverage_arrival", [13, 7], "两窗不重叠的覆盖天数是多少？",
                "先算剩余期间，再比较交集。").Questions.Count == 0
            && Apply("M3", "coverage_arrival", [4, 2], "两窗不重叠的覆盖天数是多少？",
                "先算剩余期间，再比较交集。").Questions.Count == 0
            && Apply("M3", "coverage_arrival", [6, 4], "两窗仅被其中一项覆盖的天数是多少？",
                "按半开区间算并集和交集，再比较两者。").Questions.Single().Answer == "6",
            $"{version} 余窗题拒绝完全分离、完全包含，保留真正交叠");
        Require(Apply("M5", "level_needed", [4, 3, 3, 34], "目前还需升多少级？",
                "从当前等级逐级找达标记录。").Questions.Count == 0,
            $"{version} 当前已达目标的零级政策题不能进入极难");
    }

    private static void CheckMasteryPolicyPlan(string version, QuizFactTable table)
    {
        var payload = new
        {
            tableId = table.Id,
            planId = "level_needed",
            values = new[] { 3, 3, 3, 30 },
            question = "当前等级的记录没有达到目标，应至少增加几级才能达到？",
            hint1 = "先合计真正有贡献的政策等级。",
            hint2 = "从当前等级往上逐级核对记录。",
            explanation = "当前记录不足，从当前等级往上找第一个达标的等级。",
        };
        string content = JsonSerializer.Serialize(new { questions = new[] { payload } });
        var parsed = QuizModel.ApplyDetailed([table], QuizDifficulty.Expert, content);
        Require(parsed.Questions.Count == 1, $"{version} 一夜良城分档回落的推演仍可出题");
        var question = parsed.Questions.Single();
        Require(question.Mastery?.PlanId == "level_needed" && question.Answer == "1"
            && question.Options.Count == 4 && question.Options.Distinct().Count() == 4
            && question.Explanation!.Contains("10"),
            $"{version} 一夜良城当前9级记录为26，目标30必须升到10级，不能误用此前8级达标");
        Require(question.Prompt.Contains("目标原始记录值=30") && question.Prompt.Contains(payload.question),
            "模型计划的原始题干和自选输入进入正式题卡");
        string invalid = JsonSerializer.Serialize(new { questions = new[] { payload with { values = new[] { 3, 3, 11, 30 } } } });
        Require(QuizModel.Apply([table], QuizDifficulty.Expert, invalid).Count == 0,
            "模型输入超出所选机制的合法等级不能出题");
    }
}
