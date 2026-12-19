using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>PE 节表项（与旧版 binary_probe.py 的字段顺序一致）。</summary>
internal sealed record PeSection(string Name, uint VirtualSize, uint VirtualAddress, uint RawSize, uint RawPointer);

/// <summary>最小只读 PE 解析：为布局探测、RTTI 特征与 .data 根扫描提供 RVA/文件偏移映射。</summary>
internal sealed class PeImage
{
    private PeImage(IReadOnlyList<PeSection> sections, ulong imageBase)
    {
        Sections = sections;
        ImageBase = imageBase;
    }

    public IReadOnlyList<PeSection> Sections { get; }
    public ulong ImageBase { get; }

    public static PeImage Parse(byte[] data)
    {
        if (data.Length < 0x40 || data[0] != (byte)'M' || data[1] != (byte)'Z')
            throw new UnsupportedGameVersionException("目标文件不是有效的 Windows PE 可执行文件（缺少 MZ 头）。");
        int peOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C, 4));
        if (peOffset < 0x40 || peOffset + 0x18 > data.Length ||
            data[peOffset] != (byte)'P' || data[peOffset + 1] != (byte)'E' ||
            data[peOffset + 2] != 0 || data[peOffset + 3] != 0)
            throw new UnsupportedGameVersionException("目标文件不是有效的 Windows PE 可执行文件（PE 头无效）。");
        int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(peOffset + 6, 2));
        int optionalSize = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(peOffset + 20, 2));
        if (sectionCount is <= 0 or > 96)
            throw new UnsupportedGameVersionException($"PE 节数量异常（{sectionCount}），拒绝继续。");
        int sectionStart = peOffset + 24 + optionalSize;
        if (sectionStart + sectionCount * 40 > data.Length)
            throw new UnsupportedGameVersionException("PE 节表超出文件大小，拒绝继续。");

        ulong imageBase = ReadImageBase(data, peOffset);

        var sections = new List<PeSection>(sectionCount);
        for (int slot = 0; slot < sectionCount; slot++)
        {
            int pos = sectionStart + slot * 40;
            string name = Encoding.ASCII.GetString(data, pos, 8).TrimEnd('\0');
            uint virtualSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 8, 4));
            uint rva = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 12, 4));
            uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 16, 4));
            uint raw = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos + 20, 4));
            sections.Add(new PeSection(name, virtualSize, rva, rawSize, raw));
        }
        return new PeImage(sections, imageBase);
    }

    private static ulong ReadImageBase(byte[] data, int peOffset)
    {
        ulong imageBase = 0;
        int optional = peOffset + 24;
        if (optional + 32 <= data.Length)
        {
            ushort magic = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(optional, 2));
            if (magic == 0x20B && optional + 32 <= data.Length)
                imageBase = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(optional + 24, 8));
            else if (magic == 0x10B)
                imageBase = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(optional + 28, 4));
        }
        return imageBase;
    }

    public PeSection? FindSection(string name) =>
        Sections.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.Ordinal));

    public int? RvaToOffset(uint rva)
    {
        foreach (var section in Sections)
            if (rva >= section.VirtualAddress && rva < section.VirtualAddress + section.RawSize)
                return checked((int)(section.RawPointer + rva - section.VirtualAddress));
        return null;
    }

    public int? OffsetToRva(int offset)
    {
        foreach (var section in Sections)
            if ((uint)offset >= section.RawPointer && (uint)offset < section.RawPointer + section.RawSize)
                return checked((int)(section.VirtualAddress + offset - section.RawPointer));
        return null;
    }
}

/// <summary>已确认的布局 profile。哈希为空表示仓库内没有可公开校验的 EXE 哈希，需运行时由特征探测选择。</summary>
internal sealed record GameVersionProfile(
    string Name,
    int PersonStatusOffset,
    int PersonStride,
    RecorderMemoryLayout Layout,
    IReadOnlyList<ulong> RootPointerRvas,
    bool RuntimeVerified,
    string? Sha256 = null);

internal sealed record GameBinaryProbeResult(
    string ExePath,
    string Sha256,
    GameVersionProfile Profile,
    PeSection? DataSection,
    ulong? LogVtableRva,
    ulong? UnitVtableRva,
    IReadOnlyList<int> StatusOffsets);

