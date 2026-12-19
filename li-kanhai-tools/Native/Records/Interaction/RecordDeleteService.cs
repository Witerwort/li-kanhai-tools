namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>
/// Native delete actions matching app.py: delete one/several battle events, delete a whole
/// campaign across every table carrying campaign_id, and delete siege-damage rows for one
/// observed minute. Every action takes a consistent backup first and runs in one transaction.
/// </summary>
internal sealed class RecordDeleteService(string databasePath)
{
    private readonly string _databasePath = Path.GetFullPath(databasePath);

    public RecordDeleteResult DeleteBattleEvents(IReadOnlyList<long> eventIds)
    {
        var ids = eventIds.Where(id => id > 0).Distinct().ToList();
        if (ids.Count == 0) return new RecordDeleteResult(0, 0, null);
        using var db = RecordWriteConnection.Open(_databasePath);
        string backup = Backup(db, "delete-events");
        int deleted = 0, rows = 0;
        db.Begin();
        try
        {
            foreach (long id in ids)
            {
                rows += DeleteWhere(db, "battle_participants", "battle_event_id", id);
                rows += DeleteWhere(db, "battle_units", "battle_event_id", id);
                int events = DeleteWhere(db, "battle_events", "id", id);
                if (events > 0) deleted++;
                rows += events;
            }
            db.Commit();
            return new RecordDeleteResult(deleted, rows, backup);
        }
        catch
        {
            Rollback(db);
            throw;
        }
    }

    public RecordDeleteResult DeleteCampaign(string campaignName)
    {
        if (string.IsNullOrWhiteSpace(campaignName))
            throw new ArgumentException("请选择要删除的存档。", nameof(campaignName));
        string name = campaignName.Trim();
        using var db = RecordWriteConnection.Open(_databasePath);
        string backup = Backup(db, "delete-campaign");
        db.Begin();
        try
        {
            long campaign = db.ExecuteScalar("SELECT id FROM campaigns WHERE name=?1 ORDER BY id DESC LIMIT 1", (1, name));
            if (campaign == 0)
            {
                db.Rollback();
                throw new InvalidOperationException($"存档不存在：{name}");
            }
            var eventIds = new List<long>();
            using (var query = db.Prepare("SELECT id FROM battle_events WHERE campaign_id=?1"))
            {
                query.BindInt64(1, campaign);
                while (query.Step()) eventIds.Add(query.Int64(0));
            }
            int rows = 0;
            foreach (long id in eventIds)
            {
                rows += DeleteWhere(db, "battle_participants", "battle_event_id", id);
                rows += DeleteWhere(db, "battle_units", "battle_event_id", id);
            }
            rows += DeleteCampaignRows(db, campaign);
            db.Execute("DELETE FROM campaigns WHERE id=" + campaign);
            rows++;
            db.Commit();
            TryDeleteLog(name);
            return new RecordDeleteResult(eventIds.Count, rows, backup);
        }
        catch
        {
            Rollback(db);
            throw;
        }
    }

    private static int DeleteCampaignRows(RecordWriteConnection db, long campaign)
    {
        int rows = 0;
        var tables = new List<string>();
        using (var query = db.Prepare("SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"))
            while (query.Step()) tables.Add(query.Text(0)!);
        foreach (string table in tables)
        {
            if (!HasColumn(db, table, "campaign_id")) continue;
            using var delete = db.Prepare($"DELETE FROM \"{table.Replace("\"", "\"\"")}\" WHERE campaign_id=?1");
            delete.BindInt64(1, campaign);
            delete.Step();
            rows += (int)db.ExecuteScalar("SELECT changes()");
        }
        return rows;
    }

    public RecordDeleteResult DeleteSiegeDamageRows(IReadOnlyList<(string ObservedAt, long CityId)> keys)
    {
        var unique = keys.Where(key => !string.IsNullOrWhiteSpace(key.ObservedAt)).Distinct().ToList();
        if (unique.Count == 0) return new RecordDeleteResult(0, 0, null);
        using var db = RecordWriteConnection.Open(_databasePath);
        string backup = Backup(db, "delete-siege-damage");
        int rows = 0;
        db.Begin();
        try
        {
            foreach (var (observedAt, cityId) in unique)
            {
                using var delete = db.Prepare("""
                    DELETE FROM siege_damage_observations
                    WHERE substr(observed_at,1,19)=?1 AND city_id=?2 AND kind IN ('soldier','durability')
                    """);
                delete.BindText(1, observedAt);
                delete.BindInt64(2, cityId);
                delete.Step();
                rows += (int)db.ExecuteScalar("SELECT changes()");
            }
            db.Commit();
            return new RecordDeleteResult(0, rows, backup);
        }
        catch
        {
            Rollback(db);
            throw;
        }
    }

    private static int DeleteWhere(RecordWriteConnection db, string table, string column, long value)
    {
        using var delete = db.Prepare($"DELETE FROM \"{table}\" WHERE \"{column}\"=?1");
        delete.BindInt64(1, value);
        delete.Step();
        return (int)db.ExecuteScalar("SELECT changes()");
    }

    private static bool HasColumn(RecordWriteConnection db, string table, string column)
    {
        using var query = db.Prepare($"PRAGMA table_info(\"{table.Replace("\"", "\"\"")}\")");
        while (query.Step())
            if (string.Equals(query.Text(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private string Backup(RecordWriteConnection db, string action) =>
        db.BackupTo($"{_databasePath}.kanhai-{action}-backup-{DateTime.Now:yyyyMMdd-HHmmss}.sqlite3");

    private static void Rollback(RecordWriteConnection db)
    {
        try { db.Rollback(); } catch (Exception) { /* the transaction may already be gone */ }
    }

    private void TryDeleteLog(string campaignName)
    {
        try
        {
            string directory = Path.GetDirectoryName(_databasePath)!;
            string log = Path.Combine(directory, $"monitor-{campaignName}.log");
            if (File.Exists(log)) File.Delete(log);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The legacy recorder ignores log deletion failures.
        }
    }
}
