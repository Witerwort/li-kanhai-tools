using System.Reflection.PortableExecutable;

namespace LiKanhaiTools;

internal static partial class PatchService
{
    // 曲海金戈 2.8 简中历史原版与完整修复版。文件偏移，前后缀只用于核验，写入仅限 Off/On。
    private static readonly (int Offset, string Before, string Off, string On, string After)[] CustomTraitChanges =
    [
        (0x1E525E, "935602003D", "00", "03", "0100000F8C"),
        (0x1E5284, "6D5602003D", "00", "03", "0100000F8C"),
        (0x1E52B7, "8BA4000000", "90909090909003", "C683BE00000005", "85C975250F"),
        (0x1E9399, "E887EC1B00", "31DB90", "0FB6D8", "488B442460"),
        (0x1E95AD, "E873EA1B00", "31DB90", "0FB6D8", "488B442460"),
        (0x1EA898, "83EC208D82", "00FF", "FDFE", "FFFF488BF9"),
        (0x1EA8A1, "488BF983F8", "63", "60", "772C8D82"),
        (0x1EA8A6, "772C8D82", "00FF", "FDFE", "FFFF48895C"),
        (0x1EBEB2, "CCCCCC8D82", "00FF", "FDFE", "FFFF83F8"),
        (0x1EBEB8, "FFFF83F8", "63", "60", "770F8D82"),
        (0x1EBEBD, "770F8D82", "00FF", "FDFE", "FFFF488B84"),
        (0x1EC8FB, "0B00488DB1", "30", "18", "510B00483B"),
        (0x1EC935, "5C24308D87", "00", "03", "010000488B"),
        (0x1F0FDC, "E874CC0000", "31C0", "8BC6", "488B8DB015"),
        (0x1F16A3, "89442448BE", "00", "03", "010000BF"),
        (0x1F16A8, "010000BF", "40", "58", "DC070033ED"),
        (0x1F57E0, "CCCCCCCCCC", "31", "33", "C0"),
        (0x1F57E2, "C0", "C3", "38", "41090F95C0"),
        (0x1F5800, "000F95C0C3", "31", "33", "C0"),
        (0x1F5802, "C0", "C3", "66", "39410A0F95"),
        (0x1F5B03, "8439010000", "E9789BFE019090909090909090", "80BEBE000000000F842C010000", "488BCEE8D8"),
        (0x1F5B67, "86BF000000", "E9549BFE01909090909090909090", "C1E80483E00185C00F84C7000000", "0FB686A400"),
        (0x1F6975, "0000443BC0", "9090", "740C", "FFC283FA02"),
        (0x1F6B09, "7F05443BE3", "6690", "7413", "41FFC64183"),
        (0x1F8162, "8F2701003D", "00", "03", "0100000F8C"),
        (0x1F8195, "8BA4000000", "90909090909003", "C683BE00000005", "85C975200F"),
        (0x1FA2A2, "0077EE8D82", "00FF", "FDFE", "FFFF48895C"),
        (0x1FA2AD, "5C243083F8", "63", "60", "77108D82"),
        (0x1FA2B2, "77108D82", "00FF", "FDFE", "FFFF488B9C"),
        (0x1FA2C2, "00EB0233DB", "EB24", "498B", "D0488BCBE8"),
        (0x203B61, "4803D08D82", "00FF", "FDFE", "FFFF83F8"),
        (0x203B67, "FFFF83F8", "63", "60", "7660488B83"),
        (0x203C01, "23410FB706", "90909090", "66418936", "6685C07416"),
        (0x209123, "4803D081EA", "00", "03", "01000083FA"),
        (0x209129, "01000083FA", "63", "60", "770B418B80"),
        (0x2B7AC3, "0074308D88", "00FF", "FDFE", "FFFF83F9"),
        (0x2B7AC9, "FFFF83F9", "63", "60", "76253D9D00"),
        (0x2BEBD3, "0074308D88", "00FF", "FDFE", "FFFF83F9"),
        (0x2BEBD9, "FFFF83F9", "63", "60", "76253D9D00"),
        (0x311823, "3D00010000", "EB", "7C", "1E488BCBE8"),
        (0x3133B3, "3D00010000", "EB", "7C", "21488BCBE8"),
        (0x43F44B, "A6B4DCFF05", "00FF", "FDFE", "FFFF83F8"),
        (0x43F451, "FFFF83F8", "63", "60", "7647488B83"),
        (0x43F4B9, "38B4DCFF3D", "00", "03", "0100007C13"),
        (0x465A90, "01F7D7FFBB", "00", "03", "0100004889"),
        (0x465A9A, "89742430BF", "40", "58", "DC07006690"),
        (0x48A4DB, "1604D8FF05", "00FF", "FDFE", "FFFF83F8"),
        (0x48A4E1, "FFFF83F8", "63", "60", "7641488B86"),
        (0x48A58E, "6303D8FF3D", "00", "03", "0100007C66"),
        (0x48ABE9, "08FDD7FF05", "00FF", "FDFE", "FFFF83F8"),
        (0x48ABEF, "FFFF83F8", "63", "60", "7641488B86"),
        (0x6FE09B, "56C8B0FF05", "00FF", "FDFE", "FFFFBD0100"),
        (0x6FE0A6, "00000083F8", "63", "60", "7648488B86"),
        (0x6FE105, "ECC7B0FF3D", "00", "03", "0100007C11"),
    ];

