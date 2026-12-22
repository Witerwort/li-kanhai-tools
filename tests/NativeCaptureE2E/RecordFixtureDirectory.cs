internal sealed class RecordFixtureDirectory : IDisposable
{
    public string Root { get; }

    public RecordFixtureDirectory(string name)
    {
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        if (checks?.Name != "checks" || checks.Parent?.Parent?.Name != "栗子看海工具" ||
            checks.Parent.Parent.Parent?.Name != "dev" || checks.Parent.Parent.Parent.Parent?.Name != "outputs" ||
            name is not ("record-capture-e2e" or "record-battle-events" or "record-derivation" or "record-probe"))
            throw new InvalidOperationException("仅使用本版本 checks 共享构建。");
        Root = Path.Combine(checks.FullName, "fixtures", name);
        VerifyPath();
        if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any())
            throw new IOException("测试工作区非空，请先核对归属与占用。" + Root);
        Directory.CreateDirectory(Root);
    }

    private void VerifyPath()
    {
        for (DirectoryInfo? folder = new(Root); folder != null; folder = folder.Parent)
            if (folder.Exists && folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("拒绝目录联接 " + folder.FullName);
    }

    private bool Generated(string file)
    {
        string database = file.EndsWith("-shm") || file.EndsWith("-wal") ? file[..^4] :
            file.EndsWith("-journal") ? file[..^8] : file;
        return Path.GetFileName(Root) switch
        {
            "record-probe" => file is "fixture-game.exe" or "probe-fixture.jsonl",
            "record-capture-e2e" => database is "unit-battle.sqlite3" or "return-lean.sqlite3" or "return-full.sqlite3" or "execution.sqlite3" or "connection.sqlite3"
                or "execution-debug.sqlite3" or "derive-debug.sqlite3" or "lean.sqlite3" or "debug.sqlite3"
                or "evidence-debug.sqlite3" or "derive-failure.sqlite3"
                or "delayed-siege-capture.sqlite3" or "war_records.sqlite3" or "war_records-fault.sqlite3"
                or "war_records-derive.sqlite3" or "synthetic-migration.sqlite3" or "evidence.sqlite3",
            "record-derivation" => database == "synthetic.sqlite3",
            "record-battle-events" => database is "battle.sqlite3" or "reply.sqlite3" or "history.sqlite3" ||
                file == "battle.xlsx" || IsCompactFixture(database) ||
                database.StartsWith("battle.sqlite3.kanhai-delete-events-backup-", StringComparison.Ordinal) &&
                database.EndsWith(".sqlite3", StringComparison.Ordinal),
            _ => false
        };
    }

    private static bool IsCompactFixture(string file)
    {
        const string prefix = "history.sqlite3.compact-";
        return file.StartsWith(prefix, StringComparison.Ordinal) && file.EndsWith(".bak", StringComparison.Ordinal) &&
               Guid.TryParseExact(file[prefix.Length..^4], "N", out _);
    }

    public void Dispose()
    {
        VerifyPath();
        var files = new DirectoryInfo(Root).GetFiles();
        foreach (var entry in files)
        {
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || !Generated(entry.Name))
                throw new IOException("请核对测试目录中的未知文件 " + entry.FullName);
            using (entry.Open(FileMode.Open, FileAccess.Read, FileShare.None)) { }
        }
        foreach (var entry in files) entry.Delete();
        Directory.Delete(Root, false);
    }
}
