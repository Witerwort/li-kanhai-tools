namespace LiKanhaiTools;

internal static class FormationFields
{
    public static string Format(string field, int value) => field switch
    {
        "mobility" => Math.Clamp(value, 1, 30).ToString(),
        "capture3" or "capture5" when value == 0 => "",
        _ => value.ToString()
    };

    public static string Normalize(string field, string text) =>
        field is "capture3" or "capture5" && string.IsNullOrWhiteSpace(text) ? "0" : text.Trim();

    public static bool InRange(string field, int value) => field != "mobility" || value is >= 1 and <= 30;
}