/// <summary>
/// 只读版本/布局探测（移植 capture_probe.py + binary_probe.py 的简化版）：
/// 1) 计算 EXE SHA-256；2) 在 .text 中查找“mov edx,6 / mov rcx,rbp / call 状态设置器”特征，
/// 由设置器机器码反推武将状态偏移（简中 0x11E / 繁中 0xE6）；3) 可选探测 CLogData/CArmyUnitData 虚表。
/// 无法唯一确定布局时抛 UnsupportedGameVersionException，绝不猜测。
/// </summary>
internal static class GameVersionProbe
{
    private static readonly byte[] StatusSetterPrefix = [0xBA, 0x06, 0x00, 0x00, 0x00, 0x48, 0x8B, 0xCD];
    private static readonly byte[] SetterHead = [0x85, 0xD2, 0x79, 0x08, 0xC6, 0x81];

    public static GameVersionProfile SimpleChineseProfile { get; } = new(
        "简中曲海（SAN14PK_SC，状态 0x11E / 步长 0x200，已实机验证）",
        0x11E, 0x200, new RecorderMemoryLayout(),
        [0x1FC91C0UL, 0x1FC91D0UL], RuntimeVerified: true);

    public static GameVersionProfile TraditionalChineseProfile { get; } = new(
        "繁中曲海（SAN14PK_SC，状态 0xE6 / 推算步长 0x1C8，仅静态匹配、未实机验证）",
        0xE6, 0xE6 + 0xE2,
        new RecorderMemoryLayout(PersonStride: 0xE6 + 0xE2, PersonStatusOffset: 0xE6),
        [0x1FC91C0UL, 0x1FC91D0UL], RuntimeVerified: false);

