using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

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

    private static bool IsManagedDll(string hash) =>
        (File.Exists(AssetPath) && Hash(AssetPath) == hash) ||
        (File.Exists(BattleAssetPath) && Hash(BattleAssetPath) == hash) ||
        IsPreviousCore(hash) || LegacyBattleDllHashes.Contains(hash);

    private static bool IsPreviousCore(string hash) =>
        hash == PreviousCoreHash || hash == PreviousGarrisonCoreHash || hash == Core126Hash || hash == InitialCore127Hash;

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
        bool speedFour = false, bool damageRepair = false, bool gateGarrison = false, bool battlefieldAI = false)
    {
        var (needsBattleDll, asset) = SelectAsset(speedFour, damageRepair);
        var target = TargetPath(root);
        var backup = BackupPath(root);
        fakeNewsPoints ??= LoadFakeNewsPoints(root);
        ValidateCurve(fakeNewsPoints);
        bool keepHeartStorage = HasSavedHearts(root);
        bool useCore = monitor || policy || randomHeart || yangpingFix || fakeNewsCurve
            || keepHeartStorage || mufu || customSuccession || gateGarrison || battlefieldAI || needsBattleDll;
        if (useCore)
        {
            InstallComponents(root, asset, target, backup, needsBattleDll, battlefieldAI);
            WriteConfig(root, monitor, policy, weights ?? LoadWeights(root), randomHeart, yangpingFix, fakeNewsCurve, fakeNewsPoints, mufu, customSuccession, gateGarrison, battlefieldAI);
            WriteBattleFlags(root, speedFour, damageRepair);
            return;
        }

        RestoreManagedDll(target, backup);
        WriteBattleFlags(root, false, false);
        WriteConfig(root, false, false, weights ?? LoadWeights(root), false, false, false, fakeNewsPoints, false, false, false, false);
    }

    private static (bool NeedsBattleDll, string Asset) SelectAsset(bool speedFour, bool damageRepair)
    {
        bool needsBattleDll = speedFour || damageRepair;
        return (needsBattleDll, needsBattleDll ? BattleAssetPath : AssetPath);
    }

    private static void InstallComponents(string root, string asset, string target, string backup,
        bool needsBattleDll, bool battlefieldAI)
    {
        if (!File.Exists(asset) || !File.Exists(AssetPath))
            throw new FileNotFoundException("安装包缺少 DLL 功能文件，请使用完整安装包。", asset);
        if (needsBattleDll)
            InstallCompanion(root, battlefieldAI);
        if (!File.Exists(target) || Hash(target) != Hash(asset))
        {
            try
            {
                if (File.Exists(target) && !IsManagedDll(Hash(target)) && !File.Exists(backup))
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

    private static void InstallCompanion(string root, bool battlefieldAI)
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
                throw new IOException("AI 战场优化需要更新核心组件，请完全退出游戏后重试。");
            if (!companionExists)
                File.Copy(AssetPath, companion, overwrite: true);
            else if (!companionLocked && companionHash is not null && IsPreviousCore(companionHash))
                File.Copy(AssetPath, companion, overwrite: true);
            else if (!companionLocked && companionHash is not null && companionHash != Hash(AssetPath))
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

    private static void RestoreManagedDll(string target, string backup)
    {
        if (File.Exists(target) && IsManagedDll(Hash(target)))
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
        bool randomHeart, bool yangpingFix, bool fakeNewsCurve, int[] fakeNewsPoints, bool mufu, bool customSuccession, bool gateGarrison, bool battlefieldAI)
    {
        var weightsObject = new JsonObject();
        foreach (var pair in weights.OrderBy(pair => pair.Key))
            weightsObject[$"E{pair.Key}"] = pair.Value;
        var config = ReadConfig(root) ?? new JsonObject();
        config["schema"] = 1;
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



