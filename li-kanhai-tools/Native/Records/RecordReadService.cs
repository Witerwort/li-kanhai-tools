using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Records;

internal sealed record RecordBattleEvent(
    long Id,
    string ObservedAtUtc,
    string Kind,
    string? City,
    string? Actor,
    string? Target);

/// <summary>
/// Read the existing recorder database without changing it or performing legacy backfills.
/// Each operation opens its own read-only SQLite handle so the capture engine may keep writing.
/// </summary>
internal sealed class RecordReadService(string databasePath)
{
    private readonly string _databasePath = Path.GetFullPath(databasePath);

    public IReadOnlyList<RecordCampaign> ListCampaigns()
    {
        using var db = Open();
        using var query = db.Prepare("SELECT id,name,created_at FROM campaigns ORDER BY id DESC");
        var campaigns = new List<RecordCampaign>();
        while (query.Step())
            campaigns.Add(new RecordCampaign(query.Int64(0), query.Text(1)!, query.Text(2)));
        return campaigns;
    }

    /// <param name="campaignName">An exact name, or null/empty for the latest campaign.</param>
    public RecordSummary GetSummary(string? campaignName = null)
    {
        using var db = Open();
        var campaign = ResolveCampaign(db, campaignName);
        long id = campaign.Id;
        return new RecordSummary(
            campaign,
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='duel'", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='duel' AND actor_id IS NOT NULL", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='capture'", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='capture' AND actor_id IS NOT NULL", id),
            Count(db, "SELECT COUNT(*) FROM battle_events WHERE campaign_id=?1 AND kind='city_fall'", id),
            Count(db, "SELECT COUNT(*) FROM siege_damage_observations WHERE campaign_id=?1 AND kind IN ('soldier','durability')", id),
            Count(db, "SELECT COUNT(*) FROM entities WHERE campaign_id=?1 AND kind='person'", id),
            Count(db, "SELECT COUNT(*) FROM events WHERE campaign_id=?1", id));
    }

    /// <param name="campaignName">An exact name, or null/empty for the latest campaign.</param>
    public IReadOnlyList<RecordBattleEvent> GetRecentBattleEvents(string? campaignName = null, int limit = 20)
    {
        if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        using var db = Open();
        var campaign = ResolveCampaign(db, campaignName);
        using var query = db.Prepare("""
            SELECT b.id,b.observed_at,b.kind,city.name,actor.name,target.name
            FROM battle_events b
            LEFT JOIN entities city ON city.campaign_id=b.campaign_id AND city.kind='city' AND city.entity_id=b.city_id
            LEFT JOIN entities actor ON actor.campaign_id=b.campaign_id AND actor.kind='person' AND actor.entity_id=b.actor_id
            LEFT JOIN entities target ON target.campaign_id=b.campaign_id AND target.kind='person' AND target.entity_id=b.target_id
            WHERE b.campaign_id=?1 ORDER BY b.id DESC LIMIT ?2
            """);
        query.BindInt64(1, campaign.Id);
        query.BindInt64(2, limit);
        var events = new List<RecordBattleEvent>();
        while (query.Step())
            events.Add(new RecordBattleEvent(query.Int64(0), query.Text(1)!, query.Text(2)!,
                query.Text(3), query.Text(4), query.Text(5)));
        return events;
    }

    internal NativeSqliteConnection Open()
    {
        if (!File.Exists(_databasePath))
            throw new RecordReadException(RecordReadError.MissingFile, $"战绩数据库不存在：{_databasePath}");
        try
        {
            var db = new NativeSqliteConnection(_databasePath);
            try
            {
                foreach (var table in new[] { "campaigns", "battle_events", "entities", "events", "siege_damage_observations" })
                    if (!db.HasTable(table))
                        throw new RecordReadException(RecordReadError.UnsupportedSchema, $"战绩数据库缺少 {table} 表：{_databasePath}");
                return db;
            }
            catch
            {
                db.Dispose();
                throw;
            }
        }
        catch (DllNotFoundException error)
        {
            throw new RecordReadException(RecordReadError.CannotOpen, "系统缺少 winsqlite3.dll，无法读取战绩数据库。", error);
        }
        catch (EntryPointNotFoundException error)
        {
            throw new RecordReadException(RecordReadError.CannotOpen, "系统 SQLite 接口不可用。", error);
        }
    }

    internal static RecordCampaign ResolveCampaign(NativeSqliteConnection db, string? name)
    {
        bool latest = string.IsNullOrWhiteSpace(name);
        using var query = db.Prepare(latest
            ? "SELECT id,name,created_at FROM campaigns ORDER BY id DESC LIMIT 1"
            : "SELECT id,name,created_at FROM campaigns WHERE name=?1 ORDER BY id DESC LIMIT 1");
        if (!latest) query.BindText(1, name!.Trim());
        if (query.Step()) return new RecordCampaign(query.Int64(0), query.Text(1)!, query.Text(2));
        throw new RecordReadException(RecordReadError.CampaignNotFound,
            latest ? "战绩数据库中没有存档。" : $"战绩数据库中没有存档“{name!.Trim()}”。");
    }

    private static long Count(NativeSqliteConnection db, string sql, long campaignId)
    {
        using var query = db.Prepare(sql);
        query.BindInt64(1, campaignId);
        return query.Step() ? query.Int64(0) : 0;
    }
}

