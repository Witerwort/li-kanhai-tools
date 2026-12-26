namespace LiKanhaiTools;

internal static partial class QuizChallengeCatalog
{
    private sealed record Candidate(int Id, string Name, IReadOnlyList<string> Tags);
    private sealed record Condition<T>(string Text, Func<T, bool> Test);

    public static IReadOnlyList<QuizQuestion> Create(string version, QuizDifficulty difficulty, QuizFactBuilder? facts = null)
    {
        var cards = new List<QuizQuestion>();
        AddFormations(cards, version, difficulty, facts);
        AddPolicies(cards, version, difficulty, facts);
        AddMap(cards, version, difficulty, facts);
        if (difficulty != QuizDifficulty.Normal)
        {
            AddTraits(cards, version, difficulty, facts);
            AddTactics(cards, version, difficulty, facts);
            AddHistory(cards, version, difficulty, facts);
        }
        return cards.AsReadOnly();
    }

    private static void Add<T>(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, string kind,
        string id, string scope, string hint, string method, IReadOnlyList<T> candidates, Func<T, string> name,
        Func<T, string> cite, QuizFactBuilder? factsBuilder, params Condition<T>[] conditions)
    {
        var evidence = candidates.Select(row =>
            new QuizCandidateMatch(name(row), Array.AsReadOnly(conditions.Select(condition => condition.Test(row)).ToArray())))
            .ToArray();
        if (factsBuilder is not null)
        {
            factsBuilder.Add(kind, scope, candidates.Select(row => new QuizFactSubject(name(row), cite(row))
                { Values = row is Formation formation ? FormationValues(formation) : null }),
                conditions.Select((condition, index) => (condition.Text,
                    evidence.Where(candidate => candidate.Matches[index]).Select(candidate => candidate.Answer))));
            return;
        }
        var winners = Enumerable.Range(0, candidates.Count).Where(index => evidence[index].Matches.All(match => match)).ToArray();
        if (winners.Length != 1 || candidates.Count < 4) return;
        if (difficulty == QuizDifficulty.Expert &&
            Enumerable.Range(0, conditions.Length).Any(index => evidence.Count(item => item.Matches[index]) < 2)) return;
        int winner = winners[0];
        int answerIndex = cards.Count % 4;
        var near = evidence.Where((_, index) => index != winner)
            .Select((item, index) => (Item: item, Offset: (index + cards.Count) % candidates.Count))
            .OrderByDescending(item => item.Item.Matches.Count(match => match))
            .ThenBy(item => item.Offset).Take(3).Select(item => item.Item).ToArray();
        var options = near.Select(item => item.Answer).ToList();
        options.Insert(answerIndex, evidence[winner].Answer);
        var facts = string.Join("；", conditions.Select(condition => condition.Text));
        var contrasts = near.Select(item =>
        {
            int failed = Enumerable.Range(0, conditions.Length).First(index => !item.Matches[index]);
            return $"{item.Answer}不满足「{conditions[failed].Text}」";
        }).ToArray();
        cards.Add(new($"{QuizDifficulties.Storage(difficulty)}-{id}", version, kind, $"{scope}：{facts}。是哪项？",
            evidence[winner].Answer, hint, method, options.AsReadOnly(), cite(candidates[winner]))
        {
            Difficulty = difficulty,
            Evidence = new(Array.AsReadOnly(conditions.Select(condition => condition.Text).ToArray()), Array.AsReadOnly(evidence)),
            Frames = [$"{facts}。按{scope}，找出符合全部条件的一项。"],
            Contrasts = contrasts
        });
    }

    private static Condition<T> When<T>(string text, Func<T, bool> predicate) => new(text, predicate);
    private static Condition<Candidate> Tag(string text, string key) => When<Candidate>(text, row => row.Tags.Contains(key));

    private sealed record Formation(int Id, string Name, int Move, int Attack, int Defense, int Siege, int Break,
        int Range, int Cost, int Occupy3, int Occupy5);

    private static IReadOnlyDictionary<string, int> FormationValues(Formation item) => new Dictionary<string, int>
    {
        ["机动"] = item.Move, ["攻军"] = item.Attack, ["防御"] = item.Defense, ["攻城"] = item.Siege,
        ["破城"] = item.Break, ["费用"] = item.Cost, ["占领3兵数"] = item.Occupy3, ["占领5兵数"] = item.Occupy5,
    };