    private enum TraitLayout { Disabled, Category5, Category2, Disabled2, LegacyDisabled, DisabledUnknown }

    internal static bool? CustomTraitsState(byte[] image) =>
        ReadTraitLayout(image, out _) is { } layout ? layout is TraitLayout.Category2 or TraitLayout.Category5 : null;

    internal static bool IsCustomTraits28Image(byte[] image) => ReadTraitHeader(image, out _);

    private static bool ReadTraitHeader(byte[] image, out bool checksum)
    {
        checksum = false;
        try
        {
            using var stream = new MemoryStream(image, writable: false);
            using var pe = new PEReader(stream);
            if (!IsTraits28Header(pe.PEHeaders, image.Length)) return false;
            checksum = pe.PEHeaders.PEHeader!.CheckSum != 0;
        }
        catch (Exception e) when (e is BadImageFormatException or IOException or ArgumentException or OverflowException)
        {
            return false;
        }

        return true;
    }

    private static bool IsTraits28Header(PEHeaders headers, int length) =>
        headers.CoffHeader.Machine == Machine.Amd64 &&
        headers.PEHeader is { Magic: PEMagic.PE32Plus, ImageBase: 0x140000000,
            AddressOfEntryPoint: 0xEF9E38, SectionAlignment: 0x1000,
            FileAlignment: 0x200, SizeOfHeaders: 0x600 } && HasTraitSections(headers, length);

    private const string TraitConflict = "曲海 2.8 自建个性指令存在冲突，请核对启动器与自建个性设置（共享位置 0x1F6975、0x1F6B09、0x203C01）。";

    private const string TraitCategoryUnknown =
        "旧自建个性关闭格式未保留原始类别，无法安全重新启用。仍可保存其他兼容功能。";

    private static bool IsUnknownCategory(TraitLayout? layout) =>
        layout is TraitLayout.LegacyDisabled or TraitLayout.DisabledUnknown;

    private static TraitLayout? ReadTraitLayout(byte[] image, out bool checksum)
    {
        if (!ReadTraitHeader(image, out checksum)) return null;
        // 两个类别写入点必须同为 02 或同为 05，其余位置必须全部对应同一开关状态。
        bool off = true, on = true;
        byte? category = null;
        TraitLayout? disabledLayout = null;
        foreach (var (offset, prefix, disabled, enabled, suffix) in CustomTraitChanges)
        {
            var before = Convert.FromHexString(prefix);
            var after = Convert.FromHexString(suffix);
            var offBytes = Convert.FromHexString(disabled);
            var onBytes = Convert.FromHexString(enabled);
            if (!image.AsSpan(offset - before.Length, before.Length).SequenceEqual(before) ||
                !image.AsSpan(offset + offBytes.Length, after.Length).SequenceEqual(after)) return null;
            var actual = image.AsSpan(offset, offBytes.Length);
            if (offset is 0x1E52B7 or 0x1F8195)
            {
                category ??= actual[^1];
                if (category == 2) onBytes[^1] = 2;
                TraitLayout? observed = actual.SequenceEqual(Convert.FromHexString("66909090909090"))
                    ? TraitLayout.Disabled2 : actual.SequenceEqual(Convert.FromHexString("90909090909090"))
                    ? TraitLayout.Disabled : actual.SequenceEqual(Convert.FromHexString("0F1F8000000000"))
                    ? TraitLayout.DisabledUnknown : actual.SequenceEqual(offBytes) ? TraitLayout.LegacyDisabled : null;
                disabledLayout ??= observed;
                off &= observed.HasValue && disabledLayout == observed;
                on &= actual.SequenceEqual(onBytes);
                if (!off && !on) return null;
                continue;
            }
            off &= actual.SequenceEqual(offBytes);
            on &= actual.SequenceEqual(onBytes);
            if (!off && !on) return null;
        }
        if (off) return disabledLayout;
        return category == 2 ? TraitLayout.Category2 : TraitLayout.Category5;
    }

