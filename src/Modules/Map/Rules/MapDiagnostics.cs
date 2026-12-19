namespace LiKanhaiTools;

internal static class MapDiagnostics
{
    public static string LastError(string errors) =>
        errors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault()
        ?? "请检查 Python 环境以及游戏资源是否完整。";
}
