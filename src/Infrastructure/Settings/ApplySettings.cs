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
            if (BattlefieldAI && BattlefieldCompatibility.Issue(Exe) is string issue) return issue;
            if ((SpeedFour || DamageRepair) && VersionDllService.GetBattleFeatureIssue(Exe) is string battle)
                return "四档速度或伤害修复无法应用。 " + battle;
            return SharedStateIssue();
        }
        using var access = GameAccess.For(GameCapability.Settings, () => new SessionKey(0, Root, Exe), Compatibility);
        var ticket = access.Begin(GameCapability.Settings);
        return access.Submit(ticket, ApplyValidated);
    }

    private string ApplyValidated()
    {
        // Preflight before any other feature writes. Unknown/unavailable trees
        // leave this switch unavailable but do not block unrelated features.
        if (ManageTradePriority) TradePriorityService.Validate(Root, TradePriority);
        var restoreComponents = CaptureComponentRollback();
        bool exeNeedsSave = NeedsExecutableSave();
        bool percentDamage = Effects.HasFlag(PersonalityEffects.PercentDamageReduction);
        bool gateChanged = PreviousGate != (Gate ? GateState.Enabled : GateState.Disabled);
        var store = new AdjacencyStore(Root);
        string dataPath = Path.Combine(Root, "0010_SC", "fixdataex.s14");
        var rollback = new Compensation();
        // Preparation may outlive the original checks. Reject here before any write or compensation.
        VerifyBeforeWrite(SharedStateIssue, () => PatchService.ThrowIfGameRunning(Exe));
        try
        {
            ApplySharedData(store, dataPath, gateChanged, percentDamage, rollback);
            ApplyExecutable(exeNeedsSave, rollback);
            if (MufuDataService.Apply(Root, Mufu) is { } mufuChange)
                rollback.Add("幕府", () => mufuChange.Rollback());
            rollback.Add("组件配置", restoreComponents);
            VersionDllService.Set(Root, Hook, Policy, Weights, Heart, Yangping, FakeNews, FakeNewsPoints,
                Mufu, CustomSuccession, SpeedFour, DamageRepair, GateGarrison, BattlefieldAI);
            return "保存完成；已按当前开关应用，重启游戏生效。";
        }
        catch (Exception saveError)
        {
            var errors = new List<Exception> { saveError };
            var failures = rollback.Restore(errors);
            if (failures.Count == 0) throw;
            throw new IOException(saveError.Message + "；回滚未完成：" + string.Join("；", failures),
                new AggregateException(errors));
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
        return Tooltip || PreviousExe.Tooltip || Gate || Effects != PreviousExe.Effects
            || (PreviousExe.SupportsEffects && Effects != PersonalityEffects.None)
            || HasLegacySwitches();
    }

    private bool HasLegacySwitches() =>
        PreviousExe.Hook || PreviousExe.Yangping || PreviousExe.Heart || PreviousExe.Policy || PreviousExe.Gate;

    private void ApplySharedData(AdjacencyStore store, string dataPath, bool gateChanged,
        bool percentDamage, Compensation rollback)
    {
        // 关隘切换会替换整份共享剧本，进出两侧都需要恢复原始个性值。
        if (PreviousExe.SupportsEffects && gateChanged &&
            PercentDamageTraitValues.Apply(dataPath, false) is { } restoreOriginal)
            rollback.Add("切换前的 040 数值", restoreOriginal);

        var gate = GateService.ApplyChange(Root, Gate, out var scenario);
        if (gate.Changed) rollback.Add("关隘", gate.Rollback);
        var adjacency = store.ApplyChange(Adjacency, scenario);
        if (adjacency.Changed) rollback.Add("邻接", adjacency.Rollback);
        if (PreviousExe.SupportsEffects &&
            PercentDamageTraitValues.Apply(dataPath, percentDamage) is { } restoreCurrent)
            rollback.Add("040 个性数值", restoreCurrent);

        if (ManageTradePriority &&
            TradePriorityService.ApplyChange(Root, TradePriority) is { Changed: true } change)
            rollback.Add("海外交易", () => TradePriorityService.Rollback(Root, change));
    }

    private void ApplyExecutable(bool exeNeedsSave, Compensation rollback)
    {
        if (!exeNeedsSave) return;
        PatchService.Save(Exe, false, false, false, false, Gate, Tooltip, Effects);
        rollback.Add("主程序", () => PatchService.Save(Exe, PreviousExe.Hook,
            PreviousExe.Yangping, PreviousExe.Heart, PreviousExe.Policy,
            PreviousExe.Gate, PreviousExe.Tooltip, PreviousExe.Effects));
    }
}