    public static GameBinaryProbeResult InspectFile(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            throw new UnsupportedGameVersionException("游戏主程序路径为空，无法确认版本。");
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"游戏主程序不存在：{exePath}", exePath);
        byte[] data;
        try { data = File.ReadAllBytes(exePath); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new UnsupportedGameVersionException(
                $"无法读取游戏主程序以确认版本：{exePath}（{error.Message}）。", error);
        }
        return Inspect(data, exePath);
    }

    internal static GameBinaryProbeResult Inspect(byte[] data, string exePath)
    {
        string sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        PeImage pe = PeImage.Parse(data);
        var offsets = FindStatusOffsets(data, pe);
        if (offsets.Count == 0)
            throw new UnsupportedGameVersionException(
                $"无法在 {Path.GetFileName(exePath)} 中识别武将状态设置器特征，当前版本不受支持。" +
                "需要能唯一识别状态设置器，才能安全读取武将布局。");
        var distinct = offsets.Distinct().OrderBy(x => x).ToList();
        if (distinct.Count > 1)
            throw new UnsupportedGameVersionException(
                $"在 {Path.GetFileName(exePath)} 中发现多个候选武将状态偏移（" +
                string.Join("、", distinct.Select(o => $"0x{o:X}")) +
                "），无法唯一确定布局，已明确拒绝连接。");

        int statusOffset = distinct[0];
        GameVersionProfile profile = statusOffset switch
        {
            0x11E => SimpleChineseProfile,
            0xE6 => TraditionalChineseProfile,
            _ => throw new UnsupportedGameVersionException(
                $"识别到新的武将状态偏移 0x{statusOffset:X}；当前布局解码支持 0x11E（简中）/0xE6（繁中）。" +
                "需要适配此布局后才能安全采集。"),
        };
        if (profile.PersonStride < 0x140 || profile.PersonStride > 0x280 || profile.PersonStride % 8 != 0)
            throw new UnsupportedGameVersionException(
                $"由状态偏移推导的武将步长非法：0x{profile.PersonStride:X}。");

        var (logVtable, unitVtable) = ProbeVirtualTables(data, pe);
        return new GameBinaryProbeResult(exePath, sha256, profile, pe.FindSection(".data"),
            logVtable, unitVtable, distinct);
    }

    private static List<int> FindStatusOffsets(byte[] data, PeImage pe)
    {
        var result = new List<int>();
        var text = pe.FindSection(".text");
        if (text is null || text.RawSize == 0) return result;
        int rawStart = checked((int)text.RawPointer);
        int rawLength = checked((int)Math.Min(text.RawSize, (uint)(data.Length - rawStart)));
        if (rawLength <= StatusSetterPrefix.Length) return result;
        var blob = data.AsSpan(rawStart, rawLength);
        int cursor = 0;
        while (true)
        {
            int found = blob[cursor..].IndexOf(StatusSetterPrefix);
            if (found < 0) break;
            found += cursor;
            cursor = found + 1;
            int callDelta = -1;
            for (int delta = 8; delta < 18; delta++)
            {
                if (found + delta >= blob.Length) break;
                if (blob[found + delta] == 0xE8) { callDelta = delta; break; }
            }
            if (callDelta < 0) continue;
            int callRva = checked((int)text.VirtualAddress + found + callDelta);
            int displacement = BinaryPrimitives.ReadInt32LittleEndian(blob.Slice(found + callDelta + 1, 4));
            int calleeRva = unchecked(callRva + 5 + displacement);
            int? calleeOffset = pe.RvaToOffset(unchecked((uint)calleeRva));
            if (calleeOffset is null || calleeOffset + 12 > data.Length) continue;
            var setter = data.AsSpan(calleeOffset.Value, 12);
            if (!MatchesSetter(setter)) continue;
            uint statusOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(calleeOffset.Value + 6, 4));
            if (statusOffset is 0 or >= 0x200) continue;
            result.Add((int)statusOffset);
        }
        return result;
    }

    private static bool MatchesSetter(ReadOnlySpan<byte> setter) =>
        setter[..6].SequenceEqual(SetterHead) && setter[10] == 0x00 && setter[11] == 0xC3;

    private static (ulong? log, ulong? unit) ProbeVirtualTables(byte[] data, PeImage pe)
    {
        try
        {
            return (ProbeVirtualTable(data, pe, "CLogData"), ProbeVirtualTable(data, pe, "CArmyUnitData"));
        }
        catch (Exception)
        {
            return (null, null);
        }
    }

    /// <summary>binary_probe.py 的 C# 简化等价：类名字符串 → TypeDescriptor → COL → 虚表 RVA。</summary>
    private static ulong? ProbeVirtualTable(byte[] data, PeImage pe, string className)
    {
        byte[] needleString = Encoding.ASCII.GetBytes(".?AV" + className + "@@\0");
        int stringOffset = data.AsSpan().IndexOf(needleString);
        if (stringOffset < 16) return null;
        int? typeRva = pe.OffsetToRva(stringOffset - 16);
        if (typeRva is null) return null;
        byte[] needle = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(needle, checked((uint)typeRva.Value));
        int cursor = 0;
        while (true)
        {
            int hit = data.AsSpan(cursor).IndexOf(needle);
            if (hit < 0) return null;
            hit += cursor;
            cursor = hit + 1;
            int colOffset = hit - 12;
            if (colOffset < 0) continue;
            uint colFlags = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(colOffset, 4));
            if (colFlags is not (0 or 1)) continue;
            int? colRva = pe.OffsetToRva(colOffset);
            if (colRva is null || pe.ImageBase == 0 || pe.ImageBase > ulong.MaxValue - (ulong)colRva.Value)
                continue;
            ulong colVa = pe.ImageBase + (ulong)colRva.Value;
            var needleVa = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(needleVa, colVa);
            int vtableRef = data.AsSpan().IndexOf(needleVa);
            if (vtableRef < 0) continue;
            int? vtableRva = pe.OffsetToRva(vtableRef + 8);
            if (vtableRva is null) continue;
            return (ulong)vtableRva.Value;
        }
    }
}

internal sealed record GameSessionLocation(
    ulong RootAddress, ulong RootRva, RecorderMemoryLayout Layout, string Evidence);

/// <summary>
/// 根指针定位与校验：先试旧版已知 RVA（0x1FC91C0/0x1FC91D0），失败后扫描映射的 .data，
/// 逐个校验 persons/cities/corps 指针、1 号武将 ID 与数组合理性。校验全部失败时抛可重试错误
/// （游戏可能尚未进入剧本），而不是带着可疑指针开始记录。
/// </summary>
internal static class GameSessionLocator
{
    private const int MaxScannedCandidates = 256;

