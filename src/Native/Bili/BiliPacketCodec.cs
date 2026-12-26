using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

internal readonly record struct BiliDanmakuMessage(DateTimeOffset ReceivedAt, string UserName, string Text)
{
    public string? UserId { get; init; }
    public string? MessageId { get; init; }
    public DateTimeOffset? SentAt { get; init; }
    public string? GiftId { get; init; }
    public int GiftCount { get; init; }
    // Total raw value of GiftCount, including earlier increments for cumulative messages.
    // Douyin diamonds or Bilibili gold melon seeds. Zero means free or unverifiable.
    public long GiftValue { get; init; }
    public bool Cumulative { get; init; }
    public bool LateIdentity { get; init; }
    public bool FromPage { get; init; }
    public bool UnconfirmedHistory { get; init; }
    public bool HistoryAlreadyDisplayed { get; init; }
    // A verified platform account with no reliable message timestamp.
    public bool IdentityOnly { get; init; }
}

internal sealed class BiliPacketCodec
{
    private const int HeaderSize = 16;
    private const int MaxPayload = 8 * 1024 * 1024;
    private const int MaxDepth = 4;

    public event Action<BiliDanmakuMessage>? Danmaku;
    public event Action? Heartbeat;
    public event Action<int>? AuthReply;
    public Action<ReadOnlyMemory<byte>>? OpenLiveCommand { private get; init; }
    public int? ExpansionBudget { private get; init; }
    public long? ExpectedRoom { private get; init; }

