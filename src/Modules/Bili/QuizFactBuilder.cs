namespace LiKanhaiTools;

internal sealed class QuizFactBuilder(string version)
{
    private sealed class Table(string scope)
    {
        public string Scope { get; } = scope;
        public readonly Dictionary<string, QuizFactSubject> Subjects = new(StringComparer.Ordinal);
        public readonly Dictionary<string, QuizFact> Facts = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, Table> _tables = new(StringComparer.Ordinal);

    public static IReadOnlyList<QuizFactTable> Standard(string version)
    {
        if (version is not ("2.7" or "2.8")) return [];
        var builder = new QuizFactBuilder(version);
        foreach (var difficulty in Enum.GetValues<QuizDifficulty>())
            _ = QuizChallengeCatalog.Create(version, difficulty, builder);
        return builder.Tables().Concat(QuizMasteryLibrary.Tables(version)).ToArray();
    }

    public void Add(string category, string scope, IEnumerable<QuizFactSubject> subjects,
        IEnumerable<(string Text, IEnumerable<string> Matches)> facts)
    {
        if (!_tables.TryGetValue(category, out var table)) _tables.Add(category, table = new(scope));
        foreach (var subject in subjects) table.Subjects.TryAdd(subject.Name, subject);
        foreach (var (text, matches) in facts)
        {
            var distinct = matches.Distinct(StringComparer.Ordinal).ToArray();
            if (distinct.Length == 0 || table.Facts.ContainsKey(text)) continue;
            table.Facts.Add(text, new($"F{table.Facts.Count + 1}", text, distinct));
        }
    }

    public IReadOnlyList<QuizFactTable> Tables() => _tables.Select((entry, index) =>
        new QuizFactTable($"S{index + 1}", version, entry.Key, entry.Value.Scope,
            entry.Value.Subjects.Values.ToArray(), entry.Value.Facts.Values.ToArray())).ToArray();
}
