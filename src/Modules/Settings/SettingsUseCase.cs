namespace LiKanhaiTools;

internal interface ISettingsUseCase<TState, TRequest>
{
    TState Read(string root, string exe, string dataPath);
    Task<string> ApplyAsync(TRequest request);
}

internal sealed class SettingsUseCase<TState, TRequest>(IShellSettings settings,
    Func<string, string, string, TState> inspect, Func<TRequest, string> execute, Func<TRequest, string> executable) : ISettingsUseCase<TState, TRequest>
{
    public TState Read(string root, string exe, string dataPath) =>
        inspect(root, exe, dataPath);

    public Task<string> ApplyAsync(TRequest request) => Task.Run(() =>
    {
        var message = execute(request);
        var warning = settings.SyncLegacy(executable(request));
        return warning is null ? message : message + "；旧战绩配置未同步：" + warning;
    });
}

internal sealed record SettingsDraft
{
    public string Root { get; init; } = "";
    public string Exe { get; init; } = "";
    public Dictionary<int, int> Weights { get; init; } = [];
    public int[] Curve { get; init; } = [];
    public bool TradePriority { get; init; }
    public bool TradeSupported { get; init; }
    public bool ManageTradePriority { get; init; }
    public bool SupportsEffects { get; init; }
    public bool Previous040 { get; init; }
    public bool EditingBinding { get; init; }
    public EffectBindings Bindings { get; init; } = EffectBindings.Empty;
    public bool Percent040 => Bindings.UsesHistorical040;
    public bool? CustomTraits28 { get; init; }
    public bool OfficerSelection { get; init; }

    public T[] SelectedEffects<T>(T percent040, T tacticReduction, T confusion, T morale, T range, T officerSelection)
    {
        Bindings.EnsureExecutableLayout();
        List<T> effects = [];
        if (Bindings.Id(PersonalityEffectKey.PercentDamageReduction) != null) effects.Add(percent040);
        if (Bindings.Id(PersonalityEffectKey.TacticDamageReduction) != null) effects.Add(tacticReduction);
        if (Bindings.Id(PersonalityEffectKey.ConfusionOnNormalHit) != null) effects.Add(confusion);
        if (Bindings.Id(PersonalityEffectKey.MoraleOnHit) != null) effects.Add(morale);
        if (Bindings.Id(PersonalityEffectKey.Range) != null) effects.Add(range);
        if (OfficerSelection) effects.Add(officerSelection);
        return effects.ToArray();
    }
    public string? SharedDataIssue { get; init; }
    public bool Adjacency { get; init; }
    public bool Hook { get; init; }
    public bool Yangping { get; init; }
    public bool Heart { get; init; }
    public bool Policy { get; init; }
    public bool Gate { get; init; }
    public bool FakeNews { get; init; }
    public bool SpeedFour { get; init; }
    public bool DamageRepair { get; init; }
    public bool CustomSuccession { get; init; }
    public bool BattlefieldAI { get; init; }
    public bool GateGarrison { get; init; }
    public bool CityShuffle { get; init; }
    public bool Mufu { get; init; }
    public bool ObserverSave { get; init; }
    public bool Alliance { get; init; }
    public AllianceOptions AllianceOptions { get; init; } = new();
    public LegionSettings Legion { get; init; } = new();
    public bool Tooltip { get; init; }
}

internal sealed class SettingsEditor
{
    public bool IsSaving { get; private set; }

    public static Dictionary<int, int> WeightsForPath(IReadOnlyDictionary<int, int>? loaded,
        IReadOnlyDictionary<int, int> defaults) => new(loaded ?? defaults);

    public Task<string> SaveAsync(SettingsDraft draft, Func<string, bool> exists,
        Func<bool> editing, Func<bool> dirty, Func<SettingsDraft, Task<string>> apply,
        Func<bool> current, Action refreshTraits, Action refresh) =>
        SaveAndReloadAsync(draft, exists, editing, dirty, apply, current, refreshTraits,
            () => { refresh(); return Task.CompletedTask; });

