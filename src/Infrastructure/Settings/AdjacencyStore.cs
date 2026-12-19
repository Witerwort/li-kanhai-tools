using CityAdjacencyLauncher;
using LinkState = CityAdjacencyLauncher.LinkState;

namespace LiKanhaiTools;

internal sealed class AdjacencyStore(string root)
{
    private string DataPath => Path.Combine(root, "0010_SC", "fixdataex.s14");
    private string AdjacencyBackupDir => Path.Combine(root, "邻接切换备份");
    private string AdjacencyBackupPath => Path.Combine(AdjacencyBackupDir, "fixdataex.s14");

    /// <summary>保存邻接开关：首次切换保存原版备份，保留已有历史文件，对当前文件只更新邻接字段。</summary>
    internal string Save(bool desired) => ApplyChange(desired).Message;

    internal SharedDataChange ApplyChange(bool desired) => ApplyChange(desired, null);

    internal SharedDataChange ApplyChange(bool desired, byte[]? expected)
    {
        if (!File.Exists(DataPath)) throw new FileNotFoundException("找不到 0010_SC\\fixdataex.s14，请先选择游戏主目录。", DataPath);
        var current = File.ReadAllBytes(DataPath);
        if (expected is not null && !current.AsSpan().SequenceEqual(expected))
            throw new IOException($"关隘切换后共享剧本已变化，已取消邻接操作。{DataPath}");
        var before = AdjacencyFile.Inspect(current);
        var desiredState = desired ? LinkState.Enabled : LinkState.Disabled;
        if (before.State == desiredState)
        {
            SharedDataTransaction.RequireContent(DataPath, current);
            return new("邻接关系未变化");
        }

        Directory.CreateDirectory(AdjacencyBackupDir);
        if (File.Exists(AdjacencyBackupPath))
        {
            _ = File.ReadAllBytes(AdjacencyBackupPath);
        }
        else
        {
            var original = before.State == LinkState.Disabled
                ? current
                : AdjacencyFile.Toggle(current, LinkState.Disabled);
            SharedDataTransaction.RequireContent(DataPath, current);
            SharedDataTransaction.CreateBackup(AdjacencyBackupPath, original);
        }

        // Modify only adjacency fields in the current file so policy extensions survive.
        var target = AdjacencyFile.Toggle(current, desiredState);
        var change = new SharedDataFile(DataPath, current, target);
        return SharedDataTransaction.Commit([change], "邻接已" + (desired ? "启用" : "禁用"), replace: true);
    }
}
