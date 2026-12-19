using System.IO;

namespace LiKanhaiTools;

// Original bytes live only in memory. No backup directories or persistent snapshots.
public sealed record TacticFileChange(string Path, byte[] Before, byte[] After);

public static class TacticFileTransaction
{
    private static readonly object Sync = new();

    public static void Commit(IEnumerable<TacticFileChange> changes)
    {
        lock (Sync)
        {
            var files = changes.Where(f => !f.Before.AsSpan().SequenceEqual(f.After)).ToList();
            if (files.Select(f => System.IO.Path.GetFullPath(f.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count() != files.Count)
                throw new InvalidOperationException("同一次保存包含重复目标文件。");
            foreach (var f in files)
                if (!File.ReadAllBytes(f.Path).AsSpan().SequenceEqual(f.Before))
                    throw new IOException($"文件已被其他程序修改，请重新载入：{f.Path}");

            var written = new List<TacticFileChange>();
            try
            {
                foreach (var f in files)
                {
                    Replace(f.Path, f.After);
                    written.Add(f);
                    if (!File.ReadAllBytes(f.Path).AsSpan().SequenceEqual(f.After))
                        throw new IOException($"文件写入不完整：{f.Path}");
                }
            }
            catch (Exception error)
            {
                var errors = new List<Exception> { error };
                foreach (var f in written.AsEnumerable().Reverse())
                    try { Replace(f.Path, f.Before); }
                    catch (Exception restore) { errors.Add(new IOException($"无法回退文件：{f.Path}", restore)); }
                if (errors.Count > 1) throw new AggregateException("保存失败，部分文件未能从内存恢复；请检查权限和文件占用。", errors);
                throw;
            }
        }
    }

    private static void Replace(string path, byte[] bytes)
    {
        string temp = path + ".tactic-write-" + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllBytes(temp, bytes); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
