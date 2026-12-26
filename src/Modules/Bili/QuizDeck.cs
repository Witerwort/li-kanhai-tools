namespace LiKanhaiTools;

internal sealed class QuizDeck(IReadOnlyList<QuizQuestion> questions)
{
    private readonly Queue<QuizQuestion> _recent = new();
    private readonly HashSet<string> _played = new(StringComparer.Ordinal);
    private readonly HashSet<string> _disabled = new(StringComparer.Ordinal);
    private readonly Dictionary<string, QuizQuestion> _prepared = new(StringComparer.Ordinal);
    private IReadOnlyList<string>? _generatedCategories;
    private static readonly (string Name, int Weight)[] Weights =
        [("个性", 25), ("战法", 25), ("阵型", 15), ("政策", 15), ("地图", 10), ("武将", 15), ("版本", 10), ("归途", 15)];

    public IReadOnlyList<string> RecentMasteryPlans => _recent.Concat(_prepared.Values)
        .Select(question => question.Mastery?.PlanId).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();

    public static IReadOnlyList<string> TopicCategories { get; } = Array.AsReadOnly(Weights.Select(item => item.Name).ToArray());

    public static QuizDeck ForGeneration(IReadOnlyList<string> categories) => new(Array.Empty<QuizQuestion>())
        { _generatedCategories = categories };

    public IReadOnlyList<string> Categories => _generatedCategories ?? Weights.Select(item => item.Name)
        .Where(name => questions.Any(question => question.Category == name && !_disabled.Contains(question.Id))).ToArray();

    public IReadOnlyList<QuizQuestion> Upcoming(string? category = null, int count = 3)
    {
        var candidates = questions.Where(question => !_disabled.Contains(question.Id) &&
            (category is null || question.Category == category)).ToArray();
        if (candidates.Length == 0) return [];
        var seen = _recent.Select(question => question.Answer).ToHashSet(StringComparer.Ordinal);
        var available = candidates.Where(question => !_played.Contains(question.Id)).ToArray();
        if (available.Length == 0) available = candidates;
        var fresh = available.Where(question => !seen.Contains(question.Answer)).ToArray();
        if (fresh.Length > 0) available = fresh;
        if (_recent.TryPeek(out _) && available.Length > 1)
        {
            var previous = _recent.Last().Answer;
            available = available.Where(item => item.Answer != previous).ToArray() is { Length: > 0 } alternative
                ? alternative : available;
        }
        var grouped = available.GroupBy(question => question.Category).ToDictionary(group => group.Key, group => group.ToList());
        var selected = new List<QuizQuestion>();
        while (selected.Count < count && grouped.Count > 0)
        {
            string categoryChoice = Weights.Where(item => grouped.ContainsKey(item.Name))
                .MinBy(item => -Math.Log(1 - Random.Shared.NextDouble()) / item.Weight).Name;
            var pool = grouped[categoryChoice];
            int index = Random.Shared.Next(pool.Count);
            selected.Add(pool[index]);
            pool.RemoveAt(index);
            if (pool.Count == 0) grouped.Remove(categoryChoice);
        }
        return selected.AsReadOnly();
    }

    public QuizQuestion Play(QuizQuestion question)
    {
        if (_generatedCategories is null && _played.Count >= questions.Count) _played.Clear();
        _played.Add(question.Id);
        _recent.Enqueue(question);
        if (_recent.Count > 20) _recent.Dequeue();
        var ready = _prepared.GetValueOrDefault(question.Id, question);
        _prepared.Remove(question.Id);
        return ready;
    }

    public void Prepare(IEnumerable<QuizQuestion> prepared)
    {
        foreach (var question in prepared)
        {
            if (_played.Contains(question.Id) || _disabled.Contains(question.Id) || _prepared.Count >= 9) continue;
            if (question.Mastery is { PlanId: { } planId } proof &&
                (!QuizMasteryPlans.PreferUnused(proof.TableId, RecentMasteryPlans).Any(plan => plan.Id == planId) ||
                 _prepared.Values.Any(queued => queued.Mastery?.PlanId == planId)))
                continue;
            _prepared.TryAdd(question.Id, question);
        }
    }

    public QuizQuestion? Prepared(string? category) => _prepared.Values.FirstOrDefault(question =>
        (category is null || question.Category == category) && !_played.Contains(question.Id));

    public int PreparedCount => _prepared.Count;
    public bool Available(string category) => Categories.Contains(category);

    public void Disable(string id)
    {
        _disabled.Add(id);
        _prepared.Remove(id);
    }
}