    // Both standard versions use the base values in the officer API's shared formation table.
    private static readonly Formation[] Formations =
    [
        new(10, "丹阳", 20, 35, 32, 8, 8, 0, 200, 10000, 16000),
        new(11, "射手", 18, 30, 25, 16, 5, 1, 0, 12000, 0),
        new(12, "虎铠", 26, 32, 30, 10, 5, 0, 100, 5000, 0),
        new(13, "铁车", 24, 18, 18, 25, 25, 0, 0, 5000, 10000),
        new(14, "冲车", 13, 1, 30, 1, 40, 2, 600, 10000, 0),
        new(20, "突骑", 23, 38, 24, 5, 3, 1, 200, 5000, 12000),
        new(21, "盾卫", 18, 18, 40, 10, 12, 0, 0, 6000, 15000),
        new(22, "大戟", 19, 28, 28, 5, 10, 0, 100, 10000, 0),
        new(23, "井阑", 16, 22, 20, 40, 20, 2, 400, 12000, 0),
        new(24, "霹雳", 13, 20, 22, 35, 35, 2, 1200, 10000, 18000)
    ];

    private static void AddFormations(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, QuizFactBuilder? facts)
    {
        void Card(string id, string hint, string method, params Condition<Formation>[] conditions) =>
            Add(cards, version, difficulty, "阵型", "formation-" + id, "标准阵型基础值", hint, method, Formations,
                row => row.Name, row => $"武将 API · {version} 阵型 #{row.Id}", facts, conditions);
        if (difficulty == QuizDifficulty.Normal)
        {
            Card("def", "防御列上限为 40", "只比较基础防御列", When<Formation>("基础防御最高", f => f.Defense == 40));
            Card("move", "机动列上限为 26", "只比较基础机动列", When<Formation>("基础机动最高", f => f.Move == 26));
            Card("attack", "攻军列上限为 38", "只比较基础攻军列", When<Formation>("基础攻军最高", f => f.Attack == 38));
            return;
        }
        if (difficulty == QuizDifficulty.Hard)
        {
            Card("balanced", "先筛接近两位数的机动与防御", "攻军与防御相等",
                When<Formation>("机动低于20", f => f.Move < 20), When<Formation>("攻军等于防御", f => f.Attack == f.Defense));
            Card("siege", "比较两个不同的攻城指标", "目标费用处于中段",
                When<Formation>("攻城高于破城", f => f.Siege > f.Break), When<Formation>("费用大于200", f => f.Cost > 200));
            Card("fast-free", "先看费用列", "再从免费用项比较机动",
                When<Formation>("费用为0", f => f.Cost == 0), When<Formation>("机动超过20", f => f.Move > 20));
            Card("occupation", "先找占领3兵数符合的阵型", "排除免费用项",
                When<Formation>("占领3需5000兵", f => f.Occupy3 == 5000), When<Formation>("占领5需12000兵", f => f.Occupy5 == 12000));
            return;
        }
        Card("siege-gap", "攻击守军和破坏耐久的指标分列", "远距离只看类型码",
            When<Formation>("远距离码为2", f => f.Range == 2), When<Formation>("攻城低于破城", f => f.Siege < f.Break),
            When<Formation>("占领3需10000兵", f => f.Occupy3 == 10000));
        Card("attack-move", "先从攻军超过30的阵型筛", "最后用占领5排除相似骑兵",
            When<Formation>("攻军大于30", f => f.Attack > 30), When<Formation>("机动高于20", f => f.Move > 20),
            When<Formation>("占领5参数为0", f => f.Occupy5 == 0));
        Card("walls", "攻城和破城须算各列的合计", "免费用只按基础表",
            When<Formation>("攻城等于破城", f => f.Siege == f.Break),
            When<Formation>("攻城与破城合计大于40", f => f.Siege + f.Break > 40),
            When<Formation>("费用为0", f => f.Cost == 0));
        Card("city-defense", "比较攻军、防御，不计武将加成", "费用不超过100且有占领5参数",
            When<Formation>("防御高于攻军", f => f.Defense > f.Attack), When<Formation>("费用不超过100", f => f.Cost <= 100),
            When<Formation>("占领5参数非零", f => f.Occupy5 > 0));
        Card("long-range", "远距离的条件只看类型码", "最后比较防御与破城",
            When<Formation>("攻城高于攻军", f => f.Siege > f.Attack), When<Formation>("远距离码为2", f => f.Range == 2),
            When<Formation>("防御不低于破城", f => f.Defense >= f.Break));
        Card("shared-stats", "先找攻军高于30的阵型", "不要把占领3和占领5的列混用",
            When<Formation>("攻军高于30", f => f.Attack > 30), When<Formation>("费用200", f => f.Cost == 200),
            When<Formation>("占领3超过9000兵", f => f.Occupy3 > 9000));
        Card("low-cost", "远程不能直接当作兵器", "看费用和防御差的方向",
            When<Formation>("远距离码为1", f => f.Range == 1), When<Formation>("攻城至少为破城的两倍", f => f.Siege >= f.Break * 2),
            When<Formation>("防御不低于24", f => f.Defense >= 24));
        Card("mountain-supply", "先筛基础费用与破城条件", "攻城与攻军是不同列",
            When<Formation>("费用为100", f => f.Cost == 100), When<Formation>("破城高于攻城", f => f.Break > f.Siege),
            When<Formation>("机动低于20", f => f.Move < 20));
    }
}
