namespace LiKanhaiTools;

/// <summary>
/// Pure domain commentary director managing spotlight focus, hype thermometer, story arc transitions,
/// backfire flag tracking, cooldown gating and idle warmup triggers.
/// Zero WPF, network or disk dependencies.
/// </summary>
internal sealed class CommentaryDirector
{
    public const int DefaultMinCooldownSeconds = 8;
    public const int DefaultIdleWarmupSeconds = 25;
    private const int MaxAbsorbedEvents = 8;

    private readonly CommentaryMemory _memory;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _spotlightWindow;
    private readonly List<CommentaryEvent> _absorbed = [];
    private readonly List<CommentaryFlag> _flags = [];

    private string _focusRegion = "";
    private DateTimeOffset _spotlightUntil = DateTimeOffset.MinValue;
    private DateTimeOffset _lastBroadcastAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastActivityAt;
    private DateTimeOffset _lastHypeUpdatedAt;
    private CommentaryArcStage _arcStage = CommentaryArcStage.Buildup;
    private int _hypeScore = 15;
    private bool _pendingAfterglow;

    public CommentaryDirector(
        CommentaryMemory? memory = null,
        Func<DateTimeOffset>? clock = null,
        TimeSpan? spotlightWindow = null)
    {
        _memory = memory ?? new CommentaryMemory();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        TimeSpan window = spotlightWindow ?? TimeSpan.FromSeconds(90);
        if (window < TimeSpan.FromSeconds(60))
        {
            window = TimeSpan.FromSeconds(60);
        }
        else if (window > TimeSpan.FromSeconds(120))
        {
            window = TimeSpan.FromSeconds(120);
        }

        _spotlightWindow = window;
        DateTimeOffset now = _clock();
        _lastActivityAt = now;
        _lastHypeUpdatedAt = now;
    }

    public CommentaryMemory Memory => _memory;
    public string FocusRegion => _focusRegion;
    public int HypeScore => _hypeScore;
    public CommentaryHypeBand HypeBand => MapHypeBand(_hypeScore);
    public CommentaryArcStage ArcStage => _arcStage;
    public bool PendingAfterglow => _pendingAfterglow;
    public IReadOnlyList<CommentaryFlag> ActiveFlags => Array.AsReadOnly(_flags.ToArray());

    public void RecordFlag(string target, CommentaryFlagOutcome prediction, string statement)
    {
        string normalizedTarget = (target ?? "").Trim();
        string normalizedStatement = (statement ?? "").Trim();
        if (normalizedTarget.Length == 0 || normalizedStatement.Length == 0)
        {
            return;
        }

        _flags.RemoveAll(flag => string.Equals(flag.Target, normalizedTarget, StringComparison.OrdinalIgnoreCase));
        _flags.Add(new CommentaryFlag(normalizedTarget, prediction, _clock(), normalizedStatement));
    }

