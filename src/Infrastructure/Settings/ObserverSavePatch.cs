using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace LiKanhaiTools;

// 限已核对的 2.7、2.8 简中保存调用链。只接受全原样或完整的本版布局。
internal static class ObserverSavePatch
{
    private const int Code = 0x21DBC00;
    private sealed record Site(int Rva, byte[] Off, byte[] On);
    private static Site Branch(int rva, string hex, int entry)
    {
        byte[] off = Convert.FromHexString(hex);
        var on = new byte[off.Length];
        on.AsSpan().Fill(0x90);
        on[0] = 0xE9;
        BinaryPrimitives.WriteInt32LittleEndian(on.AsSpan(1), Code + entry - rva - 5);
        return new(rva, off, on);
    }

    private static readonly Site[] Sites =
    [
        Branch(0x7A9B2F, "E8EC7CC4FF85C0744F", 0x100),
        Branch(0x2F71D6, "8B8788000000", 0x180),
        Branch(0x2E23B2, "410FB6453A", 0x240),
        Branch(0x2F7237, "90488B5310", 0x280),
        Branch(0x2E7985, "488B01488BD3FF5028", 0x2C0),
        new(Code, new byte[ObserverSaveCode.Payload.Length], ObserverSaveCode.Payload)
    ];

    private static readonly (int Rva, string Hex)[] Version27 =
    [
        (0x21B9890, "BD3C010000E9B8120DFE000000000000"),
        (0x21B9E80, "00000000000000000000000000000000"),
    ];

    // 2.8 的提示分派与 2.7 不同。另核对存档栈返回点、城市与势力的虚表及有效性。
    private static readonly (int Rva, string Hex)[] Version28 =
    [
        (0x21B9890, "BD3C010000E9B8120DFE4881EC180200"),
        (0x21B9E80, "4183F801722A4183F80577244489C141"),
        (0x7A9B87, "488B8B70040000BA060000004881C128"),
        (0x7A9BAF, "C128010000418D5006E8B3690800"),
        (0x5089E9, "4885C07414488B0DCB07"),
        (0x2EDEBB, "8BF8488D967051080048"),
        (0x2F717D, "8B4724488B5C2468488B"),
        (0x2F71DC, "8944242080BF8C00000000741341B8040000"),
        (0x2F723C, "488D4C2430E8CA2E0000488B4B10"),
        (0x2F726D, "488B4B10837950007414B8BD"),
        (0x2E23B7, "83F833770A488BACC1A0DC0000EB0748"),
        (0x2E798E, "C74530650000004438B38C00"),
        (0x2E2833, "E87878F2FF488BD84885C0742B488B"),
        (0x129FD28, "C00F214001000000"),
        (0x129FDC0, "A0A3204001000000"),
        (0x129FE70, "9011214001000000"),
        (0x129FEB8, "B0B0204001000000"),
        (0x20A3DC, "E93F4803D185D27418410FB6401084C0740F418078110074080FB6C04883C428"),
        (0x211190, "40534883EC20488B01488BD9FF506085C0750833")
    ];

    private static readonly (int Rva, string Hex)[] Context =
    [
        (0x7A9B38, "E863E8D5FF4885C0740AE859E8D5FF833800753B"),
        (0x7A9BBD, "488B8B70040000BA0A0000004881C128010000E88B490800"),
        (0x2F5120, "488B059940CD01488B88305108008B81A8160000C1E80883E001C3"),
        (0x20A0B0, "40534883EC20488B01488B1D00F1DB01FF90B000000083"),
        (0x2EB5C7, "BAB0200000FF5028"),
        (0x2E2340, "4055565741544155415641574883EC70"),
        (0x2E287F, "418B85A8160000898620010000"),
        (0x2E7360, "48895C242055564156488BEC4883EC20"),
        (0x2E7972, "488B054718CE01488B88305108004885C97409"),
        (0x5089A0, "40534883EC30488B0D1308AC014C8D0D2453"),
        (0x5089E4, "E8A753DEFF"),
        (0x2EDD90, "4057415641574883EC40"),
        (0x2EDEB6, "E895910000"),
        (0x2F7050, "40574883EC50"),
        (0x2F7178, "E813000000"),
        (0x2F7190, "40574881EC9001000048C7442428FEFFFFFF"),
        (0x2F7232, "E809B1FEFF"),
        (0x2F7268, "E8F300FFFF"),
        (0x2F7298, "8B4324EB038B4124"),
        (0x2F9A38, "498D553A488BCB44394320"),
        (0x2F9DF4, "498D95A816000041B804000000488BCB")
    ];

    private static Span<byte> At(byte[] image, int rva, int length) =>
        image.AsSpan(PatchService.Offset(image, rva, length), length);

    private static bool Matches(byte[] image, bool applied, bool version28 = false)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(image, false));
            if (pe.PEHeaders.CoffHeader.Machine != Machine.Amd64 ||
                !pe.PEHeaders.SectionHeaders.Any(s => s.Name == ".pacth" && s.VirtualAddress == 0x21B7000 &&
                    s.SizeOfRawData == 0x28000 && s.VirtualSize >= 0x28000 &&
                    s.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute))) return false;
            if (version28 && (!PatchService.IsCustomTraits28Image(image) ||
                At(image, Code, 0x400)[ObserverSaveCode.Payload.Length..].IndexOfAnyExcept((byte)0) >= 0)) return false;
            foreach (var (rva, hex) in Context.Concat(version28 ? Version28 : Version27))
                if (!At(image, rva, hex.Length / 2).SequenceEqual(Convert.FromHexString(hex))) return false;
            return Sites.All(s => At(image, s.Rva, s.Off.Length).SequenceEqual(applied ? s.On : s.Off));
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidDataException or IOException) { return false; }
    }

    internal static bool Supports(byte[] image) => Matches(image, false);
    internal static bool Supports28(byte[] image) => Matches(image, false, true);
    internal static bool IsApplied28(byte[] image) => Matches(image, true, true);
    internal static bool IsApplied(byte[] image) => Matches(image, true) || IsApplied28(image);

    // 仅在 2.8 专用备份重建出的副本上执行，校验和沿用 2.8 源文件策略。
    internal static void Apply28(byte[] target)
    {
        if (!Supports28(target)) throw new InvalidDataException("曲海 2.8 自动操控保存入口或预留区不匹配。");
        foreach (var site in Sites) site.On.CopyTo(At(target, site.Rva, site.On.Length));
        if (!IsApplied28(target)) throw new InvalidDataException("曲海 2.8 自动操控保存回读不匹配。");
    }

    internal static bool HasTraces(byte[] image)
    {
        try
        {
            return Sites.Any(s => At(image, s.Rva, 5).SequenceEqual(s.On.AsSpan(0, 5)));
        }
        catch (InvalidDataException) { return false; }
    }

    internal static byte[] Strip(byte[] current)
    {
        if (!HasTraces(current)) return current;
        if (!IsApplied(current))
            throw new InvalidDataException("自动操控保存的钩子或载荷发生重叠，未修改主程序。");
        var result = current.ToArray();
        foreach (var site in Sites) site.Off.CopyTo(At(result, site.Rva, site.Off.Length));
        return result;
    }

    internal static byte[] Apply(byte[] original)
    {
        if (!Supports(original)) throw new InvalidDataException("自动操控保存入口、版本或预留区不匹配，未修改程序。");
        var result = original.ToArray();
        foreach (var s in Sites) s.On.CopyTo(At(result, s.Rva, s.On.Length));
        // 保留当前主程序的 PE 校验和字段。
        return result;
    }
}