    public static byte[] Encode(int operation, ReadOnlySpan<byte> body)
    {
        var packet = new byte[HeaderSize + body.Length];
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(0, 4), packet.Length);
        BinaryPrimitives.WriteInt16BigEndian(packet.AsSpan(4, 2), HeaderSize);
        BinaryPrimitives.WriteInt16BigEndian(packet.AsSpan(6, 2), 1);
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(8, 4), operation);
        BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(12, 4), 1);
        body.CopyTo(packet.AsSpan(HeaderSize));
        return packet;
    }

    public void Parse(ReadOnlySpan<byte> bytes)
    {
        int? remainingExpansion = ExpansionBudget;
        ParsePackets(bytes, 0, ref remainingExpansion);
    }

    private void ParsePackets(ReadOnlySpan<byte> bytes, int depth, ref int? remainingExpansion)
    {
        if (depth > MaxDepth || bytes.Length > MaxPayload) throw new InvalidDataException("弹幕数据包过大或嵌套过深");
        var offset = 0;
        while (offset < bytes.Length)
        {
            if (bytes.Length - offset < HeaderSize) throw new InvalidDataException("弹幕包头不完整");
            var length = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(offset, 4));
            var header = BinaryPrimitives.ReadInt16BigEndian(bytes.Slice(offset + 4, 2));
            var version = BinaryPrimitives.ReadInt16BigEndian(bytes.Slice(offset + 6, 2));
            var operation = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(offset + 8, 4));
            if (length < HeaderSize || header < HeaderSize || header > length
                || length > bytes.Length - offset) throw new InvalidDataException("弹幕包长度无效");
            var body = bytes.Slice(offset + header, length - header);
            ParseBody(operation, version, body, depth, ref remainingExpansion);
            offset += length;
        }
    }

    private void ParseBody(int operation, int version, ReadOnlySpan<byte> body, int depth, ref int? remainingExpansion)
    {
        if (operation == 5)
        {
            if (version is 2 or 3)
            {
                var expanded = Expand(body, version, Math.Min(MaxPayload, remainingExpansion ?? MaxPayload));
                remainingExpansion -= expanded.Length;
                ParsePackets(expanded, depth + 1, ref remainingExpansion);
            }
            else if (version is 0 or 1)
            {
                if (OpenLiveCommand is { } command) command(body.ToArray());
                else ParseCommand(body);
            }
        }
        else if (operation == 3) Heartbeat?.Invoke();
        else if (operation == 8)
        {
            using var document = JsonDocument.Parse(body.ToArray());
            var code = document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("code", out var value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
                ? number : int.MinValue;
            AuthReply?.Invoke(code);
        }
    }

    private static byte[] Expand(ReadOnlySpan<byte> input, int version, int maxBytes)
    {
        using var source = new MemoryStream(input.ToArray());
        using Stream stream = version == 2
            ? new ZLibStream(source, CompressionMode.Decompress)
            : new BrotliStream(source, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer)) != 0)
        {
            if (output.Length + read > maxBytes) throw new InvalidDataException("解压后的弹幕数据过大");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private string? UserId(JsonElement value)
    {
        if (value.ValueKind is not (JsonValueKind.Number or JsonValueKind.String)) return null;
        string text = value.ToString();
        if (ExpectedRoom.HasValue)
            return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var numericUid) && numericUid > 0
                ? numericUid.ToString(CultureInfo.InvariantCulture) : null;
        return ulong.TryParse(text, out var uid) && uid > 0 ? uid.ToString() : null;
    }

    private string? ChatUserId(JsonElement author, JsonElement meta)
    {
        string? legacy = UserId(author);
        // New packets may carry the sender in the metadata even when the legacy ID is masked.
        if (meta.ValueKind != JsonValueKind.Array || meta.GetArrayLength() <= 15 ||
            meta[15].ValueKind != JsonValueKind.Object || !meta[15].TryGetProperty("user", out var user) ||
            user.ValueKind != JsonValueKind.Object || !user.TryGetProperty("uid", out var uid)) return legacy;
        string? current = UserId(uid);
        return legacy is not null && current is not null && legacy != current ? null : legacy ?? current;
    }

    private static long PaidValue(JsonElement data, int count)
    {
        if (!data.TryGetProperty("coin_type", out var type) || type.ValueKind != JsonValueKind.String || !type.ValueEquals("gold")) return 0;
        static long Amount(JsonElement value) =>
            value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) && n is > 0 and <= 1000000000000
                ? n : 0;
        long price = data.TryGetProperty("price", out var unit) ? Amount(unit) : 0;
        long estimate = price <= 1000000000000L / count ? price * count : 0;
        // combo_total_coin is cumulative; never mix it into a per-transaction delta.
        if (!data.TryGetProperty("total_coin", out var total)) return estimate;
        long actual = Amount(total);
        return estimate > 0 ? Math.Min(estimate, actual) : actual;
    }

    private void ParseGift(JsonElement data)
    {
        if (!MatchesRoom(data)) return;
        string? user = UserId(data.GetProperty("uid"));
        var id = data.GetProperty("tid");
        if (user is null || id.ValueKind is not (JsonValueKind.String or JsonValueKind.Number)
            || !data.GetProperty("num").TryGetInt32(out int count) || count is <= 0 or > 1000000) return;
        string key = id.ToString().Trim();
        if (key.Length is 0 or > 128 || key is "0" or "-1" || key.Any(char.IsControl)) return;
        string name = data.GetProperty("uname").GetString() ?? "";
        if (name.Length > 128) return;
        DateTimeOffset? sentAt = data.TryGetProperty("timestamp", out var stamp) &&
            stamp.ValueKind == JsonValueKind.Number && stamp.TryGetInt64(out long seconds) &&
            seconds is >= 1000000000 and <= 4102444800
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        // SEND_GIFT.num is a delta. COMBO_SEND is only a summary of the same gifts.
        Danmaku?.Invoke(new(DateTimeOffset.Now, name, $"赠送礼物 × {count}")
        {
            UserId = user, GiftId = key, GiftCount = count, GiftValue = PaidValue(data, count), SentAt = sentAt,
        });
    }

    private bool MatchesRoom(JsonElement value) => ExpectedRoom is not { } expected ||
        MatchesRoomNumber(value, "room_id", expected) && MatchesRoomNumber(value, "roomid", expected);

    private static bool MatchesRoomNumber(JsonElement value, string key, long expected) =>
        value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(key, out var id) ||
        id.ValueKind is JsonValueKind.Number or JsonValueKind.String &&
            long.TryParse(id.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out long room) && room == expected;

    private static string? ReadChatEventId(JsonElement root, JsonElement meta)
    {
        if (meta.ValueKind == JsonValueKind.Array && meta.GetArrayLength() > 15 &&
            meta[15].ValueKind == JsonValueKind.Object && meta[15].TryGetProperty("extra", out var value) &&
            value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 65536 } extra)
        {
            try
            {
                using var document = JsonDocument.Parse(extra);
                if (ReadChatId(document.RootElement, "id_str") is { } id) return "id:" + id;
            }
            catch (JsonException) { }
        }
        return ReadChatId(root, "msg_id") is { } messageId ? "msg:" + messageId : null;
    }

    private static string? ReadChatId(JsonElement parent, string key)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(key, out var field) ||
            field.ValueKind != JsonValueKind.String || field.GetString() is not { Length: > 0 and <= 128 } id ||
            id is "0" or "-1" || !id.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or ':')) return null;
        return id;
    }

    private void ParseCommand(ReadOnlySpan<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            var root = document.RootElement;
            if (!root.TryGetProperty("cmd", out var command) || !MatchesRoom(root)) return;
            string? name = command.GetString();
            if (name == "SEND_GIFT")
            {
                ParseGift(root.GetProperty("data"));
                return;
            }
            if (name?.StartsWith("DANMU_MSG", StringComparison.Ordinal) != true || ExpectedRoom.HasValue &&
                (name != "DANMU_MSG" && !name.StartsWith("DANMU_MSG:", StringComparison.Ordinal) ||
                 root.TryGetProperty("data", out var dataScope) && !MatchesRoom(dataScope))) return;
            var info = root.GetProperty("info");
            var text = info[1].GetString() ?? string.Empty;
            var user = info[2][1].GetString();
            var received = DateTimeOffset.Now;
            var meta = info[0];
            DateTimeOffset? sent = null;
            if (meta.ValueKind == JsonValueKind.Array && meta.GetArrayLength() > 4 &&
                meta[4].ValueKind == JsonValueKind.Number && meta[4].TryGetInt64(out long stamp) &&
                stamp is >= 1000000000000 and <= 4102444800000)
                sent = DateTimeOffset.FromUnixTimeMilliseconds(stamp);
            string? uid = ChatUserId(info[2][0], meta);
            string? messageId = ExpectedRoom.HasValue ? ReadChatEventId(root, meta) : null;
            if (messageId is null && root.TryGetProperty("dm_v2", out var envelope) &&
                envelope.ValueKind == JsonValueKind.String && envelope.GetString() is { Length: > 0 and <= 65536 } data)
                messageId = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(data)));
            if (messageId is null && sent.HasValue && uid is not null && meta.GetArrayLength() > 5 &&
                meta[5].ValueKind == JsonValueKind.Number && meta[5].TryGetInt64(out long nonce))
                messageId = $"{uid}-{sent.Value.ToUnixTimeMilliseconds()}-{nonce}";
            Danmaku?.Invoke(new BiliDanmakuMessage(received,
                string.IsNullOrWhiteSpace(user) ? "匿名用户" : user, text) { UserId = uid, MessageId = messageId, SentAt = sent });
        }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        catch (IndexOutOfRangeException) { }
        catch (ArgumentOutOfRangeException) { }
        catch (KeyNotFoundException) { }
    }
}