    private static string? ValidateSettings(SettingsDraft input, Func<string, bool> exists,
        Func<bool> editing, Func<bool> dirty, out bool updateTraits)
    {
        updateTraits = false;
        if (string.IsNullOrWhiteSpace(input.Exe) || !exists(input.Exe)) return "请先选择游戏主程序。";
        if (input.SharedDataIssue is { } issue) return issue;
        if (input.Curve.Length != 6 || input.Curve.Any(point => point is < 1 or > 100))
            return "请输入1～100的整数成功率。";
        if (input.Weights.Values.Any(value => value is < 0 or > 100)) return "施政效果权重必须是 0–100 的整数。";
        if (input.Alliance) _ = input.AllianceOptions.AsHomecoming();
        input.Bindings.EnsureExecutableLayout();
        updateTraits = SettingsGuard.RefreshTraits(input.SupportsEffects, input.Previous040, input.Percent040);
        if (SettingsGuard.HasConflict(updateTraits, editing, dirty))
            return "请先保存或还原固定个性页面的改动，再应用 040 开关。";
        return null;
    }

    public async Task<string> SaveAndReloadAsync(SettingsDraft draft, Func<string, bool> exists,
        Func<bool> editing, Func<bool> dirty, Func<SettingsDraft, Task<string>> apply,
        Func<bool> current, Action refreshTraits, Func<Task> refresh)
    {
        if (IsSaving) return "正在校验并保存…";
        IsSaving = true;
        try
        {
            const string changed = "游戏路径已变化，请重新读取设置。";
            if (!current()) return changed;
            var input = draft with
            {
                Weights = new(draft.Weights),
                Curve = draft.Curve.ToArray(),
                ManageTradePriority = SettingsGuard.ManageTrade(draft.TradeSupported, draft.TradePriority)
            };
            if (ValidateSettings(input, exists, editing, dirty, out bool updateTraits) is string invalid) return invalid;
            if (!current()) return changed;
            string message = await apply(input);
            if (!current()) return "原路径已保存。当前路径已变化，请重新读取设置。";
            try
            {
                if (updateTraits) refreshTraits();
                if (current()) await refresh();
                return message;
            }
            catch (Exception error)
            {
                return message + "；已保存，但刷新失败：" + error.Message;
            }
        }
        catch (Exception error)
        {
            return "保存失败：" + error.Message;
        }
        finally { IsSaving = false; }
    }
}

// The application consumes plain inspection data, never controls or native adapters.
internal sealed record SettingsAvailability
{
    public bool HasExe { get; init; }
    public bool SupportsEffects { get; init; }
    public string Detail { get; init; } = "";
    public bool GateKnown { get; init; }
    public bool GateData { get; init; }
    public bool GateExe { get; init; }
    public string GateDescription { get; init; } = "";
    public bool TradeSupported { get; init; }
    public string TradeMessage { get; init; } = "";
    public string? BattleIssue { get; init; }
    public string? BattlefieldIssue { get; init; }
    public bool SavedBattlefield { get; init; }
    public string? AdjacencyIssue { get; init; }
    public string? MufuStatus { get; init; }
    public bool Installed { get; init; }
    public bool HasSavedHearts { get; init; }
    public bool Mufu { get; init; }
    public bool PreviousTooltip { get; init; }
    public bool Hook { get; init; }
    public bool PreviousHook { get; init; }
    public bool Yangping { get; init; }
    public bool PreviousYangping { get; init; }
    public bool Heart { get; init; }
    public bool PreviousHeart { get; init; }
    public bool Policy { get; init; }
    public bool PreviousPolicy { get; init; }

    private string DllHint(bool selected, bool previous, string active, string legacy,
        string missing = "缺少原版备份，无法切换", string disabled = "未启用")
    {
        if (!HasExe) return "未选择游戏主程序";
        if (MissingBackup) return missing;
        if (Unknown) return Detail;
        if (selected) return Installed ? active : "已配置（保存后更新 DLL）";
        return previous ? legacy : disabled;
    }

