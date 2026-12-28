using System.Buffers.Binary;
using System.Security.Cryptography;
using RulerSwitch;

namespace LiKanhaiTools;

internal sealed class AllianceSaveReport
{
    private readonly AllianceGame _game;
    public bool Valid { get; }
    public string Sha256 { get; }
    public string Reason { get; }
    public int BodyLength { get; }
    public AllianceStamp? Stamp { get; }
    public int[]? StatusCounts { get; }

    internal AllianceSaveReport(string reason, bool valid = false, string sha256 = "", int bodyLength = 0,
        AllianceStamp? stamp = null, AllianceGame? game = null, int[]? statusCounts = null)
    {
        Reason = reason;
        Valid = valid;
        Sha256 = sha256;
        BodyLength = bodyLength;
        Stamp = stamp;
        StatusCounts = statusCounts;
        _game = game ?? AllianceGame.Unknown;
    }

    // 只能恢复由同一份输入解出的记录。无标记、来源不明、关闭后另存一律无行程并停发。
    public AllianceGame Restore(bool enabled = true) => !Valid || Stamp is null
        ? AllianceGame.Unknown : enabled ? _game : _game.Close(AllianceFinish.Disabled);
}

internal static class AllianceSaveReader
{
    private const int Offset = 0x126;
    private const int MaxBody = 32 * 1024 * 1024;
    private const int MaxFile = 64 * 1024 * 1024;
    private static ReadOnlySpan<byte> LegionMagic => "KANHAI-LEGIO"u8;
    private const int SaveFrameHeader = 56;
    private const int MaxLegionPayload = 64 * 1024;
    private static ReadOnlySpan<byte> NativeEnd => [101, 0, 0, 0, 102, 0, 0, 0, 104, 0, 0, 0, 105, 0, 0, 0];

