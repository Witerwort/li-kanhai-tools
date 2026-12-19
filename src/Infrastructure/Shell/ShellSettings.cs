using System.Text.Json;

namespace LiKanhaiTools;

internal sealed class ShellSettings(string directory) : IShellSettings
{
    private sealed record Paths(string Root, string Exe);
    private string Config => Path.Combine(directory, "kanhai-config.json");
    private string Legacy => Path.Combine(directory, "features", "records", "config.json");

    public string ReadExe()
    {
        try { return JsonSerializer.Deserialize<Paths>(File.ReadAllText(Config))?.Exe ?? ""; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"读取启动配置失败：{ex.Message}");
            return "";
        }
    }

    public void Save(string root, string exe)
    {
        var config = JsonObjectFile.Read(Config);
        config["Root"] = root;
        config["Exe"] = exe;
        JsonObjectFile.Save(Config, config);
        if (File.Exists(Legacy) && !string.IsNullOrWhiteSpace(exe) && SyncLegacy(exe) is { } warning)
            System.Diagnostics.Trace.WriteLine(warning);
    }

    public string? SyncLegacy(string exe)
    {
        if (!Directory.Exists(Path.GetDirectoryName(Legacy))) return null;
        try
        {
            var data = JsonObjectFile.Read(Legacy);
            data["exe"] = exe;
            data["campaign"] ??= "新存档";
            data["db"] ??= "data/war_records.sqlite3";
            data["capture_hook"] ??= true;
            JsonObjectFile.Save(Legacy, data);
            return null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return ex.Message;
        }
    }
}
