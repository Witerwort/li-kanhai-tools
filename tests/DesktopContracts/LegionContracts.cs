using LiKanhaiTools;
using LiKanhaiTools.Native.Game;
using System.Security.Cryptography;

internal static class LegionContracts
{
    internal static void Run(string executable27, string executable28, Action<bool, string> check)
    {
        string? unavailable27 = GameplayPreflight(executable27, false);
        string? unavailable28 = GameplayPreflight(executable28, true);
        check(unavailable27 is null && unavailable28 is null,
            $"正式主程序 11 准入 | V2.7 {unavailable27 ?? "通过"} | V2.8 {unavailable28 ?? "通过"}");
        Patch(executable27, false, true, check);
        Patch(executable28, true, true, check);
        CheckIntegratedObservation(executable27, false, check);
        CheckIntegratedObservation(executable28, true, check);
        Relations(check);
    }

    internal static void RunGameplayMigration(string executable27, Action<bool, string> check) =>
        RunPreviousMigration(executable27,
            "F0F655800C9BF4C4151536B99688E4D9195F65219F5F7253AA1EE2C22B14B2F5", check);

    internal static void RunSparseMigration(string executable27, Action<bool, string> check) =>
        RunPreviousMigration(executable27,
            "49A964E92B59A39A74E64888929ACDE3A6FF0D606CBB674CD1141122FEDB1B93", check);

    internal static void RunReloadMigration(string executable27, string executable28, Action<bool, string> check)
    {
        var previous27 = File.ReadAllBytes(executable27);
        check(Convert.ToHexString(SHA256.HashData(previous27)) ==
            "4B5C20DFE72CA5FD2AEF37FD23CC64D8CECC50B52C4971605DB3F975B82D0717",
            "正式 V2.7 E71D 现场样本");
        var settings = new LegionSettings(Enabled: true, KeepSaveHistory: true, Observe: true);
        var core27 = LegionNativePatch.StripForVersion(previous27, false);
        check(Convert.ToHexString(SHA256.HashData(core27)) ==
            "2072618A041287289D3D16220456A40C51FB540F9F4B5E7B688285A114469CB4",
            "V2.7 精确恢复原有游戏及非军团补丁");
        CheckReloadMigration(previous27, core27, false, settings, check);
        check(previous27.AsSpan().SequenceEqual(File.ReadAllBytes(executable27)), "V2.7 源保持不变");

        var original28 = File.ReadAllBytes(executable28);
        var core28 = LegionNativePatch.StripForVersion(original28, true);
        // Recreate the v2 overlay from the retained, frozen E71D template on the actual V2.8 base.
        const System.Reflection.BindingFlags privateStatic =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var patch = typeof(LegionNativePatch);
        var templates = (Array)patch.GetMethod("ReadPayloads", privateStatic)!
            .Invoke(null, ["LiKanhaiTools.LegionReload.json"])!;
        var template27 = templates.Cast<object>().Single(template =>
            !(bool)template.GetType().GetProperty("Version28")!.GetValue(template)!);
        var exact27 = (byte[])patch.GetMethod("Build", privateStatic)!
            .Invoke(null, [core27, template27, settings, false, 2])!;
        check(exact27.AsSpan().SequenceEqual(previous27), "旧 E71D 从实机前像精确重建");
        check(AllianceNativePatch.IsCurrentFrontier(core27) && ObserverSavePatch.IsApplied(core27),
            "当前 V2.7 前像中的联盟和自动操控保存均保留");
        var template28 = templates.Cast<object>().Single(template =>
            (bool)template.GetType().GetProperty("Version28")!.GetValue(template)!);
        foreach (var previousSettings in new[] { new LegionSettings(KeepSaveHistory: true),
            new LegionSettings(Observe: true), settings })
        {
            var previous28 = (byte[])patch.GetMethod("Build", privateStatic)!
                .Invoke(null, [core28, template28, previousSettings, true, 2])!;
            CheckReloadMigration(previous28, core28, true, previousSettings, check);
        }
        check(original28.AsSpan().SequenceEqual(File.ReadAllBytes(executable28)), "V2.8 源保持不变");
    }