    public DirectorCue Evaluate(CommentaryEvent gameEvent, int minCooldownSeconds = DefaultMinCooldownSeconds)
    {
        DateTimeOffset now = gameEvent.Timestamp != default ? gameEvent.Timestamp : _clock();
        DecayHype(now);
        _memory.RecordEvent(gameEvent);

        var viewerMatch = _memory.FindViewerMatch(gameEvent);
        CommentaryPriority priority = ClassifyPriority(gameEvent, viewerMatch.HasValue);
        string region = string.IsNullOrWhiteSpace(gameEvent.Region) ? _focusRegion : gameEvent.Region.Trim();

        bool spotlightActive = !string.IsNullOrEmpty(_focusRegion) && now < _spotlightUntil;
        bool sameFocus = string.IsNullOrEmpty(region) ||
                         string.Equals(region, _focusRegion, StringComparison.OrdinalIgnoreCase);
        bool isUrgentCut = false;

        if (!spotlightActive)
        {
            if (!string.IsNullOrEmpty(region))
            {
                _focusRegion = region;
                _spotlightUntil = now + _spotlightWindow;
            }
        }
        else if (!sameFocus)
        {
            if (priority == CommentaryPriority.P0Critical)
            {
                _focusRegion = region;
                _spotlightUntil = now + _spotlightWindow;
                isUrgentCut = true;
            }
            else if (HasActiveFlag(gameEvent))
            {
                _focusRegion = region;
                _spotlightUntil = now + _spotlightWindow;
            }
            else
            {
                Absorb(gameEvent);
                return DirectorCue.Suppressed(
                    _focusRegion,
                    _arcStage,
                    _hypeScore,
                    MapHypeBand(_hypeScore),
                    MapSpeed(MapHypeBand(_hypeScore)),
                    priority,
                    "次要战区事件已静默吸收");
            }
        }

        int cooldown = Math.Max(0, minCooldownSeconds);
        bool inCooldown = _lastBroadcastAt != DateTimeOffset.MinValue &&
                          (now - _lastBroadcastAt) < TimeSpan.FromSeconds(cooldown);
        if (inCooldown && priority != CommentaryPriority.P0Critical)
        {
            Absorb(gameEvent);
            return DirectorCue.Suppressed(
                _focusRegion,
                _arcStage,
                _hypeScore,
                MapHypeBand(_hypeScore),
                MapSpeed(MapHypeBand(_hypeScore)),
                priority,
                "处于播报冷却期内");
        }

        string? backfire = CheckBackfire(gameEvent);
        IReadOnlyList<string> loreHints = HistoricalLoreCatalog.FindHints(gameEvent);
        string? viewerCallout = viewerMatch is { } match
            ? $"水友「{match.Viewer}」的本命武将「{match.Officer}」正在焦点现场"
            : null;

        bool isAfterglow = false;
        if (_pendingAfterglow && priority != CommentaryPriority.P0Critical &&
            gameEvent.Kind is not (CommentaryEventKind.CityCaptured or CommentaryEventKind.FactionEliminated or CommentaryEventKind.OfficerSlain))
        {
            isAfterglow = true;
            _pendingAfterglow = false;
            _arcStage = CommentaryArcStage.Aftermath;
            _hypeScore = Math.Min(_hypeScore, 26);
        }
        else
        {
            _hypeScore = ComputeNextHype(_hypeScore, gameEvent, priority, viewerMatch.HasValue, backfire is not null);
            _arcStage = ResolveArcStage(gameEvent, isUrgentCut);
            if (_hypeScore >= 71 || _arcStage == CommentaryArcStage.Climax)
            {
                _pendingAfterglow = true;
            }
        }

        _lastBroadcastAt = now;
        _lastActivityAt = now;
        _lastHypeUpdatedAt = now;

        var absorbedSnapshot = Array.AsReadOnly(_absorbed.ToArray());
        _absorbed.Clear();

        CommentaryHypeBand band = MapHypeBand(_hypeScore);
        double speed = MapSpeed(band);

        return new DirectorCue(
            ShouldBroadcast: true,
            Priority: priority,
            FocusRegion: _focusRegion,
            ArcStage: _arcStage,
            HypeScore: _hypeScore,
            HypeBand: band,
            RecommendedSpeed: speed,
            IsUrgentCut: isUrgentCut,
            IsAfterglow: isAfterglow,
            BackfireSignal: backfire,
            LoreHints: loreHints,
            ViewerCallout: viewerCallout,
            PrimaryEvent: gameEvent,
            AbsorbedEvents: absorbedSnapshot);
    }

    public DirectorCue? TryBuildIdleCue(int idleWarmupSeconds = DefaultIdleWarmupSeconds, string gameDate = "")
    {
        DateTimeOffset now = _clock();
        int threshold = Math.Max(5, idleWarmupSeconds);
        DateTimeOffset baseline = _lastBroadcastAt > _lastActivityAt ? _lastBroadcastAt : _lastActivityAt;
        if ((now - baseline) < TimeSpan.FromSeconds(threshold))
        {
            return null;
        }

        DecayHype(now);
        bool isAfterglow = _pendingAfterglow;
        if (_pendingAfterglow)
        {
            _pendingAfterglow = false;
            _arcStage = CommentaryArcStage.Aftermath;
            _hypeScore = Math.Min(_hypeScore, 24);
        }
        else
        {
            _arcStage = CommentaryArcStage.Buildup;
            _hypeScore = Math.Clamp(_hypeScore - 5, 10, 28);
        }

        _lastBroadcastAt = now;
        _lastActivityAt = now;
        _lastHypeUpdatedAt = now;

        var absorbedSnapshot = Array.AsReadOnly(_absorbed.ToArray());
        _absorbed.Clear();

        var idleEvent = new CommentaryEvent(
            Timestamp: now,
            Kind: CommentaryEventKind.IdleRecap,
            Region: string.IsNullOrEmpty(_focusRegion) ? "天下大势" : _focusRegion,
            GameDate: gameDate,
            Detail: absorbedSnapshot.Count > 0 ? "串联近期各地零星摩擦，做一轮局势盘点" : "各路诸侯厉兵秣马，暂时风平浪静");

        CommentaryHypeBand band = MapHypeBand(_hypeScore);
        return new DirectorCue(
            ShouldBroadcast: true,
            Priority: CommentaryPriority.P3Background,
            FocusRegion: idleEvent.Region,
            ArcStage: _arcStage,
            HypeScore: _hypeScore,
            HypeBand: band,
            RecommendedSpeed: MapSpeed(band),
            IsUrgentCut: false,
            IsAfterglow: isAfterglow,
            BackfireSignal: null,
            LoreHints: Array.Empty<string>(),
            ViewerCallout: null,
            PrimaryEvent: idleEvent,
            AbsorbedEvents: absorbedSnapshot);
    }

