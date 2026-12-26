using System.Globalization;
using System.Numerics;
using System.Text;

namespace LiKanhaiTools.Native.Commands;

/// <summary>Pure parsing of the commands accepted by the Python 1.5 assistant.</summary>
internal static class DanmakuCommands
{
    private static readonly HashSet<string> RecordKinds =
    ["战绩", "战损", "抓捕", "单挑", "攻城", "官职", "城池", "势力"];

    internal static BigInteger ParseRoomId(string value)
    {
        value = value.Trim();
        if (IsPositiveDecimal(value)) return BigInteger.Parse(value, CultureInfo.InvariantCulture);

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !uri.Host.Equals("live.bilibili.com", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("请输入直播间号，或 https://live.bilibili.com/房间号");

        string firstPart = uri.AbsolutePath.Trim('/').Split('/')[0];
        if (!IsPositiveDecimal(firstPart))
            throw new FormatException("直播间链接中没有有效的房间号");
        return BigInteger.Parse(firstPart, CultureInfo.InvariantCulture);
    }

    internal static string? ParseOfficerQuery(string text)
    {
        text = text.Trim();
        const string prefix = "查询今日牢房";
        if (!text.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string name = text[prefix.Length..].TrimStart(' ', '：', ':', '+', '\t').Trim();
        return ValidLength(name, 20) ? name : null;
    }

    internal static string? ParseStatsQuery(string text)
        => ParseColonCommand(text, "查询五维", 20);

    internal static string? ParseRelationsQuery(string text)
        => ParseColonCommand(text, "查询关系网", 20);

    internal static string? ParseCityCommand(string text, string prefix)
        => ParseColonCommand(text, prefix, 12);

    internal static RecordCommand? ParseRecordCommand(string? text)
    {
        if (text is null || ContainsLineBreak(text)) return null;
        string normalized = text.Trim();
        if (normalized is "查询名次" or "查询名次：" or "查询名次:")
            return new RecordCommand("名次", "");

        string[] parts = normalized.Split(['：', ':']);
        if (parts.Length != 2) return null;
        string label = parts[0].Trim();
        string target = parts[1].Trim();
        if (!label.StartsWith("查询", StringComparison.Ordinal)) return null;
        string kind = label[2..];
        return RecordKinds.Contains(kind) && ValidLength(target, 20)
            ? new RecordCommand(kind, target)
            : null;
    }

    private static string? ParseColonCommand(string text, string prefix, int maximumLength)
    {
        text = text.Trim();
        if (!text.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string tail = text[prefix.Length..];
        if (tail.Length == 0 || (tail[0] != '：' && tail[0] != ':')) return null;
        string value = tail[1..].Trim();
        return ValidLength(value, maximumLength) && !ContainsLineBreak(value) ? value : null;
    }

    private static bool ValidLength(string text, int maximumLength)
    {
        int count = 0;
        foreach (var _ in text.EnumerateRunes())
            if (++count > maximumLength) return false;
        return count > 0;
    }

    private static bool ContainsLineBreak(string text)
        => text.Contains('\n') || text.Contains('\r');

    private static bool IsPositiveDecimal(string value)
    {
        if (value.Length == 0 || value[0] < '1' || value[0] > '9') return false;
        for (int i = 1; i < value.Length; i++)
            if (value[i] < '0' || value[i] > '9') return false;
        return true;
    }
}

internal sealed record RecordCommand(string Kind, string Target, string Order = "倒序");

internal enum DanmakuActionKind { Officer, Stats, Relations, Record, Resource }

internal sealed record DanmakuAction(DanmakuActionKind Kind, string Target, string? Resource = null,
    RecordCommand? Record = null);

internal sealed record DanmakuFeatures(bool Officer = false, bool Record = false,
    bool Troops = false, bool Gold = false, bool Food = false);

/// <summary>Matches App._add_message dispatch order; does not access the game or database.</summary>
internal static class DanmakuDispatcher
{
    internal static IReadOnlyList<DanmakuAction> Dispatch(string text, DanmakuFeatures features)
    {
        List<DanmakuAction> result = [];
        if (features.Officer)
        {
            if (DanmakuCommands.ParseOfficerQuery(text) is { } officer)
                result.Add(new(DanmakuActionKind.Officer, officer));
            if (DanmakuCommands.ParseStatsQuery(text) is { } stats)
                result.Add(new(DanmakuActionKind.Stats, stats));
            if (DanmakuCommands.ParseRelationsQuery(text) is { } relations)
                result.Add(new(DanmakuActionKind.Relations, relations));
        }
        if (features.Record && DanmakuCommands.ParseRecordCommand(text) is { } record)
            result.Add(new(DanmakuActionKind.Record, record.Target, Record: record));
        AddResource(result, text, features);
        return result;
    }

    private static void AddResource(List<DanmakuAction> result, string text, DanmakuFeatures features)
    {
        if (features.Troops && DanmakuCommands.ParseCityCommand(text, "增加兵力") is { } troops)
            result.Add(new(DanmakuActionKind.Resource, troops, "troops"));
        else if (features.Gold && DanmakuCommands.ParseCityCommand(text, "增加金钱") is { } gold)
            result.Add(new(DanmakuActionKind.Resource, gold, "gold"));
        else if (features.Food && DanmakuCommands.ParseCityCommand(text, "增加粮草") is { } food)
            result.Add(new(DanmakuActionKind.Resource, food, "food"));
    }
}
