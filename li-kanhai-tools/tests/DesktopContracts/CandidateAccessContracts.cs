using LiKanhaiTools;

internal static class CandidateAccessContracts
{
    internal static void Run(Action<bool, string> check)
    {
        SessionKey original = new(7, "A", "甲");
        SessionKey? current = original;
        bool enabled = false;
        const string reason = "不支持当前版本";
        CapabilityCheck Probe(GameCapability action) => new(action, enabled, enabled ? "" : reason);
        const GameCapability edit = GameCapability.Officer;
        using var access = new GameAccess(() => current, Probe);
        int writes = 0, reads = 0;
        void Write(Compensation _) => writes++;
        bool Read() { reads++; return true; }

        foreach (var action in Enum.GetValues<GameCapability>())
        {
            var denied = access.Commit(access.Begin(action), Write, Read);
            check(!denied.Submitted && !denied.Verified && denied.Reason.Contains(reason), $"006 denied {action}");
        }
        enabled = true;
        foreach (var other in new SessionKey?[] { null, new(8, "A", "甲"), new(7, "B", "甲"), new(7, "A", "乙") })
        {
            var pending = access.Begin(edit);
            current = other;
            var rejected = access.Commit(pending, Write, Read);
            check(!rejected.Submitted && !rejected.Verified && !string.IsNullOrWhiteSpace(rejected.Reason), "006 stale target");
            current = original;
        }
        var revoked = access.Begin(edit);
        enabled = false;
        check(!access.Commit(revoked, Write, Read).Submitted, "006 recheck capability");
        enabled = true;
        var expired = access.Begin(edit);
        access.Invalidate();
        check(!access.Commit(expired, Write, Read).Submitted, "006 revoked generation");
        using var second = new GameAccess(() => current, Probe);
        check(!access.Commit(second.Begin(edit), Write, Read).Submitted, "006 foreign ticket");
        var closed = second.Begin(edit);
        second.Dispose();
        check(!second.Commit(closed, Write, Read).Submitted && writes == 0 && reads == 0, "006 closed, no callbacks");

        var ticket = access.Begin(edit);
        var success = access.Commit(ticket, Write, Read);
        check(success.Submitted && success.Verified && success.Failures.Count == 0, "006 verified");
        check(!access.Commit(ticket, Write, Read).Submitted && writes == 1 && reads == 1, "006 no replay");
        List<int> order = [];
        void Prepare(Compensation undo)
        {
            undo.Add("甲", () => order.Add(1));
            undo.Add("乙", () => { order.Add(2); throw new IOException("磁盘满"); });
        }
        var mismatch = access.Commit(access.Begin(edit), Prepare, () => false);
        check(mismatch.Submitted && !mismatch.Verified && mismatch.Reason.Length > 0 &&
            mismatch.Failures.SequenceEqual(["乙：磁盘满"]) && order.SequenceEqual([2, 1]), "006 verify rollback");
        order.Clear();
        var interrupted = access.Commit(access.Begin(edit), undo =>
        {
            Prepare(undo);
            throw new IOException("中断");
        }, Read);
        check(!interrupted.Verified && interrupted.Reason.Contains("中断") && reads == 1 &&
            interrupted.Failures.SequenceEqual(["乙：磁盘满"]) && order.SequenceEqual([2, 1]), "006 write rollback");
    }
}
