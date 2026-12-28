using static LiKanhaiTools.PatchService;

namespace LiKanhaiTools;

internal static class FeatureInspection
{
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
        if (LocalPatchRecovery.SameImage(current, plain))
            return new FeatureState(false, false, heart, policy, gate, Describe(false, false, heart, policy, gate, tooltip: tooltip), tooltip);
        var yangping = Target(false, true);
        if (LocalPatchRecovery.SameImage(current, yangping))
            return new FeatureState(false, true, heart, policy, gate, Describe(false, true, heart, policy, gate, tooltip: tooltip), tooltip);
        var both = Target(true, false);
        if (LocalPatchRecovery.SameImage(current, both))
            return new FeatureState(true, false, heart, policy, gate, Describe(true, false, heart, policy, gate, tooltip: tooltip), tooltip);
        var yangpingBoth = Target(true, true);
        if (LocalPatchRecovery.SameImage(current, yangpingBoth))
            return new FeatureState(true, true, heart, policy, gate, Describe(true, true, heart, policy, gate, tooltip: tooltip), tooltip);
        var unit = Target(true, false, unitOnly: true);
        if (LocalPatchRecovery.SameImage(current, unit))
            return new FeatureState(true, false, heart, policy, gate, Describe(true, false, heart, policy, gate, unitOnly: true, tooltip: tooltip), tooltip);
        var yangpingUnit = Target(true, true, unitOnly: true);
        if (LocalPatchRecovery.SameImage(current, yangpingUnit))
            return new FeatureState(true, true, heart, policy, gate, Describe(true, true, heart, policy, gate, unitOnly: true, tooltip: tooltip), tooltip);
        return null;
    }
}
