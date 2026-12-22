using LiKanhaiTools.Native.Commands;
using LiKanhaiTools.Native.Compatibility;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records;

namespace LiKanhaiTools.Native;

internal sealed record BiliCheck(bool? Ok, string Feature, string Detail);

/// <summary>Append-only run log for the native danmaku page (old assistant wrote logs/assistant-*.log).</summary>
internal static class BiliLog
{
    private static readonly object Gate = new();
    private static string? _path;

    public static string? Path => _path;

    public static string? Directory => _path is null ? null : System.IO.Path.GetDirectoryName(_path);

    public static void Initialize(string installDirectory)
    {
        lock (Gate)
        {
            if (_path is not null) return;
            try
            {
                string directory = System.IO.Path.Combine(installDirectory, "logs");
                System.IO.Directory.CreateDirectory(directory);
                _path = System.IO.Path.Combine(directory,
                    $"bili-native-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
            }
            catch (Exception)
            {
                _path = null;
            }
        }
    }

    public static void Write(string text)
    {
        lock (Gate)
        {
            if (_path is null) return;
            try { File.AppendAllText(_path, text + Environment.NewLine); }
            catch (Exception) { /* A broken log file must never break live reception. */ }
        }
    }
}

/// <summary>
/// Read-only preflight for the native danmaku page. Mirrors the Python assistant:
/// configuration directory, settings file, record database and game memory are
/// inspected without writing settings, game memory or the record database.
/// </summary>
internal static class BiliSelfCheck
{
    public static IReadOnlyList<BiliCheck> Run(string installDirectory,
        LegacySettingsReader.BiliSettings settings, int? gameProcessId)
    {
        string featureDirectory = Path.Combine(installDirectory, "features", "bili");
        List<BiliCheck> results = [];

        CheckDirectory(featureDirectory, results);
        CheckSettings(installDirectory, featureDirectory, results);
        CheckDatabase(featureDirectory, settings, results);
        CheckGame(gameProcessId, results);

        results.Add(new(null, "直播间",
            "B站以服务器心跳确认链路，抖音以收到当前房间新文字弹幕为准。自检不发送弹幕。"));
        results.Add(new(null, "运行依赖", "B站直接连接，抖音需要 Microsoft Edge WebView2 运行时。"));
        return results;
    }

    private static void CheckDirectory(string featureDirectory, List<BiliCheck> results)
    {
        try
        {
            Directory.CreateDirectory(featureDirectory);
            string probe = Path.Combine(featureDirectory, ".bili-native-check-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(probe, "check");
            File.Delete(probe);
            results.Add(new(true, "配置目录",
                $"目录可写；个人设置保持原样：{Path.Combine(featureDirectory, "settings.json")}"));
        }
        catch (Exception error)
        {
            results.Add(new(false, "配置目录", "写入测试失败：" + error.Message));
        }
    }

    private static void CheckSettings(string installDirectory, string featureDirectory, List<BiliCheck> results)
    {
        string settingsPath = Path.Combine(featureDirectory, "settings.json");
        try
        {
            if (!File.Exists(settingsPath))
            {
                results.Add(new(true, "个人设置", "文件不存在；本次使用默认值（首次启动）"));
            }
            else
            {
                var parsed = LegacySettingsReader.ReadBili(installDirectory);
                results.Add(new(true, "个人设置",
                    $"解析通过；开关={string.Join(',', parsed.Features.Where(pair => pair.Value).Select(pair => pair.Key))}"
                    + $"；字幕={parsed.Overlay.Mode}/{parsed.Overlay.DurationSeconds}秒"));
            }
        }
        catch (Exception error)
        {
            results.Add(new(false, "个人设置", "原文件解析失败，页面已按默认值继续：" + error.Message));
        }
    }

    private static void CheckDatabase(string featureDirectory, LegacySettingsReader.BiliSettings settings, List<BiliCheck> results)
    {
        try
        {
            var queries = new NativeRecordQueryService(featureDirectory);
            string sample = queries.Query(new RecordCommand("名次", ""), settings.DatabasePath, settings.Campaign);
            if (sample.Contains("未找到数据库", StringComparison.Ordinal)
                || sample.Contains("没有可用存档", StringComparison.Ordinal)
                || sample.StartsWith("战绩查询失败", StringComparison.Ordinal)
                || sample.Contains("数据不可读", StringComparison.Ordinal))
            {
                results.Add(new(false, "战绩数据库", sample));
            }
            else
            {
                results.Add(new(true, "战绩数据库", "只读查询通过（示例：查询名次）；不含外部记录器采集状态"));
            }
        }
        catch (Exception error)
        {
            results.Add(new(false, "战绩数据库", "只读查询异常：" + error.Message));
        }
    }

    private static void CheckGame(int? gameProcessId, List<BiliCheck> results)
    {
        if (gameProcessId is { } pid)
        {
            try
            {
                using var reader = new NativeGameReader(pid);
                results.Add(new(true, "游戏内存", $"只读打开 PID={pid} 通过；数据布局可读。自检不写入资源"));
            }
            catch (Exception error)
            {
                results.Add(new(false, "游戏内存", $"PID={pid}：" + error.Message));
            }
        }
        else
        {
            results.Add(new(null, "游戏内存", "尚未选择游戏进程；刷新并选择游戏后可重新自检"));
        }
    }
}
