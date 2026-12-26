using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

internal static partial class QuizModel
{
    private const int MasteryValueLimit = 100_000_000;
    private static readonly Regex MasteryNumber = new(@"[+-]?\d+", RegexOptions.CultureInvariant);
    private static readonly Regex MasteryInputLabel = new(@"^[\p{L}][\p{L}\p{N}（）()_-]{1,17}$", RegexOptions.CultureInvariant);

    private static readonly Regex EscapeOrderContradiction = new(
        "(?:两人|二人|双方|甲乙(?:两人)?|甲和乙)(?:均|皆|都|同时|双双|全部)(?:能|已|顺利)?(?:突围|成功)" +
        "|(?:甲|先序者|先序候选)突围成功.{0,16}(?:乙|后序者)(?:才|才能|方可|再|可)|(?:乙|后序者).{0,12}(?:必须|须|要等)(?:甲|先序者)突围成功",
        RegexOptions.CultureInvariant);
    private static readonly Regex PolicyMembershipContradiction = new(
        "(?:经世济民|瓮城筑法|金城汤池|一夜良城|接袂成帷|先从隗始).{0,10}" +
        "(?:不(?:会|能)?(?:贡献|计入|计作|累计|含有|包含|提供)|没有(?:贡献|该效果)|无(?:等级)?贡献)" +
        "|(?:两|三)项政策(?:都|均|皆)?(?:仅|只)贡献同一效果",
        RegexOptions.CultureInvariant);
    private static readonly Regex ReboundTransferContradiction = new(
        "按(?:可)?转移比例|(?:再|先|会|需|必须)转移兵损|扣除转移|(?:转移|分摊)给(?:另一|别|承接)",
        RegexOptions.CultureInvariant);

    private const string MasteryRules = """
        你是曲海直播的极难题作者。用本次唯一主题表内 mastery.plans 的推演结构，自选一个计划，自由设计符合其口径的具体战况、阵营、甲乙两套方案和数字。每题要问一个清楚且有意义的实际结果，变量都应在给定范围内，选择能显出封顶、分档、逆推、非线性或方案差异的值。必要时用更刁钻的边界，但不要引入新游戏结算规则。
        严格遵守所选计划的 context，不把提示词和解析里的关系写反。归途限一席并有先序时，后序入选必须先序失败且后序成功；不是两人都成功。承接容量比较必须使旧队方案和新队方案实际兑换的士气点数不同；若两边兑现相同，整题会被拒绝。政策是否贡献查归属，达到累计上限和不属于该效果是两回事。
        逐条按 variables 的顺序填写 values，只填整数；有 allowed 的变量只能选列出的值。steps 是供你理解如何求解的运算路径，不必提交公式、步骤数字、答案或选项。软件根据 values 独立算出数值、判题与解析。你负责把战况写清、正确理解推理口径并说明怎么解。
        question 以简短自然中文描述战况并发问，建议 25–95 字，避免重复参数数字或写答案，软件会逐项显示所有数值、口径、来源和最终求解目标。hint1 和 hint2 是两条不剧透的思路，不给正确选项和计算数值。explanation 写出机制为什么要按这个顺序，哪个条件决定分支或边界；请用几句不带计算数字的理由，软件会加上逐步计算。
        只返回一道题、一个 JSON 对象、无 Markdown。每个字段只出现一次，不写草稿或自我纠错。以下只示范格式，不要复用这组变量：
        {"questions":[{"tableId":"M2","planId":"rebound","values":[7750,1250,8,55,3,25,6500],"question":"一段普攻同时触发限伤和士气兑换，守方用净损兵计算反弹，攻击者会损失多少兵？","hint1":"限伤看守军的出征兵力。","hint2":"实扣士气后才计算反弹。","explanation":"先按出征兵力封顶，再用守方实际扣除的士气换算兵损，反弹按剩余实损而非原始伤害计算。"}]}
        """;

    public static string Instructions(QuizDifficulty difficulty) =>
        difficulty == QuizDifficulty.Expert ? MasteryRules : GenerationRules;

