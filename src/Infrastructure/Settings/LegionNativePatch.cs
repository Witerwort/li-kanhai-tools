using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace LiKanhaiTools;

/// <summary>Outermost image layer. Exact reconstruction protects other F01 patches and restores original call sites.</summary>
internal static class LegionNativePatch
{
    private const int FileAlignment = 0x200;
    private const int Page = 0x1000;
    private const int HeaderBytes = FileAlignment;
    private const int StatePages = 0x100000;
    private const int PreviousRevision = 1;
    private const int Revision = 2;
    private const int ExceptionDirectory = 112 + 3 * 8;
    private const int CertificateDirectory = 112 + 4 * 8;
    private const int StateLayout = 0x100000;
    private static ReadOnlySpan<byte> CodeName => ".khlx"u8;
    private static ReadOnlySpan<byte> DataName => ".khld"u8;
    private static ReadOnlySpan<byte> Magic => "KHL1"u8;

    private sealed record Signature(int Rva, byte[] Original);
    private sealed record Site(int Rva, byte[] Original, int Entry, bool Gameplay, bool Observation = false, bool Lifecycle = false);
    private sealed record NativeTemplate(bool Version28, byte[] Code, byte[] Unwind, Signature[] Required, Site[] Sites,
        int EntryBias, int InitializedStateBytes, Signature[]? ObservationRequired = null, Signature[]? GameplayRequired = null);
    private sealed record Layout(int Optional, int Table, int Count, int ImageSize, int HeaderSize);
    private sealed record Applied(LegionSettings Settings, NativeTemplate Payload, byte[] Core);
    internal sealed record Inspection(LegionSettings Settings, bool SupportsGameplay, bool SupportsHistory, string? Issue,
        bool SupportsObservation = false, bool NeedsMigration = false);

    private static readonly Lazy<NativeTemplate[]> Payloads = new(() => ReadPayloads("LiKanhaiTools.LegionNative.json"));
    private static readonly Lazy<NativeTemplate[]> LegacyPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionLegacy.json"));
    private static readonly Lazy<NativeTemplate[]> PreviousGameplayPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionPreviousGameplay.json"));
    private static readonly Lazy<NativeTemplate[]> SparsePayloads = new(() => ReadPayloads("LiKanhaiTools.LegionSparse.json"));
    private static readonly Lazy<NativeTemplate[]> FoundationPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionFoundation.json"));
    private static readonly Lazy<NativeTemplate[]> Unit73Payloads = new(() => ReadPayloads("LiKanhaiTools.LegionUnit73.json"));
    private static readonly Lazy<NativeTemplate[]> FoundingNoticePayloads = new(() => ReadPayloads("LiKanhaiTools.LegionFoundingNotice.json"));
    private static readonly Lazy<NativeTemplate[]> FoundingLogPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionFoundingLog.json"));
    private static readonly Lazy<NativeTemplate[]> LoadSyncPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionLoadSync.json"));
    private static readonly Lazy<NativeTemplate[]> RegionsPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionRegions.json"));
    private static readonly Lazy<NativeTemplate[]> OrdersPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionOrders.json"));
    private static readonly Lazy<NativeTemplate[]> TrialLivePayloads = new(() => ReadPayloads("LiKanhaiTools.LegionTrialLive.json"));
    private static readonly Lazy<NativeTemplate[]> TrialPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionTrial.json"));
    private static readonly Lazy<NativeTemplate[]> TenurePayloads = new(() => ReadPayloads("LiKanhaiTools.LegionTenure.json"));
    private static readonly Lazy<NativeTemplate[]> ReloadPayloads = new(() => ReadPayloads("LiKanhaiTools.LegionReload.json"));

    private static NativeTemplate[] ReadPayloads(string name)
    {
        using var resource = typeof(LegionNativePatch).Assembly.GetManifestResourceStream(name);
        return resource is null ? [] : JsonSerializer.Deserialize<NativeTemplate[]>(resource) ??
            throw new InvalidDataException("军团叛乱原生载荷描述为空。");
    }

