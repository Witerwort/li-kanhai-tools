using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LiKanhaiTools.Native.Bili;

/// <summary>Decodes incoming PushFrame → Response → WebcastChatMessage for one live room, in order.</summary>
internal sealed class DouyinPacketCodec(long internalRoom, DateTimeOffset connectedAt)
{
    internal const int MaxFrame = 1024 * 1024;
    internal const int ReplayCapacity = 8192;
    private const int MaxPayload = 4 * MaxFrame;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly TimeSpan LateAccountWindow = TimeSpan.FromSeconds(10);
    private readonly HashSet<ulong> _seen = [];
    private readonly Queue<ulong> _recent = [];
    private readonly Dictionary<ulong, BiliDanmakuMessage> _unidentified = [];

    public IReadOnlyList<BiliDanmakuMessage> Parse(byte[] frame) => ParseAt(frame, DateTimeOffset.Now);

    internal IReadOnlyList<BiliDanmakuMessage> ParseAt(byte[] frame, DateTimeOffset receivedAt)
    {
        if (frame.Length > MaxFrame) throw new InvalidDataException("抖音数据帧过大。");
        var push = new Fields(frame);
        ReadOnlySpan<byte> payload = default;
        while (push.Next(out int tag))
        {
            if (tag == 58 && !push.Bytes.SequenceEqual("msg"u8) && !push.Bytes.SequenceEqual("push"u8))
                return [];
            if (tag == 66) payload = push.Bytes;
        }
        if (payload.IsEmpty) return [];
        if (payload is [0x1f, 0x8b, ..])
            payload = Inflate(payload);
        var response = new Fields(payload);
        var messages = new List<BiliDanmakuMessage>();
        int count = 0;
        while (response.Next(out int tag))
        {
            if (tag != 10) continue;
            if (++count > 4096) throw new InvalidDataException("抖音数据帧消息过多。");
            ReadMessage(response.Bytes, receivedAt, messages);
        }
        return messages;
    }

    private void ReadMessage(ReadOnlySpan<byte> bytes, DateTimeOffset receivedAt, List<BiliDanmakuMessage> messages)
    {
        var message = new Fields(bytes);
        bool chat = false, gift = false;
        ulong envelopeId = 0;
        int methodFields = 0, bodyFields = 0, envelopeIdFields = 0;
        ReadOnlySpan<byte> body = default;
        while (message.Next(out int tag))
        {
            switch (tag >> 3)
            {
                case 1: ++methodFields; break;
                case 2: ++bodyFields; break;
                case 3: ++envelopeIdFields; break;
            }
            if (tag == 10)
            {
                chat = message.Bytes.SequenceEqual("WebcastChatMessage"u8);
                gift = message.Bytes.SequenceEqual("WebcastGiftMessage"u8);
            }
            if (tag == 18) body = message.Bytes;
            if (tag == 24) envelopeId = message.Number;
        }
        if (!chat && !gift) return;
        ulong giftType = 0, group = 0, repeat = 0, combo = 0, quantity = 0, diamonds = 0;

        var data = new Fields(body);
        ReadOnlySpan<byte> common = default, user = default, content = default;
        int commonFields = 0, userFields = 0, contentFields = 0, eventTimeFields = 0;
        ulong eventTime = 0;
        bool hasEventTime = false;
        while (data.Next(out int tag))
        {
            if (tag >> 3 == 1) ++commonFields;
            if (tag >> 3 == (chat ? 2 : 7)) ++userFields;
            if (chat && tag >> 3 == 3) ++contentFields;
            if (chat && tag >> 3 == 15)
            {
                ++eventTimeFields;
                if (tag != 120) return;
                hasEventTime = true;
                eventTime = data.Number;
            }
            if (tag == 10) common = data.Bytes;
            if (chat && tag == 18 || gift && tag == 58) user = data.Bytes;
            if (chat && tag == 26) content = data.Bytes;
            if (!gift) continue;
            if (tag == 16) giftType = data.Number;
            if (tag == 32) quantity = data.Number;
            if (tag == 40) repeat = data.Number;
            if (tag == 48) combo = data.Number;
            if (tag == 88) group = data.Number;
            if (tag == 122)
            {
                var detail = new Fields(data.Bytes);
                while (detail.Next(out int field))
                    if (field == 96) diamonds = detail.Number;
            }
        }
        if (chat && content.Length is (0 or > 4096)) return;
        var header = new Fields(common);
        ulong room = 0, created = 0, commonId = 0;
        int commonIdFields = 0, roomFields = 0;
        bool hasTimestamp = false;
        while (header.Next(out int tag))
        {
            if (tag >> 3 == 2) ++commonIdFields;
            if (tag >> 3 == 3) ++roomFields;
            if (tag == 16) commonId = header.Number;
            if (tag == 24) room = header.Number;
            if (tag >> 3 == 4)
            {
                if (hasTimestamp || tag != 32) return;
                hasTimestamp = true;
                created = header.Number;
            }
        }
        ulong id = commonId != 0 ? commonId : envelopeId;
        if (internalRoom <= 0 || room != (ulong)internalRoom || id == 0) return;
        bool seen = _seen.Contains(id);
        if (seen && (!chat || !_unidentified.ContainsKey(id))) return;
        if (hasTimestamp)
        {
            if (created < 10_000_000_000UL) created *= 1000;
            if (created == 0 || created > (ulong)DateTimeOffset.UtcNow.AddSeconds(30).ToUnixTimeMilliseconds()
                || (long)created < connectedAt.ToUnixTimeMilliseconds()) return;
        }
        else if (chat && (hasEventTime || eventTimeFields > 0))
        {
            if (eventTimeFields != 1 || !hasEventTime || eventTime == 0) return;
            bool inSeconds = eventTime < 10_000_000_000UL;
            ulong ms = inSeconds ? eventTime * 1000 : eventTime;
            long minMs = inSeconds ? connectedAt.ToUnixTimeSeconds() * 1000 : connectedAt.ToUnixTimeMilliseconds();
            if (ms > (ulong)DateTimeOffset.UtcNow.AddSeconds(30).ToUnixTimeMilliseconds() || (long)ms < minMs) return;
            hasTimestamp = true;
            created = ms;
        }
        else if (!chat || commonId == 0 || commonIdFields != 1 || roomFields != 1 ||
            methodFields != 1 || bodyFields != 1 || commonFields != 1 || userFields != 1 || contentFields != 1 ||
            envelopeIdFields > 1 || envelopeIdFields == 1 && envelopeId == 0) return;

        var author = new Fields(user);
        ReadOnlySpan<byte> name = default;
        ulong uid = 0;
        int uidFields = 0;
        while (author.Next(out int tag))
        {
            if (tag >> 3 == 1) ++uidFields;
            if (tag == 8) uid = author.Number;
            if (tag == 26) name = author.Bytes;
        }
        if (!hasTimestamp && (uid == 0 || uidFields != 1)) return;
        if (name.Length > 512) return;
        try
        {
            var count = Math.Max(repeat, combo);
            if (count == 0) count = quantity;
            if (gift && (uid == 0 || giftType == 0 || count is 0 or > 1000000
                || group == 0 && (repeat > 1 || combo > 1))) return;
            string text = gift ? $"赠送礼物 × {count}" : StrictUtf8.GetString(content);
            if (string.IsNullOrWhiteSpace(text)) return;
            var received = new BiliDanmakuMessage(receivedAt, StrictUtf8.GetString(name), text)
            {
                UserId = uid == 0 ? null : uid.ToString(),
                MessageId = $"{room}-{id}",
                SentAt = hasTimestamp ? DateTimeOffset.FromUnixTimeMilliseconds((long)created) : null,
                IdentityOnly = false,
                GiftId = !gift ? null : group != 0 ? $"{room}/{giftType}/g{group}" : $"{room}/m{id}",
                GiftValue = gift && diamonds <= 1000000000000UL / count ? (long)(diamonds * count) : 0,
                GiftCount = gift ? (int)count : 0, Cumulative = gift && group != 0
            };
            if (seen)
            {
                var original = _unidentified[id];
                var elapsed = receivedAt - original.ReceivedAt;
                if (!hasTimestamp || uid == 0 || uidFields != 1 || !HasUnambiguousChatFields() || elapsed < TimeSpan.Zero ||
                    elapsed > LateAccountWindow || received.SentAt != original.SentAt ||
                    received.UserName != original.UserName || received.Text != original.Text)
                    return;
                _unidentified.Remove(id);
                messages.Add(original with { UserId = received.UserId, LateIdentity = true });
                return;
            }
            messages.Add(received);
            if (chat && hasTimestamp && uid == 0 && uidFields <= 1 && HasUnambiguousChatFields())
                _unidentified[id] = received;
        }
        catch (DecoderFallbackException) { return; } // Never convert a damaged command to a valid one.
        _recent.Enqueue(id);
        _seen.Add(id);
        if (_recent.Count > ReplayCapacity)
        {
            ulong expired = _recent.Dequeue();
            _seen.Remove(expired);
            _unidentified.Remove(expired);
        }

        bool HasUnambiguousChatFields() => methodFields == 1 && bodyFields == 1 && commonFields == 1 &&
            roomFields == 1 && userFields == 1 && contentFields == 1 && commonIdFields <= 1 && envelopeIdFields <= 1;
    }

