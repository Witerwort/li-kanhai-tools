using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>
/// 战绩数据库（目标 SQLite）的建库/迁移/查询。DDL 与旧版 records.py:21-268 保持一致，
/// 并补齐旧版后续迁移（battle_events 放开 kind、forces/person_status/siege_damage 增列、
/// force_ruler_changes）。本类只负责“库/表/索引/档案/会话”，事件写入继续由
/// OfflineEventWriter 以单一决策事务完成，避免重复建表或事务嵌套。
/// </summary>
internal sealed partial class RecordDatabase : IDisposable
{
    private readonly SqliteConnection _db;
    private bool _disposed;

    public RecordDatabase(string databasePath)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        string? directory = Path.GetDirectoryName(DatabasePath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException($"战绩数据库路径缺少目录：{databasePath}", nameof(databasePath));
        if (Directory.Exists(DatabasePath))
            throw new ArgumentException($"战绩数据库路径指向目录而不是文件：{DatabasePath}", nameof(databasePath));
        Directory.CreateDirectory(directory);
        _db = new SqliteConnection(DatabasePath);
        try
        {
            _db.Exec("PRAGMA foreign_keys=OFF;");
            _db.Exec(Schema);
            Migrate();
        }
        catch
        {
            _db.Dispose();
            throw;
        }
    }

    public string DatabasePath { get; }

    public long CampaignId { get; private set; }

