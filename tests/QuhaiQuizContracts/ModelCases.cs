using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiKanhaiTools;

internal static partial class Program
{
    private static async Task CheckModel()
    {
        CheckModelCards();
        CheckModelCalculation();
        const string fixtureKey = "quiz-fixture-token";
        const string authored = """[{"question":"模拟服务生成的题干","answer":"清白","options":["缮甲","摧城","怖慑","清白"],"hint1":"宽范围线索","hint2":"更具体线索"}]""";
        var profile = new ModelProfile(Guid.Empty, "离线用例", ModelProvider.OpenAI, "https://fixture.invalid/v1", "fixture-model", true);
        var handler = new FixtureEndpoint { Response = JsonSerializer.Serialize(new { choices = new[] { new { message = new { content = authored } } } }) };
        using var client = new ModelCatalogClient(handler, TimeSpan.FromMilliseconds(250));
        string? result = await client.GenerateAsync(profile, fixtureKey, "system fixture", "只传题卡", default);
        Require(result == authored && handler.Uri?.AbsolutePath == "/v1/chat/completions"
            && handler.Bearer == fixtureKey && handler.Key is null && handler.Method == HttpMethod.Post,
            "OpenAI 兼容生成路径、POST、鉴权与响应");
        using (var body = JsonDocument.Parse(handler.Body))
        {
            var root = body.RootElement;
            Require(root.GetProperty("model").GetString() == "fixture-model"
                && root.GetProperty("messages")[0].GetProperty("content").GetString() == "system fixture"
                && root.GetProperty("messages")[1].GetProperty("content").GetString() == "只传题卡"
                && !root.TryGetProperty("max_tokens", out _) && !root.TryGetProperty("max_completion_tokens", out _),
                "OpenAI 兼容生成保留模型、提示，且没有客户端 token 上限");
        }
        handler.Response = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop",
            message = new { content = authored } } } });
        var deepSeek = await client.GenerateDetailedAsync(profile with
        {
            Provider = ModelProvider.DeepSeek, BaseUrl = "https://api.deepseek.com", ModelId = "deepseek-fixture"
        }, fixtureKey, "system fixture", "公开资料", default);
        using (var body = JsonDocument.Parse(handler.Body))
        {
            var root = body.RootElement;
            Require(deepSeek.HttpStatus == 200 && deepSeek.FinishReason == "stop"
                && deepSeek.Failure == ModelGenerationFailure.None && deepSeek.Content == authored
                && handler.Uri?.IdnHost == "api.deepseek.com"
                && root.GetProperty("model").GetString() == "deepseek-fixture"
                && root.GetProperty("thinking").GetProperty("type").GetString() == "disabled"
                && root.GetProperty("response_format").GetProperty("type").GetString() == "json_object"
                && !root.TryGetProperty("max_tokens", out _) && !root.TryGetProperty("max_completion_tokens", out _),
                "DeepSeek 官方请求保留所配置模型，指定 JSON 格式且无 token 上限");
        }
        handler.Response = JsonSerializer.Serialize(new { content = new[] { new { type = "text", text = authored } } });
        result = await client.GenerateAsync(profile with { Provider = ModelProvider.Anthropic }, fixtureKey,
            "system fixture", "只传题卡", default);
        Require(result == authored && handler.Uri?.AbsolutePath == "/v1/messages"
            && handler.Bearer is null && handler.Key == fixtureKey && handler.AnthropicVersion is not null
            && handler.ModelMetadataPath == "/v1/models/fixture-model",
            "Claude 查询同源模型能力，再调用带鉴权 Messages 接口");
        using (var body = JsonDocument.Parse(handler.Body))
            Require(body.RootElement.GetProperty("max_tokens").GetInt32() == FixtureEndpoint.VendorOutput,
                "Claude 必填字段使用服务商报告的最大输出");
        handler.VendorMetadata = "{}";
        var unavailable = await client.GenerateDetailedAsync(profile with { Provider = ModelProvider.Anthropic },
            fixtureKey, "system fixture", "公开资料", default);
        Require(unavailable.Failure == ModelGenerationFailure.ProviderLimitUnavailable
            && unavailable.Content is null && handler.Method == HttpMethod.Get,
            "Claude 未公开模型输出能力时明确报错，不自行填设额度");

        handler.Response = """{"error":"Bearer sk-HTTP-body-test secret encoded"}""";
        handler.Status = (HttpStatusCode)429;
        var limited = await client.GenerateDetailedAsync(profile, fixtureKey, "system fixture", "公开资料", default);
        Require(limited.HttpStatus == 429 && limited.Failure == ModelGenerationFailure.Http
            && limited.Content is null && limited.RedactedContent is null,
            "HTTP错误诊断记录状态，不保存服务端错误正文");
        handler.Status = HttpStatusCode.Unauthorized;
        var denied = await client.GenerateDetailedAsync(profile, fixtureKey, "system fixture", "公开资料", default);
        Require(denied.HttpStatus == 401 && denied.RedactedContent is null && !QuizModel.ShouldRetry(denied)
            && QuizModel.ShouldRetry(limited) && QuizModel.MaximumAttempts == 3,
            "永久鉴权失败不重试，临时限流可重试且总尝试次数有界");
        handler.Status = HttpStatusCode.OK;
        const string privateDiagnostic = """邮件 qa@example.invalid，网址 https://example.invalid/secret，文件 D:\private\fixture.s14，UID 123456789，token: sk-private-fixture""";
        handler.Response = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "untrusted-stop-value",
            message = new { content = privateDiagnostic } } } });
        var diagnostic = await client.GenerateDetailedAsync(profile, fixtureKey, "system fixture", "公开资料", default);
        Require(diagnostic.FinishReason == "unknown" && diagnostic.Content == privateDiagnostic && diagnostic.RedactedContent is { } preview
            && preview.Contains("已脱敏") && !preview.Contains("qa@example.invalid") && !preview.Contains("example.invalid/secret")
            && !preview.Contains("fixture.s14") && !preview.Contains("123456789") && !preview.Contains("sk-private-fixture"),
            "助手诊断预览移除邮件、链接、本地文件、账号数字和令牌，供应商自定义终止值也不进入日志");

        foreach (var bad in new[] { "", "not json", "{}", """{"choices":[]}""",
                     """{"choices":[{"message":{"content":"quiz-fixture-token"}}]}""" })
        {
            handler.Response = bad;
            Require(await client.GenerateAsync(profile, fixtureKey, "system", "card", default) is null,
                "空响应、错误外层或密钥回显不会上屏");
        }
        handler.Response = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "length",
            message = new { content = @"quiz\u002dfixture\u002dtoken" } } } });
        var echoed = await client.GenerateDetailedAsync(profile, fixtureKey, "system fixture", "公开资料", default);
        Require(echoed.Failure == ModelGenerationFailure.CredentialsInContent && echoed.HttpStatus == 200
            && echoed.FinishReason == "length" && echoed.Content is null && echoed.RedactedContent is null,
            "转义回显真实鉴权字符串也不保留，且安全保留 length 停止原因");
        const string literalEscapedKey = @"synthetic\u0042fixture";
        foreach (string assistantText in new[] { "literal " + literalEscapedKey,
                     JsonSerializer.Serialize(new { echo = literalEscapedKey }),
                     JsonSerializer.Serialize(JsonSerializer.Serialize(new { echo = literalEscapedKey })) })
        {
            handler.Response = JsonSerializer.Serialize(new { choices = new[] { new { finish_reason = "stop",
                message = new { content = assistantText } } } });
            var literalEcho = await client.GenerateDetailedAsync(profile, literalEscapedKey, "system fixture", "公开资料", default);
            Require(literalEcho.Failure == ModelGenerationFailure.CredentialsInContent
                && literalEcho.Content is null && literalEcho.RedactedContent is null,
                "鉴权值含字面反斜杠转义时，原文及多层 JSON 回显都不会进入内容或预览");
        }
        handler.Block = true;
        using (var cancel = new CancellationTokenSource())
        {
            var cancelled = client.GenerateAsync(profile, fixtureKey, "system", "card", cancel.Token);
            cancel.Cancel();
            try
            {
                await cancelled;
                throw new InvalidOperationException("显式取消不能作为成功生成返回");
            }
            catch (OperationCanceledException) { _checks++; }
        }
        var timedOut = await client.GenerateDetailedAsync(profile, fixtureKey, "system", "card", default)
            .WaitAsync(TimeSpan.FromSeconds(15));
        Require(timedOut.Failure == ModelGenerationFailure.Timeout && timedOut.Content is null
            && timedOut.Elapsed > TimeSpan.Zero, "模型超时保留分类与耗时，不伪造生成结果");
    }

    private static void CheckModelCalculation()
    {
        foreach (var version in new[] { "2.7", "2.8" })
        {
            var table = QuizFactBuilder.Standard(version).Single(item => item.Category == "阵型");
            var equals = table.Facts.Single(fact => fact.Text == "攻城等于破城");
            var free = table.Facts.Single(fact => fact.Text == "费用为0");
            string citation = table.Subjects.Single(subject => subject.Name == "铁车").Source;
            const string equation = "攻城+破城≥40";
            string Reply(string displayed = equation, string left = "攻城", int value = 40, string comparison = "gte") =>
                JsonSerializer.Serialize(new[]
                {
                    new
                    {
                        tableId = table.Id, factIds = new[] { equals.Id, free.Id },
                        question = $"一起看看，按{table.Scope}，{equals.Text}、{free.Text}并且{displayed}的阵型是？",
                        answer = "铁车", options = new[] { "冲车", "铁车", "霹雳", "盾卫" },
                        hint1 = $"先看看条件，{free.Text}。", hint2 = $"再比较两个指标，{equals.Text}。",
                        hintIds = new[] { free.Id, equals.Id },
                        explanation = $"铁车符合{free.Text}、{equals.Text}以及{displayed}。",
                        source = citation, calculation = new { left, right = "破城", op = "+", comparison, value },
                    },
                });
            var generated = QuizModel.Apply([table], QuizDifficulty.Hard, Reply()).Single();
            var proof = generated.Evidence ?? throw new InvalidOperationException("计算题未保存实际凭据");
            int calculated = proof.Conditions.ToList().IndexOf(equation);
            Require(calculated >= 0 && generated.Answer == "铁车" && generated.Prompt.Contains(equation)
                && proof.Candidates.Where(candidate => candidate.Matches[calculated]).Select(candidate => candidate.Answer)
                    .ToHashSet().SetEquals(new[] { "冲车", "铁车", "井阑", "霹雳" }),
                $"{version} 以真实阵型记录独立核对计算条件的完整匹配集合");
            Require(proof.Candidates.Where(candidate => candidate.Matches.All(match => match))
                .Select(candidate => candidate.Answer).SequenceEqual(new[] { "铁车" }),
                $"{version} 两条表事实与一条实际计算的组合唯一");
            foreach (string invalid in new[] { Reply(displayed: "攻城+破城≥41"), Reply(left: "虚构字段"),
                         Reply(displayed: "攻城+破城≥51", value: 51), Reply(comparison: "unsupported") })
                Require(QuizModel.Apply([table], QuizDifficulty.Hard, invalid).Count == 0,
                    $"{version} 字段、展示公式、计算结果或比较符错误不得播出");
        }
    }

    private static void CheckModelCards()
    {
        const string key = "trait-fixture", source = "合成标准资料 · 固定个性 #257";
        const string first = "出战兵种为盾卫", second = "提高射程", third = "查看减伤条目";
        const string clueA = "查近两版新增资料", clueB = "比较盾卫和井阑的适用兵种";
        const string question = $"合成标准个性。换个角度，谁同时满足{first}、{second}、{third}？";
        const string hint1 = $"先缩小资料范围，{clueA}。", hint2 = $"再核对依据，{clueB}。";
        const string explanation = $"清白同时满足{first}、{second}、{third}，因此为本题答案。";
        string[] options = ["缮甲", "摧城", "怖慑", "清白"];
        var table = new QuizFactTable(key, "2.8", "个性", "合成标准个性",
            [new("清白", source), new("缮甲", "合成标准资料 #239"), new("摧城", "合成标准资料 #207"),
             new("怖慑", "合成标准资料 #258"), new("近似项", "合成标准资料 #999")],
            [new("a", first, ["清白", "缮甲", "近似项"]), new("b", second, ["清白", "摧城", "近似项"]),
             new("c", third, ["清白", "怖慑"]), new("h1", clueA, ["清白", "缮甲", "摧城"]),
             new("h2", clueB, ["清白", "摧城"])]);
        var tables = new[] { table };
        string request = QuizModel.Prompt(tables, QuizDifficulty.Hard);
        using var requestBody = JsonDocument.Parse(request);
        Require(requestBody.RootElement.GetProperty("difficulty").GetString() == "困难"
            && request.Contains(key) && request.Contains("2.8")
            && !request.Contains("bili/101") && !request.Contains("quiz-fixture-token")
            && !request.Contains("scedaex") && !request.Contains(@"\features\bili"),
            "生成请求包含当前资料和指定难度，不发送账号、密钥或本地文件位置");

        string Reply(string id = key, string[]? factIds = null, string prompt = question, string answer = "清白",
            string[]? picks = null, string firstHint = hint1, string secondHint = hint2, string[]? hintIds = null,
            string note = explanation, string citation = source) => JsonSerializer.Serialize(new[]
        {
            new { tableId = id, factIds = factIds ?? ["a", "b", "c"], question = prompt, answer,
                options = picks ?? options, hint1 = firstHint, hint2 = secondHint, hintIds = hintIds ?? ["h1", "h2"],
                explanation = note, source = citation }
        });

        var prepared = QuizModel.Apply(tables, QuizDifficulty.Hard, Reply()).Single();
        Require(QuizModel.Apply(tables, QuizDifficulty.Expert, Reply()).Count == 0,
            "仅做事实交集的旧题卡不能混入新极难档");
        Require(prepared.Version == "2.8" && prepared.Difficulty == QuizDifficulty.Hard
            && prepared.Prompt == question && prepared.Answer == "清白" && prepared.Options.SequenceEqual(options)
            && prepared.Hint == hint1 && prepared.MemoryHint == hint2 && prepared.Source == source
            && prepared.Explanation == explanation,
            "模型原写题干、答案、选项顺序、逐步提示、解释与引用完整进入待播题");
        var judged = new QuizRound(prepared, Opened, true);
        judged.ShowStage(3, Opened.AddSeconds(48));
        judged.Answer(First, First.Key, "model-option-order", "D", Opened.AddSeconds(49));
        Require(judged.Winners.Single().Viewer == First, "实际判题使用模型给出的正确答案和选项顺序");
        var authoredDeck = QuizDeck.ForGeneration(["个性"]);
        Require(authoredDeck.Prepared("个性") is null && authoredDeck.Upcoming("个性").Count == 0,
            "模型会话初始待播队列没有固定题");
        authoredDeck.Prepare([prepared]);
        Require(authoredDeck.Prepared("个性") == prepared, "只有通过核验的模型题进入待播队列");
        const string reordered = $"现场问答，按合成标准个性，符合{third}又符合{first}并且{second}的是哪项？";
        var alternative = QuizModel.Apply(tables, QuizDifficulty.Hard, Reply(prompt: reordered)).Single();
        Require(alternative.Prompt == reordered && alternative.Prompt != prepared.Prompt
            && alternative.Answer == prepared.Answer, "同一组证据允许模型自行安排语序和提问，播出保留回包原文");
        var withoutCitation = JsonNode.Parse(Reply())!.AsArray();
        withoutCitation[0]!.AsObject().Remove("source");
        Require(QuizModel.Apply(tables, QuizDifficulty.Hard, withoutCitation.ToJsonString()).Single().Source == source,
            "模型省略出处时仅从已核对的正确答案来源回填");
        foreach (string badHint in new[] { $"{hint1}答案是清白", "无依据提示", hint1 + "夜间军粮会翻倍。" })
        {
            var repaired = QuizModel.Apply(tables, QuizDifficulty.Hard, Reply(firstHint: badHint)).Single();
            Require(repaired.Hint.Contains(clueA) && !repaired.Hint.Contains("清白")
                && !repaired.Hint.Contains("翻倍") && repaired.MemoryHint == hint2 && repaired.Prompt == question
                && repaired.Answer == "清白" && repaired.Explanation == explanation && repaired.Source == source,
                "已知提示 ID 只回填真实线索，保留合格题干、第二提示与解析");
        }
        foreach (string spoiler in new[] { "正确选D", "答案为Ｄ", "应该选 D" })
        {
            var protectedResult = QuizModel.ApplyDetailed(tables, QuizDifficulty.Hard,
                Reply(firstHint: $"{clueA}，{spoiler}。", secondHint: $"该项不满足{clueB}。",
                    note: $"清白均不满足{first}、{second}、{third}。"));
            var safe = protectedResult.Questions.Single();
            Require(safe.Prompt == question && safe.Answer == "清白" && safe.Hint.Contains(clueA)
                && !safe.Hint.Contains(spoiler) && safe.MemoryHint.Contains(clueB) && !safe.MemoryHint.Contains("不满足")
                && safe.Explanation is { } verified && verified.Contains("清白") && !verified.Contains("均不满足")
                && protectedResult.Repairs.Select(item => item.Reason).ToHashSet().SetEquals(new[] { "hint1", "hint2", "explanation" }),
                "正确选项字母与否定所选依据的提示解析都必须安全回填");
        }
        const string natural = $"沿着线索慢慢想一想：合成标准个性中，{first}，又{second}，还符合{third}的会是哪一项？";
        string naturalReply = Reply(prompt: natural,
            firstHint: $"先顺着这条线索找，{clueA}。", secondHint: $"现在把目光转向适用对象，{clueB}。",
            note: $"把这些线索放在一起看，{first}、{second}、{third}指向清白。");
        string objectReply = "{\"questions\":" + naturalReply + "}";
        string fence = new((char)96, 3);
        var wrapped = QuizModel.ApplyDetailed(tables, QuizDifficulty.Hard, $"给出如下：\n{fence}json\n{objectReply}\n{fence}");
        Require(wrapped.Rejections.Count == 0 && wrapped.Questions.Single().Prompt == natural,
            "接受 DeepSeek JSON 对象、短围栏和自然措辞，并保留原文");
        var verboseRejection = QuizModel.ApplyDetailed(tables, QuizDifficulty.Hard, Reply(id: "private-invalid-table"));
        Require(verboseRejection.Questions.Count == 0 && verboseRejection.Rejections.Single() == new QuizModelRejection(1, "unknown-table"),
            "校验失败提供题号与固定分类，不回显未知资料标识");
        Require(QuizModel.ApplyDetailed(tables, QuizDifficulty.Hard, "{broken").Rejections.Single().Reason == "invalid-json"
            && QuizModel.ApplyDetailed(tables, QuizDifficulty.Hard, """{"questions":[]}""").Rejections.Single().Reason == "empty-list",
            "模型诊断能区分无题和无法解析");
        const string rare = "来源第257条另有稀有索引";
        var obscure = table with { Facts = [.. table.Facts, new("rare", rare, ["清白"])] };
        Require(QuizModel.Apply([obscure], QuizDifficulty.Hard, Reply(factIds: ["rare"],
            prompt: $"合成标准个性。请问哪条记录{rare}？", note: $"清白是唯一一项，{rare}。")).Count == 1,
            "困难允许一条来源可核实的冷门事实");
        Require(QuizModel.Apply(tables, QuizDifficulty.Hard, Reply(factIds: ["a", "c"],
            prompt: $"合成标准个性。谁同时满足{first}和{third}？", note: $"清白满足{first}和{third}。")).Count == 1,
            "困难仍可用两个单看均有多解、需要交叉判断的条件");
        foreach (var invalid in new string?[]
        {
            null, "", "[]" + "外部说明", Reply(id: "forged"), Reply(factIds: ["a", "b"]),
            Reply(factIds: ["a", "b", "forged"]), Reply(factIds: ["a", "a", "c"]),
            Reply(prompt: $"合成标准个性。只写{first}、{second}？"), Reply(answer: "缮甲"),
            Reply(prompt: $"别表中哪项满足{first}、{second}、{third}？"), Reply(picks: ["缮甲", "摧城", "清白", "清白"]),
            Reply(prompt: $"合成标准个性。当前兵力恰好999999，谁同时满足{first}、{second}、{third}？"),
            Reply(prompt: $"合成标准个性。下列哪个均不满足{first}、{second}、{third}？"),
            Reply(prompt: $"合成标准个性。只要满足{first}、{second}、{third}中任一条件，选谁？"),
            Reply(prompt: $"合成标准个性。夜间军粮翻倍，谁同时满足{first}、{second}、{third}？"),
            Reply(picks: ["缮甲", "摧城", "伪造候选", "清白"]),
            Reply(firstHint: hint2, hintIds: ["h2", "h2"]), Reply(hintIds: ["forged", "h2"]),
            Reply(citation: "未供模型的来源"),
            """[{"id":"trait-fixture","style":1,"hint":1}]""",
        })
            Require(QuizModel.Apply(tables, QuizDifficulty.Hard, invalid).Count == 0,
                "缺少真实生成字段、弱化难度、证据/选项/来源虚构或提示泄题一律不得播出");
        table = table with { Facts = [.. table.Facts, new("against", "伪造矛盾条件", ["缮甲", "摧城"])] };
        foreach (string badExplanation in new[] { explanation + "伪造矛盾条件", explanation + "夜间军粮会翻倍。", $"缮甲符合{first}" })
        {
            var result = QuizModel.ApplyDetailed([table], QuizDifficulty.Hard, Reply(note: badExplanation));
            var fixedQuestion = result.Questions.Single();
            Require(fixedQuestion.Prompt == question && fixedQuestion.Answer == "清白"
                && fixedQuestion.Explanation is { } repaired && repaired.Contains("清白")
                && repaired.Contains(first) && repaired.Contains(second) && repaired.Contains(third)
                && !repaired.Contains("伪造矛盾条件") && !repaired.Contains("翻倍") && !repaired.Contains("缮甲")
                && result.Repairs.Any(item => item.Item == 1 && item.Reason == "explanation"),
                "唯一性已核对的模型题保留原文，虚假解析改为真实依据并记录修复");
        }
        var singleClue = table with { Facts = table.Facts.Select(fact =>
            fact.Id == "c" ? fact with { Matches = ["清白"] } : fact).ToArray() };
        Require(QuizModel.Apply([singleClue], QuizDifficulty.Hard, Reply()).Count == 1,
            "单条可核实的冷门条件可用于困难档");
        const string aliasText = "相同出战名单的别称";
        var redundant = table with { Facts = [.. table.Facts, new("alias", aliasText, ["清白", "缮甲", "近似项"])] };
        Require(QuizModel.Apply([redundant], QuizDifficulty.Hard, Reply(factIds: ["a", "alias", "c"],
            prompt: $"合成标准个性。谁满足{first}、{aliasText}和{third}？",
            note: $"清白满足{first}、{aliasText}与{third}。")).Count == 0,
            "同一候选范围换个说法，不能充当独立交叉线索");
    }

    private sealed class FixtureEndpoint : HttpMessageHandler
    {
        public const int VendorOutput = 8192;
        public string Response { get; set; } = """{"choices":[{"message":{"content":"[]"}}]}""";
        public string VendorMetadata { get; set; } = JsonSerializer.Serialize(new { max_tokens = VendorOutput });
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string? ModelMetadataPath { get; private set; }
        public bool Block { get; set; }
        public Uri? Uri { get; private set; }
        public HttpMethod? Method { get; private set; }
        public string? Bearer { get; private set; }
        public string? Key { get; private set; }
        public string? AnthropicVersion { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Uri = request.RequestUri;
            Method = request.Method;
            Bearer = request.Headers.Authorization?.Parameter;
            Key = request.Headers.TryGetValues("x-api-key", out var keys) ? keys.Single() : null;
            AnthropicVersion = request.Headers.TryGetValues("anthropic-version", out var versions) ? versions.Single() : null;
            if (request.Method == HttpMethod.Get)
            {
                ModelMetadataPath = request.RequestUri?.AbsolutePath;
                return new(HttpStatusCode.OK) { Content = new StringContent(VendorMetadata) };
            }
            Body = await request.Content!.ReadAsStringAsync(token);
            if (Block) await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new(Status) { Content = new StringContent(Response) };
        }
    }
}
