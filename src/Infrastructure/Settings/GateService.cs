using System.Buffers.Binary;

namespace LiKanhaiTools;

internal enum GateState { Disabled, Enabled, Unknown }

/// <summary>
/// 十关地区化数据文件切换：Map.bin / MapEx.bin / fixdataex.s14。
/// 只处理这三份规则文件；0002/FieldEditor4 视觉资源不属于地区化本体。
/// </summary>
internal static class GateService
{
    private static readonly string[] RelativeFiles =
    [
        Path.Combine("0000", "Map.bin"),
        Path.Combine("0000", "MapEx.bin"),
        Path.Combine("0010_SC", "fixdataex.s14"),
    ];

    private const int MapWidth = 220;
    private const int MapTileCount = MapWidth * MapWidth;
    private const int MapSize = 4 + MapTileCount * 16;
    private const byte GateTerrain = 17;

    private static string AssetRoot => Path.Combine(AppContext.BaseDirectory, "gate-assets");
    private static string GameFile(string root, string relative) => Path.Combine(root, relative);
    private static string StateDir(string root, GateState state) =>
        Path.Combine(root, "关隘地区化备份", state == GateState.Enabled ? "地区化" : "原始关隘");
    private static string BackupBeforeDir(string root) => Path.Combine(root, "关隘地区化备份", "修改前");

    private static byte[] ReadMap(string path)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length != MapSize)
            throw new InvalidDataException($"{Path.GetFileName(path)} 大小不是 220×220 地图，已停止切换。");
        return data;
    }

    private static int CountGateTiles(byte[] map)
    {
        int count = 0;
        for (int i = 0; i < MapTileCount; i++)
            if (map[4 + i * 16 + 4] == GateTerrain) count++;
        return count;
    }

    public static GateState Inspect(string root)
    {
        try
        {
            var map = ReadMap(GameFile(root, RelativeFiles[0]));
            var mapEx = ReadMap(GameFile(root, RelativeFiles[1]));
            if (!File.Exists(GameFile(root, RelativeFiles[2])))
                throw new FileNotFoundException("找不到 0010_SC\\fixdataex.s14。", GameFile(root, RelativeFiles[2]));
            return Classify(map, mapEx);
        }
        catch (IOException) { return GateState.Unknown; }
        catch (InvalidDataException) { return GateState.Unknown; }
    }

    private static GateState Classify(byte[] map, byte[] mapEx)
    {
        if (map.Length != MapSize || mapEx.Length != MapSize) return GateState.Unknown;
        int gates = CountGateTiles(map);
        int gatesEx = CountGateTiles(mapEx);
        if (gates == 0 && gatesEx == 0) return GateState.Enabled;
        if (gates > 0 && gatesEx > 0) return GateState.Disabled;
        return GateState.Unknown;
    }

    public static string Describe(GateState state) => state switch
    {
        GateState.Enabled => "已启用（十关为普通地区）",
        GateState.Disabled => "未启用（保留原始关隘）",
        _ => "无法识别地图状态",
    };

    private static byte[] VariantFile(GateState state, string relative)
    {
        var backup = Path.Combine(StateDir("", state), relative);
        // StateDir("", ...) 会落到相对目录；实际使用下方 Bundle/Backup 组合。
        throw new InvalidOperationException();
    }

    private static string BundleFile(GateState state, string relative) =>
        Path.Combine(AssetRoot, state == GateState.Enabled ? "enabled" : "original", relative);

    private static string BackupFile(string root, GateState state, string relative) =>
        Path.Combine(StateDir(root, state), relative);

    private static byte[] LoadVariant(string root, GateState state, string relative)
    {
        var backup = BackupFile(root, state, relative);
        if (File.Exists(backup)) return File.ReadAllBytes(backup);
        var bundle = BundleFile(state, relative);
        if (!File.Exists(bundle))
            throw new FileNotFoundException("缺少关隘地区化资源：" + bundle);
        return File.ReadAllBytes(bundle);
    }

    private static void SaveVariant(string root, GateState state, string relative, byte[] bytes)
    {
        var path = BackupFile(root, state, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) SharedDataTransaction.CreateBackup(path, bytes);
    }

    /// <summary>切换数据文件。失败时仅撤销仍可确认归属的本次替换。</summary>
    public static string Save(string root, bool enabled) => ApplyChange(root, enabled).Message;

    internal static SharedDataChange ApplyChange(string root, bool enabled) =>
        ApplyChange(root, enabled, out _, captureUnchanged: false);

    internal static SharedDataChange ApplyChange(string root, bool enabled, out byte[] scenario,
        bool captureUnchanged = true)
    {
        var desired = enabled ? GateState.Enabled : GateState.Disabled;
        var currentState = Inspect(root);
        if (currentState == desired)
        {
            scenario = captureUnchanged ? File.ReadAllBytes(GameFile(root, RelativeFiles[2])) : [];
            if (captureUnchanged && Inspect(root) != desired)
                throw new IOException("读取共享剧本时关隘状态已变化，请重新载入。");
            return new("关隘地区化数据未变化");
        }

        var files = RelativeFiles.Select(relative => GameFile(root, relative)).ToArray();
        if (files.Any(path => !File.Exists(path)))
            throw new FileNotFoundException("缺少关隘地区化所需数据文件，已停止切换。");
        var before = files.Select(File.ReadAllBytes).ToArray();
        if (Classify(before[0], before[1]) != currentState)
            throw new IOException("关隘地图在读取期间已变化，请重新载入。");
        BackupFiles(root, currentState, before);
        var changes = RelativeFiles.Select((relative, i) =>
            new SharedDataFile(files[i], before[i], LoadVariant(root, desired, relative))).ToArray();
        scenario = changes[2].After;
        string message = enabled ? "已启用关隘地区化（三份数据文件已切换）" : "已关闭关隘地区化（已恢复原始关隘数据）";
        return SharedDataTransaction.Commit(changes, message, replace: false, verify: () =>
        {
            if (Inspect(root) != desired)
                throw new InvalidDataException("关隘地区化写入后状态校验失败。");
        });
    }

    private static void BackupFiles(string root, GateState currentState, byte[][] before)
    {
        Directory.CreateDirectory(BackupBeforeDir(root));
        for (int i = 0; i < RelativeFiles.Length; i++)
        {
            string relative = RelativeFiles[i];
            SharedDataTransaction.RequireContent(GameFile(root, relative), before[i]);
            var backup = Path.Combine(BackupBeforeDir(root), relative);
            Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
            SharedDataTransaction.UpdateBackup(backup, before[i]);
        }
        if (currentState is GateState.Enabled or GateState.Disabled)
        {
            for (int i = 0; i < RelativeFiles.Length; i++)
                SaveVariant(root, currentState, RelativeFiles[i], before[i]);
        }
    }

    public static string BackupPath(string root) => Path.Combine(root, "关隘地区化备份");
}

