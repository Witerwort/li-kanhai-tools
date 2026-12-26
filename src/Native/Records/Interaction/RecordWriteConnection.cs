using System.Runtime.InteropServices;
using System.Text;

namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>
/// Writable SQLite handle used only by explicit destructive actions (delete/repair). It never
/// touches the database without a caller-supplied backup and transaction.
/// </summary>
internal sealed class RecordWriteConnection : IDisposable
{
    private const int SqliteOk = 0, SqliteRow = 100, SqliteDone = 101;
    private const int OpenReadWrite = 0x00000002;
    private IntPtr _handle;

    private RecordWriteConnection(IntPtr handle) => _handle = handle;

    public static RecordWriteConnection Open(string databasePath)
    {
        string path = Path.GetFullPath(databasePath);
        if (!File.Exists(path)) throw new IOException($"战绩数据库不存在：{path}");
        int code = sqlite3_open_v2(Utf8(path), out IntPtr handle, OpenReadWrite, IntPtr.Zero);
        if (code != 0)
        {
            string detail = handle == IntPtr.Zero ? "SQLite 无详细信息" :
                Marshal.PtrToStringUTF8(sqlite3_errmsg(handle)) ?? "SQLite 无详细信息";
            if (handle != IntPtr.Zero) sqlite3_close(handle);
            throw new IOException($"无法以可写方式打开战绩数据库（SQLite {code}）：{detail}");
        }
        sqlite3_busy_timeout(handle, 5000);
        return new RecordWriteConnection(handle);
    }

    public void Execute(string sql)
    {
        int code = sqlite3_exec(_handle, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out IntPtr error);
        if (code == SqliteOk) return;
        string detail = error == IntPtr.Zero ? ErrorMessage() : Marshal.PtrToStringUTF8(error) ?? ErrorMessage();
        if (error != IntPtr.Zero) sqlite3_free(error);
        throw Failure(code, "执行数据库操作", detail);
    }

    public long ExecuteScalar(string sql, params (int Index, object? Value)[] parameters)
    {
        using var query = Prepare(sql);
        Bind(query, parameters);
        return query.Step() ? query.Int64(0) : 0;
    }

    public NativeWriteStatement Prepare(string sql)
    {
        int code = sqlite3_prepare_v2(_handle, Utf8(sql), -1, out IntPtr statement, IntPtr.Zero);
        if (code != SqliteOk) throw Failure(code, "准备数据库操作", ErrorMessage());
        return new NativeWriteStatement(this, statement);
    }

    public void Begin() => Execute("BEGIN IMMEDIATE");
    public void Commit() => Execute("COMMIT");
    public void Rollback() => Execute("ROLLBACK");

    internal static void Bind(NativeWriteStatement statement, params (int Index, object? Value)[] parameters)
    {
        foreach (var (index, value) in parameters)
        {
            switch (value)
            {
                case null: statement.BindNull(index); break;
                case long number: statement.BindInt64(index, number); break;
                case int number: statement.BindInt64(index, number); break;
                case string text: statement.BindText(index, text); break;
                default:
                    throw new ArgumentException($"不支持的参数类型：{value.GetType().Name}", nameof(parameters));
            }
        }
    }

