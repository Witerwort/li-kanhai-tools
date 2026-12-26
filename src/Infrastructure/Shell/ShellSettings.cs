using System.Text.Json;
using System.Text.Json.Nodes;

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

    private static (JsonObject Values, string Key) TraitPreference(JsonObject config, string exe)
    {
        const string name = "CustomTraitsByExe";
        if (!config.ContainsKey(name)) config[name] = new JsonObject();
        if (config[name] is not JsonObject values)
            throw new InvalidDataException("自建个性偏好配置格式不正确，已保留原文件。");
        var fullPath = Path.GetFullPath(exe);
        string key = values.Select(pair => pair.Key)
            .SingleOrDefault(path => string.Equals(path, fullPath, StringComparison.OrdinalIgnoreCase)) ?? fullPath;
        if (values.ContainsKey(key) && (values[key] is not JsonValue value || !value.TryGetValue<bool>(out _)))
            throw new InvalidDataException("当前主程序的自建个性配置无效，已保留原文件。");
        return (values, key);
    }

    public bool ReadCustomTraitsPreference(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe)) return false;
        try
        {
            var (values, key) = TraitPreference(JsonObjectFile.Read(Config), exe);
            return values[key]?.GetValue<bool>() ?? false;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or
            InvalidDataException or ArgumentException or InvalidOperationException)
        {
            System.Diagnostics.Trace.WriteLine($"读取自建个性偏好失败：{ex.Message}");
            return false;
        }
    }

    public void SaveCustomTraitsPreference(string exe, bool enabled)
    {
        var config = JsonObjectFile.Read(Config);
        var (values, key) = TraitPreference(config, exe);
        values[key] = enabled;
        JsonObjectFile.Save(Config, config);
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

    public ThemeMode ReadThemeMode()
    {
        try
        {
            var config = JsonObjectFile.Read(Config);
            return config["ThemeMode"] is JsonValue value && value.TryGetValue<string>(out string? raw)
                ? ThemePreference.Parse(raw)
                : ThemeMode.System;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException)
        {
            System.Diagnostics.Trace.WriteLine($"读取主题配置失败：{ex.Message}");
            return ThemeMode.System;
        }
    }

    public void SaveThemeMode(ThemeMode mode)
    {
        var config = JsonObjectFile.Read(Config);
        config["ThemeMode"] = ThemePreference.Serialize(mode);
        JsonObjectFile.Save(Config, config);
    }
}
