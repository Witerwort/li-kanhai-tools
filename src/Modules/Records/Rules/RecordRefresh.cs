namespace LiKanhaiTools;

internal sealed record RecordRequest(long Generation, string Database)
{
    public bool Blocked { get; init; }
}

internal sealed class RecordRefresh
{
    private readonly LatestRequest _requests = new();
    private bool _busy;
    public long Revision { get; private set; }
    private (RecordRequest Request, string Campaign)? _displayed;
    private Reservation? _reservation;

    // Owned by the dispatcher. An identical path and name after reload still
    // refer to a different snapshot than the one shown before confirmation.
    public sealed class Reservation(RecordRefresh owner, RecordRequest request, string campaign) : IDisposable
    {
        public bool Matches(string currentDatabase, string currentCampaign) =>
            ReferenceEquals(owner._reservation, this) && owner.Current(request) &&
            request.Database == currentDatabase && campaign == currentCampaign &&
            owner.MatchesSource(currentDatabase, currentCampaign);

        private bool _committing;

        public async Task<T> CommitAsync<T>(Func<Task<T>> commit)
        {
            _committing = true;
            try { return await commit(); }
            finally { _committing = false; }
        }

        internal bool BlocksRead(string database)
        {
            if (!_committing) return false;
            try
            {
                return string.Equals(Path.GetFullPath(database), Path.GetFullPath(request.Database),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException)
            {
                // An unresolvable path cannot prove it points to a different database.
                return true;
            }
        }

        public void Dispose()
        {
            if (ReferenceEquals(owner._reservation, this)) owner._reservation = null;
        }
    }

    public Reservation? TryReserve(string database, string campaign)
    {
        if (!CanModify(database, campaign) || _displayed is not { } source) return null;
        return _reservation = new Reservation(this, source.Request, campaign);
    }

    public bool ShouldPoll(bool visible, bool running) => visible && running && !_busy && _reservation is null;

    public RecordRequest Begin(string database)
    {
        // A read started inside the transaction must remain invalid even if it finishes after commit.
        if (_reservation?.BlocksRead(database) == true) return new(Revision, database) { Blocked = true };
        Revision++;
        _busy = true;
        return new(_requests.Begin(), database);
    }

    public bool Current(RecordRequest request) => !request.Blocked && _requests.Current(request.Generation);

    public void Invalidate()
    {
        Revision++;
        _requests.Invalidate();
        _busy = false;
        _displayed = null;
    }

    public void Complete(RecordRequest request, string? campaign)
    {
        if (!Current(request)) return;
        _busy = false;
        _displayed = campaign is null ? null : (request, campaign);
    }

    public bool CanModify(string database, string campaign) =>
        _reservation is null && MatchesSource(database, campaign);

    private bool MatchesSource(string database, string campaign) =>
        !_busy && _displayed is { } source && source.Request.Database == database && source.Campaign == campaign;
}
