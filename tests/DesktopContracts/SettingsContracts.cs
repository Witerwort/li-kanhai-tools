using LiKanhaiTools;
using LinkState = CityAdjacencyLauncher.LinkState;

internal static class SettingsContracts
{
    private static async Task SharedChecks(Action<bool, string> check)
    {
        VerifyHandoff(check);
        check(new SettingsAvailability().SharedDataIssue is null, "shared unavailable without executable");
        foreach (string mode in new[] { "gate", "adjacency", "disabled" })
        {
            var state = new SettingsAvailability
            {
                HasExe = true, GateKnown = mode != "gate", AdjacencyIssue = mode == "adjacency" ? "failed" : null
            };
            var input = new SettingsDraft { Exe = "sample", Curve = [1, 1, 1, 1, 1, 1], Hook = true,
                Gate = state.GateEnabled, Adjacency = false, SharedDataIssue = state.SharedDataIssue };
            int writes = 0;
            string result = await new SettingsEditor().SaveAsync(input, _ => true, () => false, () => false,
                _ => { writes++; return Task.FromResult("saved"); }, () => true, () => { }, () => { });
            check(mode == "disabled" ? writes == 1 && result == "saved" :
                writes == 0 && result.Contains("重新读取") && result.Contains(mode == "gate" ? "关隘" : "邻接"),
                "shared issue " + mode);
        }

        int reads = 0;
        LinkState Link() { reads++; return LinkState.Enabled; }
        GateState Gate() { reads++; return GateState.Enabled; }
        check(ApplySettings.SharedIssue(null, GateState.Disabled, Link, Gate) != null && reads == 0,
            "unknown adjacency not treated as disabled");
        check(ApplySettings.SharedIssue(LinkState.Disabled, GateState.Unknown, Link, Gate) != null && reads == 0,
            "unknown gate rejected before reads");
        check(ApplySettings.SharedIssue(LinkState.Disabled, GateState.Enabled, Link, Gate) != null && reads == 1,
            "adjacency drift short circuit");
        check(ApplySettings.SharedIssue(LinkState.Enabled, GateState.Disabled, Link, Gate) != null && reads == 3,
            "gate drift");
        check(ApplySettings.SharedIssue(LinkState.Enabled, GateState.Enabled, Link, Gate) == null && reads == 5,
            "matching state");
        check(ApplySettings.SharedIssue(LinkState.Disabled, GateState.Disabled, () => LinkState.Disabled,
            () => GateState.Unknown) != null, "unrecognized gate on recheck");
        check(ApplySettings.SharedIssue(LinkState.Enabled, GateState.Enabled,
            () => throw new IOException("read failed"), Gate)?.Contains("read failed") == true && reads == 5,
            "failed recheck blocks commit");
    }

    private static void VerifyHandoff(Action<bool, string> check)
    {
        var busy = new IOException("game started");
        foreach (string state in new[] { "drift", "started", "allowed" })
        {
            var calls = new List<string>();
            try
            {
                ApplySettings.VerifyBeforeWrite(() =>
                {
                    calls.Add("shared");
                    return state == "drift" ? "shared changed" : null;
                }, () =>
                {
                    calls.Add("running");
                    if (state == "started") throw busy;
                });
                calls.Add("write");
            }
            catch (InvalidOperationException e) when (state == "drift" && e.Message.Contains("shared changed")) { }
            catch (IOException e) when (state == "started" && ReferenceEquals(e, busy)) { }
            string[] expected = state switch
            {
                "drift" => ["shared"],
                "started" => ["shared", "running"],
                _ => ["shared", "running", "write"]
            };
            check(calls.SequenceEqual(expected), "last settings validation " + state);
        }
    }