    private static QuizQuestion? ReadMasteryQuestion(IReadOnlyList<QuizFactTable> tables, JsonElement item,
        out string rejection, out IReadOnlyList<string> repairs, QuizMasteryPlan? plan = null)
    {
        repairs = [];
        if (plan is null && item.TryGetProperty("planId", out _))
            return CompileMasteryPlan(tables, item, out rejection, out repairs);
        var corrected = new List<string>();
        rejection = "mastery-fields";
        string[] fields = ["answer", "explanation", "hint1", "hint2", "inputs", "options", "question", "steps", "tableId"];
        if (!ExactFields(item, fields)) return null;
        string? tableId = ReadText(item, "tableId", 30);
        var table = tables.FirstOrDefault(candidate => candidate.Id == tableId && candidate.Mastery is not null);
        if (table?.Mastery is not { } material)
        {
            rejection = "mastery-source";
            return null;
        }

        string? question = ReadText(item, "question", 145);
        string? hint1 = ReadText(item, "hint1", 70);
        string? hint2 = ReadText(item, "hint2", 70);
        string? commentary = ReadText(item, "explanation", 370);
        if (question is null || hint1 is null || hint2 is null || commentary is null || hint1 == hint2 ||
            plan is null && (question[^1] is not ('?' or '？') || question.Count(character => character is '?' or '？') != 1) ||
            !ReadNumber(item.GetProperty("answer"), out int modelAnswer)) return null;

        var options = item.GetProperty("options");
        if (options.ValueKind != JsonValueKind.Array || options.GetArrayLength() != 4) return null;
        var choices = new List<int>();
        foreach (var option in options.EnumerateArray())
        {
            if (!ReadNumber(option, out int value) || choices.Contains(value)) return null;
            choices.Add(value);
        }
        if (!choices.Contains(modelAnswer)) return null;
        rejection = "mastery-inputs";
        var inputArray = item.GetProperty("inputs");
        if (inputArray.ValueKind != JsonValueKind.Array || inputArray.GetArrayLength() is < 2 or > 12) return null;
        var inputs = new List<QuizMasteryInput>();
        var values = material.Facts.ToDictionary(fact => fact.Id, fact => fact.Value, StringComparer.Ordinal);
        var labels = material.Facts.ToDictionary(fact => fact.Id, fact => fact.Name, StringComparer.Ordinal);
        foreach (var input in inputArray.EnumerateArray())
        {
            if (!ExactFields(input, ["id", "label", "value"])) return null;
            string? label = ReadText(input, "label", 18);
            string id = $"p{inputs.Count + 1}";
            if (label is null || !MasteryInputLabel.IsMatch(label) || labels.ContainsValue(label) ||
                ReadText(input, "id", 4) != id || !ReadNumber(input.GetProperty("value"), out int value) ||
                value is < 0 or > 300_000) return null;
            inputs.Add(new(id, label, value));
            values.Add(id, value);
            labels.Add(id, label);
        }

        rejection = "mastery-steps";
        var supplied = item.GetProperty("steps");
        if (supplied.ValueKind != JsonValueKind.Array || supplied.GetArrayLength() is < 4 or > 14) return null;
        var steps = new List<QuizMasteryStep>();
        var depths = new Dictionary<string, int>(StringComparer.Ordinal);
        var mechanics = new List<QuizMasteryOperation>();
        var units = new MasteryUnits();
        foreach (var fact in material.Facts) units.BindFact(fact);
        var expressions = new HashSet<string>(StringComparer.Ordinal);
        var operations = material.Operations.Concat(QuizMasteryLibrary.Arithmetic)
            .ToDictionary(operation => operation.Id, StringComparer.Ordinal);
        foreach (var element in supplied.EnumerateArray())
        {
            if (!ExactFields(element, ["args", "op", "value"])) return null;
            string? operationId = ReadText(element, "op", 32);
            if (operationId is null || !operations.TryGetValue(operationId, out var operation)) return null;
            var args = ReadMasteryArguments(element.GetProperty("args"), operation.Arity);
            if (args is null || args.Any(argument => !values.ContainsKey(argument)) ||
                !expressions.Add($"{operationId} {string.Join(" ", args)}") ||
                !ReadNumber(element.GetProperty("value"), out int claimed)) return null;
            if (operation.Arity == 2 && args[0] == args[1] ||
                operationId is ("terrain_weight" or "policy_value" or "policy_at_least" or "policy_at_least_from" or "policy_share") &&
                !material.Facts.Any(fact => fact.Id == args[0]) ||
                operationId == "policy_share" && !material.Facts.Any(fact => fact.Id == args[1])) return null;
            if (EvaluateMasteryStep(operation, args, values) is not { } verified)
            {
                rejection = "mastery-step-domain";
                return null;
            }
            if (verified != claimed) corrected.Add($"mastery-step-{steps.Count + 1}");
            string stepId = $"s{steps.Count + 1}";
            if (!units.Apply(operationId, args, stepId, values))
            {
                rejection = "mastery-units";
                return null;
            }
            steps.Add(new(operationId, args, verified));
            values.Add(stepId, verified);
            depths.Add(stepId, 1 + args.Max(argument => depths.GetValueOrDefault(argument)));
            if (operation.Family.Length > 0) mechanics.Add(operation);
        }

        rejection = "mastery-depth";
        string result = $"s{steps.Count}";
        var used = new HashSet<string>(StringComparer.Ordinal) { result };
        for (int index = steps.Count - 1; index >= 0; index--)
            if (used.Contains($"s{index + 1}")) used.UnionWith(steps[index].Arguments);
        if (depths[result] < 4 || steps.Select((_, index) => $"s{index + 1}").Any(id => !used.Contains(id)) ||
            inputs.Any(input => !used.Contains(input.Id)) || mechanics.Count < 3 ||
            mechanics.Select(operation => operation.Family).Distinct(StringComparer.Ordinal).Count() < 2)
            return null;
        int answer = steps[^1].Value;
        if (answer != modelAnswer)
        {
            if (!choices.Contains(answer)) choices[choices.IndexOf(modelAnswer)] = answer;
            corrected.Add("mastery-answer");
        }

        var known = material.Facts.Where(fact => used.Contains(fact.Id)).ToArray();
        var publishedNumbers = inputs.Select(input => input.Value).Concat(known.Select(fact => fact.Value)).ToHashSet();
        rejection = "mastery-question-wording";
        if (!KnownNumbers(question.Replace(table.Version, "", StringComparison.Ordinal), publishedNumbers) ||
            ContradictsPlan(plan, question) || table.Category == "地图" && Regex.IsMatch(question, "ZOC|机动|一回合|实战移动", RegexOptions.IgnoreCase))
            return null;

        var visibleInputs = string.Join("，", inputs.Select(input => $"{input.Label}={input.Value}"));
        var visibleReference = known.Select(fact => $"{fact.Name}={fact.Value}").ToList();
        if (table.Category == "政策")
            visibleReference.AddRange(steps
                .Where(step => step.Operation is "policy_value" or "policy_at_least" or "policy_at_least_from")
                .Select(step => QuizMasteryLibrary.PolicyRecord(values[step.Arguments[0]])).Distinct(StringComparer.Ordinal));
        string visibleFacts = visibleReference.Count == 0 ? "" : $"｜资料：{string.Join("，", visibleReference)}";
        string? condition = table.Category switch
        {
            "归途" when steps.Any(step => step.Operation == "city_chance_bp") => "未触发旧部追随后才进入权重抽签，概率用基点",
            "地图" when steps.Any(step => step.Operation == "route_batches") => "路线可通行；每批等额预算可累计，不逐格截断",
            "地图" => "路线可通行，仅累计权重和比较权重预算",
            "战法" => "日从起点计，区间含起点、不含结束日",
            _ => null,
        };
        string scope = condition is null ? material.Scope : $"{material.Scope}；{condition}";
        string resultUnit = units.Describe(result);
        if (resultUnit.Length > 0) scope = $"{scope}；答案单位={resultUnit}";
        if (plan is not null) scope = $"{scope}；{plan.Context}";
        string goal = plan is null ? "" : $"｜目标：{plan.Goal}";
        string prompt = $"{question}{goal}｜口径：{scope}｜题设：{visibleInputs}{visibleFacts}";
        if (prompt.Length > 395) return null;

        string VerifiedHint(string text, int fallback)
        {
            string normalized = NormalizeClaim(text);
            if (!MasteryNumber.IsMatch(normalized) && !HintChoice.IsMatch(normalized) &&
                !ReversedCondition.IsMatch(normalized) && !UnsupportedMechanism.IsMatch(normalized) &&
                !ContradictsPlan(plan, text)) return text;
            corrected.Add($"mastery-hint{fallback + 1}");
            return $"先核对{mechanics[fallback].Title}所采用的边界与取整。";
        }

        hint1 = VerifiedHint(hint1, 0);
        hint2 = VerifiedHint(hint2, 1);
        string detail = (resultUnit.Length == 0 ? "" : $"答案单位：{resultUnit}{Environment.NewLine}") +
            string.Join(Environment.NewLine, steps.Select((step, index) =>
        {
            var arguments = step.Arguments.Select(argument => labels.TryGetValue(argument, out string? label)
                ? $"{label}={values[argument]}" : $"第{argument[1..]}步={values[argument]}");
            return $"{index + 1}. {operations[step.Operation].Title}（{string.Join("，", arguments)}）＝{step.Value}";
        }));
        bool keepCommentary = !MasteryNumber.IsMatch(commentary.Normalize(NormalizationForm.FormKC)) &&
            !ReversedCondition.IsMatch(NormalizeClaim(commentary)) && !ContradictsPlan(plan, commentary);
        if (!keepCommentary) corrected.Add("mastery-explanation");
        repairs = corrected;
        var idMaterial = JsonSerializer.Serialize(new { Inputs = inputs.Select(input => input.Value), Steps = steps });
        string cardId = $"{table.Id}-mastery-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(idMaterial)))[..20]}";
        return new(cardId, table.Version, table.Category, prompt, FormatNumber(answer), hint1, hint2,
            choices.Select(FormatNumber).ToArray(), material.Source)
        {
            Difficulty = QuizDifficulty.Expert,
            Mastery = new(table.Id, inputs.AsReadOnly(), steps.AsReadOnly()) { PlanId = plan?.Id },
            Explanation = keepCommentary ? $"{commentary}{Environment.NewLine}{detail}" : detail,
        };
    }

