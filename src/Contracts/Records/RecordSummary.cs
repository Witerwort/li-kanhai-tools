namespace LiKanhaiTools.Native.Records;

internal enum RecordReadError
{
    MissingFile,
    CannotOpen,
    Busy,
    InvalidDatabase,
    UnsupportedSchema,
    CampaignNotFound,
    QueryFailed,
}

internal sealed class RecordReadException(RecordReadError reason, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public RecordReadError Reason { get; } = reason;
}

internal sealed record ForceChange(long? OldForceId, long? NewForceId);

internal sealed record RecordCampaign(long Id, string Name, string? CreatedAt);

// These numbers match WarRecordFrame.refresh_stats() in the legacy recorder.
internal sealed record RecordSummary(
    RecordCampaign Campaign,
    long Duels,
    long DuelWins,
    long Captures,
    long IdentifiedCaptors,
    long CityFalls,
    long SiegeDamageObservations,
    long Officers,
    long StateEvents);

internal sealed record SummarySnapshot(IReadOnlyList<RecordCampaign>? Campaigns, RecordSummary Summary);

internal interface IRecordSummaryReader
{
    Task<SummarySnapshot> ReadAsync(string database, string? selected, bool reload, CancellationToken cancellation);
}
