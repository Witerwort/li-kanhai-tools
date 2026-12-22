using static LiKanhaiTools.PatchService;

namespace LiKanhaiTools;

// 只读识别现有状态。备份存在时按原顺序尝试组合，缺少备份时只报告能确认的状态。
internal static class FeatureInspection
{
    internal static State Detect(byte[] current, byte[] original)
    {
        if (current.SequenceEqual(original)) return State.Unpatched;
        try
        {
            _ = RestoreWithBackup(current, original);
            if (current.SequenceEqual(ApplyBoth(original))) return State.Both;
            if (current.SequenceEqual(ApplyUnit(original))) return State.UnitOnly;
        }
        catch (InvalidDataException)
        {
            return State.Unknown;
        }
        return State.Unknown;
    }

    internal static string Inspect(byte[] current, string backup)
    {
        if (File.Exists(backup))
        {
            var original = File.ReadAllBytes(backup);
            switch (Detect(current, original))
            {
                case State.Both:
                    return "已启用部队+城市钩子；备份已核对，可安全恢复。";
                case State.UnitOnly:
                    return "已启用部队钩子（缺少城市钩子）；可升级为两个钩子。";
                case State.Unpatched:
                    return "未启用；关键字节校验通过，可启用钩子（版本非标准亦允许）。";
                default:
                    return "当前 EXE 与原版备份不匹配（例如用曲海启动器更新过主程序）；如确认当前主程序没有本工具补丁，可点「重建备份」。";
            }
        }
        if (IsPristine(current))
        {
            return "未启用；关键字节校验通过，首次启用时会创建完整备份。";
        }
        try
        {
            _ = StripStrict(current);
            bool unitOnly = IsCityOriginal(current);
            return unitOnly
                ? "已启用部队钩子（缺少城市钩子）；可升级为两个钩子。"
                : "已启用部队+城市钩子；检测到原有钩子，可校验并恢复。";
        }
        catch (InvalidDataException)
        {
        }
        return "版本不匹配或已经修改；无法安全切换。";
    }

    internal static FeatureState? TryMatchCore(byte[] current, byte[] original)
    {
        if (AbilityTooltipPatch.IsApplied(original)) return null;
        bool heart = HeartPatch.IsApplied(current);
        bool tooltip = AbilityTooltipPatch.IsApplied(current);
        bool observer = ObserverSavePatch.IsApplied(current);
        // Recreate the complete combination in Save's exact order. Stripping
        // .heart and guessing the previous PE headers caused false mismatches.
        bool policy = PolicyPatch.IsApplied(current);
        bool gate = GatePatch.IsApplied(current);
        bool legacyGate = gate && GatePatch.NeedsRepair(current);
        byte[] Target(bool hook, bool yangping, bool unitOnly = false)
        {
            var target = original;
            if (hook) target = unitOnly ? ApplyUnit(target) : ApplyBoth(target);
            if (yangping) target = YangpingPatch.Apply(target);
            if (policy) target = PolicyPatch.Apply(target);
            if (gate) target = legacyGate ? GatePatch.ApplyLegacy(target) : GatePatch.Apply(target);
            if (heart) target = HeartPatch.Apply(target);
            if (tooltip) target = AbilityTooltipPatch.Apply(target);
            if (observer) target = ObserverSavePatch.Apply(target);
            return target;
        }
        var plain = Target(false, false);
        if (current.SequenceEqual(plain))
            return new FeatureState(false, false, heart, policy, gate, Describe(false, false, heart, policy, gate, tooltip: tooltip), tooltip);
        var yangping = Target(false, true);
        if (current.SequenceEqual(yangping))
            return new FeatureState(false, true, heart, policy, gate, Describe(false, true, heart, policy, gate, tooltip: tooltip), tooltip);
        var both = Target(true, false);
        if (current.SequenceEqual(both))
            return new FeatureState(true, false, heart, policy, gate, Describe(true, false, heart, policy, gate, tooltip: tooltip), tooltip);
        var yangpingBoth = Target(true, true);
        if (current.SequenceEqual(yangpingBoth))
            return new FeatureState(true, true, heart, policy, gate, Describe(true, true, heart, policy, gate, tooltip: tooltip), tooltip);
        var unit = Target(true, false, unitOnly: true);
        if (current.SequenceEqual(unit))
            return new FeatureState(true, false, heart, policy, gate, Describe(true, false, heart, policy, gate, unitOnly: true, tooltip: tooltip), tooltip);
        var yangpingUnit = Target(true, true, unitOnly: true);
        if (current.SequenceEqual(yangpingUnit))
            return new FeatureState(true, true, heart, policy, gate, Describe(true, true, heart, policy, gate, unitOnly: true, tooltip: tooltip), tooltip);
        return null;
    }

    internal static FeatureState InspectFeatures(byte[] current, string backup, PersonalityEffects effects, bool partialEffects)
    {
        if (partialEffects)
            return new FeatureState(false, false, false, false, false, "个性效果补丁不完整，无法继续切换。", Effects: effects)
                { IncompleteEffects = true };
        return File.Exists(backup)
            ? InspectWithBackup(current, File.ReadAllBytes(backup), effects)
            : InspectWithoutBackup(current, effects);
    }

