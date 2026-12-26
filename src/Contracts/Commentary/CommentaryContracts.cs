namespace LiKanhaiTools;

internal enum CommentaryStylePreset
{
    LiziCasual,
    LiziNarrative,
    Storyteller,
    Esports,
    Roaster,
    Historian
}

internal enum CommentaryEventKind
{
    March,
    Skirmish,
    SiegeStart,
    SiegeStalemate,
    CityCaptured,
    FactionEliminated,
    OfficerSlain,
    OfficerCaptured,
    OfficerDefected,
    OfficerRecruited,
    SupplyCut,
    Duel,
    IdleRecap
}

internal enum CommentaryPriority
{
    P0Critical,
    P1Major,
    P2Normal,
    P3Background
}

internal enum CommentaryArcStage
{
    Buildup,
    Tension,
    Climax,
    Aftermath
}

internal enum CommentaryHypeBand
{
    Calm,
    Heated,
    Nuclear
}

internal enum CommentaryFlagOutcome
{
    HoldCity,
    CaptureCity,
    WinBattle,
    Survive
}

internal sealed record CommentaryStyleInfo(
    CommentaryStylePreset Id,
    string Name,
    string Description,
    string SystemInstruction);

/// <summary>
/// Immutable game event snapshot fed into the commentary director.
/// </summary>
internal sealed record CommentaryEvent(
    DateTimeOffset Timestamp,
    CommentaryEventKind Kind,
    string Region,
    string GameDate = "",
    string AttackerFaction = "",
    string DefenderFaction = "",
    IReadOnlyList<string>? KeyOfficers = null,
    int AttackerTroops = 0,
    int DefenderTroops = 0,
    int AttackerLosses = 0,
    int DefenderLosses = 0,
    bool HasSiegeWeapon = true,
    bool SupplyCut = false,
    bool IsCapital = false,
    string? ViewerNickname = null,
    string? ViewerOfficer = null,
    string Detail = "")
{
    public IReadOnlyList<string> Officers => KeyOfficers ?? Array.Empty<string>();
}

/// <summary>
/// Recorded commentator prediction ("Flag") used to detect ironic reversals.
/// </summary>
internal sealed record CommentaryFlag(
    string Target,
    CommentaryFlagOutcome Prediction,
    DateTimeOffset CreatedAt,
    string Statement);

/// <summary>
/// Director decision output describing whether to broadcast, pacing, hype, narrative arc and special cues.
/// HypeScore is clamped to [0, 100]; RecommendedSpeed is within [0.5, 2.0].
/// </summary>
internal sealed record DirectorCue(
    bool ShouldBroadcast,
    CommentaryPriority Priority,
    string FocusRegion,
    CommentaryArcStage ArcStage,
    int HypeScore,
    CommentaryHypeBand HypeBand,
    double RecommendedSpeed,
    bool IsUrgentCut,
    bool IsAfterglow,
    string? BackfireSignal,
    IReadOnlyList<string> LoreHints,
    string? ViewerCallout,
    CommentaryEvent? PrimaryEvent,
    IReadOnlyList<CommentaryEvent> AbsorbedEvents,
    string SuppressReason = "")
{
    public static DirectorCue Suppressed(
        string focusRegion,
        CommentaryArcStage arcStage,
        int hypeScore,
        CommentaryHypeBand hypeBand,
        double recommendedSpeed,
        CommentaryPriority priority,
        string reason) =>
        new(
            ShouldBroadcast: false,
            Priority: priority,
            FocusRegion: focusRegion,
            ArcStage: arcStage,
            HypeScore: hypeScore,
            HypeBand: hypeBand,
            RecommendedSpeed: recommendedSpeed,
            IsUrgentCut: false,
            IsAfterglow: false,
            BackfireSignal: null,
            LoreHints: Array.Empty<string>(),
            ViewerCallout: null,
            PrimaryEvent: null,
            AbsorbedEvents: Array.Empty<CommentaryEvent>(),
            SuppressReason: reason);
}

/// <summary>
/// Commentary session preferences. Volume is in [0, 100]; MinCooldownSeconds >= 0; IdleWarmupSeconds >= 5.
/// </summary>
internal sealed record CommentaryConfig(
    CommentaryStylePreset Style = CommentaryStylePreset.LiziCasual,
    string CustomStylePrompt = "",
    int MinCooldownSeconds = 8,
    int IdleWarmupSeconds = 25,
    Guid? TextModelProfileId = null,
    Guid? VoiceModelProfileId = null,
    bool SubtitleOnly = false,
    int Volume = 85,
    bool SyncOverlaySubtitle = true);

internal sealed record CommentaryPrompt(
    string SystemPrompt,
    string UserPrompt,
    DirectorCue Cue);

internal sealed record CommentaryUtterance(
    Guid Id,
    DateTimeOffset CreatedAt,
    string Text,
    int HypeScore,
    CommentaryHypeBand HypeBand,
    double RecommendedSpeed,
    string FocusRegion,
    CommentaryPriority Priority,
    bool IsIdleRecap,
    bool IsBackfire);

/// <summary>
/// Queued commentary utterance with optional in-memory audio payload.
/// </summary>
internal sealed record CommentaryPlaybackItem(
    CommentaryUtterance Utterance,
    byte[]? AudioBytes,
    VoiceAudioFormat AudioFormat,
    DateTimeOffset EnqueuedAt);

/// <summary>
/// Pure in-memory audio player for commentary playback. Never writes temporary files to disk.
/// VolumePercent is in [0, 100].
/// </summary>
internal interface ICommentaryAudioPlayer : IDisposable
{
    bool IsSupported { get; }
    string LastDiagnostic => "";
    Task PlayAsync(byte[] audioBytes, VoiceAudioFormat format, int volumePercent, CancellationToken token);
    void Stop();
}

/// <summary>
/// Subtitle output sink synchronized with commentary audio playback start.
/// </summary>
internal interface ICommentarySubtitleSink
{
    void ShowLine(string text, CommentaryHypeBand band);
    void Clear();
}

/// <summary>
/// Persistence store for F14 commentary preferences. Preserves unknown JSON fields and rejects corrupted files.
/// </summary>
internal interface ICommentarySettingsStore
{
    CommentaryConfig Load();
    void Save(CommentaryConfig config);
}

/// <summary>
/// Availability status of the live F03 war-record monitoring feed required to start AI commentary.
/// </summary>
internal sealed record CommentaryFeedState(bool IsAvailable, string Summary);

/// <summary>
/// Read-only live tactical event stream bridged from F03 war-record capture.
/// </summary>
internal interface ICommentaryLiveFeed : IDisposable
{
    CommentaryFeedState CurrentState { get; }
    event Action<CommentaryFeedState>? StateChanged;
    event Action<CommentaryEvent>? EventRaised;
    string BuildWorldRecapSummary();
    void StartListening();
    void StopListening();
}
