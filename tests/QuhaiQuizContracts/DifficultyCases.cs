using System.Text.Json;
using LiKanhaiTools;
using LiKanhaiTools.Native.Compatibility;

internal static partial class Program
{
    private static void CheckDifficultyCatalog()
    {
        foreach (var version in new[] { "2.7", "2.8" })
        {
            var normal = QuizCatalog.Standard(version, QuizDifficulty.Normal);
            var hard = QuizCatalog.Standard(version, QuizDifficulty.Hard);
            var expert = QuizCatalog.Standard(version, QuizDifficulty.Expert);
            Require(normal.Select(x => x.Id).SequenceEqual(QuizCatalog.Standard(version).Select(x => x.Id)),
                $"{version} 旧调用兼容普通档");
            foreach (var (tier, cards) in new[] { (QuizDifficulty.Normal, normal), (QuizDifficulty.Hard, hard), (QuizDifficulty.Expert, expert) })
            {
                Require(cards.Count >= 4 && cards.Select(card => card.Category).Distinct().Count() >= 4,
                    $"{version} {tier} 保留多领域题");
                Require(cards.Select(card => card.Id).Distinct().Count() == cards.Count
                    && cards.All(card => card.Version == version && card.Difficulty == tier
                        && card.Options.Count == 4 && card.Options.Distinct().Count() == 4
                        && card.Options.Contains(card.Answer) && !string.IsNullOrWhiteSpace(card.Source)),
                    $"{version} {tier} 题卡身份、版本、来源和四选一契约");
            }
            Require(!normal.Select(card => card.Prompt).Intersect(expert.Select(card => card.Prompt)).Any()
                && !hard.Select(card => card.Prompt).Intersect(expert.Select(card => card.Prompt)).Any(),
                $"{version} 极难档使用独立组合题干");
            Require(expert.Select(card => card.Category).ToHashSet().IsSupersetOf(new[] { "阵型", "政策", "地图" }),
                $"{version} 极难覆盖扩展领域");
            var deck = new QuizDeck(expert);
            foreach (string domain in deck.Categories)
                Require(deck.Upcoming(domain, 1).Single().Difficulty == QuizDifficulty.Expert, $"{version} {domain} 点题沿用极难档");
            foreach (var card in expert)
            {
                var evidence = card.Evidence ?? throw new InvalidOperationException($"{version} {card.Id} 缺少多条件证据");
                var conditions = evidence.Conditions;
                var candidates = evidence.Candidates;
                Require(conditions.Count >= 2 && conditions.Distinct().Count() == conditions.Count
                    && conditions.All(condition => !string.IsNullOrWhiteSpace(condition) && card.Prompt.Contains(condition)),
                    $"{version} {card.Id} 至少两个不同条件实际出现在题干");
                Require(candidates.Count >= 4 && candidates.Select(candidate => candidate.Answer).Distinct().Count() == candidates.Count
                    && candidates.All(candidate => candidate.Matches.Count == conditions.Count)
                    && card.Options.All(option => candidates.Any(candidate => candidate.Answer == option)),
                    $"{version} {card.Id} 候选匹配覆盖所有可选答案");
                Require(candidates.Where(candidate => candidate.Matches.All(match => match))
                    .Select(candidate => candidate.Answer).SequenceEqual(new[] { card.Answer }),
                    $"{version} {card.Id} 全部条件的交集恰好为标准答案");
                foreach (int clue in Enumerable.Range(0, conditions.Count))
                    Require(candidates.Count(candidate => candidate.Matches[clue]) > 1,
                        $"{version} {card.Id} 单独线索「{conditions[clue]}」不可直接确定唯一解");
                if (card.Category == "地图")
                    Require(conditions.Count == 3 && candidates.Count == 51
                        && Enumerable.Range(0, conditions.Count).All(skip => candidates.Count(candidate =>
                            candidate.Matches.Where((_, index) => index != skip).All(match => match)) > 1),
                        $"{version} {card.Id} 逐一删掉邻接条件后在全城市表中会出现多解");
            }
            var siege = expert.Single(card => card.Id == "expert-formation-siege-gap");
            var siegeProof = siege.Evidence ?? throw new InvalidOperationException("阵型难题缺少可核对条件");
            // officer-api.md, formation records #14 and #23. Both are long-range
            // engines, but only #14 has lower siege than break and Occupy3=10000.
            Require(siege.Answer == "冲车" && siege.Source.Contains("阵型 #14")
                && siegeProof.Candidates.Single(candidate => candidate.Answer == "井阑").Matches
                    .SequenceEqual(new[] { true, false, false }), $"{version} 阵型 #14 与 #23 的独立表值核对");
            CheckPolicyFacts(version);
        }
        Require(QuizCatalog.Standard("2.6", QuizDifficulty.Expert).Count == 0, "不支持的版本不会回退到另一版本的极难库");
    }