    private static int Int(ReadOnlySpan<byte> value, int offset) =>
        BinaryPrimitives.ReadInt32LittleEndian(value[offset..]);

    private static void Put(Span<byte> target, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(target[offset..], value);

    private static int Align(int value, int boundary) => checked((value + boundary - 1) & -boundary);

    private static Layout ReadLayout(byte[] image)
    {
        using var pe = new PEReader(new MemoryStream(image, false));
        var headers = pe.PEHeaders;
        if (headers.CoffHeader is not { Machine: Machine.Amd64, TimeDateStamp: 0x607CDA13 } ||
            headers.PEHeader is not { Magic: PEMagic.PE32Plus, ImageBase: 0x140000000,
                AddressOfEntryPoint: 0xEF9E38, FileAlignment: FileAlignment, SectionAlignment: Page,
                SizeOfHeaders: 0x400 or 0x600 } optional ||
            headers.SectionHeaders.Length < 10 || headers.SectionHeaders[0].PointerToRawData != 0x600 ||
            image.Length % FileAlignment != 0 ||
            (optional.CertificateTableDirectory.Size != 0 &&
                optional.CertificateTableDirectory.RelativeVirtualAddress <= image.Length) ||
            headers.SectionHeaders.Any(section => section.PointerToRawData < 0 ||
                section.SizeOfRawData < 0 || section.VirtualSize < 0 ||
                (section.SizeOfRawData != 0 && (section.PointerToRawData < 0x600 ||
                    (long)section.PointerToRawData + section.SizeOfRawData > image.Length)) ||
                section.VirtualAddress < Page ||
                (long)section.VirtualAddress + Math.Max(section.SizeOfRawData, section.VirtualSize) > optional.SizeOfImage))
            throw new InvalidDataException("军团叛乱无法核对主程序 PE 布局。");
        return new(headers.PEHeaderStartOffset, headers.PEHeaderStartOffset + headers.CoffHeader.SizeOfOptionalHeader,
            headers.SectionHeaders.Length, optional.SizeOfImage, optional.SizeOfHeaders);
    }

    private static void Section(Span<byte> row, ReadOnlySpan<byte> name, int rva, int size, int raw, int length, int flags)
    {
        name.CopyTo(row);
        Put(row, 8, size);
        Put(row, 12, rva);
        Put(row, 16, length);
        Put(row, 20, raw);
        Put(row, 36, flags);
    }

    private static void SetCount(byte[] image, Layout layout, int count) =>
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(layout.Optional - 18), checked((ushort)count));

    internal static bool Detected(byte[] image) =>
        image.Length >= 0x600 && (image.AsSpan(0, 0x600).IndexOf(CodeName) >= 0 ||
            image.AsSpan(0, 0x600).IndexOf(DataName) >= 0 ||
            image.AsSpan(image.Length - HeaderBytes, 4).SequenceEqual(Magic));

    private static Site[] ActiveSites(NativeTemplate template, LegionSettings settings) =>
        template.Sites.Where(site => site.Lifecycle ? settings.Observe || settings.Enabled :
            site.Observation ? settings.Observe : site.Gameplay ? settings.Enabled : settings.KeepSaveHistory).ToArray();

