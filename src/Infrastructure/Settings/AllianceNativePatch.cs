using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

namespace LiKanhaiTools;

// 十种旧布局仍按原样识别。新版程序共用后续阶段检查与同局诊断区。
// Plan 只是内存布局转换。持久化由 PatchService 对照可信备份重建全部开关。
internal static class AllianceNativePatch
{
    private const int Start = 0x21BA000, Length = 0x2000, Original = 0x25CBA0;
    private const int OptionsOffset = 0x1F80;
    private const int Shift = 0x400, RelocatedStart = Start + Shift;
    internal const int ResultsOffset = 0xE000, JournalOffset = 0x11000;
    private const int StagedLength = 0x4000, Parameters = 0x3F80, Reserved = 0x21000;
    private static readonly (int Site, int Old, int Next)[] Stages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.QueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.PostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.PostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.BusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.LoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.LoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.NewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.NewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] HomeStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.HomeQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.HomePostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.HomePostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.HomeBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.HomeLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.HomeLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.HomeNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.HomeNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] RelocatedStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.RelocatedQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.RelocatedPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.RelocatedPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.RelocatedBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.RelocatedLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.RelocatedLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.RelocatedNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.RelocatedNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] RecognizedStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.RecognizedQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.RecognizedPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.RecognizedPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.RecognizedBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.RecognizedLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.RecognizedLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.RecognizedNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.RecognizedNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] CompanionsStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.CompanionsQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.CompanionsPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.CompanionsPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.CompanionsBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.CompanionsLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.CompanionsLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.CompanionsNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.CompanionsNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] AwardNewsStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.AwardNewsQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.AwardNewsPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.AwardNewsPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.AwardNewsBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.AwardNewsLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.AwardNewsLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.AwardNewsNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.AwardNewsNewWorld)
    ];
    private static readonly (int Site, int Old, int Next)[] StoryStages =
    [
        (0x3FB90C,0x2EADC0,AllianceNativeCode.StoryQueueEnd),
        (0x3F8D11,0x2CACE0,AllianceNativeCode.StoryPostOrders),
        (0x3F8D18,0x265A70,AllianceNativeCode.StoryPostUnits),
        (0x3DBB74,0x2C6200,AllianceNativeCode.StoryBusyEnd),
        (0x2F6F99,0x2E7360,AllianceNativeCode.StoryLoadWorld),
        (0x2F7600,0x2E7360,AllianceNativeCode.StoryLoadWorld),
        (0x2F6A67,0x2EADF0,AllianceNativeCode.StoryNewWorld),
        (0x2E1F86,0x2EADF0,AllianceNativeCode.StoryNewWorld)
    ];
    private enum Edition { Legacy, Settlement, Homecoming, Relocated, Recognized, Companions, AwardNews, Story }
    private static (int Site, int Old, int Next)[] Calls(Edition edition) => edition switch
    {
        Edition.Story => StoryStages,
        Edition.AwardNews => AwardNewsStages,
        Edition.Companions => CompanionsStages,
        Edition.Recognized => RecognizedStages,
        Edition.Relocated => RelocatedStages,
        Edition.Homecoming => HomeStages,
        _ => Stages
    };
    private static readonly int[] Sites = [0x271C49, 0x3FB8DC];
    private static readonly (int Rva, int Length, string Hash)[] Routines =
    [
        (Original, 0x32BA, "2E599A601381A1754328B9375AC88A1FEE5A2DFAB6568963C5913D45C4C4AC3E"),
        (0x24A300, 0x92E, "CB3A7639F48206A1422544FF3D35C2BA3A51C08F17B05005BAF2B31FE84EB61D"),
        (0x377560, 0x72, "AD6499CD7DC577E6D83163793CAEA8D23C368C0A0DD3568C595D231597714550"),
        (0x266E40, 0x1312, "5D06301A56A03D3D9F629E4E5A83B96481E03346C7C9CADA74B19C8E51BB128A")
    ];

    internal static bool Trusted(byte[] original, bool v28) =>
        Inspect(original) == false && Convert.ToHexString(SHA256.HashData(original)) == (v28
            ? "93BF5FC686B96577157249F310BEB0224058042CCDDFF2C94B1FA6AAB6A36AC9"
            : "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B");

    private static Span<byte> At(byte[] image, int rva, int size) =>
        image.AsSpan(PatchService.Offset(image, rva, size), size);

    private static int Call(byte[] image, int site)
    {
        var code = At(image, site, 5);
        return code[0] == (site == 0x3FB90C ? 0xE9 : 0xE8) ? site + 5 + BinaryPrimitives.ReadInt32LittleEndian(code[1..]) : -1;
    }

    internal static bool HasTraces(byte[] image)
    {
        try
        {
            return StoryStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Story.AsSpan(0,16)) ||
                AwardNewsStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.AwardNews.AsSpan(0,16)) ||
                CompanionsStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Companions.AsSpan(0,16)) ||
                RecognizedStages.Any(s => Call(image,s.Site)==s.Next) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Recognized.AsSpan(0,16)) ||
                RelocatedStages.Any(s => Call(image, s.Site) == s.Next) ||
                Sites.Any(s => Call(image, s) == RelocatedStart) ||
                At(image, RelocatedStart, 16).SequenceEqual(AllianceNativeCode.Relocated.AsSpan(0, 16)) ||
                HomeStages.Any(s => Call(image, s.Site) == s.Next) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Homecoming.AsSpan(0, 16)) ||
                Sites.Any(s => Call(image, s) == Start) || Stages.Any(s => Call(image, s.Site) == s.Next) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Settlement.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Payload.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Advanced.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Chronicle.AsSpan(0, 16)) ||
                At(image, Start, 16).SequenceEqual(AllianceNativeCode.Breakout.AsSpan(0, 16));
        }
        catch (Exception error) when (Malformed(error)) { return false; }
    }

    private static bool Malformed(Exception error) => error is InvalidDataException or IOException
        or BadImageFormatException or ArgumentException or OverflowException;

    // 运行时原入口附近可能是成长临时数据。只接受整段代码完全匹配的版本。
    internal static int? RuntimeStart(Func<int, int, byte[]?> read)
    {
        bool Matches(int start, byte[] code) => read(start, code.Length) is { } bytes && bytes.AsSpan().SequenceEqual(code);
        if (Matches(RelocatedStart, AllianceNativeCode.Story) || Matches(RelocatedStart, AllianceNativeCode.AwardNews) || Matches(RelocatedStart, AllianceNativeCode.Companions) || Matches(RelocatedStart, AllianceNativeCode.Recognized) || Matches(RelocatedStart, AllianceNativeCode.Relocated)) return RelocatedStart;
        return Matches(Start, AllianceNativeCode.Homecoming) ? Start : null;
    }

    internal const int NewsRva = RelocatedStart + ResultsOffset + 11296;
    internal static bool IsStory(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Story);

    internal static bool IsAwardNews(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.AwardNews);

    internal static bool IsCompanions(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Companions);

    internal static bool IsRecognized(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Recognized);

    internal static bool IsRelocated(byte[] image) => Inspect(image) == true &&
        At(image, RelocatedStart, StagedLength).StartsWith(AllianceNativeCode.Relocated);

    internal static bool IsHomecoming(byte[] image) => Inspect(image) == true &&
        At(image, Start, StagedLength).StartsWith(AllianceNativeCode.Homecoming);

    internal static bool IsSettlement(byte[] image) => Inspect(image) == true &&
        At(image, Start, StagedLength).StartsWith(AllianceNativeCode.Settlement);

    internal static bool? Inspect(byte[] image) => Inspect(image, out _);

    internal static AllianceOptions ReadOptions(byte[] image) =>
        Inspect(image, out var options).HasValue ? options :
            throw new InvalidDataException("败军归途设置无法核实，已保留原文件。");

    private static bool? Inspect(byte[] image, out AllianceOptions options)
    {
        options = new();
        try
        {
            using var reader = new PEReader(new MemoryStream(image, false));
            var headers = reader.PEHeaders;
            const SectionCharacteristics access = SectionCharacteristics.MemRead | SectionCharacteristics.MemWrite |
                SectionCharacteristics.MemExecute;
            if (headers.CoffHeader is not { Machine: Machine.Amd64, TimeDateStamp: 0x607CDA13 } ||
                headers.PEHeader is not { Magic: PEMagic.PE32Plus, ImageBase: 0x140000000,
                    AddressOfEntryPoint: 0xEF9E38, SectionAlignment: 0x1000, FileAlignment: 0x200, SizeOfHeaders: 0x400 or 0x600 } ||
                !headers.SectionHeaders.Any(s => s is { Name: ".pacth", VirtualAddress: 0x21B7000,
                    SizeOfRawData: 0x28000, PointerToRawData: 0x1B21E00, VirtualSize: >= 0x28000 } &&
                    s.SectionCharacteristics.HasFlag(access))) return null;
            bool v28 = PatchService.CustomTraitsState(image).HasValue;
            if (!At(image, 0x21B9890, 16).SequenceEqual(Convert.FromHexString(v28 ?
                    "BD3C010000E9B8120DFE4881EC180200" : "BD3C010000E9B8120DFE000000000000")) ||
                !At(image, 0x20B900, 8).SequenceEqual(Convert.FromHexString("4883EC38488D4424")) ||
                BinaryPrimitives.ReadInt64LittleEndian(At(image, 0x129FDD8, 8)) != 0x14020B900) return null;
            foreach (var (rva, size, digest) in Routines)
                if (Convert.ToHexString(SHA256.HashData(At(image, rva, size))) != digest) return null;
            // 磁盘须同时核对两代布局的并集，拒绝混合入口、非零尾部和迁移后遗留的旧代码。
            var storage = At(image, Start, Reserved + Shift);
            var edition = storage[Shift..].StartsWith(AllianceNativeCode.Story) ? Edition.Story :
                storage[Shift..].StartsWith(AllianceNativeCode.AwardNews) ? Edition.AwardNews :
                storage[Shift..].StartsWith(AllianceNativeCode.Companions) ? Edition.Companions :
                storage[Shift..].StartsWith(AllianceNativeCode.Recognized) ? Edition.Recognized :
                storage[Shift..].StartsWith(AllianceNativeCode.Relocated) ? Edition.Relocated : Edition.Homecoming;
            bool moved = edition >= Edition.Relocated;
            if (moved)
            {
                if (storage[..Shift].IndexOfAnyExcept((byte)0) >= 0) return null;
                storage = storage[Shift..];
            }
            if (storage[StagedLength..].IndexOfAnyExcept((byte)0) >= 0) return null;
            if (moved || storage.StartsWith(AllianceNativeCode.Homecoming))
            {
                int origin = moved ? RelocatedStart : Start;
                if (!Sites.All(s => Call(image,s)==origin) ||
                    !Calls(edition).All(s => Call(image,s.Site)==s.Next)) return null;
                var data = new int[5];
                for (int i=0;i<data.Length;i++)
                    data[i]=BinaryPrimitives.ReadInt32LittleEndian(storage[(Parameters+i*4)..]);
                var settings = AllianceOptions.Homecoming(data);
                if (!storage[..StagedLength].SequenceEqual(EncodeStaged(settings, edition)) ||
                    !ValidLogRoutines(image) || !ValidBreakoutRoutines(image)) return null;
                options = settings;
                return true;
            }
            if (storage.StartsWith(AllianceNativeCode.Settlement))
            {
                if (!Sites.All(s => Call(image,s)==Start) || !Stages.All(s => Call(image,s.Site)==s.Next)) return null;
                var data = new int[12];
                for (int i=0;i<data.Length;i++)
                    data[i]=BinaryPrimitives.ReadInt32LittleEndian(storage[(Parameters+i*4)..]);
                var settings = AllianceOptions.FromValues(data.AsSpan(0,9)) with
                    { Chronicle = data[9]==1, Enhanced = data[10]==1, Breakout = data[11]==1 };
                if (!storage[..StagedLength].SequenceEqual(EncodeStaged(settings)) ||
                    settings.Chronicle && !ValidLogRoutines(image) ||
                    !ValidBreakoutRoutines(image)) return null;
                options = settings;
                return true;
            }
            if (!Stages.All(s => Call(image,s.Site)==s.Old) ||
                storage[Length..StagedLength].IndexOfAnyExcept((byte)0)>=0) return null;
            var payload = AllianceNativeCode.Payload;
            var region = At(image, Start, Length);
            if (Sites.All(s => Call(image, s) == Original) && region.IndexOfAnyExcept((byte)0) < 0) return false;
            if (!Sites.All(s => Call(image, s) == Start)) return null;
            if (region.StartsWith(payload) && region[payload.Length..].IndexOfAnyExcept((byte)0) < 0)
            {
                options = AllianceOptions.Legacy;
                return true;
            }
            bool breakout = region.StartsWith(AllianceNativeCode.Breakout);
            bool extended = breakout || region.StartsWith(AllianceNativeCode.Chronicle);
            if (!extended && !region.StartsWith(AllianceNativeCode.Advanced)) return null;
            Span<int> values = stackalloc int[9];
            for (int i = 0; i < values.Length; i++)
                values[i] = BinaryPrimitives.ReadInt32LittleEndian(region[(OptionsOffset + i * 4)..]);
            var candidate = AllianceOptions.FromValues(values);
            if (extended)
            {
                int flags = OptionsOffset + values.Length * sizeof(int);
                int chronicle = BinaryPrimitives.ReadInt32LittleEndian(region[flags..]);
                int enhanced = BinaryPrimitives.ReadInt32LittleEndian(region[(flags + 4)..]);
                if (chronicle is < 0 or > 1 || enhanced is < 0 or > 1) return null;
                if (chronicle == 1 && !ValidLogRoutines(image)) return null;
                if (breakout && (BinaryPrimitives.ReadInt32LittleEndian(region[(flags + 8)..]) != 1 ||
                    !ValidBreakoutRoutines(image))) return null;
                candidate = candidate with { Chronicle = chronicle == 1, Enhanced = enhanced == 1, Breakout = breakout };
            }
            // 逐字节核对代码、参数、校验摘要及所有留白。三项都关闭时只认可原有模板。
            if (!region.SequenceEqual(Encode(candidate))) return null;
            options = candidate;
            return true;
        }
        catch (Exception error) when (Malformed(error)) { return null; }
    }

    private static bool ValidBreakoutRoutines(byte[] image) =>
        Convert.ToHexString(SHA256.HashData(At(image, 0x208A30, 0xE3))) ==
            "F3A6CC732FEF0191CE035E58FE2A70BC45DE33BF5C628C4FFC546C05755BD1F8" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x2EFDC0, 0xCD))) ==
            "174F12DBE3E8A6035CA1E08EAFC8DFE88AA654A7617329DDB66486934E4AD7F7";

    private static bool ValidLogRoutines(byte[] image) =>
        Convert.ToHexString(SHA256.HashData(At(image, 0x160BF0, 0x70))) ==
            "DDD9AB1DD006F9F99B6273CB65D22C3B1109E97C0FDA07E4B6B485F67C5A6EBB" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x835140, 0x527))) ==
            "4B3F1E47F06E8411F5E460B2F22B444929034732BD9170F63F0BAA1B001C61E9" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x3E7480, 0x1D))) ==
            "F40AA35C7B0DA9B098163F433ED13F41FE881031B5784AE3186E9B0082B737D4" &&
        Convert.ToHexString(SHA256.HashData(At(image, 0x5D3FA0, 0x11C))) ==
            "08EA6D28063F8FDD298A567787404BEF979644B34F80A6DBB162056A67FCBB5B";

    private static byte[] Encode(AllianceOptions options)
    {
        options.Validate();
        var area = new byte[Length];
        if (options == AllianceOptions.Legacy)
        {
            AllianceNativeCode.Payload.CopyTo(area, 0);
            return area;
        }
        bool extended = options.Chronicle || options.Enhanced;
        byte[] code = options.Breakout ? AllianceNativeCode.Breakout :
            extended ? AllianceNativeCode.Chronicle : AllianceNativeCode.Advanced;
        code.CopyTo(area, 0);
        int cursor = OptionsOffset;
        int[] values = options.Values();
        if (extended || options.Breakout)
            values = [.. values, options.Chronicle ? 1 : 0, options.Enhanced ? 1 : 0];
        if (options.Breakout) values = [.. values, 1];
        foreach (int value in values)
        {
            BinaryPrimitives.WriteInt32LittleEndian(area.AsSpan(cursor), value);
            cursor += sizeof(int);
        }
        SHA256.HashData(area.AsSpan(0, cursor)).CopyTo(area, cursor);
        return area;
    }

    private static byte[] EncodeStaged(AllianceOptions options, Edition edition = Edition.Settlement)
    {
        bool home = edition >= Edition.Homecoming;
        if (!home) options.Validate();
        byte[] result = new byte[StagedLength];
        var code = edition switch
        {
            Edition.Story => AllianceNativeCode.Story,
            Edition.AwardNews => AllianceNativeCode.AwardNews,
            Edition.Companions => AllianceNativeCode.Companions,
            Edition.Recognized => AllianceNativeCode.Recognized,
            Edition.Relocated => AllianceNativeCode.Relocated,
            Edition.Homecoming => AllianceNativeCode.Homecoming,
            Edition.Settlement => AllianceNativeCode.Settlement,
            _ => throw new InvalidDataException("无法核实归途版本。")
        };
        code.CopyTo(result,0);
        int[] data = home ? options.HomeValues() : [.. options.Values(), options.Chronicle?1:0, options.Enhanced?1:0, options.Breakout?1:0];
        int position=Parameters;
        foreach (int value in data)
        {
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(position),value);
            position+=4;
        }
        SHA256.HashData(result.AsSpan(0,position)).CopyTo(result,position);
        return result;
    }

    internal static byte[] PlanLegacy(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Legacy);

    internal static byte[] PlanSettlement(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Settlement);

    internal static byte[] PlanHomecoming(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Homecoming);

    internal static byte[] PlanRelocated(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Relocated);

    internal static byte[] PlanRecognized(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Recognized);

    internal static byte[] Plan(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Story);

    internal static byte[] PlanAwardNews(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.AwardNews);

    internal static byte[] PlanCompanions(byte[] current, bool enabled, AllianceOptions? allianceOptions = null) =>
        Layout(current, enabled, allianceOptions, Edition.Companions);

    private static byte[] Layout(byte[] current, bool enabled, AllianceOptions? allianceOptions, Edition edition)
    {
        if (!Inspect(current, out var before).HasValue)
            throw new InvalidDataException("败军归途仅支持已核对的曲海 2.7 和 2.8 简中主程序，入口或预留区不匹配。");
        var target = current.ToArray();
        bool staged = edition >= Edition.Settlement, home = edition >= Edition.Homecoming;
        int origin = edition >= Edition.Relocated ? RelocatedStart : Start;
        foreach (int site in Sites)
            BinaryPrimitives.WriteInt32LittleEndian(At(target, site, 5)[1..], (enabled ? origin : Original) - site - 5);
        foreach (var (site,old,next) in Calls(edition))
            BinaryPrimitives.WriteInt32LittleEndian(At(target,site,5)[1..], (enabled && staged ? next : old) - site - 5);
        At(target, Start, StagedLength + Shift).Clear();
        var area = At(target, origin, StagedLength);
        var expected = enabled ? allianceOptions ?? before : new AllianceOptions();
        if (home) expected = expected.AsHomecoming();
        if (enabled) (staged ? EncodeStaged(expected, edition) : Encode(expected)).CopyTo(area);
        if (Inspect(target, out var read) != enabled || read != expected) throw new InvalidDataException("败军归途开关组合回读不匹配。");
        return target;
    }
}
