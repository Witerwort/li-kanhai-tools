namespace LiKanhaiTools;

internal static class OfficerRelations
{
    // 血缘、结义字段是组号，不能按武将编号解读。
    public const int ImportAffinity = 0x4B;
    public static IEnumerable<(string Label, int Offset, int Count)> Direct(bool custom)
    {
        foreach (var field in Common(custom)) yield return field;
        if (custom) yield return ("导入相性参考", ImportAffinity, 1);
    }

    public static IEnumerable<(string Label, int Offset, int Count)> Common(bool custom)
    {
        yield return ("父亲", custom ? 0x43 : 0x11A, 1);
        yield return ("母亲", custom ? 0x45 : 0x11C, 1);
        yield return ("配偶", custom ? 0x47 : 0xD0, 1);
        yield return ("亲爱武将", custom ? 0x4E : 0x120, 8);
        yield return ("厌恶武将", custom ? 0x5E : 0x130, 8);
    }
}
