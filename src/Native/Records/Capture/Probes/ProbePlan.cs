using System.Buffers.Binary;
using System.Security.Cryptography;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

internal sealed record ProbeBreakpoint(uint Rva, ulong Address, byte Original);

/// <summary>Breakpoints discovered from the running game's actual executable image.</summary>
internal sealed record ProbePlan(
    string ExeSha256,
    ProbeBreakpoint Capture,
    ProbeBreakpoint DuelStart,
    ProbeBreakpoint DuelResult, ProbeBreakpoint? Defeat = null);

internal static class ProbePlanner
{
    internal static readonly byte[] DefeatSignature =
        Convert.FromHexString("4585ED0F8410020000448B8C24C0000000448B8424B8000000E9E8010000");
    private static ReadOnlySpan<byte> CapturePrefix => [0xBA, 0x06, 0x00, 0x00, 0x00, 0x48, 0x8B, 0xCD];
    private static ReadOnlySpan<byte> CaptureSetterPrefix => [0x85, 0xD2, 0x79, 0x08, 0xC6, 0x81];
    private static ReadOnlySpan<byte> CaptureSetterSuffix => [0x00, 0xC3];
    private static ReadOnlySpan<byte> DuelStartSignature =>
        [0x48, 0x8B, 0xC4, 0x57, 0x48, 0x81, 0xEC, 0x50, 0x01, 0x00, 0x00,
         0x48, 0xC7, 0x44, 0x24, 0x30, 0xFE, 0xFF, 0xFF, 0xFF];
    private static ReadOnlySpan<byte> DuelStateWrite =>
        [0xC7, 0x81, 0xAC, 0x04, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00];

    internal static ProbePlan Create(string exePath, ulong moduleBase)
    {
        if (moduleBase < 0x10000 || !File.Exists(exePath))
            throw new InvalidOperationException("游戏模块地址或 EXE 路径无效，拒绝注入断点。");

        byte[] file = File.ReadAllBytes(exePath);
        string sha = Convert.ToHexString(SHA256.HashData(file));

        var sections = ReadSections(file);
        var text = SectionNamed(sections, ".text");
        var pdata = SectionNamed(sections, ".pdata");
        var capture = FindCapture(file, text, pdata, sections);
        var duel = FindDuel(file, text);
        if (capture.Count != 1 || duel.Count != 1)
            throw new InvalidOperationException($"探针特征不唯一：抓捕 {capture.Count} 处，单挑 {duel.Count} 组；拒绝注入断点。");

        // 曲海 2.7 / 2.8 简中的部队兵力归零成功分支。可选开关会改变整个文件的哈希。
        ProbeBreakpoint? defeat = null;
        if (MapRva(sections, 0x16AD56) is int offset && offset >= text.RawOffset &&
            offset + DefeatSignature.Length <= text.RawOffset + text.RawSize &&
            file.AsSpan(offset, DefeatSignature.Length).SequenceEqual(DefeatSignature))
            defeat = Breakpoint(file, sections, 0x16AD5F, moduleBase);
        return new ProbePlan(sha,
            Breakpoint(file, sections, capture[0], moduleBase),
            Breakpoint(file, sections, duel[0].Start, moduleBase),
            Breakpoint(file, sections, duel[0].Result, moduleBase), defeat);
    }

    private sealed record Section(string Name, uint Rva, uint VirtualSize, int RawOffset, int RawSize);

