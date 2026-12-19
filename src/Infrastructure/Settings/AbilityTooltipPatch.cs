using System.Buffers.Binary;

namespace LiKanhaiTools;

/// <summary>
/// 曲海 2.7 战法提示保护：仅把提示字符串表的索引 3 映射到现有空字符串项 0。
/// 不改战法数值或战斗结算；未识别的 EXE 一律拒绝修改。
/// </summary>
internal static class AbilityTooltipPatch
{
    private const int LookupRva = 0x7B06C3;
    private const int CaveRva = 0x21DD000;
    private const int BeforeRva = 0x7B0693;
    private const int AfterRva = 0x7B06C8;
    private static readonly byte[] Original = Convert.FromHexString("4E8B44C438");
    private static readonly byte[] Before = Convert.FromHexString("4883F8287525498B7670498BCE498B3EE8C8ADA5FF0FB65624448BC841B007498BCEFF5748440FB6C0EB05450FB6466A");
    private static readonly byte[] After = Convert.FromHexString("4C8DA328010000BE01000000498BCC448BCE8D5602E87E1308004C8BB3680100");

    private readonly record struct Section(int Rva, int VirtualSize, int RawPointer, int RawSize, uint Flags);

    private static (int Pe, int Optional, int Table, int Count) Layout(byte[] data)
    {
        if (data.Length < 0x100 || data[0] != 'M' || data[1] != 'Z')
            throw new InvalidDataException("不是有效的 PE 主程序。");
        int pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        if (pe < 0 || pe + 24 > data.Length || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8))
            throw new InvalidDataException("PE 文件头无效。");
        int optional = pe + 24;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        if (table < optional || table + 40L * count > data.Length)
            throw new InvalidDataException("PE 节表超出文件范围。");
        return (pe, optional, table, count);
    }

    private static (int Offset, Section Section) Map(byte[] data, int rva, int size)
    {
        var (_, _, table, count) = Layout(data);
        for (int i = 0; i < count; i++)
        {
            int header = table + i * 40;
            int va = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 12));
            int virtualSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 8));
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 16));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 20));
            long offset = (long)raw + rva - va;
            if (va <= rva && (long)rva + size <= (long)va + rawSize &&
                offset >= 0 && offset + size <= data.Length)
                return ((int)offset, new Section(va, virtualSize, raw, rawSize,
                    BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(header + 36))));
        }
        throw new InvalidDataException($"RVA 0x{rva:X} 不在 EXE 文件数据中。");
    }

    private static byte[] Jump(int fromRva, int toRva)
    {
        byte[] bytes = new byte[5];
        bytes[0] = 0xE9;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), toRva - fromRva - 5);
        return bytes;
    }

    private static byte[] Cave()
    {
        // pushfq; cmp r8d,3; jne +3; xor r8d,r8d; popfq;
        // original mov r8,[rsp+r8*8+0x38]; jmp back.
        return [.. Convert.FromHexString("9C4183F80375034531C09D"), .. Original,
                .. Jump(CaveRva + 11 + Original.Length, LookupRva + Original.Length)];
    }

    private static void VerifyContext(byte[] data)
    {
        if (!data.AsSpan(Map(data, BeforeRva, Before.Length).Offset, Before.Length).SequenceEqual(Before) ||
            !data.AsSpan(Map(data, AfterRva, After.Length).Offset, After.Length).SequenceEqual(After))
            throw new InvalidDataException("战法提示函数与已验证的曲海 2.7 版本不符，未修改 EXE。");
        var (_, _, table, count) = Layout(data);
        bool executableCave = false;
        for (int i = 0; i < count; i++)
        {
            int header = table + i * 40;
            if (!data.AsSpan(header, 8).SequenceEqual(".pacth\0\0"u8)) continue;
            var cave = Map(data, CaveRva, Cave().Length).Section;
            executableCave = cave.Rva <= CaveRva && CaveRva + Cave().Length <= cave.Rva + cave.VirtualSize &&
                (cave.Flags & 0x20000000) != 0;
            break;
        }
        if (!executableCave)
            throw new InvalidDataException("未找到已验证的可执行补丁区，未修改 EXE。");
    }

    public static bool IsApplied(byte[] data)
    {
        try
        {
            VerifyContext(data);
            var hook = Map(data, LookupRva, Original.Length).Offset;
            var cave = Cave();
            return data.AsSpan(hook, Original.Length).SequenceEqual(Jump(LookupRva, CaveRva)) &&
                   data.AsSpan(Map(data, CaveRva, cave.Length).Offset, cave.Length).SequenceEqual(cave);
        }
        catch (InvalidDataException) { return false; }
    }

    public static byte[] Apply(byte[] original)
    {
        VerifyContext(original);
        int lookup = Map(original, LookupRva, Original.Length).Offset;
        byte[] cave = Cave();
        int caveOffset = Map(original, CaveRva, cave.Length).Offset;
        if (!original.AsSpan(lookup, Original.Length).SequenceEqual(Original) ||
            !original.AsSpan(caveOffset, cave.Length).SequenceEqual(new byte[cave.Length]))
            throw new InvalidDataException("战法提示补丁位或代码空白区已被修改，已拒绝覆盖。");
        byte[] target = (byte[])original.Clone();
        Jump(LookupRva, CaveRva).CopyTo(target, lookup);
        cave.CopyTo(target, caveOffset);
        UpdateChecksum(target);
        if (!IsApplied(target)) throw new InvalidDataException("战法提示补丁写入后校验失败。");
        return target;
    }

    private static void UpdateChecksum(byte[] data)
    {
        var (_, optional, _, _) = Layout(data);
        int offset = optional + 0x40;
        if (offset + 4 > data.Length) throw new InvalidDataException("PE 校验和字段越界。");
        ulong checksum = 0;
        for (int i = 0; i < data.Length; i += 4)
        {
            if (i == offset) continue;
            uint word = 0;
            for (int j = 0; j < 4 && i + j < data.Length; j++)
                word |= (uint)data[i + j] << (8 * j);
            checksum += word;
            if (checksum >= 0x1_0000_0000UL)
                checksum = (checksum & 0xFFFF_FFFFUL) + (checksum >> 32);
        }
        checksum = (checksum & 0xFFFF) + (checksum >> 16);
        checksum += checksum >> 16;
        uint result = (uint)(checksum & 0xFFFF) + (uint)data.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset), result);
    }
}
