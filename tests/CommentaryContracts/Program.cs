using System.Text.Json.Nodes;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

internal static class Program
{
    private static int _checks;

    private static async Task<int> Main()
    {
        var failures = new List<string>();
        Run("SpotlightAndUrgentCut", SpotlightAndUrgentCut, failures);
        Run("HypeThermometerSpeedAndAfterglow", HypeThermometerSpeedAndAfterglow, failures);
        Run("FourStageStoryArc", FourStageStoryArc, failures);
        Run("BackfireFlagTracker", BackfireFlagTracker, failures);
        Run("CooldownAndIdleWarmup", CooldownAndIdleWarmup, failures);
        Run("StylePresetsAndPromptAssembly", StylePresetsAndPromptAssembly, failures);
        Run("TextTranslatorAndHistoricalLore", TextTranslatorAndHistoricalLore, failures);
        Run("MemoryRingLedgerAndViewerBindings", MemoryRingLedgerAndViewerBindings, failures);
        Run("OutputSanitizer", OutputSanitizer, failures);
        Run("PlaybackQueuePreemptionAndExpiry", PlaybackQueuePreemptionAndExpiry, failures);
        await RunAsync("SessionEndToEndPipelineAsync", SessionEndToEndPipelineAsync, failures);
        await RunAsync("SessionRestartsAfterPauseAsync", SessionRestartsAfterPauseAsync, failures);
        await RunAsync("SessionContinuesAfterPlaybackException",
            () => SessionContinuesAfterPlaybackInterruptionAsync(PlaybackInterruption.Exception), failures);
        await RunAsync("SessionContinuesAfterPlayerDiagnostic",
            () => SessionContinuesAfterPlaybackInterruptionAsync(PlaybackInterruption.Diagnostic), failures);
        await RunAsync("SessionSkipsWithoutPlaybackFailureDiagnostic",
            () => SessionContinuesAfterPlaybackInterruptionAsync(PlaybackInterruption.Skip), failures);
        await RunAsync("PlainTextGenerationAndHttpDiagnosticsAsync", PlainTextGenerationAndHttpDiagnosticsAsync, failures);
        Run("SettingsStorePersistenceAndProtection", SettingsStorePersistenceAndProtection, failures);
        Run("ViewModelLogAndGuard", ViewModelLogAndGuard, failures);
        Run("PageCatalogRegistration", PageCatalogRegistration, failures);
        Run("LiveTacticalTranslatorRules", LiveTacticalTranslatorRules, failures);
        await RunAsync("SessionLiveFeedGatingAsync", SessionLiveFeedGatingAsync, failures);
        if (failures.Count > 0)
        {
            Console.WriteLine($"FAIL {failures.Count} group(s) after {_checks} passed checks:");
            foreach (string failure in failures)
            {
                Console.WriteLine($"  - {failure}");
            }

            return 1;
        }

        Console.WriteLine($"PASS {_checks} checks F14 commentary director, style, playback & settings");
        return 0;
    }