    public void Reset(bool keepViewerBindings = true)
    {
        _focusRegion = "";
        _spotlightUntil = DateTimeOffset.MinValue;
        _lastBroadcastAt = DateTimeOffset.MinValue;
        DateTimeOffset now = _clock();
        _lastActivityAt = now;
        _lastHypeUpdatedAt = now;
        _arcStage = CommentaryArcStage.Buildup;
        _hypeScore = 15;
        _pendingAfterglow = false;
        _absorbed.Clear();
        _flags.Clear();
        _memory.Reset(keepViewerBindings);
    }

    public static CommentaryHypeBand MapHypeBand(int hypeScore) => hypeScore switch
    {
        <= 30 => CommentaryHypeBand.Calm,
        <= 70 => CommentaryHypeBand.Heated,
        _ => CommentaryHypeBand.Nuclear
    };

    public static double MapSpeed(CommentaryHypeBand band) => band switch
    {
        CommentaryHypeBand.Calm => 0.95,
        CommentaryHypeBand.Heated => 1.05,
        CommentaryHypeBand.Nuclear => 1.18,
        _ => 1.0
    };

    private static CommentaryPriority ClassifyPriority(CommentaryEvent gameEvent, bool hasViewerOfficer)
    {
        if (gameEvent.Kind == CommentaryEventKind.FactionEliminated ||
            (gameEvent.Kind == CommentaryEventKind.CityCaptured && gameEvent.IsCapital) ||
            gameEvent.Kind == CommentaryEventKind.OfficerSlain)
        {
            return CommentaryPriority.P0Critical;
        }

        if (gameEvent.Kind is CommentaryEventKind.CityCaptured or CommentaryEventKind.Duel
            or CommentaryEventKind.SupplyCut or CommentaryEventKind.OfficerCaptured or CommentaryEventKind.SiegeStart)
        {
            return CommentaryPriority.P1Major;
        }

        if (hasViewerOfficer && gameEvent.Kind != CommentaryEventKind.March)
        {
            return CommentaryPriority.P1Major;
        }

        return gameEvent.Kind is CommentaryEventKind.March or CommentaryEventKind.IdleRecap
            ? CommentaryPriority.P3Background
            : CommentaryPriority.P2Normal;
    }

    private void DecayHype(DateTimeOffset now)
    {
        if (now <= _lastHypeUpdatedAt)
        {
            return;
        }

        double elapsedSeconds = (now - _lastHypeUpdatedAt).TotalSeconds;
        int decay = (int)(elapsedSeconds / 10.0 * 6.0);
        if (decay > 0)
        {
            _hypeScore = Math.Max(10, _hypeScore - decay);
            _lastHypeUpdatedAt = now;
        }
    }

    private static int ComputeNextHype(int current, CommentaryEvent gameEvent, CommentaryPriority priority,
        bool hasViewerOfficer, bool hasBackfire)
    {
        int delta = gameEvent.Kind switch
        {
            CommentaryEventKind.FactionEliminated => 60,
            CommentaryEventKind.CityCaptured when gameEvent.IsCapital => 58,
            CommentaryEventKind.OfficerSlain => 54,
            CommentaryEventKind.CityCaptured => 36,
            CommentaryEventKind.Duel => 28,
            CommentaryEventKind.SupplyCut => 26,
            CommentaryEventKind.SiegeStart => 20,
            CommentaryEventKind.SiegeStalemate => 18,
            CommentaryEventKind.Skirmish => 18,
            CommentaryEventKind.OfficerCaptured => 20,
            CommentaryEventKind.OfficerDefected => 16,
            CommentaryEventKind.OfficerRecruited => 14,
            CommentaryEventKind.March => 6,
            _ => 0
        };

        if (CommentaryTextTranslator.IsUnderdogVictory(gameEvent))
        {
            delta += 15;
        }

        if (hasViewerOfficer)
        {
            delta += 12;
        }

        if (hasBackfire)
        {
            delta += 18;
        }

        int next = Math.Clamp(current + delta, 0, 100);
        if (priority == CommentaryPriority.P0Critical && next < 75)
        {
            next = 75;
        }

        return next;
    }

