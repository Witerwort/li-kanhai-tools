using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Records.Interaction;

internal sealed record RecordCompactResult(string BackupPath, long Units, long Cities, bool Reclaimed);

/// <summary>仅由用户确认后执行。快照按局删，SQLite 备份和 VACUUM 的范围是整个文件。</summary>
internal sealed class RecordMaintenanceService(string databasePath)
{
    private readonly string _path = Path.GetFullPath(databasePath);
    private string Prefix => _path + ".compact-";

    public RecordCompactResult Compact(string campaign, bool confirmed, bool active, long? expectedId = null)
    {
        RequireStopped(confirmed, active);
        using var lease = CaptureDatabaseLock.ReserveMaintenance(_path);
        if (string.IsNullOrWhiteSpace(campaign)) throw new ArgumentException("请选择要精简的存档。");
        RequireLocalFile(_path);
        using var db = RecordWriteConnection.Open(_path);
        db.Execute("PRAGMA foreign_keys=ON");
        db.Begin();
        long units, cities;
        string backup = Prefix + Guid.NewGuid().ToString("N") + ".bak";
        try
        {
            long id = db.ExecuteScalar("SELECT id FROM campaigns WHERE name=?1", (1, campaign));
            if (id <= 0 || (expectedId.HasValue && expectedId != id))
                throw new InvalidOperationException("所选存档不存在或已经更换。");
            // 写锁阻止其他写入；用第二条只读事务视图做在线备份，包含 WAL 中已提交的数据。
            using (var reader = RecordWriteConnection.Open(_path))
            {
                Validate(db);
                reader.BackupTo(backup, strict: true);
            }
            VerifyBackup(backup, id, campaign);
            units = Delete(db, """
                DELETE FROM unit_observations WHERE campaign_id=?1 AND id NOT IN
                  (SELECT source_observation_id FROM battle_units WHERE source_observation_id IS NOT NULL
                   UNION SELECT source_observation_id FROM unit_target_observations WHERE source_observation_id IS NOT NULL)
                """, id);
            cities = Delete(db, "DELETE FROM city_observations WHERE campaign_id=?1", id);
            db.Commit();
        }
        catch
        {
            try { db.Rollback(); } catch (RecordWriteException) { }
            throw;
        }
        try { db.Execute("VACUUM"); }
        catch (RecordWriteException) { return new(backup, units, cities, false); }
        return new(backup, units, cities, true);
    }

    private void Validate(RecordWriteConnection db)
    {
        if (db.ExecuteScalar("""
            SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN
            ('campaigns','battle_events','battle_units','unit_observations','city_observations',
             'unit_target_observations','events','entities','siege_damage_observations')
            """) != 9 || db.ExecuteScalar("""
            SELECT COUNT(*) FROM sqlite_master WHERE type='trigger' AND lower(tbl_name) IN
            ('unit_observations','city_observations','kanhai_compaction_backup')
            """) != 0)
            throw new InvalidOperationException("数据库不支持精简，或存在额外的快照触发器。");
        if (db.ExecuteScalar("SELECT COUNT(*) FROM sqlite_master WHERE name='kanhai_compaction_backup'") != 0)
        {
            // 备份还原至原始路径后可再次维护。直接打开备份本身时保持只读。
            using var marker = db.Prepare("SELECT original FROM kanhai_compaction_backup");
            if (!marker.Step() || !string.Equals(marker.Text(0), _path, StringComparison.OrdinalIgnoreCase) || marker.Step())
                throw new InvalidOperationException("此文件是精简备份，请先还原至原数据库路径。");
        }
        if (db.ExecuteScalar("""
            SELECT COUNT(*) FROM sqlite_master m JOIN pragma_foreign_key_list(m.name) f
            WHERE m.type='table' AND lower(f."table") IN ('unit_observations','city_observations')
            AND f.on_delete NOT IN ('RESTRICT','NO ACTION')
            """) != 0)
            throw new InvalidOperationException("其他表包含对快照的级联修改，已取消精简。");
        using var columns = db.Prepare("""
            SELECT u.id,u.campaign_id,u.record_data,c.id,c.campaign_id,c.record_data,
              b.source_observation_id,t.source_observation_id
            FROM unit_observations u,city_observations c,battle_units b,unit_target_observations t LIMIT 0
            """);
    }

    private static long Delete(RecordWriteConnection db, string sql, long id)
    {
        db.ExecuteScalar(sql, (1, id));
        return db.ExecuteScalar("SELECT changes()");
    }

    private void VerifyBackup(string path, long id, string campaign)
    {
        RequireLocalFile(path);
        using var db = RecordWriteConnection.Open(path);
        using (var check = db.Prepare("PRAGMA quick_check"))
            if (!check.Step() || check.Text(0) != "ok" || check.Step())
                throw new InvalidDataException("未通过备份完整性检查，原库未清理。");
        if (db.ExecuteScalar("SELECT id FROM campaigns WHERE name=?1", (1, campaign)) != id)
            throw new InvalidDataException("备份存档与原库不一致。");
        // 标识只写入备份。即使同目录有同名模式的旧库，也不能当作本工具创建的备份删除。
        db.Execute("CREATE TABLE IF NOT EXISTS kanhai_compaction_backup(original TEXT NOT NULL,filename TEXT NOT NULL)");
        db.Execute("DELETE FROM kanhai_compaction_backup");
        db.ExecuteScalar("INSERT INTO kanhai_compaction_backup VALUES(?1,?2)",
            (1, _path), (2, Path.GetFileName(path)));
    }

    public IReadOnlyList<string> ListBackups()
    {
        RequireLocalFile(_path);
        var matches = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.GetDirectoryName(_path)!, "*.bak"))
        {
            if (!file.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ||
                file.Length != Prefix.Length + 36 || !Guid.TryParseExact(file.AsSpan(Prefix.Length, 32), "N", out _))
                continue;
            try
            {
                RequireLocalFile(file);
                using var db = new NativeSqliteConnection(file);
                if (!db.HasTable("kanhai_compaction_backup")) continue;
                using var marker = db.Prepare("SELECT original,filename FROM kanhai_compaction_backup");
                if (marker.Step() && string.Equals(marker.Text(0), _path, StringComparison.OrdinalIgnoreCase)
                    && marker.Text(1) == Path.GetFileName(file) && !marker.Step()) matches.Add(file);
            }
            catch (Exception error) when (error is IOException or RecordReadException or UnauthorizedAccessException)
            { /* 不可读或身份不明的文件不提供删除入口。 */ }
        }
        return matches.OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
    }

    public void DeleteBackup(string path, bool confirmed, bool active)
    {
        RequireStopped(confirmed, active);
        using var lease = CaptureDatabaseLock.ReserveMaintenance(_path);
        if (!Path.IsPathFullyQualified(path) || !ListBackups().Contains(path, StringComparer.Ordinal))
            throw new InvalidOperationException("只能删除当前库备份列表中选中的精简备份。");
        using var backupLease = CaptureDatabaseLock.ReserveMaintenance(path);
        RequireLocalFile(path);
        File.Delete(path);
    }

    private static void RequireStopped(bool confirmed, bool active)
    {
        if (!confirmed || active) throw new InvalidOperationException("需先停止记录并确认操作。");
    }

    private static void RequireLocalFile(string path)
    {
        if (!File.Exists(path)) throw new IOException("文件不存在。");
        for (string? item = path; item is not null; item = Path.GetDirectoryName(item))
            if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("为保护战绩，维护不支持链接文件或联接目录。");
    }
}
