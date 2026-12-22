using System.Text.Json;
using System.Text.Json.Nodes;
using LiKanhaiTools.Native.Compatibility;

namespace LiKanhaiTools.Native.Records.Interaction;

internal sealed record RecordFeatureSettings(string GamePath, string DatabasePath, string Campaign,
    bool CaptureHook, bool FullSnapshots = false);

/// <summary>
/// Reads/writes the legacy features/records/config.json. Writes keep the legacy portable-path
/// semantics (paths inside the recorder directory are stored relative with '/'), preserve
/// unknown fields, and take a .kanhai-native-backup copy before replacing the file.
/// </summary>
internal static class RecordSettingsStore
{
    public static string FeatureDirectory(string installDirectory) =>
        Path.Combine(installDirectory, "features", "records");

    public static string ConfigPath(string installDirectory) =>
        Path.Combine(FeatureDirectory(installDirectory), "config.json");

    public static RecordFeatureSettings Read(string installDirectory, string? selectedGamePath = null)
    {
        // Keep reading through the shared compatibility layer so both pages agree on defaults.
        var settings = LegacySettingsReader.ReadRecords(installDirectory, selectedGamePath);
        return new RecordFeatureSettings(settings.GamePath, settings.DatabasePath, settings.Campaign ?? "",
            settings.CaptureHook, settings.FullSnapshots);
    }

    public static void Save(string installDirectory, RecordFeatureSettings settings)
    {
        string featureDirectory = FeatureDirectory(installDirectory);
        string path = ConfigPath(installDirectory);
        Directory.CreateDirectory(featureDirectory);
        bool exists = File.Exists(path);
        JsonObject root;
        if (exists)
        {
            root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                ?? throw new JsonException("旧战绩配置文件不是 JSON 对象，未修改原文件。");
        }
        else
        {
            root = new JsonObject();
        }
        root["exe"] = PortablePath(featureDirectory, settings.GamePath);
        root["db"] = PortablePath(featureDirectory, settings.DatabasePath);
        root["campaign"] = settings.Campaign;
        root["capture_hook"] = settings.CaptureHook;
        root["full_snapshots"] = settings.FullSnapshots;
        string temp = path + ".native-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            if (exists) File.Copy(path, path + ".kanhai-native-backup", overwrite: true);
            File.Move(temp, path, overwrite: exists);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    /// <summary>app.py portable_path: keep paths under the recorder directory relative, otherwise absolute.</summary>
    internal static string PortablePath(string baseDirectory, string? value)
    {
        string text = (value ?? "").Trim();
        if (text.Length == 0) return "";
        try
        {
            string full = Path.GetFullPath(text);
            string root = Path.GetFullPath(baseDirectory).TrimEnd(Path.DirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return full[root.Length..].Replace('\\', '/');
            // app.py keeps absolute paths as str(path), i.e. native backslashes on Windows.
            return full;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return text;
        }
    }
}