    public static GameSessionLocation Locate(IGameMemorySource memory, ulong moduleBase,
        GameBinaryProbeResult probe)
    {
        var profile = probe.Profile;
        var location = Locate(memory, moduleBase, profile, probe.DataSection);
        return location with { Layout = profile.Layout };
    }

    private static GameSessionLocation Locate(IGameMemorySource memory, ulong moduleBase,
        GameVersionProfile profile, PeSection? dataSection)
    {
        var knownRvas = new HashSet<ulong>(profile.RootPointerRvas);
        foreach (ulong rva in profile.RootPointerRvas)
        {
            if (!TryReadU64(memory, moduleBase + rva, out ulong root) || root < 0x10000) continue;
            if (!Validate(memory, root, profile.Layout)) continue;
            return new GameSessionLocation(root, rva, profile.Layout,
                $"已知根指针 RVA 0x{rva:X}");
        }

        if (dataSection is null)
            throw new GameNotReadyException(
                "游戏尚未进入可读取的剧本（已知根指针校验失败，且未找到 .data 节用于扫描）。");

        int scanned = 0;
        const ulong chunkSize = 0x10000;
        ulong end = (ulong)dataSection.VirtualAddress + dataSection.VirtualSize;
        for (ulong chunkRva = dataSection.VirtualAddress; chunkRva < end; chunkRva += chunkSize)
        {
            int length = (int)Math.Min(chunkSize, end - chunkRva);
            byte[]? chunk = TryRead(memory, moduleBase + chunkRva, length);
            if (chunk is null) continue;
            for (int index = 0; index + 8 <= chunk.Length; index += 8)
            {
                ulong pointerRva = chunkRva + (ulong)index;
                if (knownRvas.Contains(pointerRva)) continue;
                ulong root = BinaryPrimitives.ReadUInt64LittleEndian(chunk.AsSpan(index, 8));
                if (!IsCandidate(root)) continue;
                if (++scanned > MaxScannedCandidates) break;
                if (!Validate(memory, root, profile.Layout)) continue;
                return new GameSessionLocation(root, pointerRva, profile.Layout,
                    $"扫描 .data 得到根指针 RVA 0x{pointerRva:X}（候选 {scanned}）");
            }
            if (scanned > MaxScannedCandidates) break;
        }

        throw new GameNotReadyException(
            "游戏尚未进入可读取的剧本，或当前版本的数据布局不受支持（根指针扫描与校验均失败）。" +
            "请进入剧本后再开始记录。");
    }

    private static bool IsCandidate(ulong root) =>
        root >= 0x1000000 && root < 0x800000000000 && root % 8 == 0;

    private static bool Validate(IGameMemorySource memory, ulong root, RecorderMemoryLayout layout)
    {
        try
        {
            var pointers = MemorySnapshotDecoder.ReadPointers(memory, root);
            byte[] id = memory.Read(pointerPersons(pointers, layout), 2);
            if (id.Length != 2 || id[0] != 1 || id[1] != 0) return false;
            var snapshot = MemorySnapshotDecoder.ReadSnapshot(memory, root, layout);
            return snapshot.Snapshot.Cities.Count >= layout.MinimumPlausibleCities &&
                   snapshot.Snapshot.People.Count >= layout.MinimumPlausiblePeople;
        }
        catch (Exception error) when (error is IOException or InvalidDataException
            or ArgumentOutOfRangeException or OverflowException)
        {
            return false;
        }

        static ulong pointerPersons(RecorderRootPointers pointers, RecorderMemoryLayout layout) =>
            pointers.Persons + (ulong)layout.PersonStride + 0x10;
    }

    private static bool TryReadU64(IGameMemorySource memory, ulong address, out ulong value)
    {
        value = 0;
        byte[]? data = TryRead(memory, address, 8);
        if (data is null) return false;
        value = BinaryPrimitives.ReadUInt64LittleEndian(data);
        return true;
    }

    private static byte[]? TryRead(IGameMemorySource memory, ulong address, int length)
    {
        try { return memory.Read(address, length); }
        catch (Exception error) when (error is IOException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
