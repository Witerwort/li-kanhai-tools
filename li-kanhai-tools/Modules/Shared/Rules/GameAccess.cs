namespace LiKanhaiTools;

// The adapter owns all handles. Tickets never hold a reader or a write delegate.
internal sealed class GameAccess(Func<SessionKey?> identify, Func<GameCapability, CapabilityCheck> probe) : IDisposable
{
    internal sealed record Ticket(SessionKey? Key, CapabilityCheck Check, long Generation);
    private readonly object gate = new();
    private long generation;
    private Ticket? pending;
    private bool closed, committing;

    public void Invalidate()
    {
        lock (gate) { generation++; pending = null; }
    }

    public void Dispose()
    {
        lock (gate) { closed = true; Invalidate(); }
    }

    private CapabilityCheck Inspect(GameCapability capability)
    {
        if (!Enum.IsDefined(capability)) return new(capability, false, "Unknown capability");
        var check = probe(capability);
        return check.Capability == capability ? check : new(capability, false, "Capability mismatch");
    }

    public Ticket Begin(GameCapability capability)
    {
        Ticket Reject(string reason) => new(null, new(capability, false, reason), -1);
        long id;
        lock (gate)
        {
            if (closed || committing) return Reject("Session unavailable");
            Invalidate();
            id = generation;
        }
        try
        {
            var check = Inspect(capability);
            if (!check.Supported) return Reject(check.Reason);
            var key = identify();
            lock (gate)
            {
                if (id != generation || key is null || !key.Valid(capability)) return Reject("Invalid session");
                return pending = new(key, check, id);
            }
        }
        catch (Exception e) { return Reject(e.Message); }
    }

    internal bool Same(Ticket ticket) =>
        Volatile.Read(ref generation) == ticket.Generation && identify() == ticket.Key &&
        Volatile.Read(ref generation) == ticket.Generation;

    // Consumption is the handoff point. No adapter callbacks under gate.
    private void Claim(Ticket ticket)
    {
        if (!ticket.Check.Supported) throw new InvalidOperationException(ticket.Check.Reason);
        lock (gate)
        {
            if (!ReferenceEquals(ticket, pending)) throw new OperationCanceledException("Expired ticket");
            pending = null;
        }
        var check = Inspect(ticket.Check.Capability);
        if (!check.Supported) throw new InvalidOperationException(check.Reason);
        if (!Same(ticket)) throw new OperationCanceledException("Session changed");
        lock (gate)
        {
            if (ticket.Generation != generation) throw new OperationCanceledException("Expired ticket");
            committing = true;
        }
    }

    // Existing adapters own read-back and cleanup, including already submitted asynchronous writes.
    public T Submit<T>(Ticket ticket, Func<T> operation)
    {
        Claim(ticket);
        try { return operation(); }
        finally { lock (gate) committing = false; }
    }

    public static GameAccess For(GameCapability expected, Func<SessionKey?> identify, Func<string?> issue) =>
        new(identify, requested => CapabilityCheck.FromIssue(requested,
            requested == expected ? issue() : "Capability mismatch"));
}