    public string HookHint => DllHint(Hook, PreviousHook, "已启用（DLL）", "旧 EXE 钩子（保存后迁移为 DLL）");
    public string YangpingHint => DllHint(Yangping, PreviousYangping, "已启用（DLL，重启游戏生效）",
        "旧 EXE 补丁（保存后迁移为 DLL）");
    public string HeartHint => DllHint(Heart, PreviousHeart, "已启用（固定内心，重启生效）",
        "旧 EXE 补丁（保存后迁移为 DLL）", PreviousHeart ? "已包含随机内心（无法切换）" : "缺少原版备份",
        HasSavedHearts ? "已关闭（保留内心资料）" : "未启用");
    public string PolicyHint => DllHint(Policy, PreviousPolicy, $"已启用（DLL，{(Mufu ? 32 : 31)}项权重，自定义格子）",
        "旧 EXE 施政（保存后迁移为 DLL）", Policy ? "DLL 施政已启用" : "缺少原版备份");
    public string TooltipHint => !HasExe ? "未选择游戏主程序"
        : MissingBackup ? PreviousTooltip ? "已包含保护（无法切换）" : "缺少原版备份"
        : Unknown ? Detail : PreviousTooltip ? "已启用；重启游戏生效" : "未启用";

    public bool MissingBackup => SettingsGuard.MissingBackup(Detail);
    public bool Unknown => SettingsGuard.Unknown(HasExe, Detail);
    // DLL 更新后仍保留配置，也显示未迁移的旧版开关。
    public bool HookChecked => Hook || PreviousHook;
    public bool YangpingChecked => Yangping || PreviousYangping;
    public bool HeartChecked => Heart || PreviousHeart;
    public bool PolicyChecked => Policy || PreviousPolicy;
    public bool BattlefieldChecked => HasExe && SavedBattlefield;

    public bool GateEnabled => GateData && GateExe;
    public bool CanSetGate => !Unknown && GateKnown;
    public bool CanSetEffects => HasExe;
    public bool CanSetTrade => SettingsGuard.TradeAvailable(HasExe, TradeSupported);
    public bool CanSetBattlefield => HasExe && SettingsGuard.CanDisableExisting(BattlefieldIssue, SavedBattlefield);
    public string? GateWarning => !HasExe ? null : !GateKnown
        ? "无法识别关隘数据，请检查游戏目录和关隘备份。" : Unknown ? Detail : null;
    public string? TooltipWarning => HasExe && Unknown ? Detail : null;
    public string? TradeWarning => HasExe && !TradeSupported ? TradeMessage : null;
    public string? AdjacencyWarning => HasExe ? AdjacencyIssue : null;
    public string? SharedDataIssue => !HasExe ? null
        : !string.IsNullOrWhiteSpace(AdjacencyIssue) ? "无法识别邻接数据，请重新读取功能设置。"
        : !GateKnown ? "无法识别关隘数据，请重新读取功能设置。" : null;
    public string? MufuWarning => MufuStatus?.StartsWith("备份状态异常", StringComparison.Ordinal) == true
        ? MufuStatus : null;
    public string EffectsHint => !HasExe ? "请先选择游戏主程序" : "退出游戏后保存，重启游戏生效";
    public string GateHint => !HasExe ? "未选择游戏主程序"
        : MissingBackup ? GateExe ? "已包含关隘地区化（无法切换）" : "缺少原版备份"
        : Unknown ? "当前主程序无法切换；数据：" + GateDescription
        : GateEnabled ? "已启用：数据与当前主程序"
        : GateData ? "数据已地区化；当前主程序未打补丁（保存后补齐）"
        : GateExe ? "当前主程序已打补丁；数据未地区化（保存后恢复）"
        : "未启用（保留原始关隘）";
}
