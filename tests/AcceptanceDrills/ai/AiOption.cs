using System;
using System.Collections.Generic;
using System.Text.Json;

namespace AcceptanceDrills;

internal static class AiOption
{
    private const string Key = "aiOptimization";

    internal static bool Read(string json)
    {
        return Parse(json).TryGetValue(Key, out var value) && value.GetBoolean();
    }

    internal static string Set(string json, bool enabled, Action<string> persist)
    {
        ArgumentNullException.ThrowIfNull(persist);
        var settings = Parse(json);
        settings[Key] = JsonSerializer.SerializeToElement(enabled);
        var updated = JsonSerializer.Serialize(settings);
        persist(updated);
        return updated;
    }

    private static Dictionary<string, JsonElement> Parse(string json)
    {
        var root = JsonSerializer.Deserialize<JsonElement>(json);
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("配置根节点必须是对象。");
        }

        var settings = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
        {
            if (!settings.TryAdd(property.Name, property.Value))
            {
                throw new JsonException("配置包含重复的顶层字段。");
            }
        }

        if (settings.TryGetValue(Key, out var value) &&
            value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new JsonException("aiOptimization 必须为布尔值。");
        }

        return settings;
    }
}
