using LiKanhaiTools;

internal static class SettingsCommandContracts
{
    public static async Task Run(Action<bool,string> check)
    {
        var baseline = new SettingsSource(true);
        var saved = new SettingsDraft { Weights = new() { [1] = 3, [2] = 4 }, Curve = [1, 2, 3, 4, 5, 6] };
        baseline.Remember(saved);
        var copy = saved with { Weights = new() { [2] = 4, [1] = 3 }, Curve = [.. saved.Curve] };
        check(!baseline.HasChanges(copy) && baseline.CanDiscard(copy, () => throw new Exception("unchanged")),
            "S1 structural settings equality");
        check(!baseline.HasChanges(copy with { Root = "new", Exe = "new.exe" }),
            "S1 path alone is not a modified switch");
        saved.Curve[0]++;
        check(baseline.HasChanges(saved), "S1 curve snapshot");
        saved.Curve[0]--;
        saved.Weights[1]++;
        check(baseline.HasChanges(saved), "S1 weights snapshot");
        int asks = 0;
        var dirty = copy with { Hook = true };
        check(!baseline.CanDiscard(dirty, () => { asks++; return false; }) && baseline.HasChanges(dirty) && asks == 1,
            "S1 cancelled discard keeps draft");
        check(baseline.CanDiscard(dirty, () => { asks++; return true; }) && asks == 2, "S1 explicit discard");
        baseline.Remember(dirty);
        check(!baseline.HasChanges(dirty) && baseline.HasChanges(copy), "S1 new baseline");

        var source = new SettingsSource();
        string root = Path.GetFullPath("test-sandbox");
        string target = Path.Combine(root, "sample.EXE");
        var log = new List<string>();
        bool current = true, allowed = true, present = true;
        Task Reload()
        {
            log.Add("reload");
            return Task.CompletedTask;
        }
        Task<string?> Choose(Func<string?> pick, Action<string,string>? save = null, Func<Task>? reload = null) =>
            source.ChooseAsync(pick, () => current, () => allowed, _ => present,
                save ?? ((directory, exe) => log.Add($"save {directory} {exe}")),
                (directory, exe) => log.Add($"changed {directory} {exe}"), reload ?? Reload);
        Task<string?> Backup(Func<bool> confirm, Func<string,string>? write = null, Func<Task>? reload = null) =>
            source.RebaselineAsync(target, () => current, _ => present, confirm,
                write ?? (exe => { log.Add("backup " + exe); return "ok"; }), reload ?? Reload);

        int discards = 0;
        bool RejectDraft() { discards++; return false; }
        await source.RefreshAsync(() => true, Reload, RejectDraft);
        await source.ChooseAsync(() => target, () => true, () => true, _ => true,
            (_, _) => log.Add("persist"), (_, _) => log.Add("bind"), Reload, RejectDraft);
        await source.RebaselineAsync(target, () => true, _ => true, () => true,
            _ => { log.Add("backup"); return "ok"; }, Reload, RejectDraft);
        check(discards == 3 && log.Count == 0 && !source.IsBusy, "S1 discard refusal prevents all source writes and reads");
        await source.ChooseAsync(() => target, () => true, () => false, _ => true,
            (_, _) => log.Add("persist"), (_, _) => log.Add("bind"), Reload, RejectDraft);
        await source.RebaselineAsync(target, () => true, _ => true, () => false,
            _ => { log.Add("backup"); return "ok"; }, Reload, RejectDraft);
        check(discards == 3 && log.Count == 0, "S1 preflight before discard");

        check(await Choose(() => null) is null && log.Count == 0 && !source.IsBusy, "S1 cancel");
        foreach (var invalid in new[] { Path.ChangeExtension(target, ".dll"), "a\0b.exe", "relative.exe", Path.Combine(root, "bad\0name.exe") })
            check(!string.IsNullOrWhiteSpace(await Choose(() => invalid)) && log.Count == 0 && !source.IsBusy,
                "S2 invalid executable");
        present = false;
        check(await Choose(() => target) is not null && log.Count == 0, "S2 disappeared");
        present = true;
        allowed = false;
        check(await Choose(() => target) is not null && log.Count == 0, "S2 roster conflict");
        allowed = true;
        check(await Choose(() => { current = false; return target; }) is null && log.Count == 0, "S3 stale picker");
        current = true;
        check((await Choose(() => target, (_, _) => throw new IOException("denied")))?.Contains("denied") == true &&
            !source.IsBusy && log.Count == 0, "S5 no change on failed save");
        check(await Choose(() => target) is null && log.SequenceEqual(
            [$"save {root} {target}", $"changed {root} {target}", "reload"]), "S1 retry and publish in order");
        log.Clear();

        var bindings = new List<int>();
        await SettingsSource.ReadAsync(() => { current = false; return 41; }, () => current, bindings.Add);
        check(bindings.Count == 0, "S3 stale read must not bind");
        current = true;
        await SettingsSource.ReadAsync(() => 42, () => current, bindings.Add);
        check(bindings.SequenceEqual([42]), "S3 publish current read exactly once");

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var write = Choose(() => target, (_, _) =>
        {
            entered.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("S4 blocked save");
            log.Add("saved");
        });
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            int dialogs = 0;
            await Choose(() => { dialogs++; return target; });
            await Backup(() => { dialogs++; return true; });
            await source.RefreshAsync(() => true, Reload);
            check(source.IsBusy && dialogs == 0 && log.Count == 0, "S4 no concurrent chooser or backup");
            current = false;
        }
        finally { release.Set(); }
        await write;
        check(!source.IsBusy && log.SequenceEqual(["saved"]), "S3 no publication of stale save");
        current = true;
        log.Clear();

        int confirmations = 0;
        check(await source.RebaselineAsync(Path.ChangeExtension(target, ".dll"), () => true, _ => true,
            () => { confirmations++; return true; }, _ => "invalid", Reload) is not null &&
            confirmations == 0 && log.Count == 0, "S2 invalid backup target must not prompt");
        check(await Backup(() => false) is null && log.Count == 0, "S6 backup cancel");
        check(await Backup(() => { present = false; return true; }) is not null && log.Count == 0,
            "S6 target must still exist");
        present = true;
        check(await Backup(() => { current = false; return true; }) is null && log.Count == 0,
            "S6 confirm must match current request");
        current = true;
        check((await Backup(() => true, _ => throw new IOException("locked")))?.Contains("locked") == true &&
            !source.IsBusy && log.Count == 0, "S5 failed backup no refresh");
        check(await Backup(() => true) == "ok" && log.SequenceEqual(["backup " + target, "reload"]),
            "S6 backup once then reload");
        log.Clear();
        var result = await Backup(() => true, reload: () => Task.FromException(new IOException("readback")));
        check(result?.Contains("备份已重建") == true && result.Contains("readback") &&
            !source.IsBusy && log.SequenceEqual(["backup " + target]), "S5 committed backup readback failure");
        log.Clear();
        check(await Backup(() => true, _ => { current = false; return "late"; }) is null &&
            log.Count == 0 && !source.IsBusy, "S3 obsolete backup");
        current = true;
        check(await source.RefreshAsync(() => current, () =>
        {
            current = false;
            return Task.FromException(new IOException("old"));
        }) is null && !source.IsBusy, "S3 ignore old refresh failure");
        check((await source.RefreshAsync(() => true, () => Task.FromException(new IOException("latest"))))
            ?.Contains("latest") == true && !source.IsBusy, "S5 current refresh failure");
    }
}