    private static bool Compatible(byte[] image, NativeTemplate payload, bool version28, bool gameplay, bool observe = false, bool history = true)
    {
        if (payload.Version28 != version28 || payload.Code.Length == 0 || payload.Code.Length > StateLayout ||
            payload.EntryBias != 0 || payload.Unwind.Length == 0 || payload.Unwind.Length % 12 != 0 ||
            payload.InitializedStateBytes is < 32 or > HeaderBytes - 64 ||
            (history && payload.Sites.Count(site => !site.Gameplay && !site.Observation && !site.Lifecycle) == 0) ||
            (observe && payload.Sites.Count(site => site.Observation) == 0) ||
            (gameplay && (!history || payload.GameplayRequired is not { Length: > 0 } ||
                !payload.Sites.Any(site => site.Gameplay && !site.Observation && !site.Lifecycle) ||
                !payload.Sites.Any(site => site.Lifecycle))))
            return false;
        var layout = ReadLayout(image);
        int rows = checked(layout.Table + layout.Count * 40);
        if (rows + 80 > 0x600 || image.AsSpan(rows, 80).IndexOfAnyExcept((byte)0) >= 0)
            return false;
        foreach (var item in (history ? payload.Required : []).Concat(observe || gameplay ? payload.ObservationRequired ?? [] : [])
            .Concat(gameplay ? payload.GameplayRequired ?? [] : []))
            if (item.Original.Length == 0 ||
                !image.AsSpan(PatchService.Offset(image, item.Rva, item.Original.Length), item.Original.Length).SequenceEqual(item.Original))
                return false;
        int priorEnd = 0;
        foreach (var site in ActiveSites(payload, new(gameplay, history, Observe: observe)).OrderBy(site => site.Rva))
        {
            if (site.Original.Length < 5 || site.Entry < 0 || site.Entry >= payload.Code.Length ||
                site.Rva < priorEnd ||
                !image.AsSpan(PatchService.Offset(image, site.Rva, site.Original.Length), site.Original.Length).SequenceEqual(site.Original))
                return false;
            priorEnd = checked(site.Rva + site.Original.Length);
        }
        return true;
    }

    private static byte[] Build(byte[] core, NativeTemplate template, LegionSettings settings, bool version28,
        int revision = Revision)
    {
        settings.Validate();
        if ((!settings.KeepSaveHistory && !settings.Observe) || Detected(core) ||
            !Compatible(core, template, version28, settings.Enabled, settings.Observe, settings.KeepSaveHistory))
            throw new InvalidDataException("主程序未通过军团叛乱原生入口和存档兼容校验。");

        var layout = ReadLayout(core);
        int codeRva = layout.ImageSize;
        int codeRaw = core.Length;
        int exceptionRva = Int(core, layout.Optional + ExceptionDirectory);
        int exceptionSize = Int(core, layout.Optional + ExceptionDirectory + 4);
        if (exceptionSize <= 0 || exceptionSize % 12 != 0)
            throw new InvalidDataException("主程序缺少有效的 x64 异常表。");
        int exceptionOffset = PatchService.Offset(core, exceptionRva, exceptionSize);
        int unwindStart = Align(template.Code.Length, 4);
        int unwindTotal = checked(exceptionSize + template.Unwind.Length);
        int codeSize = Align(checked(unwindStart + unwindTotal), FileAlignment);
        if (codeSize > StateLayout)
            throw new InvalidDataException("原生载荷及异常表超出代码节容量。");
        int dataRaw = checked(codeRaw + codeSize);
        int dataRva = checked(codeRva + StateLayout);
        var image = new byte[checked(dataRaw + HeaderBytes)];
        core.CopyTo(image, 0);
        SetCount(image, layout, layout.Count + 2);
        Put(image, layout.Optional + 56, checked(dataRva + StatePages));
        Put(image, layout.Optional + 60, 0x600);
        // Both supported images may have a stale certificate pointer beyond EOF.
        // Preserve its two original fields in metadata while extending the file.
        Put(image, layout.Optional + CertificateDirectory, 0);
        Put(image, layout.Optional + CertificateDirectory + 4, 0);
        int rows = layout.Table + layout.Count * 40;
        // The payload ABI fixes the writable section one megabyte after the code.
        // SEC_IMAGE requires the virtual sections to be contiguous at this boundary.
        int codeVirtualSize = revision == PreviousRevision ? codeSize : StateLayout;
        Section(image.AsSpan(rows, 40), CodeName, codeRva, codeVirtualSize, codeRaw, codeSize, 0x60000020);
        Section(image.AsSpan(rows + 40, 40), DataName, dataRva, StatePages, dataRaw, HeaderBytes, unchecked((int)0xC0000040));
        template.Code.CopyTo(image, codeRaw);
        int unwindRaw = codeRaw + unwindStart;
        core.AsSpan(exceptionOffset, exceptionSize).CopyTo(image.AsSpan(unwindRaw, exceptionSize));
        if (Int(core, exceptionOffset + exceptionSize - 8) > codeRva)
            throw new InvalidDataException("主程序原异常表与新增的载荷地址交叠。");
        for (int i = 0; i < template.Unwind.Length; i += 4)
        {
            int value = Int(template.Unwind, i) - Page;
            if (value < 0 || value > template.Code.Length)
                throw new InvalidDataException("军团叛乱原生异常表超出载荷代码范围。");
            Put(image, unwindRaw + exceptionSize + i, codeRva + value);
        }
        Put(image, layout.Optional + ExceptionDirectory, codeRva + unwindStart);
        Put(image, layout.Optional + ExceptionDirectory + 4, unwindTotal);

        // Native state begins at data offset zero, with an immutable disk header at offset 64.
        var data = image.AsSpan(dataRaw, HeaderBytes);
        Put(data, 0, codeRva);
        Put(data, 4, version28 ? 28 : 27);
        Put(data, 8, settings.Enabled ? 1 : 0);
        var options = settings.Options;
        int[] parameters = [..options.Numbers(), options.AllowPlayer ? 1 : 0, options.Relations ? 1 : 0];
        for (int i = 0; i < parameters.Length; i++) Put(data, 12 + i * 4, parameters[i]);
        Put(data, 44, (settings.Observe ? 1 : 0) | (settings.KeepSaveHistory ? 0 : 2));
        Magic.CopyTo(data[64..]);
        Put(data, 68, revision);
        Put(data, 72, layout.HeaderSize);
        Put(data, 76, exceptionRva);
        Put(data, 80, exceptionSize);
        Put(data, 84, Int(core, layout.Optional + CertificateDirectory));
        Put(data, 88, Int(core, layout.Optional + CertificateDirectory + 4));

        foreach (var site in ActiveSites(template, settings))
        {
            int at = PatchService.Offset(image, site.Rva, site.Original.Length);
            var dest = image.AsSpan(at, site.Original.Length);
            dest.Fill(0x90);
            dest[0] = 0xE8;
            Put(dest, 1, checked(codeRva + template.EntryBias + site.Entry - site.Rva - 5));
        }
        return image;
    }

