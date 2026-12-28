using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools;

/// <summary>
/// 战绩、施政、随机内心和梓潼修复共用的 version.dll 部署/配置。
/// DLL 内部通过 kanhai-policy.json 读取四项开关和31项权重。
/// </summary>
internal static class VersionDllService
{
    private const string FileName = "version.dll";
    private const string BackupName = "version.dll.kanhai-backup";
    private const string CompanionName = "kanhai_version_original.dll";
    private const string BattleIniName = "battle-phase.ini";
    private const string BattleSection = "BattlePhase";
    private static readonly HashSet<string> LegacyBattleDllHashes = new(StringComparer.Ordinal)
    {
        "E64023000ADD911F5C9F4247CD28120DC10E8A5D96162AE7FC44637AB0669CFB",
        "67DF4C81D89C3FB7E8E75CA15E069B98208099C1623D467F803CB129DD368F3D",
        "34B1A976ED035E5F6421D16797FE0C4FB51506021A916926FDE8605362AB2F99",
        "B9A2832A04CACBB2662773D2966D62A4F13166E4DA39FAB34D4618C4E6A03F3D",
        "A0C6B7955833D724CB13BD584FC5DACF60CFE7BFCA26D0FA9D39D3907ED501FA",
        "A3B06E4C2F4D4546F42AEB47167D4B0D241E42BFDFDD61A20E0235F241EAFAAD",
        "29EB7EB2F50514AB30FC4C79601A439713010F20763DDD0D2CC7B4F58A6B95D0",
        "55D2D51345226B20E4A880B672BB9C60B07673B7D36BDA334DF3BDE0CA4FD8FE",
        "D809E4108BCEC86FE9BA81D30C59027D861FF58C69D9C37685E38B33BEC65279"
    };
    private const string Core126Hash = "E5EB0AC1D7027AC06605605AB0AC0B654B028C33A6ECFCD1A04886F798A6896B";
    private const string InitialCore127Hash = "58DA9CA7042E67DCB5716CCE31AF9635A7AEE28D704EB18A59169D746936F4B1";
    private const string PreviousCoreHash = "3B93E729703FF43A7CC3AB34589AE2E0B82E85308DB76F1787790CBD0FF939E8";
    private const string PreviousGarrisonCoreHash = "A271BCC8BED031E6C1D3DDBFBC6AA1CB1156426A006E1668628167AB30B46AB8";
    private const string CoreBeforeCityShuffleHash = "F95C7F4A5ABD663E117AD96C27F4731BDF41DF8EE57771709B7825E52AD55E42";
    private const string PreviousCityShuffleHudCoreHash = "72C6398552D49009A88672FA8270FB57904CB4078C0676C8E45B0928844662AB";
    private const string PreviousCityShuffleNativeButtonCoreHash = "51DD1540E924491B67C50574E8268D53DFD38D8CF8B7411392BC80F118D3AE2C";
    private const string PreviousCityShuffleMapColorCoreHash = "FDF3B02F02466AAE6C9D55970EAFF3CA2531680A57E2FA70C3CB3106B0DA5F93";
    private const string PreviousCityShuffleMapPreviewCoreHash = "94A21E587A6E1294BA778D96129CFE2CDAAA7AD568A330EBE03BC5902A56188A";
    private const string PreviousCityShuffleGateCoreHash = "CC10084F6D5EB30778206DC6831A1E6B2E9D93A1B21F3254992E319E036D73B1";
    private const string PreviousCityShuffleStockEntryCoreHash = "39A397218094C64125B4620104AE0B2FA29FB5B4FE8952AE686C58105902E483";
    private const string PreviousCityShuffleStockShelfCoreHash = "6633DA77DFC0C0E10A29DF4790B1BF297444ECEBC8548326C79E1175B70305C4";
    private const string PreviousCityShuffleLivePreviewCoreHash = "295F44ACEFCE282BA7CE32894C2591B3C695ECD51C9A9AC236F1A290B7D012AA";
    private const string PreviousCityShuffleMapLockCoreHash = "83821DB351BD22097840E34848983ABB1C2E3DBD4F42EDBD7C520C99616AA919";
    private const string PreviousCityShuffleSolidLockCoreHash = "DF5784654A2ED2645DE583D6C02F2584DAE3D639D7F9259A5122F21C6777E865";
    private const string PreviousCityShufflePillPanelCoreHash = "E680CC9B944B0F3C269065BC157DEF2F1B874A34FCEFF4F90A879C86D5BA0756";
    private const string PreviousCityShuffleInit8PanelCoreHash = "363C69111162BEC61870DA4FC96ED2C935C7B19F416BBA050AE5BEF536891BD3";
    private const string PreviousCityShuffleDarkGoldPrimitivesCoreHash = "F4AE1993119449B88F3BC012B92172953D8AE6275114BBA2C54AA8532932611A";
    private const string PreviousCityShufflePrimitiveCoreHash = "F2FD6CA33C3C655AAEEB61001BC4AD2751B427E25D536A805F8462F96505D02D";
    private const string InitialCityShuffleCoreHash = "B3EE0C614828BD2D8FC55AA60F5722E6D72AB3CBB9A7E17C496DB544D66CFF60";
    private const string ConfigName = "kanhai-policy.json";

