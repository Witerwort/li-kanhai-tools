namespace LiKanhaiTools;

internal sealed record SharedDataFile(string Path, byte[] Before, byte[] After);

internal sealed record SharedDataChange(string Message, Action? Restore = null)
{
    internal bool Changed => Restore is not null;
    internal void Rollback() => Restore?.Invoke();
}

/// <summary>关隘和邻接共用同一份剧本，分别记录各自切换时的实际内容。</summary>
internal static class SharedDataTransaction
{
    internal static SharedDataChange Commit(IEnumerable<SharedDataFile> files, string message, bool replace,
        Action? verify = null)
    {
        // 兼容原有两种调用。覆盖现有目标一律保留实际被换出的文件。
        _ = replace;
        var expected = new List<SharedDataFile>();
        var committed = new List<SharedDataFile>();
        try
        {
            foreach (var file in files)
            {
                expected.Add(file);
                if (file.Before.AsSpan().SequenceEqual(file.After))
                {
                    RequireContent(file.Path, file.Before);
                    continue;
                }
                WriteChecked(file.Path, file.Before, file.After, () => committed.Add(file));
                RequireContent(file.Path, file.After);
            }
            verify?.Invoke();
            foreach (var file in expected) RequireContent(file.Path, file.After);
            return committed.Count == 0 ? new(message) : new(message, () => Restore(committed));
        }
        catch (Exception failure)
        {
            Restore(committed, failure);
            throw;
        }
    }

    private static void Restore(List<SharedDataFile> files, Exception? failure = null)
    {
        var errors = new List<Exception>();
        for (int i = files.Count - 1; i >= 0; i--)
        {
            var file = files[i];
            try
            {
                if (File.ReadAllBytes(file.Path).AsSpan().SequenceEqual(file.Before)) continue;
                WriteChecked(file.Path, file.After, file.Before);
                RequireContent(file.Path, file.Before);
            }
            catch (Exception error)
            {
                errors.Add(new IOException($"无法恢复 {file.Path}：{error.Message}", error));
            }
        }
        if (errors.Count == 0) return;
        if (failure is not null) errors.Insert(0, failure);
        throw new IOException("共享数据未能完全恢复，请检查文件状态。" + string.Join("；", errors.Select(e => e.Message)),
            new AggregateException(errors));
    }

    internal static void RequireContent(string path, byte[] expected)
    {
        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(expected))
            throw new IOException($"数据文件在保存期间发生变化，已取消。{path}");
    }

    internal static void CreateBackup(string path, byte[] bytes)
    {
        WriteChecked(path, null, bytes);
        RequireContent(path, bytes);
    }

    internal static void UpdateBackup(string path, byte[] bytes)
    {
        byte[]? previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
        WriteChecked(path, previous, bytes);
        RequireContent(path, bytes);
    }

    private static void WriteChecked(string path, byte[]? expected, byte[] bytes, Action? committed = null)
    {
        string temp = path + ".kanhai-" + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(true);
            }
            RequireContent(temp, bytes);
            if (expected is null)
            {
                File.Move(temp, path, false);
                return;
            }
            string prior = temp + ".prior";
            ReplaceWithBackup(temp, path, expected, prior);
            created = false;
            CheckDisplaced(prior, path, expected, bytes, committed);
        }
        catch (Exception failure) when (created && File.Exists(temp))
        {
            try
            {
                RequireContent(temp, bytes);
                File.Delete(temp);
            }
            catch (Exception cleanup)
            {
                throw new IOException($"临时文件清理失败：{temp}", new AggregateException(failure, cleanup));
            }
            throw;
        }
    }

    // Windows 允许另一个进程在拒写期间改名。以实际移出的文件为准，不能只凭替换前检查。
    private static void CheckDisplaced(string prior, string path, byte[] expected, byte[] bytes, Action? committed)
    {
        try { RequireContent(prior, expected); }
        catch (Exception conflict)
        {
            RestoreDisplaced(path, prior, bytes, conflict);
            throw new IOException($"保存时目标已被替换，已退回实际移出的文件：{path}", conflict);
        }
        // 删除备份失败也必须让外层知道这个文件已经提交。
        committed?.Invoke();
        DeleteBackup(prior, path);
    }

    private static void ReplaceWithBackup(string source, string path, byte[] expected, string backup)
    {
        try
        {
            using var guard = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            RequireContent(path, expected);
            File.Replace(source, path, backup);
        }
        catch (Exception error) when (File.Exists(backup))
        {
            throw new IOException($"替换失败，请检查 {path} 及备份 {backup}", error);
        }
    }

    private static void RestoreDisplaced(string path, string prior, byte[] bytes, Exception conflict)
    {
        string displaced = prior + ".displaced";
        try
        {
            // 正向句柄已释放；若目标再次改变，不能无条件覆盖或清理新移出的内容。
            ReplaceWithBackup(prior, path, bytes, displaced);
            RequireContent(displaced, bytes);
            DeleteBackup(displaced, path);
        }
        catch (Exception recovery)
        {
            string retained = string.Join("、", new[] { prior, displaced }.Where(File.Exists));
            string detail = retained.Length == 0 ? recovery.Message : "保留文件：" + retained;
            throw new IOException($"恢复冲突，请检查当前目标 {path}。{detail}",
                new AggregateException(conflict, recovery));
        }
    }

    private static void DeleteBackup(string backup, string path)
    {
        try { File.Delete(backup); }
        catch (Exception error)
        {
            throw new IOException($"无法清理替换备份，请检查 {path} 及 {backup}", error);
        }
    }
}