    /// <summary>解析旧版 config.json 的 db 字段：相对路径以安装目录为基准（旧版即软件目录）。</summary>
    public static string ResolveDatabasePath(string installDirectory, string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
            throw new ArgumentException("战绩数据库路径为空；请在采集设置中填写数据库文件路径。", nameof(configuredPath));
        string value = configuredPath.Trim().Replace('/', Path.DirectorySeparatorChar);
        string full;
        if (Path.IsPathFullyQualified(value))
        {
            full = Path.GetFullPath(value);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(installDirectory))
                throw new ArgumentException(
                    $"相对数据库路径需要安装目录作为基准：{configuredPath}", nameof(installDirectory));
            full = Path.GetFullPath(Path.Combine(installDirectory, value));
        }
        if (Directory.Exists(full))
            throw new ArgumentException($"战绩数据库路径指向目录：{full}", nameof(configuredPath));
        return full;
    }

    public long EnsureCampaign(string campaignName)
    {
        if (string.IsNullOrWhiteSpace(campaignName))
            throw new ArgumentException("存档名不能为空；同一局游戏应使用同一个存档名。", nameof(campaignName));
        string name = campaignName.Trim();
        using (var insert = _db.Prepare("INSERT OR IGNORE INTO campaigns(name) VALUES (?1)"))
        {
            insert.Bind(1, name);
            insert.Execute();
        }
        using var select = _db.Prepare("SELECT id FROM campaigns WHERE name=?1");
        select.Bind(1, name);
        long id = select.ReadInt64() ?? throw new InvalidOperationException($"无法创建或查询档案：{name}");
        CampaignId = id;
        return id;
    }

    public long StartSession(long campaignId, int processId, string exeSha256)
    {
        if (campaignId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        if (processId <= 0) throw new ArgumentOutOfRangeException(nameof(processId));
        if (string.IsNullOrWhiteSpace(exeSha256))
            throw new ArgumentException("EXE 哈希不能为空", nameof(exeSha256));
        Exception? last = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                using (var insert = _db.Prepare(
                    "INSERT INTO sessions(campaign_id,pid,exe_sha256) VALUES (?1,?2,?3)"))
                {
                    insert.Bind(1, campaignId);
                    insert.Bind(2, processId);
                    insert.Bind(3, exeSha256.ToLowerInvariant());
                    insert.Execute();
                }
                return _db.ScalarLong("SELECT last_insert_rowid()");
            }
            catch (InvalidOperationException error) when (attempt < 5 && IsBusy(error))
            {
                last = error;
                Thread.Sleep(150 * (attempt + 1));
            }
        }
        throw new IOException("无法创建战绩记录会话：数据库繁忙或被占用。", last);
    }

    public void RememberNames(long campaignId, IReadOnlyDictionary<int, string> people,
        IReadOnlyDictionary<int, string>? cities = null)
    {
        if (campaignId <= 0) throw new ArgumentOutOfRangeException(nameof(campaignId));
        ArgumentNullException.ThrowIfNull(people);
        _db.Exec("BEGIN IMMEDIATE");
        try
        {
            using var insert = _db.Prepare(
                "INSERT INTO entities(campaign_id,kind,entity_id,name) VALUES (?1,?2,?3,?4) " +
                "ON CONFLICT(campaign_id,kind,entity_id) DO UPDATE SET name=excluded.name");
            if (cities is not null) WriteNames("city", cities);
            WriteNames("person", people);
            _db.Exec("COMMIT");

            void WriteNames(string kind, IReadOnlyDictionary<int, string> names)
            {
                foreach (var (entityId, name) in names)
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    insert.Reset();
                    insert.Bind(1, campaignId);
                    insert.Bind(2, kind);
                    insert.Bind(3, entityId);
                    insert.Bind(4, name);
                    insert.Execute();
                }
            }
        }
        catch (Exception error)
        {
            try { _db.Exec("ROLLBACK"); }
            catch (Exception rollback)
            {
                throw new AggregateException("战绩名称写入失败，回滚未完成。", error, rollback);
            }
            throw;
        }
    }

    /// <summary>只读标量查询的最小入口（宿主心跳/测试断言用）。</summary>
    public long ScalarLong(string sql) => _db.ScalarLong(sql);

    public string? ScalarText(string sql) => _db.ScalarText(sql);

    private void EnsureColumn(string table, string column, string ddl)
    {
        using (var info = _db.Prepare($"PRAGMA table_info({table})"))
        {
            while (info.ReadRow())
            {
                if (string.Equals(info.ColumnText(1), column, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }
        _db.Exec($"ALTER TABLE {table} ADD COLUMN {column} {ddl}");
    }

    private static bool IsBusy(Exception error) =>
        error.Message.Contains("locked", StringComparison.OrdinalIgnoreCase) ||
        error.Message.Contains("busy", StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _db.Dispose();
    }
}

/// <summary>winsqlite3 的最小封装（与 OfflineEventWriter 相同的 P/Invoke 入口，独立连接）。</summary>
internal sealed class SqliteConnection : IDisposable
{
    private IntPtr _db;
    private bool _disposed;

    public SqliteConnection(string path) : this(path, false) { }

    internal SqliteConnection(string path, bool readOnly)
    {
        int flags = readOnly ? 0x00000001 : 0x00000002 | 0x00000004;
        int code = sqlite3_open_v2(Utf8(Path.GetFullPath(path)), out _db, flags, IntPtr.Zero);
        if (code != 0)
        {
            string detail = Error();
            Dispose();
            throw new InvalidOperationException($"无法打开战绩数据库（SQLite {code}：{detail}）：{path}");
        }
        sqlite3_busy_timeout(_db, readOnly ? 0 : 3000);
    }

    public void Exec(string sql)
    {
        int code = sqlite3_exec(_db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out IntPtr error);
        if (code == 0) return;
        string detail = error == IntPtr.Zero ? Error() : Marshal.PtrToStringUTF8(error) ?? Error();
        if (error != IntPtr.Zero) sqlite3_free(error);
        throw new InvalidOperationException($"战绩数据库执行失败（SQLite {code}：{detail}）");
    }

    public SqliteStatement Prepare(string sql)
    {
        int code = sqlite3_prepare_v2(_db, Utf8(sql), -1, out IntPtr statement, IntPtr.Zero);
        if (code != 0)
            throw new InvalidOperationException($"战绩数据库语句准备失败（SQLite {code}：{Error()}）：{sql}");
        return new SqliteStatement(this, statement);
    }

    public long ScalarLong(string sql)
    {
        using var statement = Prepare(sql);
        long? value = statement.ReadInt64();
        return value ?? throw new InvalidOperationException($"查询没有返回行：{sql}");
    }

    public string? ScalarText(string sql)
    {
        using var statement = Prepare(sql);
        return statement.ReadRow() ? statement.ColumnText(0) : null;
    }

    internal string Error() => _db == IntPtr.Zero ? "数据库句柄已关闭" :
        Marshal.PtrToStringUTF8(sqlite3_errmsg(_db)) ?? "未知错误";

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_db == IntPtr.Zero) return;
        sqlite3_close(_db);
        _db = IntPtr.Zero;
    }

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value + "\0");

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_errmsg(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr memory);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
}