    public static readonly IReadOnlyDictionary<int, int> DefaultWeights = new Dictionary<int, int>
    {
        [1] = 10, [2] = 10, [3] = 5, [4] = 5, [5] = 8, [6] = 8, [7] = 5, [8] = 8,
        [9] = 6, [10] = 10, [11] = 7, [12] = 7, [13] = 5, [14] = 3,
        [19] = 8, [20] = 6, [21] = 7, [22] = 7, [23] = 2, [24] = 6,
        [28] = 10, [29] = 8, [30] = 3, [31] = 7, [32] = 8,
        [37] = 6, [38] = 3, [39] = 5, [40] = 5, [41] = 2, [42] = 6, [43] = 6
    };

    private static string AssetPath => Path.Combine(AppContext.BaseDirectory, "version-dll-assets", FileName);
    private static string BattleAssetPath => Path.Combine(AppContext.BaseDirectory, "version-dll-assets", "speed-battle.dll");
    private static string BattleIniPath(string root) => Path.GetFullPath(Path.Combine(root, BattleIniName));
    private static string TargetPath(string root) => Path.Combine(root, FileName);
    private static string BackupPath(string root) => Path.Combine(root, BackupName);
    private static string ConfigPath(string root) => Path.Combine(root, ConfigName);

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static bool IsManagedDll(string hash, string? assetDirectory = null) =>
        FileMatches(assetDirectory is null ? AssetPath : Path.Combine(assetDirectory, FileName), hash) ||
        FileMatches(assetDirectory is null ? BattleAssetPath : Path.Combine(assetDirectory, "speed-battle.dll"), hash) ||
        IsPreviousCore(hash) || LegacyBattleDllHashes.Contains(hash);

    private static bool FileMatches(string path, string hash) => File.Exists(path) && Hash(path) == hash;

    private static bool IsPreviousCore(string hash) =>
        hash == PreviousCoreHash || hash == PreviousGarrisonCoreHash || hash == CoreBeforeCityShuffleHash ||
        hash == InitialCityShuffleCoreHash || hash == PreviousCityShuffleHudCoreHash ||
        hash == PreviousCityShufflePrimitiveCoreHash || hash == PreviousCityShuffleNativeButtonCoreHash ||
        hash == PreviousCityShuffleMapColorCoreHash || hash == PreviousCityShuffleMapPreviewCoreHash ||
        hash == PreviousCityShuffleGateCoreHash || hash == PreviousCityShuffleStockEntryCoreHash ||
        hash == PreviousCityShuffleStockShelfCoreHash || hash == PreviousCityShuffleLivePreviewCoreHash ||
        hash == PreviousCityShuffleMapLockCoreHash || hash == PreviousCityShuffleSolidLockCoreHash ||
        hash == PreviousCityShufflePillPanelCoreHash ||
        hash == PreviousCityShuffleInit8PanelCoreHash || hash == PreviousCityShuffleDarkGoldPrimitivesCoreHash ||
        hash == Core126Hash || hash == InitialCore127Hash;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetPrivateProfileIntW(string section, string key, int fallback, string path);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WritePrivateProfileStringW(string section, string key, string value, string path);

