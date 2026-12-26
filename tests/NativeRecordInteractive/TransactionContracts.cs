using LiKanhaiTools.Native.Records.Interaction;
using LiKanhaiTools.Native.Records.Capture;

internal static class TransactionContracts
{
    public static void Run(string source, Func<string,string,long> scalar, string? workspace = null)
    {
        // Leave room for SQLite's timestamped backup name and its journal on Windows.
        string work = workspace ?? Path.Combine(Path.GetDirectoryName(source)!, "txn-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(work);
        string db = Path.Combine(work, "copy.sqlite3");
        File.Copy(source, db);
        string log = Path.Combine(work, "monitor-测试局.log");
        File.WriteAllText(log, "keep until commit");

        // A regular file blocks creation of the backup directory. No permissions are changed.
        var original = File.ReadAllBytes(db);
        using (var connection = RecordWriteConnection.Open(db))
        {
            try { connection.BackupTo(Path.Combine(log, "blocked.sqlite3")); throw new Exception("backup path"); }
            catch (IOException) { }
            try { connection.BackupTo(work); throw new Exception("directory accepted as a database"); }
            catch (RecordWriteException error) when (error.Message.Contains("备份数据库")) { }
            string first = connection.BackupTo(Path.Combine(work, "restore.sqlite3"));
            var snapshot = File.ReadAllBytes(first);
            string second = connection.BackupTo(first);
            if (first == second || !snapshot.SequenceEqual(File.ReadAllBytes(first)) || !File.Exists(second))
                throw new Exception("backup overwrite");
        }
        if (!original.SequenceEqual(File.ReadAllBytes(db))) throw new Exception("backup mutated source");
        Console.WriteLine("PASS backup blocked and repeated destination");

        long events = scalar(db, "select count(*) from battle_events where campaign_id=2");
        long people = scalar(db, "select count(*) from battle_participants");
        if (events != 10 || people == 0) throw new Exception("empty rollback fixture");
        Fx.Exec(db, """
            CREATE TRIGGER fail_last BEFORE DELETE ON campaigns
            WHEN OLD.id=2 BEGIN SELECT RAISE(ABORT,'forced rollback'); END;
            """);
        var service = new RecordDeleteService(db);
        string backups = RecordFilePaths.Backups(db);
        using (var held = new Mutex(false, CaptureDatabaseLock.MutexName(db), out bool created))
        {
            if (!created) throw new IOException("Unexpected capture lock");
            var before = File.ReadAllBytes(db);
            try { service.DeleteCampaign("测试局"); throw new Exception("active capture allowed deletion"); }
            catch (InvalidOperationException error) when (error.Message.Contains("采集")) { }
            if (!File.ReadAllBytes(db).SequenceEqual(before) || File.ReadAllText(log) != "keep until commit" ||
                Directory.EnumerateFiles(work, "copy.sqlite3.kanhai-delete-campaign-backup-*").Any() ||
                Directory.Exists(backups) && Directory.EnumerateFileSystemEntries(backups).Any())
                throw new Exception("same-database lock did not protect backups, campaign and log");
        }
        Console.WriteLine("PASS campaign lock before backup");
        try { service.DeleteCampaign("测试局"); throw new Exception("missing forced failure"); }
        catch (RecordWriteException ex) when (ex.Message.Contains("forced rollback")) { }
        string backup = Directory.GetFiles(backups, "delete-campaign-*.sqlite3").Single();
        foreach (string path in new[] { db, backup })
            if (scalar(path, "select count(*) from battle_events where campaign_id=2") != events ||
                scalar(path, "select count(*) from battle_participants") != people ||
                scalar(path, "select count(*) from campaigns where id=2") != 1) throw new Exception("partial delete");
        if (File.ReadAllText(log) != "keep until commit") throw new Exception("log removed before commit");
        Console.WriteLine("PASS transaction abort restores parent and children with readable backup");
        Fx.Exec(db, "DROP TRIGGER fail_last;");
        var restored = service.DeleteCampaign("测试局");
        if (restored.DeletedEvents != events || restored.BackupPath == backup || File.Exists(log) ||
            scalar(db, "select count(*) from campaigns") != 1 ||
            scalar(db, "select count(*) from battle_events where campaign_id=2") != 0 ||
            scalar(db, "select count(*) from battle_participants") != 0)
            throw new Exception("retry after rollback");
        Console.WriteLine("PASS F03-082 delete selected campaign and associated log after retry");
        Fx.Exec(db, "INSERT INTO campaigns(id,name) VALUES(1234,'测试局')");
        if (scalar(db, "select count(*) from campaigns where name='测试局' and id=1234") != 1 ||
            scalar(db, "select count(*) from battle_events where campaign_id=1234") != 0)
            throw new Exception("recreated campaign inherited old rows");
        Console.WriteLine("PASS fresh same-name campaign");
    }
}
