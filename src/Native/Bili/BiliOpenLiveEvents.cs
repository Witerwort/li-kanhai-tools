using System.Globalization;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

internal sealed class BiliOpenLiveReplay
{
    private const int MaxSeen = 32768;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Queue<string> _recent = new();

    public bool Add(string key)
    {
        if (!_seen.Add(key)) return false;
        _recent.Enqueue(key);
        if (_recent.Count > MaxSeen) _seen.Remove(_recent.Dequeue());
        return true;
    }
}

internal sealed class BiliOpenLiveEndedException : Exception;

internal sealed class BiliOpenLiveEvents(long appId, long room, BiliOpenLiveReplay? replay = null, string? gameId = null)
{
    private readonly BiliOpenLiveReplay _replay = replay ?? new BiliOpenLiveReplay();

    public BiliDanmakuMessage? Parse(ReadOnlyMemory<byte> bytes, DateTimeOffset receivedAt)
    {
        using var json = JsonDocument.Parse(bytes);
        JsonElement root = json.RootElement;
        string? command = Text(root, "cmd", 100);
        if (!TryField(root, "data", out var data)) return null;
        if (command == "LIVE_OPEN_PLATFORM_INTERACTION_END" && gameId is not null &&
            Text(data, "game_id", 512) == gameId) throw new BiliOpenLiveEndedException();
        if (command is not ("LIVE_OPEN_PLATFORM_DM" or "LIVE_OPEN_PLATFORM_SEND_GIFT") ||
            Number(data, "room_id") != room) return null;

        string? messageId = Text(data, "msg_id", 200);
        string? openId = Text(data, "open_id", 256);
        string userName = Text(data, "uname", 512) ?? "匿名用户";
        if (messageId is null || openId is null || openId.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch)))
            return null;
        byte[] userBytes = Encoding.UTF8.GetBytes(openId);
        if (userBytes.Length > 256) return null;
        string encodedUser = Convert.ToBase64String(userBytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        string user = "open:" + appId.ToString(CultureInfo.InvariantCulture) + ":" + encodedUser;
        long seconds = Number(data, "timestamp");
        if (seconds <= 0 || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) return null;
        DateTimeOffset sentAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
        // Only realtime messages can reach the shared query/command pipeline.
        if (sentAt < receivedAt.AddMinutes(-2) || sentAt > receivedAt.AddMinutes(2)) return null;

        string text;
        string? giftId = null;
        long giftValue = 0;
        int giftCount = 0;
        string eventId = "open:" + appId.ToString(CultureInfo.InvariantCulture) + ":" + messageId;
        if (command == "LIVE_OPEN_PLATFORM_DM")
        {
            if (Text(data, "msg", 2000) is not { } message ||
                TryField(data, "dm_type", out var dmType) &&
                    (dmType.ValueKind != JsonValueKind.Number || !dmType.TryGetInt32(out int type) || type != 0))
                return null;
            text = message;
        }
        else
        {
            if (!TryField(data, "paid", out var paid) || paid.ValueKind != JsonValueKind.True ||
                Text(data, "gift_name", 100) is not { } gift || Number(data, "gift_id") <= 0 ||
                Number(data, "gift_num") != 1 ||
                TryField(data, "combo_gift", out var combo) && combo.ValueKind != JsonValueKind.False ||
                TryField(data, "blind_gift", out var blind) && blind.ValueKind != JsonValueKind.Null &&
                    (!TryField(blind, "status", out var isBlind) || isBlind.ValueKind != JsonValueKind.False))
                return null;
            // For a single ordinary gift, the published actual value needs no unit/total inference.
            giftValue = Number(data, "r_price");
            if (giftValue is <= 0 or > 1000000000000) return null;
            giftId = eventId;
            giftCount = 1;
            text = $"赠送礼物 {gift} × 1";
        }

        if (!_replay.Add(command + "/" + eventId)) return null;
        return new BiliDanmakuMessage(receivedAt, userName, text)
        {
            UserId = user, MessageId = eventId, SentAt = sentAt,
            GiftId = giftId, GiftCount = giftCount, GiftValue = giftValue,
        };
    }

    private static bool TryField(JsonElement obj, string key, out JsonElement value)
    {
        value = default;
        return obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out value);
    }

    private static long Number(JsonElement obj, string key) => TryField(obj, key, out var field) &&
        field.ValueKind == JsonValueKind.Number && field.TryGetInt64(out var value) ? value : 0;

    private static string? Text(JsonElement obj, string key, int max) => TryField(obj, key, out var field) &&
        field.ValueKind == JsonValueKind.String && field.GetString() is { } value && value.Length <= max &&
        !string.IsNullOrWhiteSpace(value) && !value.Contains('\0') ? value : null;
}
