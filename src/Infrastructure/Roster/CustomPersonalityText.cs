using System.Buffers.Binary;
using QuhaiPersonalityEditor;

namespace LiKanhaiTools;

internal static class CustomPersonalityText
{
    private static readonly string[] FormationNames = ["", "", "突骑", "射手", "盾卫", "虎铠", "大戟", "铁车"];

    public static string Describe(ReadOnlySpan<byte> record) =>
        DescribeCore(record, null);

    public static string Describe(ReadOnlySpan<byte> record, EffectBindings applied) => DescribeCore(record, applied);

    private static string DescribeCore(ReadOnlySpan<byte> record, EffectBindings? applied)
    {
        byte first = record[47], second = record[48];
        int parameter = BinaryPrimitives.ReadInt32LittleEndian(record[55..]);
        var conditions = DescribeConditions(first, second, parameter);
        var effects = new List<string>();
        for (int at = 49; at <= 52; at += 3)
        {
            byte id = record[at];
            if (id != 0) effects.Add(DescribeEffect(id, BinaryPrimitives.ReadInt16LittleEndian(record[(at + 1)..]), applied));
        }
        return $"条件　{(conditions.Count == 0 ? "无" : string.Join("、", conditions))}\n" +
            $"效果　{(effects.Count == 0 ? "无" : string.Join("；", effects))}";
    }

    private static List<string> DescribeConditions(byte first, byte second, int parameter)
    {
        var conditions = new List<string>();
        foreach (byte id in new[] { first, second }.Where(id => id != 0).Distinct())
            conditions.Add(DescribeCondition(id, parameter, first == 20 || second == 20));
        if (first == 1 && second == 37 && parameter >= 2 && parameter < FormationNames.Length)
            conditions.Add($"阵型为{FormationNames[parameter]}");
        else if (parameter != 0 && first is not (20 or 9 or 10) && second is not (20 or 9 or 10))
            conditions.Add($"扩展参数 {parameter}");
        return conditions;
    }

    private static string DescribeCondition(byte id, int parameter, bool hasTroopThreshold) => id switch
    {
        20 => $"兵力低于 {parameter} 人",
        9 or 10 when parameter > 0 && !hasTroopThreshold =>
            $"{parameter} 格内{(id == 9 ? "友军" : "敌军")}",
        _ => PersonalityCatalog.ConditionName(id)
    };

    private static string DescribeEffect(byte id, int value, EffectBindings? applied)
    {
        if (applied == null)
            return PersonalityEffectDefinitions.FindDefault(id)?.Preview(value) ?? DescribeOriginal(id, value);
        if (applied.Definition(id) is { } item)
            return item.Preview(value) ?? $"{item.Name}（数值 {value}）";
        if (PersonalityEffectDefinitions.FindDefault(id) != null)
            return $"{id:D3} 原值（数值 {value}，未确认扩展效果）";
        return DescribeOriginal(id, value);
    }

    private static string DescribeOriginal(byte id, int value) => id switch
    {
        >= 4 and <= 8 or 19 => $"{PersonalityEffectsCatalog.EffectName(id).Replace("增减", "")} {value * 5:+0;-0;0}%",
        21 or 22 or 23 or 24 or 51 or 53 or 54 or 55 or 81 when value == 1 => PersonalityEffectsCatalog.EffectName(id),
        _ => $"{PersonalityEffectsCatalog.EffectName(id)}（数值 {value}）"
    };
}
