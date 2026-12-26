internal sealed class RecordFixtureDirectory : IDisposable
{
    public string Root { get; }

    public RecordFixtureDirectory(string name)
    {
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        if (checks?.Name != "checks" || checks.Parent?.Parent?.Name != "栗子看海工具" ||
            checks.Parent.Parent.Parent?.Name != "dev" || checks.Parent.Parent.Parent.Parent?.Name != "outputs" ||
            name is not ("record-capture-e2e" or "record-battle-events" or "record-derivation" or "record-probe" or "record-campaign" or "record-files"))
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
            "record-files" => database is "sample.sqlite3" or "other.sqlite3" or "old-helper.log" or
                "sample.session-1.123-abcd1234.capture-hooks.jsonl" or "战绩备份" or "monitor-测试局.log" or
                "sample.sqlite3.kanhai-delete-events-backup-20000101-000000.sqlite3" or
                "sample.sqlite3.compact-00000000000000000000000000000000.bak",
            "record-probe" => file is "fixture-game.exe" or "probe-fixture.jsonl",
            "record-capture-e2e" => database is "unit-battle.sqlite3" or "return-lean.sqlite3" or "return-full.sqlite3" or "execution.sqlite3" or "connection.sqlite3"
                or "execution-debug.sqlite3" or "derive-debug.sqlite3" or "lean.sqlite3" or "debug.sqlite3"
                or "evidence-debug.sqlite3" or "derive-failure.sqlite3"
                or "delayed-siege-capture.sqlite3" or "war_records.sqlite3" or "war_records-fault.sqlite3"
                or "war_records-derive.sqlite3" or "synthetic-migration.sqlite3" or "evidence.sqlite3",
            "record-derivation" => database == "synthetic.sqlite3",
            "record-campaign" => database is "fixture.sqlite3" or "copy.sqlite3" or "restore.sqlite3" or
                "restore-1.sqlite3" || file == "monitor-测试局.log" ||
                System.Text.RegularExpressions.Regex.IsMatch(database,
                    @"^copy\.sqlite3\.kanhai-delete-campaign-backup-\d{8}-\d{6}(-1)?\.sqlite3$"),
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

    private const string BackupFolder = @"战绩备份/[0-9a-fA-F]{16}";
    private const string Backup = BackupFolder + @"/(repair|delete-campaign|delete-events|delete-siege-damage)-[0-9]{21}-[0-9a-fA-F]{32}\.sqlite3";
    private const string Session = @"采集工作/[0-9a-fA-F]{16}/1-[0-9a-f]{32}";

    private static bool Matches(string value, string pattern) =>
        System.Text.RegularExpressions.Regex.IsMatch(value, @"\A(?:" + pattern + @")\z");

    private bool Allowed(string name, bool directory)
    {
        if (!directory && !name.Contains('/')) return Generated(name);
        string fixture = Path.GetFileName(Root);
        if (fixture is not ("record-files" or "record-battle-events" or "record-campaign")) return false;
        if (directory && (name == "战绩备份" || Matches(name, BackupFolder))) return true;
        if (!directory && Matches(name, Backup + @"(\.owner|-wal|-shm|-journal)?")) return true;
        if (fixture != "record-files") return false;
        return directory
            ? name == "采集工作" || Matches(name, @"采集工作/[0-9a-fA-F]{16}|" + Session)
            : Matches(name, Session + @"/(capture-hooks\.(jsonl|stop|go|helper\.log|guard\.log)|custom\.txt)|" +
                BackupFolder + @"/custom\.txt");
    }

    private static void CheckClosed(FileInfo file)
    {
        for (DirectoryInfo? node = file.Directory; node != null; node = node.Parent)
            if (!node.Exists || node.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("测试路径异常 " + file.FullName);
        file.Refresh();
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("测试文件异常 " + file.FullName);
        using (file.Open(FileMode.Open, FileAccess.Read, FileShare.None)) { }
    }

    public static void RemoveSample(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        if (Path.GetFileName(root) != "record-files" ||
            relative != "战绩备份" && !Matches(relative, Backup + "-wal"))
            throw new IOException("未知临时样本");
        var file = new FileInfo(path);
        CheckClosed(file);
        file.Delete();
    }

    public void Dispose()
    {
        VerifyPath();
        List<FileInfo> files = [];
        List<DirectoryInfo> folders = [];
        void Collect(DirectoryInfo directory)
        {
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                string relative = Path.GetRelativePath(Root, entry.FullName).Replace('\\', '/');
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || !Allowed(relative, entry is DirectoryInfo))
                    throw new IOException("请核对测试目录中的未知文件 " + entry.FullName);
                if (entry is DirectoryInfo child) Collect(child);
                else
                {
                    CheckClosed((FileInfo)entry);
                    files.Add((FileInfo)entry);
                }
            }
            folders.Add(directory);
        }
        Collect(new DirectoryInfo(Root));
        foreach (var entry in files) entry.Delete();
        foreach (var directory in folders) directory.Delete(false);
    }
}
