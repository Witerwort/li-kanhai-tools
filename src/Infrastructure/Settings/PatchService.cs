using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;

namespace LiKanhaiTools;

// Matches the war-record-monitor hook set:
//   部队伤害 cave：0x16A9E2 -> 0x123B340（原指令 B9FFFF0000）
//   城市/关隘兵力 cave：0x15B8E6 -> 0x123B3C0（原指令 0F4FD8895E3C）
// 两个钩子共用 0x2060000 处的缓冲区。任何切换都必须能无损还原。
internal static partial class PatchService
{
    // 部队伤害
    private const int UnitPatchRva = 0x16A9E2, UnitReturnRva = 0x16A9F0, UnitCaveRva = 0x123B340;
    private static readonly byte[] UnitOriginal = Convert.FromHexString("B9FFFF0000");
    // 城市/关隘兵力
    private const int CityPatchRva = 0x15B8E6, CityReturnRva = 0x15B8EC, CityCaveRva = 0x123B3C0;
    private static readonly byte[] CityOriginal = Convert.FromHexString("0F4FD8895E3C");
    private const int BufferRva = 0x2060000, SlotsRva = BufferRva + 8;
    private const string OriginalSha256 = "10F089B74C2BD0FF95CDFAD564360556F5C3626E564C944E1D47A7D67E8270C8";
    // 钩子点前后各 64 字节的基线（来自已验证原版），用于防止短指令误匹配
    private const int WindowRvaOffset = 64;
    private const string UnitWindowHex =
        "003bc80f4fc88b4660412bc6894e5c85c08bcd0f4fc885c979048bcdeb0ab8404b4c003bc80f4fc8894e600fb746166685c0741a0fb7c0412bc479048bc5eb0ab9ffff00003bc10f4fc166894616e81b122300488bc8e8831a230041be0100000085c00f8541010000488bcee87dc9efff488bc8488bd8e8d277180085c0740f";
    private const string CityWindowHex =
        "3c488bf1ff90c800000003df790433dbeb053bd80f4fd8488b06488bceff90c800000085db7917c7463c00000000488b5c2430488b7424384883c4205fc33bd80f4fd8895e3c488b5c2430488b7424384883c4205fc3cccccccc48895c24084889742410574883ec20488b018bfa8b5940488bf1ff90c800000003df790433db";
    // 0x123B340..0x123B3C0 与 0x123B3C0..0x123B400 是原版全零的注入区
    private const int UnitRegionLen = CityCaveRva - UnitCaveRva;
    private const int CityRegionLen = 0x40;

    internal enum State { Unpatched, UnitOnly, Both, Unknown }