    private static IReadOnlyList<Section> ReadSections(byte[] file)
    {
        var (first, count) = ReadSectionTable(file);
        var result = new List<Section>(count);
        for (int index = 0; index < count; index++)
        {
            int cursor = first + index * 40;
            string name = System.Text.Encoding.ASCII.GetString(file, cursor, 8).TrimEnd('\0');
            uint virtualSize = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 8, 4));
            uint rva = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 12, 4));
            int rawSize = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 16, 4)));
            int rawOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 20, 4)));
            if (rawOffset < 0 || rawSize < 0 || (long)rawOffset + rawSize > file.Length)
                throw new InvalidDataException($"游戏 EXE 的 {name} 节越界。");
            result.Add(new Section(name, rva, virtualSize, rawOffset, rawSize));
        }
        return result;
    }

    private static (int First, int Count) ReadSectionTable(byte[] file)
    {
        if (file.Length < 0x100 || file[0] != 'M' || file[1] != 'Z')
            throw new InvalidDataException("游戏 EXE 缺少 MZ 头。");
        int pe = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(0x3C, 4)));
        if (pe < 0 || pe + 24 > file.Length || file[pe] != 'P' || file[pe + 1] != 'E' || file[pe + 2] != 0)
            throw new InvalidDataException("游戏 EXE 缺少 PE 头。");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(pe + 6, 2));
        int optional = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(pe + 20, 2));
        if (count is < 1 or > 96 || optional < 0x60)
            throw new InvalidDataException("游戏 EXE 节表无效。");
        int first = checked(pe + 24 + optional);
        if (first + count * 40 > file.Length)
            throw new InvalidDataException("游戏 EXE 节表越界。");
        return (first, count);
    }

    private static Section SectionNamed(IReadOnlyList<Section> sections, string name) =>
        sections.SingleOrDefault(item => item.Name == name)
            ?? throw new InvalidDataException($"游戏 EXE 缺少 {name} 节。");

    private static List<uint> FindCapture(byte[] file, Section text, Section pdata,
        IReadOnlyList<Section> sections)
    {
        var results = new List<uint>();
        ReadOnlySpan<byte> code = file.AsSpan(text.RawOffset, text.RawSize);
        for (int found = 0; found <= code.Length - 40; found++)
        {
            if (!code.Slice(found, CapturePrefix.Length).SequenceEqual(CapturePrefix)) continue;
            for (int delta = 8; delta < 18; delta++)
            {
                if (code[found + delta] != 0xE8) continue;
                uint call = checked(text.Rva + (uint)(found + delta));
                int displacement = BinaryPrimitives.ReadInt32LittleEndian(code.Slice(found + delta + 1, 4));
                long destination = (long)call + 5 + displacement;
                if (destination < 0 || destination > uint.MaxValue) continue;
                int? offset = MapRva(sections, (uint)destination);
                if (offset is null || offset.Value + 12 > file.Length) continue;
                ReadOnlySpan<byte> setter = file.AsSpan(offset.Value, 12);
                if (!setter[..6].SequenceEqual(CaptureSetterPrefix) ||
                    !setter[10..12].SequenceEqual(CaptureSetterSuffix)) continue;
                uint statusOffset = BinaryPrimitives.ReadUInt32LittleEndian(setter[6..10]);
                if (statusOffset is 0 or >= 0x200) continue;
                if (!InPdataFunction(file, pdata, call)) continue;
                results.Add(call);
                break;
            }
        }
        return results;
    }

    private static bool InPdataFunction(byte[] file, Section pdata, uint rva)
    {
        for (int cursor = pdata.RawOffset; cursor <= pdata.RawOffset + pdata.RawSize - 12; cursor += 12)
        {
            uint start = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor, 4));
            uint end = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(cursor + 4, 4));
            if (start <= rva && rva < end) return true;
        }
        return false;
    }

    private static List<(uint Start, uint Result)> FindDuel(byte[] file, Section text)
    {
        var results = new List<(uint, uint)>();
        ReadOnlySpan<byte> code = file.AsSpan(text.RawOffset, text.RawSize);
        for (int found = 0; found <= code.Length - 0x179; found++)
        {
            if (!code.Slice(found, DuelStartSignature.Length).SequenceEqual(DuelStartSignature)) continue;
            if (code.Slice(found, 90).IndexOf(DuelStateWrite) < 0) continue;
            if (code[found + 0x178] != 0xE8) continue;
            results.Add((checked(text.Rva + (uint)found), checked(text.Rva + (uint)(found + 0x178))));
        }
        return results;
    }

    private static ProbeBreakpoint Breakpoint(byte[] file, IReadOnlyList<Section> sections,
        uint rva, ulong moduleBase)
    {
        int raw = MapRva(sections, rva)
            ?? throw new InvalidDataException($"探针 RVA 0x{rva:X} 不在 EXE 节中。");
        return new ProbeBreakpoint(rva, checked(moduleBase + rva), file[raw]);
    }

    private static int? MapRva(IReadOnlyList<Section> sections, uint rva)
    {
        foreach (var section in sections)
        {
            if (rva < section.Rva || rva >= (ulong)section.Rva + Math.Max(section.VirtualSize, (uint)section.RawSize))
                continue;
            long delta = rva - section.Rva;
            return delta < section.RawSize ? checked(section.RawOffset + (int)delta) : null;
        }
        return null;
    }
}