internal sealed class NativeSqliteConnection : IDisposable
{
    private const int SqliteOk = 0, SqliteBusy = 5, SqliteLocked = 6, SqliteCorrupt = 11, SqliteNotDb = 26;
    private const int SqliteOpenReadOnly = 0x00000001;
    private IntPtr _handle;

    public NativeSqliteConnection(string path)
    {
        int code = sqlite3_open_v2(Utf8(path), out _handle, SqliteOpenReadOnly, IntPtr.Zero);
        if (code != SqliteOk)
        {
            string detail = ErrorMessage();
            Dispose();
            throw Failure(code, "打开战绩数据库", detail);
        }
        sqlite3_busy_timeout(_handle, 1500);
    }

    public bool HasTable(string name)
    {
        using var query = Prepare("SELECT 1 FROM sqlite_master WHERE type='table' AND name=?1 LIMIT 1");
        query.BindText(1, name);
        return query.Step();
    }

    public bool HasColumn(string table, string column)
    {
        // Table names are selected from code constants; quote defensively.
        string escaped = table.Replace("\"", "\"\"");
        using var query = Prepare($"PRAGMA table_info(\"{escaped}\")");
        while (query.Step())
            if (string.Equals(query.Text(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public NativeSqliteStatement Prepare(string sql)
    {
        int code = sqlite3_prepare_v2(_handle, Utf8(sql), -1, out var statement, IntPtr.Zero);
        if (code != SqliteOk)
            throw Failure(code, "读取战绩数据", ErrorMessage());
        return new NativeSqliteStatement(this, statement);
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        sqlite3_close(_handle);
        _handle = IntPtr.Zero;
    }

    internal RecordReadException Failure(int code, string action) => Failure(code, action, ErrorMessage());

    private string ErrorMessage() => _handle == IntPtr.Zero ? "SQLite 无详细信息" :
        Marshal.PtrToStringUTF8(sqlite3_errmsg(_handle)) ?? "SQLite 无详细信息";

    private static RecordReadException Failure(int code, string action, string detail)
    {
        var reason = code switch
        {
            SqliteBusy or SqliteLocked => RecordReadError.Busy,
            SqliteCorrupt or SqliteNotDb => RecordReadError.InvalidDatabase,
            _ => RecordReadError.QueryFailed,
        };
        if (action == "打开战绩数据库" && reason == RecordReadError.QueryFailed)
            reason = RecordReadError.CannotOpen;
        return new RecordReadException(reason, $"{action}失败（SQLite {code}）：{detail}");
    }

    internal static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int bytes, out IntPtr statement, IntPtr tail);

    internal static class Api
    {
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern long sqlite3_column_int64(IntPtr statement, int column);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_column_type(IntPtr statement, int column);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_finalize(IntPtr statement);
    }
}

internal sealed class NativeSqliteStatement(NativeSqliteConnection db, IntPtr handle) : IDisposable
{
    private const int SqliteRow = 100, SqliteDone = 101;
    private IntPtr _handle = handle;

    public void BindInt64(int index, long value)
    {
        int code = NativeSqliteConnection.Api.sqlite3_bind_int64(_handle, index, value);
        if (code != 0) throw db.Failure(code, "绑定战绩查询参数");
    }

    public void BindText(int index, string value)
    {
        byte[] bytes = NativeSqliteConnection.Utf8(value);
        int code = NativeSqliteConnection.Api.sqlite3_bind_text(_handle, index, bytes, bytes.Length - 1, new IntPtr(-1));
        if (code != 0) throw db.Failure(code, "绑定战绩查询参数");
    }

    public bool Step()
    {
        int code = NativeSqliteConnection.Api.sqlite3_step(_handle);
        return code switch
        {
            SqliteRow => true,
            SqliteDone => false,
            _ => throw db.Failure(code, "读取战绩数据"),
        };
    }

    public long Int64(int column) => NativeSqliteConnection.Api.sqlite3_column_int64(_handle, column);
    public long? NullableInt64(int column) => NativeSqliteConnection.Api.sqlite3_column_type(_handle, column) == 5
        ? null : Int64(column);
    public string? Text(int column) => Marshal.PtrToStringUTF8(NativeSqliteConnection.Api.sqlite3_column_text(_handle, column));

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        NativeSqliteConnection.Api.sqlite3_finalize(_handle);
        _handle = IntPtr.Zero;
    }
}