    private static bool HasTraitSections(PEHeaders headers, int length)
    {
        var sections = headers.SectionHeaders;
        if (sections.Length < 14 || headers.PEHeaderStartOffset + headers.CoffHeader.SizeOfOptionalHeader +
            sections.Length * 40 > 0x600 || sections[0] is not { Name: ".text", VirtualAddress: 0x1000,
                PointerToRawData: 0x600, SizeOfRawData: 0x123A400, VirtualSize: 0x123B000 } ||
            sections[9] is not { Name: ".pacth", VirtualAddress: 0x21B7000,
                PointerToRawData: 0x1B21E00, SizeOfRawData: 0x28000, VirtualSize: 0x28000 } ||
            sections[10] is not { Name: ".oai89", VirtualAddress: 0x21DF000 } ||
            sections[11] is not { Name: ".oai106", VirtualAddress: 0x21E0000 } ||
            sections[12] is not { Name: ".oai40", VirtualAddress: 0x21E1000 } ||
            sections[13] is not { Name: ".s14bgm", VirtualAddress: 0x21E2000 }) return false;
        long nextRva = 0x1000, end = 0x600;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var section in sections)
        {
            if (!names.Add(section.Name) || section.VirtualAddress != nextRva || section.VirtualSize <= 0 ||
                section.PointerToRawData < end || section.PointerToRawData % 0x200 != 0 ||
                section.SizeOfRawData <= 0 || section.SizeOfRawData % 0x200 != 0 ||
                (section.Name is ".text" or ".pacth" or ".oai89" or ".oai106" or ".oai40" &&
                    !section.SectionCharacteristics.HasFlag(SectionCharacteristics.MemExecute))) return false;
            end = (long)section.PointerToRawData + section.SizeOfRawData;
            nextRva += (Math.Max(section.VirtualSize, section.SizeOfRawData) + 0xFFFL) & ~0xFFFL;
        }
        return end <= length && nextRva == headers.PEHeader!.SizeOfImage;
    }

    private static void RejectEnabledCustomTraits(byte[] image)
    {
        if (CustomTraitsState(image) == true)
            throw new InvalidDataException("当前含自建个性修改，不能作为未修改的原版重建或覆盖。");
    }

    // 重新读取主程序自身的开关和快照，避免在另一份程序上应用旧设置。
    internal static bool Matches28(byte[] current, FeatureState expected) =>
        (Inspect28(current) with { SupportsAlliance = expected.SupportsAlliance }) == expected;

    internal static FeatureState Inspect28(byte[] current) =>
        WithLegion(InspectCore28(LegionNativePatch.Strip(current)), current, true);

    private static FeatureState InspectCore28(byte[] current)
    {
        if (!IsCustomTraits28Image(current))
            throw new InvalidDataException("无法核对曲海 2.8 简中自建个性指令。");
        var traits = CustomTraitsState(current);
        bool gate = GatePatch.Read28(current), tooltip = AbilityTooltipPatch.Read28(current);
        bool observer = ObserverSavePatch.IsApplied28(current);
        var alliance = AllianceNativePatch.Inspect(current);
        if (alliance != true && AllianceNativePatch.HasTraces(current))
            throw new InvalidDataException("败军归途开关布局不完整，请检查功能入口。");
        if (!observer && ObserverSavePatch.HasTraces(current))
            throw new InvalidDataException("自动操控保存布局不完整，请检查功能入口。");
        var flags = PersonalityEffectPatch.Read(current, out bool partial);
        if (partial) throw new InvalidDataException("个性效果补丁不完整，请检查功能入口。");
        var clean = PersonalityEffectPatch.Remove(current, flags);
        var supported = PersonalityEffectPatch.Supports(clean);
        return new(false, false, false, false, gate, Describe(false, false, gate: gate, tooltip: tooltip), tooltip)
        {
            SupportsEffects = supported, Effects = flags,
            TraitPeriodUpgrade = flags.HasFlag(PersonalityEffects.BattleTraits) && BattleTraitPatch.NeedsPeriod(current),
            TraitTextUpgrade = flags.HasFlag(PersonalityEffects.BattleTraits) && BattleTraitPatch.NeedsText(current),
            NativeEffects = PersonalityEffectPatch.Native(clean),
            DynamicBindings = PersonalityEffectPatch.HasMapping(current) ? ReadEffectLayout(current) : null,
            CustomTraits28 = traits, IsVersion28 = true,
            CustomTraitsIssue = traits is null ? TraitConflict :
                IsUnknownCategory(ReadTraitLayout(current, out _)) ? TraitCategoryUnknown : null,
            ObserverSave = observer,
            AllianceUpgrade = alliance == true && !AllianceNativePatch.IsCurrentFrontier(current),
            AllianceLeaderRatioUpgrade = alliance == true && (AllianceNativePatch.IsPreviousPartySize(current) || AllianceNativePatch.IsPreviousLeaderRatio(current) || AllianceNativePatch.IsPreviousConvoy(current) || AllianceNativePatch.IsPreviousFrontier(current)),
            AllianceFrontierUpgrade = alliance == true && AllianceNativePatch.IsFrontierLegacy(current),
            AllianceRelocation = alliance == true && (AllianceNativePatch.IsHomecoming(current) || AllianceNativePatch.IsRelocated(current) || AllianceNativePatch.IsRecognized(current) || AllianceNativePatch.IsCompanions(current) || AllianceNativePatch.IsAwardNews(current) || AllianceNativePatch.IsStoryLegacy(current)),
            AllianceOptions = alliance == true ? AllianceNativePatch.ReadOptions(current) : new(),
            Alliance = alliance == true, SupportsAlliance = alliance.HasValue,
            SupportsObserverSave = observer || ObserverSavePatch.Supports28(current),
            EmbeddedGate28 = GatePatch.Embedded28(current),
            Snapshot28 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(current))
        };
    }

    internal static byte[] PlanCustomTraits28(byte[] current, bool expected, bool enabled, byte[]? backup = null)
    {
        var before = Inspect28(current);
        if (before.CustomTraits28 is null) throw new InvalidDataException(TraitConflict);
        if (before.CustomTraits28 != expected) throw new InvalidDataException("自建个性状态已变化，请重新读取。");
        return PlanCombination28(current, enabled, before.Gate, before.Tooltip);
    }

    private static byte[] Build28(byte[] source, TraitLayout? layout, bool gate, bool tooltip, bool observer = false, bool alliance = false,
        AllianceOptions? allianceOptions = null, bool legacy = false, bool settlement = false, bool homecoming = false,
        bool relocated = false, bool recognized = false, bool companions = false, bool awardNews = false,
        bool story = false, bool frontierLegacy = false, bool frontierPrevious = false, bool convoyPrevious = false, bool leaderRatioPrevious = false, bool partySizePrevious = false)
    {
        if (!ReadTraitHeader(source, out bool checksum))
            throw new InvalidDataException("无法核对曲海 2.8 简中自建个性指令。");
        var target = (byte[])source.Clone();
        if (layout.HasValue)
        foreach (var (offset, _, off, on, _) in CustomTraitChanges)
        {
            bool disabled = layout is TraitLayout.Disabled or TraitLayout.Disabled2 or TraitLayout.LegacyDisabled or TraitLayout.DisabledUnknown;
            var bytes = Convert.FromHexString(disabled ? off : on);
            if (offset is 0x1E52B7 or 0x1F8195)
            {
                if (layout == TraitLayout.Category2) bytes[^1] = 2;
                else if (layout == TraitLayout.DisabledUnknown) bytes = Convert.FromHexString("0F1F8000000000");
                else if (layout is TraitLayout.Disabled or TraitLayout.Disabled2)
                    bytes = Convert.FromHexString(layout == TraitLayout.Disabled2 ? "66909090909090" : "90909090909090");
            }
            bytes.CopyTo(target, offset);
        }
        GatePatch.Set28(target, gate);
        AbilityTooltipPatch.Set28(target, tooltip);
        if (observer) ObserverSavePatch.Apply28(target);
        if (alliance) target = frontierLegacy ? AllianceNativePatch.PlanFrontierLegacy(target, true, allianceOptions) :
            partySizePrevious ? AllianceNativePatch.PlanPartySizePrevious(target, true, allianceOptions) :
            leaderRatioPrevious ? AllianceNativePatch.PlanLeaderRatioPrevious(target, true, allianceOptions) :
            convoyPrevious ? AllianceNativePatch.PlanConvoyPrevious(target, true, allianceOptions) :
            frontierPrevious ? AllianceNativePatch.PlanFrontierPrevious(target, true, allianceOptions) :
            story ? AllianceNativePatch.PlanStory(target, true, allianceOptions) :
            awardNews ? AllianceNativePatch.PlanAwardNews(target, true, allianceOptions) :
            companions ? AllianceNativePatch.PlanCompanions(target, true, allianceOptions) :
            recognized ? AllianceNativePatch.PlanRecognized(target, true, allianceOptions) :
            relocated ? AllianceNativePatch.PlanRelocated(target, true, allianceOptions) :
            homecoming ? AllianceNativePatch.PlanHomecoming(target, true, allianceOptions) :
            settlement ? AllianceNativePatch.PlanSettlement(target, true, allianceOptions) :
            legacy ? AllianceNativePatch.PlanLegacy(target, true, allianceOptions) :
            AllianceNativePatch.Plan(target, true, allianceOptions);
        if (checksum) AbilityTooltipPatch.UpdateChecksum(target);
        if (ReadTraitLayout(target, out _) != layout || GatePatch.Read28(target) != gate ||
            AbilityTooltipPatch.Read28(target) != tooltip)
            throw new InvalidDataException("曲海 2.8 主程序开关组合复核失败。");
        return target;
    }

    internal static byte[] PlanCombination28(byte[] current, bool traits, bool gate, bool tooltip, byte[]? backup = null,
        EffectBindings? bindings = null, PersonalityEffects? effects = null, bool? observerSave = null, bool? alliance = null,
        AllianceOptions? allianceOptions = null, LegionSettings? legion = null, bool preserveTraits = false)
    {
        var legionBefore = LegionNativePatch.Inspect(current, true);
        var requestedLegion = (legion ?? legionBefore.Settings).Canonical();
        current = LegionNativePatch.Strip(current);
        var state = InspectCore28(current);
        bool observer = observerSave ?? state.ObserverSave;
        bool dispatch = alliance ?? state.Alliance;
        allianceOptions ??= state.AllianceOptions;
        var requested = effects ?? state.Effects;
        bindings ??= state.Bindings;
        bool officer = requested.HasFlag(PersonalityEffects.CustomOfficerSelection);
        if (SettingsMessages.Flags(bindings, officer) != requested ||
            (requested != PersonalityEffects.None && !state.SupportsEffects))
            throw new InvalidDataException("个性绑定或效果位置不匹配。");
        current = PersonalityEffectPatch.Remove(current, state.Effects);
        if (state.Effects != PersonalityEffects.None && ReadTraitLayout(current, out bool checksum) != null && checksum)
            AbilityTooltipPatch.UpdateChecksum(current);
        var actual = ReadTraitLayout(current, out _);
        if (actual is null && !preserveTraits) throw new InvalidDataException(TraitConflict);
        bool legacyUnknown = IsUnknownCategory(actual);
        if (legacyUnknown && traits) throw new InvalidDataException(TraitCategoryUnknown);
        bool category2 = actual is TraitLayout.Category2 or TraitLayout.Disabled2;
        var active = category2 ? TraitLayout.Category2 : TraitLayout.Category5;
        var disabled = category2 ? TraitLayout.Disabled2 : TraitLayout.Disabled;
        var source = ObserverSavePatch.Strip(current);
        if (state.Alliance) source = AllianceNativePatch.Plan(source, false);
        if (dispatch && !AllianceNativePatch.Trusted(source, true))
            throw new InvalidDataException("败军归途入口或预留区不匹配。");
        if (observer && !ObserverSavePatch.Supports28(source))
            throw new InvalidDataException("自动操控保存入口或预留区不匹配。");
        bool frontierLegacy = state.AllianceFrontierUpgrade;
        bool partySizePrevious = state.AllianceUpgrade && AllianceNativePatch.IsPreviousPartySize(current);
        bool leaderRatioPrevious = state.AllianceUpgrade && AllianceNativePatch.IsPreviousLeaderRatio(current);
        bool convoyPrevious = state.AllianceUpgrade && AllianceNativePatch.IsPreviousConvoy(current);
        bool frontierPrevious = state.AllianceUpgrade && AllianceNativePatch.IsPreviousFrontier(current);
        bool story = state.AllianceRelocation && AllianceNativePatch.IsStoryLegacy(current);
        bool awardNews = state.AllianceRelocation && AllianceNativePatch.IsAwardNews(current);
        bool companions = state.AllianceRelocation && AllianceNativePatch.IsCompanions(current);
        bool recognized = state.AllianceRelocation && AllianceNativePatch.IsRecognized(current);
        bool relocated = state.AllianceRelocation && AllianceNativePatch.IsRelocated(current);
        bool keepOld = state.AllianceUpgrade && !alliance.HasValue;
        if (dispatch && !keepOld) allianceOptions = allianceOptions.AsHomecoming();
        var result = Build28(source, actual is null ? null : legacyUnknown ? TraitLayout.DisabledUnknown : traits ? active : disabled, gate, tooltip, observer, dispatch, allianceOptions,
            keepOld, keepOld && AllianceNativePatch.IsSettlement(current), keepOld && state.AllianceRelocation,
            keepOld && relocated, keepOld && recognized, keepOld && companions, keepOld && awardNews,
            keepOld && story, keepOld && frontierLegacy, keepOld && frontierPrevious, keepOld && convoyPrevious, keepOld && leaderRatioPrevious, keepOld && partySizePrevious);
        if (requested == PersonalityEffects.None) return FinishLegion(result);
        result = ApplyEffectLayout(result, bindings, officer);
        if (ReadTraitLayout(result, out bool update) != null && update) AbilityTooltipPatch.UpdateChecksum(result);
        var read = InspectCore28(result);
        if (read.Alliance != dispatch || dispatch && read.AllianceOptions != allianceOptions ||
            read.ObserverSave != observer || read.Bindings != bindings || read.Effects != requested || read.NativeEffects != state.NativeEffects)
            throw new InvalidDataException("生成的个性绑定回读失败。");
        return FinishLegion(result);

        byte[] FinishLegion(byte[] core)
        {
            var target = LegionNativePatch.Plan(core, true, requestedLegion);
            if (LegionNativePatch.Inspect(target, true).Settings != requestedLegion)
                throw new InvalidDataException("生成的军团叛乱设置回读不匹配。");
            return target;
        }
    }

    internal static string SaveCustomTraits28(string exe, bool expected, bool enabled)
    {
        var before = Inspect28(Read(exe));
        if (before.CustomTraits28 is null) throw new InvalidDataException(TraitConflict);
        if (before.CustomTraits28 != expected) throw new InvalidDataException("自建个性状态已变化，请重新读取。");
        return SaveCombination28(exe, before, enabled, before.Gate, before.Tooltip);
    }

    internal static string SaveCombination28(string exe, FeatureState expected, bool traits, bool gate, bool tooltip,
        Action<Action>? registerRollback = null, EffectBindings? bindings = null, PersonalityEffects? effects = null,
        Func<byte[], byte[], byte[], Action, Action>? prepare = null, bool? observerSave = null, bool? alliance = null,
        AllianceOptions? allianceOptions = null, LegionSettings? legion = null, bool preserveTraits = false)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        if (!Matches28(current, expected)) throw new InvalidDataException("主程序或开关状态已变化，请重新读取。");
        if (File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("主程序是链接，已取消保存。");
        var normalized = LegionNativePatch.StripForVersion(current, true);
        var target = PlanCombination28(current, traits, gate, tooltip, bindings: bindings, effects: effects,
            observerSave: observerSave, alliance: alliance, allianceOptions: allianceOptions, legion: legion,
            preserveTraits: preserveTraits);
        ThrowIfGameRunning(exe);
        void Restore()
        {
            ThrowIfGameRunning(exe);
            Replace(exe, target, current, () => { });
        }
        var committed = prepare?.Invoke(current, normalized, target, Restore);
        if (!current.AsSpan().SequenceEqual(target))
            Replace(exe, current, target, () =>
            {
                registerRollback?.Invoke(Restore);
                committed?.Invoke();
            });
        return "主程序开关已保存，重启游戏生效。";
    }
}
