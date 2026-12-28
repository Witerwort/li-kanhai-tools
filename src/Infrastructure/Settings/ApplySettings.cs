using LinkState = CityAdjacencyLauncher.LinkState;

namespace LiKanhaiTools;

/// <summary>UI 线程构造快照，执行期间不读取窗口或可变表单。</summary>
internal sealed class ApplySettings
{
    public required string Root { get; init; }
    public required string Exe { get; init; }
    public required LinkState? PreviousAdjacency { get; init; }
    public required PatchService.FeatureState PreviousExe { get; init; }
    public required GateState PreviousGate { get; init; }
    public required Dictionary<int, int> Weights { get; init; }
    public EffectBindings? RequestedBindings { get; init; }
    public PersonalityEffectReferences? EffectSources { get; init; }
    public required PersonalityEffects Effects { get; init; }
    public required int[] FakeNewsPoints { get; init; }
    public required bool TradePriority { get; init; }
    public required bool ManageTradePriority { get; init; }
    public required bool Adjacency { get; init; }
    public required bool Hook { get; init; }
    public required bool Yangping { get; init; }
    public required bool Heart { get; init; }
    public required bool Policy { get; init; }
    public required bool Gate { get; init; }
    public required bool FakeNews { get; init; }
    public required bool SpeedFour { get; init; }
    public required bool DamageRepair { get; init; }
    public required bool CustomSuccession { get; init; }
    public required bool BattlefieldAI { get; init; }
    public required bool GateGarrison { get; init; }
    public required bool Mufu { get; init; }
    public bool? CityShuffle { get; init; }
    internal Action? SavePreference { get; init; }
    public bool? CustomTraits28 { get; init; }
    public LegionSettings Legion { get; init; } = new();
    public bool ObserverSave { get; init; }
    public bool Alliance { get; init; }
    public AllianceOptions AllianceOptions { get; init; } = new();
    private bool? RequestedAlliance => PreviousExe.AllianceUpgrade && Alliance && AllianceOptions == PreviousExe.AllianceOptions ? null : Alliance;
    public required bool Tooltip { get; init; }

    internal static string? SharedIssue(LinkState? previousAdjacency, GateState previousGate,
        Func<LinkState> readAdjacency, Func<GateState> readGate)
    {
        if (previousAdjacency is not (LinkState.Enabled or LinkState.Disabled))
            return "无法识别邻接数据，请重新读取功能设置。";
        if (previousGate is not (GateState.Enabled or GateState.Disabled))
            return "无法识别关隘数据，请重新读取功能设置。";
        try
        {
            if (readAdjacency() != previousAdjacency) return "邻接数据已变化，请重新读取功能设置。";
            if (readGate() != previousGate) return "关隘数据无法确认或已变化，请重新读取功能设置。";
            return null;
        }
        catch (Exception error)
        {
            return "共享数据复核失败，请重新读取功能设置。" + error.Message;
        }
    }

    private string? SharedStateIssue() =>
        SharedIssue(PreviousAdjacency, PreviousGate,
            () => CityAdjacencyLauncher.AdjacencyFile.Inspect(
                File.ReadAllBytes(Path.Combine(Root, "0010_SC", "fixdataex.s14"))).State,
            () => GateService.Inspect(Root));

    internal static void VerifyBeforeWrite(Func<string?> sharedIssue, Action requireStopped)
    {
        if (sharedIssue() is string issue) throw new InvalidOperationException(issue);
        requireStopped();
    }

    public string Execute()
    {
        PatchService.ThrowIfGameRunning(Exe);
        string? Compatibility()
        {
            if (CityShuffle == true && !VersionDllService.SupportsCityShuffle(Exe))
                return "当前游戏主程序未通过随机换城组件兼容检查。";
            if (BattlefieldAI && BattlefieldCompatibility.Issue(Exe) is string issue) return issue;
            if ((SpeedFour || DamageRepair) && VersionDllService.GetBattleFeatureIssue(Exe) is string battle)
                return "四档速度或伤害修复无法应用。 " + battle;
            return SharedStateIssue();
        }
        using var access = GameAccess.For(GameCapability.Settings, () => new SessionKey(0, Root, Exe), Compatibility);
        var ticket = access.Begin(GameCapability.Settings);
        return access.Submit(ticket, ApplyValidated);
    }

