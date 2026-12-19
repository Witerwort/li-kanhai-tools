using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace CityAdjacencyLauncher;

internal enum LinkState { Enabled, Disabled }

internal sealed record AdjacencyInspection(LinkState State, int CityPairs, string Sha256);

internal static class AdjacencyFile
{
    private const int FileLength = 355632;
    private const int CityStart = 0x70F;
    private const int CityStride = 53;
    private const int NeighborStart = 0x1C;
    private const int NeighborSlots = 11;
    private const int ChecksumOffset = 0x1CF;
    private const int BodyOffset = 0x2F2;
    private static readonly BigInteger Modulus = new(0x3FDE03A3);
    private static readonly BigInteger VerifyExponent = new(0x220F799);
    private static readonly BigInteger WriteExponent = new(0xAA4D601);
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("SN14SCEXVER0001\0");

    internal static AdjacencyInspection Inspect(byte[] data)
    {
        if (data.Length != FileLength || !data.AsSpan(4, Signature.Length).SequenceEqual(Signature))
            throw new InvalidDataException("fixdataex.s14 的长度或文件标识与已验证的格式不符，已拒绝修改。");
        if (!ChecksumValid(data))
            throw new InvalidDataException("fixdataex.s14 校验失败，已拒绝修改。");
        CheckCityIdentities(data);

        var all = Enumerable.Range(1, 51).ToDictionary(id => id, id => ReadNeighbors(data, id));
        bool a = all[31].Contains(45), b = all[45].Contains(31);
        if (a != b)
            throw new InvalidDataException("交趾与昆明目前只有单向邻接，请先检查文件。");
        var edges = all.SelectMany(x => x.Value.Where(id => id <= 51).Select(id => (A: x.Key, B: (int)id))).ToHashSet();
        if (edges.Any(x => !edges.Contains((x.B, x.A))))
            throw new InvalidDataException("城市邻接表中存在其他单向关系，已拒绝修改。");
        return new(a ? LinkState.Enabled : LinkState.Disabled, edges.Count / 2,
            Convert.ToHexString(SHA256.HashData(data)));
    }

    private static void CheckCityIdentities(byte[] data)
    {
        if (ReadName(data, 31) != "交趾" || ReadName(data, 45) != "昆明" ||
            data[CityStart + 30 * CityStride + 0x27] != 31 ||
            data[CityStart + 44 * CityStride + 0x27] != 45)
            throw new InvalidDataException("城市编号与名称不符，已拒绝修改。");
    }

    internal static byte[] Toggle(byte[] original, LinkState desired)
    {
        var before = Inspect(original);
        if (before.State == desired) return (byte[])original.Clone();

        var edited = (byte[])original.Clone();
        WriteNeighbors(edited, 31, Change(ReadNeighbors(original, 31), 45, desired, beforeGate: 55));
        WriteNeighbors(edited, 45, Change(ReadNeighbors(original, 45), 31, desired));
        int sum = BodySum(edited);
        uint checksum = (uint)BigInteger.ModPow(new BigInteger(sum), WriteExponent, Modulus);
        BinaryPrimitives.WriteUInt32LittleEndian(edited.AsSpan(ChecksumOffset, 4), checksum);

        for (int i = 0; i < original.Length; i++)
            if (original[i] != edited[i] && !AllowedDifference(i))
                throw new InvalidDataException($"意外修改了文件偏移 0x{i:X}。");
        var after = Inspect(edited);
        if (after.State != desired || Math.Abs(after.CityPairs - before.CityPairs) != 1)
            throw new InvalidDataException("切换后邻接关系校验失败。");
        return edited;
    }

    private static bool AllowedDifference(int offset) =>
        offset is >= ChecksumOffset and < ChecksumOffset + 4 ||
        InNeighborBlock(offset, 31) || InNeighborBlock(offset, 45);

    private static bool InNeighborBlock(int offset, int cityId)
    {
        int start = CityStart + (cityId - 1) * CityStride + NeighborStart;
        return offset >= start && offset < start + NeighborSlots;
    }

    private static List<byte> Change(List<byte> source, byte other, LinkState desired, byte? beforeGate = null)
    {
        var result = new List<byte>(source);
        if (desired == LinkState.Disabled)
        {
            if (!result.Remove(other)) throw new InvalidDataException("指定城市对已不存在。");
        }
        else
        {
            if (result.Contains(other) || result.Count >= NeighborSlots)
                throw new InvalidDataException("相邻字段已满或存在重复城市。");
            int index = beforeGate.HasValue ? result.IndexOf(beforeGate.Value) : -1;
            if (index < 0) index = result.Count;
            result.Insert(index, other);
        }
        return result;
    }

    private static void WriteNeighbors(byte[] data, int cityId, List<byte> values)
    {
        int start = CityStart + (cityId - 1) * CityStride + NeighborStart;
        data.AsSpan(start, NeighborSlots).Clear();
        values.ToArray().CopyTo(data, start);
    }

    private static List<byte> ReadNeighbors(byte[] data, int cityId)
    {
        int start = CityStart + (cityId - 1) * CityStride + NeighborStart;
        var values = data.AsSpan(start, NeighborSlots);
        int length = values.IndexOf((byte)0);
        if (length < 0) length = NeighborSlots;
        if (values[length..].IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException($"城市 {cityId} 的邻接字段存在非连续数据。");
        var list = values[..length].ToArray().ToList();
        if (list.Any(x => x < 1 || x > 61) || list.Distinct().Count() != list.Count)
            throw new InvalidDataException($"城市 {cityId} 的邻接编号非法或重复。");
        return list;
    }

    private static string ReadName(byte[] data, int cityId)
    {
        int start = CityStart + (cityId - 1) * CityStride;
        return Encoding.Unicode.GetString(data, start, 8).Split('\0')[0];
    }

    private static int BodySum(byte[] data)
    {
        int sum = 0;
        for (int i = BodyOffset; i < data.Length; i++) sum = (sum + data[i]) & 0xFFFF;
        return sum;
    }

    private static bool ChecksumValid(byte[] data)
    {
        uint stored = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(ChecksumOffset, 4));
        return BigInteger.ModPow(new BigInteger(stored), VerifyExponent, Modulus) == BodySum(data);
    }
}
