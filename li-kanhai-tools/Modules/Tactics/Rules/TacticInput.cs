namespace LiKanhaiTools;

internal static class TacticInput
{
    public static string NormalizePath(string path) => path.Trim().Trim('"');

    public static bool MatchesPath(string path, string openedPath) =>
        string.Equals(NormalizePath(path), openedPath, StringComparison.Ordinal);

    public static string Name(string input)
    {
        string name = input.Trim();
        if (name.Length == 0) throw new InvalidOperationException("请先输入战法名称（1–4 个字）。");
        if (name.Length > 4) throw new InvalidOperationException("战法名称不能超过 4 个字。");
        return name;
    }

    public static string SafeFileName(string name)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
        return name;
    }

    public static int Number(double? value, int min, int max, int fallback)
    {
        if (value is not { } number || double.IsNaN(number)) return fallback;
        return Math.Clamp((int)Math.Round(number, MidpointRounding.AwayFromZero), min, max);
    }
}
