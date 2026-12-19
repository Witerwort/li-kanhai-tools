using System.Buffers.Binary;

namespace LiKanhaiTools;

/// <summary>
/// 十关地区化程序补丁：抑制旧关隘对象/名称入口，并把过滤代码放进 .gate 节。
/// 数据文件由 GateService 同步切换。
/// </summary>
internal static class GatePatch
{
    private const int SectionRva = 0x21E6000;
    private const int CodeRva = 0x21E6100;
    private const string SectionName = ".gate";

    private static readonly byte[] Code = Convert.FromHexString(
        "83fa347501c348895c2410e9957303fe6681793a1c2d750331c0c30fb7413a3d0fbd0000e9509e02fe83fa34720683fa3d7701c348895c2410e9677303fe0fb7413a663db906744c663d1c2d7446663d4e3e7440663d0a3f743a663def3f7434663dea4a742e663d634f7428663d30557422663db15e741c663d616c7416663d36737410663d5db2740a3d0fbd0000e9e59d02fe31c0c3");

    // RVA, 原始字节, 补丁字节
    private static readonly (int Rva, string OriginalHex, string PatchedHex)[] Hooks =
    [
        (0x20FF70, "0FB7413A3D", "E9C961FD01"),
        (0x211290, "405348", "31C0C3"),
        (0x21D4A0, "48895C2410", "E9848CFC01"),
    ];

    private readonly record struct Section(int Index, int Rva, int VirtualSize, int RawPointer, int RawSize);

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
        var expected = System.Text.Encoding.ASCII.GetBytes(SectionName.PadRight(8, '\0'));
        for (int i = 0; i < count; i++)
        {
            int header = table + 40 * i;
            if (header + 40 > data.Length) break;
            if (!data.AsSpan(header, 8).SequenceEqual(expected)) continue;
            return new Section(i,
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
            int vs = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 8));
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 16));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(header + 20));
            long offset = (long)raw + rva - va;
            if (va <= rva && (long)rva + size <= (long)va + Math.Max(vs, rawSize) && offset >= 0 && offset + size <= data.Length)
                return (int)offset;
        }
        throw new InvalidDataException($"RVA 0x{rva:X} 不在 EXE 文件数据中。");
    }

    private static int Align(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    public static bool IsApplied(byte[] data)
    {
        try
        {
            var section = FindSection(data);
            if (section is null) return false;
            var hook = data.AsSpan(Offset(data, 0x211290, 3), 3);
            return hook.SequenceEqual(Convert.FromHexString("31C0C3"));
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    public static byte[] Apply(byte[] original)
    {
        if (FindSection(original) is not null)
            throw new InvalidDataException("EXE 已包含 .gate 节，无需重复应用关隘地区化。");
        foreach (var (rva, originalHex, _) in Hooks)
        {
            var expected = Convert.FromHexString(originalHex);
            var actual = original.AsSpan(Offset(original, rva, expected.Length), expected.Length);
            if (!actual.SequenceEqual(expected))
                throw new InvalidDataException($"关隘地区化补丁点 0x{rva:X} 与已验证版本不一致，已拒绝写入。");
        }

        var (count, table, optional) = Layout(original);
        int sectionAlignment = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 32));
        int fileAlignment = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 36));
        int firstRaw = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(table + 20));
        if (table + 40 * (count + 1) > firstRaw)
            throw new InvalidDataException("EXE 没有足够的节表空间，无法加入关隘地区化节。");
        for (int i = 0; i < count; i++)
        {
            int secHeader = table + 40 * i;
            int va = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(secHeader + 12));
            int vs = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(secHeader + 8));
            int secRawSize = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(secHeader + 16));
            int end = va + Math.Max(vs, secRawSize);
            if (va < SectionRva + 0x200 && end > SectionRva)
                throw new InvalidDataException("关隘地区化目标地址已被其它节占用，无法安全写入。");
        }

        int virtualSize = 0x100 + Code.Length;
        int rawSize = Align(virtualSize, fileAlignment);
        int raw = Align(original.Length, fileAlignment);
        var patched = new byte[raw + rawSize];
        original.CopyTo(patched, 0);
        var data = new byte[0x100 + Code.Length];
        Code.CopyTo(data, 0x100);
        data.CopyTo(patched, raw);

        int header = table + 40 * count;
        patched.AsSpan(header, 8).Clear();
        System.Text.Encoding.ASCII.GetBytes(SectionName).CopyTo(patched, header);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 8), virtualSize);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 12), SectionRva);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 16), rawSize);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 20), raw);
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(header + 36), 0x60000020);

        int pe = PeOffset(original);
        BinaryPrimitives.WriteUInt16LittleEndian(patched.AsSpan(pe + 6), (ushort)(count + 1));
        int sizeOfHeaders = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 60));
        sizeOfHeaders = Math.Max(sizeOfHeaders, Align(table + 40 * (count + 1), fileAlignment));
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(optional + 60), sizeOfHeaders);
        int image = BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(optional + 56));
        BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(optional + 56), Math.Max(image, Align(SectionRva + virtualSize, sectionAlignment)));

        foreach (var (rva, _, patchedHex) in Hooks)
        {
            var bytes = Convert.FromHexString(patchedHex);
            bytes.CopyTo(patched, Offset(patched, rva, bytes.Length));
        }
        return patched;
    }
}
