using LiKanhaiTools;

// Only the session port is replaced. The command, verification and rollback are production types.
internal static class OfflineGateContracts
{
    private sealed class Session : ILiveSession<int>
    {
        public int Submissions { get; private set; }
        public Task<T> ReadAsync<T>(int pid, Func<int, T> read) => throw new NotSupportedException();
        public Task<T> ForGameAsync<T>(string path, bool writable, Func<int, T> apply) =>
            throw new NotSupportedException();
        public Task<T> WriteAsync<T>(int pid, Func<int, T> write)
        {
            Submissions++;
            return Task.FromResult(write(pid));
        }
    }

    public static async Task Run(Action<bool, string> check)
    {
        const string reason = "主程序版本不匹配";
        var version = new SettingsAvailability
        {
            HasExe = true, Detail = reason, BattlefieldIssue = reason, TradeMessage = reason,
            TradeSupported = false, SupportsEffects = true
        };
        check(!version.CanSetBattlefield && !version.CanSetTrade, "TC-006-01 incompatible capabilities unavailable");
        check(version.CanSetEffects && !version.EffectsHint.Contains(reason) && !version.EffectsHint.Contains("版本"),
            "TC-F01-031 keep effect panel independent of version warnings");
        check(version.HookHint == reason && version.TradeWarning == reason && version.TooltipWarning == reason,
            "TC-006-01 incompatible reason retained");
        check((version with { SavedBattlefield = true }).CanSetBattlefield,
            "TC-006-01 existing option can still be disabled");

        var session = new Session();
        List<string> errors = [];
        int published = 0, writes = 0;
        var live = new LiveCommands<int>(session, _ => { }, errors.Add);
        var original = new OfficerTarget<int>(1, 41);
        Task<bool> Submit(OfficerTarget<int> current, bool connected, bool same, OfficerTarget<int> readback) =>
            live.WriteVerifiedAsync(17, pid =>
            {
                writes++;
                return readback;
            }, () => LiveRules.CanEditOfficer(connected, same, current, original),
                original, value => value, _ => published++);

        check(!await Submit(original with { Battle = 42 }, true, true, original), "TC-006-02 switched battle");
        check(!await Submit(original, false, true, original), "TC-006-02 disconnected");
        check(!await Submit(original with { Id = 2 }, true, true, original), "TC-006-02 changed target");
        check(!await Submit(original, true, false, original), "TC-006-02 stale snapshot");
        check(session.Submissions == 0 && writes == 0 && published == 0 && errors.Count == 0,
            "TC-006-03 zero stale submissions");
        check(!await Submit(original, true, true, original with { Battle = 42 }) &&
            session.Submissions == 1 && writes == 1 && published == 0 && !live.IsBusy &&
            errors.Count == 1 && errors[0].Contains("回读身份不符"), "TC-006-02 mismatch not published or replayed");
        check(await Submit(original, true, true, original) && published == 1 && session.Submissions == 2 &&
            writes == 2 && errors.Count == 1, "TC-006-02 valid new command succeeds");

        var restore = new Compensation();
        List<int> order = [];
        restore.Add("甲", () => { order.Add(1); throw new IOException("甲失败"); });
        restore.Add("乙", () => order.Add(2));
        restore.Add("丙", () => { order.Add(3); throw new IOException("丙失败"); });
        var failures = restore.Restore();
        check(order.SequenceEqual([3, 2, 1]), "TC-006-03 failed first restoration does not stop later ones");
        check(failures.SequenceEqual(["丙：丙失败", "甲：甲失败"]), "TC-006-03 ordered item reasons");
        check(restore.Restore().Count == 0 && order.Count == 3, "TC-006-03 no double restoration");
        var interrupted = new Session();
        bool valid = true;
        var guard = new LiveCommands<int>(interrupted, busy => { if (busy) valid = false; }, errors.Add);
        check(!await guard.WriteVerifiedAsync(17, _ => original, () => valid, original, x => x, _ => published++) &&
            !guard.IsBusy && interrupted.Submissions == 0 && published == 1, "006 loss of target during busy callback");
        LiveCommands<int>? invalidated = null;
        invalidated = new LiveCommands<int>(interrupted, busy => { if (busy) invalidated!.Invalidate(); }, errors.Add);
        check(!await invalidated.WriteVerifiedAsync(17, _ => original, () => true, original, x => x, _ => published++) &&
            !invalidated.IsBusy && interrupted.Submissions == 0 && published == 1, "006 generation revoked during busy callback");
    }
}