    private static Applied ReadApplied(byte[] image)
    {
        var layout = ReadLayout(image);
        if (layout.Count < 12) throw new InvalidDataException("军团叛乱的主程序节不完整。");
        int rows = layout.Table + (layout.Count - 2) * 40;
        var sections = image.AsSpan(rows, 80);
        var data = image.AsSpan(image.Length - HeaderBytes);
        int codeRaw = Int(sections, 20);
        int codeRva = Int(sections, 12);
        int version = Int(data, 4);
        int revision = Int(data, 68);
        if (!sections[..5].SequenceEqual(CodeName) || !sections.Slice(40, 5).SequenceEqual(DataName) ||
            !data.Slice(64, 4).SequenceEqual(Magic) || revision is not (PreviousRevision or Revision) ||
            Int(data, 72) is not (0x400 or 0x600) || Int(data, 0) != codeRva ||
            version is not (27 or 28) || Int(data, 8) is not (0 or 1) ||
            Int(data, 36) is not (0 or 1) || Int(data, 40) is not (0 or 1) || Int(data, 44) is < 0 or > 3 ||
            codeRaw < 0x600 || codeRaw > image.Length - HeaderBytes)
            throw new InvalidDataException("军团叛乱载荷布局已损坏或来自其他版本。");

        var options = new LegionOptions(Int(data, 12), Int(data, 16), Int(data, 20), Int(data, 24),
            Int(data, 28), Int(data, 32), Int(data, 36) == 1, Int(data, 40) == 1);
        var settings = new LegionSettings(Int(data, 8) == 1, (Int(data, 44) & 2) == 0,
            options == new LegionOptions() ? null : options, (Int(data, 44) & 1) != 0);
        settings.Validate();
        foreach (var payload in Payloads.Value.Concat(LoadSyncPayloads.Value).Concat(FoundingLogPayloads.Value).Concat(FoundingNoticePayloads.Value).Concat(Unit73Payloads.Value).Concat(FoundationPayloads.Value).Concat(RegionsPayloads.Value).Concat(OrdersPayloads.Value).Concat(TrialLivePayloads.Value).Concat(TrialPayloads.Value).Concat(TenurePayloads.Value).Concat(ReloadPayloads.Value).Concat(SparsePayloads.Value)
            .Concat(PreviousGameplayPayloads.Value).Concat(LegacyPayloads.Value)
            .Where(item => item.Version28 == (version == 28)))
        {
            if (payload.Code.Length > image.Length - HeaderBytes - codeRaw ||
                !image.AsSpan(codeRaw, payload.Code.Length).SequenceEqual(payload.Code))
                continue;
            var core = image.AsSpan(0, codeRaw).ToArray();
            SetCount(core, layout, layout.Count - 2);
            Put(core, layout.Optional + 56, codeRva);
            Put(core, layout.Optional + 60, Int(data, 72));
            Put(core, layout.Optional + ExceptionDirectory, Int(data, 76));
            Put(core, layout.Optional + ExceptionDirectory + 4, Int(data, 80));
            Put(core, layout.Optional + CertificateDirectory, Int(data, 84));
            Put(core, layout.Optional + CertificateDirectory + 4, Int(data, 88));
            core.AsSpan(rows, 80).Clear();
            foreach (var site in ActiveSites(payload, settings))
                site.Original.CopyTo(core, PatchService.Offset(core, site.Rva, site.Original.Length));
            if (image.AsSpan().SequenceEqual(Build(core, payload, settings, version == 28, revision)))
                return new(settings, payload, core);
        }
        throw new InvalidDataException("军团叛乱主程序载荷无法按原入口逐字节重建。");
    }

