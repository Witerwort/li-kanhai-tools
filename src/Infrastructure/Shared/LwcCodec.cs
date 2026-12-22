using System.Buffers.Binary;
using System.Numerics;

namespace RulerSwitch;

internal sealed record LwcBlockHeader(int DecompressedSize, int CompressedSize, int BlockLength, int PayloadOffset);

/// <summary>
/// LWC 正文压缩块编解码器（格式见 docs/scenario-s14-format.md）。
/// 解压：+0x000 u32 magic = 0x1A43574C，+0x004 解压后大小，+0x008 压缩载荷大小，
/// +0x00C 256 字节 literal 置换表，+0x10C 压缩载荷（MSB-first 位流，Elias-gamma 变体 + LZ77 回溯）。
/// 压缩：按正文频率构造 code→byte 置换表，literal 用逆表编码；贪心 LZ77 回溯（窗口 32768）。
/// </summary>
internal static class LwcCodec
{
    public const uint Magic = 0x1A43574C;
    public const int HeaderSize = 0x10C;
    public const int TableOffset = 0x0C;
    public const int TableSize = 0x100;
    public const int PayloadOffset = HeaderSize;
    public const int MaxDecompressedSize = 256 * 1024 * 1024;
    public const int CompressWindow = 32768;
    public const int CompressMaxChain = 64;
    public const int CompressMaxMatchLength = 65535;
    private const int HashBits = 16;
    private const int HashSize = 1 << HashBits;

    public static LwcBlockHeader ReadHeader(ReadOnlySpan<byte> block)
    {
        if (block.Length < HeaderSize)
            throw new InvalidDataException($"LWC 块头不完整：至少需要 0x{HeaderSize:X} 字节，实际 {block.Length} 字节。");

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(block);
        if (magic != Magic)
            throw new InvalidDataException($"LWC magic 不匹配：期望 0x{Magic:X8}，实际 0x{magic:X8}。");

        uint decompressed = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
        uint compressed = BinaryPrimitives.ReadUInt32LittleEndian(block[8..]);
        if (decompressed > MaxDecompressedSize)
            throw new InvalidDataException(
                $"LWC 解压后大小异常：{decompressed:N0} 字节，超过上限 {MaxDecompressedSize:N0} 字节。");

        long expectedLength = (long)HeaderSize + compressed;
        if (expectedLength != block.Length)
            throw new InvalidDataException(
                $"LWC 块长度不符：0x{HeaderSize:X} + 压缩载荷 {compressed:N0} = {expectedLength:N0} 字节，实际块长 {block.Length:N0} 字节。");

        return new LwcBlockHeader((int)decompressed, (int)compressed, block.Length, PayloadOffset);
    }

    /// <summary>解压完整 LWC 块；任何格式/数据错误都抛 InvalidDataException，绝不返回部分数据。</summary>
    public static byte[] Decompress(ReadOnlySpan<byte> block) => Decompress(block, requireEnd: false);

    internal static byte[] Decompress(ReadOnlySpan<byte> block, bool requireEnd)
    {
        var header = ReadHeader(block);
        byte[] output = new byte[header.DecompressedSize];
        if (header.DecompressedSize == 0 && !requireEnd) return output;

        ReadOnlySpan<byte> payload = block[PayloadOffset..];
        ReadOnlySpan<byte> table = block.Slice(TableOffset, TableSize);
        var reader = new BitReader(payload);
        int written = 0;
        while (written < output.Length)
        {
            int code = reader.ReadGamma();
            if (code < 0x100)
            {
                output[written++] = table[code];
                continue;
            }

            int distance = code - 0x100;
            if (distance <= 0)
                throw new InvalidDataException($"LWC 回溯距离非法：{distance}（输出偏移 {written}）。");
            if (distance > written)
                throw new InvalidDataException($"LWC 回溯距离越界：{distance} > 已输出 {written} 字节。");

            long length = (long)reader.ReadGamma() + 3;
            if (length > output.Length - written)
                throw new InvalidDataException($"LWC 回溯长度越界：{length} 字节 > 剩余 {output.Length - written} 字节。");

            int source = written - distance;
            for (int i = 0; i < length; i++) output[written++] = output[source++];
        }
        if (requireEnd) reader.VerifyEnd();
        return output;
    }

