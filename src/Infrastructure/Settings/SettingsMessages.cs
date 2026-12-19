namespace LiKanhaiTools;

internal static class SettingsMessages
{
    public static string Describe(bool hook, bool yangping, bool heart, bool policy, bool gate,
        bool unitOnly, bool tooltip)
    {
        string monitor = unitOnly ? "部队钩子（缺少城市钩子）" : "战绩监控（部队+城市钩子）";
        var parts = Switches(hook ? monitor : null, yangping, heart, policy, gate, tooltip);
        return parts.Count == 0 ? "未启用" : "已启用：" + string.Join(" + ", parts);
    }

    public static string SaveMessage(bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip,
        PersonalityEffects effects, string prefix, string backup)
    {
        var parts = Switches(hook ? "战绩监控" : null, yangping, heart, policy, gate, tooltip);
        if (effects.HasFlag(PersonalityEffects.PercentDamageReduction)) parts.Add("040 百分比减伤");
        if (effects.HasFlag(PersonalityEffects.TacticDamageReduction)) parts.Add("041 战法减伤");
        if (effects.HasFlag(PersonalityEffects.ConfusionOnNormalHit)) parts.Add("042 受普攻使攻击者混乱");
        if (effects.HasFlag(PersonalityEffects.MoraleOnHit)) parts.Add("089 普攻削士气");
        if (effects.HasFlag(PersonalityEffects.Range)) parts.Add("105 射程增加");
        if (effects.HasFlag(PersonalityEffects.CustomOfficerSelection)) parts.Add("新武将自建个性选择");
        string state = parts.Count == 0
            ? "已保存：所有开关关闭，EXE 已恢复原版"
            : "已保存：" + string.Join(" + ", parts);
        return prefix + state + "；原版备份：" + backup;
    }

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
