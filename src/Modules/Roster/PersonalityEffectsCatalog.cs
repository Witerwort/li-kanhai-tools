using QuhaiPersonalityEditor;

namespace LiKanhaiTools;

internal static class PersonalityEffectsCatalog
{
    internal static string EffectName(byte id) => id switch
    {
        89 => "普攻命中概率扣士气",
        105 => "射程增加",
        _ => PersonalityCatalog.EffectName(id)
    };
}
