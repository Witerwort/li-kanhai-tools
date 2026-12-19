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
    private static int Offset(byte[] data, int rva, int count)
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

    private static void Replace(string exe, byte[] expected, byte[] replacement, string backup)
    {
        var temp = exe + ".kanhai-" + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, replacement);
            if (!File.ReadAllBytes(exe).SequenceEqual(expected)) throw new IOException("EXE 在切换期间发生变化，已取消。");
            File.Replace(temp, exe, null);
            if (!File.ReadAllBytes(exe).SequenceEqual(replacement))
            {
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
        bool Tooltip = false, PersonalityEffects Effects = PersonalityEffects.None, bool SupportsEffects = false);

    public static string BackupPath(string exe) => Backup(exe);

    /// <summary>
    /// 用外部启动器（如曲海启动器）更新过主程序后，以当前主程序重建原版备份。
    /// 只接受「未打补丁」或「可以安全剥离本工具补丁」的主程序；旧备份改名保留。
    /// </summary>
    public static string Rebaseline(string exe)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        byte[] baseBytes;
        var backup = Backup(exe);
        var effects = PersonalityEffectPatch.Read(current, out bool partialEffects);
        if (partialEffects)
            throw new InvalidDataException("个性效果补丁不完整，无法重建备份。");
        if (AbilityTooltipPatch.IsApplied(current) || effects != PersonalityEffects.None)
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
        var match = FeatureInspection.TryMatchCore(PersonalityEffectPatch.Remove(current, effects), original);
        return match is null ? null : match with { Effects = effects, SupportsEffects = supportsEffects };
    }

    /// <summary>读取当前 EXE 的两个开关状态；无法识别时 Detail 说明原因。</summary>
    public static FeatureState InspectFeatures(string exe)
    {
        var current = Read(exe);
        var backup = Backup(exe);
        var effects = PersonalityEffectPatch.Read(current, out bool partialEffects);
        return FeatureInspection.InspectFeatures(current, backup, effects, partialEffects);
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
        PersonalityEffects? effects = null)
    {
        ThrowIfGameRunning(exe);
        var current = Read(exe);
        var backup = Backup(exe);
        var currentEffects = PersonalityEffectPatch.Read(current, out bool partialEffects);
        if (partialEffects) throw new InvalidDataException("个性效果补丁不完整，无法继续保存。");
        var requestedEffects = effects ?? currentEffects;
        var original = ResolveOriginal(current, backup, currentEffects, requestedEffects);
        var target = PlanChange(original, requestedEffects, hook, yangping, heart, policy, gate, tooltip);
        return CommitPlan(exe, backup, current, original, target, requestedEffects, hook, yangping, heart, policy, gate, tooltip);
    }

    private static byte[] ResolveOriginal(byte[] current, string backup, PersonalityEffects currentEffects,
        PersonalityEffects requestedEffects)
    {
        byte[] original;
        if (File.Exists(backup))
        {
            original = File.ReadAllBytes(backup);
            if ((currentEffects != PersonalityEffects.None || requestedEffects != PersonalityEffects.None)
                && TryMatch(current, original)?.SupportsEffects != true)
                throw new InvalidDataException("当前主程序和备份未通过曲海 2.7 个性效果兼容检查。");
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

    private static byte[] PlanChange(byte[] original, PersonalityEffects requestedEffects, bool hook,
        bool yangping, bool heart, bool policy, bool gate, bool tooltip)
    {
        if (requestedEffects != PersonalityEffects.None && !PersonalityEffectPatch.Supports(original))
            throw new InvalidDataException("个性效果开关只支持已核对的曲海 2.7 简中主程序。");
        var target = original;
        if (hook) target = ApplyBoth(target);
        if (yangping) target = YangpingPatch.Apply(target);
        if (policy) target = PolicyPatch.Apply(target);
        if (gate) target = GatePatch.Apply(target);
        if (heart) target = HeartPatch.Apply(target);
        if (tooltip) target = AbilityTooltipPatch.Apply(target);
        target = PersonalityEffectPatch.Apply(target, requestedEffects);

        return VerifyPlan(target, original, requestedEffects, hook, yangping, heart, policy, gate, tooltip);
    }

    private static byte[] VerifyPlan(byte[] target, byte[] original, PersonalityEffects requestedEffects,
        bool hook, bool yangping, bool heart, bool policy, bool gate, bool tooltip)
    {
        var verified = TryMatch(target, original);
        if (verified is null || verified.Hook != hook || verified.Yangping != yangping
            || verified.Heart != heart || verified.Policy != policy || verified.Gate != gate || verified.Tooltip != tooltip
            || verified.Effects != requestedEffects)
            throw new InvalidDataException("生成的补丁组合未通过状态回读校验，未写入 EXE。请保留当前文件和备份并报告此错误。");
        return target;
    }

    private static string CommitPlan(string exe, string backup, byte[] current, byte[] original,
        byte[] target, PersonalityEffects requestedEffects, bool hook, bool yangping, bool heart, bool policy,
        bool gate, bool tooltip)
    {
        EnsureBackup(backup, original);
        if (current.SequenceEqual(target)) return SaveMessage(hook, yangping, heart, policy, gate, tooltip, requestedEffects, "", backup);
        Replace(exe, current, target, backup);
        return SaveMessage(hook, yangping, heart, policy, gate, tooltip, requestedEffects, "", backup);
    }
}








