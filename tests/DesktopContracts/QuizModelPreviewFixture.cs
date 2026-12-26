using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using LiKanhaiTools;

public sealed class QuizModelPreviewFixture : IDisposable
{
    private readonly Endpoint _endpoint = new();
    private readonly ModelCatalogClient _client;
    private readonly string _root;
    public object Service { get; }

    public QuizModelPreviewFixture(string folder)
    {
        var root = new DirectoryInfo(folder);
        var fixtures = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures"));
        if (!root.FullName.StartsWith(fixtures + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Quiz model fixture requires a fixed isolated fixture directory.");
        for (DirectoryInfo? node = root; node is not null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Missing or linked quiz model fixture.");
        _root = root.FullName;
        _client = new ModelCatalogClient(_endpoint);
        var service = new ModelConnectionService(new ModelProfileStore(root.FullName), new ModelKeyProtector(), _client);
        var saved = service.SaveAsync(new ModelProfileDraft
        {
            Name = "离线生成配置", Provider = ModelProvider.OpenAI, ModelId = "quiz-intercepted-model",
            NewKey = "quiz-synthetic-config-key",
        }, 0).GetAwaiter().GetResult();
        service.SetDefaultAsync(saved.Profiles.Single().Id, saved.Revision).GetAwaiter().GetResult();
        Service = service;
    }

    public int Requested => Volatile.Read(ref _endpoint.Requested);
    public bool TryTake(out Generation? pending) => _endpoint.Requests.TryDequeue(out pending);
    public object PrivateScenario()
    {
        string path = Path.Combine(_root, "scedaex-private-fixture.s14");
        using (var sample = File.Open(path, FileMode.CreateNew)) sample.WriteByte(1);
        var file = new FileInfo(path);
        const string title = "私有合成剧本";
        return new QuizScenario(path, title, file.Length, file.LastWriteTimeUtc, [])
        {
            ModelFacts = new QuizFactTable("local-private-fixture", "2.8", "武将", title,
                [new("不应发送甲", "私有资料"), new("不应发送乙", "私有资料"),
                 new("不应发送丙", "私有资料"), new("不应发送丁", "私有资料")],
                [new("X1", "私有条件甲", ["不应发送甲", "不应发送乙"]),
                 new("X2", "私有条件乙", ["不应发送甲", "不应发送丙"]),
                 new("X3", "私有条件丙", ["不应发送甲", "不应发送丁"])]) { IsLocal = true }
        };
    }
    public void CompletePending()
    {
        foreach (var generation in _endpoint.InFlight) generation.Reply("[]");
    }
    public void Dispose() => _client.Dispose();

    public sealed class Generation(string path, string request)
    {
        private readonly TaskCompletionSource<(HttpStatusCode Status, string Text)> _reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal Task<(HttpStatusCode Status, string Text)> Response => _reply.Task;
        public string Path { get; } = path;
        public string Request { get; } = request;
        public string Prompt
        {
            get
            {
                using var body = JsonDocument.Parse(Request);
                return body.RootElement.GetProperty("messages").EnumerateArray().Last()
                    .GetProperty("content").GetString()!;
            }
        }
        public bool Cancelled { get; internal set; }
        public void Reply(string modelJson) => _reply.TrySetResult((HttpStatusCode.OK, modelJson));
        public void ReplyHttp(HttpStatusCode status, string body) => _reply.TrySetResult((status, body));

        public string Compose(string marker, int limit = 3)
        {
            using var prompt = JsonDocument.Parse(Prompt);
            int depth = prompt.RootElement.GetProperty("difficulty").GetString() switch
            {
                "普通" => 1, "困难" => 2, "极难" => 3,
                _ => throw new InvalidOperationException("Unexpected model quiz difficulty"),
            };
            if (depth == 3 && prompt.RootElement.GetProperty("tables").EnumerateArray().Any(table => table.TryGetProperty("mastery", out _)))
                return ComposeMastery(prompt.RootElement, marker, limit);
            var cards = new List<object>();
            foreach (var table in prompt.RootElement.GetProperty("tables").EnumerateArray())
            {
                var subjects = table.GetProperty("subjects").EnumerateArray().ToDictionary(
                    item => item.GetProperty("name").GetString()!, item => item.GetProperty("source").GetString()!);
                var all = table.GetProperty("facts").EnumerateArray().Select(fact => new Fact(
                    fact.GetProperty("id").GetString()!, fact.GetProperty("text").GetString()!,
                    fact.GetProperty("matches").EnumerateArray().Select(value => value.GetString()!).ToHashSet())).ToArray();
                var evidence = all.Where(item => depth != 3 || item.Matches.Count > 1).ToArray();
                string tableId = table.GetProperty("id").GetString()!;
                string scope = table.GetProperty("scope").GetString()!;
                var source = new QuizFactTable(tableId, table.GetProperty("version").GetString()!,
                    table.GetProperty("category").GetString()!, scope,
                    subjects.Select(item => new QuizFactSubject(item.Key, item.Value)).ToArray(),
                    all.Select(item => new QuizFact(item.Id, item.Text, item.Matches.ToArray())).ToArray());
                var included = new HashSet<string>();
                var combinations = Combinations(evidence, depth);
                if (depth > 1) combinations = combinations.Concat(Combinations(evidence, depth - 1));
                foreach (var selected in combinations)
                {
                    var winners = subjects.Keys.Where(name => selected.All(fact => fact.Matches.Contains(name))).ToArray();
                    if (winners.Length != 1) continue;
                    string winner = winners[0];
                    if (included.Contains(winner)) continue;
                    if (selected.Any(fact => fact.Text.Contains(winner, StringComparison.Ordinal))) continue;
                    var clues = all.Where(fact => fact.Matches.Contains(winner)
                        && !fact.Text.Contains(winner, StringComparison.Ordinal) && !selected.Contains(fact)).Take(2).ToArray();
                    if (clues.Length != 2) continue;
                    var options = subjects.Keys.Where(name => name != winner).Take(3).ToList();
                    if (options.Count != 3) continue;
                    options.Insert(1, winner);
                    string conditions = string.Join("；", selected.Select(fact => fact.Text));
                    var authored = new
                    {
                        tableId,
                        factIds = selected.Select(fact => fact.Id),
                        question = $"{marker}，按{scope}，下列哪项同时符合{conditions}？",
                        answer = winner,
                        options,
                        hint1 = $"先核对公开数据，{clues[0].Text}。",
                        hint2 = $"再看这个细节，{clues[1].Text}。",
                        hintIds = clues.Select(fact => fact.Id),
                        explanation = $"{winner}符合{conditions}，由资料交集确定。",
                        source = subjects[winner],
                    };
                    if (QuizModel.Apply([source], (QuizDifficulty)(depth - 1), JsonSerializer.Serialize(new[] { authored })).Count != 1)
                        continue;
                    included.Add(winner);
                    cards.Add(authored);
                    if (cards.Count >= limit) return JsonSerializer.Serialize(cards);
                }
            }
            return JsonSerializer.Serialize(cards);
        }

        private static string ComposeMastery(JsonElement payload, string marker, int limit)
        {
            var table = payload.GetProperty("tables").EnumerateArray().Single(item => item.GetProperty("id").GetString() == "M2");
            var rebound = table.GetProperty("mastery").GetProperty("plans").EnumerateArray()
                .Single(item => item.GetProperty("id").GetString() == "rebound");
            if (rebound.GetProperty("variables").GetArrayLength() != 7)
                throw new InvalidOperationException("Expert model prompt does not contain the expected case variables.");

            var cases = new[]
            {
                ("rebound", new[] { 8150, 1400, 8, 55, 3, 25, 6500 },
                    "一次普攻先限制单段损兵，再兑换士气，最后能给攻击者反弹多少兵损？"),
                ("redirect_saving", new[] { 1200, 65, 150, 700, 55, 8, 4000 },
                    "把承接容量较小的队伍换下后，守军同一战法段会少损失多少兵？"),
                ("two_rebounds", new[] { 8150, 7000, 1400, 1600, 8, 55, 3, 4, 25 },
                    "两次独立普攻按限伤、实扣士气和实际兵损分别结算，累计反弹多少兵？"),
            };
            return JsonSerializer.Serialize(new
            {
                questions = cases.Take(limit).Select(card => new
                {
                    tableId = "M2",
                    planId = card.Item1,
                    values = card.Item2,
                    question = $"{marker}，{card.Item3}",
                    hint1 = "先核对首段实际参与结算的兵损。",
                    hint2 = "按实际扣除士气抵兵后再算净损兵。",
                    explanation = "先应用对应的兵损限制，再按实际可扣士气抵扣，最后比较各次实际结果。",
                }).ToArray(),
            });
        }
        private sealed record Fact(string Id, string Text, HashSet<string> Matches);

        private static IEnumerable<Fact[]> Combinations(Fact[] items, int depth)
        {
            for (int first = 0; first < items.Length; first++)
            {
                if (depth == 1) yield return [items[first]];
                else for (int second = first + 1; second < items.Length; second++)
                {
                    if (depth == 2) yield return [items[first], items[second]];
                    else for (int third = second + 1; third < items.Length; third++)
                        yield return [items[first], items[second], items[third]];
                }
            }
        }
    }

    private sealed class Endpoint : HttpMessageHandler
    {
        public ConcurrentQueue<Generation> Requests { get; } = new();
        public ConcurrentBag<Generation> InFlight { get; } = new();
        public int Requested;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content!.ReadAsStringAsync(token).ConfigureAwait(false);
            var generation = new Generation(request.RequestUri!.AbsolutePath, body);
            using var registration = token.Register(() => generation.Cancelled = true);
            InFlight.Add(generation);
            Requests.Enqueue(generation);
            Interlocked.Increment(ref Requested);
            // Deliberately let the second context observe a late response after the
            // first request has been cancelled, like an uncooperative remote server.
            var reply = await generation.Response.WaitAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
            if (reply.Status != HttpStatusCode.OK) return new(reply.Status) { Content = new StringContent(reply.Text) };
            return new(reply.Status)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    choices = new[] { new { finish_reason = "stop", message = new { content = reply.Text } } },
                })),
            };
        }
    }
}
