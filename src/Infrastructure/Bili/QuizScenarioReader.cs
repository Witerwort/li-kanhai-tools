namespace LiKanhaiTools;

internal sealed record QuizScenario(string Path, string Title, long Size, DateTime WriteTime, IReadOnlyList<QuizQuestion> Questions)
{
    public QuizFactTable? ModelFacts { get; init; }

    public bool IsCurrent()
    {
        try
        {
            var file = new FileInfo(Path);
            return file.Exists && file.Length == Size && file.LastWriteTimeUtc == WriteTime;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}

internal static class QuizScenarioReader
{
    private sealed record Officer(RosterEntry Entry, byte[] Values);
    private sealed record Clue(string Label, Func<byte[], int> Value);

    private static readonly Clue[] FullStats =
    [
        new("统率", values => values[0]), new("武力", values => values[1]), new("智力", values => values[2]),
        new("政治", values => values[3]), new("魅力", values => values[4])
    ];

    public static Task<QuizScenario> ReadAsync(string path, string version, IReadOnlyList<int> offsets, CancellationToken token) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        if (!file.Exists || file.Length is < 1 or > 64 * 1024 * 1024)
            throw new InvalidDataException("请选择有效的本地武将剧本文件。");
        long size = file.Length;
        DateTime write = file.LastWriteTimeUtc;
        var choice = RosterResources.Scenario(path);
        if (choice.Error is not null || string.IsNullOrWhiteSpace(choice.Title))
            throw new InvalidDataException("剧本标题或格式无法读取。");
        var roster = RosterLoader.Officers(path, scenario: true);
        // Count all candidate rows first, including duplicate names.
        var entries = roster.Entries().Where(entry => entry.Id is >= 1 and < 3000 && entry.Name.Trim().Length > 0)
            .Select(entry => new Officer(entry, offsets.Select(offset => roster.Data[entry.Offset + offset]).ToArray()))
            .Where(item => item.Values.Any(value => value > 0)).ToArray();
        var names = entries.GroupBy(item => item.Entry.Name, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var questions = Enum.GetValues<QuizDifficulty>().SelectMany(difficulty =>
            Cards(version, choice, entries, names, difficulty)).ToArray();
        var result = new QuizScenario(path, choice.Title, size, write, questions)
        {
            ModelFacts = CreateModelFacts(version, entries, names)
        };
        if (!result.IsCurrent()) throw new IOException("读取期间剧本已变化，请重新选择。");
        return result;
    }, token);

    private static QuizFactTable? CreateModelFacts(string version, Officer[] entries, HashSet<string> distinctNames)
    {
        var roster = entries.Where(officer => distinctNames.Contains(officer.Entry.Name))
            .OrderByDescending(officer => officer.Values.Sum(value => (int)value)).ThenBy(officer => officer.Entry.Id)
            .Take(16).ToArray();
        if (roster.Length < 4) return null;
        var subjects = roster.Select(officer =>
            new QuizFactSubject(officer.Entry.Name, "本地剧本 · 授权候选武将表")).ToArray();
        Clue[] metrics = [.. FullStats,
            new("统率加武力", values => values[0] + values[1]),
            new("智力加政治", values => values[2] + values[3]),
            new("魅力减武力", values => values[4] - values[1])];
        var facts = new List<QuizFact>();
        foreach (var metric in metrics)
        {
            var scores = roster.Select(officer => metric.Value(officer.Values)).ToArray();
            var levels = scores.Distinct().Order().ToArray();
            var thresholds = Enumerable.Range(1, 3).Select(quartile => levels[(levels.Length - 1) * quartile / 4]).Distinct();
            foreach (int bound in thresholds)
            {
                void Add(string test, Func<int, bool> admits)
                {
                    var names = roster.Where((_, index) => admits(scores[index])).Select(officer => officer.Entry.Name).ToArray();
                    if (names.Length != 0 && names.Length < roster.Length)
                        facts.Add(new($"W{facts.Count + 1}", $"{metric.Label}{test}{bound}", names));
                }
                Add("不低于", score => score >= bound);
                Add("不高于", score => score <= bound);
            }
        }
        return new QuizFactTable("LOCAL", version, "武将", "本地候选武将表", subjects, facts) { IsLocal = true };
    }

    private static IEnumerable<QuizQuestion> Cards(string version, RosterScenarioChoice choice, Officer[] entries,
        HashSet<string> distinctNames, QuizDifficulty difficulty)
    {
        Clue[] clues = difficulty switch
        {
            QuizDifficulty.Hard => [FullStats[0], FullStats[2], FullStats[3]],
            QuizDifficulty.Expert =>
            [
                new("统率加武力", values => values[0] + values[1]),
                new("智力加政治", values => values[2] + values[3]),
                new("魅力减武力", values => values[4] - values[1])
            ],
            _ => FullStats
        };
        var rows = entries.Select(officer => (Officer: officer, Facts: clues.Select(clue => clue.Value(officer.Values)).ToArray()))
            .ToArray();
        var unique = rows.GroupBy(row => string.Join("／", row.Facts))
            .Where(group => group.Count() == 1 && distinctNames.Contains(group.First().Officer.Entry.Name))
            .Select(group => group.Single())
            .OrderByDescending(item => item.Officer.Values.Sum(value => (int)value)).ThenBy(item => item.Officer.Entry.Id)
            .Take(10).ToArray();
        int index = 0;
        foreach (var item in unique)
        {
            string answer = item.Officer.Entry.Name;
            var constraints = difficulty == QuizDifficulty.Expert
                ? ExpertConstraints(rows, clues, item.Facts, distinctNames)
                : clues.Select((clue, i) => new Constraint($"{clue.Label}为{item.Facts[i]}", i,
                    value => value == item.Facts[i])).ToArray();
            if (constraints.Length == 0) continue;
            var candidates = rows.Select(row => new QuizCandidateMatch(row.Officer.Entry.Name,
                constraints.Select(constraint => constraint.Matches(row.Facts[constraint.Index])).ToArray())).ToArray();
            var options = candidates.Where(candidate => candidate.Answer != answer && distinctNames.Contains(candidate.Answer))
                .OrderByDescending(candidate => candidate.Matches.Count(match => match)).Take(3).Select(candidate => candidate.Answer).ToList();
            if (options.Count < 3) yield break;
            options.Insert(index++ % 4, answer);
            var facts = constraints.Select(constraint => constraint.Text).ToArray();
            string prompt = difficulty == QuizDifficulty.Normal
                ? $"哪位武将五维为 {string.Join("／", item.Facts)}？"
                : $"本地初始五维：{string.Join("；", facts)}。猜武将？";
            string hint = difficulty == QuizDifficulty.Normal ? $"首字「{answer[0]}」" :
                $"五维合计 {item.Officer.Values.Sum(value => (int)value)}";
            string second = difficulty == QuizDifficulty.Expert ? $"其中统率是 {item.Officer.Values[0]}" :
                $"{answer.Length} 字，末字「{answer[^1]}」";
            yield return new QuizQuestion($"local-{QuizDifficulties.Storage(difficulty)}-{choice.Id}-{item.Officer.Entry.Id}",
                version, "武将", prompt, answer, hint, second, options.AsReadOnly(),
                $"本地剧本 · {choice.Title} · 武将 #{item.Officer.Entry.Id}")
            {
                IsLocal = true,
                Difficulty = difficulty,
                Evidence = new(facts, candidates)
            };
        }
    }

    private sealed record Constraint(string Text, int Index, Func<int, bool> Matches);

    private static Constraint[] ExpertConstraints((Officer Officer, int[] Facts)[] rows, Clue[] clues, int[] target,
        HashSet<string> eligible)
    {
        var groups = clues.Select((clue, index) =>
        {
            int bound = target[index];
            return new[]
            {
                new Constraint($"{clue.Label}为{bound}", index, value => value == bound),
                new Constraint($"{clue.Label}不低于{bound}", index, value => value >= bound),
                new Constraint($"{clue.Label}不高于{bound}", index, value => value <= bound),
            }.Where(constraint =>
            {
                int count = rows.Count(row => eligible.Contains(row.Officer.Entry.Name) && constraint.Matches(row.Facts[index]));
                return count >= 2 && count < eligible.Count;
            }).ToArray();
        }).ToArray();
        if (groups.Any(group => group.Length == 0)) return [];
        foreach (var first in groups[0])
        foreach (var second in groups[1])
        foreach (var third in groups[2])
            if (rows.Count(row => first.Matches(row.Facts[0]) && second.Matches(row.Facts[1]) &&
                third.Matches(row.Facts[2])) == 1) return [first, second, third];
        return [];
    }
}