    private static void CheckPolicyFacts(string version)
    {
        var policies = QuizFactBuilder.Standard(version).Single(table => table.Category == "政策" && table.Mastery is null);
        var oneEffect = policies.Facts.Single(fact => fact.Text == "恰含1项效果");
        foreach (var (phrase, oldPhrase, answer, compositeA, compositeB) in new[]
        {
            ("提高都市耐久上限", "仅提高都市耐久上限", "瓮城筑法", "金城汤池", "经世济民"),
            ("提高运送队机动和运量", "仅提升运送队机动和运量", "均输筑仓", "军屯农政", "文事武备"),
            ("增加命令书", "仅增加命令书", "王政律令", "发政施仁", "先从隗始"),
        })
        {
            Require(!policies.Facts.Any(fact => fact.Text == oldPhrase),
                $"{version} 多效果候选的事实不能宣称独有该效果");
            var hasEffect = policies.Facts.Single(fact => fact.Text == phrase);
            Require(hasEffect.Matches.ToHashSet().SetEquals(new[] { answer, compositeA, compositeB }),
                $"{version} 武将 API 政策效果覆盖单效果和组合政策");
            Require(hasEffect.Matches.Intersect(oneEffect.Matches).SequenceEqual(new[] { answer }),
                $"{version} 独立叠加单效果条件后才只有 {answer}");
        }
    }

    private static void CheckDifficultySettings(string root)
    {
        string path = Path.Combine(root, "features", "bili", "settings.json");
        string feature = Path.GetDirectoryName(path)!;
        Require(LegacySettingsReader.ReadBili(root).QuizDifficulty == "normal" && !File.Exists(path),
            "没有旧偏好时回退普通且不隐式写入");
        Directory.CreateDirectory(feature);
        try
        {
            File.WriteAllText(path, """{"quiz_game_enabled":false,"features":{"troops":false,"food":false},"other":{"retained":7}}""");
            foreach (var tier in new[] { "hard", "expert", "normal" })
            {
                LegacySettingsWriter.SaveBiliQuizDifficulty(root, tier);
                var saved = LegacySettingsReader.ReadBili(root);
                Require(saved.QuizDifficulty == tier && !saved.Features["troops"] && !saved.Features["food"],
                    $"{tier} 难度跨读取持久化且原通用指令设置保持");
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                Require(!document.RootElement.GetProperty("quiz_game_enabled").GetBoolean()
                    && document.RootElement.GetProperty("other").GetProperty("retained").GetInt32() == 7,
                    $"{tier} 保存仅修改难度键，旧关闭及未知数据保留");
            }
            const string future = """{"quiz_difficulty":"future", "other": 9}""";
            File.WriteAllText(path, future);
            Require(LegacySettingsReader.ReadBili(root).QuizDifficulty == "normal" && File.ReadAllText(path) == future,
                "未知难度安全回退且读取不重写旧文件");
            const string broken = """{"quiz_difficulty":""";
            File.WriteAllText(path, broken);
            try
            {
                LegacySettingsWriter.SaveBiliQuizDifficulty(root, "expert");
                throw new InvalidOperationException("保存操作覆盖了损坏设置");
            }
            catch (JsonException)
            {
                Require(File.ReadAllText(path) == broken, "损坏设置拒绝覆盖");
            }
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".kanhai-native-backup");
            Directory.Delete(feature);
            Directory.Delete(Path.GetDirectoryName(feature)!);
        }
    }
}