    private static QuizQuestion? CompileMasteryPlan(IReadOnlyList<QuizFactTable> tables, JsonElement item,
        out string rejection, out IReadOnlyList<string> repairs)
    {
        repairs = [];
        rejection = "mastery-plan-fields";
        if (!ExactFields(item, ["explanation", "hint1", "hint2", "planId", "question", "tableId", "values"])) return null;
        string? tableId = ReadText(item, "tableId", 5);
        var table = tables.FirstOrDefault(candidate => candidate.Id == tableId && candidate.Mastery is not null);
        if (table?.Mastery is not { } material) return null;
        string? id = ReadText(item, "planId", 30);
        var plan = QuizMasteryPlans.For(table.Id).FirstOrDefault(candidate => candidate.Id == id);
        if (plan is null) return null;
        var supplied = item.GetProperty("values");
        if (supplied.ValueKind != JsonValueKind.Array || supplied.GetArrayLength() != plan.Variables.Length) return null;
        var values = material.Facts.ToDictionary(fact => fact.Id, fact => fact.Value, StringComparer.Ordinal);
        var input = new List<object>();
        int index = 0;
        foreach (var value in supplied.EnumerateArray())
        {
            var variable = plan.Variables[index];
            if (!ReadNumber(value, out int number) || !variable.Accepts(number))
            {
                rejection = "mastery-plan-value";
                return null;
            }
            string inputId = $"p{++index}";
            values.Add(inputId, number);
            input.Add(new { id = inputId, label = variable.Label, value = number });
        }

        var ops = material.Operations.Concat(QuizMasteryLibrary.Arithmetic).ToDictionary(operation => operation.Id);
        var proof = new List<object>();
        foreach (var step in plan.Steps)
        {
            if (!ops.TryGetValue(step.Operation, out var operation) || step.Args.Length != operation.Arity ||
                step.Args.Any(arg => !values.ContainsKey(arg)) ||
                EvaluateMasteryStep(operation, step.Args, values) is not { } computed)
            {
                rejection = "mastery-plan-domain";
                return null;
            }
            values.Add($"s{proof.Count + 1}", computed);
            proof.Add(new { op = step.Operation, args = step.Args, value = computed });
        }

        if (plan.Id == "redirect_saving" && values["s4"] == values["s8"])
        {
            rejection = "mastery-redirect-equal-morale";
            return null;
        }

        int answer = values[$"s{proof.Count}"];
        if (plan.Id == "rebound" && plan.Variables.Select((_, i) => values[$"p{i + 1}"])
            .SequenceEqual(new[] { 7750, 1250, 8, 55, 3, 25, 6500 }))
        {
            rejection = "mastery-plan-example";
            return null;
        }
        if (answer == 0 || plan.Id == "rebound" && answer < 5 ||
            plan.Id == "two_rebounds" && values["s6"] <= 0 ||
            plan.Id == "coverage_arrival" && (values["s5"] <= 0 || values["s5"] >= Math.Min(values["s2"], values["s3"])))
        {
            rejection = "mastery-plan-degenerate";
            return null;
        }
        int spread = Math.Max(1, Math.Abs(answer) / 12);
        int[] options = [answer - spread, answer, answer + spread, answer + spread * 2];
        int rotation = Math.Abs(answer) % options.Length;
        var completed = JsonSerializer.SerializeToElement(new
        {
            tableId,
            question = ReadText(item, "question", 145),
            hint1 = ReadText(item, "hint1", 70),
            hint2 = ReadText(item, "hint2", 70),
            explanation = ReadText(item, "explanation", 370),
            inputs = input,
            steps = proof,
            answer,
            options = options.Skip(rotation).Concat(options.Take(rotation))
        });
        return ReadMasteryQuestion(tables, completed, out rejection, out repairs, plan);
    }