    public static async Task Run(Action<bool,string> check)
    {
        await SharedChecks(check);
        int[] curve = [1, 15, 29, 46, 72, 100];
        string[] text = [" 1 ", "15", "29", "46", "72", "100"];
        check(SettingsGuard.TryCurve(text, out var parsed) && parsed.SequenceEqual(curve), "C1 valid six");
        foreach (string bad in new[] { "", "101", "-1", "0", "1.25", "2147483648" })
        {
            text[3] = bad;
            check(!SettingsGuard.TryCurve(text, out _) && !SettingsGuard.TryCurvePoint(bad, out _),
                "C1 bad point " + bad);
        }
        check(!SettingsGuard.TryCurve(["1"], out _) &&
            !SettingsGuard.TryCurve(["1","2","3","4","5","6","7"], out _), "C1 require six nodes");

        var weights = new Dictionary<int,int> { [1] = 42, [43] = 77, [999] = 21 };
        var edits = new Dictionary<int,string> { [1] = " 0 ", [2] = "100" };
        check(SettingsGuard.TryWeights(weights, edits, out var result, out _) && result[1] == 0 &&
            result[2] == 100 && result[43] == 77 && result[999] == 21 && weights[1] == 42, "C1 hidden + unknown");
        foreach (string bad in new[] { "", "-1", "101", "1.25", "2147483648" })
        {
            edits[2] = bad;
            check(!SettingsGuard.TryWeights(weights, edits, out _, out int invalidId) &&
                invalidId == 2 && weights[1] == 42 && !weights.ContainsKey(2), "C1 bad weight " + bad);
        }
        check(SettingsGuard.Unknown(false, "") && SettingsGuard.Unknown(true, "无法读取") &&
            SettingsGuard.Unknown(true, "不匹配") && SettingsGuard.Unknown(true, "缺少原版备份") &&
            !SettingsGuard.Unknown(true, "已识别"), "C3 unknown executable");
        check(!SettingsGuard.TradeAvailable(false, true) && !SettingsGuard.TradeAvailable(true, false) &&
            SettingsGuard.TradeAvailable(true, true), "C3 trade requires both conditions");

        var defaults = new Dictionary<int,int> { [1] = 10 };
        var loadedA = SettingsEditor.WeightsForPath(weights, defaults);
        loadedA[1] = 100;
        var missingB = SettingsEditor.WeightsForPath(null, defaults);
        check(missingB[1] == 10 && !missingB.ContainsKey(999) && weights[1] == 42, "C6 new path no old weights");
        missingB[1] = 19;
        check(defaults[1] == 10, "C6 no aliasing defaults");
        var editor = new SettingsEditor();
        var draft = new SettingsDraft
        {
            Root = "root", Exe = "sample", Weights = weights, Curve = curve, SupportsEffects = true,
            Previous040 = false, Percent040 = true, TradeSupported = false, TradePriority = true
        };
        int applies = 0, fixedRefresh = 0, refresh = 0;
        SettingsDraft? saved = null;
        bool current = true;
        var pending = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> Apply(SettingsDraft source, bool exists = true, bool editing = false, bool dirty = false) =>
            editor.SaveAsync(source, path => exists && path == "sample", () => editing, () => dirty, value =>
            {
                applies++;
                saved = value;
                return pending.Task;
            }, () => current, () => fixedRefresh++, () => refresh++);
        await Apply(draft, false);
        check(applies == 0 && !editor.IsSaving, "C3 invalid path");
        await Apply(draft, editing: true, dirty: true);
        check(applies == 0 && !editor.IsSaving, "C2 block pending 040");
        current = false;
        await Apply(draft);
        check(applies == 0 && !editor.IsSaving, "C6 stale before submit");
        current = true;
        var first = Apply(draft, editing: false, dirty: true);
        check(editor.IsSaving && applies == 1, "C5 busy");
        await Apply(draft);
        check(editor.IsSaving && applies == 1, "C5 no duplicate");
        weights[1] = 91;
        curve[0] = 99;
        check(saved is { ManageTradePriority: true } && saved.Weights[1] == 42 && saved.Curve[0] == 1,
            "C4 independent snapshot");
        pending.SetResult("saved");
        check(await first == "saved" && fixedRefresh == 1 && refresh == 1 && !editor.IsSaving, "C2 refresh after changed 040");

        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Apply(draft with { Percent040 = false, Previous040 = true });
        pending.SetException(new IOException("apply-failure"));
        check((await second).Contains("apply-failure") && !editor.IsSaving &&
            refresh == 1 && fixedRefresh == 1, "C5 failure retains draft without reload");
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var third = Apply(draft);
        current = false;
        pending.SetResult("stale");
        await third;
        check(refresh == 1 && fixedRefresh == 1 && !editor.IsSaving, "C6 no stale refresh");
        current = true;
        pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var fourth = Apply(draft with { TradePriority = false, SupportsEffects = false }, editing: true, dirty: true);
        pending.SetResult("retry");
        check(await fourth == "retry" && saved is { ManageTradePriority: false } &&
            refresh == 2 && fixedRefresh == 1 && applies == 4, "C2 unsupported 040 and C3 unavailable trade");
        string warning = await editor.SaveAsync(draft, _ => true, () => false, () => false,
            _ => Task.FromResult("saved"), () => true, () => { }, () => throw new IOException("readback"));
        check(!editor.IsSaving && warning.Contains("已保存") && warning.Contains("readback"),
            "C5 distinguish successful commit from refresh failure");
    }
}