    private CommentaryArcStage ResolveArcStage(CommentaryEvent gameEvent, bool isUrgentCut)
    {
        if (gameEvent.Kind is CommentaryEventKind.CityCaptured or CommentaryEventKind.FactionEliminated
            or CommentaryEventKind.OfficerSlain)
        {
            return CommentaryArcStage.Climax;
        }

        if (gameEvent.Kind is CommentaryEventKind.Skirmish or CommentaryEventKind.SiegeStalemate
            or CommentaryEventKind.SupplyCut or CommentaryEventKind.Duel or CommentaryEventKind.OfficerCaptured
            or CommentaryEventKind.OfficerDefected or CommentaryEventKind.OfficerRecruited)
        {
            return CommentaryArcStage.Tension;
        }

        if (gameEvent.Kind == CommentaryEventKind.SiegeStart)
        {
            return _arcStage == CommentaryArcStage.Buildup && !isUrgentCut
                ? CommentaryArcStage.Tension
                : CommentaryArcStage.Buildup;
        }

        return CommentaryArcStage.Buildup;
    }

    private string? CheckBackfire(CommentaryEvent gameEvent)
    {
        for (int index = _flags.Count - 1; index >= 0; index--)
        {
            var flag = _flags[index];
            bool targetMatched = MatchesTarget(flag.Target, gameEvent);
            if (!targetMatched)
            {
                continue;
            }

            bool reversed = flag.Prediction switch
            {
                CommentaryFlagOutcome.HoldCity =>
                    gameEvent.Kind is CommentaryEventKind.CityCaptured or CommentaryEventKind.FactionEliminated,
                CommentaryFlagOutcome.CaptureCity =>
                    gameEvent.Kind is CommentaryEventKind.SiegeStalemate or CommentaryEventKind.SupplyCut,
                CommentaryFlagOutcome.WinBattle =>
                    gameEvent.Kind is CommentaryEventKind.OfficerSlain or CommentaryEventKind.OfficerCaptured
                        or CommentaryEventKind.SupplyCut or CommentaryEventKind.SiegeStalemate,
                CommentaryFlagOutcome.Survive =>
                    gameEvent.Kind is CommentaryEventKind.FactionEliminated or CommentaryEventKind.OfficerSlain,
                _ => false
            };

            if (reversed)
            {
                _flags.RemoveAt(index);
                return $"【打脸反转】刚才立过Flag说「{flag.Statement}」，结果局势当场反转，请大方自嘲打脸（如“当我没说/我这嘴真不能乱讲”）。";
            }

            bool fulfilled = flag.Prediction switch
            {
                CommentaryFlagOutcome.HoldCity =>
                    gameEvent.Kind is CommentaryEventKind.SiegeStalemate or CommentaryEventKind.SupplyCut,
                CommentaryFlagOutcome.CaptureCity =>
                    gameEvent.Kind is CommentaryEventKind.CityCaptured or CommentaryEventKind.FactionEliminated,
                CommentaryFlagOutcome.WinBattle =>
                    gameEvent.Kind is CommentaryEventKind.CityCaptured or CommentaryEventKind.FactionEliminated,
                CommentaryFlagOutcome.Survive =>
                    gameEvent.Kind is CommentaryEventKind.SiegeStalemate or CommentaryEventKind.CityCaptured,
                _ => false
            };

            if (fulfilled)
            {
                _flags.RemoveAt(index);
                return null;
            }
        }

        return null;
    }

    private bool HasActiveFlag(CommentaryEvent gameEvent) =>
        _flags.Any(flag => MatchesTarget(flag.Target, gameEvent));

    private static bool MatchesTarget(string target, CommentaryEvent gameEvent) =>
        string.Equals(target, gameEvent.Region.Trim(), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(target, gameEvent.AttackerFaction.Trim(), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(target, gameEvent.DefenderFaction.Trim(), StringComparison.OrdinalIgnoreCase) ||
        gameEvent.Officers.Any(officer => string.Equals(target, officer.Trim(), StringComparison.OrdinalIgnoreCase));

    private void Absorb(CommentaryEvent gameEvent)
    {
        if (_absorbed.Count >= MaxAbsorbedEvents)
        {
            _absorbed.RemoveAt(0);
        }

        _absorbed.Add(gameEvent);
    }
}