    internal static byte[] Strip(byte[] image) => Detected(image) ? ReadApplied(image).Core : image;

    private static Applied? ReadForVersion(byte[] image, bool version28)
    {
        if (!Detected(image)) return null;
        var applied = ReadApplied(image);
        if (applied.Payload.Version28 != version28)
            throw new InvalidDataException("军团叛乱载荷与主程序版本不一致。");
        return applied;
    }

    internal static byte[] StripForVersion(byte[] image, bool version28) => ReadForVersion(image, version28)?.Core ?? image;

    internal static Inspection Inspect(byte[] image, bool version28)
    {
        try
        {
            var applied = ReadForVersion(image, version28);
            var core = applied?.Core ?? image;
            if (Payloads.Value.Length == 0)
                return new(new(), false, false, "游戏内结算与存档接入尚未通过核验。");
            bool history = Payloads.Value.Any(payload => Compatible(core, payload, version28, false));
            bool gameplay = history && Payloads.Value.Any(payload => Compatible(core, payload, version28, true));
            bool observe = Payloads.Value.Any(payload => Compatible(core, payload, version28, false, true, false));
            bool migrate = applied != null && !Payloads.Value.Contains(applied.Payload) &&
                Payloads.Value.Any(payload => Compatible(core, payload, version28, applied.Settings.Enabled,
                    applied.Settings.Observe, applied.Settings.KeepSaveHistory));
            return new(applied?.Settings ?? new(), gameplay, history,
                gameplay ? null :
                    observe && history ? "现场观测和存档兼容可分别开启，叛乱结算尚不可用。" :
                    observe ? "当前主程序支持现场观测，叛乱结算尚不可用。" :
                    history ? "当前主程序仅支持保留叛乱历史。" : "当前主程序未通过原生入口校验。", observe, migrate);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or BadImageFormatException or ArgumentException or OverflowException or JsonException)
        {
            return new(new(), false, false, "无法核对军团叛乱状态。" + error.Message);
        }
    }

    internal static byte[] Plan(byte[] core, bool version28, LegionSettings settings)
    {
        settings.Validate();
        if (Detected(core))
            throw new InvalidDataException("修改主程序前需要先核对并剥离军团叛乱旧载荷。");
        if (!settings.KeepSaveHistory && !settings.Observe)
            return core;
        var payload = Payloads.Value.SingleOrDefault(item => Compatible(core, item, version28, settings.Enabled, settings.Observe, settings.KeepSaveHistory)) ??
            throw new InvalidDataException("当前主程序没有通过校验的军团叛乱原生载荷。");
        return Build(core, payload, settings, version28);
    }
}
