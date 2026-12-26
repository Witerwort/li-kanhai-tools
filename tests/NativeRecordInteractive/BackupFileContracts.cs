using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Interaction;

internal static class BackupFileContracts
{
    public static void Run(string root, Func<string,string,long> scalar)
    {
        int checks = 0;
        void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException("FAIL: " + label);
            checks++;
            Console.WriteLine("PASS " + label);
        }
        string db = Path.Combine(root, "sample.sqlite3"), other = Path.Combine(root, "other.sqlite3");
        Fx.CreateFixture(db);
        Fx.CreateFixture(other);
        var remove = new RecordDeleteService(db);
        var repair = new RecordRepairService(db);
        var original = File.ReadAllBytes(db);
        string old = db + ".kanhai-delete-events-backup-20000101-000000.sqlite3";
        string compact = db + ".compact-" + new string('0', 32) + ".bak";
        string log = Path.Combine(root, "monitor-测试局.log");
        foreach (string file in new[] { old, compact, log }) File.WriteAllText(file, "legacy");
        string parent = Path.Combine(root, "战绩备份");
        File.WriteAllText(parent, "blocked");
        bool blocked = false;
        try { remove.DeleteBattleEvents([1]); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or RecordWriteException or
            UnauthorizedAccessException or InvalidDataException) { blocked = true; }
        Check(blocked && original.SequenceEqual(File.ReadAllBytes(db)) && File.ReadAllText(parent) == "blocked",
            "cannot create backup folder: mutation refused without fallback");
        RecordFixtureDirectory.RemoveSample(root, parent);
        string directory = RecordFilePaths.Backups(db);
        string next = RecordFilePaths.Backups(other);
        Check(Path.GetDirectoryName(directory) == parent && directory != next, "automatic backup folders per database");
        string[] Backups() => Directory.GetFiles(directory, "*.sqlite3");
        static bool Exists(string path) => File.Exists(path) && File.Exists(path + ".owner");
        string Snapshot(string? path, string action)
        {
            Check(path != null && Path.GetDirectoryName(path) == directory &&
                Path.GetFileName(path).StartsWith(action + "-", StringComparison.Ordinal) && Exists(path) &&
                scalar(path, "SELECT COUNT(*) FROM campaigns WHERE name='测试局'") == 1, "readable " + action + " backup");
            return path!;
        }

        var first = repair.Repair("测试局");
        string oldest = Snapshot(first.BackupPath, "repair");
        Check(first.RemovedCaptures == 2 && scalar(oldest, "SELECT count(*) FROM battle_events") == 10 &&
            scalar(db, "SELECT count(*) FROM battle_events") == 8, "repair backup includes original evidence");
        string second = Snapshot(remove.DeleteBattleEvents([1]).BackupPath, "delete-events");
        string third = Snapshot(remove.DeleteSiegeDamageRows([("2026-02-04T00:00:00", 1L)]).BackupPath, "delete-siege-damage");
        Check(Backups().Length == 3 && scalar(second, "SELECT COUNT(*) FROM battle_events WHERE id=1") == 1 &&
            scalar(third, "SELECT COUNT(*) FROM siege_damage_observations") == 5 &&
            scalar(db, "SELECT COUNT(*) FROM siege_damage_observations") == 3, "three distinct pre-operation snapshots");
        string fourth = Snapshot(remove.DeleteCampaign("旧局").BackupPath, "delete-campaign");
        Check(!File.Exists(oldest) && !File.Exists(oldest + ".owner") && Backups().ToHashSet().SetEquals([second, third, fourth])
            && scalar(fourth, "SELECT COUNT(*) FROM campaigns") == 2 && scalar(db, "SELECT COUNT(*) FROM campaigns") == 1,
            "four mixed operations keep exactly latest three");
        string foreign = new RecordRepairService(other).Repair("测试局").BackupPath!;
        Check(Path.GetDirectoryName(foreign) == next && Exists(foreign), "separate database has its own restore point");
        string copy = Path.Combine(directory, Path.GetFileName(foreign));
        File.Copy(foreign, copy);
        File.Copy(foreign + ".owner", copy + ".owner");
        string fake = Path.Combine(directory, "repair-200001010000000000000-00000000000000000000000000000000.sqlite3");
        File.WriteAllText(fake, "user");
        string unrelated = Path.Combine(directory, "custom.txt");
        File.WriteAllText(unrelated, "notes");
        var workspace = new RecordWorkspace();
        var listed = workspace.BackupsAsync(db).GetAwaiter().GetResult();
        Check(listed.All(item => !item.Managed && item.Bytes > 0) &&
            listed.Select(item => item.Path).ToHashSet().SetEquals([second, third, fourth, old]),
            "list only this database's automatic and legacy backups as read-only");
        bool denied = false;
        try { workspace.DeleteBackupAsync(db, fourth).GetAwaiter().GetResult(); }
        catch (InvalidOperationException) { denied = true; }
        Check(denied && Exists(fourth), "manual compact-backup removal cannot target an automatic backup");

