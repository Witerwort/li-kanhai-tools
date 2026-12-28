using System.Text.Json;

namespace LiKanhaiTools.Native.Compatibility;

/// <summary>Reads existing feature settings without changing or moving user data.</summary>
internal static class LegacySettingsReader
{
    internal sealed record BiliSettings(
        string DatabasePath,
        string Campaign,
        int TroopAmount,
        int GoldAmount,
        int FoodAmount,
        int CooldownMinutes,
        bool CooldownEnabled,
        IReadOnlyDictionary<string, bool> Features,
        LegacyOverlaySettings Overlay,
        IReadOnlyDictionary<string, double> CityCooldowns)
    {
        public string QuizDifficulty { get; init; } = "normal";
        public int? TroopCooldownMinutes { get; init; }
        public int? GoldCooldownMinutes { get; init; }
        public int? FoodCooldownMinutes { get; init; }
        public int? TroopCooldownSeconds { get; init; }
        public int? GoldCooldownSeconds { get; init; }
        public int? FoodCooldownSeconds { get; init; }

        public int CooldownSecondsFor(string resource) => (resource switch
        {
            "troops" => TroopCooldownSeconds,
            "gold" => GoldCooldownSeconds,
            "food" => FoodCooldownSeconds,
            _ => throw new ArgumentException("未知城市资源。", nameof(resource)),
        }) ?? CooldownFor(resource) * 60;

        public int CooldownFor(string resource) => (resource switch
        {
            "troops" => TroopCooldownMinutes,
            "gold" => GoldCooldownMinutes,
            "food" => FoodCooldownMinutes,
            _ => throw new ArgumentException("未知城市资源。", nameof(resource)),
        }) ?? CooldownMinutes;
    }

    internal sealed record LegacyOverlaySettings(string Mode, int DurationSeconds,
        int Width, int Height, string Font, int HeaderSize, int ResultSize,
        string HeaderColor, string ResultColor, int Rows, int TopGap, int LineGap, int Columns)
    {
        public string Layout { get; init; } = "原有布局";
        public string VerticalRules { get; init; } = "";
        public int VerticalWidth { get; init; } = 320;
        public int VerticalHeight { get; init; } = 740;
        public string VerticalBackgroundColor { get; init; } = "#171D24";
        public int VerticalBackgroundOpacity { get; init; }
        public int VerticalSplitPercent { get; init; } = 58;
    }

    internal sealed record RecordSettings(string GamePath, string DatabasePath, string Campaign, bool CaptureHook,
        bool FullSnapshots = false);

    private static readonly string[] BiliFeatureKeys = ["officer", "record", "troops", "gold", "food"];

    /// <summary>Defaults used when the personal settings file is missing or unreadable.</summary>
    public static BiliSettings DefaultBili() => new(
        "", "", 1000, 1000, 1000, 10, true,
        BiliFeatureKeys.ToDictionary(key => key, _ => true, StringComparer.Ordinal),
        new LegacyOverlaySettings("桌面透明悬浮", 30, 920, 260, "Microsoft YaHei UI",
            14, 16, "#ffe28a", "#ffffff", 6, 40, 8, 1),
        new Dictionary<string, double>(StringComparer.Ordinal));

    public static BiliSettings ReadBili(string installDirectory)
    {
        string featureDirectory = Path.Combine(installDirectory, "features", "bili");
        using var settings = ReadJson(Path.Combine(featureDirectory, "settings.json"));
        var root = settings?.RootElement;
        var featureValues = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string key in BiliFeatureKeys)
            featureValues[key] = GetBoolean(GetObject(root, "features"), key, true);
        var overlay = ReadOverlay(root);
        var cooldowns = new Dictionary<string, double>(StringComparer.Ordinal);
        var savedCooldowns = GetObject(root, "city_cooldowns");
        if (savedCooldowns is { ValueKind: JsonValueKind.Object })
            foreach (var entry in savedCooldowns.Value.EnumerateObject())
                if (entry.Value.ValueKind == JsonValueKind.Number && entry.Value.TryGetDouble(out double until))
                    cooldowns[entry.Name] = until;

        int? OptionalCooldown(string name, int maximum = 1440)
        {
            int duration = GetBoundedInt(root, name, -1, 0, maximum);
            return duration >= 0 ? duration : null;
        }

