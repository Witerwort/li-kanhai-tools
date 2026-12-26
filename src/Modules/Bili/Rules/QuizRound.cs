using System.Text;

namespace LiKanhaiTools;

internal enum QuizDifficulty { Normal, Hard, Expert }

internal static class QuizDifficulties
{
    public static IReadOnlyList<string> Labels { get; } = Array.AsReadOnly(new[] { "普通", "困难", "极难" });

    public static QuizDifficulty FromStorage(string value) => value switch
    {
        "hard" => QuizDifficulty.Hard,
        "expert" => QuizDifficulty.Expert,
        _ => QuizDifficulty.Normal
    };

    public static string Storage(QuizDifficulty value) => value switch
    {
        QuizDifficulty.Hard => "hard",
        QuizDifficulty.Expert => "expert",
        _ => "normal"
    };

    public static string Label(QuizDifficulty value) => Labels[(int)value];

    public static QuizDifficulty FromLabel(string? value) => value switch
    {
        "困难" => QuizDifficulty.Hard,
        "极难" => QuizDifficulty.Expert,
        _ => QuizDifficulty.Normal
    };
}

internal sealed record QuizMasteryFact(string Id, string Name, int Value);
internal sealed record QuizMasteryOperation(string Id, string Title, string Parameters, int Arity, Func<int[], int?> Evaluate)
{
    public string Family { get; init; } = "";
}
internal sealed record QuizMasteryMaterial(string Scope, string Source, IReadOnlyList<QuizMasteryFact> Facts,
    IReadOnlyList<QuizMasteryOperation> Operations);
internal sealed record QuizMasteryInput(string Id, string Label, int Value);
internal sealed record QuizMasteryStep(string Operation, IReadOnlyList<string> Arguments, int Value);
internal sealed record QuizMasteryProof(string TableId, IReadOnlyList<QuizMasteryInput> Inputs, IReadOnlyList<QuizMasteryStep> Steps)
{
    public string? PlanId { get; init; }
}

internal sealed record QuizCandidateMatch(string Answer, IReadOnlyList<bool> Matches);
internal sealed record QuizEvidence(IReadOnlyList<string> Conditions, IReadOnlyList<QuizCandidateMatch> Candidates);
internal sealed record QuizFactSubject(string Name, string Source)
{
    public IReadOnlyDictionary<string, int>? Values { get; init; }
}
internal sealed record QuizFact(string Id, string Text, IReadOnlyList<string> Matches);
internal sealed record QuizFactTable(string Id, string Version, string Category, string Scope,
    IReadOnlyList<QuizFactSubject> Subjects, IReadOnlyList<QuizFact> Facts)
{
    public bool IsLocal { get; init; }
    public QuizMasteryMaterial? Mastery { get; init; }
}