    private static bool ContradictsPlan(QuizMasteryPlan? plan, string text) => plan?.Id switch
    {
        "escape_city_chain" => EscapeOrderContradiction.IsMatch(NormalizeClaim(text)),
        "level_needed" or "policy_swap" => PolicyMembershipContradiction.IsMatch(NormalizeClaim(text)),
        "rebound" or "two_rebounds" => ReboundTransferContradiction.IsMatch(NormalizeClaim(text)),
        _ => false,
    };

    private static int? EvaluateMasteryStep(QuizMasteryOperation operation, string[] args, IReadOnlyDictionary<string, int> values)
    {
        try
        {
            int? result = operation.Evaluate(args.Select(argument => values[argument]).ToArray());
            return result is >= -MasteryValueLimit and <= MasteryValueLimit ? result : null;
        }
        catch (ArithmeticException)
        {
            return null;
        }
    }

    private static bool ExactFields(JsonElement element, IReadOnlyList<string> required) =>
        element.ValueKind == JsonValueKind.Object &&
        element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(required);

    private static bool ReadNumber(JsonElement element, out int value)
    {
        value = 0;
        return element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out value) &&
            value is >= -MasteryValueLimit and <= MasteryValueLimit;
    }

    private static string[]? ReadMasteryArguments(JsonElement element, int count)
    {
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() != count) return null;
        var result = new List<string>();
        foreach (var argument in element.EnumerateArray())
        {
            if (argument.ValueKind != JsonValueKind.String || argument.GetString() is not { Length: >= 2 and <= 4 } id)
                return null;
            result.Add(id);
        }
        return result.ToArray();
    }

    private static bool KnownNumbers(string text, HashSet<int> allowed) =>
        MasteryNumber.Matches(text.Normalize(NormalizationForm.FormKC)).All(match =>
            int.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && allowed.Contains(number));

    private static string FormatNumber(int number) => number.ToString(CultureInfo.InvariantCulture);
    private sealed class MasteryUnits
    {
        private readonly Dictionary<string, string> _links = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _known = new(StringComparer.Ordinal);

        public void BindFact(QuizMasteryFact fact)
        {
            string? unit = fact.Name switch
            {
                var name when name.Contains("效果编号") => "效果编号",
                var name when name.Contains("政策编号") => "政策编号",
                var name when name.Contains("效果类型") => "效果类型",
                var name when name.Contains("期间参数") || name.Contains("效果参数") => "字段值",
                var name when name.Contains("基础权重") => "单格权重",
                var name when name.Contains("权重乘") => "城池权重",
                _ => null,
            };
            if (unit is not null) Bind(fact.Id, unit);
        }

        public bool Apply(string op, string[] a, string r, IReadOnlyDictionary<string, int> values) => op switch
        {
            "add" or "sub" or "min" or "max" => Link(a[0], a[1]) && Link(a[0], r),
            "at_least" => Link(a[0], a[1]) && Bind(r, "判定值"),
            "if_else" => Bind(a[0], "判定值") && Link(a[1], a[2]) && Link(a[1], r),
            "mul" => Scale(a, r),
            "floor_div" or "ceil_div" => Divide(a, r),
            "hero_score" => a.All(id => Bind(id, "基础能力")) && Bind(r, "评分百分位"),
            "escape" => Bind(a[0], "评分百分位") && Bind(r, "百分比"),
            "quota" => Bind(a[0], "人数") && Bind(a[1], "百分比") && Bind(r, "人数"),
            "carry" => Bind(a[0], "基础能力") && Bind(a[1], "兵数") && Bind(a[2], "兵数") && Bind(r, "兵数"),
            "city_weight" => a.All(id => Bind(id, "城池权重")) && Bind(r, "城池权重"),
            "city_chance_bp" => a.All(id => Bind(id, "城池权重")) && Bind(r, "基点"),
            "later_pick_bp" => a.All(id => Bind(id, "百分比")) && Bind(r, "基点"),
            "weighted_entry_bp" => Bind(a[0], "基点") && Bind(a[1], "城池权重") && Bind(a[2], "城池权重") && Bind(r, "基点"),
            "segment" => Bind(a[0], "兵数") && Bind(a[1], "兵数") && Bind(a[2], "百分比") && Bind(r, "兵数"),
            "transfer" => Bind(a[0], "兵数") && Bind(a[1], "百分比") && Bind(a[2], "兵数") && Bind(r, "兵数"),
            "morale_points" => Bind(a[0], "兵数") && Bind(a[1], "百分比") && Bind(a[2], "士气点") && Bind(r, "士气点"),
            "loss_after_morale" => Bind(a[0], "兵数") && Bind(a[1], "士气点") && Bind(a[2], "兵数") && Bind(r, "兵数"),
            "reflect" => Bind(a[0], "兵数") && Bind(a[1], "百分比") && Bind(r, "兵数"),
            "hit_bonus" or "kill_bonus" => Bind(a[0], "次数") && Bind(a[1], "百分比") && Bind(r, "百分比"),
            "low_bonus" => Bind(a[0], "兵数") && Bind(a[1], "兵数") && Bind(a[2], "百分比") && Bind(r, "百分比"),
            "stamina_chance" => Bind(a[0], "编码参数") && Bind(r, "百分比"),
            "stamina_cost" => Bind(a[0], "编码参数") && Bind(a[1], "基础能力") && Bind(a[2], "基础能力") &&
                Bind(a[3], "体力点") && Bind(r, "体力点"),
            "duration" => Bind(a[0], "效果类型") && Bind(a[1], "字段值") && Bind(r, "天数"),
            "tail_days" or "overlap" or "union" => a.All(id => Bind(id, "天数")) && Bind(r, "天数"),
            "terrain_weight" => Bind(a[0], "单格权重") && Bind(a[1], "格数") && Bind(r, "路线权重"),
            "route_batches" => a.All(id => Bind(id, "路线权重")) && Bind(r, "批次"),
            "route_limit" => Bind(a[0], "路线权重") && Bind(a[1], "路线权重") && Bind(a[2], "单格权重") && Bind(r, "格数"),
            "policy_share" => Bind(a[0], "效果编号") && Bind(a[1], "政策编号") && Bind(a[2], "等级") && Bind(r, "等级"),
            "policy_level" => a.All(id => Bind(id, "等级")) && Bind(r, "等级"),
            "policy_value" => Bind(a[0], "效果编号") && Bind(a[1], "等级") && Bind(r, $"E{values[a[0]]}记录值"),
            "policy_at_least" => Bind(a[0], "效果编号") && Bind(a[1], $"E{values[a[0]]}记录值") && Bind(r, "等级"),
            "policy_at_least_from" => Bind(a[0], "效果编号") && Bind(a[1], "等级") &&
                Bind(a[2], $"E{values[a[0]]}记录值") && Bind(r, "等级"),
            _ => false,
        };

        public string Describe(string id) => _known.GetValueOrDefault(Root(id), "");

        private bool Scale(string[] a, string result)
        {
            string first = Describe(a[0]);
            string second = Describe(a[1]);
            if (first.Length == 0 || first is "人数" or "次数" or "批次") return Link(a[1], result);
            if (second.Length == 0 || second is "人数" or "次数" or "批次") return Link(a[0], result);
            return false;
        }

        private bool Divide(string[] a, string result)
        {
            string divisor = Describe(a[1]);
            if (divisor.Length == 0 || divisor is "人数" or "次数") return Link(a[0], result);
            return Link(a[0], a[1]) && Bind(result, "整数比值");
        }

        private string Root(string id)
        {
            while (_links.TryGetValue(id, out string? parent)) id = parent;
            return id;
        }

        private bool Link(string left, string right)
        {
            left = Root(left);
            right = Root(right);
            if (left == right) return true;
            if (_known.TryGetValue(right, out string? unit) && !Bind(left, unit)) return false;
            _links.Add(right, left);
            return true;
        }

        private bool Bind(string id, string unit)
        {
            id = Root(id);
            return _known.TryGetValue(id, out string? known) ? known == unit : _known.TryAdd(id, unit);
        }
    }

}
