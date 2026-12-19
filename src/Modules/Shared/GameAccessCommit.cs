namespace LiKanhaiTools;

internal static class GameAccessCommit
{
    public static (bool Submitted, bool Verified, string Reason, IReadOnlyList<string> Failures)
        Commit(this GameAccess access, GameAccess.Ticket ticket, Action<Compensation> apply, Func<bool> verify)
    {
        var recovery = new Compensation();
        try
        {
            return access.Submit(ticket, ApplyAndVerify);
        }
        catch (Exception e) { return (false, false, e.Message, recovery.Restore()); }

        // Keep rollback inside Submit so that a second Begin cannot interrupt recovery.
        (bool, bool, string, IReadOnlyList<string>) ApplyAndVerify()
        {
            try
            {
                apply(recovery);
                if (access.Same(ticket) && verify() && access.Same(ticket)) return (true, true, "", []);
                return (true, false, "Read-back mismatch", recovery.Restore());
            }
            catch (Exception e) { return (true, false, e.Message, recovery.Restore()); }
        }
    }
}
