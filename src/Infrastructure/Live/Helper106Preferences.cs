using System.IO;
using System.Text.Json.Nodes;

namespace LiKanhaiTools;

internal sealed record Helper106Prefs(
    int DeathThreshold = 90,
    double DeathOverlayWidth = 334,
    double PowerOverlayWidth = 360,
    double OverlayOpacity = 0.90,
    bool OverlayTopmost = true);

internal static class Helper106Preferences
{
    private static string FilePath(string baseDirectory) =>
        Path.Combine(baseDirectory, "features", "helper106", "settings.json");

    public static Helper106Prefs Load(string baseDirectory)
    {
        string path = FilePath(baseDirectory);
        if (!File.Exists(path)) return new Helper106Prefs();
        var root = JsonObjectFile.Read(path);
        int threshold = ClampInt(ReadInt(root, "deathThreshold", 90), 0, 255);
        double deathWidth = ClampDouble(ReadDouble(root, "deathOverlayWidth", 334), 240, 760);
        double powerWidth = ClampDouble(ReadDouble(root, "powerOverlayWidth", 360), 260, 760);
        double opacity = ClampDouble(ReadDouble(root, "overlayOpacity", 0.90), 0.45, 1.0);
        bool topmost = root["overlayTopmost"] is JsonValue v && v.TryGetValue<bool>(out bool b) ? b : true;
        return new Helper106Prefs(threshold, deathWidth, powerWidth, opacity, topmost);
    }

    public static void Save(string baseDirectory, Helper106Prefs prefs)
    {
        string path = FilePath(baseDirectory);
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var root = JsonObjectFile.Read(path);
        root["deathThreshold"] = ClampInt(prefs.DeathThreshold, 0, 255);
        root["deathOverlayWidth"] = Math.Round(ClampDouble(prefs.DeathOverlayWidth, 240, 760), 0);
        root["powerOverlayWidth"] = Math.Round(ClampDouble(prefs.PowerOverlayWidth, 260, 760), 0);
        root["overlayOpacity"] = Math.Round(ClampDouble(prefs.OverlayOpacity, 0.45, 1.0), 2);
        root["overlayTopmost"] = prefs.OverlayTopmost;
        JsonObjectFile.Save(path, root);
    }

    private static int ReadInt(JsonObject root, string key, int fallback) =>
        root[key] is JsonValue v && v.TryGetValue<int>(out int n) ? n : fallback;

    private static double ReadDouble(JsonObject root, string key, double fallback) =>
        root[key] is JsonValue v && v.TryGetValue<double>(out double d) && double.IsFinite(d) ? d : fallback;

    private static int ClampInt(int value, int min, int max) => Math.Clamp(value, min, max);
    private static double ClampDouble(double value, double min, double max) => Math.Clamp(value, min, max);
}