internal sealed record QuizQuestion(string Id, string Version, string Category, string Prompt, string Answer,
    string Hint, string MemoryHint, IReadOnlyList<string> Options, string Source, IReadOnlyList<string>? Aliases = null)
{
    public bool IsLocal { get; init; }
    public IReadOnlyList<string> Frames { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Contrasts { get; init; } = Array.Empty<string>();
    public string? Contrast { get; init; }
    public string? Sponsor { get; init; }
    public QuizDifficulty Difficulty { get; init; }
    public QuizEvidence? Evidence { get; init; }
    public QuizMasteryProof? Mastery { get; init; }
    public string? Explanation { get; init; }
}

internal sealed record QuizWinner(Viewer Viewer, string Owner, int Points);

internal sealed class QuizRound(QuizQuestion question, DateTimeOffset opened, bool scoring)
{
    private readonly HashSet<(string Owner, int Stage)> _attempts = [];
    private readonly HashSet<(string Platform, string Id)> _messages = [];
    private readonly List<QuizWinner> _winners = [];
    private DateTimeOffset? _first;
    private int _visibleStage;
    private int _earlyStage;
    private int? _winningStage;
    private readonly DateTimeOffset?[] _shownAt = new DateTimeOffset?[4];
    private bool _requireVisibleChoices;
    private static readonly TimeSpan MinimumChoiceTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ChoiceDeliveryGrace = TimeSpan.FromSeconds(25);

    public QuizQuestion Question => question;
    public DateTimeOffset Opened => opened;
    public bool Scoring { get; private set; } = scoring;
    public IReadOnlyList<QuizWinner> Winners => _winners.AsReadOnly();
    public bool HasAnonymousGuess { get; private set; }
    public int AttemptCount => _attempts.Count;
    public bool IsChoiceFromStart { get; private set; }
    public int VisibleStage => _visibleStage;
    public int FirstAnswerPoints => PointsAt(_visibleStage);
    public bool PromptRead => question.Mastery is null || !_requireVisibleChoices || _shownAt[0] is not null;

    public void NextHint(DateTimeOffset now) => _earlyStage = Math.Min(3, Stage(now) + 1);
    public void StartWithChoices()
    {
        IsChoiceFromStart = true;
        _earlyStage = 3;
    }

    // The desktop enables this when the question is shown in paged subtitles.
    public void RequireVisibleChoices() => _requireVisibleChoices = true;

    private DateTimeOffset ReadingStart => question.Mastery is not null ? _shownAt[0] ?? opened : opened;
    private DateTimeOffset NominalDeadline => ReadingStart.AddSeconds(question.Mastery is null ? 60 : 180);

    private DateTimeOffset Deadline()
    {
        var nominal = NominalDeadline;
        if (!_requireVisibleChoices) return nominal;
        if (_shownAt[3] is not { } visibleAt) return nominal + ChoiceDeliveryGrace;
        var afterChoices = visibleAt + MinimumChoiceTime;
        return afterChoices > nominal ? afterChoices : nominal;
    }

    public int SecondsLeft(DateTimeOffset now) => Math.Max(0, (int)Math.Ceiling(
        ((_first is { } first ? first.AddSeconds(5) : CountdownDeadline(now)) - now).TotalSeconds));

    private DateTimeOffset CountdownDeadline(DateTimeOffset now)
    {
        // Before the last choices page is visible, show the usual countdown.
        // A positive grace countdown is shown only after reaching that boundary.
        var nominal = NominalDeadline;
        return _shownAt[3] is null && now < nominal ? nominal : Deadline();
    }

    public int Stage(DateTimeOffset now)
    {
        if (_winningStage is { } won) return won;
        if (now >= Deadline()) return 4;
        if (!PromptRead) return 0;
        double elapsed = (now - ReadingStart).TotalSeconds;
        int automatic = question.Mastery is null
            ? elapsed switch { < 20 => 0, < 35 => 1, < 48 => 2, _ => 3 }
            : elapsed switch { < 65 => 0, < 105 => 1, < 145 => 2, _ => 3 };
        return Math.Max(_earlyStage, automatic);
    }

    public string CaptionText(int stage)
    {
        string prompt = Question.Prompt;
        if (stage == 3)
        {
            string options = string.Join("  ", Question.Options.Select((answer, index) => $"{(char)('A' + index)} {answer}"));
            if (!IsChoiceFromStart) return $"{options}｜{prompt}";
            string sponsor = Question.Sponsor is null ? "" : $"{Question.Sponsor} 点题｜";
            return $"{sponsor}{prompt}｜{options}";
        }
        string clue = stage switch
        {
            1 => Question.Hint,
            2 => Question.MemoryHint,
            _ => Question.Sponsor is null ? "发「答 答案」" : $"{Question.Sponsor} 点题 · 发「答 答案」",
        };
        return $"{clue}｜{prompt}";
    }

    public void ShowStage(int stage, DateTimeOffset when)
    {
        if (stage == 0 && question.Mastery is not null && _shownAt[0] is null)
        {
            _shownAt[0] = when;
            return;
        }
        if (stage <= _visibleStage || stage > Stage(when) || stage >= 4) return;
        _visibleStage = stage;
        _shownAt[stage] = when;
    }

    public bool Ready(DateTimeOffset now) => _first is { } first
        ? now >= first.AddSeconds(5) : Stage(now) == 4;

    public void DisableScoring() => Scoring = false;

    public bool IsGuess(string text, DateTimeOffset received)
    {
        if (received < opened || Ready(received) || text.Length is 0 or > 80 ||
            !PromptRead || question.Mastery is not null && _shownAt[0] is { } shown && received < shown)
            return false;
        string value = Normalize(text);
        return value.StartsWith('答') || value == Normalize(question.Answer) ||
            question.Aliases?.Any(alias => value == Normalize(alias)) == true ||
            question.Options.Any(option => value == Normalize(option)) ||
            _visibleStage == 3 && value.Length == 1 && value[0] is >= 'A' and <= 'D';
    }

    // Use receive time, not the time SQLite finished resolving the owner.
    // A following answer may cross 60 seconds when the first correct answer was near the deadline.
    public bool Answer(Viewer viewer, string owner, string messageId, string text, DateTimeOffset received)
    {
        if (received < opened || Ready(received) || text.Length is 0 or > 80 ||
            !PromptRead || question.Mastery is not null && _shownAt[0] is { } shown && received < shown)
            return false;
        var value = Normalize(text);
        bool explicitGuess = value.StartsWith('答');
        if (explicitGuess) value = value[1..].TrimStart(' ', ':');
        if (value.Length == 0) return explicitGuess;
        int stage = Array.FindLastIndex(_shownAt, when => when.HasValue && when <= received);
        stage = Math.Max(0, stage);
        bool byOption = value.Length == 1 && value[0] is >= 'A' and <= 'D';
        if (byOption && stage != 3) return explicitGuess;
        bool right = !byOption && (value == Normalize(question.Answer) ||
            question.Aliases?.Any(alias => value == Normalize(alias)) == true);
        if (stage == 3 && byOption && value[0] - 'A' < question.Options.Count)
            right = question.Options[value[0] - 'A'] == question.Answer;
        bool knownOption = question.Options.Any(option => value == Normalize(option));
        if (!explicitGuess && !right && !knownOption && !(stage == 3 && byOption)) return false;
        if (!viewer.Identified)
        {
            HasAnonymousGuess = true;
            return true;
        }
        if (messageId.Length > 0 && !_messages.Add((viewer.Platform, messageId))) return true;
        if (_winners.Count >= 3 || _winners.Any(winner => winner.Owner == owner) ||
            !_attempts.Add((owner, stage)) || !right) return true;
        var points = _first is null ? PointsAt(stage) : 1;
        _winningStage ??= IsChoiceFromStart ? 3 : stage;
        _first ??= received;
        _winners.Add(new(viewer, owner, points));
        return true;
    }

    private int PointsAt(int stage) => IsChoiceFromStart ? 2 : 5 - stage;

    private static string Normalize(string text)
    {
        try
        {
            return text.Normalize(NormalizationForm.FormKC).Trim().TrimEnd('.', '。', '!', '?', '！', '？', '，', ',')
                .TrimEnd().ToUpperInvariant();
        }
        catch (ArgumentException) { return ""; }
    }
}
