using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiKanhaiTools;

internal sealed class CommentarySettingsStore(string directory) : ICommentarySettingsStore
{
    private readonly string _path = Path.GetFullPath(Path.Combine(directory, "features", "commentary", "settings.json"));

    public CommentaryConfig Load()
    {
        var root = ReadObject();
        if (root.Count == 0)
        {
            return new CommentaryConfig();
        }

        var style = ReadEnum(root, "style", CommentaryStylePreset.LiziCasual);
        string customPrompt = ReadString(root, "customStylePrompt", "", 500);
        int minCooldown = ReadInt(root, "minCooldownSeconds", 8, 0, 120);
        int idleWarmup = ReadInt(root, "idleWarmupSeconds", 25, 5, 300);
        Guid? textModelId = ReadGuid(root, "textModelProfileId");
        Guid? voiceModelId = ReadGuid(root, "voiceModelProfileId");
        bool subtitleOnly = ReadBool(root, "subtitleOnly", false);
        int volume = ReadInt(root, "volume", 85, 0, 100);
        bool syncSubtitle = ReadBool(root, "syncOverlaySubtitle", true);

        return new CommentaryConfig(
            Style: style,
            CustomStylePrompt: customPrompt,
            MinCooldownSeconds: minCooldown,
            IdleWarmupSeconds: idleWarmup,
            TextModelProfileId: textModelId,
            VoiceModelProfileId: voiceModelId,
            SubtitleOnly: subtitleOnly,
            Volume: volume,
            SyncOverlaySubtitle: syncSubtitle);
    }

    public void Save(CommentaryConfig config)
    {
        ValidateConfig(config);
        var root = ReadObject();
        root["style"] = config.Style.ToString();
        root["customStylePrompt"] = (config.CustomStylePrompt ?? "").Trim();
        root["minCooldownSeconds"] = config.MinCooldownSeconds;
        root["idleWarmupSeconds"] = config.IdleWarmupSeconds;
        root["textModelProfileId"] = config.TextModelProfileId?.ToString("D");
        root["voiceModelProfileId"] = config.VoiceModelProfileId?.ToString("D");
        root["subtitleOnly"] = config.SubtitleOnly;
        root["volume"] = config.Volume;
        root["syncOverlaySubtitle"] = config.SyncOverlaySubtitle;

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        JsonObjectFile.Save(_path, root);
    }

    private JsonObject ReadObject()
    {
        try
        {
            return JsonObjectFile.Read(_path);
        }
        catch (DirectoryNotFoundException)
        {
            return new JsonObject();
        }
        catch (JsonException)
        {
            throw new InvalidDataException("AI 解说配置文件格式无效，已保留原文件。");
        }
    }

    private static void ValidateConfig(CommentaryConfig config)
    {
        if (!Enum.IsDefined(config.Style))
        {
            throw new ArgumentOutOfRangeException(nameof(config), "解说风格无效。");
        }

        if ((config.CustomStylePrompt ?? "").Trim().Length > 500)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "附加自定义风格提示词不能超过 500 个字符。");
        }

        if (config.MinCooldownSeconds is < 0 or > 120)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "最小冷却秒数须在 0–120 之间。");
        }

        if (config.IdleWarmupSeconds is < 5 or > 300)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "冷场暖场秒数须在 5–300 之间。");
        }

        if (config.Volume is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(config), "音量须在 0–100 之间。");
        }
    }

    private static TEnum ReadEnum<TEnum>(JsonObject root, string key, TEnum fallback) where TEnum : struct, Enum
    {
        if (root[key] is null)
        {
            return fallback;
        }

        if (root[key] is JsonValue value && value.TryGetValue<string>(out string? text) &&
            text is not null && Enum.TryParse(text, out TEnum parsed) &&
            text == parsed.ToString() && Enum.IsDefined(parsed))
        {
            return parsed;
        }

        throw new InvalidDataException($"AI 解说配置字段 {key} 无效，已保留原文件。");
    }

    private static string ReadString(JsonObject root, string key, string fallback, int maxLength)
    {
        if (root[key] is null)
        {
            return fallback;
        }

        if (root[key] is JsonValue value && value.TryGetValue<string>(out string? text) &&
            text is not null && text.Length <= maxLength)
        {
            return text;
        }

        throw new InvalidDataException($"AI 解说配置字段 {key} 无效，已保留原文件。");
    }

    private static int ReadInt(JsonObject root, string key, int fallback, int min, int max)
    {
        if (root[key] is null)
        {
            return fallback;
        }

        if (root[key] is JsonValue value && value.TryGetValue<int>(out int number) && number >= min && number <= max)
        {
            return number;
        }

        throw new InvalidDataException($"AI 解说配置字段 {key} 超出允许范围（{min}–{max}），已保留原文件。");
    }

    private static bool ReadBool(JsonObject root, string key, bool fallback)
    {
        if (root[key] is null)
        {
            return fallback;
        }

        if (root[key] is JsonValue value && value.TryGetValue<bool>(out bool flag))
        {
            return flag;
        }

        throw new InvalidDataException($"AI 解说配置字段 {key} 无效，已保留原文件。");
    }

    private static Guid? ReadGuid(JsonObject root, string key)
    {
        if (root[key] is null)
        {
            return null;
        }

        if (root[key] is JsonValue value && value.TryGetValue<string>(out string? text) &&
            text is not null && Guid.TryParseExact(text, "D", out Guid parsed) && parsed != Guid.Empty)
        {
            return parsed;
        }

        throw new InvalidDataException($"AI 解说配置字段 {key} 不是有效的配置标识，已保留原文件。");
    }
}