    public static bool IsSpeedFourEnabled(string root) => GetPrivateProfileIntW(BattleSection, "Speed4", 0, BattleIniPath(root)) == 1;
    public static bool IsDamageRepairEnabled(string root) => GetPrivateProfileIntW(BattleSection, "Retry", 0, BattleIniPath(root)) == 1;

    public static string? GetBattleFeatureIssue(string exe) =>
        !File.Exists(exe) ? "请先选择游戏主程序。" :
        !File.Exists(BattleAssetPath) ? "缺少 speed-battle.dll。请完整解压工具包后覆盖安装。" : null;

    private static void WriteBattleFlags(string root, bool speedFour, bool damageRepair)
    {
        var path = BattleIniPath(root);
        if (!speedFour && !damageRepair && !File.Exists(path)) return;
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (File.Exists(path)) File.Copy(path, temp);
            if (!WritePrivateProfileStringW(BattleSection, "Speed4", speedFour ? "1" : "0", temp)
                || !WritePrivateProfileStringW(BattleSection, "Retry", damageRepair ? "1" : "0", temp))
                throw new IOException("无法保存四档速度和伤害修复配置。");
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static bool IsInstalled(string root)
    {
        try
        {
            var target = TargetPath(root);
            return File.Exists(target) && IsManagedDll(Hash(target));
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public static bool IsLegacyFile(string root)
    {
        try
        {
            var target = TargetPath(root);
            return File.Exists(target) && File.Exists(AssetPath) && !IsManagedDll(Hash(target));
        }
        catch (IOException) { return true; }
        catch (UnauthorizedAccessException) { return true; }
    }

    public static bool IsPolicyEnabled(string root)
    {
        try
        {
            var config = ReadConfig(root);
            return config is null ? IsInstalled(root) : config["enabled"]?.GetValue<bool>() == true;
        }
        catch (Exception) { return false; }
    }

    public static bool IsMonitorEnabled(string root)
    {
        try
        {
            var config = ReadConfig(root);
            return config is null ? IsInstalled(root) : config["battleMonitor"]?.GetValue<bool>() == true;
        }
        catch (Exception) { return false; }
    }

    public static Dictionary<int, int> LoadWeights(string root)
    {
        var result = DefaultWeights.ToDictionary(pair => pair.Key, pair => pair.Value);
        try
        {
            var config = ReadConfig(root);
            if (config?["effectWeights"] is not JsonObject weights) return result;
            foreach (var pair in weights)
            {
                if (!pair.Key.StartsWith('E')) continue;
                if (!int.TryParse(pair.Key[1..], out var id)) continue;
                if (pair.Value is not JsonValue value || !value.TryGetValue<int>(out var weight)) continue;
                if (weight is >= 0 and <= 100) result[id] = weight;
            }
        }
        catch (Exception) { }
        return result;
    }

    public static bool IsBattlefieldEnabled(string root) => ReadFlag(root, "battlefieldAI");
    public static bool IsGateGarrisonEnabled(string root) => ReadFlag(root, "gateGarrison");
    public static bool IsCustomSuccessionEnabled(string root) => ReadFlag(root, "customSuccession");
    public static bool IsMufuEnabled(string root) => ReadFlag(root, "mufu");
    public static bool IsHeartEnabled(string root) => ReadFlag(root, "randomHeart");
    public static bool HasSavedHearts(string root)
    {
        // Search the actual Profile only, not sibling test installations or backups.
        string profile = Path.Combine(root, "Profile");
        if (!Directory.Exists(profile)) return false;
        try
        {
            Span<byte> header = stackalloc byte[16];
            foreach (string path in Directory.EnumerateFiles(profile, "editdataexSC.s14", SearchOption.AllDirectories))
            {
                using var stream = File.OpenRead(path);
                const int prefixLength = 150 * 1153;
                if (stream.Length < prefixLength + 20) continue;
                stream.Position = prefixLength;
                stream.ReadExactly(header);
                if (!header[..8].SequenceEqual(new byte[] { 75, 72, 72, 69, 65, 82, 84, 1 })) continue;
                int schema = header[8] | header[9] << 8;
                int count = header[10] | header[11] << 8;
                if (schema == 1 && count <= 150 && stream.Length == prefixLength + 20 + count * 8) return true;
            }
            return false;
        }
        catch (IOException) { return true; } // Retain the data reader if inspection is uncertain.
        catch (UnauthorizedAccessException) { return true; }
    }
    public static bool IsYangpingEnabled(string root) => ReadFlag(root, "yangpingFix");
    public static bool IsFakeNewsEnabled(string root) => ReadFlag(root, "fakeNewsCurve");
    public static readonly int[] DefaultFakeNewsPoints = [1,10,25,45,60,70];
    public static int[] LoadFakeNewsPoints(string root)
    {
        try
        {
            if (ReadConfig(root)?["fakeNewsPoints"] is JsonArray array && array.Count == 6)
            {
                var values = array.Select(x => x!.GetValue<int>()).ToArray();
                if (values.All(x => x is >= 1 and <= 100)) return values;
            }
        }
        catch (Exception) { }
        return (int[])DefaultFakeNewsPoints.Clone();
    }
    private static bool ReadFlag(string root, string name)
    {
        try { return ReadConfig(root)?[name]?.GetValue<bool>() == true; }
        catch (Exception) { return false; }
    }

    public static void Set(string root, bool monitor, bool policy, IReadOnlyDictionary<int, int>? weights = null,
        bool randomHeart = false, bool yangpingFix = false, bool fakeNewsCurve = false, int[]? fakeNewsPoints = null, bool mufu = false, bool customSuccession = false,
        bool speedFour = false, bool damageRepair = false, bool gateGarrison = false, bool battlefieldAI = false,
        bool? cityShuffleRuntime = null, string? assetDirectory = null)
    {
        bool needsBattleDll = speedFour || damageRepair;
        string coreAsset = assetDirectory is null ? AssetPath : Path.Combine(assetDirectory, FileName);
        string battleAsset = assetDirectory is null ? BattleAssetPath : Path.Combine(assetDirectory, "speed-battle.dll");
        string asset = needsBattleDll ? battleAsset : coreAsset;
        var target = TargetPath(root);
        var backup = BackupPath(root);
        fakeNewsPoints ??= LoadFakeNewsPoints(root);
        ValidateCurve(fakeNewsPoints);
        bool keepHeartStorage = HasSavedHearts(root);
        bool cityShuffle = cityShuffleRuntime ?? IsCityShuffleEnabled(root);
        bool useCore = monitor || policy || randomHeart || yangpingFix || fakeNewsCurve || cityShuffle
            || keepHeartStorage || mufu || customSuccession || gateGarrison || battlefieldAI || needsBattleDll;
        if (useCore)
        {
            if (cityShuffleRuntime.HasValue)
            {
                if (File.Exists(ConfigPath(root)) && ReadConfig(root) is null)
                    throw new InvalidDataException("运行组件配置必须为 JSON 对象，已保留原文件。");
                if (File.Exists(target) && File.Exists(backup) && !IsManagedDll(Hash(target), assetDirectory))
                    throw new IOException("游戏目录已有其他运行组件及原始备份，已保留原文件。");
                if (cityShuffle && (!File.Exists(coreAsset) ||
                    File.ReadAllBytes(coreAsset).AsSpan().IndexOf(Encoding.Unicode.GetBytes("Local\\KanhaiCityShuffle.v1.")) < 0))
                    throw new InvalidDataException("安装包内的原生运行组件不支持随机换城。");
            }
            InstallComponents(root, asset, target, backup, needsBattleDll, battlefieldAI || cityShuffle, assetDirectory);
            if (cityShuffleRuntime == true &&
                (!FileMatches(target, Hash(asset)) ||
                 needsBattleDll && !FileMatches(Path.Combine(root, CompanionName), Hash(coreAsset))))
                throw new IOException("随机换城运行组件回读与安装包不符。");
            WriteConfig(root, monitor, policy, weights ?? LoadWeights(root), randomHeart, yangpingFix, fakeNewsCurve, fakeNewsPoints, mufu, customSuccession, gateGarrison, battlefieldAI, cityShuffleRuntime);
            WriteBattleFlags(root, speedFour, damageRepair);
            return;
        }

        if (cityShuffleRuntime.HasValue && File.Exists(ConfigPath(root)) && ReadConfig(root) is null)
            throw new InvalidDataException("运行组件配置必须为 JSON 对象，已保留原文件。");
        RestoreManagedDll(target, backup, assetDirectory);
        WriteBattleFlags(root, false, false);
        WriteConfig(root, false, false, weights ?? LoadWeights(root), false, false, false, fakeNewsPoints, false, false, false, false, cityShuffleRuntime);
    }

    internal static bool IsCityShuffleEnabled(string root) => ReadFlag(root, "cityShuffleRuntime");

    internal static Action ApplyComponentTransaction(string root, Action apply)
    {
        string[] paths = [BackupPath(root), Path.Combine(root, CompanionName), TargetPath(root),
            BattleIniPath(root), ConfigPath(root)];
        var before = paths.Select(Read).ToArray();
        try
        {
            apply();
        }
        catch (Exception error)
        {
            try { Restore(paths.Select(Read).ToArray()); }
            catch (Exception rollback) { throw new IOException("组件应用失败，部分原文件未能恢复。", new AggregateException(error, rollback)); }
            throw;
        }
        var after = paths.Select(Read).ToArray();
        return () => Restore(after);

        void Restore(byte[]?[] expected)
        {
            List<Exception> errors = [];
            for (int index = paths.Length - 1; index >= 0; --index)
            {
                byte[]? saved = before[index], written = expected[index];
                if (Same(saved, written))
                    continue;
                string path = paths[index];
                try
                {
                    if (!Same(Read(path), written))
                        throw new IOException($"组件已在保存后被修改，保留当前文件。{path}");
                    if (written is null)
                        SharedDataTransaction.CreateBackup(path, saved!);
                    else if (saved is null)
                        File.Delete(path);
                    else
                        SharedDataTransaction.Commit([new(path, written, saved)], "已恢复组件。", true);
                }
                catch (Exception error) { errors.Add(error); }
            }
            if (errors.Count != 0)
                throw new AggregateException(errors);
        }

        static byte[]? Read(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
        }

        static bool Same(byte[]? left, byte[]? right) => left is null
            ? right is null : right is not null && left.AsSpan().SequenceEqual(right);
    }

    internal static bool CityShuffleNeedsUpgrade(string root)
    {
        try
        {
            var target = TargetPath(root);
            if (!File.Exists(target))
                return true;
            var hash = Hash(target);
            string activeCore = FileMatches(BattleAssetPath, hash) ? Path.Combine(root, CompanionName) : target;
            if (!File.Exists(activeCore))
                return true;
            var coreHash = Hash(activeCore);
            return IsPreviousCore(coreHash) && !FileMatches(AssetPath, coreHash);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static bool SupportsCityShuffle(string executable)
    {
        try
        {
            if (!File.Exists(executable))
                return false;
            byte[] image = File.ReadAllBytes(executable);
            var pe = PeImage.Parse(image);
            return Matches(0x3F1820, "4883EC28E827DCC1FF") &&
                Matches(0x7674D0, "40574883EC5048C7") &&
                Matches(0x58A9B9, "C780200B030001000000");
            bool Matches(uint rva, string signature)
            {
                var bytes = Convert.FromHexString(signature);
                return pe.RvaToOffset(rva) is int offset && offset >= 0 && offset <= image.Length - bytes.Length &&
                    image.AsSpan(offset, bytes.Length).SequenceEqual(bytes);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or
                                      UnauthorizedAccessException or OverflowException)
        {
            return false;
        }
    }

    internal static void InstallCityShuffleRuntime(string executable, string? assetDirectory = null)
    {
        PatchService.ThrowIfGameRunning(executable);
        string exe = Path.GetFullPath(executable);
        string root = Path.GetDirectoryName(exe)!;
        byte[] image = File.ReadAllBytes(exe);
        var pe = PeImage.Parse(image);
        if (!Matches(0x3F1820, "4883EC28E827DCC1FF") ||
            !Matches(0x7674D0, "40574883EC5048C7") ||
            !Matches(0x58A9B9, "C780200B030001000000"))
            throw new NotSupportedException("当前游戏主程序未通过随机换城组件兼容检查。");

        string configPath = ConfigPath(root);
        byte[]? configBefore = ReadExisting(configPath);
        var config = configBefore is null ? new JsonObject() :
            JsonNode.Parse(configBefore) as JsonObject ??
            throw new InvalidDataException("运行组件配置必须为 JSON 对象，已保留原文件。");
        if (configBefore is null)
        {
            config["enabled"] = IsPolicyEnabled(root);
            config["battleMonitor"] = IsMonitorEnabled(root);
        }
        config["cityShuffleRuntime"] = true;
        byte[] configAfter = JsonSerializer.SerializeToUtf8Bytes(config, new JsonSerializerOptions { WriteIndented = true });

        string corePath = assetDirectory is null ? AssetPath : Path.Combine(assetDirectory, FileName);
        if (!File.Exists(corePath))
            throw new FileNotFoundException("安装包缺少游戏原生运行组件，请使用完整安装包。");
        byte[] core = File.ReadAllBytes(corePath);
        if (core.AsSpan().IndexOf(Encoding.Unicode.GetBytes("Local\\KanhaiCityShuffle.v1.")) < 0)
            throw new InvalidDataException("安装包内的原生运行组件不支持随机换城。");
        bool needsBattle = IsSpeedFourEnabled(root) || IsDamageRepairEnabled(root);
        string battleAsset = assetDirectory is null ? BattleAssetPath : Path.Combine(assetDirectory, "speed-battle.dll");
        var target = TargetPath(root);
        var backup = BackupPath(root);
        var companion = Path.Combine(root, CompanionName);
        byte[]? targetBefore = ReadExisting(target);
        byte[]? companionBefore = needsBattle ? ReadExisting(companion) : null;
        if (companionBefore is not null && !companionBefore.AsSpan().SequenceEqual(core) &&
            !IsPreviousCore(Convert.ToHexString(SHA256.HashData(companionBefore))))
            throw new IOException("游戏目录已有其他核心组件，请先核对其来源。");

        var newFiles = new List<(string Path, byte[] Bytes)>();
        var replacements = new List<SharedDataFile>();
        if (targetBefore is not null && !IsManagedDll(Convert.ToHexString(SHA256.HashData(targetBefore)), assetDirectory))
        {
            if (File.Exists(backup))
                throw new IOException("当前游戏目录的 version.dll 来自其他组件，且已有旧备份。请先核对两份文件。");
            newFiles.Add((backup, targetBefore));
        }
        if (needsBattle)
            Plan(companion, companionBefore, core);
        Plan(target, targetBefore, needsBattle ? File.ReadAllBytes(battleAsset) : core);
        Plan(configPath, configBefore, configAfter);

        var created = new Stack<(string Path, byte[] Bytes)>();
        try
        {
            PatchService.ThrowIfGameRunning(exe);
            foreach (var file in newFiles)
            {
                SharedDataTransaction.CreateBackup(file.Path, file.Bytes);
                created.Push(file);
            }
            SharedDataTransaction.Commit(replacements, "已部署随机换城原生组件。", true, () =>
            {
                foreach (var file in created)
                    SharedDataTransaction.RequireContent(file.Path, file.Bytes);
            });
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            foreach (var file in created)
            {
                try
                {
                    SharedDataTransaction.RequireContent(file.Path, file.Bytes);
                    File.Delete(file.Path);
                }
                catch (Exception cleanup) { errors.Add(cleanup); }
            }
            if (errors.Count > 1)
                throw new IOException("原生组件部署失败，部分本轮创建的文件无法恢复，请检查游戏目录。",
                    new AggregateException(errors));
            throw;
        }

        void Plan(string path, byte[]? before, byte[] after)
        {
            if (before is null)
                newFiles.Add((path, after));
            else
                replacements.Add(new(path, before, after));
        }
        bool Matches(uint rva, string expected)
        {
            var bytes = Convert.FromHexString(expected);
            return pe.RvaToOffset(rva) is int offset && offset >= 0 && offset <= image.Length - bytes.Length &&
                image.AsSpan(offset, bytes.Length).SequenceEqual(bytes);
        }
        static byte[]? ReadExisting(string path)
        {
            try { return File.ReadAllBytes(path); }
            catch (FileNotFoundException) { return null; }
        }
    }

    internal static void RemoveCityShuffleRuntime(string executable, string? assetDirectory = null)
    {
        PatchService.ThrowIfGameRunning(executable);
        string root = Path.GetDirectoryName(Path.GetFullPath(executable))!;
        string configPath = ConfigPath(root);
        if (!File.Exists(configPath))
            return;
        byte[] before = File.ReadAllBytes(configPath);
        var config = JsonNode.Parse(before) as JsonObject ??
            throw new InvalidDataException("运行组件配置必须为 JSON 对象，已保留原文件。");
        if (config["cityShuffleRuntime"]?.GetValue<bool>() != true)
            return;
        config.Remove("cityShuffleRuntime");
        byte[] after = JsonSerializer.SerializeToUtf8Bytes(config, new JsonSerializerOptions { WriteIndented = true });
        var changes = new List<SharedDataFile> { new(configPath, before, after) };
        bool keepCore = IsMonitorEnabled(root) || IsPolicyEnabled(root) || IsHeartEnabled(root) ||
            HasSavedHearts(root) || IsYangpingEnabled(root) || IsFakeNewsEnabled(root) || IsMufuEnabled(root) ||
            IsCustomSuccessionEnabled(root) || IsGateGarrisonEnabled(root) || IsBattlefieldEnabled(root) ||
            IsSpeedFourEnabled(root) || IsDamageRepairEnabled(root);
        string target = TargetPath(root);
        string backup = BackupPath(root);
        if (keepCore || !File.Exists(target) || !IsManagedDll(Hash(target), assetDirectory))
        {
            SharedDataTransaction.Commit(changes, "已移除随机换城部署标记。", true);
            return;
        }
        byte[] targetBefore = File.ReadAllBytes(target);
        PatchService.ThrowIfGameRunning(executable);
        if (File.Exists(backup))
        {
            var original = File.ReadAllBytes(backup);
            changes.Add(new(target, targetBefore, original));
            SharedDataChange restored = SharedDataTransaction.Commit(changes, "已恢复原有运行组件。", true,
                () => SharedDataTransaction.RequireContent(backup, original));
            try
            {
                SharedDataTransaction.RequireContent(backup, original);
                File.Delete(backup);
            }
            catch
            {
                restored.Rollback();
                throw;
            }
            return;
        }

        string held = target + ".kanhai-city-shuffle-removing";
        File.Move(target, held, overwrite: false);
        try
        {
            SharedDataTransaction.RequireContent(held, targetBefore);
            SharedDataChange applied = SharedDataTransaction.Commit(changes, "已撤销随机换城部署。", true);
            try { File.Delete(held); }
            catch
            {
                applied.Rollback();
                throw;
            }
        }
        catch
        {
            File.Move(held, target, overwrite: false);
            throw;
        }
    }

    private static void InstallComponents(string root, string asset, string target, string backup,
        bool needsBattleDll, bool battlefieldAI, string? assetDirectory = null)
    {
        string coreAsset = assetDirectory is null ? AssetPath : Path.Combine(assetDirectory, FileName);
        if (!File.Exists(asset) || !File.Exists(coreAsset))
            throw new FileNotFoundException("安装包缺少 DLL 功能文件，请使用完整安装包。", asset);
        if (needsBattleDll)
            InstallCompanion(root, battlefieldAI, coreAsset);
        if (!File.Exists(target) || Hash(target) != Hash(asset))
        {
            try
            {
                if (File.Exists(target) && !IsManagedDll(Hash(target), assetDirectory) && !File.Exists(backup))
                    File.Copy(target, backup, overwrite: false);
                File.Copy(asset, target, overwrite: true);
            }
            catch (UnauthorizedAccessException error)
            {
                throw new InvalidOperationException(
                    "version.dll 被占用或没有写权限。请先完全退出游戏；若仍失败，请重启电脑或检查安全软件。", error);
            }
        }
    }

    private static void ValidateCurve(int[] fakeNewsPoints)
    {
        if (fakeNewsPoints.Length != 6 || fakeNewsPoints.Any(x => x < 1 || x > 100))
            throw new ArgumentException("伪报曲线需要六个1～100的整数成功率。");
    }

    private static void InstallCompanion(string root, bool battlefieldAI, string coreAsset)
    {
        var companion = Path.Combine(root, CompanionName);
        bool companionExists = File.Exists(companion);
        string? companionHash = null;
        bool companionLocked = false;
        if (companionExists)
        {
            try { companionHash = Hash(companion); }
            catch (UnauthorizedAccessException) { companionLocked = true; }
        }
        try
        {
            if (companionLocked && battlefieldAI)
                throw new IOException("当前配置需要更新核心组件，请完全退出游戏后重试。");
            if (!companionExists)
                File.Copy(coreAsset, companion, overwrite: true);
            else if (!companionLocked && companionHash is not null && IsPreviousCore(companionHash))
                File.Copy(coreAsset, companion, overwrite: true);
            else if (!companionLocked && companionHash is not null && companionHash != Hash(coreAsset))
                throw new IOException("游戏目录已有不同版本的 kanhai_version_original.dll，请先备份并移走该文件。");
            // companionLocked：残留进程持有该 DLL。只要它已存在，就继续使用；
            // 不强行覆盖被锁文件，避免“游戏仍在运行/拒绝访问”阻塞保存。
        }
        catch (UnauthorizedAccessException error)
        {
            throw new InvalidOperationException(
                "kanhai_version_original.dll 被占用或没有写权限。请先完全退出游戏；若仍失败，请重启电脑或检查安全软件。", error);
        }
    }

    private static void RestoreManagedDll(string target, string backup, string? assetDirectory = null)
    {
        if (File.Exists(target) && IsManagedDll(Hash(target), assetDirectory))
        {
            if (File.Exists(backup))
            {
                File.Copy(backup, target, overwrite: true);
                File.Delete(backup);
            }
            else
            {
                File.Delete(target);
            }
        }
    }

    private static JsonObject? ReadConfig(string root)
    {
        var path = ConfigPath(root);
        if (!File.Exists(path)) return null;
        return JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
    }

    private static void WriteConfig(string root, bool monitor, bool enabled, IReadOnlyDictionary<int, int> weights,
        bool randomHeart, bool yangpingFix, bool fakeNewsCurve, int[] fakeNewsPoints, bool mufu, bool customSuccession, bool gateGarrison, bool battlefieldAI,
        bool? cityShuffleRuntime = null)
    {
        var weightsObject = new JsonObject();
        foreach (var pair in weights.OrderBy(pair => pair.Key))
            weightsObject[$"E{pair.Key}"] = pair.Value;
        var config = ReadConfig(root) ?? new JsonObject();
        config["schema"] = 1;
        if (cityShuffleRuntime == true) config["cityShuffleRuntime"] = true;
        if (cityShuffleRuntime == false) config.Remove("cityShuffleRuntime");
        config["mufu"] = mufu;
        config["customSuccession"] = customSuccession;
        config["gateGarrison"] = gateGarrison;
        config["battlefieldAI"] = battlefieldAI;
        config["battleMonitor"] = monitor;
        config["enabled"] = enabled;
        config["randomHeart"] = randomHeart;
        config["heartStorage"] = randomHeart || HasSavedHearts(root);
        config["yangpingFix"] = yangpingFix;
        config["effectWeights"] = weightsObject;
        config["fakeNewsCurve"] = fakeNewsCurve;
        config["fakeNewsPoints"] = new JsonArray(fakeNewsPoints.Select(x => JsonValue.Create(x)).ToArray());
        var path = ConfigPath(root);
        var temp = path + ".tmp";
        File.WriteAllText(temp, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}



