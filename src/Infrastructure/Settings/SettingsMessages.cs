namespace LiKanhaiTools;

internal static class SettingsMessages
{
    public static EffectBindings Bindings(PersonalityEffects effects)
    {
        var result = EffectBindings.Empty;
        foreach (var item in PersonalityEffectDefinitions.All)
            if (item.DefaultId.HasValue && Flag(item.Key) is { } flag && effects.HasFlag(flag))
                result = result.With(PersonalityEffectDefinitions.DefaultId(item.Key), item.Key);
        return result;
    }

    public static PersonalityEffects Flags(EffectBindings bindings, bool officer)
    {
        bindings.EnsureExecutableLayout();
        var flags = officer ? PersonalityEffects.CustomOfficerSelection : PersonalityEffects.None;
        foreach (var item in bindings.Definitions)
            if (bindings.Id(item.Key) != null)
                flags |= Flag(item.Key) ?? throw new InvalidDataException("个性效果尚无执行器。");
        return flags;
    }

    public static string Describe(bool hook, bool yangping, bool heart, bool policy, bool gate,
        bool unitOnly, bool tooltip)
    {
        string monitor = unitOnly ? "部队钩子（缺少城市钩子）" : "战绩监控（部队+城市钩子）";
        var parts = Switches(hook ? monitor : null, yangping, heart, policy, gate, tooltip);
        return parts.Count == 0 ? "未启用" : "已启用：" + string.Join(" + ", parts);
    }

    public static string SaveMessage(bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip,
        PersonalityEffects effects, string prefix, string backup) =>
        SaveMessage(hook, yangping, heart, policy, gate, tooltip, Bindings(effects),
            effects.HasFlag(PersonalityEffects.CustomOfficerSelection), prefix, backup);

    public static string SaveMessage(bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip,
        EffectBindings bindings, bool officerSelection, string prefix, string backup)
    {
        var parts = Switches(hook ? "战绩监控" : null, yangping, heart, policy, gate, tooltip);
        foreach (var effect in PersonalityEffectDefinitions.All)
            if (bindings.Id(effect.Key) is byte id)
                parts.Add(effect.Label(id));
        if (officerSelection) parts.Add("新武将自建个性选择");
        string state = parts.Count == 0
            ? "已保存：所有开关关闭，EXE 已恢复原版"
            : "已保存：" + string.Join(" + ", parts);
        return prefix + state + "；原版备份：" + backup;
    }

    private static PersonalityEffects? Flag(PersonalityEffectKey key) => key switch
    {
        PersonalityEffectKey.PercentDamageReduction => PersonalityEffects.PercentDamageReduction,
        PersonalityEffectKey.TacticDamageReduction => PersonalityEffects.TacticDamageReduction,
        PersonalityEffectKey.ConfusionOnNormalHit => PersonalityEffects.ConfusionOnNormalHit,
        PersonalityEffectKey.MoraleOnHit => PersonalityEffects.MoraleOnHit,
        PersonalityEffectKey.Range => PersonalityEffects.Range,
        >= PersonalityEffectKey.Reflect and <= PersonalityEffectKey.LastPlan => PersonalityEffects.BattleTraits,
        _ => null
    };

    private static List<string> Switches(string? monitor, bool yangping, bool heart, bool policy,
        bool gate, bool tooltip)
    {
        var parts = new List<string>();
        if (monitor is not null) parts.Add(monitor);
        if (yangping) parts.Add("梓潼屯兵修复");
        if (heart) parts.Add("随机内心");
        if (policy) parts.Add("施政优化");
        if (gate) parts.Add("关隘地区化");
        if (tooltip) parts.Add("战法提示保护");
        return parts;
    }
}