        using (var writer = RecordWriteConnection.Open(db))
        using (var preflight = new RecordAutomaticBackup(db, "repair", writer))
        {
            Fx.Exec(db, "INSERT INTO campaigns VALUES(86,'备份时新增','2026-12-01')");
            bool stale = false;
            try { preflight.Begin(writer); }
            catch (InvalidOperationException error) when (error.Message.Contains("备份")) { stale = true; }
            Check(stale && new[] { second, third, fourth }.All(Exists) &&
                scalar(db, "SELECT COUNT(*) FROM campaigns WHERE id=86") == 1,
                "concurrent source commit invalidates backup before mutation");
        }

        Fx.Exec(db, "CREATE TRIGGER fail_file_test BEFORE DELETE ON battle_events BEGIN SELECT RAISE(ABORT,'forced'); END;");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool rollback = false;
            try { remove.DeleteBattleEvents([9]); }
            // sqlite3_step surfaces RAISE(ABORT) as SQLITE_CONSTRAINT without the trigger text.
            catch (RecordWriteException ex) when (ex.Message.Contains("（SQLite 19）")) { rollback = true; }
            Check(rollback && new[] { second, third, fourth }.All(Exists) &&
                scalar(db, "SELECT COUNT(*) FROM battle_events WHERE id=9") == 1 &&
                Backups().Except([second, third, fourth, copy, fake]).Count() == 1,
                "failed mutation keeps three committed restore points and only one failure");
        }
        Fx.Exec(db, "DROP TRIGGER fail_file_test");
        string failed = Backups().Except([second, third, fourth, copy, fake]).Single();
        string fifth = Snapshot(remove.DeleteBattleEvents([9]).BackupPath, "delete-events");
        Check(!File.Exists(second) && !File.Exists(failed) && !File.Exists(failed + ".owner") &&
            new[] { third, fourth, fifth }.All(Exists), "retry displaces only one committed restore point");
        (second, third, fourth) = (third, fourth, fifth);
        Fx.Exec(second, "CREATE TABLE unrelated_data(id INTEGER)");
        var changed = File.ReadAllBytes(second);
        File.WriteAllText(third + "-wal", "busy");
        using (File.Open(fourth, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            string active = Snapshot(repair.Repair("测试局").BackupPath, "repair");
            using var reserved = CaptureDatabaseLock.ReserveMaintenance(active);
            for (int i = 0; i < 4; i++) Snapshot(repair.Repair("测试局").BackupPath, "repair");
            Check(Exists(fourth) && Exists(third) && Exists(active) && File.ReadAllText(third + "-wal") == "busy",
                "locked, active and SQLite sidecar backups protected");
        }
        RecordFixtureDirectory.RemoveSample(root, third + "-wal");
        var newest = new List<string>();
        for (int i = 0; i < 4; i++) newest.Add(Snapshot(repair.Repair("测试局").BackupPath, "repair"));
        Check(!File.Exists(fourth) && !File.Exists(third) && !File.Exists(newest[0]) && newest.Skip(1).All(Exists),
            "retry clears expired snapshots after locks release");
        Check(newest.Distinct().Count() == 4 && changed.SequenceEqual(File.ReadAllBytes(second)) &&
            Exists(copy) && Exists(foreign) && File.ReadAllText(fake) == "user" && File.ReadAllText(unrelated) == "notes",
            "repeated actions preserve modified, copied and unowned files");
        Check(new[] { old, compact, log }.All(file => File.ReadAllText(file) == "legacy") &&
            Directory.GetFiles(root, "*.kanhai-*-backup-*").Single() == old,
            "legacy files and separate compaction backups untouched");
        Console.WriteLine($"PASS automatic backup retention {checks}");
    }
}
