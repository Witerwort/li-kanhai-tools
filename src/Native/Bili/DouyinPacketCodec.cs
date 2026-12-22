using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LiKanhaiTools.Native.Bili;

/// <summary>Decodes incoming PushFrame → Response → WebcastChatMessage for one live room, in order.</summary>
internal sealed class DouyinPacketCodec(long internalRoom, DateTimeOffset connectedAt)
{
    internal const int MaxFrame = 1024 * 1024;
    private const int MaxPayload = 4 * MaxFrame;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly HashSet<ulong> _seen = [];
    private readonly Queue<ulong> _recent = [];

    public IReadOnlyList<BiliDanmakuMessage> Parse(byte[] frame)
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
            ReadMessage(response.Bytes, messages);
        }
        return messages;
    }

    private void ReadMessage(ReadOnlySpan<byte> bytes, List<BiliDanmakuMessage> messages)
    {
        var message = new Fields(bytes);
        bool chat = false;
        ulong id = 0;
        ReadOnlySpan<byte> body = default;
        while (message.Next(out int tag))
        {
            if (tag == 10) chat = message.Bytes.SequenceEqual("WebcastChatMessage"u8);
            if (tag == 18) body = message.Bytes;
            if (tag == 24) id = message.Number;
        }
        if (!chat) return;

        var data = new Fields(body);
        ReadOnlySpan<byte> common = default, user = default, content = default;
        while (data.Next(out int tag))
        {
            if (tag == 10) common = data.Bytes;
            if (tag == 18) user = data.Bytes;
            if (tag == 26) content = data.Bytes;
        }
        if (content.Length is 0 or > 4096) return;
        var header = new Fields(common);
        ulong room = 0, created = 0, commonId = 0;
        while (header.Next(out int tag))
        {
            if (tag == 16) commonId = header.Number;
            if (tag == 24) room = header.Number;
            if (tag == 32) created = header.Number;
        }
        if (commonId != 0) id = commonId;
        if (internalRoom <= 0 || room != (ulong)internalRoom || id == 0 || _seen.Contains(id)) return;
        if (created < 10_000_000_000UL) created *= 1000;
        if (created == 0 || created > (ulong)DateTimeOffset.UtcNow.AddSeconds(30).ToUnixTimeMilliseconds()
            || (long)created < connectedAt.ToUnixTimeMilliseconds()) return;

        var author = new Fields(user);
        ReadOnlySpan<byte> name = default;
        while (author.Next(out int tag))
            if (tag == 26) name = author.Bytes;
        if (name.Length > 512) return;
        try
        {
            string text = StrictUtf8.GetString(content);
            if (string.IsNullOrWhiteSpace(text)) return;
            messages.Add(new(DateTimeOffset.Now, StrictUtf8.GetString(name), text));
        }
        catch (DecoderFallbackException) { return; } // Never convert a damaged command to a valid one.
        _recent.Enqueue(id);
        _seen.Add(id);
        if (_recent.Count > 8192) _seen.Remove(_recent.Dequeue());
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
