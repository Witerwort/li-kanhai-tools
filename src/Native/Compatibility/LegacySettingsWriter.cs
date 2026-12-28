using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiKanhaiTools.Native.Compatibility;

/// <summary>Writes native settings to the legacy path while preserving unknown fields and a backup.</summary>
internal static class LegacySettingsWriter
{
    public static void SaveBiliCooldowns(string installDirectory, IReadOnlyDictionary<string, double> cooldowns)
        => SaveBiliObject(installDirectory, root => root["city_cooldowns"] = CooldownObject(cooldowns));

    public static void SaveBiliQuizDifficulty(string installDirectory, string difficulty)
    {
        if (difficulty is not ("normal" or "hard" or "expert"))
            throw new ArgumentException("问答难度无效。", nameof(difficulty));
        SaveBiliObject(installDirectory, root => root["quiz_difficulty"] = difficulty);
    }

    public static void SaveBiliSettings(string installDirectory, LegacySettingsReader.BiliSettings settings)
    {
        SaveBiliObject(installDirectory, root =>
        {
            root["troop_amount"] = settings.TroopAmount;
            root["gold_amount"] = settings.GoldAmount;
            root["food_amount"] = settings.FoodAmount;
            root["city_cooldown_minutes"] = settings.CooldownMinutes;
            root["troop_cooldown_minutes"] = settings.CooldownFor("troops");
            root["gold_cooldown_minutes"] = settings.CooldownFor("gold");
            root["food_cooldown_minutes"] = settings.CooldownFor("food");
            root["troop_cooldown_seconds"] = settings.TroopCooldownSeconds;
            root["gold_cooldown_seconds"] = settings.GoldCooldownSeconds;
            root["food_cooldown_seconds"] = settings.FoodCooldownSeconds;
            root["cooldown_enabled"] = settings.CooldownEnabled;
            root["record_database"] = settings.DatabasePath;
            root["record_campaign"] = settings.Campaign;
            root["overlay_duration"] = settings.Overlay.DurationSeconds switch
            {
                15 => "15秒", 45 => "45秒", 60 => "1分钟", _ => "30秒",
            };
            root["overlay_mode"] = settings.Overlay.Mode;
            root["overlay_width"] = settings.Overlay.Width;
            root["overlay_height"] = settings.Overlay.Height;
            root["overlay_layout"] = settings.Overlay.Layout;
            root["overlay_vertical_rules"] = settings.Overlay.VerticalRules;
            root["overlay_vertical_width"] = settings.Overlay.VerticalWidth;
            root["overlay_vertical_height"] = settings.Overlay.VerticalHeight;
            root["overlay_vertical_background_color"] = settings.Overlay.VerticalBackgroundColor;
            root["overlay_vertical_background_opacity"] = settings.Overlay.VerticalBackgroundOpacity;
            root["overlay_vertical_split_percent"] = settings.Overlay.VerticalSplitPercent;
            root["style_version"] = 2;
            var style = root["overlay_style"] as JsonObject;
            if (style is null) root["overlay_style"] = style = new JsonObject();
            style["font"] = settings.Overlay.Font;
            style["header_size"] = settings.Overlay.HeaderSize;
            style["result_size"] = settings.Overlay.ResultSize;
            style["header_color"] = settings.Overlay.HeaderColor;
            style["result_color"] = settings.Overlay.ResultColor;
            style["rows"] = settings.Overlay.Rows;
            style["top_gap"] = settings.Overlay.TopGap;
            style["line_gap"] = settings.Overlay.LineGap;
            style["columns"] = settings.Overlay.Columns;
            var features = root["features"] as JsonObject;
            if (features is null) root["features"] = features = new JsonObject();
            foreach (var (key, enabled) in settings.Features) features[key] = enabled;
            root["city_cooldowns"] = CooldownObject(settings.CityCooldowns);
        });
    }

    public static void SaveRecordSettings(string installDirectory, LegacySettingsReader.RecordSettings settings)
    {
        string directory = Path.Combine(installDirectory, "features", "records");
        string path = Path.Combine(directory, "config.json");
        SaveObject(path, root =>
        {
            root["exe"] = settings.GamePath;
            root["db"] = settings.DatabasePath;
            root["campaign"] = settings.Campaign;
            root["capture_hook"] = settings.CaptureHook;
        });
    }

    private static JsonObject CooldownObject(IReadOnlyDictionary<string, double> cooldowns)
    {
        var values = new JsonObject();
        foreach (var (key, deadline) in cooldowns)
        {
            if (!double.IsFinite(deadline)) throw new ArgumentException("冷却时间无效。", nameof(cooldowns));
            values[key] = deadline;
        }
        return values;
    }

    private static void SaveBiliObject(string installDirectory, Action<JsonObject> mutate)
    {
        string featureDirectory = Path.Combine(installDirectory, "features", "bili");
        string path = Path.Combine(featureDirectory, "settings.json");
        SaveObject(path, mutate);
    }

    private static void SaveObject(string path, Action<JsonObject> mutate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        bool exists = File.Exists(path);
        var root = exists ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new JsonException("旧弹幕设置文件不是 JSON 对象，未修改原文件。")
            : new JsonObject();
        mutate(root);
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
}
