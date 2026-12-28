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
        if (pe < 0 || pe > data.Length - 24 || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8))
            throw new InvalidDataException("PE 文件头无效。");
        return pe;
    }

    private static (int Count, int Table, int Optional) Layout(byte[] data)
    {
        int pe = PeOffset(data);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int optional = pe + 24;
        int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        if (count == 0 || table < optional + 64 || table > data.Length - count * 40)
            throw new InvalidDataException("PE 节表无效。");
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

    // 2.8 节表可能已经用满。已有 .aitime 内置代码原地保留，否则只使用核验过的 .pacth 空位。
    private const int Gate28Rva = 0x21DD100;
    private static byte[] Jump28(int from, int to)
    {
        var jump = new byte[] { 0xE9, 0, 0, 0, 0 };
        BinaryPrimitives.WriteInt32LittleEndian(jump.AsSpan(1), to - from - 5);
        return jump;
    }

    private static byte[] Code28()
    {
        var payload = Code.ToArray();
        foreach (int at in new[] { 0x0B, 0x24, 0x39, 0x8F })
        {
            int destination = CodeRva + at + 5 + BinaryPrimitives.ReadInt32LittleEndian(Code.AsSpan(at + 1));
            Jump28(Gate28Rva + at, destination).CopyTo(payload, at);
        }
        return payload;
    }

    internal static bool Embedded28(byte[] image)
    {
        var (count, table, _) = Layout(image);
        for (int i = 0; i < count; i++)
        {
            int header = table + i * 40;
            if (!image.AsSpan(header, 8).SequenceEqual(".aitime\0"u8)) continue;
            int Read(int delta) => BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(header + delta));
            if (Read(12) != SectionRva || Read(8) < 0x100 + Code.Length || Read(16) < 0x100 + Code.Length ||
                (Read(36) & 0x20000000) == 0) return false;
            return image.AsSpan(Read(20) + 0x100, Code.Length).SequenceEqual(Code);
        }
        return false;
    }

    private static byte[] Hook28(int index, bool embedded) => index switch
    {
        0 when !embedded => Jump28(Hooks[0].Rva, Gate28Rva + 0x3E),
        2 when !embedded => Jump28(Hooks[2].Rva, Gate28Rva + 0x29),
        _ => Convert.FromHexString(Hooks[index].PatchedHex)
    };

    internal static bool Read28(byte[] image)
    {
        bool embedded = Embedded28(image), off = true, on = true;
        string[] tails = ["0FBD0000771B", "83EC20488BD1", "574883EC2048"];
        for (int i = 0; i < Hooks.Length; i++)
        {
            var original = Convert.FromHexString(Hooks[i].OriginalHex);
            int at = Offset(image, Hooks[i].Rva, original.Length + 6);
            var actual = image.AsSpan(at, original.Length);
            if (!image.AsSpan(at + original.Length, 6).SequenceEqual(Convert.FromHexString(tails[i])))
                throw new InvalidDataException("关隘入口指令不匹配。");
            off &= actual.SequenceEqual(original);
            on &= actual.SequenceEqual(Hook28(i, embedded));
        }
        if (!embedded)
        {
            var body = image.AsSpan(Offset(image, Gate28Rva, Code.Length), Code.Length);
            on &= body.SequenceEqual(Code28());
            off &= body.IndexOfAnyExcept((byte)0) < 0;
        }
        if (!off && !on) throw new InvalidDataException("关隘入口或预留区域已被其他修改占用。");
        return on;
    }

    internal static void Set28(byte[] image, bool enabled)
    {
        if (Read28(image) == enabled) return;
        bool embedded = Embedded28(image);
        for (int i = 0; i < Hooks.Length; i++)
        {
            var bytes = enabled ? Hook28(i, embedded) : Convert.FromHexString(Hooks[i].OriginalHex);
            bytes.CopyTo(image, Offset(image, Hooks[i].Rva, bytes.Length));
        }
        if (!embedded)
            (enabled ? Code28() : new byte[Code.Length]).CopyTo(image, Offset(image, Gate28Rva, Code.Length));
    }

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

    // Windows 映像映射要求相邻节的虚拟范围按节对齐后连续。
    // 只扩展已知前一节的零填充区，保留 .gate、全部代码、文件位置和原始数据长度。
    private static int? GapHeader(byte[] image)
    {
        if (FindSection(image) is not { Index: > 0, Rva: SectionRva } gate)
            throw new InvalidDataException("找不到已知的关隘节。");
        var (_, table, optional) = Layout(image);
        int header = table + (gate.Index - 1) * 40;
        int Read(int at) => BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(at));
        int rva = Read(header + 12), size = Read(header + 8), raw = Read(header + 16);
        if (Read(optional + 32) != 0x1000 || Read(optional + 36) != 0x200 ||
            rva <= 0 || rva % 0x1000 != 0 || size <= 0 || raw <= 0 ||
            (long)rva + Math.Max(size, raw) > SectionRva)
            throw new InvalidDataException("关隘节前的虚拟地址或对齐参数异常。");
        if (Align(rva + Math.Max(size, raw), 0x1000) == SectionRva) return null;
        var name = image.AsSpan(header, 8);
        if (name.SequenceEqual(".pacth\0\0"u8) && rva == 0x21B7000 && size == 0x28000 && raw == 0x28000 ||
            name.SequenceEqual(".ypfix\0\0"u8) && rva == 0x21DF000 && size <= 0x200 && raw == 0x200 &&
            YangpingPatch.IsApplied(image))
            return header;
        throw new InvalidDataException("关隘节前存在未识别的空隙，已拒绝扩展。");
    }

    internal static bool NeedsRepair(byte[] image) => IsApplied(image) && GapHeader(image) != null;

    internal static byte[] FillGap(byte[] image)
    {
        int? header = GapHeader(image);
        if (header is not int at) return image;
        var result = image.ToArray();
        int rva = BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(at + 12));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(at + 8), SectionRva - rva);
        return result;
    }

    public static byte[] Apply(byte[] original) => FillGap(ApplyLegacy(original));

    internal static byte[] Strip(byte[] current)
    {
        if (FindSection(current) is null) return current;
        var result = LocalPatchRecovery.StripSections(current, "关隘", SectionName);
        LocalPatchRecovery.RestoreSites(result, current, "关隘", Hooks);
        LocalPatchRecovery.RestoreSectionHeaderSize(result);
        bool legacy = LocalPatchRecovery.SameImage(current, ApplyLegacy(result));
        var (count, table, optional) = Layout(result);
        int prior = table + (count - 1) * 40;
        var name = result.AsSpan(prior, 8);
        int rva = BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(prior + 12));
        int declared = BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(prior + 8));
        int size = name.SequenceEqual(".pacth\0\0"u8) && rva == 0x21B7000 ? 0x28000 :
            name.SequenceEqual(".ypfix\0\0"u8) && rva == 0x21DF000 ? YangpingPatch.PayloadSize : 0;
        if (size > 0 && declared == SectionRva - rva && declared != size)
        {
            var normalized = result.ToArray();
            BinaryPrimitives.WriteInt32LittleEndian(normalized.AsSpan(prior + 8), size);
            BinaryPrimitives.WriteInt32LittleEndian(normalized.AsSpan(optional + 56),
                Align(rva + Math.Max(size, BinaryPrimitives.ReadInt32LittleEndian(result.AsSpan(prior + 16))), 0x1000));
            if (LocalPatchRecovery.SameImage(current, Apply(normalized))) return normalized;
        }
        if (!legacy)
            throw new InvalidDataException("关隘补丁节与已核实的本工具布局不匹配。");
        return result;
    }

    // 只供完整重建旧布局进行识别。不得直接保存缺页的旧版本。
    internal static byte[] ApplyLegacy(byte[] original)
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
        if (sectionAlignment != 0x1000 || fileAlignment != 0x200)
            throw new InvalidDataException("关隘节对齐参数不兼容。");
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