internal sealed class SqliteStatement(SqliteConnection database, IntPtr statement) : IDisposable
{
    private IntPtr _statement = statement;
    private bool _disposed;

    public void Bind(int index, long value)
    {
        Check(sqlite3_bind_int64(_statement, index, value), "绑定整数");
    }

    public void Bind(int index, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value + "\0");
        Check(sqlite3_bind_text(_statement, index, bytes, bytes.Length - 1, new IntPtr(-1)), "绑定文本");
    }

    /// <summary>绑定原始城市/部队快照；复制缓冲区，调用返回后可安全复用输入数组。</summary>
    public void Bind(int index, byte[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        int code = value.Length == 0
            ? sqlite3_bind_zeroblob(_statement, index, 0)
            : sqlite3_bind_blob(_statement, index, value, value.Length, new IntPtr(-1));
        Check(code, "绑定原始记录");
    }

    public void Bind(int index, int value) => Bind(index, (long)value);

    /// <summary>绑定 SQL NULL（派生事件允许空字段）。</summary>
    public void BindNull(int index) => Check(sqlite3_bind_null(_statement, index), "绑定空值");

    public void BindNullable(int index, long? value)
    {
        if (value is long number) Bind(index, number);
        else BindNull(index);
    }

    public void BindNullable(int index, int? value)
    {
        if (value is int number) Bind(index, number);
        else BindNull(index);
    }

    public void BindNullable(int index, string? value)
    {
        if (value is null) BindNull(index);
        else Bind(index, value);
    }

    public void Execute()
    {
        int code = sqlite3_step(_statement);
        if (code != 101) Check(code, "执行");
    }

    public bool ReadRow()
    {
        int code = sqlite3_step(_statement);
        if (code == 100) return true;
        if (code == 101) return false;
        Check(code, "读取");
        return false;
    }

    public long? ReadInt64()
    {
        if (!ReadRow()) return null;
        return sqlite3_column_int64(_statement, 0);
    }

    /// <summary>按列读整数（派生证据回读用）。</summary>
    public long ColumnInt64(int column) => sqlite3_column_int64(_statement, column);

    public long? ColumnInt64OrNull(int column) =>
        sqlite3_column_type(_statement, column) == 5 ? null : sqlite3_column_int64(_statement, column);

    public string ColumnText(int column)
    {
        IntPtr pointer = sqlite3_column_text(_statement, column);
        return pointer == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(pointer) ?? "";
    }

    public byte[]? ColumnBlob(int column)
    {
        if (sqlite3_column_type(_statement, column) == 5) return null;
        int count = sqlite3_column_bytes(_statement, column);
        if (count < 0 || count > 8_000_000)
            throw new InvalidDataException("SQLite 原始观测长度超出可信范围");
        var data = new byte[count];
        if (count > 0) Marshal.Copy(sqlite3_column_blob(_statement, column), data, 0, count);
        return data;
    }

    public void Reset()
    {
        Check(sqlite3_reset(_statement), "重置语句");
        Check(sqlite3_clear_bindings(_statement), "清除绑定");
    }

    private void Check(int code, string action)
    {
        if (code == 0) return;
        throw new InvalidOperationException($"战绩数据库{action}失败（SQLite {code}：{database.Error()}）");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_statement == IntPtr.Zero) return;
        sqlite3_finalize(_statement);
        _statement = IntPtr.Zero;
    }

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_null(IntPtr statement, int index);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_blob(IntPtr statement, int index, byte[] data, int length, IntPtr destructor);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_bind_zeroblob(IntPtr statement, int index, int length);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_type(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_column_blob(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_column_bytes(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_reset(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_clear_bindings(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_finalize(IntPtr statement);
}
