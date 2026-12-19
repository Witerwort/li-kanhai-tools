namespace LiKanhaiTools;

internal static class CapacityRules
{
    public static bool Valid(int[]? initial, int[]? maximum) =>
        initial?.Length == 30 && maximum?.Length == 30 &&
        Enumerable.Range(0, 30).All(i => initial[i] >= 0 && initial[i] <= maximum[i] && maximum[i] <= 7);

    public static bool Parse(string text, out int value) =>
        int.TryParse(text, out value) && value is >= 0 and <= 7;
}