    private static string Backup(string exe) => exe + ".siege-backup";
    private static byte[] Read(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe)) throw new FileNotFoundException("请先选择存在的游戏 EXE。", exe);
        return File.ReadAllBytes(exe);
    }
    internal static int Offset(byte[] data, int rva, int count)
    {
        if (data.Length < 0x100 || data[0] != 'M' || data[1] != 'Z') throw new InvalidDataException("不是有效的 PE 主程序。");
        int pe = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(0x3C));
        if (pe < 0 || pe + 24 > data.Length || !data.AsSpan(pe, 4).SequenceEqual("PE\0\0"u8)) throw new InvalidDataException("PE 文件头无效。");
        int sections = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 6));
        int start = pe + 24 + BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(pe + 20));
        for (int i = 0; i < sections; i++)
        {
            int p = start + 40 * i;
            if (p + 40 > data.Length) break;
            int va = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 12));
            int rawSize = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 16));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p + 20));
            long offset = (long)raw + rva - va;
            if (va <= rva && (long)rva + count <= (long)va + rawSize && offset >= 0 && offset + count <= data.Length)
                return (int)offset;
        }
        throw new InvalidDataException($"RVA 0x{rva:X} 不在 EXE 文件数据中。");
    }
    private static void Write(byte[] data, int rva, byte[] value) => value.CopyTo(data, Offset(data, rva, value.Length));
    private static byte[] Bytes(byte[] data, int rva, int count) => data.AsSpan(Offset(data, rva, count), count).ToArray();
    private static bool Blank(byte[] data, int rva, int count) => Bytes(data, rva, count).All(x => x == 0);
    internal static bool IsPristine(byte[] data)
    {
        // 2.7 / 2.8 各版本只要钩子点前后的原始指令一致，就可以作为“原版基座”。
        // 不再用整文件 SHA-256 锁定版本，以便支持同一条码基座上的各个修改版。
        try
        {
            RequireWindow(data, UnitPatchRva, UnitWindowHex);
            RequireWindow(data, CityPatchRva, CityWindowHex);
        }
        catch (InvalidDataException)
        {
            return false;
        }
        return Bytes(data, UnitPatchRva, UnitOriginal.Length).SequenceEqual(UnitOriginal)
            && Bytes(data, CityPatchRva, CityOriginal.Length).SequenceEqual(CityOriginal)
            && !YangpingPatch.IsApplied(data);
    }

    private static byte[] Jump(int fromRva, int toRva)
    {
        var jump = new byte[5];
        jump[0] = 0xE9;
        BinaryPrimitives.WriteInt32LittleEndian(jump.AsSpan(1), toRva - (fromRva + 5));
        return jump;
    }

    private static byte[] CityJump() => [.. Jump(CityPatchRva, CityCaveRva), 0x90];

    private static byte[] BuildCave(int caveRva, int returnRva, bool city)
    {
        var code = new List<byte>();
        void Hex(string value) => code.AddRange(Convert.FromHexString(value));
        void Rip(string prefix, int target, int length)
        {
            int start = code.Count;
            Hex(prefix);
            code.AddRange(BitConverter.GetBytes(target - (caveRva + start + length)));
        }
        void JumpBack()
        {
            int start = code.Count;
            code.AddRange(new byte[] { 0xE9 });
            code.AddRange(BitConverter.GetBytes(returnRva - (caveRva + start + 5)));
        }

        if (!city)
        {
            Hex("41509C505152");
            Rip("488B0D", BufferRva, 7);
            Hex("81E1FF030000C1E104");
            Rip("4C8D05", SlotsRva, 7);
            Hex("4C03C1668B4612664189006641C74002000066458960044489F885C0410F44C56641894006");
            Hex("5A59589DB9FFFF00003BC10F4FC1668946169C");
            Rip("48FF05", BufferRva, 7);
            Hex("9D4158");
            JumpBack();
            return code.ToArray();
        }

        // 城市/关隘：槽位 [0..3]=有符号增量，[4..5]=城市指针低16位
        Hex("52519C");
        Rip("488B0D", BufferRva, 7);
        Hex("81E1FF030000C1E104");
        Rip("488D15", SlotsRva, 7);
        Hex("4803D1893A66897204");
        Hex("9D595A");
        Hex("0F4FD8895E3C");
        Hex("9C");
        Rip("48FF05", BufferRva, 7);
        Hex("9D");
        JumpBack();
        return code.ToArray();
    }

    private static byte[] UnitCave() => BuildCave(UnitCaveRva, UnitReturnRva, city: false);
    private static byte[] CityCave() => BuildCave(CityCaveRva, CityReturnRva, city: true);

    private static void RequireWindow(byte[] original, int patchRva, string windowHex)
    {
        var expected = Convert.FromHexString(windowHex);
        var actual = Bytes(original, patchRva - WindowRvaOffset, expected.Length);
        if (!actual.SequenceEqual(expected))
            throw new InvalidDataException(
                $"钩子点 0x{patchRva:X} 前后 {WindowRvaOffset} 字节与已验证版本不一致，已拒绝写入（可能是不同版本或已被其它补丁修改）。");
    }

    internal static byte[] ApplyUnit(byte[] original)
    {
        RequireWindow(original, UnitPatchRva, UnitWindowHex);
        if (!Bytes(original, UnitPatchRva, UnitOriginal.Length).SequenceEqual(UnitOriginal))
            throw new InvalidDataException("部队补丁位与已验证的曲海 V1.1 版本不符，已拒绝写入。");
        var cave = UnitCave();
        if (!Blank(original, UnitCaveRva, UnitRegionLen))
            throw new InvalidDataException("部队注入区并非空白，已拒绝覆盖。");
        var patched = (byte[])original.Clone();
        Write(patched, UnitCaveRva, cave);
        Write(patched, UnitPatchRva, Jump(UnitPatchRva, UnitCaveRva));
        return patched;
    }

    internal static byte[] ApplyBoth(byte[] original)
    {
        RequireWindow(original, CityPatchRva, CityWindowHex);
        if (!Bytes(original, CityPatchRva, CityOriginal.Length).SequenceEqual(CityOriginal))
            throw new InvalidDataException("城市补丁位与已验证的曲海 V1.1 版本不符，已拒绝写入。");
        var cityCave = CityCave();
        if (!Blank(original, CityCaveRva, CityRegionLen))
            throw new InvalidDataException("城市注入区并非空白，已拒绝覆盖。");
        var patched = ApplyUnit(original);
        Write(patched, CityCaveRva, cityCave);
        Write(patched, CityPatchRva, CityJump());
        return patched;
    }

    /// <summary>用原版备份校验并还原：把补丁位恢复为备份字节、注入区清零，结果必须与备份逐字节一致。</summary>
    internal static byte[] RestoreWithBackup(byte[] current, byte[] original)
    {
        if (!Blank(original, UnitCaveRva, UnitRegionLen) || !Blank(original, CityCaveRva, CityRegionLen))
            throw new InvalidDataException("原版备份的注入区并非空白，无法验证。");
        var restored = (byte[])current.Clone();
        Write(restored, UnitPatchRva, Bytes(original, UnitPatchRva, UnitOriginal.Length));
        Write(restored, CityPatchRva, Bytes(original, CityPatchRva, CityOriginal.Length));
        Write(restored, UnitCaveRva, new byte[UnitRegionLen]);
        Write(restored, CityCaveRva, new byte[CityRegionLen]);
        if (!restored.SequenceEqual(original))
            throw new InvalidDataException("当前 EXE 与原版备份不匹配，请勿切换。");
        return restored;
    }

    /// <summary>没有备份时，只接受由本实现生成、且能逐字节还原的钩子。</summary>
    internal static byte[] StripStrict(byte[] current)
    {
        bool unitHooked = !Bytes(current, UnitPatchRva, UnitOriginal.Length).SequenceEqual(UnitOriginal);
        bool cityHooked = !Bytes(current, CityPatchRva, CityOriginal.Length).SequenceEqual(CityOriginal);
        if (!unitHooked && !cityHooked) throw new InvalidDataException("当前 EXE 没有钩子。");
        if (!unitHooked) throw new InvalidDataException("只发现城市钩子、缺少部队钩子，无法安全还原。");
        if (!Bytes(current, UnitPatchRva, 5).SequenceEqual(Jump(UnitPatchRva, UnitCaveRva)))
            throw new InvalidDataException("部队钩子字节与已验证实现不一致，无法无损还原。");

        var stripped = (byte[])current.Clone();
        Write(stripped, UnitPatchRva, UnitOriginal);
        Write(stripped, UnitCaveRva, new byte[UnitRegionLen]);

        if (cityHooked)
        {
            if (!Bytes(current, CityPatchRva, CityOriginal.Length).SequenceEqual(CityJump()))
                throw new InvalidDataException("城市钩子字节与已验证实现不一致，无法无损还原。");
            Write(stripped, CityPatchRva, CityOriginal);
            Write(stripped, CityCaveRva, new byte[CityRegionLen]);
            if (!ApplyBoth(stripped).SequenceEqual(current))
                throw new InvalidDataException("当前钩子字节与已验证实现不一致，无法无损还原。");
            return stripped;
        }

        if (!ApplyUnit(stripped).SequenceEqual(current))
            throw new InvalidDataException("当前钩子字节与已验证实现不一致，无法无损还原。");
        return stripped;
    }

    public static string Inspect(string exe) =>
        FeatureInspection.Inspect(Read(exe), Backup(exe));

    internal static bool IsUnitOriginal(byte[] current) =>
        Bytes(current, UnitPatchRva, UnitOriginal.Length).SequenceEqual(UnitOriginal);

    internal static bool IsCityOriginal(byte[] current) =>
        Bytes(current, CityPatchRva, CityOriginal.Length).SequenceEqual(CityOriginal);

    internal static bool SupportsEffects(byte[] current) => PersonalityEffectPatch.Supports(current);

    // 仅供旧关隘修复及账号自建编号布局辨认。个性效果不以这些文件摘要作为准入条件。
    internal static bool KnownLegacyBase(string hash) => hash is OriginalSha256 or
        "1A72E1D0509AD7C5E05A6F1287CCB4A7D0C13F4D2EF2726D8331BEEBF2C0E88B" or
        "52AAEA5381BE6F611FBFAEB2636D630AFAE2CDDC0B0D03BCBA38CAEE5ADACB93";

    internal static void SaveEffectsOnly(string exe, FeatureState expected, EffectBindings bindings, bool officer,
        Action<Action> registerRollback, Action<byte[], byte[]>? verify)
    {
        ThrowIfGameRunning(exe);
        if (!expected.SupportsEffects || expected.OfflineLayout || InspectFeatures(exe) != expected)
            throw new InvalidDataException("个性效果入口、说明位置或备份不匹配，请检查来源。");
        if (PersonalityEffectPatch.Conflicts(expected.NativeEffects, bindings))
            throw new InvalidDataException("所选效果或编号已被主程序内置效果占用。");
        var flags = SettingsMessages.Flags(bindings, officer);
        if (expected.CustomTraits28 is bool traits)
        {
            SaveCombination28(exe, expected, traits, expected.Gate, expected.Tooltip, registerRollback, bindings, flags);
            return;
        }
        var current = Read(exe);
        var backup = Backup(exe);
        if (File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint) ||
            File.Exists(backup) && File.GetAttributes(backup).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("主程序或备份是链接，已取消保存。");
        if (!File.Exists(backup) && expected.Effects != PersonalityEffects.None)
            throw new InvalidDataException("已有个性绑定，但缺少主程序备份。");
        var saved = File.Exists(backup) ? File.ReadAllBytes(backup) : current;
        verify?.Invoke(current, saved);
        if (!current.AsSpan().SequenceEqual(saved) && TryMatch(current, saved)?.SupportsEffects != true)
            throw new InvalidDataException("当前主程序和备份不匹配，无法切换个性效果。");
        var clean = PersonalityEffectPatch.Remove(current, expected.Effects);
        if (!SupportsEffects(clean)) throw new InvalidDataException("个性效果入口或存放位置已被占用。");
        var target = ApplyEffectLayout(clean, bindings, officer);
        EnsureBackup(backup, saved);
        using var held = File.OpenRead(backup);
        if (!File.ReadAllBytes(backup).AsSpan().SequenceEqual(saved))
            throw new IOException("主程序备份已变化，已取消保存。");
        ThrowIfGameRunning(exe);
        void Restore()
        {
            ThrowIfGameRunning(exe);
            Replace(exe, target, current, backup, () => { });
        }
        if (!current.AsSpan().SequenceEqual(target))
            Replace(exe, current, target, backup, () => registerRollback(Restore));
    }

    public static void ThrowIfGameRunning(string exe)
    {
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            throw new FileNotFoundException("请先选择存在的游戏 EXE。", exe);
        var selected = Path.GetFullPath(exe);
        var selectedName = Path.GetFileNameWithoutExtension(selected);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    // 同名进程一律视为游戏仍在运行。受保护进程上 MainModule 可能抛
                    // Win32Exception，旧逻辑会漏检，直到写 version.dll 才报 Access denied。
                    if (!process.ProcessName.Equals(selectedName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string? path = null;
                    bool hasTitle;
                    try { path = process.MainModule?.FileName; }
                    catch (System.ComponentModel.Win32Exception) { }
                    try { hasTitle = !string.IsNullOrWhiteSpace(process.MainWindowTitle); }
                    catch { hasTitle = false; }
                    // 真正运行时一定有一个有标题的游戏窗口，或能取到主模块路径。
                    // 崩溃后残留的无标题隐藏进程不再阻塞保存；真正的文件锁会在
                    // 写入阶段给出明确错误，而不是只凭进程名拒绝。
                    if (hasTitle || (path is not null && string.Equals(path, selected, StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("游戏仍在运行，请先完全退出游戏再切换。");
                }
                catch (InvalidOperationException error) when (error.Message == "游戏仍在运行，请先完全退出游戏再切换。")
                {
                    throw;
                }
                catch { }
            }
        }
    }

    private static void Replace(string exe, byte[] expected, byte[] replacement, string backup, Action? committed = null)
    {
        var temp = exe + ".kanhai-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, replacement);
            if (!File.ReadAllBytes(exe).SequenceEqual(expected)) throw new IOException("EXE 在切换期间发生变化，已取消。");
            File.Replace(temp, exe, null);
            committed?.Invoke();
            if (!File.ReadAllBytes(exe).SequenceEqual(replacement))
            {
                if (committed != null) throw new IOException("写入后主程序已变化，已停止覆盖，请核对 " + backup);
                File.Copy(backup, exe, true);
                throw new IOException("写入复核失败，已恢复原版备份。");
            }
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static string Enable(string exe)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        RejectEnabledCustomTraits(current);
        RejectPartialEffects(current);
        if (AllianceNativePatch.HasTraces(current))
            throw new InvalidDataException("请通过主程序功能设置保留败军归途。");
        if (ObserverSavePatch.HasTraces(current))
            throw new InvalidDataException("请通过主程序功能设置保留自动操控保存开关。");
        var backup = Backup(exe);
        if (File.Exists(backup))
        {
            var original = File.ReadAllBytes(backup);
            byte[] target;
            switch (FeatureInspection.Detect(current, original))
            {
                case State.Both: return "钩子已经启用（部队+城市）。";
                case State.UnitOnly:
                    target = ApplyBoth(original);
                    Replace(exe, current, target, backup);
                    return "已追加城市钩子（部队钩子保持不变）；原版备份：" + backup;
                case State.Unpatched:
                    target = ApplyBoth(original);
                    Replace(exe, current, target, backup);
                    return "部队+城市钩子已启用；原版备份：" + backup;
                default:
                    throw new InvalidDataException("EXE 与备份不匹配，已拒绝覆盖。");
            }
        }

        byte[] originalBytes;
        if (IsPristine(current))
        {
            originalBytes = current;
        }
        else
        {
            originalBytes = StripStrict(current);
        }

        var replacement = ApplyBoth(originalBytes);
        using (var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write))
        {
            stream.Write(originalBytes);
            stream.Flush(true);
        }
        if (current.SequenceEqual(replacement)) return "钩子已经启用（部队+城市）。";
        Replace(exe, current, replacement, backup);
        return "部队+城市钩子已启用；原版备份：" + backup;
    }

    public static string Disable(string exe)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        RejectEnabledCustomTraits(current);
        RejectPartialEffects(current);
        if (AllianceNativePatch.HasTraces(current))
            throw new InvalidDataException("请通过主程序功能设置保留败军归途。");
        if (ObserverSavePatch.HasTraces(current))
            throw new InvalidDataException("请通过主程序功能设置保留自动操控保存开关。");
        var backup = Backup(exe);
        if (!File.Exists(backup))
        {
            var stripped = StripStrict(current);
            using (var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(stripped);
                stream.Flush(true);
            }
            Replace(exe, current, stripped, backup);
            return "已恢复无钩子的原版 EXE。";
        }
        var original = File.ReadAllBytes(backup);
        switch (FeatureInspection.Detect(current, original))
        {
            case State.Unpatched: return "钩子已经停用。";
            case State.Both:
            case State.UnitOnly:
                Replace(exe, current, original, backup);
                return "已恢复无钩子的原版 EXE。";
            default:
                throw new InvalidDataException("当前 EXE 不是由此备份生成的补丁版，已拒绝恢复。");
        }
    }

    // ------------------------------------------------------------------
    // 三个开关共用同一份原版备份：EXE 使用 <exe>.siege-backup（唯一一份）。
    // 「战绩监控」与「梓潼屯兵修复」可以独立开关，保存时总是从原版备份重新组合。
    // ------------------------------------------------------------------

    public sealed record FeatureState(bool Hook, bool Yangping, bool Heart, bool Policy, bool Gate, string Detail,
        bool Tooltip = false, PersonalityEffects Effects = PersonalityEffects.None, bool SupportsEffects = false)
    {
        public bool ObserverSave { get; init; }
        public bool SupportsObserverSave { get; init; }
        public bool Alliance { get; init; }
        public AllianceOptions AllianceOptions { get; init; } = new();
        public bool SupportsAlliance { get; init; }
        public string? AllianceIssue { get; init; }
        public bool AllianceUpgrade { get; init; }
        public bool AllianceFrontierUpgrade { get; init; }
        public bool AllianceRelocation { get; init; }
        internal bool EmbeddedGate28 { get; init; }
        internal string? Snapshot28 { get; init; }
        public bool? CustomTraits28 { get; init; }
        public PersonalityEffects NativeEffects { get; init; }
        public EffectBindings BuiltInEffects => SettingsMessages.Bindings(NativeEffects);
        public bool LegacyBattle { get; init; }
        public bool TraitTextUpgrade { get; init; }
        public bool TraitPeriodUpgrade { get; init; }
        public bool NeedsGateRepair { get; init; }
        internal string? RepairSnapshot { get; init; }
        public string? GateRepairWarning => NeedsGateRepair
            ? "旧版关隘布局会阻止游戏启动。请直接点「保存并应用」修复。" : null;
        public EffectBindings? RecognizedLayout { get; init; }
        public EffectBindings? DynamicBindings { get; init; }
        public bool OfflineLayout => RecognizedLayout != null;
        internal bool IncompleteEffects { get; init; }
        public bool UnverifiedEffects => !OfflineLayout && !SupportsEffects &&
            (IncompleteEffects || Effects != PersonalityEffects.None || DynamicBindings != null);
        public EffectBindings Bindings => UnverifiedEffects ? EffectBindings.Empty :
            RecognizedLayout ?? DynamicBindings ?? SettingsMessages.Bindings(Effects);
    }

    public static string BackupPath(string exe) => Backup(exe);

    /// <summary>
    /// 用外部启动器（如曲海启动器）更新过主程序后，以当前主程序重建原版备份。
    /// 只接受「未打补丁」或「可以安全剥离本工具补丁」的主程序；旧备份改名保留。
    /// </summary>
    public static string Rebaseline(string exe)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        RejectEnabledCustomTraits(current);
        byte[] baseBytes;
        var backup = Backup(exe);
        var effects = PersonalityEffectPatch.Read(current, out bool partialEffects);
        if (partialEffects)
            throw new InvalidDataException("个性效果补丁不完整，无法重建备份。");
        if (AllianceNativePatch.HasTraces(current) || ObserverSavePatch.HasTraces(current) || AbilityTooltipPatch.IsApplied(current) || effects != PersonalityEffects.None)
        {
            if (!File.Exists(backup) || TryMatch(current, File.ReadAllBytes(backup)) is null)
                throw new InvalidDataException("主程序补丁已启用，但缺少匹配的原版备份；已拒绝重建备份。");
            baseBytes = File.ReadAllBytes(backup);
        }
        else if (IsPristine(current))
        {
            baseBytes = current;
        }
        else
        {
            try
            {
                baseBytes = StripStrict(current);
            }
            catch (InvalidDataException)
            {
                throw new InvalidDataException("当前主程序既不是未打补丁状态，也无法安全剥离本工具补丁，已拒绝重建备份。");
            }
        }

        if (File.Exists(backup))
        {
            var previous = File.ReadAllBytes(backup);
            if (previous.SequenceEqual(baseBytes))
                return "当前主程序与备份一致，无需重建。";
            var archive = backup + ".previous-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            File.Move(backup, archive);
            using (var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(baseBytes);
                stream.Flush(true);
            }
            return "已按当前主程序重建备份；旧备份保留为 " + Path.GetFileName(archive);
        }

        using (var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write))
        {
            stream.Write(baseBytes);
            stream.Flush(true);
        }
        return "已按当前主程序创建原版备份。";
    }

    internal static string Describe(bool hook, bool yangping, bool heart = false, bool policy = false, bool gate = false, bool unitOnly = false, bool tooltip = false) =>
        SettingsMessages.Describe(hook, yangping, heart, policy, gate, unitOnly, tooltip);

    internal static FeatureState? TryMatch(byte[] current, byte[] original)
    {
        var effects = PersonalityEffectPatch.Read(current, out bool partial);
        if (partial) return null;
        bool supportsEffects = PersonalityEffectPatch.Supports(original);
        if (effects != PersonalityEffects.None && !supportsEffects) return null;
        bool repair = GatePatch.NeedsRepair(current);
        if (repair && !KnownLegacyBase(Convert.ToHexString(SHA256.HashData(original)))) return null;
        if (ObserverSavePatch.HasTraces(original) || AllianceNativePatch.HasTraces(original)) return null;
        bool alliance = AllianceNativePatch.Inspect(current) == true;
        if (AllianceNativePatch.HasTraces(current) && (!alliance || !AllianceNativePatch.Trusted(original, false))) return null;
        var prior = alliance ? AllianceNativePatch.Plan(current, false) : current;
        bool observer = ObserverSavePatch.IsApplied(current);
        if (ObserverSavePatch.HasTraces(current) && (!observer || !ObserverSavePatch.Supports(original))) return null;
        var match = FeatureInspection.TryMatchCore(PersonalityEffectPatch.Remove(prior, effects), original);
        return match is null ? null : match with
        {
            ObserverSave = observer, SupportsObserverSave = ObserverSavePatch.Supports(original),
            AllianceUpgrade = alliance && !AllianceNativePatch.IsCurrentFrontier(current),
            AllianceFrontierUpgrade = alliance && AllianceNativePatch.IsFrontierLegacy(current),
            AllianceRelocation = alliance && (AllianceNativePatch.IsHomecoming(current) || AllianceNativePatch.IsRelocated(current) || AllianceNativePatch.IsRecognized(current) || AllianceNativePatch.IsCompanions(current) || AllianceNativePatch.IsAwardNews(current) || AllianceNativePatch.IsStoryLegacy(current)),
            AllianceOptions = alliance ? AllianceNativePatch.ReadOptions(current) : new(),
            Alliance = alliance, SupportsAlliance = AllianceNativePatch.Trusted(original, false),
            Effects = effects, SupportsEffects = supportsEffects, NeedsGateRepair = repair,
            RepairSnapshot = repair ? Convert.ToHexString(SHA256.HashData(current)) + Convert.ToHexString(SHA256.HashData(original)) : null,
            DynamicBindings = PersonalityEffectPatch.HasMapping(current) ? ReadEffectLayout(current) : null,
            LegacyBattle = PersonalityEffectPatch.UsesLegacy(current, effects),
            TraitPeriodUpgrade = effects.HasFlag(PersonalityEffects.BattleTraits) && BattleTraitPatch.NeedsPeriod(current),
            TraitTextUpgrade = effects.HasFlag(PersonalityEffects.BattleTraits) && BattleTraitPatch.NeedsText(current)
        };
    }

    /// <summary>读取当前 EXE 的两个开关状态；无法识别时 Detail 说明原因。</summary>
    public static FeatureState InspectFeatures(string exe)
    {
        var current = Read(exe);
        var traits = CustomTraitsState(current);
        string backupPath = traits.HasValue ? exe + ".custom-traits-28-backup" : Backup(exe);
        string? Issue()
        {
            try
            {
                if (File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint))
                    return "主程序是链接文件，无法启用败军归途。";
                if (File.Exists(backupPath))
                {
                    if (File.GetAttributes(backupPath).HasFlag(FileAttributes.ReparsePoint))
                        return "原版备份是链接文件，无法核对。";
                    var backupIssue = AllianceNativePatch.CompatibilityIssue(File.ReadAllBytes(backupPath), traits.HasValue);
                    if (backupIssue != null) return "原版备份不兼容。" + backupIssue;
                    return AllianceNativePatch.Inspect(current) == true ? null
                        : AllianceNativePatch.CompatibilityIssue(current, traits.HasValue);
                }
                return AllianceNativePatch.HasTraces(current)
                    ? "缺少同一游戏版本的原版备份，无法核对已有归途开关。"
                    : AllianceNativePatch.CompatibilityIssue(current, traits.HasValue);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return "无法读取原版备份。" + error.Message;
            }
        }
        FeatureState WithAllianceStatus(FeatureState state)
        {
            if (state.SupportsAlliance && !File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint) &&
                (!File.Exists(backupPath) || !File.GetAttributes(backupPath).HasFlag(FileAttributes.ReparsePoint)))
                return state;
            return state with
            {
                SupportsAlliance = false,
                AllianceIssue = Issue() ?? (string.IsNullOrEmpty(state.Detail)
                    ? "当前主程序与原版备份无法重建出同一套开关。"
                    : state.Detail)
            };
        }
        if (traits == null)
        {
            var state = InspectEffectLayout(current, Backup(exe));
            return WithAllianceStatus(state.SupportsEffects ? state with { NativeEffects = PersonalityEffectPatch.Native(current) } : state);
        }
        try
        {
            var state = Inspect28(current);
            if (state.Effects == PersonalityEffects.None && !state.ObserverSave && !state.Alliance && !state.SupportsAlliance) return WithAllianceStatus(state);
            if (state.Effects == PersonalityEffects.None && !state.ObserverSave && !state.Alliance &&
                !File.Exists(backupPath))
                return WithAllianceStatus(state with { SupportsAlliance = AllianceNativePatch.Trusted(current, true) });
            // 不能仅凭效果标志向编辑器发布编号。确认专用备份仍能逐字节重建当前开关布局。
            string path = exe + ".custom-traits-28-backup";
            if (!File.Exists(path)) throw new InvalidDataException("已应用主程序功能，但缺少曲海 2.8 专用备份。");
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("专用备份是链接，无法确认个性绑定。");
            var backup = File.ReadAllBytes(path);
            _ = PlanCombination28(current, traits.Value, state.Gate, state.Tooltip, backup,
                EffectBindings.Empty, PersonalityEffects.None);
            return WithAllianceStatus(state with { SupportsAlliance = state.SupportsAlliance && AllianceNativePatch.Trusted(backup, true) });
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            var effects = PersonalityEffectPatch.Read(current, out bool partial);
            return WithAllianceStatus(new(false, false, false, false, false, "无法核对主程序开关。" + error.Message)
            {
                CustomTraits28 = traits, IncompleteEffects = partial || effects != PersonalityEffects.None
            });
        }
    }

    internal static byte[] PlanGateRepair(byte[] current, byte[] original)
    {
        if (TryMatch(current, original) is not { Gate: true, NeedsGateRepair: true } state)
            throw new InvalidDataException("主程序未匹配已知的关隘启动异常，已拒绝修复。");
        var target = GatePatch.FillGap(current);
        if (state.Tooltip)
        {
            // 和正常生成的顺序一致：先计算提示保护的 PE 校验和，再叠加个性补丁。
            var core = PersonalityEffectPatch.Remove(target, state.Effects);
            AbilityTooltipPatch.UpdateChecksum(core);
            int checksum = BinaryPrimitives.ReadInt32LittleEndian(target.AsSpan(0x3C)) + 24 + 0x40;
            core.AsSpan(checksum, 4).CopyTo(target.AsSpan(checksum));
        }
        if (TryMatch(target, original) != (state with { NeedsGateRepair = false, RepairSnapshot = null }))
            throw new InvalidDataException("修复后设置与原设置不一致，已取消操作。");
        return target;
    }

    internal static string RepairGate(string exe, FeatureState expected)
    {
        ThrowIfGameRunning(exe);
        var backup = Backup(exe);
        if (!expected.NeedsGateRepair || !File.Exists(backup) ||
            (File.GetAttributes(exe) | File.GetAttributes(backup)).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("未确认关隘修复目标或原版备份，请刷新状态。");
        using var held = new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] original = new byte[checked((int)held.Length)];
        held.ReadExactly(original);
        var current = Read(exe);
        if (TryMatch(current, original) != expected)
            throw new InvalidDataException("主程序或备份状态已变化，请刷新状态。");
        var target = PlanGateRepair(current, original);
        ThrowIfGameRunning(exe);
        // 使用提交回调，写后若发生外部变更，禁止用原版覆盖外来内容。
        Replace(exe, current, target, backup, () => { });
        return "关隘启动布局已修复，原有设置保持不变。";
    }

    private static void EnsureBackup(string backup, byte[] original)
    {
        if (File.Exists(backup)) return;
        using var stream = new FileStream(backup, FileMode.CreateNew, FileAccess.Write);
        stream.Write(original);
        stream.Flush(true);
    }

    private static string SaveMessage(bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip,
        PersonalityEffects effects, string prefix, string backup) =>
        SettingsMessages.SaveMessage(hook, yangping, heart, policy, gate, tooltip, effects, prefix, backup);

    /// <summary>
    /// 按开关从唯一原版备份重新组合 EXE 并写入。
    /// hook = 战绩监控；yangping = 梓潼屯兵修复；heart = 随机内心；policy = 施政优化；gate = 关隘地区化程序。
    /// 所有改动都从同一份原版备份重新生成，因此不会叠加历史补丁。
    /// </summary>
    public static string Save(string exe, bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip = false,
        PersonalityEffects? effects = null, bool? observerSave = null) =>
        SaveChecked(exe, hook, yangping, heart, policy, gate, tooltip, effects, null, observerSave: observerSave);

    internal static string SaveChecked(string exe, bool hook, bool yangping, bool heart, bool policy, bool gate,
        bool tooltip, PersonalityEffects? effects, Func<byte[], byte[], byte[], Action, Action>? prepare,
        EffectBindings? bindings = null, EffectBindings? expected = null,
        bool? observerSave = null, FeatureState? previous = null, bool? alliance = null, AllianceOptions? allianceOptions = null)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        var backup = Backup(exe);
        var traits28 = CustomTraitsState(current);
        bool observer = observerSave ?? ObserverSavePatch.IsApplied(current);
        bool dispatch = alliance ?? AllianceNativePatch.Inspect(current) == true;
        bool checkAlliance = dispatch || previous?.Alliance == true || AllianceNativePatch.HasTraces(current);
        if (checkAlliance)
        {
            if (traits28.HasValue && (hook || yangping || heart || policy) ||
                File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint) ||
                !traits28.HasValue && File.Exists(backup) && File.GetAttributes(backup).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("败军归途不支持此主程序布局或链接文件。");
            var state = InspectFeatures(exe);
            if (!state.SupportsAlliance || previous != null && previous != state ||
                !current.AsSpan().SequenceEqual(Read(exe)))
                throw new InvalidDataException("请核对败军归途开关、游戏版本和原版备份。");
            allianceOptions ??= state.AllianceOptions;
        }
        if (traits28.HasValue && (observer || ObserverSavePatch.HasTraces(current)) &&
            (hook || yangping || heart || policy))
            throw new InvalidDataException("曲海 2.8 自动操控保存不能通过旧版主程序布局写入。");
        if (observer || ObserverSavePatch.HasTraces(current) || previous?.ObserverSave == true)
        {
            if (File.GetAttributes(exe).HasFlag(FileAttributes.ReparsePoint) ||
                !traits28.HasValue && File.Exists(backup) && File.GetAttributes(backup).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("自动操控保存不支持链接程序或备份。");
            var state = InspectFeatures(exe);
            if (!state.SupportsObserverSave || previous != null && previous != state ||
                !current.AsSpan().SequenceEqual(Read(exe)))
                throw new InvalidDataException("请核对曲海 2.7 或 2.8 简中主程序、开关状态和对应的备份。");
        }
        if (traits28 is bool traits && !hook && !yangping && !heart && !policy)
        {
            var state = Inspect28(current);
            if (expected != null && expected != state.Bindings)
                throw new InvalidDataException("个性绑定已变化，请重新读取。");
            var flags = effects ?? state.Effects;
            bindings ??= (flags & ~PersonalityEffects.CustomOfficerSelection) == (state.Effects & ~PersonalityEffects.CustomOfficerSelection)
                ? state.Bindings : SettingsMessages.Bindings(flags);
            return SaveCombination28(exe, state, traits, gate, tooltip, bindings: bindings, effects: flags, prepare: prepare, observerSave: observer, alliance: alliance, allianceOptions: allianceOptions);
        }
        RejectEnabledCustomTraits(current);
        var currentEffects = PersonalityEffectPatch.Read(current, out bool partialEffects);
        if (partialEffects) throw new InvalidDataException("个性效果补丁不完整，无法继续保存。");
        var requestedEffects = effects ?? currentEffects;
        var actual = PersonalityEffectPatch.HasMapping(current) ? ReadEffectLayout(current) : SettingsMessages.Bindings(currentEffects);
        if (expected != null && expected != actual) throw new InvalidDataException("个性绑定已变化，请重新读取。");
        if (bindings == null && actual != SettingsMessages.Bindings(currentEffects) &&
            (requestedEffects & ~PersonalityEffects.CustomOfficerSelection) != (currentEffects & ~PersonalityEffects.CustomOfficerSelection))
            throw new InvalidDataException("请通过个性效果面板修改动态绑定。");
        bindings ??= actual != SettingsMessages.Bindings(currentEffects) ? actual : SettingsMessages.Bindings(requestedEffects);
        if (SettingsMessages.Flags(bindings, requestedEffects.HasFlag(PersonalityEffects.CustomOfficerSelection)) != requestedEffects)
            throw new InvalidDataException("个性绑定与开关不一致。");
        var original = ResolveOriginal(current, backup, currentEffects, requestedEffects);
        if ((observer || ObserverSavePatch.HasTraces(current)) &&
            (!ObserverSavePatch.Supports(original) || !current.AsSpan().SequenceEqual(original) && TryMatch(current, original) == null))
            throw new InvalidDataException("自动操控保存的原版备份不匹配。");
        if (checkAlliance && (!AllianceNativePatch.Trusted(original, false) || TryMatch(current, original) == null))
            throw new InvalidDataException("败军归途的原版备份不匹配，未覆盖当前主程序。");
        bool keepOld = alliance == null && dispatch && !AllianceNativePatch.IsCurrentFrontier(current);
        var target = PlanChange(original, requestedEffects, hook, yangping, heart, policy, gate, tooltip, bindings, observer, dispatch && !keepOld, allianceOptions);
        if (keepOld)
        {
            target = AllianceNativePatch.IsFrontierLegacy(current)
                ? AllianceNativePatch.PlanFrontierLegacy(target, true, allianceOptions)
                : AllianceNativePatch.IsStoryLegacy(current)
                ? AllianceNativePatch.PlanStory(target, true, allianceOptions)
                : AllianceNativePatch.IsAwardNews(current)
                ? AllianceNativePatch.PlanAwardNews(target, true, allianceOptions)
                : AllianceNativePatch.IsCompanions(current)
                ? AllianceNativePatch.PlanCompanions(target, true, allianceOptions)
                : AllianceNativePatch.IsRecognized(current)
                ? AllianceNativePatch.PlanRecognized(target, true, allianceOptions)
                : AllianceNativePatch.IsRelocated(current)
                ? AllianceNativePatch.PlanRelocated(target, true, allianceOptions)
                : AllianceNativePatch.IsHomecoming(current)
                ? AllianceNativePatch.PlanHomecoming(target, true, allianceOptions)
                : AllianceNativePatch.IsSettlement(current)
                ? AllianceNativePatch.PlanSettlement(target, true, allianceOptions)
                : AllianceNativePatch.PlanLegacy(target, true, allianceOptions);
            VerifyPlan(target, original, requestedEffects, hook, yangping, heart, policy, gate, tooltip, bindings, observer, true, allianceOptions);
        }
        void Restore() => Replace(exe, target, current, backup, () => { });
        var committed = prepare?.Invoke(current, original, target, Restore);
        // 写后出现外部更改时保留现场，不能以原版覆盖刚写入的其他开关。
        if (checkAlliance) committed ??= static () => { };
        EnsureBackup(backup, original);
        bool observerChanged = checkAlliance || observer || previous?.ObserverSave == true || ObserverSavePatch.HasTraces(current);
        if (observerChanged) ThrowIfGameRunning(exe);
        if ((prepare != null || observerChanged) && !File.ReadAllBytes(backup).SequenceEqual(original))
            throw new IOException("原版备份已变化，已取消保存。");
        if (!current.SequenceEqual(target)) Replace(exe, current, target, backup, committed);
        return SettingsMessages.SaveMessage(hook, yangping, heart, policy, gate, tooltip, bindings,
            requestedEffects.HasFlag(PersonalityEffects.CustomOfficerSelection), "", backup);
    }

    private static byte[] ResolveOriginal(byte[] current, string backup, PersonalityEffects currentEffects,
        PersonalityEffects requestedEffects)
    {
        byte[] original;
        if (File.Exists(backup))
        {
            original = File.ReadAllBytes(backup);
            RejectEnabledCustomTraits(original);
            if ((CustomTraitsState(current) == false || CustomTraitsState(original) == false)
                && !current.AsSpan().SequenceEqual(original) && TryMatch(current, original) is null)
                throw new InvalidDataException("曲海 2.8 主程序与原版备份不匹配，已拒绝覆盖。");
            if (GatePatch.IsApplied(current) && TryMatch(current, original) is null)
                throw new InvalidDataException("关隘主程序与原版备份不匹配，已拒绝覆盖。");
            if ((currentEffects != PersonalityEffects.None || requestedEffects != PersonalityEffects.None)
                && TryMatch(current, original)?.SupportsEffects != true)
                throw new InvalidDataException("主程序和备份的个性效果入口不匹配，请重新检查来源。");
            if (AbilityTooltipPatch.IsApplied(current) && TryMatch(current, original) is null)
                throw new InvalidDataException("战法提示保护与原版备份不匹配，已拒绝覆盖。");
        }
        else return RecoverOriginal(current, currentEffects);
        return original;
    }

    private static byte[] RecoverOriginal(byte[] current, PersonalityEffects currentEffects)
    {
        byte[] original;
        if (currentEffects != PersonalityEffects.None)
        {
            throw new InvalidDataException("检测到个性效果补丁，但缺少原版备份。");
        }
        else if (AbilityTooltipPatch.IsApplied(current))
        {
            throw new InvalidDataException("检测到战法提示保护，但没有原版备份；请先恢复备份后再保存。");
        }
        else if (IsPristine(current))
        {
            original = current;
        }
        else if (GatePatch.IsApplied(current))
        {
            throw new InvalidDataException("检测到关隘地区化程序补丁，但没有原版备份；请先改用原版 EXE 或恢复备份后再保存。");
        }
        else if (PolicyPatch.IsApplied(current) || PolicyPatch.IsLegacyApplied(current))
        {
            throw new InvalidDataException("检测到施政优化补丁，但没有原版备份；请先改用原版 EXE 或恢复备份后再保存。");
        }
        else if (HeartPatch.IsApplied(current))
        {
            throw new InvalidDataException("检测到随机内心补丁，但没有原版备份；请先改用原版 EXE 或恢复备份后再保存。");
        }
        else if (YangpingPatch.IsApplied(current))
        {
            throw new InvalidDataException("检测到梓潼屯兵修复，但没有原版备份；请先改用原版 EXE 或恢复备份后再保存。");
        }
        else
        {
            try
            {
                original = StripStrict(current);
            }
            catch (InvalidDataException)
            {
                throw new InvalidDataException("当前 EXE 与已验证的曲海 2.7/2.8 结构不匹配（钩子点或原始指令不同），无法无损还原；请改用游戏主程序。");
            }
        }

        return original;
    }

    internal static byte[] PlanChange(byte[] original, PersonalityEffects requestedEffects, bool hook,
        bool yangping, bool heart, bool policy, bool gate, bool tooltip, EffectBindings bindings, bool observer, bool alliance = false,
        AllianceOptions? allianceOptions = null)
    {
        if (alliance && !AllianceNativePatch.Trusted(original, false))
            throw new InvalidDataException("无法确认曲海 2.7 败军归途原版来源。");
        if (requestedEffects != PersonalityEffects.None && !PersonalityEffectPatch.Supports(original))
            throw new InvalidDataException("个性效果入口或存放位置已被占用，未修改主程序。");
        if (requestedEffects != PersonalityEffects.None && PersonalityEffectPatch.Conflicts(PersonalityEffectPatch.Native(original), bindings))
            throw new InvalidDataException("所选效果或编号已被主程序内置效果占用。");
        var target = original;
        if (hook) target = ApplyBoth(target);
        if (yangping) target = YangpingPatch.Apply(target);
        if (policy) target = PolicyPatch.Apply(target);
        if (gate) target = GatePatch.Apply(target);
        if (heart) target = HeartPatch.Apply(target);
        if (tooltip) target = AbilityTooltipPatch.Apply(target);
        if (observer) target = ObserverSavePatch.Apply(target);
        target = bindings == SettingsMessages.Bindings(requestedEffects)
            ? PersonalityEffectPatch.Apply(target, requestedEffects)
            : ApplyEffectLayout(target, bindings, requestedEffects.HasFlag(PersonalityEffects.CustomOfficerSelection));

        if (alliance)
        {
            allianceOptions = (allianceOptions ?? new()).AsHomecoming();
            target = AllianceNativePatch.Plan(target, true, allianceOptions);
        }
        return VerifyPlan(target, original, requestedEffects, hook, yangping, heart, policy, gate, tooltip, bindings, observer, alliance, allianceOptions);
    }

    private static byte[] VerifyPlan(byte[] target, byte[] original, PersonalityEffects requestedEffects,
        bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip, EffectBindings bindings, bool observer, bool alliance,
        AllianceOptions? allianceOptions)
    {
        var verified = TryMatch(target, original);
        if (verified is null || verified.Alliance != alliance || alliance && verified.AllianceOptions != (allianceOptions ?? new AllianceOptions()) ||
            verified.ObserverSave != observer || verified.Hook != hook || verified.Yangping != yangping
            || verified.Heart != heart || verified.Policy != policy || verified.Gate != gate || verified.Tooltip != tooltip
            || verified.Effects != requestedEffects || verified.Bindings != bindings)
            throw new InvalidDataException("生成的补丁组合未通过状态回读校验，未写入 EXE。请保留当前文件和备份并报告此错误。");
        return target;
    }
}
