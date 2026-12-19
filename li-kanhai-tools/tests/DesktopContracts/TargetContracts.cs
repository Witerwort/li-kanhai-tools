using LiKanhaiTools;

internal static class TargetContracts
{
    public static async Task Run(Action<bool, string> check)
    {
        check(CapacityViewModel.ConfigPath(" ") is null &&
            CapacityViewModel.ConfigPath("demo") == Path.Combine("demo", "kanhai-policy.json"), "S policy root");
        var vm = new RecordReadFixture().Vm;
        check(vm.CaptureAvailability(false, false) == (true, false) &&
            vm.CaptureAvailability(true, false) == (false, true) &&
            vm.CaptureAvailability(false, true) == (false, true), "R capture availability");
        int calls = 0;
        var capture = new RecordCaptureInput("demo.exe", "A.db", "测试局", false);
        Task Invoked() { calls++; return Task.CompletedTask; }
        await vm.StartCaptureAsync(capture, _ => Invoked(), _ => { }, waiting: true);
        await vm.StartCaptureAsync(capture, _ => Invoked(), _ => { }, running: true);
        await vm.StopCaptureAsync(false, false, Invoked);
        check(calls == 0, "R busy start and idle stop denied");
        await vm.StopCaptureAsync(false, true, Invoked);
        check(calls == 1, "R waiting may stop");

        var t = new BiliTargets();
        var now = DateTimeOffset.UnixEpoch;
        check(t.AllowLog("甲", "同文", true, now), "B first error");
        check(!t.AllowLog("甲", "同文", true, now.AddSeconds(1)), "B cross-second suppression");
        check(t.AllowLog("甲", "不同", true, now) && t.AllowLog("乙", "同文", true, now),
            "B separate content and source");
        check(t.AllowLog("甲", "同文", false, now), "B ordinary notice unsuppressed");
        check(!t.AllowLog("甲", "同文", true, now.AddMilliseconds(29999)) &&
            t.AllowLog("甲", "同文", true, now.AddSeconds(30)), "B exact original expiry");
        check(BiliTargets.Target(42, []) is null && BiliTargets.Target(null, [2, 1]) == 2 &&
            BiliTargets.Target(1, [2, 1]) == 1 && BiliTargets.Target(3, [2, 1]) == 2, "B target fallback");
        Dictionary<string, bool> features = [];
        check(!BiliTargets.OpenOnConnect(features, true, false) && BiliTargets.Feature(features, "record"),
            "B missing key defaults");
        features["record"] = true;
        check(BiliTargets.OpenOnConnect(features, true, false) && !BiliTargets.OpenOnConnect(features, false, false)
            && !BiliTargets.OpenOnConnect(features, true, true), "B connect overlay");
        check(BiliTargets.OpenForSwitch("record", true, true, false) &&
            !BiliTargets.OpenForSwitch("gold", true, true, false), "B feature overlay");
        t.CloseOverlay();
        check(!t.OpenForResult(false, true, 0, false) && !t.OpenForResult(true, true, 1, false)
            && !t.OpenForResult(false, false, 1, false), "B old and record responses");
        check(t.OpenForResult(false, true, 1, false) && !t.OpenForResult(false, true, 1, false),
            "B auto open once");
        t.BeginConnection();
        check(t.OpenForResult(false, true, 1, false), "B new connection");
        var active = BiliTargets.Active(new Dictionary<(string, int), double>
        {
            [("gold", 2)] = 160, [("gold", 1)] = 100.1, [("food", 1)] = 161, [("expired", 1)] = 100
        }, 100);
        check(active.SequenceEqual([(1, "food", 2), (1, "gold", 1), (2, "gold", 1)]),
            "B cooldown expiry, order and rounding");
        int clears = 0;
        check(!BiliTargets.Reset(() => false, () => clears++) && clears == 0 &&
            BiliTargets.Reset(() => true, () => clears++) && clears == 1, "B clear only after save");

        check(LiveOptions.Target(null, []) is null && LiveOptions.Target(null, [8, 9]) is null &&
            LiveOptions.Target(8, [9]) == 9 && LiveOptions.Target(8, [9, 8]) == 8, "L unambiguous targets");
        var serving = LiveOptions.Forces(4, 2, [0, 1, 2, 46]);
        check(serving.Ids.SequenceEqual([1, 2]) && serving.Selected == 2, "L serving forces");
        check(LiveOptions.Forces(4, 2, [1]).Selected is null && !LiveOptions.Forces(1, 2, [1]).Ids.Any(),
            "L no unrequested replacement");
        foreach (int status in new[] { 5, 7, 9 })
        {
            var forces = LiveOptions.Forces(status, 2, [1, 2]);
            check(forces.Ids.SequenceEqual([0, 1, 2]) && forces.Selected == 0, $"L free status {status}");
        }
        var cities = LiveOptions.Cities(1, 46, [(0, 1), (1, 1), (2, 2), (46, 1), (47, 1)]);
        check(cities.Ids.SequenceEqual([1, 46]) && cities.Selected == 46, "L city owner and bounds");
        check(LiveOptions.Cities(1, 2, [(1, 1), (2, 2)]).Selected is null, "L inaccessible city");
        check(LiveOptions.Doctrines.Select(d => d.Name).SequenceEqual(["无", "王道", "霸道", "我道", "割据", "功名", "礼教"]),
            "L doctrine ordering");
        check(LiveOptions.PolicyLevels.Select(d => d.Id).SequenceEqual(Enumerable.Range(0, 7)) &&
            LiveOptions.Hearts.Select(d => d.Id).SequenceEqual(Enumerable.Range(1, 5)), "L choices");
    }
}