    public static bool TryDecompress(ReadOnlySpan<byte> block, out byte[]? body, out string? error)
    {
        try
        {
            body = Decompress(block);
            error = null;
            return true;
        }
        catch (OutOfMemoryException)
        {
            throw;
        }
        catch (Exception ex)
        {
            body = null;
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 把任意正文压缩成完整 LWC 块。置换表按字节出现频率构造（频率高的字节分配更短的 gamma code），
    /// literal 用逆表编码；同时使用贪心 LZ77 回溯减少体积。输出必须能被 <see cref="Decompress"/> 还原。
    /// </summary>
    public static byte[] Compress(byte[] body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (body.Length > MaxDecompressedSize)
            throw new InvalidDataException(
                $"正文过大，无法压缩：{body.Length:N0} 字节，超过上限 {MaxDecompressedSize:N0} 字节。");
        var (table, inverse) = BuildLiteralTables(body);
        var writer = new BitWriter(body.Length);
        if (body.Length > 0) EncodeBody(body, inverse, writer);

        byte[] payload = writer.ToArray();
        byte[] block = new byte[HeaderSize + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(block, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), (uint)body.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(8), (uint)payload.Length);
        table.CopyTo(block.AsSpan(TableOffset, TableSize));
        payload.CopyTo(block.AsSpan(PayloadOffset));
        return block;
    }

    private static (byte[] Table, int[] Inverse) BuildLiteralTables(byte[] body)
    {
        int[] counts = new int[256];
        foreach (byte value in body) counts[value]++;

        byte[] table = new byte[256];
        int[] order = new int[256];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (left, right) =>
        {
            int byCount = counts[right].CompareTo(counts[left]);
            return byCount != 0 ? byCount : left.CompareTo(right);
        });
        for (int code = 0; code < table.Length; code++) table[code] = (byte)order[code];

        int[] inverse = new int[256];
        Array.Fill(inverse, -1);
        for (int code = 0; code < table.Length; code++)
        {
            int value = table[code];
            if (inverse[value] >= 0)
                throw new InvalidDataException($"literal 置换表构造失败：字节 0x{value:X2} 重复。");
            inverse[value] = code;
        }
        return (table, inverse);
    }

    private static void EncodeBody(byte[] body, int[] inverse, BitWriter writer)
    {
        int count = body.Length;
        int[] head = new int[HashSize];
        Array.Fill(head, -1);
        int[] previous = new int[count];
        int position = 0;
        while (position < count)
        {
            var (bestLength, bestDistance) = FindMatch(body, position, head, previous);
            int step;
            if (UseMatch(body, position, inverse, bestLength, bestDistance))
            {
                WriteGamma(writer, bestDistance + 0x100);
                WriteGamma(writer, bestLength - 3);
                step = bestLength;
            }
            else
            {
                WriteGamma(writer, inverse[body[position]]);
                step = 1;
            }

            for (int i = 0; i < step; i++)
            {
                int inserted = position + i;
                if (inserted + 2 < count) Insert(body, inserted, head, previous);
            }
            position += step;
        }
    }

    private static (int Length, int Distance) FindMatch(byte[] body, int position, int[] head, int[] previous)
    {
        int count = body.Length;
        if (position + 2 >= count) return (0, 0);
        int bestLength = 0;
        int bestDistance = 0;
        int candidate = head[Hash(body, position)];
        int steps = 0;
        int maxLength = Math.Min(count - position, CompressMaxMatchLength);
        while (candidate >= 0 && steps < CompressMaxChain)
        {
            int distance = position - candidate;
            if (distance > CompressWindow) break;
            int length = MatchLength(body, candidate, position, maxLength);
            if (length > bestLength || (length == bestLength && length >= 3 && distance < bestDistance))
            {
                bestLength = length;
                bestDistance = distance;
            }
            if (bestLength >= maxLength) break;
            candidate = previous[candidate];
            steps++;
        }
        return (bestLength, bestDistance);
    }

    private static int MatchLength(byte[] body, int candidate, int position, int maxLength)
    {
        int length = 0;
        while (length < maxLength && body[candidate + length] == body[position + length]) length++;
        return length;
    }

    private static bool UseMatch(byte[] body, int position, int[] inverse, int bestLength, int bestDistance)
    {
        if (bestLength < 3) return false;
        long matchBits = GammaBitLength(bestDistance + 0x100) + GammaBitLength(bestLength - 3);
        long literalBits = 0;
        for (int i = 0; i < bestLength; i++) literalBits += GammaBitLength(inverse[body[position + i]]);
        return matchBits < literalBits;
    }

    public static bool TryCompress(byte[] body, out byte[]? block, out string? error)
    {
        try
        {
            block = Compress(body);
            error = null;
            return true;
        }
        catch (OutOfMemoryException)
        {
            throw;
        }
        catch (Exception ex)
        {
            block = null;
            error = ex.Message;
            return false;
        }
    }

    private static int Hash(ReadOnlySpan<byte> data, int position)
    {
        uint value = (uint)((data[position] << 16) | (data[position + 1] << 8) | data[position + 2]);
        return (int)((value * 2654435761u) >> (32 - HashBits));
    }

    private static void Insert(ReadOnlySpan<byte> data, int position, int[] head, int[] previous)
    {
        int hash = Hash(data, position);
        previous[position] = head[hash];
        head[hash] = position;
    }

    /// <summary>Elias-gamma 变体的 bit 长度：k+1 = floor(log2(value+2))，总长 2*(k+1)。</summary>
    private static int GammaBitLength(int value)
    {
        int prefixBits = 31 - BitOperations.LeadingZeroCount((uint)(value + 2));
        return prefixBits * 2;
    }

    private static void WriteGamma(BitWriter writer, int value)
    {
        int prefixBits = 31 - BitOperations.LeadingZeroCount((uint)(value + 2));
        int ones = prefixBits - 1;
        int first = (1 << prefixBits) - 2;
        int second = value - first;
        for (int i = 0; i < ones; i++) writer.WriteBit(1);
        writer.WriteBit(0);
        writer.WriteBits(second, prefixBits);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> bytes;
        private int buffer;
        private int bitCount;

        public BitWriter(int capacityHint) => bytes = new List<byte>(Math.Max(16, capacityHint / 2));

        public void WriteBit(int bit)
        {
            buffer = (buffer << 1) | (bit & 1);
            bitCount++;
            if (bitCount == 8)
            {
                bytes.Add((byte)buffer);
                buffer = 0;
                bitCount = 0;
            }
        }

        public void WriteBits(int value, int count)
        {
            for (int i = count - 1; i >= 0; i--) WriteBit((value >> i) & 1);
        }

        public byte[] ToArray()
        {
            if (bitCount > 0) bytes.Add((byte)(buffer << (8 - bitCount)));
            return bytes.ToArray();
        }
    }

    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> data;
        private int position;

        public BitReader(ReadOnlySpan<byte> data)
        {
            this.data = data;
            position = 0;
        }

        public int ReadBit()
        {
            long totalBits = (long)data.Length * 8;
            if (position >= totalBits)
                throw new InvalidDataException($"LWC 压缩位流提前结束（已读 {position} 位，共 {totalBits} 位）。");
            int value = (data[position >> 3] >> (7 - (position & 7))) & 1;
            position++;
            return value;
        }

        public void VerifyEnd()
        {
            long remaining = (long)data.Length * 8 - position;
            if (remaining >= 8 || remaining > 0 && (data[^1] & ((1 << (int)remaining) - 1)) != 0)
                throw new InvalidDataException("LWC 压缩正文后存在多余数据。");
        }

        public int ReadGamma()
        {
            int count = 0;
            int first = 0;
            while (true)
            {
                int bit = ReadBit();
                count++;
                if (bit == 0)
                {
                    first <<= 1;
                    break;
                }
                if (count >= 30)
                    throw new InvalidDataException("LWC 变长编码前缀非法（连续 1 位过多）。");
                first = (first << 1) | 1;
            }

            int second = 0;
            for (int i = 0; i < count; i++) second = (second << 1) | ReadBit();
            return second + first;
        }
    }
}