    private static FeatureState InspectWithBackup(byte[] current, byte[] original, PersonalityEffects effects)
    {
        var matched = TryMatch(current, original);
        if (matched is not null) return matched;
        if (AllianceNativePatch.HasTraces(current))
            return new(false, false, false, false, false, "败军归途原版备份缺失或状态不匹配，无法安全切换。");
        if (ObserverSavePatch.HasTraces(current))
            return new(false, false, false, false, false, "自动操控保存与原版备份不匹配，无法继续切换。");
        if (GatePatch.IsApplied(current))
            return new FeatureState(false, false, false, false, false, "关隘主程序与原版备份不匹配，无法安全修复。", Effects: effects);
        if (effects != PersonalityEffects.None)
            return new FeatureState(false, false, false, false, false,
                "个性效果补丁与原版备份不匹配。", Effects: effects);
        if (AbilityTooltipPatch.IsApplied(current))
            return new FeatureState(false, false, false, false, false,
                "战法提示保护与原版备份不匹配；请恢复对应备份后再切换。", true);
        // 兼容旧布局（六节施政，或旧版可写属性错误的单 .gov）：保存时从备份重建。
        if (PolicyPatch.IsApplied(current) || PolicyPatch.IsLegacyApplied(current))
        {
            bool legacyHeart = HeartPatch.IsApplied(current);
            bool legacyYangping = YangpingPatch.IsApplied(current);
            bool legacyHook = !IsUnitOriginal(current)
                || !IsCityOriginal(current);
            string suffix = PolicyPatch.IsLegacyApplied(current) ? "旧版六节施政" : "旧版施政布局";
            return new FeatureState(legacyHook, legacyYangping, legacyHeart, true, false,
                Describe(legacyHook, legacyYangping, legacyHeart, true, false) + $"（{suffix}，保存后升级）");
        }
        return new FeatureState(false, false, false, false, false, "当前 EXE 与原版备份不匹配（备份可能属于另一版本）；请移走同名 .siege-backup 或改用对应版本的 EXE。");
    }

    private static FeatureState InspectWithoutBackup(byte[] current, PersonalityEffects effects)
    {
        if (AllianceNativePatch.HasTraces(current))
            return new(false, false, false, false, false, "败军归途原版备份缺失或状态不匹配，无法安全切换。");
        if (ObserverSavePatch.HasTraces(current))
            return new(false, false, false, false, false, "自动操控保存缺少原版备份，无法继续切换。");
        if (effects != PersonalityEffects.None)
            return new FeatureState(false, false, false, false, false,
                "已应用个性效果补丁；缺少原版备份，无法继续切换。", Effects: effects);
        bool missingTooltip = AbilityTooltipPatch.IsApplied(current);
        bool missingHeart = HeartPatch.IsApplied(current);
        bool missingPolicy = PolicyPatch.IsApplied(current) || PolicyPatch.IsLegacyApplied(current);
        bool missingGate = GatePatch.IsApplied(current);
        if (missingHeart || missingPolicy || missingGate || missingTooltip)
        {
            return MissingBackup(missingHeart, missingPolicy, missingGate, missingTooltip);
        }
        if (IsPristine(current))
            return new FeatureState(false, false, false, false, false, "未启用；首次保存时会创建唯一的原版备份。",
                SupportsEffects: SupportsEffects(current)) { SupportsObserverSave = ObserverSavePatch.Supports(current), SupportsAlliance = AllianceNativePatch.Trusted(current, false) };
        if (YangpingPatch.IsApplied(current))
            return new FeatureState(false, true, false, false, false, "已应用梓潼屯兵修复；缺少原版备份，无法继续切换。");
        try
        {
            _ = StripStrict(current);
            bool unitHooked = !IsUnitOriginal(current);
            bool cityHooked = !IsCityOriginal(current);
            return new FeatureState(unitHooked || cityHooked, false, false, false, false,
                Describe(unitHooked || cityHooked, false, false, false, false, unitOnly: !cityHooked));
        }
        catch (InvalidDataException)
        {
        }
        return new FeatureState(false, false, false, false, false, "当前 EXE 结构不匹配（钩子点或原始指令不同），已停止切换。",
            SupportsEffects: SupportsEffects(current));
    }

    private static FeatureState MissingBackup(bool missingHeart, bool missingPolicy, bool missingGate, bool missingTooltip)
    {
        var missing = new List<string>();
        if (missingHeart) missing.Add("随机内心");
        if (missingPolicy) missing.Add("施政优化");
        if (missingGate) missing.Add("关隘地区化");
        if (missingTooltip) missing.Add("战法提示保护");
        return new FeatureState(false, false, missingHeart, missingPolicy, missingGate,
            $"已应用{string.Join(" + ", missing)}；缺少原版备份，无法继续切换。", missingTooltip);
    }
}
