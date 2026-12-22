using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

internal readonly record struct BiliDanmakuMessage(DateTimeOffset ReceivedAt, string UserName, string Text)
{
    public bool FromPage { get; init; }
    public bool UnconfirmedHistory { get; init; }
    public bool HistoryAlreadyDisplayed { get; init; }
}

internal sealed class BiliPacketCodec
{
    private const int HeaderSize = 16;
    private const int MaxPayload = 8 * 1024 * 1024;
    private const int MaxDepth = 4;

    public event Action<BiliDanmakuMessage>? Danmaku;
    public event Action? Heartbeat;
    public event Action<int>? AuthReply;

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

    public void Parse(ReadOnlySpan<byte> bytes) => ParsePackets(bytes, 0);

    private void ParsePackets(ReadOnlySpan<byte> bytes, int depth)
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
            ParseBody(operation, version, body, depth);
            offset += length;
        }
    }

    private void ParseBody(int operation, int version, ReadOnlySpan<byte> body, int depth)
    {
        if (operation == 5)
        {
            if (version is 2 or 3)
            {
                var expanded = Expand(body, version);
                ParsePackets(expanded, depth + 1);
            }
            else if (version is 0 or 1) ParseCommand(body);
        }
        else if (operation == 3) Heartbeat?.Invoke();
        else if (operation == 8)
        {
            using var document = JsonDocument.Parse(body.ToArray());
            var code = document.RootElement.TryGetProperty("code", out var value) && value.TryGetInt32(out var number)
                ? number : int.MinValue;
            AuthReply?.Invoke(code);
        }
    }

    private static byte[] Expand(ReadOnlySpan<byte> input, int version)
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
            if (output.Length + read > MaxPayload) throw new InvalidDataException("解压后的弹幕数据过大");
            output.Write(buffer, 0, read);
        }
        return output.ToArray();
    }

    private void ParseCommand(ReadOnlySpan<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            var root = document.RootElement;
            if (!root.TryGetProperty("cmd", out var command)
                || command.GetString()?.StartsWith("DANMU_MSG", StringComparison.Ordinal) != true) return;
            var info = root.GetProperty("info");
            var text = info[1].GetString() ?? string.Empty;
            var user = info[2][1].GetString();
            Danmaku?.Invoke(new BiliDanmakuMessage(DateTimeOffset.Now,
                string.IsNullOrWhiteSpace(user) ? "匿名用户" : user, text));
        }
        catch (JsonException) { }
        catch (InvalidOperationException) { }
        catch (IndexOutOfRangeException) { }
        catch (ArgumentOutOfRangeException) { }
        catch (KeyNotFoundException) { }
    }
}
