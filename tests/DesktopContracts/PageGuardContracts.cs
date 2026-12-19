using LiKanhaiTools;

internal static class PageGuardContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        var previous = new SettingsAvailability
        {
            PreviousHook = true, PreviousPolicy = true, Yangping = true, Heart = true, SavedBattlefield = true
        };
        check(previous.HookChecked && previous.PolicyChecked && previous.YangpingChecked &&
            previous.HeartChecked && !previous.BattlefieldChecked, "F01 legacy and current sources");
        var current = new SettingsAvailability
        {
            Hook = true, Policy = true, PreviousYangping = true, PreviousHeart = true,
            HasExe = true, SavedBattlefield = true, BattlefieldIssue = "unsupported"
        };
        check(current.HookChecked && current.PolicyChecked && current.YangpingChecked &&
            current.HeartChecked && current.BattlefieldChecked, "F01 saved switch stays checked");
        check(new SettingsAvailability { HasExe = true } is { HookChecked: false, PolicyChecked: false,
            YangpingChecked: false, HeartChecked: false, BattlefieldChecked: false }, "F01 empty sources");
        var source = new SettingsSource(true);
        source.Applied(() => false);
        check(source.Ready, "F01 stale apply does not lock new source");
        source.Applied(() => true);
        check(!source.Ready, "F01 applied waits for reload");
        await source.ReloadAsync(() => true, () => Task.CompletedTask);
        check(source.Ready, "F01 current reload ready");
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var load = source.ReloadAsync(() => false, () => pending.Task);
        check(!source.Ready, "F01 locked before reload finishes");
        pending.SetResult();
        await load;
        check(!source.Ready, "F01 obsolete reload remains locked");
        var error = new IOException("readback");
        await source.ReloadAsync(() => true, () => Task.CompletedTask);
        try { await source.ReloadAsync(() => true, () => Task.FromException(error)); throw new Exception("missed failure"); }
        catch (IOException ex) when (ReferenceEquals(ex, error)) { }
        check(!source.Ready, "F01 failed reload remains locked");
        await Disconnect(check);
        await Close(check);
        Console.WriteLine("PASS F01 F02 F04 F12 page guards");
    }

    private static async Task Disconnect(Action<bool, string> check)
    {
        var session = new BiliSession();
        await session.CleanupFailureAsync(false, () => throw new Exception("no client"));
        check(session.CanConnect && !session.CanDisconnect, "F02 no client skips cleanup");
        long version = session.Version;
        int calls = 0;
        await session.CleanupFailureAsync(true, () =>
        {
            check(session.CanDisconnect && !session.CanConnect, "F02 cleanup marked before stop");
            return session.DisconnectAsync(() => { calls++; return Task.CompletedTask; });
        });
        check(calls == 1 && session.ShowDisconnect(version, false, false) &&
            !session.ShowDisconnect(version, true, false) && !session.ShowDisconnect(version, false, true),
            "F02 disposed and preserved status stay silent");
        await session.ConnectAsync(1, (_, _) => Task.CompletedTask);
        check(!session.ShowDisconnect(version, false, false), "F02 replacement ignores stale stop");
        long active = session.Version;
        check(session.ShouldStopForStatus(active, "已断开") &&
            !session.ShouldStopForStatus(version, "已断开") &&
            !session.ShouldStopForStatus(active, "连接中"), "F02 only current disconnected status requests stop");
        await session.DisconnectAsync(() => Task.CompletedTask);
        check(!session.ShouldStopForStatus(active, "已断开"), "F02 inactive session ignores repeated status");
    }

    private static async Task Close(Action<bool, string> check)
    {
        foreach (string failure in new[] { "R", "B", "" })
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var injected = new IOException(failure);
            string order = "";
            Func<Task> Get(string id)
            {
                order += id;
                return async () =>
                {
                    order += "!";
                    if (id == "R") await gate.Task;
                    if (failure == id) throw injected;
                };
            }
            var closing = ShellViewModel.CleanupProgramsAsync(() => Get("R"), () => Get("B"),
                text => order += text.Contains("战绩") ? "r" : text.Contains("弹幕") ? "b" : "?", () => order += "C");
            check(!closing.IsCompleted && order == "Rr!", "F12 wait before obtaining second service");
            gate.SetResult();
            Exception? caught = null;
            try { await closing; }
            catch (IOException e) { caught = e; }
            check(order == (failure switch { "R" => "Rr!", "B" => "Rr!Bb!", _ => "Rr!Bb!C" }) &&
                (failure == "" ? caught is null : ReferenceEquals(caught, injected)), "F12 first error " + failure);
        }
        int clears = 0;
        await ShellViewModel.CleanupProgramsAsync(() => null, () => null,
            _ => throw new Exception("unexpected notice"), () => clears++);
        check(clears == 1, "F12 empty shell clears once");
    }
}