        return new BiliSettings(
            ResolveOptional(featureDirectory, GetString(root, "record_database")),
            GetString(root, "record_campaign"),
            GetBoundedInt(root, "troop_amount", 1000, 1, 100000),
            GetBoundedInt(root, "gold_amount", 1000, 1, 100000),
            GetBoundedInt(root, "food_amount", 1000, 1, 100000),
            GetBoundedInt(root, "city_cooldown_minutes", 10, 1, 1440),
            GetBoolean(root, "cooldown_enabled", true),
            featureValues,
            overlay,
            cooldowns)
        {
            TroopCooldownMinutes = OptionalCooldown("troop_cooldown_minutes"),
            GoldCooldownMinutes = OptionalCooldown("gold_cooldown_minutes"),
            FoodCooldownMinutes = OptionalCooldown("food_cooldown_minutes"),
            TroopCooldownSeconds = OptionalCooldown("troop_cooldown_seconds", 86400),
            GoldCooldownSeconds = OptionalCooldown("gold_cooldown_seconds", 86400),
            FoodCooldownSeconds = OptionalCooldown("food_cooldown_seconds", 86400),
            QuizDifficulty = GetString(root, "quiz_difficulty") switch
            {
                "hard" => "hard",
                "expert" => "expert",
                _ => "normal"
            }
        };
    }

    private static LegacyOverlaySettings ReadOverlay(JsonElement? root)
    {
        var overlayStyle = GetObject(root, "overlay_style");
        string mode = GetString(root, "overlay_mode");
        if (mode is not ("桌面透明悬浮" or "直播姬透明捕获" or "直播姬实底捕获")) mode = "桌面透明悬浮";
        int duration = OverlayDuration(root);
        int styleVersion = GetBoundedInt(root, "style_version", 1, 1, 100);
        return new LegacyOverlaySettings(mode, duration,
            GetBoundedInt(root, "overlay_width", 920, 520, 3840),
            GetBoundedInt(root, "overlay_height", 260, 220, 2160),
            GetString(overlayStyle, "font") is { Length: > 0 } font ? font : "Microsoft YaHei UI",
            styleVersion < 2 ? 14 : GetBoundedInt(overlayStyle, "header_size", 14, 8, 48),
            styleVersion < 2 ? 16 : GetBoundedInt(overlayStyle, "result_size", 16, 8, 64),
            GetColor(overlayStyle, "header_color", "#ffe28a"),
            GetColor(overlayStyle, "result_color", "#ffffff"),
            styleVersion < 2 ? 6 : GetBoundedInt(overlayStyle, "rows", 6, 1, 10),
            GetBoundedInt(overlayStyle, "top_gap", 40, 0, 160),
            styleVersion < 2 ? 8 : GetBoundedInt(overlayStyle, "line_gap", 8, 0, 60),
            GetBoundedInt(overlayStyle, "columns", 1, 1, 2))
        {
            Layout = GetString(root, "overlay_layout") == "竖向长条" ? "竖向长条" : "原有布局",
            VerticalWidth = GetBoundedInt(root, "overlay_vertical_width", 320, 200, 800),
            VerticalHeight = GetBoundedInt(root, "overlay_vertical_height", 740, 220, 2160),
            VerticalRules = GetString(root, "overlay_vertical_rules") is { Length: <= 2048 } rules ? rules : "",
            VerticalBackgroundColor = GetColor(root, "overlay_vertical_background_color", "#171D24"),
            VerticalBackgroundOpacity = GetBoundedInt(root, "overlay_vertical_background_opacity", 0, 0, 100),
            VerticalSplitPercent = GetBoundedInt(root, "overlay_vertical_split_percent", 58, 20, 80),
        };
    }

    private static int OverlayDuration(JsonElement? root) =>
        GetString(root, "overlay_duration") switch
        {
            "15秒" => 15, "45秒" => 45, "1分钟" => 60, _ => 30,
        };

    public static RecordSettings ReadRecords(string installDirectory, string? selectedGamePath = null)
    {
        string featureDirectory = Path.Combine(installDirectory, "features", "records");
        using var settings = ReadJson(Path.Combine(featureDirectory, "config.json"));
        var root = settings?.RootElement;
        string gamePath = ResolveOptional(featureDirectory, GetString(root, "exe"));
        if (gamePath.Length == 0) gamePath = selectedGamePath ?? "";
        string database = GetString(root, "db");
        if (database.Length == 0) database = Path.Combine("data", "war_records.sqlite3");
        return new RecordSettings(gamePath,
            ResolveOptional(featureDirectory, database),
            GetString(root, "campaign"),
            GetBoolean(root, "capture_hook", true), GetBoolean(root, "full_snapshots", false));
    }

    private static JsonDocument? ReadJson(string path)
    {
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        // A malformed personal file is surfaced so a native migration cannot
        // silently replace the user's settings with defaults.
        return JsonDocument.Parse(stream);
    }

    private static string ResolveOptional(string baseDirectory, string value) =>
        value.Length == 0 ? "" : Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(baseDirectory, value));

    private static JsonElement? GetObject(JsonElement? root, string name) =>
        root is { ValueKind: JsonValueKind.Object } && root.Value.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string GetString(JsonElement? root, string name) =>
        root is { ValueKind: JsonValueKind.Object } && root.Value.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() ?? "" : "";

    private static string GetColor(JsonElement? root, string name, string fallback)
    {
        string value = GetString(root, name);
        return value.Length == 7 && value[0] == '#' && value.Skip(1).All(Uri.IsHexDigit)
            ? value : fallback;
    }

    private static bool GetBoolean(JsonElement? root, string name, bool fallback) =>
        root is { ValueKind: JsonValueKind.Object } && root.Value.TryGetProperty(name, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;

    private static int GetBoundedInt(JsonElement? root, string name, int fallback, int min, int max)
    {
        if (root is not { ValueKind: JsonValueKind.Object } || !root.Value.TryGetProperty(name, out var value)) return fallback;
        int number;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out number) ||
            value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number))
            return number >= min && number <= max ? number : fallback;
        return fallback;
    }
}
