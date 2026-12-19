namespace LiKanhaiTools;

internal static class LiveRecordRules
{
    internal static string? TextError(string name, string value, uint min, uint max) =>
        value.Length < min || value.Length > max || value.Any(char.IsControl) ||
        (min > 0 && string.IsNullOrWhiteSpace(value)) ? $"{name}须填写 {min}–{max} 个字。" : null;

    internal static string? SignedWordError(string name, string value, out short number) =>
        short.TryParse(value, out number) ? null : $"{name}须为 {short.MinValue}–{short.MaxValue} 的整数。";

    internal static string? NumberError(string name, string value, uint min, uint max,
        Func<IEnumerable<uint>?> choices, out uint number)
    {
        if (!uint.TryParse(value, out number) || number < min || number > max)
            return $"{name}须为 {min}–{max} 的整数。";
        // 表单使用已冻结的选项，提交时使用当前可选项。没有限制与没有可选项含义不同。
        return choices() is { } options && !options.Contains(number) ? $"{name}须选用当前战局中的有效编号。" : null;
    }

    internal static void RequireSeparateAdvisor(IReadOnlyDictionary<string, string> input, string original)
    {
        if (input.TryGetValue("军师", out var value) && value != original)
            throw new InvalidDataException("请分开应用君主和军师的修改。");
    }

    internal static void RequireSeparateGovernor(IReadOnlyDictionary<string, string> input, string appointment,
        Func<string> original)
    {
        if (input.TryGetValue(appointment, out var value) && original() != value)
            throw new InvalidDataException("请分开应用据点归属和任免的修改。");
    }

    internal static void RequireSeparateDistrict(IReadOnlyDictionary<string, string> input, string field,
        string district, string original)
    {
        if (field == "势力" && input.TryGetValue(district, out var value) && value != original)
            throw new InvalidDataException("调整城市归属时，请选择「势力」或「军团」其中一项。");
    }
}
