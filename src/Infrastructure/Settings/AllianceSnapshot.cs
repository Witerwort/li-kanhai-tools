using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiKanhaiTools;

internal sealed record AllianceStamp(Guid Campaign, Guid Branch, Guid Snapshot)
{
    internal bool Valid => Campaign != Guid.Empty && Branch != Guid.Empty && Snapshot != Guid.Empty;
}

// 格式 v1。位置紧跟原生四个尾标，在同一个解压正文中。仅用于离线往返，不向游戏写入。
// 标识、格式版本、原正文长度、JSON 长度、原生摘要、JSON、前述扩展区整体摘要。
internal static class AllianceSnapshot
{
    internal static ReadOnlySpan<byte> Magic => "KANHAI-EXILE"u8;
    private const int Prefix = 12 + 3 * sizeof(int) + SHA256.HashSizeInBytes;
    private const int MaxBytes = 2 * 1024 * 1024;
    private const int MaxSteps = 8192;
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 12
    };

    private sealed record Progress(AllianceStamp Stamp, int StartTurn, int Turn, ImmutableList<AllianceStep> Steps);

    private static byte[] NativeDigest(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(header);
        hash.AppendData(body);
        return hash.GetHashAndReset();
    }

    internal static byte[] Encode(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body, AllianceGame game,
        AllianceStamp stamp)
    {
        if (!stamp.Valid || game.Campaign != stamp.Campaign || game.Stopped || game.History.Count > MaxSteps)
            throw new InvalidDataException("不能封装未确认、已结束或超出记录上限的进度。");
        var progress = new Progress(stamp, game.StartTurn, game.Turn, game.History);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(progress, Options);
        if (json.Length > MaxBytes)
            throw new InvalidDataException("流亡历史过大，未截断或保存。");

        byte[] extension = new byte[Prefix + json.Length + SHA256.HashSizeInBytes];
        Magic.CopyTo(extension);
        BinaryPrimitives.WriteInt32LittleEndian(extension.AsSpan(12), 1);
        BinaryPrimitives.WriteInt32LittleEndian(extension.AsSpan(16), body.Length);
        BinaryPrimitives.WriteInt32LittleEndian(extension.AsSpan(20), json.Length);
        NativeDigest(header, body).CopyTo(extension, 24);
        json.CopyTo(extension, Prefix);
        SHA256.HashData(extension.AsSpan(0, Prefix + json.Length), extension.AsSpan(Prefix + json.Length));
        return extension;
    }

    internal static (AllianceStamp Stamp, AllianceGame Game) Decode(ReadOnlySpan<byte> header,
        ReadOnlySpan<byte> body, ReadOnlySpan<byte> extension)
    {
        if (extension.Length < Prefix + SHA256.HashSizeInBytes || !extension.StartsWith(Magic) ||
            BinaryPrimitives.ReadInt32LittleEndian(extension[12..]) != 1 ||
            BinaryPrimitives.ReadInt32LittleEndian(extension[16..]) != body.Length)
            throw new InvalidDataException("流亡扩展格式或原正文长度不匹配。");
        int length = BinaryPrimitives.ReadInt32LittleEndian(extension[20..]);
        if (length is <= 0 or > MaxBytes || extension.Length != Prefix + length + SHA256.HashSizeInBytes ||
            !extension[(Prefix + length)..].SequenceEqual(SHA256.HashData(extension[..(Prefix + length)])) ||
            !extension[24..Prefix].SequenceEqual(NativeDigest(header, body)))
            throw new InvalidDataException("流亡扩展与原生进度不一致或已损坏。");

        var payload = extension.Slice(Prefix, length);
        var progress = JsonSerializer.Deserialize<Progress>(payload, Options);
        if (progress?.Stamp is not { Valid: true } || progress.Steps is not { Count: <= MaxSteps })
            throw new InvalidDataException("缺少战局、分支、保存代际或行程记录。");

        var game = AllianceGame.Start(progress.Stamp.Campaign, progress.StartTurn);
        if (game.Campaign == Guid.Empty)
            throw new InvalidDataException("战局起始旬无效。");
        foreach (var step in progress.Steps)
        {
            if (step is null || step.Batch.IsDefault || step.Batch.Length > 5)
                throw new InvalidDataException("流亡历史记录不完整。");
            int count = game.History.Count;
            game = step.Observation is null
                ? game.Depart(step.Event, step.Batch.ToArray())
                : game.Advance(step.Turn, step.Person, step.Observation);
            if (game.History.Count != count + 1)
                throw new InvalidDataException("流亡历史存在重复或顺序冲突。");
        }

        // 用同一规则重建占用、代际、历史与回执。要求无丢项、无多余字段、无歧义。
        var replay = new Progress(progress.Stamp, game.StartTurn, game.Turn, game.History);
        if (game.Stopped || !payload.SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(replay, Options)))
            throw new InvalidDataException("流亡状态与历史回放不一致。");
        return (progress.Stamp, game);
    }
}
