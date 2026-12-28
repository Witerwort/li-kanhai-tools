using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace LiKanhaiTools;

internal static class LocalPatchRecovery
{
    internal static byte[] StripSections(byte[] image, string feature, params string[] names)
    {
        using var pe = new PEReader(new MemoryStream(image, false));
        var headers = pe.PEHeaders;
        var optional = headers.PEHeader ?? throw new InvalidDataException($"{feature}的 PE 文件头缺失。");
        var sections = headers.SectionHeaders;
        int first = sections.Length - names.Length;
        if (first <= 0 || !sections.Skip(first).Select(s => s.Name).SequenceEqual(names))
            throw new InvalidDataException($"{feature}的节区与其后续外部内容重叠，不能局部移除。");
        int tail = sections[first].PointerToRawData;
        int raw = tail;
        foreach (var section in sections.Skip(first))
        {
            if (section.PointerToRawData != raw || section.SizeOfRawData <= 0)
                throw new InvalidDataException($"{feature}的节区不是连续的已知布局。");
            raw = checked(raw + section.SizeOfRawData);
        }
        if (raw != image.Length || sections.Take(first).Any(s =>
                s.PointerToRawData > tail || (long)s.PointerToRawData + s.SizeOfRawData > tail))
            throw new InvalidDataException($"{feature}后还有外部文件数据，已保留原文件。");

        var result = image[..tail];
        int peOffset = headers.PEHeaderStartOffset;
        int table = peOffset + headers.CoffHeader.SizeOfOptionalHeader;
        result.AsSpan(table + 40 * first, 40 * names.Length).Clear();
        BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(peOffset - 18), checked((ushort)first));
        int alignment = optional.SectionAlignment;
        if (alignment != 0x1000 || optional.FileAlignment != 0x200)
            throw new InvalidDataException($"{feature}的 PE 节对齐不匹配。");
        int imageSize = sections.Take(first).Max(s =>
            checked((s.VirtualAddress + Math.Max(s.VirtualSize, s.SizeOfRawData) + alignment - 1) & -alignment));
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(peOffset + 56), imageSize);
        return result;
    }

    // 2.7 的已识别旧节表将 SizeOfHeaders 声明为 0x400，首节文件偏移实际为 0x600。
    // .ypfix 不增加该声明，其他前置工具节如 .govfix 已经使用 0x600。
    internal static void RestoreSectionHeaderSize(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, false));
        var headers = pe.PEHeaders;
        var sections = headers.SectionHeaders;
        if (headers.PEHeader is not { Magic: PEMagic.PE32Plus, SizeOfHeaders: 0x600 } ||
            headers.PEHeaderStartOffset != 0x190 ||
            sections.Length is not (10 or 11) || sections[0] is not { Name: ".text", PointerToRawData: 0x600 } ||
            sections[9] is not { Name: ".pacth", VirtualAddress: 0x21B7000,
                PointerToRawData: 0x1B21E00, SizeOfRawData: 0x28000 } ||
            sections.Length == 11 && sections[10].Name != ".ypfix") return;
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(headers.PEHeaderStartOffset + 60), 0x400);
    }

    internal static void RestoreSites(byte[] result, byte[] current, string feature,
        IEnumerable<(int Rva, string OriginalHex, string PatchedHex)> sites)
    {
        foreach (var (rva, original, patched) in sites)
        {
            var expected = Convert.FromHexString(patched);
            if (!current.AsSpan(PatchService.Offset(current, rva, expected.Length), expected.Length).SequenceEqual(expected))
                throw new InvalidDataException($"{feature}的修改点 0x{rva:X} 与原有补丁重叠。");
            var bytes = Convert.FromHexString(original);
            bytes.CopyTo(result, PatchService.Offset(result, rva, bytes.Length));
        }
    }

    internal static bool SameImage(byte[] actual, byte[] expected)
    {
        if (actual.Length != expected.Length) return false;
        int header = BinaryPrimitives.ReadInt32LittleEndian(actual.AsSpan(0x3C));
        int checksum = checked(header + 24 + 64);
        return actual.AsSpan(0, checksum).SequenceEqual(expected.AsSpan(0, checksum)) &&
            actual.AsSpan(checksum + 4).SequenceEqual(expected.AsSpan(checksum + 4));
    }
}