    public static AllianceSaveReport InspectFile(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) ||
                !string.Equals(Path.GetExtension(path), ".s14", StringComparison.OrdinalIgnoreCase))
                return new("请选择单个 .s14 存档。");

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaxFile) return new("存档超出检查大小限制。");
            byte[] input = new byte[(int)stream.Length];
            stream.ReadExactly(input);
            return InspectRoster(input);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            ArgumentException or NotSupportedException)
        {
            return new("无法只读打开该存档，请核对路径和文件占用。");
        }
    }

    private static byte[] ReadBody(ReadOnlySpan<byte> save)
    {
        if (save.Length < Offset + LwcCodec.HeaderSize || save.Length > MaxFile ||
            BinaryPrimitives.ReadInt32LittleEndian(save) != 92 ||
            !save.Slice(4, 16).SequenceEqual("SN14SVEXVER0000\0"u8))
            throw new InvalidDataException("无法确认版本 92 的存档头或文件大小。");

        var block = save[Offset..];
        var header = LwcCodec.ReadHeader(block);
        if (header.DecompressedSize is < 20 or > MaxBody)
            throw new InvalidDataException("存档解压大小超出检查范围。");
        Span<bool> used = stackalloc bool[256];
        used.Clear();
        foreach (byte item in block.Slice(LwcCodec.TableOffset, LwcCodec.TableSize))
        {
            if (used[item]) throw new InvalidDataException("存档压缩块的置换表含重复值。");
            used[item] = true;
        }

        var body = LwcCodec.Decompress(block, requireEnd: true);
        if (BinaryPrimitives.ReadInt32LittleEndian(body) != 92)
            throw new InvalidDataException("存档正文版本不匹配。");
        return body;
    }

    private static int NativeLength(ReadOnlySpan<byte> body)
    {
        int marker = body.IndexOf(NativeEnd);
        if (marker < 4 || body[(marker + 1)..].IndexOf(NativeEnd) >= 0)
            throw new InvalidDataException("无法确认唯一的原生正文结束标记。");
        return marker + NativeEnd.Length;
    }

    private static int FrameLength(ReadOnlySpan<byte> suffix, int maxPayload)
    {
        if (suffix.Length < SaveFrameHeader + SHA256.HashSizeInBytes)
            throw new InvalidDataException("存档扩展头不完整。");
        int payload = BinaryPrimitives.ReadInt32LittleEndian(suffix[20..]);
        if (payload <= 0 || payload > maxPayload ||
            payload > suffix.Length - SaveFrameHeader - SHA256.HashSizeInBytes)
            throw new InvalidDataException("存档扩展长度不符合已知格式。");
        return SaveFrameHeader + payload + SHA256.HashSizeInBytes;
    }

    private static void VerifyLegionFrame(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body,
        ReadOnlySpan<byte> frame)
    {
        if (!frame.StartsWith(LegionMagic) || FrameLength(frame, MaxLegionPayload) != frame.Length ||
            BinaryPrimitives.ReadInt32LittleEndian(frame[12..]) != 1 ||
            BinaryPrimitives.ReadInt32LittleEndian(frame[16..]) != body.Length ||
            !frame[^SHA256.HashSizeInBytes..].SequenceEqual(SHA256.HashData(frame[..^SHA256.HashSizeInBytes])))
            throw new InvalidDataException("军团叛乱存档扩展无法核对。");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        hash.AppendData(body);
        if (!frame[24..SaveFrameHeader].SequenceEqual(hash.GetHashAndReset()))
            throw new InvalidDataException("军团叛乱存档扩展与当前原生正文不匹配。");
    }

    // 文件入口还须验证人物段。计数包含未使用槽位，按原生状态字节 0..9 排列。
    private static int[] ReadRoster(ReadOnlySpan<byte> body)
    {
        ReadOnlySpan<byte> before = [9, 0, 0, 0, 31, 0, 0, 0, 10, 0, 0, 0, 0x73, 6, 0, 0];
        ReadOnlySpan<byte> after = [11, 0, 0, 0, 21, 0, 0, 0, 12, 0, 0, 0, 201, 0, 0, 0,
            13, 0, 0, 0, 201, 0, 0, 0];
        int start = body.IndexOf(before);
        if (start < 4 || body[(start + 1)..].IndexOf(before) >= 0)
            throw new InvalidDataException("无法确认唯一的存档武将段。");
        var rows = body[(start + before.Length)..];
        var counts = new int[10];
        for (int i = 0; i < 1651; i++)
        {
            if (rows.Length < 444 || rows[0xD9] > 9)
                throw new InvalidDataException("武将段不完整或存在未知身份。");
            counts[rows[0xD9]]++;
            uint units = BinaryPrimitives.ReadUInt32LittleEndian(rows[440..]);
            long bytes = 444 + (units == 0 ? 0 : 2L * Math.Max(1024u, units));
            if (bytes > rows.Length)
                throw new InvalidDataException("武将附加文字长度越界。");
            rows = rows[(int)bytes..];
        }
        if (!rows.StartsWith(after)) throw new InvalidDataException("武将段结束位置不匹配。");
        return counts;
    }

    public static AllianceSaveReport InspectRoster(ReadOnlySpan<byte> save) => Inspect(save, true);

    public static AllianceSaveReport Inspect(ReadOnlySpan<byte> save) => Inspect(save, false);

    private static AllianceSaveReport Inspect(ReadOnlySpan<byte> save, bool checkRoster)
    {
        try
        {
            var body = ReadBody(save);
            int length = NativeLength(body);
            int[]? counts = checkRoster ? ReadRoster(body.AsSpan(0, length)) : null;
            string digest = Convert.ToHexString(SHA256.HashData(save));
            var native = body.AsSpan(0, length);
            var suffix = body.AsSpan(length);
            int allianceLength = suffix.StartsWith(AllianceSnapshot.Magic) ? FrameLength(suffix, 2 * 1024 * 1024) : 0;
            if (suffix.Length > allianceLength)
                VerifyLegionFrame(save[..Offset], native, suffix[allianceLength..]);
            if (allianceLength == 0)
                return new("未发现流亡记录，无法判定首次启用或关闭后重存，暂停新发。", true,
                    digest, length, statusCounts: counts);

            var (stamp, game) = AllianceSnapshot.Decode(save[..Offset], native, suffix[..allianceLength]);
            return new("已核对流亡扩展和行程历史。仅限离线验证，尚未确认游戏兼容性。", true, digest,
                length, stamp, game, counts);
        }
        catch (InvalidDataException error)
        {
            return new(error.Message);
        }
        catch (System.Text.Json.JsonException)
        {
            return new("流亡扩展记录损坏，暂停新发。");
        }
    }

    // 仅用于内存兼容性试验。没有写回游戏、替换文件或改动用户进度的入口。
    public static byte[] Pack(ReadOnlySpan<byte> native, AllianceGame state, Guid branch, Guid snapshot)
    {
        var body = ReadBody(native);
        if (NativeLength(body) != body.Length) throw new InvalidDataException("存档已含流亡扩展，拒绝重复封装。");
        var stamp = new AllianceStamp(state.Campaign, branch, snapshot);
        var extension = AllianceSnapshot.Encode(native[..Offset], body, state, stamp);
        if (body.Length > MaxBody - extension.Length)
            throw new InvalidDataException("封装后正文超过检查范围。");
        byte[] expanded = [.. body, .. extension];
        byte[] output = [.. native[..Offset], .. LwcCodec.Compress(expanded)];
        var result = Inspect(output);
        if (!result.Valid || result.Stamp != stamp || !ReadBody(output).AsSpan().SequenceEqual(expanded))
            throw new InvalidDataException("存档内存往返核对失败。");
        return output;
    }
}