    private void CheckBindings(EffectBindings requested, EffectBindings before, bool gateChanged)
    {
        if (PreviousExe.OfflineLayout) throw new InvalidDataException(PreviousExe.Detail);
        requested.EnsureExecutableLayout();
        if (SettingsMessages.Flags(requested, Effects.HasFlag(PersonalityEffects.CustomOfficerSelection)) != Effects) throw new InvalidDataException("绑定与实际提交目标不符。");
        if (requested == before) return;
        if (gateChanged) throw new InvalidDataException("请分开保存关隘切换和个性绑定，再重新检查来源。");
        if (EffectSources is null) throw new InvalidDataException("请先检查固定与自建个性来源。");
        EffectSources.Verify(Root, Exe, PreviousExe, requested);
    }

    internal static string ApplyEffectsOnly(string root, string exe, PatchService.FeatureState previous,
        EffectBindings requested, bool officer, PersonalityEffectReferences? sources, Action? afterWrite = null)
    {
        PatchService.ThrowIfGameRunning(exe);
        requested.EnsureExecutableLayout();
        var before = previous.Bindings;
        if (!string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)),
                Path.GetDirectoryName(Path.GetFullPath(exe)), StringComparison.OrdinalIgnoreCase) ||
            previous.OfflineLayout || !previous.SupportsEffects || PatchService.InspectFeatures(exe) != previous)
            throw new InvalidDataException("主程序或个性效果位置无法核对，请重新读取设置。");
        if (requested != before)
        {
            if (sources == null) throw new InvalidDataException("请先检查固定与自建个性来源。");
            sources.Verify(root, exe, previous, requested);
        }
        var rollback = new Compensation();
        try
        {
            PatchService.SaveEffectsOnly(exe, previous, requested, officer,
                restore => rollback.Add("主程序", restore), requested == before ? null : sources!.VerifyProgram);
            if (before.UsesHistorical040 != requested.UsesHistorical040)
            {
                PatchService.ThrowIfGameRunning(exe);
                string data = Path.Combine(root, "0010_SC", "fixdataex.s14");
                if (PercentDamageTraitValues.Apply(data, requested.UsesHistorical040) is { } restore)
                    rollback.Add("040 个性数值", restore);
            }
            afterWrite?.Invoke();
            var saved = PatchService.InspectFeatures(exe);
            if (saved.Bindings != requested || saved.Effects != SettingsMessages.Flags(requested, officer) ||
                !saved.SupportsEffects || saved.TraitTextUpgrade || saved.NativeEffects != previous.NativeEffects ||
                saved.Alliance != previous.Alliance || saved.AllianceOptions != previous.AllianceOptions ||
                saved.Legion != previous.Legion || saved.ObserverSave != previous.ObserverSave || saved.Gate != previous.Gate || saved.Tooltip != previous.Tooltip ||
                saved.CustomTraits28 != previous.CustomTraits28)
                throw new IOException("个性效果或其他开关回读不匹配。");
            if (requested != before) sources!.VerifyApplied(before, requested);
            if (previous.TraitTextUpgrade && requested == before)
                return "已更新普攻扣体力规则和游戏内个性说明。" +
                    (previous.TraitPeriodUpgrade ? "受击损兵提高攻军改为按旬累计。" : "") +
                    "原有效果编号不变。请重启游戏。";
            return "个性设置已保存，重启游戏生效。";
        }
        catch (Exception error)
        {
            var errors = new List<Exception> { error };
            var failures = rollback.Restore(errors);
            if (failures.Count == 0) throw;
            throw new IOException(error.Message + "；回滚未完成：" + string.Join("；", failures), new AggregateException(errors));
        }
    }

    private string ApplyValidated()
    {
        // Preflight before any other feature writes. Unknown/unavailable trees
        // leave this switch unavailable but do not block unrelated features.
        Legion.Validate();
        if (Legion.Enabled && !PreviousExe.SupportsLegion ||
            Legion.KeepSaveHistory && !PreviousExe.SupportsLegionHistory ||
            Legion.Observe && !PreviousExe.SupportsLegionObservation)
            throw new InvalidDataException(PreviousExe.LegionIssue ?? "当前主程序无法安全应用军团叛乱。");
        if (Alliance) _ = AllianceOptions.AsHomecoming();
        if (Alliance && !PreviousExe.SupportsAlliance)
            throw new InvalidDataException("当前主程序与备份不支持败军归途。");
        if (ObserverSave && !PreviousExe.SupportsObserverSave)
            throw new InvalidDataException("当前程序不支持自动操控保存。");
        if (ManageTradePriority) TradePriorityService.Validate(Root, TradePriority);
        var restoreComponents = CityShuffle.HasValue ? null : CaptureComponentRollback();
        bool exeNeedsSave = NeedsExecutableSave();
        bool gateChanged = PreviousGate != (Gate ? GateState.Enabled : GateState.Disabled);
        var store = new AdjacencyStore(Root);
        string dataPath = Path.Combine(Root, "0010_SC", "fixdataex.s14");
        var rollback = new Compensation();
        // Preparation may outlive the original checks. Reject here before any write or compensation.
        var requested = RequestedBindings ?? SettingsMessages.Bindings(Effects);
        var before = PreviousExe.Bindings;
        CheckBindings(requested, before, gateChanged);
        VerifyBeforeWrite(SharedStateIssue, () => PatchService.ThrowIfGameRunning(Exe));
        try
        {
            bool traits = PreviousExe.CustomTraits28 ?? false;
            if (PreviousExe.IsVersion28 && (gateChanged || PreviousExe.Tooltip != Tooltip ||
                PreviousExe.Alliance != Alliance || Alliance && PreviousExe.AllianceOptions != AllianceOptions ||
                PreviousExe.ObserverSave != ObserverSave || PreviousExe.Legion != Legion || PreviousExe.LegionNeedsMigration ||
                (CustomTraits28 ?? traits) != traits || Gate && !PreviousExe.Gate ||
                Effects != PreviousExe.Effects || requested != before))
                CommitCombination28(Root, Exe, PreviousExe, PreviousGate, CustomTraits28 ?? traits, Gate, Tooltip,
                    rollback, requested, Effects, ObserverSave, RequestedAlliance, AllianceOptions, Legion);
            ApplySharedData(store, dataPath, gateChanged, requested.UsesHistorical040, rollback);
            if (!PreviousExe.IsVersion28) ApplyExecutable(exeNeedsSave, requested, rollback);
            if (MufuDataService.Apply(Root, Mufu) is { } mufuChange)
                rollback.Add("幕府", () => mufuChange.Rollback());
            void ApplyComponents()
            {
                VersionDllService.Set(Root, Hook, Policy, Weights, Heart, Yangping,
                    FakeNews, FakeNewsPoints, Mufu, CustomSuccession, SpeedFour, DamageRepair, GateGarrison,
                    BattlefieldAI, CityShuffle);
                if (CityShuffle is bool requestedState &&
                    (VersionDllService.IsCityShuffleEnabled(Root) != requestedState ||
                     requestedState && VersionDllService.CityShuffleNeedsUpgrade(Root)))
                    throw new IOException("随机换城组件回读与已保存设置不符。");
            }
            if (restoreComponents is null)
                rollback.Add("组件配置", VersionDllService.ApplyComponentTransaction(Root, ApplyComponents));
            else
            {
                rollback.Add("组件配置", restoreComponents);
                ApplyComponents();
            }
            if (requested != before) EffectSources!.VerifyApplied(before, requested);
            // 工具偏好原子替换放在最后，失败时由同一补偿栈恢复本次游戏改动。
            SavePreference?.Invoke();
            return SavePreference == null ? "保存完成；已按当前开关应用，重启游戏生效。"
                : "功能设置已保存。自建个性开关已记住，当前版本沿用游戏原有功能。";
        }
        catch (Exception saveError)
        {
            var errors = new List<Exception> { saveError };
            var failures = rollback.Restore(errors);
            if (failures.Count == 0)
            {
                if (requested == before) throw;
                throw new IOException(saveError.Message + "；已回退本次登记的改动，请重新检查来源。", saveError);
            }
            throw new IOException(saveError.Message + "；回滚未完成：" + string.Join("；", failures),
                new AggregateException(errors));
        }
    }

    private static void CommitCombination28(string root, string exe, PatchService.FeatureState expected,
        GateState previousGate, bool traits, bool gate, bool tooltip, Compensation rollback,
        EffectBindings? requested = null, PersonalityEffects? effects = null, bool? observerSave = null, bool? alliance = null,
        AllianceOptions? allianceOptions = null, LegionSettings? legion = null)
    {
        if (!expected.IsVersion28 || expected.Snapshot28 == null ||
            !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), Path.GetDirectoryName(Path.GetFullPath(exe)), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("无法确认主程序状态或目录。");
        // 修改版已自带的关隘入口留在原位，是否地区化由两套配套数据决定。
        // 同一地图可搭配不同主程序。未改关隘开关时，不能顺带同步两侧的不同初始状态。
        bool gateChanged = gate != (previousGate == GateState.Enabled && expected.Gate);
        bool programGate = gateChanged ? gate || expected.EmbeddedGate28 && expected.Gate : expected.Gate;
        var applyGate = gateChanged ? GateService.PrepareChange28(root, previousGate, gate) : null;
        PatchService.SaveCombination28(exe, expected, traits, programGate, tooltip,
            restore => rollback.Add("主程序", restore), requested, effects, observerSave: observerSave, alliance: alliance, allianceOptions: allianceOptions, legion: legion,
            preserveTraits: expected.CustomTraits28 is null && !traits);
        PatchService.ThrowIfGameRunning(exe);
        if (applyGate?.Invoke() is { Changed: true } change) rollback.Add("关隘数据", change.Rollback);
        var applied = PatchService.InspectFeatures(exe);
        if (applied.Alliance != (alliance ?? expected.Alliance) ||
            applied.Alliance && applied.AllianceOptions != (allianceOptions ?? expected.AllianceOptions) ||
            applied.Legion != (legion ?? expected.Legion) || applied.LegionNeedsMigration ||
            applied.ObserverSave != (observerSave ?? expected.ObserverSave) ||
            applied.CustomTraits28 != (expected.CustomTraits28 is null ? (bool?)null : traits) || applied.Gate != programGate || applied.Tooltip != tooltip ||
            applied.Effects != (effects ?? expected.Effects) || applied.Bindings != (requested ?? expected.Bindings))
            throw new IOException("主程序组合回读不匹配。");
    }

    internal static string ApplyCombination28(string root, string exe, PatchService.FeatureState expected,
        GateState previousGate, bool traits, bool gate, bool tooltip, Action? afterWrite = null, bool? observerSave = null, bool? alliance = null,
        AllianceOptions? allianceOptions = null, LegionSettings? legion = null)
    {
        var rollback = new Compensation();
        try
        {
            CommitCombination28(root, exe, expected, previousGate, traits, gate, tooltip, rollback, observerSave: observerSave, alliance: alliance, allianceOptions: allianceOptions, legion: legion);
            afterWrite?.Invoke();
            return "功能开关已保存，重启游戏生效。";
        }
        catch (Exception error)
        {
            var errors = new List<Exception> { error };
            var failures = rollback.Restore(errors);
            if (failures.Count == 0) throw;
            throw new IOException(error.Message + "；回滚未完成：" + string.Join("；", failures), new AggregateException(errors));
        }
    }

    private Action CaptureComponentRollback()
    {
        var previousMonitor = VersionDllService.IsMonitorEnabled(Root);
        var previousPolicy = VersionDllService.IsPolicyEnabled(Root);
        var previousCustomSuccession = VersionDllService.IsCustomSuccessionEnabled(Root);
        bool previousBattlefield = VersionDllService.IsBattlefieldEnabled(Root);
        var previousGateGarrison = VersionDllService.IsGateGarrisonEnabled(Root);
        var previousMufu = VersionDllService.IsMufuEnabled(Root);
        var previousWeights = VersionDllService.LoadWeights(Root);
        var previousHeart = VersionDllService.IsHeartEnabled(Root);
        var previousYangping = VersionDllService.IsYangpingEnabled(Root);
        var previousFakeNews = VersionDllService.IsFakeNewsEnabled(Root);
        var previousFakeNewsPoints = VersionDllService.LoadFakeNewsPoints(Root);
        bool previousSpeedFour = VersionDllService.IsSpeedFourEnabled(Root);
        bool previousDamageRepair = VersionDllService.IsDamageRepairEnabled(Root);
        return () => VersionDllService.Set(Root, previousMonitor, previousPolicy, previousWeights,
            previousHeart, previousYangping, previousFakeNews, previousFakeNewsPoints, previousMufu,
            previousCustomSuccession, previousSpeedFour, previousDamageRepair, previousGateGarrison, previousBattlefield);
    }

    private bool NeedsExecutableSave()
    {
        return Alliance != PreviousExe.Alliance || Alliance && AllianceOptions != PreviousExe.AllianceOptions ||
            Legion != PreviousExe.Legion || PreviousExe.LegionNeedsMigration ||
            ObserverSave != PreviousExe.ObserverSave || Tooltip || PreviousExe.Tooltip || Gate || Effects != PreviousExe.Effects
            || (PreviousExe.SupportsEffects && Effects != PersonalityEffects.None)
            || HasLegacySwitches();
    }

    private bool HasLegacySwitches() =>
        PreviousExe.Hook || PreviousExe.Yangping || PreviousExe.Heart || PreviousExe.Policy || PreviousExe.Gate;

    internal static bool RequiresPercentUpdate(bool supported, bool previouslyActive, bool active, bool gateChanged) =>
        supported && (previouslyActive != active || gateChanged && active);

    private void ApplySharedData(AdjacencyStore store, string dataPath, bool gateChanged,
        bool percentDamage, Compensation rollback)
    {
        // 关隘切换会替换整份共享剧本，进出两侧都需要恢复原始个性值。
        bool previous = PreviousExe.Bindings.UsesHistorical040;
        bool update = RequiresPercentUpdate(PreviousExe.SupportsEffects, previous, percentDamage, gateChanged);
        if (update && gateChanged && previous)
        {
            PercentDamageTraitValues.RequireReceipt(dataPath);
            if (PercentDamageTraitValues.Apply(dataPath, false) is { } restoreOriginal)
                rollback.Add("切换前的 040 数值", restoreOriginal);
        }

        byte[] scenario;
        if (PreviousExe.IsVersion28) scenario = File.ReadAllBytes(dataPath);
        else
        {
            var gate = GateService.ApplyChange(Root, Gate, out scenario);
            if (gate.Changed) rollback.Add("关隘", gate.Rollback);
        }
        var adjacency = store.ApplyChange(Adjacency, scenario);
        if (adjacency.Changed) rollback.Add("邻接", adjacency.Rollback);
        if (update && PercentDamageTraitValues.Apply(dataPath, percentDamage) is { } restoreCurrent)
            rollback.Add("040 个性数值", restoreCurrent);

        if (ManageTradePriority &&
            TradePriorityService.ApplyChange(Root, TradePriority) is { Changed: true } change)
            rollback.Add("海外交易", () => TradePriorityService.Rollback(Root, change));
    }

    internal static void RestoreIfOwned(byte[] before, byte[] target, Func<byte[]> read, Action restore, string path)
    {
        var current = read();
        if (current.SequenceEqual(before)) return;
        if (!current.SequenceEqual(target))
            throw new IOException($"主程序已发生外部变化，已保留当前文件。{path}");
        restore();
        if (!read().SequenceEqual(before)) throw new IOException($"主程序恢复核验失败，请刷新状态。{path}");
    }

    private void ApplyExecutable(bool exeNeedsSave, EffectBindings requested, Compensation rollback)
    {
        if (!exeNeedsSave) return;
        Action Prepare(byte[] before, byte[] original, byte[] target, Action restore)
        {
            if (PreviousExe.Bindings != requested)
                EffectSources!.VerifyProgram(before, original);
            void Recover()
            {
                PatchService.ThrowIfGameRunning(Exe);
                RestoreIfOwned(before, target, () => File.ReadAllBytes(Exe), restore, Exe);
            }
            return () => rollback.Add("主程序", Recover);
        }
        PatchService.SaveChecked(Exe, false, false, false, false, Gate, Tooltip, Effects, Prepare, requested, PreviousExe.Bindings,
            ObserverSave, PreviousExe, RequestedAlliance, AllianceOptions, Legion);
        var applied = PatchService.InspectFeatures(Exe);
        if (applied.Alliance != Alliance || Alliance && applied.AllianceOptions != AllianceOptions ||
            applied.Legion != Legion || applied.LegionNeedsMigration || applied.ObserverSave != ObserverSave ||
            applied.Bindings != requested || applied.Effects != Effects || applied.Gate != Gate || applied.Tooltip != Tooltip ||
            applied.Hook || applied.Yangping || applied.Heart || applied.Policy ||
            PreviousExe.SupportsEffects && !applied.SupportsEffects)
            throw new IOException("主程序设置回读不符，已停止继续操作。");
    }
}
