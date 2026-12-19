using LiKanhaiTools.Native.Records;

namespace LiKanhaiTools;

internal sealed class RecordSummaryReader : IRecordSummaryReader
{
    public Task<SummarySnapshot> ReadAsync(string database, string? selected, bool reload,
        CancellationToken cancellation) => Task.Run(() =>
    {
        var service = new RecordReadService(database);
        var campaigns = reload ? service.ListCampaigns() : null;
        cancellation.ThrowIfCancellationRequested();
        if (campaigns is { Count: > 0 } && !campaigns.Any(c => c.Name == selected))
            selected = campaigns[0].Name;
        var summary = service.GetSummary(selected);
        cancellation.ThrowIfCancellationRequested();
        return new SummarySnapshot(campaigns is null ? null : Array.AsReadOnly(campaigns.ToArray()), summary);
    }, cancellation);
}