    internal static void RunTrialMigration(string executable27, string executable28, Action<bool, string> check)
    {
        // Retain the actual installed V2.7 E71D migration and the V2.8 legacy reconstruction.
        RunReloadMigration(executable27, executable28, check);
        const System.Reflection.BindingFlags privateStatic =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var type = typeof(LegionNativePatch);
        var templates = (Array)type.GetMethod("ReadPayloads", privateStatic)!
            .Invoke(null, ["LiKanhaiTools.LegionTenure.json"])!;
        foreach (bool version28 in new[] { false, true })
        {
            string sourcePath = version28 ? executable28 : executable27;
            var input = File.ReadAllBytes(sourcePath);
            var core = LegionNativePatch.StripForVersion(input, version28);
            var template = templates.Cast<object>().Single(item =>
                (bool)item.GetType().GetProperty("Version28")!.GetValue(item)! == version28);
            foreach (var settings in new[] { new LegionSettings(KeepSaveHistory: true),
                new LegionSettings(Observe: true), new LegionSettings(Enabled: true, KeepSaveHistory: true, Observe: true) })
            {
                var old = (byte[])type.GetMethod("Build", privateStatic)!
                    .Invoke(null, [core, template, settings, version28, 2])!;
                CheckReloadMigration(old, core, version28, settings, check);
            }
            check(input.AsSpan().SequenceEqual(File.ReadAllBytes(sourcePath)),
                "正式输入和其其他已有功能保留");
        }
    }
    internal static void RunTrialLiveMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionTrial", "13D2AC0EFDB1A6ED3529ECB36C778056FEED915C9BA4502E40544B86BFD27D30",
            ["LegionTrial", "LegionTenure", "LegionReload"]);
    }

    internal static void RunOrdersMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionTrialLive", "A69CB635669DE108EC81938E3BDECAD0D23EAA8F7CE1B9CC14F1E3475B9ACA09",
            ["LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"]);
    }

    internal static void RunRegionsMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionOrders", "FAE944B70F2AAAF2E23077BF9678B59A3204927C3B2E55B91ED43FA73A450F9D",
            ["LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"]);
    }

    internal static void RunNativeFoundationMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionRegions", "CF45E2507D5B0297E01CAC6F67250EB46B94332910D7B611BAB75A7E4E19D561",
            ["LegionRegions", "LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"],
            requireFreshPayload: true, installedSettings: new LegionSettings(KeepSaveHistory: true, Observe: true));
    }

    internal static void RunUnit73Migration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionFoundation", "C37E131C91CC97830D463CF91F3D77421D61C9D13A927C3166D4377FA7B32CE7",
            ["LegionFoundation", "LegionRegions", "LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"],
            requireFreshPayload: true);
    }

    internal static void RunFoundingNoticeMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionUnit73", "571F92C6A60D9EEF4F716CA92B1C7ADD2949B455B7DD90DC6E8F35D4D1EEEE45",
            ["LegionUnit73", "LegionFoundation", "LegionRegions", "LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"],
            requireFreshPayload: true);
    }

    internal static void RunFoundingLogMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionFoundingNotice", "653DA61915436ADCF9BD7BED25DA6466AB6151D627635BDB4074262AE6B3D733",
            ["LegionFoundingNotice", "LegionUnit73", "LegionFoundation", "LegionRegions", "LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"],
            requireFreshPayload: true);
    }

    internal static void RunLoadSyncMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionFoundingLog", "44795E134BA52E7F00FA78096B7D694435AEF4AC23851C5CA6DD2A863FDB5D20",
            ["LegionFoundingLog", "LegionFoundingNotice", "LegionUnit73", "LegionFoundation", "LegionRegions",
                "LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"],
            requireFreshPayload: true);
    }

    internal static void RunTerritoryColorMigration(string executable27, string executable28, Action<bool, string> check)
    {
        RunTrialFamilyMigration(executable27, executable28, check,
            "LegionLoadSync", "DBE44D9BEA0A5FD56DB40CC3979CBE54D4E2CEAF53FF06EF954724E18241F0A5",
            ["LegionLoadSync", "LegionFoundingLog", "LegionFoundingNotice", "LegionUnit73", "LegionFoundation",
                "LegionRegions", "LegionOrders", "LegionTrialLive", "LegionTrial", "LegionTenure", "LegionReload"],
            requireFreshPayload: true);
    }

    private static void RunTrialFamilyMigration(string executable27, string executable28, Action<bool, string> check,
        string installedResource, string installedHash, string[] resources, bool requireFreshPayload = false,
        LegionSettings? installedSettings = null)
    {
        const System.Reflection.BindingFlags privateStatic =
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var type = typeof(LegionNativePatch);
        var load = type.GetMethod("ReadPayloads", privateStatic)!;
        var build = type.GetMethod("Build", privateStatic)!;
        var full = new LegionSettings(Enabled: true, KeepSaveHistory: true, Observe: true);
        var actualInstalledSettings = installedSettings ?? full;
        var scenarios = new[] { new LegionSettings(KeepSaveHistory: true),
            new LegionSettings(Observe: true), full, actualInstalledSettings }.Distinct();
        foreach (bool version28 in new[] { false, true })
        {
            var path = version28 ? executable28 : executable27;
            var original = File.ReadAllBytes(path);
            var core = LegionNativePatch.StripForVersion(original, version28);
            foreach (string name in resources)
            {
                var templates = (Array)load.Invoke(null, [$"LiKanhaiTools.{name}.json"])!;
                var template = templates.Cast<object>().Single(item =>
                    (bool)item.GetType().GetProperty("Version28")!.GetValue(item)! == version28);
                foreach (var settings in scenarios)
                {
                    var old = (byte[])build.Invoke(null, [core, template, settings, version28, 2])!;
                    if (!version28 && name == installedResource && settings == actualInstalledSettings)
                    {
                        check(Convert.ToHexString(SHA256.HashData(original)) == installedHash,
                            $"现用 V2.7 旧载荷来源 {installedResource}");
                        check(old.AsSpan().SequenceEqual(original), "自前像逐字恢复实际旧配置组合");
                    }
                    CheckReloadMigration(old, core, version28, settings, check);
                    if (requireFreshPayload)
                    {
                        var upgraded = PatchService.PlanLegionOnly(old, version28, settings);
                        var freshlyApplied = PatchService.PlanLegionOnly(core, version28, settings);
                        check(upgraded.AsSpan().SequenceEqual(freshlyApplied),
                            "升级和从原像启用逐字相同，旧模板不进入新写入");
                    }
                }
            }
            check(original.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "真实 EXE 保持不变");
        }
    }
    private static void CheckReloadMigration(byte[] previous, byte[] core, bool version28,
        LegionSettings expected, Action<bool, string> check)
    {
        var before = LegionNativePatch.Inspect(previous, version28);
        check(before.NeedsMigration && before.Settings == expected, "按旧载荷原配置识别并提示升级");
        check(core.AsSpan().SequenceEqual(PatchService.PlanLegionOnly(previous, version28, new())),
            "可直接关闭旧载荷并逐字保留其他功能");
        var migrated = PatchService.PlanLegionOnly(previous, version28, expected);
        var after = LegionNativePatch.Inspect(migrated, version28);
        check(!previous.AsSpan().SequenceEqual(migrated) && !after.NeedsMigration &&
            after.SupportsGameplay && after.Settings == expected, "同设置换成当前载荷并按原值回读");
        check(core.AsSpan().SequenceEqual(PatchService.PlanLegionOnly(migrated, version28, new())),
            "升级后关闭仍逐字保留其他功能");
        var corrupt = (byte[])previous.Clone();
        corrupt[^1] ^= 1;
        bool refused = false;
        try { PatchService.PlanLegionOnly(corrupt, version28, expected); }
        catch (InvalidDataException) { refused = true; }
        check(refused, "检测到旧载荷损坏时拒绝同设置覆盖");
    }
    private static void RunPreviousMigration(string executable27, string expectedDigest, Action<bool, string> check)
    {
        var previous = File.ReadAllBytes(executable27);
        check(Convert.ToHexString(SHA256.HashData(previous)) == expectedDigest,
            "现场 V2.7 旧玩法载荷输入准确");
        var legacy = LegionNativePatch.Inspect(previous, false);
        var previousSettings = new LegionSettings(Enabled: true, KeepSaveHistory: true, Observe: true);
        check(legacy.SupportsGameplay && legacy.NeedsMigration && legacy.Settings == previousSettings,
            "旧玩法可读，原参数完整，提示同配置升级");
        var unmodified = LegionNativePatch.StripForVersion(previous, false);
        check(Convert.ToHexString(SHA256.HashData(unmodified)) ==
            "353C113F21EB86D9A6B8573D480E381652B7BDAA59C6C5CE02CDEDCE46A557D4",
            "现场旧载荷精确剥离至正式主程序前像");
        check(unmodified.AsSpan().SequenceEqual(PatchService.PlanLegionOnly(previous, false, new())),
            "直接由旧载荷关闭全部并精确恢复");

        var migrated = PatchService.PlanLegionOnly(previous, false, previousSettings);
        var recovered = LegionNativePatch.Inspect(migrated, false);
        check(!previous.AsSpan().SequenceEqual(migrated) && !recovered.NeedsMigration &&
            recovered.SupportsGameplay && recovered.Settings == previousSettings,
            "不改配置也切换玩法载荷");
        check(unmodified.AsSpan().SequenceEqual(LegionNativePatch.StripForVersion(migrated, false)),
            "更新后仍可精确恢复原前像");

        var requested = previousSettings with { Rules = previousSettings.Options with { ProbabilityPercent = 135 } };
        var adjusted = PatchService.PlanLegionOnly(previous, false, requested);
        check(LegionNativePatch.Inspect(adjusted, false).Settings == requested,
            "从旧载荷直接改参数并回读");

        var corrupt = (byte[])previous.Clone();
        corrupt[^1] ^= 1;
        bool rejected = false;
        try { PatchService.PlanLegionOnly(corrupt, false, previousSettings); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, "受损的旧玩法未经同配置升级覆盖");
        check(previous.AsSpan().SequenceEqual(File.ReadAllBytes(executable27)),
            "正式主程序只读迁移诊断未写入源");
    }
    private static string? GameplayPreflight(string path, bool version28)
    {
        var source = File.ReadAllBytes(path);
        var core = LegionNativePatch.Strip(source);
        var inspect = LegionNativePatch.Inspect(core, version28);
        try
        {
            var request = new LegionSettings(Enabled: true, KeepSaveHistory: true);
            var applied = PatchService.PlanLegionOnly(core, version28, request);
            if (!inspect.SupportsGameplay || LegionNativePatch.Inspect(applied, version28).Settings != request)
                return "无法回读 11";
            if (!core.AsSpan().SequenceEqual(LegionNativePatch.Strip(applied)))
                return "无法逐字节恢复";
            return null;
        }
        catch (InvalidDataException error)
        {
            return error.Message;
        }
    }
    private static void CheckIntegratedObservation(string path, bool version28, Action<bool, string> check)
    {
        var source = File.ReadAllBytes(path);
        var core = LegionNativePatch.Strip(source);
        var sourceHash = Convert.ToHexString(SHA256.HashData(source));
        if (!version28 && sourceHash == "EC15522B34CB32B9BE6AF59CD6F7E37AA35CC4EBB6E0EB011181671B6F427C59")
            check(Convert.ToHexString(SHA256.HashData(core)) == "353C113F21EB86D9A6B8573D480E381652B7BDAA59C6C5CE02CDEDCE46A557D4",
                "V2.7 已应用的旧观测必须从生产 Strip 精确恢复");

        string version = version28 ? "V2.8" : "V2.7";
        var gameplay = new LegionSettings(Enabled: true, KeepSaveHistory: true);
        var withObservation = gameplay with { Observe = true };
        var observed = PatchService.PlanLegionOnly(core, version28, withObservation);
        var inspected = LegionNativePatch.Inspect(observed, version28);
        check(inspected.SupportsGameplay && inspected.SupportsHistory && inspected.SupportsObservation &&
            inspected.Settings == withObservation, version + " 整合模板 11 和现场观测准确回读");
        var withoutObservation = PatchService.PlanLegionOnly(observed, version28, gameplay);
        check(LegionNativePatch.Inspect(withoutObservation, version28).Settings == gameplay,
            version + " 关闭观测保留玩法和存档兼容");
        check(core.AsSpan().SequenceEqual(PatchService.PlanLegionOnly(withoutObservation, version28, new())),
            version + " 整合模板关闭前像逐字节一致");
    }
    internal static void RunHistory(string executable27, string executable28, Action<bool, string> check)
    {
        Patch(executable27, false, false, check);
        Patch(executable28, true, false, check);
    }

    internal static void RunObservation(string executable27, string executable28, Action<bool, string> check)
    {
        Observation(executable27, false, check);
        Observation(executable28, true, check);
    }

    private static void Observation(string path, bool version28, Action<bool, string> check)
    {
        var original = File.ReadAllBytes(path);
        byte[] core = LegionNativePatch.Strip(original);
        var none = new LegionSettings();
        var observer = new LegionSettings(Observe: true);
        var history = new LegionSettings(KeepSaveHistory: true);
        var both = history with { Observe = true };
        bool integrated = LegionNativePatch.Inspect(core, version28).SupportsGameplay;
        string version = version28 ? "V2.8" : "V2.7";

        byte[] Plan(byte[] image, LegionSettings settings) =>
            PatchService.PlanLegionOnly(image, version28, settings);

        void Inspect(byte[] image, LegionSettings expected)
        {
            var state = LegionNativePatch.Inspect(image, version28);
            check(state.Settings == expected && state.SupportsObservation && state.SupportsGameplay == integrated,
                version + " 场景观测、历史和玩法能力各自回读");
        }

        Inspect(core, none);
        var historyOnly = Plan(core, history);
        Inspect(historyOnly, history);
        var observed = Plan(core, observer);
        Inspect(observed, observer);
        check(core.AsSpan().SequenceEqual(Plan(observed, none)), version + " 00+观测关闭恢复");
        var combined = Plan(historyOnly, both);
        Inspect(combined, both);
        check(historyOnly.AsSpan().SequenceEqual(Plan(combined, history)), version + " 01+观测关闭仅还原观测");
        check(observed.AsSpan().SequenceEqual(Plan(combined, observer)), version + " 关闭兼容保留独立观测");

        var oldFeature = (byte[])core.Clone();
        if (!ObserverSavePatch.IsApplied(oldFeature))
        {
            if (version28) ObserverSavePatch.Apply28(oldFeature);
            else oldFeature = ObserverSavePatch.Apply(oldFeature);
        }
        var oldCombined = Plan(oldFeature, both);
        Inspect(oldCombined, both);
        var oldRestored = Plan(oldCombined, none);
        check(oldFeature.AsSpan().SequenceEqual(oldRestored) && ObserverSavePatch.IsApplied(oldRestored),
            version + " 观测与历史往返保持既有自动操控保存");

        combined[^1] ^= 1;
        bool rejected = false;
        try { Plan(combined, none); }
        catch (InvalidDataException) { rejected = true; }
        check(rejected, version + " 损坏观测载荷禁止应用和剥离");
        if (integrated)
        {
            var gameplay = both with { Enabled = true };
            var withGameplay = Plan(observed, gameplay);
            Inspect(withGameplay, gameplay);
            check(observed.AsSpan().SequenceEqual(Plan(withGameplay, observer)),
                version + " 整合模板停玩法与兼容后精确恢复单独观测");
        }
        else
        {
            rejected = false;
            try { Plan(observed, both with { Enabled = true }); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, version + " 仅观测候选仍拒绝真实 11");
        }
    }
    internal static void RunRelations(Action<bool, string> check) => Relations(check);

    private static void Patch(string path, bool version28, bool gameplayRequired, Action<bool, string> check)
    {
        var source = File.ReadAllBytes(path);
        var digest = SHA256.HashData(source);
        var core = LegionNativePatch.Strip(source);
        string version = version28 ? "V2.8" : "V2.7";
        var metadata = LegionNativePatch.Inspect(core, version28);
        check(metadata.Settings == new LegionSettings(), version + " 00 原样回读");
        check(metadata.SupportsHistory, version + " 实际主程序支持 01");
        if (gameplayRequired)
            check(metadata.SupportsGameplay, version + " 实际主程序支持 11");
        check(ReferenceEquals(core, LegionNativePatch.Plan(core, version28, new())), version + " 00 不生成载荷");

        var options = new LegionOptions(300, -20, 5, 60, 1, 1, false, false);
        LegionSettings[] modes = gameplayRequired
            ? [new(false, true, options), new(true, true, options)]
            : [new(false, true, options)];
        foreach (var flags in modes)
        {
            var patched = LegionNativePatch.Plan(core, version28, flags);
            check(LegionNativePatch.Inspect(patched, version28).Settings == flags,
                version + " 01 或 11 八项回读");
            check(core.AsSpan().SequenceEqual(LegionNativePatch.Strip(patched)),
                version + " 恢复前像全字节一致");
            var next = LegionNativePatch.Plan(LegionNativePatch.Strip(patched), version28, flags.Toggle(false));
            check(LegionNativePatch.Inspect(next, version28).Settings == flags.Toggle(false),
                version + " 暂停玩法并保留兼容设置");

            var simulatedTarget = patched;
            int restores = 0;
            ApplySettings.RestoreIfOwned(core, patched, () => simulatedTarget,
                () => { restores++; simulatedTarget = core; }, "合成回退位置");
            check(restores == 1 && simulatedTarget.AsSpan().SequenceEqual(core),
                version + " 应用失败的自有目标恢复至前像");
            ApplySettings.RestoreIfOwned(core, patched, () => simulatedTarget,
                () => restores++, "合成回退位置");
            check(restores == 1, version + " 无提交不重复恢复");

            var changed = (byte[])patched.Clone();
            changed[^1] ^= 1;
            bool rejected = false;
            try { LegionNativePatch.Strip(changed); }
            catch (InvalidDataException) { rejected = true; }
            check(rejected, version + " 被修改载荷拒绝作为还原前像");
            simulatedTarget = changed;
            rejected = false;
            try
            {
                ApplySettings.RestoreIfOwned(core, patched, () => simulatedTarget,
                    () => restores++, "合成回退位置");
            }
            catch (IOException) { rejected = true; }
            check(rejected && restores == 1 && ReferenceEquals(simulatedTarget, changed),
                version + " 第三方变化阻止回退覆盖");
        }

        bool disallowed = false;
        try { LegionNativePatch.Plan(core, version28, new(true, false)); }
        catch (InvalidOperationException) { disallowed = true; }
        check(disallowed, version + " 10 无法应用");
        check(digest.AsSpan().SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))),
            version + " 正式 EXE 读取前后摘要一致");
    }

    private static void Relations(Action<bool, string> check)
    {
        static KarmaEngine Campaign(bool protectedPair)
        {
            var engine = new KarmaEngine();
            for (int id = 1; id <= 5; ++id)
                engine.People.Add(id, new KarmaOfficer(id, "合成" + id, id is 1 or 5 ? 10 : 11)
                {
                    Status = id <= 2 ? 1 : 4, RulerId = id is 1 or 5 ? 1 : 2
                });
            if (protectedPair)
                engine.People[2].Likes[0] = 1;
            return engine;
        }

        var split = new KarmaLegionEvent(1, 7380, 1, 2, 10, 11, true, 1, 1, 2,
            [new(3, 29), new(4, 30), new(5, 0)]);
        var first = new KarmaLegionFeed(100, 1, 71, 81, 1, [split]);
        var blank = new KarmaLegionFeed(100, 0, 0, 0, 0, []);
        var unbound = blank with { Epoch = 4 };
        check(KarmaSession.NewLegionEvents(blank, first).SequenceEqual(new[] { split }),
            "C09 活动会话在空环后收到首发");
        check(KarmaSession.NewLegionEvents(unbound, first with { Epoch = 5 }).SequenceEqual(new[] { split }),
            "C09 活动会话在重置环后收到首发");
        check(KarmaSession.NewLegionEvents(null, first).Length == 0 &&
              KarmaSession.NewLegionEvents(first, first).Length == 0,
            "C09 迟启及重复快照均不补发");
        bool branchConflict = false;
        try { KarmaSession.NewLegionEvents(first, first with { Branch = 82 }); }
        catch (IOException) { branchConflict = true; }
        check(branchConflict, "C09 已绑定的不同分支暂停关系结算");

        var game = Campaign(false);
        game.ApplyLegion("合成分家", split);
        check(game.People[1].Dislikes.Contains(2) && game.People[2].Dislikes.Contains(1),
            "C09 两位君主互相厌恶");
        check(game.People[3].Likes.Contains(2) && !game.People[2].Likes.Contains(3)
            && !game.People[4].Likes.Contains(2) && !game.People[5].Likes.Contains(2),
            "C09 严格小于 30、单向并复核身份");
        int events = game.History.Count;
        game.ApplyLegion("合成分家", split);
        check(game.History.Count == events, "C09 同事件不可重放");
        game = Campaign(true);
        game.ApplyLegion("保护关系", split);
        check(game.People[2].Likes.Contains(1) &&
              !game.People[1].Dislikes.Contains(2) && !game.People[2].Dislikes.Contains(1),
            "C09 任一方关系受保护时禁止双向厌恶");
        game = Campaign(false);
        game.ApplyLegion("关闭联动", split with { Enabled = false });
        check(game.History.Count == 0 && !game.People[3].Likes.Contains(2),
            "D07 关闭联动不改关系");
    }
}









