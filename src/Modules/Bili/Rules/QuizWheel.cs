namespace LiKanhaiTools;

internal enum QuizPrize { Title, Topic, Streak, Cheer, Troops, Food, Refund }

internal enum QuizRequestKind { Topic, Title, Wheel }

internal sealed record QuizRequest(QuizRequestKind Kind, string Target)
{
    public static QuizRequest? Parse(string text)
    {
        text = text.Trim();
        if (text.Length > 80) return null;
        return text switch
        {
            "兑换军师" or "兑换 军师" => new(QuizRequestKind.Title, ""),
            "转盘" => new(QuizRequestKind.Wheel, ""),
            _ when text.StartsWith("转盘 ", StringComparison.Ordinal) => new(QuizRequestKind.Wheel, text[3..].Trim()),
            _ when text.StartsWith("点题 ", StringComparison.Ordinal) => new(QuizRequestKind.Topic, text[3..].Trim()),
            _ => null,
        };
    }
}

internal sealed record QuizTopic(string Category, string Name, long HoldId);

internal sealed class QuizWheel
{
    private readonly Dictionary<string, DateTimeOffset> _titles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _cooldowns = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _streaks = new(StringComparer.Ordinal);
    private DateTimeOffset _roomCooldown;
    private int _cheerRound;

    public QuizTopic? Topic { get; private set; }
    public bool HasTitles => _titles.Count > 0;
    public bool HasCheer(int nextRound) => _cheerRound >= nextRound;
    public bool HasTitle(string owner, DateTimeOffset now) => _titles.GetValueOrDefault(owner) > now;
    public bool OnCooldown(string owner, DateTimeOffset now) => _roomCooldown > now || _cooldowns.GetValueOrDefault(owner) > now;
    public bool HasStreak(string owner, int round) => _streaks.TryGetValue(owner, out int expiry) && expiry >= round;
    public void SetTitle(string owner, DateTimeOffset now) => _titles[owner] = now.AddMinutes(15);
    public void Spin(string owner, DateTimeOffset now)
    {
        _roomCooldown = now.AddSeconds(30);
        _cooldowns[owner] = now.AddMinutes(5);
        foreach (var key in _cooldowns.Where(item => item.Value <= now).Select(item => item.Key).ToArray())
            _cooldowns.Remove(key);
        foreach (var key in _titles.Where(item => item.Value <= now).Select(item => item.Key).ToArray())
            _titles.Remove(key);
    }

    public IReadOnlyList<QuizPrize> Choices(string owner, DateTimeOffset now, int nextRound, bool game, bool hasCategories,
        bool quizActive = true)
    {
        bool topicAvailable = Topic is null && hasCategories;
        return
        [
            HasTitle(owner, now) ? QuizPrize.Refund : QuizPrize.Title,
            game ? !quizActive || HasStreak(owner, nextRound) ? QuizPrize.Refund : QuizPrize.Streak :
                topicAvailable ? QuizPrize.Topic : QuizPrize.Refund,
            game ? QuizPrize.Troops : HasStreak(owner, nextRound) ? QuizPrize.Refund : QuizPrize.Streak,
            game ? QuizPrize.Food : HasCheer(nextRound) ? QuizPrize.Refund : QuizPrize.Cheer
        ];
    }

    public static string Label(QuizPrize prize) => prize switch
    {
        QuizPrize.Title => "军师亮相",
        QuizPrize.Topic => "点将出题",
        QuizPrize.Streak => "乘胜追击",
        QuizPrize.Cheer => "全场助威",
        QuizPrize.Troops => "兵力补给",
        QuizPrize.Food => "粮草补给",
        _ => "返还 5 分"
    };

    public void SetTopic(QuizTopic? topic) => Topic = topic;

    public void ResetRounds()
    {
        _streaks.Clear();
        _cheerRound = 0;
    }

    public void ResetRoom()
    {
        ResetRounds();
        _titles.Clear();
        _cooldowns.Clear();
        _roomCooldown = default;
    }

    public void ApplyPrize(QuizPrize prize, string owner, string name, IReadOnlyList<string> categories, int nextRound,
        DateTimeOffset now)
    {
        switch (prize)
        {
            case QuizPrize.Title: SetTitle(owner, now); break;
            case QuizPrize.Topic: Topic = new(categories[Random.Shared.Next(categories.Count)], name, 0); break;
            case QuizPrize.Streak: _streaks[owner] = nextRound + 2; break;
            case QuizPrize.Cheer: _cheerRound = nextRound; break;
        }
    }

    public int Bonus(string owner, int round) =>
        (HasStreak(owner, round) ? 3 : 0) + (_cheerRound == round ? 1 : 0);

    public void ConsumeStreak(string owner, int round)
    {
        if (HasStreak(owner, round)) _streaks.Remove(owner);
    }
}