    private static byte[] Inflate(ReadOnlySpan<byte> data)
    {
        using var input = new MemoryStream(data.ToArray());
        using var stream = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (output.Length + read > MaxPayload) throw new InvalidDataException("抖音消息解压后过大。");
            output.Write(buffer, 0, read);
        }
        // GZipStream can reach EOF on a truncated trailer without throwing.
        if (data.Length < 18 || BinaryPrimitives.ReadUInt32LittleEndian(data[^4..]) != output.Length)
            throw new InvalidDataException("抖音压缩消息不完整。");
        return output.ToArray();
    }

    // Protobuf wire types 0/1/2/5. No recursive traversal or allocation for unknown fields.
    private ref struct Fields(ReadOnlySpan<byte> source)
    {
        private ReadOnlySpan<byte> _rest = source;
        public ReadOnlySpan<byte> Bytes { get; private set; }
        public ulong Number { get; private set; }

        public bool Next(out int tag)
        {
            tag = 0;
            if (_rest.IsEmpty) return false;
            ulong key = Varint();
            if (key is < 8 or > int.MaxValue) throw BadField();
            tag = (int)key;
            switch (tag & 7)
            {
                case 0: Number = Varint(); break;
                case 1: Take(8); break;
                case 2: Take(Varint()); break;
                case 5: Take(4); break;
                default: throw BadField();
            }
            return true;
        }

        private void Take(ulong size)
        {
            if (size > (ulong)_rest.Length) throw BadField();
            Bytes = _rest[..(int)size];
            _rest = _rest[(int)size..];
        }

        private ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift <= 63 && !_rest.IsEmpty; shift += 7)
            {
                byte b = _rest[0];
                _rest = _rest[1..];
                if (shift == 63 && b > 1) throw BadField();
                value |= (ulong)(b & 127) << shift;
                if (b < 128) return value;
            }
            throw BadField();
        }

        private static InvalidDataException BadField() => new("无法解析抖音消息字段。");
    }
}
