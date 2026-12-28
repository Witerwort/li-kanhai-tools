using System.Buffers.Binary;

namespace LiKanhaiTools;

/// <summary>
/// 自建武将随机内心补丁：在 EXE 末尾追加可执行 .heart 节，
/// 把人物初始化函数入口改成跳转到随机化代码。
/// 目标函数入口和随机化代码来自已验证的曲海 2.7/2.8 码基座。
/// </summary>
internal static class HeartPatch
{
    private const int FunctionRva = 0x1F9F20;
    private const string SectionName = ".heart";

    // 原函数入口前 5 字节：40 55 48 8D AC（push rbp; lea rbp,[rsp-...]）
    private static readonly byte[] OriginalEntry = [0x40, 0x55, 0x48, 0x8D, 0xAC];

    // 已汇编的随机化代码（211 字节，位置无关，只访问 rcx 指向的人物对象）。
    private static readonly byte[] Code = Convert.FromHexString(
        "0fb741102db90b00003d960000000f83be0000004469d0b979379e4181c2157c4a7f4c8d81a20100004533c9418bc2c1e00d4433d0418bc2c1e8114433d0418bc2c1e0054433d0418bc233d241bb1400000041f7f383fa02721683fa05721883fa0a721a83fa0f7219ba14000000eb17baecffffffeb10baf6ffffffeb0933d2eb05ba0a000000664189104983c00241ffc14183f90c759466c781a8010000000066c781aa010000000066c781ac0100000000418bc233d241bb0300000041f7f34c8d81a8010000b8140000006641890450c3");

    private readonly record struct Section(int Index, int HeaderOffset, int Rva, int VirtualSize,
        int RawPointer, int RawSize);