    /// <summary>
    /// Copy the live database through SQLite's online backup API so a delete/repair has a
    /// consistent restore point. Falls back to a plain file copy if the API is unavailable.
    /// </summary>
    public string BackupTo(string backupPath, bool strict = false, Action<FileStream>? created = null)
    {
        string target = strict ? Path.GetFullPath(backupPath) : BackupTarget(backupPath);
        using var reservation = strict ? new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.ReadWrite) : null;
        if (reservation != null) created?.Invoke(reservation);
        try
        {
            int code = sqlite3_open_v2(Utf8(target), out IntPtr destination, OpenReadWrite | 0x00000004, IntPtr.Zero);
            if (code != 0)
            {
                if (destination != IntPtr.Zero) sqlite3_close(destination);
                throw Failure(code, "创建备份数据库", ErrorMessage());
            }
            try
            {
                IntPtr backup = sqlite3_backup_init(destination, Utf8("main"), _handle, Utf8("main"));
                if (backup == IntPtr.Zero)
                    throw Failure(0, "初始化数据库备份", ErrorMessage());
                int step = sqlite3_backup_step(backup, -1);
                int finished = sqlite3_backup_finish(backup);
                if (finished != SqliteOk) throw Failure(finished, "完成数据库备份", ErrorMessage());
                if (step != SqliteDone)
                    throw Failure(step, "写入数据库备份", ErrorMessage());
            }
            finally
            {
                sqlite3_close(destination);
            }
            return target;
        }
        catch (EntryPointNotFoundException) when (!strict)
        {
            // winsqlite3 on very old Windows builds may not export the backup API.
            if (File.Exists(target)) File.Delete(target);
            string source = Marshal.PtrToStringUTF8(sqlite3_db_filename(_handle, Utf8("main"))) ?? "";
            if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
                throw new IOException("无法确定数据库文件路径，已取消操作。");
            File.Copy(source, target);
            return target;
        }
    }

    private static string BackupTarget(string backupPath)
    {
        string target = Path.GetFullPath(backupPath);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        // Two actions inside the same second must not overwrite each other's restore point.
        if (File.Exists(target))
        {
            string extension = Path.GetExtension(target);
            string stem = target[..^extension.Length];
            for (int index = 1; index < 1000 && File.Exists(target); index++)
            {
                string candidate = $"{stem}-{index}{extension}";
                if (!File.Exists(candidate)) target = candidate;
            }
        }
        if (File.Exists(target)) throw new IOException($"备份文件已存在：{target}");
        return target;
    }

    internal RecordWriteException Failure(int code, string action, string detail) =>
        new($"{(action)}失败（SQLite {code}）：{detail}");

    private string ErrorMessage() => _handle == IntPtr.Zero ? "SQLite 无详细信息" :
        Marshal.PtrToStringUTF8(sqlite3_errmsg(_handle)) ?? "SQLite 无详细信息";

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        sqlite3_close(_handle);
        _handle = IntPtr.Zero;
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
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern void sqlite3_free(IntPtr memory);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_backup_init(IntPtr destination, byte[] destinationName,
        IntPtr source, byte[] sourceName);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_backup_step(IntPtr backup, int pages);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_backup_finish(IntPtr backup);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr sqlite3_db_filename(IntPtr db, byte[] name);

    internal static class Api
    {
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
        [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int sqlite3_bind_null(IntPtr statement, int index);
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

internal sealed class RecordWriteException(string message) : Exception(message);

internal sealed class NativeWriteStatement(RecordWriteConnection db, IntPtr handle) : IDisposable
{
    private const int SqliteRow = 100, SqliteDone = 101;
    private IntPtr _handle = handle;

    public void BindInt64(int index, long value) =>
        Check(RecordWriteConnection.Api.sqlite3_bind_int64(_handle, index, value), "绑定参数");

    public void BindText(int index, string value)
    {
        byte[] bytes = RecordWriteConnection.Utf8(value);
        Check(RecordWriteConnection.Api.sqlite3_bind_text(_handle, index, bytes, bytes.Length - 1, new IntPtr(-1)),
            "绑定参数");
    }

    public void BindNull(int index) =>
        Check(RecordWriteConnection.Api.sqlite3_bind_null(_handle, index), "绑定参数");

    public bool Step()
    {
        int code = RecordWriteConnection.Api.sqlite3_step(_handle);
        return code switch
        {
            SqliteRow => true,
            SqliteDone => false,
            _ => throw db.Failure(code, "读取数据库", "SQLite 执行失败"),
        };
    }

    public long Int64(int column) => RecordWriteConnection.Api.sqlite3_column_int64(_handle, column);
    public long? NullableInt64(int column) =>
        RecordWriteConnection.Api.sqlite3_column_type(_handle, column) == 5 ? null : Int64(column);
    public string? Text(int column) =>
        Marshal.PtrToStringUTF8(RecordWriteConnection.Api.sqlite3_column_text(_handle, column));

    private void Check(int code, string action)
    {
        if (code != 0) throw db.Failure(code, action, "SQLite 执行失败");
    }

    public void Dispose()
    {
        if (_handle == IntPtr.Zero) return;
        RecordWriteConnection.Api.sqlite3_finalize(_handle);
        _handle = IntPtr.Zero;
    }
}