    private static void Run(string name, Action action, List<string> failures)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            failures.Add($"{name}: {error.Message}");
        }
    }

    private static async Task RunAsync(string name, Func<Task> action, List<string> failures)
    {
        try
        {
            await action();
        }
        catch (Exception error)
        {
            failures.Add($"{name}: {error.Message}");
        }
    }

    private static void SpotlightAndUrgentCut()
    {
        DateTimeOffset now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
        var memory = new CommentaryMemory();
        memory.SetViewerOfficer("张飞", "老张水友");
        var director = new CommentaryDirector(memory, () => now, TimeSpan.FromSeconds(90));

        // 首个重要战区锁定聚光灯
        var first = director.Evaluate(new CommentaryEvent(
            now, CommentaryEventKind.SiegeStart, "汉中", "219年3月", "刘备", "曹操",
            ["法正"], AttackerTroops: 18000, DefenderTroops: 12000));
        Check(first.ShouldBroadcast && first.FocusRegion == "汉中" && !first.IsUrgentCut,
            "首个重要战区锁定聚光灯");

        // 聚光灯锁定期间，次要战区低优/普通事件静默吸收不触发
        now = now.AddSeconds(15);
        var secondary = director.Evaluate(new CommentaryEvent(
            now, CommentaryEventKind.Skirmish, "江陵", "219年3月", "孙权", "关羽",
            ["吕蒙"], AttackerTroops: 6000, DefenderTroops: 5000));
        Check(!secondary.ShouldBroadcast && secondary.FocusRegion == "汉中" &&
            secondary.SuppressReason.Contains("吸收", StringComparison.Ordinal),
            "锁定期间次要战区事件静默吸收");

        // 同一聚焦战区后续事件正常触发，并携带之前吸收的背景事件
        now = now.AddSeconds(15);
        var sameFocus = director.Evaluate(new CommentaryEvent(
            now, CommentaryEventKind.SiegeStalemate, "汉中", "219年4月", "刘备", "曹操",
            ["黄忠"], HasSiegeWeapon: false));
        Check(sameFocus.ShouldBroadcast && sameFocus.FocusRegion == "汉中" && !sameFocus.IsUrgentCut &&
            sameFocus.AbsorbedEvents.Count == 1 && sameFocus.AbsorbedEvents[0].Region == "江陵",
            "同战区事件触发并携带已吸收的背景事件摘要");

        // 他区爆发 P0 超级事件（灭国）立即急切切镜头并标明转场信号
        now = now.AddSeconds(5);
        var urgentElim = director.Evaluate(new CommentaryEvent(
            now, CommentaryEventKind.FactionEliminated, "建业", "219年4月", "曹操", "孙权",
            ["司马懿"]));
        Check(urgentElim.ShouldBroadcast && urgentElim.Priority == CommentaryPriority.P0Critical &&
            urgentElim.FocusRegion == "建业" && urgentElim.IsUrgentCut,
            "他区灭国 P0 事件立即急切切镜头并标明转场");

        // 他区爆发水友本命武将阵斩（P0）立即切镜头并附带水友点名
        now = now.AddSeconds(5);
        var urgentViewerSlain = director.Evaluate(new CommentaryEvent(
            now, CommentaryEventKind.OfficerSlain, "梓潼", "219年4月", "曹魏", "蜀汉",
            ["张飞"]));
        Check(urgentViewerSlain.ShouldBroadcast && urgentViewerSlain.Priority == CommentaryPriority.P0Critical &&
            urgentViewerSlain.FocusRegion == "梓潼" && urgentViewerSlain.IsUrgentCut &&
            urgentViewerSlain.ViewerCallout is not null &&
            urgentViewerSlain.ViewerCallout.Contains("老张水友", StringComparison.Ordinal) &&
            urgentViewerSlain.ViewerCallout.Contains("张飞", StringComparison.Ordinal),
            "他区水友本命阵斩 P0 立即切镜头并触发水友点名");

        // 聚光灯窗口夹紧验证（<60s 夹至 60s，>120s 夹至 120s）
        DateTimeOffset tClamp = new(2026, 12, 25, 11, 0, 0, TimeSpan.Zero);
        var shortWindow = new CommentaryDirector(clock: () => tClamp, spotlightWindow: TimeSpan.FromSeconds(10));
        shortWindow.Evaluate(new CommentaryEvent(tClamp, CommentaryEventKind.SiegeStart, "洛阳", AttackerFaction: "魏", DefenderFaction: "蜀"));
        tClamp = tClamp.AddSeconds(50);
        var stillLocked = shortWindow.Evaluate(new CommentaryEvent(tClamp, CommentaryEventKind.Skirmish, "襄阳", AttackerFaction: "吴", DefenderFaction: "魏"));
        Check(!stillLocked.ShouldBroadcast && stillLocked.FocusRegion == "洛阳",
            "聚光灯下限夹紧至 60 秒，第 50 秒仍锁定原战区");
        tClamp = tClamp.AddSeconds(15);
        var unlocked = shortWindow.Evaluate(new CommentaryEvent(tClamp, CommentaryEventKind.Skirmish, "襄阳", AttackerFaction: "吴", DefenderFaction: "魏"));
        Check(unlocked.ShouldBroadcast && unlocked.FocusRegion == "襄阳",
            "超过 60 秒后聚光灯解锁允许切往新战区");
    }

    private static void HypeThermometerSpeedAndAfterglow()
    {
        // 三档燃值与语速映射边界
        Check(CommentaryDirector.MapHypeBand(0) == CommentaryHypeBand.Calm &&
            CommentaryDirector.MapHypeBand(30) == CommentaryHypeBand.Calm &&
            CommentaryDirector.MapSpeed(CommentaryHypeBand.Calm) == 0.95,
            "0-30 燃值映射 Calm 与 0.95x 语速");
        Check(CommentaryDirector.MapHypeBand(31) == CommentaryHypeBand.Heated &&
            CommentaryDirector.MapHypeBand(70) == CommentaryHypeBand.Heated &&
            CommentaryDirector.MapSpeed(CommentaryHypeBand.Heated) == 1.05,
            "31-70 燃值映射 Heated 与 1.05x 语速");
        Check(CommentaryDirector.MapHypeBand(71) == CommentaryHypeBand.Nuclear &&
            CommentaryDirector.MapHypeBand(100) == CommentaryHypeBand.Nuclear &&
            CommentaryDirector.MapSpeed(CommentaryHypeBand.Nuclear) is >= 1.15 and <= 1.20,
            "71-100 燃值映射 Nuclear 与 1.15x-1.20x 语速");

        DateTimeOffset now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
        var director = new CommentaryDirector(clock: () => now);

        // 平稳行军 -> Calm (0.95x)
        var calm = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.March, "许昌", AttackerFaction: "曹操"));
        Check(calm.ShouldBroadcast && calm.HypeBand == CommentaryHypeBand.Calm && calm.RecommendedSpeed == 0.95,
            "平稳行军维持 Calm 档与 0.95x 语速");

        // 持续交锋 -> Heated (1.05x)
        now = now.AddSeconds(10);
        var heated = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.SiegeStart, "许昌", AttackerFaction: "刘备", DefenderFaction: "曹操"));
        Check(heated.ShouldBroadcast && heated.HypeBand == CommentaryHypeBand.Heated && heated.RecommendedSpeed == 1.05,
            "围城交锋推高至 Heated 档与 1.05x 语速");

        // 随时间自然衰减
        int beforeDecay = director.HypeScore;
        now = now.AddSeconds(30);
        var decayed = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.March, "许昌", AttackerFaction: "刘备"));
        Check(decayed.ShouldBroadcast && decayed.HypeScore < beforeDecay,
            "间隔时间后燃值随时间自然衰减");

        // 核爆高潮（首都陷落）-> Nuclear (1.15x-1.20x) 并挂起高潮余韵
        now = now.AddSeconds(10);
        var nuclear = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.CityCaptured, "许昌",
            AttackerFaction: "刘备", DefenderFaction: "曹操", IsCapital: true));
        Check(nuclear.ShouldBroadcast && nuclear.HypeBand == CommentaryHypeBand.Nuclear &&
            nuclear.RecommendedSpeed is >= 1.15 and <= 1.20 && director.PendingAfterglow,
            "都城陷落触发 Nuclear 核爆档并挂起高潮余韵");

        // 下一轮普通事件强制插入 1 轮高潮余韵定调并回落至 Calm
        now = now.AddSeconds(10);
        var afterglow = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.March, "许昌", AttackerFaction: "刘备"));
        Check(afterglow.ShouldBroadcast && afterglow.IsAfterglow && afterglow.ArcStage == CommentaryArcStage.Aftermath &&
            afterglow.HypeBand == CommentaryHypeBand.Calm && afterglow.RecommendedSpeed == 0.95 && !director.PendingAfterglow,
            "高潮后强制插入 1 轮余韵复盘并回落至 Calm 档");

        // 余韵消费后下一轮不再重复标记余韵
        now = now.AddSeconds(10);
        var normalAgain = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.March, "许昌", AttackerFaction: "刘备"));
        Check(normalAgain.ShouldBroadcast && !normalAgain.IsAfterglow,
            "高潮余韵仅插入一轮，不重复触发");
    }

    private static void FourStageStoryArc()
    {
        DateTimeOffset now = new(2026, 12, 25, 13, 0, 0, TimeSpan.Zero);
        var director = new CommentaryDirector(clock: () => now);

        var buildup = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.March, "官渡", AttackerFaction: "袁绍"));
        Check(buildup.ShouldBroadcast && buildup.ArcStage == CommentaryArcStage.Buildup,
            "四段弧光阶段 1：Buildup 起势");

        now = now.AddSeconds(10);
        var tension = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.SiegeStalemate, "官渡",
            AttackerFaction: "袁绍", DefenderFaction: "曹操"));
        Check(tension.ShouldBroadcast && tension.ArcStage == CommentaryArcStage.Tension,
            "四段弧光阶段 2：Tension 拉扯");

        now = now.AddSeconds(10);
        var climax = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.CityCaptured, "官渡",
            AttackerFaction: "曹操", DefenderFaction: "袁绍"));
        Check(climax.ShouldBroadcast && climax.ArcStage == CommentaryArcStage.Climax,
            "四段弧光阶段 3：Climax 爆发");

        now = now.AddSeconds(10);
        var aftermath = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.March, "官渡",
            AttackerFaction: "曹操"));
        Check(aftermath.ShouldBroadcast && aftermath.ArcStage == CommentaryArcStage.Aftermath && aftermath.IsAfterglow,
            "四段弧光阶段 4：Aftermath 复盘定调");
    }

    private static void BackfireFlagTracker()
    {
        DateTimeOffset now = new(2026, 12, 25, 14, 0, 0, TimeSpan.Zero);
        var director = new CommentaryDirector(clock: () => now);

        // 场景 A：立 Flag 看好守住襄阳，结果襄阳失守 -> 触发打脸反转信号并消费 Flag
        director.RecordFlag("襄阳", CommentaryFlagOutcome.HoldCity, "襄阳城防这么厚，曹操肯定守得住");
        Check(director.ActiveFlags.Count == 1, "立下预判 Flag 后登记在活跃列表");

        var reversed = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.CityCaptured, "襄阳",
            AttackerFaction: "关羽", DefenderFaction: "曹操"));
        Check(reversed.ShouldBroadcast && reversed.BackfireSignal is not null &&
            reversed.BackfireSignal.Contains("打脸反转", StringComparison.Ordinal) &&
            reversed.BackfireSignal.Contains("肯定守得住", StringComparison.Ordinal) &&
            director.ActiveFlags.Count == 0,
            "城池失守触发打脸反转信号并清理已消费 Flag");

        // 场景 B：立 Flag 看好守住樊城，结果攻城陷入胶着（猜中守住）-> 清理 Flag 且不误报打脸
        now = now.AddSeconds(10);
        director.RecordFlag("樊城", CommentaryFlagOutcome.HoldCity, "樊城这波稳守不丢");
        var fulfilled = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.SiegeStalemate, "樊城",
            AttackerFaction: "关羽", DefenderFaction: "曹仁"));
        Check(fulfilled.ShouldBroadcast && fulfilled.BackfireSignal is null && director.ActiveFlags.Count == 0,
            "预判猜中时清理 Flag 且不误报打脸");

        // 猜中清理后，后续城池再失守不会误报已过期 Flag 的打脸
        now = now.AddSeconds(10);
        var laterFall = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.CityCaptured, "樊城",
            AttackerFaction: "关羽", DefenderFaction: "曹仁"));
        Check(laterFall.ShouldBroadcast && laterFall.BackfireSignal is null,
            "已清理的猜中 Flag 不会在后续事件中误报打脸");
    }

    private static void CooldownAndIdleWarmup()
    {
        DateTimeOffset now = new(2026, 12, 25, 15, 0, 0, TimeSpan.Zero);
        var director = new CommentaryDirector(clock: () => now);

        var first = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.Skirmish, "合肥",
            AttackerFaction: "孙权", DefenderFaction: "张辽"), minCooldownSeconds: 10);
        Check(first.ShouldBroadcast, "首次事件正常播报");

        // 冷却期内普通事件被抑制
        now = now.AddSeconds(4);
        var blocked = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.Skirmish, "合肥",
            AttackerFaction: "孙权", DefenderFaction: "张辽"), minCooldownSeconds: 10);
        Check(!blocked.ShouldBroadcast && blocked.SuppressReason.Contains("冷却", StringComparison.Ordinal),
            "冷却期内普通事件受最小冷却秒数门控");

        // 冷却期内 P0 突破冷却
        now = now.AddSeconds(2);
        var bypass = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.OfficerSlain, "合肥",
            AttackerFaction: "张辽", DefenderFaction: "孙权", KeyOfficers: ["太史慈"]), minCooldownSeconds: 10);
        Check(bypass.ShouldBroadcast && bypass.Priority == CommentaryPriority.P0Critical,
            "P0 超级事件突破普通播报冷却");

        // 未达冷场秒数不触发暖场
        now = now.AddSeconds(20);
        Check(director.TryBuildIdleCue(idleWarmupSeconds: 25, gameDate: "215年8月") is null,
            "未超过冷场秒数时不触发冷场暖场");

        // 超过冷场秒数触发冷场盘点
        now = now.AddSeconds(10);
        var idle = director.TryBuildIdleCue(idleWarmupSeconds: 25, gameDate: "215年8月");
        Check(idle is not null && idle.ShouldBroadcast && idle.Priority == CommentaryPriority.P3Background &&
            idle.PrimaryEvent?.Kind == CommentaryEventKind.IdleRecap && idle.PrimaryEvent.GameDate == "215年8月",
            "超过冷场秒数无战事触发冷场盘点");

        // 冷场刚触发后受节流，短时间内不重复触发
        now = now.AddSeconds(10);
        Check(director.TryBuildIdleCue(idleWarmupSeconds: 25, gameDate: "215年8月") is null,
            "冷场暖场触发后受冷场周期节流");
    }

    private static void StylePresetsAndPromptAssembly()
    {
        CommentaryStylePreset[] expectedPresets =
        [
            CommentaryStylePreset.LiziCasual,
            CommentaryStylePreset.LiziNarrative,
            CommentaryStylePreset.Storyteller,
            CommentaryStylePreset.Esports,
            CommentaryStylePreset.Roaster,
            CommentaryStylePreset.Historian
        ];
        Check(CommentaryStyleCatalog.Presets.Count == 6, "内置 6 档真人风格预设");

        var memory = new CommentaryMemory();
        memory.AddRecent("上一句已经播报过曹操出兵了");
        DateTimeOffset now = new(2026, 12, 25, 16, 0, 0, TimeSpan.Zero);
        var director = new CommentaryDirector(memory, () => now);
        var cue = director.Evaluate(new CommentaryEvent(now, CommentaryEventKind.SiegeStart, "洛阳",
            "200年5月", "曹操", "袁绍", ["张辽"], AttackerTroops: 20000, DefenderTroops: 15000));

        foreach (var preset in expectedPresets)
        {
            var info = CommentaryStyleCatalog.Get(preset);
            Check(info.Id == preset && !string.IsNullOrWhiteSpace(info.Name) &&
                !string.IsNullOrWhiteSpace(info.SystemInstruction), $"风格预设 {preset} 定义完整");

            var config = new CommentaryConfig(Style: preset, CustomStylePrompt: "多夸两句骑兵冲锋");
            var prompt = CommentaryPromptBuilder.Build(cue, config, memory);
            Check(prompt.SystemPrompt.Contains(info.SystemInstruction.Trim()[..10], StringComparison.Ordinal) &&
                prompt.SystemPrompt.Contains("多夸两句骑兵冲锋", StringComparison.Ordinal) &&
                prompt.SystemPrompt.Contains("值得一提的是", StringComparison.Ordinal) &&
                prompt.SystemPrompt.Contains("30–70 字", StringComparison.Ordinal),
                $"风格 {preset} 系统提示词包含风格特征、附加自定义词、播音腔红线与短句约束");
            Check(prompt.UserPrompt.Contains("上一句已经播报过曹操出兵了", StringComparison.Ordinal) &&
                prompt.UserPrompt.Contains("洛阳", StringComparison.Ordinal),
                $"风格 {preset} 用户提示词包含焦点战区与最近记忆防复读");
        }
    }

    private static void TextTranslatorAndHistoricalLore()
    {
        // 去数据化人话转译
        Check(CommentaryTextTranslator.DescribeTroopScale(800) == "千把残兵" &&
            CommentaryTextTranslator.DescribeTroopScale(12000) == "一万多精锐" &&
            CommentaryTextTranslator.DescribeTroopScale(80000) == "十万级别压境大军",
            "原始兵力准确转译为直觉量级");
        Check(CommentaryTextTranslator.DescribeLossScale(8000, 10000) == "主力几乎打光" &&
            CommentaryTextTranslator.DescribeLossScale(5000, 10000) == "折损过半、元气大伤",
            "原始战损按比例转译为人话");

        var underdogSiege = new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.CityCaptured, "赤壁",
            AttackerFaction: "孙刘联军", DefenderFaction: "曹操",
            AttackerTroops: 10000, DefenderTroops: 30000, AttackerLosses: 1200, DefenderLosses: 24000);
        Check(CommentaryTextTranslator.IsUnderdogVictory(underdogSiege), "识别以少胜多战局");
        string descUnderdog = CommentaryTextTranslator.DescribeEvent(underdogSiege);
        Check(descUnderdog.Contains("以少胜多", StringComparison.Ordinal) &&
            !descUnderdog.Contains("10000", StringComparison.Ordinal) &&
            !descUnderdog.Contains("30000", StringComparison.Ordinal),
            "事件转译去数据化且突出以少胜多亮点");

        var badSiege = new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.SiegeStalemate, "邺城",
            AttackerFaction: "袁谭", DefenderFaction: "曹操",
            HasSiegeWeapon: false, SupplyCut: true);
        string descBad = CommentaryTextTranslator.DescribeEvent(badSiege);
        Check(descBad.Contains("没带攻城器械", StringComparison.Ordinal) &&
            descBad.Contains("断粮", StringComparison.Ordinal),
            "无攻城器械吐槽与断粮提示正确注入");

        // 历史关系反差梗命中与无关事件不误触
        var toluiToQin = HistoricalLoreCatalog.FindHints(new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.OfficerDefected, "咸阳",
            AttackerFaction: "嬴政", KeyOfficers: ["托雷"]));
        Check(toluiToQin.Any(h => h.Contains("黄金家族", StringComparison.Ordinal) && h.Contains("秦始皇", StringComparison.Ordinal)),
            "托雷投嬴政命中历史反差梗");

        var xiangYuToLiu = HistoricalLoreCatalog.FindHints(new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.OfficerRecruited, "彭城",
            AttackerFaction: "刘邦", KeyOfficers: ["项羽"]));
        Check(xiangYuToLiu.Any(h => h.Contains("项羽", StringComparison.Ordinal) && h.Contains("刘邦", StringComparison.Ordinal)),
            "项羽效忠刘邦命中历史反差梗");

        var hanXinToEastHan = HistoricalLoreCatalog.FindHints(new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.OfficerRecruited, "洛阳",
            AttackerFaction: "东汉", KeyOfficers: ["韩信"]));
        Check(hanXinToEastHan.Any(h => h.Contains("韩信", StringComparison.Ordinal) && h.Contains("大汉", StringComparison.Ordinal)),
            "韩信助东汉命中历史反差梗");

        var dayuSolo = HistoricalLoreCatalog.FindHints(new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.SiegeStart, "江州",
            AttackerFaction: "夏", KeyOfficers: ["大禹"]));
        Check(dayuSolo.Any(h => h.Contains("大禹", StringComparison.Ordinal) && h.Contains("治水", StringComparison.Ordinal)),
            "大禹登场命中单人历史梗");

        var unrelated = HistoricalLoreCatalog.FindHints(new CommentaryEvent(
            DateTimeOffset.UtcNow, CommentaryEventKind.Skirmish, "寿春",
            AttackerFaction: "袁术", DefenderFaction: "陶谦", KeyOfficers: ["纪灵"]));
        Check(unrelated.Count == 0, "无关事件不误触历史反差梗");
    }

    private static void MemoryRingLedgerAndViewerBindings()
    {
        var memory = new CommentaryMemory();
        for (int i = 1; i <= 7; i++)
        {
            memory.AddRecent($"第{i}条解说台词");
        }

        Check(memory.RecentEntries.Count == CommentaryMemory.MaxRecentEntries &&
            memory.RecentEntries[0] == "第3条解说台词" &&
            memory.RecentEntries[^1] == "第7条解说台词",
            "最近 5 条记忆环按 FIFO 窗口淘汰旧记录");

        // 城池易手、久攻不克、断粮惯犯累计标签
        DateTimeOffset now = DateTimeOffset.UtcNow;
        memory.RecordEvent(new CommentaryEvent(now, CommentaryEventKind.CityCaptured, "陈留", AttackerFaction: "曹操", DefenderFaction: "吕布"));
        memory.RecordEvent(new CommentaryEvent(now, CommentaryEventKind.CityCaptured, "陈留", AttackerFaction: "袁绍", DefenderFaction: "曹操"));
        memory.RecordEvent(new CommentaryEvent(now, CommentaryEventKind.SiegeStalemate, "陈留", AttackerFaction: "曹操", DefenderFaction: "袁绍"));
        memory.RecordEvent(new CommentaryEvent(now, CommentaryEventKind.SiegeStalemate, "陈留", AttackerFaction: "曹操", DefenderFaction: "袁绍"));
        memory.RecordEvent(new CommentaryEvent(now, CommentaryEventKind.SupplyCut, "陈留", AttackerFaction: "曹操", KeyOfficers: ["夏侯惇"]));
        memory.RecordEvent(new CommentaryEvent(now, CommentaryEventKind.SupplyCut, "陈留", AttackerFaction: "曹操", KeyOfficers: ["夏侯惇"]));

        var tags = memory.BuildArcTags("陈留", "曹操", "袁绍", ["夏侯惇"]);
        Check(memory.GetCityCaptureCount("陈留") == 2 &&
            tags.Any(t => t.Contains("陈留已是本局第2次易手", StringComparison.Ordinal)),
            "势力账本记录城池多次易手标签");
        Check(tags.Any(t => t.Contains("曹操在陈留已是第2次久攻不下", StringComparison.Ordinal)),
            "势力账本记录久攻不下标签");
        Check(memory.GetSupplyCutCount("夏侯惇") == 2 &&
            tags.Any(t => t.Contains("夏侯惇本局已第2次被断粮", StringComparison.Ordinal)),
            "势力账本记录断粮惯犯标签");

        // 水友本命武将绑定与点名
        memory.SetViewerOfficer("赵云", "常山老哥");
        var match = memory.FindViewerMatch(new CommentaryEvent(now, CommentaryEventKind.Duel, "长坂坡", KeyOfficers: ["赵云"]));
        Check(match == ("常山老哥", "赵云"), "水友本命武将绑定命中点名");
        memory.Reset(keepViewerBindings: true);
        Check(memory.RecentEntries.Count == 0 && memory.TryGetViewerForOfficer("赵云", out string kept) && kept == "常山老哥",
            "重置战局记忆时可保留水友本命绑定");
    }

    private static void OutputSanitizer()
    {
        Check(CommentaryPromptBuilder.SanitizeOutput(null) is null &&
            CommentaryPromptBuilder.SanitizeOutput("   \r\n\t  ") is null,
            "空值与纯空白返回 null");

        string? cleaned = CommentaryPromptBuilder.SanitizeOutput(
            "<think>先分析一下战局</think>\n「值得一提的是，**曹操**这波没带冲车硬撞城墙，兵力白白折损过半！」");
        Check(cleaned == "曹操这波没带冲车硬撞城墙，兵力白白折损过半！",
            "剥离 <think>、Markdown 粗体、首尾引号与播音腔前缀");

        string? multiBanned = CommentaryPromptBuilder.SanitizeOutput("综上所述，与此同时，刘备已经稳稳拿下汉中。");
        Check(multiBanned == "刘备已经稳稳拿下汉中。",
            "连续多个播音腔前缀全部剥离");

        string longText = "曹操率领主力大举压向官渡前线，粮道却被对面轻骑一把抄断。城下将士苦苦硬撑，眼看士气崩盘，援军还在千里之外慢慢吞吞往这边挪动，这波操作简直让人看傻眼了！";
        string? truncated = CommentaryPromptBuilder.SanitizeOutput(longText, maxLength: 55);
        Check(truncated is not null && truncated.Length <= 55 && truncated.EndsWith('。'),
            "超长文本在句末标点自然截断");

        string? unclosedTail = CommentaryPromptBuilder.SanitizeOutput("张辽八百破十万打疯了！<think>接下来思考怎么收尾但被截断");
        Check(unclosedTail == "张辽八百破十万打疯了！", "剥离正文后的未闭合 <think> 截断尾部");
        Check(CommentaryPromptBuilder.SanitizeOutput("<think>全是未闭合的思考文本没有正文") is null,
            "纯未闭合 <think> 截断文本安全返回 null");
    }

    private static void PlaybackQueuePreemptionAndExpiry()
    {
        DateTimeOffset now = new(2026, 12, 25, 17, 0, 0, TimeSpan.Zero);
        var queue = new CommentaryPlaybackQueue(maxCapacity: 3, normalExpiry: TimeSpan.FromSeconds(15), clock: () => now);

        CommentaryPlaybackItem MakeItem(string text, CommentaryPriority priority, bool isIdle = false) =>
            new(new CommentaryUtterance(Guid.NewGuid(), now, text, 50, CommentaryHypeBand.Heated, 1.05,
                "襄阳", priority, isIdle, false), [1, 2, 3], VoiceAudioFormat.Wav, now);

        // 先入队并出队 1 条冷场播报作为当前正在播放项
        Check(!queue.Enqueue(MakeItem("冷场暖场", CommentaryPriority.P3Background, isIdle: true)),
            "空队列入队冷场不触发打断");
        Check(queue.TryDequeue(out var current) && current?.Utterance.IsIdleRecap == true && queue.Current == current,
            "出队冷场项成为 Current");

        // 连续入队 4 条普通/低优消息 -> 上限 3 条淘汰最旧低优项
        queue.Enqueue(MakeItem("普通1", CommentaryPriority.P2Normal));
        queue.Enqueue(MakeItem("背景低优", CommentaryPriority.P3Background));
        queue.Enqueue(MakeItem("重要1", CommentaryPriority.P1Major));
        queue.Enqueue(MakeItem("普通2", CommentaryPriority.P2Normal));
        var pending = queue.SnapshotPending();
        Check(queue.Count == 3 && queue.EvictedCount == 1 &&
            pending.All(item => item.Utterance.Text != "背景低优"),
            "队列上限 3 条时淘汰最旧低优消息");

        // 突发 P0 超级事件 -> 置顶并标记打断当前冷场播报，同时淘汰低优维持上限 3
        bool shouldInterrupt = queue.Enqueue(MakeItem("灭国大事件", CommentaryPriority.P0Critical));
        Check(shouldInterrupt && queue.Count == 3 && queue.SnapshotPending()[0].Utterance.Text == "灭国大事件",
            "P0 超级事件置顶并标记打断当前冷场播报");

        // 暂停时禁止出队，恢复后正常出队
        queue.Pause();
        Check(queue.IsPaused && !queue.TryDequeue(out _), "暂停时 TryDequeue 返回 false");
        queue.Resume();
        Check(!queue.IsPaused, "恢复后 IsPaused 复原");

        // 经过 16 秒后，普通消息超过 15 秒自动过期丢弃，P0 永不过期
        now = now.AddSeconds(16);
        Check(queue.TryDequeue(out var criticalOut) && criticalOut?.Utterance.Text == "灭国大事件",
            "超过 15 秒后 P0 仍可正常出队不被过期丢弃");
        Check(!queue.TryDequeue(out _) && queue.ExpiredCount >= 2,
            "超过 15 秒的普通/重要消息自动过期丢弃");

        // 清空队列与当前项
        queue.Enqueue(MakeItem("待清空项", CommentaryPriority.P1Major));
        queue.Clear();
        Check(queue.Count == 0 && queue.Current is null, "Clear 清空待播队列与 Current 状态");

        queue.Enqueue(MakeItem("旧会话播放项", CommentaryPriority.P1Major));
        Check(queue.TryDequeue(out var oldItem) && oldItem is not null, "旧会话条目出队");
        queue.Clear();
        queue.Enqueue(MakeItem("新会话播放项", CommentaryPriority.P1Major));
        Check(queue.TryDequeue(out var newItem) && newItem is not null, "新会话条目出队");
        queue.MarkCompleted(oldItem!);
        Check(ReferenceEquals(queue.Current, newItem), "旧条目完成通知保留当前新条目");
        queue.MarkCompleted(newItem!);
        Check(queue.Current is null, "新条目完成通知清除自己的当前状态");
    }

    private static async Task SessionEndToEndPipelineAsync()
    {
        DateTimeOffset now = new(2026, 12, 25, 18, 0, 0, TimeSpan.Zero);
        Guid textId = Guid.NewGuid();
        Guid voiceId = Guid.NewGuid();
        var textProfile = new ModelProfile(textId, "合成文本", ModelProvider.OpenAI, "https://api.openai.com/v1", "gpt-4o-mini", true);
        var voiceProfile = new ModelProfile(voiceId, "合成语音", ModelProvider.Custom, "https://api.openai.com/v1", "gpt-4o-mini-tts", true,
            ModelProfileKind.Voice, new VoiceProfileOptions(VoiceProvider.OpenAI, "alloy", 1.0, VoiceAudioFormat.Wav));

        var store = new InMemoryModelStore(textProfile, voiceProfile);
        var protector = new EchoKeyProtector();
        var catalog = new StubCatalogClient("<think>分析</think>值得一提的是，**关羽**大军直扑襄阳，城头曹军慌了神！");
        var voiceClient = new StubVoiceClient([0x52, 0x49, 0x46, 0x46]);
        var models = new ModelConnectionService(store, protector, catalog, voiceClient);

        var timeline = new List<string>();
        var firstPlaybackDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var player = new StubAudioPlayer(timeline, onPlayed: () => firstPlaybackDone.TrySetResult());
        var subtitle = new StubSubtitleSink(timeline);

        using var session = new CommentarySession(models, player, subtitle, clock: () => now);
        session.UpdateConfig(new CommentaryConfig(
            Style: CommentaryStylePreset.LiziCasual,
            MinCooldownSeconds: 0,
            TextModelProfileId: textId,
            VoiceModelProfileId: voiceId,
            SubtitleOnly: false,
            Volume: 80,
            SyncOverlaySubtitle: true));
        session.Start();
        Check(session.IsRunning, "CommentarySession 启动后 IsRunning 为 true");

        // 1. 完整闭环：Event -> Director -> LLM -> Sanitize -> TTS -> Queue -> 字幕先于音频同步起播
        var utterance = await session.SubmitEventAsync(new CommentaryEvent(
            now, CommentaryEventKind.SiegeStart, "襄阳", "219年7月", "刘备", "曹操", ["关羽"]));
        Check(utterance is not null && utterance.Text == "关羽大军直扑襄阳，城头曹军慌了神！",
            "会话闭环完成生成与清洗（剥离思考标签/播音腔/Markdown）");
        await firstPlaybackDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(catalog.Calls == 1 && catalog.PlainTextCalls == 1 && catalog.DetailedCalls == 0 &&
            voiceClient.Calls == 1 && player.PlayCount == 1 && player.LastVolume == 80,
            "正常语音模式调用纯文本 LLM、TTS 并纯内存播放音频");
        int subIndex = timeline.IndexOf("subtitle:关羽大军直扑襄阳，城头曹军慌了神！");
        int playIndex = timeline.IndexOf("audio:play");
        Check(subIndex >= 0 && playIndex > subIndex, "音画同步：起播瞬间先推送字幕再播放音频");

        // 2. 仅字幕模式不调用 TTS 且不调用音频播放器
        var subOnlyDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.UtterancePublished += _ => subOnlyDone.TrySetResult();
        session.UpdateConfig(session.Config with { SubtitleOnly = true });
        now = now.AddSeconds(10);
        var subOnlyUtterance = await session.SubmitEventAsync(new CommentaryEvent(
            now, CommentaryEventKind.Skirmish, "襄阳", "219年8月", "刘备", "曹操", ["张飞"]));
        Check(subOnlyUtterance is not null, "仅字幕模式正常产出解说词");
        await subOnlyDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(voiceClient.Calls == 1 && player.PlayCount == 1 && subtitle.Lines.Count >= 2,
            "仅字幕模式不调用 TTS 也不播放音频，直接推送字幕");

        // 3. 手动试听 PreviewSampleAsync
        session.UpdateConfig(session.Config with { SubtitleOnly = false });
        var preview = await session.PreviewSampleAsync();
        Check(preview is not null && voiceClient.Calls == 2 && player.PlayCount == 2,
            "手动试听 PreviewSampleAsync 完成文本、TTS 与纯内存播放");
        Check(catalog.PlainTextCalls == 3 && catalog.DetailedCalls == 0,
            "手动试听 PreviewSampleAsync 走纯文本生成入口，不走 JSON 路径");

        // 4. 暂停/恢复/跳过/清空与 Dispose 清理
        session.Pause();
        Check(session.IsPaused, "Pause 设置暂停状态");
        session.Resume();
        Check(!session.IsPaused, "Resume 恢复播放状态");
        session.SkipCurrent();
        session.ClearQueue();
        Check(session.PendingCount == 0 && subtitle.ClearCount >= 1, "ClearQueue 清空队列与字幕");

        session.Dispose();
        Check(!session.IsRunning && player.Disposed, "Dispose 停止会话并释放音频播放器资源");
        Check(await session.PreviewSampleAsync() is null, "已释放会话拒绝后续试听请求");
    }

    private static async Task SessionRestartsAfterPauseAsync()
    {
        using var session = CreatePlaybackSession(new StubAudioPlayer([]), subtitleOnly: true);
        var published = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.UtterancePublished += _ => published.TrySetResult();

        session.Start();
        session.Pause();
        Check(session.IsRunning && session.IsPaused, "停止前会话处于暂停状态");
        Check(session.TryStart(out string error) && error.Length == 0 && session.IsPaused,
            "暂停中的同次会话重复启动应保留暂停状态");
        session.Stop();
        session.Start();

        Check(session.IsRunning && !session.IsPaused, "暂停后停止再启动应恢复可播状态");
        Check(await session.SubmitEventAsync(PlaybackEvent()) is not null, "新会话可生成播报");
        await published.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private enum PlaybackInterruption
    {
        Exception,
        Diagnostic,
        Skip
    }

    private static async Task SessionContinuesAfterPlaybackInterruptionAsync(PlaybackInterruption interruption)
    {
        const string rawDiagnostic = "fixture-private-player-diagnostic";
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstPlayback = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPlayed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var diagnostic = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var player = new StubAudioPlayer([], play: (playCount, token) =>
        {
            if (playCount == 1)
            {
                firstStarted.TrySetResult();
                return firstPlayback.Task.WaitAsync(token);
            }

            secondPlayed.TrySetResult();
            return Task.CompletedTask;
        });
        using var session = CreatePlaybackSession(player);
        session.DiagnosticRaised += message => diagnostic.TrySetResult(message);
        session.Start();
        Check(await session.SubmitEventAsync(PlaybackEvent()) is not null, "第一条音频进入会话");
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Check(await session.SubmitEventAsync(PlaybackEvent()) is not null, "第一条播放时后续条目进入队列");
        }
        finally
        {
            switch (interruption)
            {
                case PlaybackInterruption.Exception:
                    firstPlayback.TrySetException(new InvalidOperationException("合成音频播放错误"));
                    break;
                case PlaybackInterruption.Diagnostic:
                    player.LastDiagnostic = rawDiagnostic;
                    firstPlayback.TrySetResult();
                    break;
                case PlaybackInterruption.Skip:
                    session.SkipCurrent();
                    break;
            }
        }

        try
        {
            await secondPlayed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            throw new InvalidOperationException(
                $"首条音频中断后后续条目未播放（会话运行={session.IsRunning}，待播={session.PendingCount}，已报诊断={diagnostic.Task.IsCompleted}）");
        }

        Check(session.IsRunning && !session.IsPaused, "首条播报中断后会话仍可用");
        if (interruption == PlaybackInterruption.Skip)
        {
            Check(!diagnostic.Task.IsCompleted && !firstPlayback.Task.IsCompleted,
                "跳过取消首条进行中的音频且不报告播放故障");
            return;
        }

        string message = await diagnostic.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(message.Contains("音频播放失败", StringComparison.Ordinal) &&
            !message.Contains(rawDiagnostic, StringComparison.Ordinal), "播放器失败向会话发布脱敏诊断");
    }

    private static CommentarySession CreatePlaybackSession(ICommentaryAudioPlayer player, bool subtitleOnly = false)
    {
        var text = new ModelProfile(Guid.NewGuid(), "合成文本", ModelProvider.OpenAI,
            "https://api.openai.com/v1", "gpt-4o-mini", true);
        var voice = new ModelProfile(Guid.NewGuid(), "合成语音", ModelProvider.Custom,
            "https://api.openai.com/v1", "gpt-4o-mini-tts", true, ModelProfileKind.Voice,
            new VoiceProfileOptions(VoiceProvider.OpenAI, "alloy", 1.0, VoiceAudioFormat.Wav));
        var models = new ModelConnectionService(new InMemoryModelStore(text, voice), new EchoKeyProtector(),
            new StubCatalogClient("襄阳前线战况紧张。"), new StubVoiceClient([0x52, 0x49, 0x46, 0x46]));
        var session = new CommentarySession(models, player, clock: () => PlaybackEvent().Timestamp);
        session.UpdateConfig(new CommentaryConfig(MinCooldownSeconds: 0, TextModelProfileId: text.Id,
            VoiceModelProfileId: voice.Id, SubtitleOnly: subtitleOnly));
        return session;
    }

    private static CommentaryEvent PlaybackEvent() => new(
        new DateTimeOffset(2026, 12, 25, 18, 0, 0, TimeSpan.Zero),
        CommentaryEventKind.SiegeStart, "襄阳", "219年7月", "刘备", "曹操", ["关羽"]);

    private static async Task PlainTextGenerationAndHttpDiagnosticsAsync()
    {
        DateTimeOffset now = new(2026, 12, 25, 21, 0, 0, TimeSpan.Zero);
        Guid textId = Guid.NewGuid();
        const string serverText = "合成服务端原文-fixture-should-not-leak";
        var textProfile = new ModelProfile(textId, "合成 DeepSeek 文本", ModelProvider.DeepSeek,
            "https://api.deepseek.com", "deepseek-flash", true);
        var catalog = new StubCatalogClient("正常回复不应被使用")
        {
            PlainTextResult = new ModelGenerationResult(null, serverText, 400, null,
                TimeSpan.FromMilliseconds(1), ModelGenerationFailure.Http)
        };
        var models = new ModelConnectionService(new InMemoryModelStore(textProfile), new EchoKeyProtector(),
            catalog, new StubVoiceClient([1, 2, 3, 4]));
        var timeline = new List<string>();
        var player = new StubAudioPlayer(timeline);
        var subtitle = new StubSubtitleSink(timeline);
        using var session = new CommentarySession(models, player, subtitle, clock: () => now);
        session.UpdateConfig(new CommentaryConfig(MinCooldownSeconds: 0, TextModelProfileId: textId, SubtitleOnly: true));
        var diagnostics = new List<string>();
        session.DiagnosticRaised += message => diagnostics.Add(message);
        session.Start();

        var skipped = await session.SubmitEventAsync(new CommentaryEvent(
            now, CommentaryEventKind.FactionEliminated, "建业", AttackerFaction: "曹操", DefenderFaction: "孙权", IsCapital: true));
        Check(skipped is null && catalog.PlainTextCalls == 1 && catalog.DetailedCalls == 0,
            "HTTP 400 时 SubmitEventAsync 走纯文本入口、跳过本轮且不触发 JSON 路径");
        string? submissionDiagnostic = diagnostics.FirstOrDefault(message =>
            message.Contains("解说文本生成失败", StringComparison.Ordinal));
        Check(submissionDiagnostic is not null &&
            submissionDiagnostic.Contains("HTTP 400", StringComparison.Ordinal) &&
            !submissionDiagnostic.Contains("（Http）", StringComparison.Ordinal) &&
            !submissionDiagnostic.Contains("fixture-secret", StringComparison.Ordinal) &&
            !submissionDiagnostic.Contains(serverText, StringComparison.Ordinal),
            "解说文本生成失败诊断展示 HTTP 400 具体状态码，且不含旧版 Http 占位、合成密钥或服务端原文");

        diagnostics.Clear();
        var preview = await session.PreviewSampleAsync();
        Check(preview is not null && preview.Text.Length > 0 && catalog.PlainTextCalls == 2 && catalog.DetailedCalls == 0 &&
            diagnostics.Any(message => message.Contains("试听文本生成降级", StringComparison.Ordinal) &&
                message.Contains("HTTP 400", StringComparison.Ordinal) &&
                !message.Contains(serverText, StringComparison.Ordinal)),
            "试听纯文本生成失败时降级为示例台词并展示 HTTP 400，不泄露服务端原文");

        foreach (int status in new[] { 401, 402, 403, 404, 429 })
        {
            catalog.PlainTextResult = new ModelGenerationResult(null, serverText, status, null,
                TimeSpan.FromMilliseconds(1), ModelGenerationFailure.Http);
            diagnostics.Clear();
            var fallback = await session.PreviewSampleAsync();
            Check(fallback is not null && fallback.Text.Length > 0 &&
                diagnostics.Any(message => message.Contains($"HTTP {status}", StringComparison.Ordinal) &&
                    !message.Contains("（Http）", StringComparison.Ordinal) &&
                    !message.Contains("fixture-secret", StringComparison.Ordinal) &&
                    !message.Contains(serverText, StringComparison.Ordinal)),
                $"HTTP {status} 失败诊断展示具体状态码并保持脱敏");
        }
    }

    private static void SettingsStorePersistenceAndProtection()
    {
        string fixtureRoot = CreateFixtureRoot();
        try
        {
            var store = new CommentarySettingsStore(fixtureRoot);
            string path = Path.Combine(fixtureRoot, "features", "commentary", "settings.json");

            // 首次缺文件返回默认 LiziCasual 且不写盘
            var defaults = store.Load();
            Check(defaults.Style == CommentaryStylePreset.LiziCasual && defaults.MinCooldownSeconds == 8 &&
                defaults.IdleWarmupSeconds == 25 && defaults.Volume == 85 && !File.Exists(path),
                "首次缺配置文件返回默认 LiziCasual 且不创建文件");

            // 保存与回读
            Guid textId = Guid.NewGuid();
            Guid voiceId = Guid.NewGuid();
            var custom = new CommentaryConfig(
                Style: CommentaryStylePreset.Storyteller,
                CustomStylePrompt: "多拍醒木",
                MinCooldownSeconds: 12,
                IdleWarmupSeconds: 40,
                TextModelProfileId: textId,
                VoiceModelProfileId: voiceId,
                SubtitleOnly: true,
                Volume: 65,
                SyncOverlaySubtitle: false);
            store.Save(custom);
            Check(store.Load() == custom, "保存 AI 解说设置后完整回读一致");

            // 保留未知 JSON 字段
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            node["futureCommentaryFlag"] = "keep-me";
            File.WriteAllText(path, node.ToJsonString());
            store.Save(custom with { Volume = 70 });
            var updated = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Check(updated["futureCommentaryFlag"]?.GetValue<string>() == "keep-me" && store.Load().Volume == 70,
                "保存设置保留未知 JSON 字段");

            // 损坏 JSON 或非对象根节点抛错并拒绝静默覆盖，原文件逐字节保留
            foreach (string badDoc in new[] { "{", "[]" })
            {
                File.WriteAllText(path, badDoc);
                bool loadRejected = false;
                try { store.Load(); }
                catch (InvalidDataException) { loadRejected = true; }
                bool saveRejected = false;
                try { store.Save(custom); }
                catch (InvalidDataException) { saveRejected = true; }
                Check(loadRejected && saveRejected && File.ReadAllText(path) == badDoc,
                    $"损坏 JSON 或非对象根节点 {badDoc} 拒绝读取与静默覆盖且按字节保留");
            }

            // 字段越界或非法枚举值在读取时抛错并保持原文件不变
            foreach (string badFieldDoc in new[] { "{\"volume\":999}", "{\"style\":\"InvalidStyle\"}" })
            {
                File.WriteAllText(path, badFieldDoc);
                bool loadRejected = false;
                try { store.Load(); }
                catch (InvalidDataException) { loadRejected = true; }
                Check(loadRejected && File.ReadAllText(path) == badFieldDoc,
                    $"无效字段配置 {badFieldDoc} 拒绝读取且原文件按字节保留");
            }
        }
        finally
        {
            RemoveDirectorySafe(fixtureRoot);
        }
    }

    private static void ViewModelLogAndGuard()
    {
        var store = new StubSettingsStore();
        var vm = new CommentaryViewModel(store);

        // 正常读取与保存
        Check(vm.TryLoadSettings(out _) && !vm.SettingsLoadFailed && vm.Config.Style == CommentaryStylePreset.LiziCasual,
            "ViewModel 正常载入默认配置");
        var updated = vm.Config with { Style = CommentaryStylePreset.Roaster, Volume = 72 };
        Check(vm.TrySaveSettings(updated, out _) && vm.Config == updated && store.Saved == updated,
            "ViewModel 正常保存配置");

        // 损坏读取后启用写保护，阻止保存覆盖原文件
        store.ThrowOnLoad = true;
        Check(!vm.TryLoadSettings(out _) && vm.SettingsLoadFailed, "ViewModel 读取损坏文件标记 SettingsLoadFailed");
        Check(!vm.TrySaveSettings(updated with { Volume = 50 }, out string guardMsg) &&
            guardMsg.Contains("阻止保存", StringComparison.Ordinal) && store.Saved == updated,
            "ViewModel 损坏写保护阻止覆盖原文件");

        // 台词日志上限 200 条
        DateTimeOffset now = DateTimeOffset.UtcNow;
        for (int i = 1; i <= 215; i++)
        {
            vm.AppendUtterance(new CommentaryUtterance(Guid.NewGuid(), now.AddSeconds(i), $"台词{i}",
                60, CommentaryHypeBand.Heated, 1.05, "许昌", CommentaryPriority.P2Normal, false, false));
        }

        Check(vm.Logs.Count == CommentaryViewModel.MaxLogEntries && vm.Logs[0].Text == "台词215" &&
            vm.Logs[^1].Text == "台词16",
            "ViewModel 台词日志上限 200 条且保留最新记录");

        // 燃值状态与日志行格式化
        Check(CommentaryViewModel.DescribeHypeBand(CommentaryHypeBand.Calm) == "蓄力铺垫" &&
            CommentaryViewModel.DescribeHypeBand(CommentaryHypeBand.Heated) == "白热交锋" &&
            CommentaryViewModel.DescribeHypeBand(CommentaryHypeBand.Nuclear) == "核爆高潮",
            "ViewModel 燃值档位中文格式化正确");
        Check(vm.Logs[0].DisplayLine.Contains("许昌", StringComparison.Ordinal) &&
            vm.Logs[0].DisplayLine.Contains("燃60", StringComparison.Ordinal),
            "ViewModel 台词日志 DisplayLine 包含战区与燃值");
    }

    private static void PageCatalogRegistration()
    {
        var domainAsm = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => a.GetName().Name == "Kanhai.Domain")
            ?? System.Reflection.Assembly.Load("Kanhai.Domain");
        var catalogType = domainAsm.GetType("LiKanhaiTools.PageCatalog")
            ?? throw new InvalidOperationException("找不到 PageCatalog 类型");
        var allProp = catalogType.GetProperty("All", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            ?? throw new InvalidOperationException("找不到 PageCatalog.All 属性");
        var pages = ((System.Collections.IEnumerable)allProp.GetValue(null)!).Cast<object>().ToArray();
        string TitleOf(object page) => (string)page.GetType().GetProperty("Title")!.GetValue(page)!;

        Check(pages.Length == 14, "PageCatalog 共注册 14 个页面");
        Check(TitleOf(pages[13]) == "看海助手" && TitleOf(pages[12]) == "AI 解说" && TitleOf(pages[11]) == "模型接入" &&
            TitleOf(pages[0]) == "游戏主程序",
            "PageCatalog 保留原有顺序并在索引 13 注册「看海助手」");
    }

    private static void LiveTacticalTranslatorRules()
    {
        Check(LiveTacticalTranslator.IsSiegeWeaponFormation(7) &&
            LiveTacticalTranslator.IsSiegeWeaponFormation(8) &&
            LiveTacticalTranslator.IsSiegeWeaponFormation(9) &&
            !LiveTacticalTranslator.IsSiegeWeaponFormation(0) &&
            !LiveTacticalTranslator.IsSiegeWeaponFormation(1),
            "攻城器械阵型 7/8/9 判定准确");

        var translator = new LiveTacticalTranslator();
        DateTimeOffset t0 = new(2026, 12, 25, 19, 0, 0, TimeSpan.Zero);
        var cityNames = new Dictionary<int, string> { [1] = "襄阳", [2] = "江陵", [3] = "洛阳" };
        var forces = new ForceRosterRecord[]
        {
            new(1, "刘备", 0x357800, 101),
            new(2, "曹操", 0x2222E9, 201),
            new(3, "孙权", 0xCA0032, 301)
        };
        var personNames = new Dictionary<int, string>
        {
            [101] = "刘备", [102] = "关羽", [103] = "张飞", [201] = "曹操", [202] = "曹仁", [301] = "孙权"
        };
        var people = new Dictionary<int, PersonSnapshot>
        {
            [101] = new(1, 0), [102] = new(1, 0), [103] = new(1, 0),
            [201] = new(2, 0), [202] = new(2, 0), [301] = new(3, 0)
        };
        var baseCities = new Dictionary<int, int> { [1] = 2, [2] = 3, [3] = 2 };
        var baseFootholds = new RawFootholdEvidence[]
        {
            new(1, false, 2, 202, 15000, 1000, Array.Empty<byte>()),
            new(2, false, 3, 301, 10000, 1000, Array.Empty<byte>()),
            new(3, false, 2, 201, 20000, 1000, Array.Empty<byte>())
        };

        CaptureEvidenceFrame MakeEvidence(DateTimeOffset at, IReadOnlyList<RawUnitRecord>? units = null,
            IReadOnlyList<RawDamageEvent>? damages = null) =>
            new(at, cityNames, units ?? Array.Empty<RawUnitRecord>(), baseFootholds,
                Array.Empty<UnitObservationRecord>(), damages ?? Array.Empty<RawDamageEvent>(),
                Array.Empty<SiegeDamageRecord>(), forces, Array.Empty<GateHitRecord>(),
                UnitsValid: units is not null, FootholdsValid: true, DamageValid: damages is not null);

        // 1. 首帧建立基线不误报
        var baselineOut = translator.ProcessFrame(t0, MakeEvidence(t0), new GameSnapshot(baseCities, people),
            personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(baselineOut.Count == 0, "首帧建立基线不误报事件");

        // 2. 敌对出征/攻城压境：带攻城器械(8) vs 不带攻城器械(1)，及 45 秒去重
        var unitWithSiege = new RawUnitRecord(0, 102, 0, 1, "city", null, Array.Empty<byte>(), Troops: 12000, LandFormation: 8, Morale: 100);
        var unitNoSiege = new RawUnitRecord(1, 103, 0, 1, "city", null, Array.Empty<byte>(), Troops: 8000, LandFormation: 1, Morale: 95);
        DateTimeOffset t1 = t0.AddSeconds(5);
        var marchEvents = translator.ProcessFrame(t1, MakeEvidence(t1, units: [unitWithSiege, unitNoSiege]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(marchEvents.Count == 2 &&
            marchEvents.Any(e => e.Kind == CommentaryEventKind.SiegeStart && e.HasSiegeWeapon && e.Officers.Contains("关羽")) &&
            marchEvents.Any(e => e.Kind == CommentaryEventKind.SiegeStart && !e.HasSiegeWeapon && e.Officers.Contains("张飞")),
            "敌对攻城压境区分带攻城器械(7/8/9)与不带攻城器械");

        DateTimeOffset t2 = t1.AddSeconds(20);
        var deduped = translator.ProcessFrame(t2, MakeEvidence(t2, units: [unitWithSiege, unitNoSiege]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(deduped.Count == 0, "45 秒内同主将同城去重不重复播报");

        DateTimeOffset t3 = t1.AddSeconds(46);
        var afterDedupe = translator.ProcessFrame(t3, MakeEvidence(t3, units: [unitWithSiege]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(afterDedupe.Count == 1 && afterDedupe[0].Officers.Contains("关羽"),
            "超过 45 秒后同主将同城可再次触发");

        // 3. 实时伤害环聚合（累计 >= 800 触发，12 秒冷却防刷屏）
        DateTimeOffset t4 = t3.AddSeconds(5);
        var smallHit = translator.ProcessFrame(t4, MakeEvidence(t4, damages: [new RawDamageEvent(1, "unit", 1, 202, 300, 102, 1, 0)]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(smallHit.Count == 0, "单次小额伤害未达 800 门槛不触发");

        DateTimeOffset t5 = t4.AddSeconds(2);
        var reachedThreshold = translator.ProcessFrame(t5, MakeEvidence(t5, damages: [new RawDamageEvent(2, "unit", 1, 202, 600, 102, 1, 0)]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(reachedThreshold.Count == 1 && reachedThreshold[0].Kind == CommentaryEventKind.Skirmish &&
            reachedThreshold[0].Region == "襄阳" && reachedThreshold[0].DefenderLosses == 900,
            "实时伤害环累计兵损 >= 800 触发交战事件");

        DateTimeOffset t6 = t5.AddSeconds(5);
        var cooledDown = translator.ProcessFrame(t6, MakeEvidence(t6, damages: [new RawDamageEvent(3, "unit", 1, 202, 1000, 102, 1, 0)]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(cooledDown.Count == 0, "伤害聚合 12 秒冷却期内抑制防刷屏");

        DateTimeOffset t7 = t5.AddSeconds(13);
        var afterCooldown = translator.ProcessFrame(t7, MakeEvidence(t7, damages: [new RawDamageEvent(4, "unit", 1, 202, 200, 102, 1, 0)]),
            new GameSnapshot(baseCities, people), personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(afterCooldown.Count == 1 && afterCooldown[0].DefenderLosses == 1200,
            "超过 12 秒冷却后重新聚合上报实时伤害");

        // 4. 实时日志解析（断粮、占府涂色、单挑、阵斩、俘虏）
        DateTimeOffset t8 = t7.AddSeconds(2);
        var logs = new DecodedGameLog[]
        {
            new(1, "关羽部队在襄阳陷入断粮", "", ""),
            new(2, "张飞部队压制襄阳城郊府", "", ""),
            new(3, "关羽与曹仁在襄阳展开单挑", "", ""),
            new(4, "关羽在襄阳阵斩敌将", "", ""),
            new(5, "张飞在襄阳生擒曹仁", "", "")
        };
        var logEvents = translator.ProcessFrame(t8, MakeEvidence(t8), new GameSnapshot(baseCities, people),
            personNames, logs, isSaveBoundary: false);
        Check(logEvents.Any(e => e.Kind == CommentaryEventKind.SupplyCut && e.SupplyCut && e.Region == "襄阳"),
            "实时日志解析断粮 -> SupplyCut");
        Check(logEvents.Any(e => e.Kind == CommentaryEventKind.March && e.Detail.Contains("占府涂色", StringComparison.Ordinal)),
            "实时日志解析占府涂色 -> 带详情事件");
        Check(logEvents.Any(e => e.Kind == CommentaryEventKind.Duel && e.Region == "襄阳"),
            "实时日志解析单挑 -> Duel");
        Check(logEvents.Any(e => e.Kind == CommentaryEventKind.OfficerSlain && e.Region == "襄阳"),
            "实时日志解析阵斩 -> OfficerSlain");
        Check(logEvents.Any(e => e.Kind == CommentaryEventKind.OfficerCaptured && e.Region == "襄阳"),
            "实时日志解析俘虏 -> OfficerCaptured");

        // 5. 城池易主 -> CityCaptured，末城失守 -> FactionEliminated (P0)
        DateTimeOffset t9 = t8.AddSeconds(2);
        var capturedXiangyang = new Dictionary<int, int> { [1] = 1, [2] = 3, [3] = 2 };
        var cityEvents = translator.ProcessFrame(t9, MakeEvidence(t9), new GameSnapshot(capturedXiangyang, people),
            personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(cityEvents.Count == 1 && cityEvents[0].Kind == CommentaryEventKind.CityCaptured &&
            !cityEvents[0].IsCapital && cityEvents[0].Region == "襄阳",
            "非末城易主生成普通 CityCaptured");

        DateTimeOffset t10 = t9.AddSeconds(2);
        var eliminatedSun = new Dictionary<int, int> { [1] = 1, [2] = 1, [3] = 2 };
        var elimEvents = translator.ProcessFrame(t10, MakeEvidence(t10), new GameSnapshot(eliminatedSun, people),
            personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: false);
        Check(elimEvents.Count == 2 &&
            elimEvents.Any(e => e.Kind == CommentaryEventKind.CityCaptured && e.IsCapital && e.Region == "江陵") &&
            elimEvents.Any(e => e.Kind == CommentaryEventKind.FactionEliminated && e.DefenderFaction == "孙权"),
            "末城失守生成 CityCaptured(IsCapital) 与 FactionEliminated");

        // 6. BuildWorldRecapSummary 输出领先势力城数与热点战区
        string recap = translator.BuildWorldRecapSummary();
        Check(recap.Contains("刘备（2城）", StringComparison.Ordinal) &&
            recap.Contains("曹操（1城）", StringComparison.Ordinal) &&
            recap.Contains("襄阳", StringComparison.Ordinal),
            "BuildWorldRecapSummary 输出领先势力城数与热点战区");

        // 7. 读档边界自动重置不误报
        DateTimeOffset t11 = t10.AddSeconds(2);
        var saveReloaded = translator.ProcessFrame(t11, MakeEvidence(t11), new GameSnapshot(baseCities, people),
            personNames, Array.Empty<DecodedGameLog>(), isSaveBoundary: true);
        Check(saveReloaded.Count == 0, "读档边界自动重置基线且不误报城陷/灭国");
    }

    private static async Task SessionLiveFeedGatingAsync()
    {
        DateTimeOffset now = new(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);
        Guid textId = Guid.NewGuid();
        var textProfile = new ModelProfile(textId, "合成文本", ModelProvider.OpenAI, "https://api.openai.com/v1", "gpt-4o-mini", true);
        var models = new ModelConnectionService(new InMemoryModelStore(textProfile), new EchoKeyProtector(),
            new StubCatalogClient("江陵城头火光冲天，孙权末城彻底失守！"), new StubVoiceClient([1, 2, 3, 4]));

        var timeline = new List<string>();
        var player = new StubAudioPlayer(timeline);
        var subtitle = new StubSubtitleSink(timeline);
        var feed = new StubLiveFeed(new CommentaryFeedState(false, "战绩监控未开启"));
        using var session = new CommentarySession(models, player, subtitle, clock: () => now, liveFeed: feed);
        session.UpdateConfig(new CommentaryConfig(MinCooldownSeconds: 0, TextModelProfileId: textId, SubtitleOnly: true));

        // 1. 战绩监控未开启时 TryStart 拒绝启动并给出明确提示
        Check(!session.TryStart(out string blockedReason) &&
            blockedReason.Contains("战绩监控", StringComparison.Ordinal) &&
            !session.IsRunning && feed.StartCalls == 0,
            "战绩监控未开启时 TryStart 返回 false 并提示先开启采集");

        // 2. 战绩监控可用时 TryStart 成功，推送实时事件自动触发解说播报
        feed.SetState(new CommentaryFeedState(true, "战绩监控采集中"));
        Check(session.TryStart(out string okErr) && okErr.Length == 0 &&
            session.IsRunning && feed.StartCalls == 1,
            "战绩监控可用时 TryStart 成功并开始监听");

        var published = new TaskCompletionSource<CommentaryUtterance>(TaskCreationOptions.RunContinuationsAsynchronously);
        session.UtterancePublished += u => published.TrySetResult(u);
        feed.RaiseEvent(new CommentaryEvent(now, CommentaryEventKind.FactionEliminated, "江陵",
            AttackerFaction: "刘备", DefenderFaction: "孙权", IsCapital: true));
        var spoken = await published.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Check(spoken.Text.Contains("江陵", StringComparison.Ordinal) && subtitle.Lines.Count >= 1,
            "实时态势总线推送事件自动触发解说播报与字幕推送");

        // 3. 运行期间战绩监控停止 -> 自动 Stop() 并触发诊断通知
        var diagnostics = new List<string>();
        session.DiagnosticRaised += msg => diagnostics.Add(msg);
        feed.SetState(new CommentaryFeedState(false, "战绩监控已停止"));
        Check(!session.IsRunning && feed.StopCalls >= 1 &&
            diagnostics.Any(d => d.Contains("战绩监控", StringComparison.Ordinal) && d.Contains("自动停止", StringComparison.Ordinal)),
            "运行期间战绩监控断线/停止自动 Stop 并触发诊断通知");
    }

    private static string CreateFixtureRoot()
    {
        var build = new DirectoryInfo(AppContext.BaseDirectory);
        var checks = build.Parent?.Parent?.Parent;
        string parent = checks?.Name == "checks"
            ? Path.Combine(checks.FullName, "fixtures")
            : Path.GetTempPath();
        string root = Path.Combine(parent, $"commentary-contracts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static void RemoveDirectorySafe(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        var info = new DirectoryInfo(path);
        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("Refuse to remove a reparse point.");
        }

        Directory.Delete(path, recursive: true);
    }

    private static void Check(bool condition, string label)
    {
        if (!condition)
        {
            throw new InvalidOperationException(label);
        }

        _checks++;
    }

    private sealed class InMemoryModelStore(params ModelProfile[] profiles) : IModelProfileStore
    {
        private readonly ModelProfileStoreSnapshot _snapshot = new(
            1,
            profiles.FirstOrDefault(p => p.Kind == ModelProfileKind.Text)?.Id,
            Array.AsReadOnly(profiles.Select(p => new StoredModelProfile(p, p.HasKey ? "fixture-secret" : null)).ToArray()),
            profiles.FirstOrDefault(p => p.Kind == ModelProfileKind.Voice)?.Id);

        public Task<ModelProfileStoreSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(_snapshot);
        public Task<ModelProfileStoreSnapshot> UpdateAsync(long expectedRevision,
            Func<ModelProfileStoreSnapshot, ModelProfileStoreSnapshot> change, CancellationToken token) =>
            throw new NotSupportedException();
    }

    private sealed class EchoKeyProtector : IModelKeyProtector
    {
        public string Protect(ModelProfile profile, string key) => key;
        public string Unprotect(ModelProfile profile, string protectedKey) => protectedKey;
    }

    private sealed class StubCatalogClient(string reply) : IModelCatalogClient
    {
        public int Calls => DetailedCalls + PlainTextCalls;
        public int DetailedCalls { get; private set; }
        public int PlainTextCalls { get; private set; }
        public ModelGenerationResult? PlainTextResult { get; set; }

        public Task<ModelListResult> ListAsync(ModelProfile profile, string? key, CancellationToken token) =>
            Task.FromResult(new ModelListResult(true, "ok", ["gpt-4o-mini"]));

        public Task<ModelGenerationResult> GenerateDetailedAsync(ModelProfile profile, string? key, string system,
            string prompt, CancellationToken token)
        {
            DetailedCalls++;
            return Task.FromResult(new ModelGenerationResult(reply, null, 200, "stop", TimeSpan.FromMilliseconds(5),
                ModelGenerationFailure.None));
        }

        public Task<ModelGenerationResult> GeneratePlainTextDetailedAsync(ModelProfile profile, string? key,
            string system, string prompt, CancellationToken token)
        {
            PlainTextCalls++;
            return Task.FromResult(PlainTextResult ?? new ModelGenerationResult(reply, null, 200, "stop",
                TimeSpan.FromMilliseconds(5), ModelGenerationFailure.None));
        }
    }

    private sealed class StubVoiceClient(byte[] audio) : IVoiceSynthesisClient
    {
        public int Calls { get; private set; }
        public Task<VoiceSynthesisResult> SynthesizeAsync(ModelProfile profile, string? key,
            VoiceSynthesisRequest request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new VoiceSynthesisResult(true, audio, VoiceAudioFormat.Wav, "ok", 200,
                TimeSpan.FromMilliseconds(5), VoiceSynthesisFailure.None));
        }
    }

    private sealed class StubAudioPlayer(List<string> timeline, Action? onPlayed = null,
        Func<int, CancellationToken, Task>? play = null)
        : ICommentaryAudioPlayer
    {
        public bool IsSupported => true;
        public string LastDiagnostic { get; set; } = "";
        public int PlayCount { get; private set; }
        public int LastVolume { get; private set; }
        public bool Disposed { get; private set; }

        public Task PlayAsync(byte[] audioBytes, VoiceAudioFormat format, int volume, CancellationToken token)
        {
            LastDiagnostic = "";
            PlayCount++;
            LastVolume = volume;
            timeline.Add("audio:play");
            onPlayed?.Invoke();
            return play?.Invoke(PlayCount, token) ?? Task.CompletedTask;
        }

        public void Stop() => timeline.Add("audio:stop");
        public void Dispose() => Disposed = true;
    }

    private sealed class StubSubtitleSink(List<string> timeline) : ICommentarySubtitleSink
    {
        public List<string> Lines { get; } = [];
        public int ClearCount { get; private set; }

        public void ShowLine(string text, CommentaryHypeBand hypeBand)
        {
            Lines.Add(text);
            timeline.Add($"subtitle:{text}");
        }

        public void Clear() => ClearCount++;
    }

    private sealed class StubSettingsStore : ICommentarySettingsStore
    {
        public bool ThrowOnLoad { get; set; }
        public CommentaryConfig Saved { get; private set; } = new();

        public CommentaryConfig Load()
        {
            if (ThrowOnLoad)
            {
                throw new InvalidDataException("模拟配置文件损坏");
            }

            return Saved;
        }

        public void Save(CommentaryConfig config) => Saved = config;
    }

    private sealed class StubLiveFeed(CommentaryFeedState initial) : ICommentaryLiveFeed
    {
        public CommentaryFeedState CurrentState { get; private set; } = initial;
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }

        public event Action<CommentaryFeedState>? StateChanged;
        public event Action<CommentaryEvent>? EventRaised;

        public void SetState(CommentaryFeedState next)
        {
            CurrentState = next;
            StateChanged?.Invoke(next);
        }

        public void RaiseEvent(CommentaryEvent gameEvent) => EventRaised?.Invoke(gameEvent);
        public string BuildWorldRecapSummary() => "测试版图总览";
        public void StartListening() => StartCalls++;
        public void StopListening() => StopCalls++;
        public void Dispose() { }
    }
}