    private static int PeOffset(byte[] data)
    {
        if (data.Length < 0x100 || data[0] != 'M' || data[1] != 'Z')
            throw new InvalidDataException("不是有效的 PE 主程序。");
        int pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        if (pe < 0 || pe + 24 > data.Length || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8))
            throw new InvalidDataException("PE 文件头无效。");
        return pe;
    }

    private static (int Count, int Table, int Optional) Layout(byte[] data)
    {
        int pe = PeOffset(data);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int optional = pe + 24;
        int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        return (count, table, optional);
    }

    private static Section? FindSection(byte[] data)
    {
        var (count, table, _) = Layout(data);
        for (int i = 0; i < count; i++)
        {
            int header = table + 40 * i;
            if (header + 40 > data.Length) break;
            var expected = System.Text.Encoding.ASCII.GetBytes(SectionName.PadRight(8, '\0'));
            if (!data.AsSpan(header, 8).SequenceEqual(expected))
                continue;
            return new Section(
                i,
                header,
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 12)),
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 8)),
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 20)),
                BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 16)));
        }
        return null;
    }

    private static int Offset(byte[] data, int rva, int size = 1)
    {
        var (count, table, _) = Layout(data);
        for (int i = 0; i < count; i++)
        {
            int header = table + 40 * i;
            int va = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 12));
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 16));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 20));
            long offset = (long)raw + rva - va;
            if (va <= rva && (long)rva + size <= (long)va + rawSize && offset >= 0 && offset + size <= data.Length)
                return (int)offset;
        }
        throw new InvalidDataException($"RVA 0x{rva:X} 不在 EXE 文件数据中。");
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    /// <summary>所有现有节的最大 RVA 末尾；节表顺序不一定等于 RVA 顺序。</summary>
    private static int MaxSectionEnd(byte[] data)
    {
        var (count, table, _) = Layout(data);
        int end = 0;
        for (int i = 0; i < count; i++)
        {
            int header = table + 40 * i;
            if (header + 40 > data.Length) break;
            int virtualSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 8));
            int rva = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 12));
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 16));
            end = Math.Max(end, rva + Math.Max(virtualSize, rawSize));
        }
        return end;
    }

    public static bool IsApplied(byte[] data)
    {
        try
        {
            var section = FindSection(data);
            if (section is null) return false;
            var entry = data.AsSpan(Offset(data, FunctionRva, 5), 5);
            if (entry[0] != 0xE9) return false;
            int rel = BinaryPrimitives.ReadInt32LittleEndian(entry[1..]);
            return FunctionRva + 5 + rel == section.Value.Rva;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static byte[] Apply(byte[] original)
    {
        if (FindSection(original) is not null)
            throw new InvalidDataException("EXE 已包含 .heart 节，无需重复应用随机内心。");
        if (!original.AsSpan(Offset(original, FunctionRva, 5), 5).SequenceEqual(OriginalEntry))
            throw new InvalidDataException("人物内心初始化函数入口与已验证版本不一致，已拒绝写入。");

        var (count, table, optional) = Layout(original);
        int sectionAlignment = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 32));
        int fileAlignment = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 36));
        int firstRaw = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(table + 20));
        if (table + 40 * (count + 1) > firstRaw)
            throw new InvalidDataException("EXE 没有足够的节表空间，无法加入随机内心节。");

        int newRva = Align(MaxSectionEnd(original), sectionAlignment);
        int newRaw = Align(original.Length, fileAlignment);
        int rawSize = Align(Code.Length, fileAlignment);

        var patched = new byte[newRaw + rawSize];
        original.CopyTo(patched, 0);

        int header = table + 40 * count;
        patched.AsSpan(header, 8).Clear();
        System.Text.Encoding.ASCII.GetBytes(SectionName).CopyTo(patched, header);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 8), Code.Length);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 12), newRva);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 16), rawSize);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 20), newRaw);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 36), 0x60000020);

        int pe = PeOffset(original);
        BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(pe + 6), (ushort)(count + 1));
        int sizeOfHeaders = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 60));
        sizeOfHeaders = Math.Max(sizeOfHeaders, Align(table + 40 * (count + 1), fileAlignment));
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(optional + 60), sizeOfHeaders);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(optional + 56), Align(newRva + Code.Length, sectionAlignment));

        Code.CopyTo(patched, newRaw);
        int functionOffset = Offset(patched, FunctionRva, 5);
        patched[functionOffset] = 0xE9;
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(functionOffset + 1),
            newRva - (FunctionRva + 5));
        return patched;
    }

    /// <summary>去掉 .heart 节并把函数入口恢复为原字节；必须传入原版 EXE 以获得原始文件长度。</summary>
    public static byte[] Strip(byte[] current, byte[]? original = null)
    {
        var section = FindSection(current) ?? throw new InvalidDataException("当前 EXE 没有 .heart 节。");
        var (count, table, optional) = Layout(current);
        if (section.Index != count - 1)
            throw new InvalidDataException("随机内心节不在最后，无法安全移除。");
        if (section.RawPointer + section.RawSize != current.Length)
            throw new InvalidDataException("随机内心节之后还有数据，无法安全移除。");
        if (section.RawPointer < 0x1000)
            throw new InvalidDataException("随机内心节偏移异常。");

        var restored = new byte[section.RawPointer];
        current.AsSpan(0, section.RawPointer).CopyTo(restored);
        int functionOffset = Offset(restored, FunctionRva, 5);
        OriginalEntry.CopyTo(restored, functionOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(restored.AsSpan(PeOffset(restored) + 6), (ushort)(count - 1));
        restored.AsSpan(table + 40 * (count - 1), 40).Clear();
        int sectionAlignment = BinaryPrimitives.ReadInt32LittleEndian(restored.AsSpan(optional + 32));
        int restoredHeaders = BinaryPrimitives.ReadInt32LittleEndian((original ?? current).AsSpan(optional + 60));
        BinaryPrimitives.WriteInt32LittleEndian(restored.AsSpan(optional + 60), restoredHeaders);
        BinaryPrimitives.WriteInt32LittleEndian(restored.AsSpan(optional + 56), Align(MaxSectionEnd(restored), sectionAlignment));
        if (original is null) LocalPatchRecovery.RestoreSectionHeaderSize(restored);
        if (!LocalPatchRecovery.SameImage(current, Apply(restored)))
            throw new InvalidDataException("随机内心节内容或入口已被其他修改覆盖。");
        return restored;
    }
}
