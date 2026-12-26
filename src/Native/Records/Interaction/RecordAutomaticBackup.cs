using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using LiKanhaiTools.Native.Records.Capture;

namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>One retention group for the three delete operations and repair, separate from compaction.</summary>
internal sealed class RecordAutomaticBackup : IDisposable
{
    private sealed record Proof(string Database, string Name, string FileId, string ProofId, string Digest, string Status);
    private const int Keep = 3;
    private readonly string _database;
    private readonly long _revision;
    private readonly string _directory;
    private readonly Mutex _lease;
    private readonly FileStream _snapshot;
    private readonly FileStream _marker;
    private readonly Proof _proof;
    internal string BackupPath { get; }

    internal RecordAutomaticBackup(string database, string action, RecordWriteConnection source)
    {
        RecordFilePaths.Check(database);
        _database = database;
        _directory = RecordFilePaths.Backups(database);
        _lease = new Mutex(false, CaptureDatabaseLock.MutexName(database) + ".Backups", out bool acquired);
        try
        {
            if (!acquired) throw new IOException("此战绩库正在备份，请稍后重试。");
            RecordFilePaths.EnsureDirectory(_directory);
            string stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff", CultureInfo.InvariantCulture);
            string name = $"{action}-{stamp}-{Guid.NewGuid():N}.sqlite3";
            BackupPath = Path.Combine(_directory, name);
            string? identity = null;
            _revision = source.ExecuteScalar("PRAGMA data_version");
            source.BackupTo(BackupPath, strict: true, created: file => identity = RecordFilePaths.Identity(file));
            RecordFilePaths.Check(BackupPath);
            using (var copy = RecordWriteConnection.Open(BackupPath))
            using (var check = copy.Prepare("PRAGMA quick_check"))
                if (!check.Step() || check.Text(0) != "ok" || check.Step())
                    throw new InvalidDataException("战绩备份未通过完整性检查，未执行操作。");

            // Keep this exact, verified file read-only until the caller has committed or rolled back.
            _snapshot = new FileStream(BackupPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (identity == null || identity != RecordFilePaths.Identity(_snapshot) || HasCompanion(BackupPath))
                    throw new IOException("无法确认新备份完整，未执行操作。");
                _marker = new FileStream(BackupPath + ".owner", FileMode.CreateNew, FileAccess.Write, FileShare.None);
                try
                {
                    _proof = new Proof(database, name, identity, RecordFilePaths.Identity(_marker),
                        Convert.ToHexString(SHA256.HashData(_snapshot)), "pending");
                    WriteProof(_proof);
                }
                catch
                {
                    _marker.Dispose();
                    throw;
                }
            }
            catch
            {
                _snapshot.Dispose();
                throw;
            }
        }
        catch
        {
            _lease.Dispose();
            throw;
        }
    }

    private void WriteProof(Proof proof)
    {
        _marker.Position = 0;
        JsonSerializer.Serialize(_marker, proof);
        _marker.SetLength(_marker.Position);
        _marker.Flush(true);
    }

    internal void Begin(RecordWriteConnection db)
    {
        try { db.Begin(); }
        catch
        {
            // No business statement ran. Never evict successful restore points here.
            Complete(false);
            throw;
        }
        // Capture is allowed to continue during backup and integrity checking.
        // Once the write lock is held, refuse to delete rows absent from that restore point.
        try
        {
            if (db.ExecuteScalar("PRAGMA data_version") != _revision)
                throw new InvalidOperationException("备份期间战绩已变化，未执行操作。请稍后重试。");
        }
        catch
        {
            Rollback(db);
            throw;
        }
    }

    internal void Rollback(RecordWriteConnection db)
    {
        try { db.Rollback(); }
        catch (RecordWriteException error)
        {
            // An unknown outcome must retain its recovery point, without displacing any other.
            System.Diagnostics.Trace.TraceWarning("战绩回滚未确认：" + error.Message);
            return;
        }
        Complete(false);
    }

    public void Dispose()
    {
        _marker.Dispose();
        _snapshot.Dispose();
        _lease.Dispose();
    }

    private static bool HasCompanion(string path)
    {
        foreach (string suffix in new[] { "-journal", "-wal", "-shm" })
        {
            try { _ = File.GetAttributes(path + suffix); return true; }
            catch (FileNotFoundException) { }
        }
        return false;
    }

    private static bool ExpectedName(string path, out DateTime created)
    {
        created = default;
        var name = Path.GetFileNameWithoutExtension(path);
        int stamp = name.Length - 54;
        return stamp > 1 && name[stamp - 1] == '-' && name[^33] == '-' &&
            name[..(stamp - 1)] is "delete-events" or "delete-campaign" or "delete-siege-damage" or "repair" &&
            Guid.TryParseExact(name.AsSpan(name.Length - 32), "N", out _) &&
            DateTime.TryParseExact(name.AsSpan(stamp, 21), "yyyyMMddHHmmssfffffff", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out created);
    }

    private static Proof? ReadProof(FileStream marker, string path, string database)
    {
        if (marker.Length > 65536) return null;
        var proof = JsonSerializer.Deserialize<Proof>(marker);
        return proof != null && proof.Name == Path.GetFileName(path) &&
            string.Equals(database, proof.Database, StringComparison.OrdinalIgnoreCase) &&
            proof.ProofId == RecordFilePaths.Identity(marker) ? proof : null;
    }

    internal static IReadOnlyList<string> List(string database)
    {
        string folder = RecordFilePaths.Backups(database);
        if (!Directory.Exists(folder)) return [];
        string[] files;
        try
        {
            RecordFilePaths.Check(folder);
            files = Directory.GetFiles(folder, "*.sqlite3");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("无法显示自动备份目录：" + error.Message);
            return [];
        }
        List<string> paths = [];
        foreach (string path in files)
        {
            if (!ExpectedName(path, out _) || !File.Exists(path + ".owner")) continue;
            try
            {
                RecordFilePaths.Check(path);
                RecordFilePaths.Check(path + ".owner");
                using var marker = File.OpenRead(path + ".owner");
                using var snapshot = File.OpenRead(path);
                if (ReadProof(marker, path, database) is { } proof &&
                    proof.FileId == RecordFilePaths.Identity(snapshot)) paths.Add(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                System.Diagnostics.Trace.TraceWarning("无法显示此自动备份：" + error.Message);
            }
        }
        return paths;
    }

    // Cleanup has no authority over the completed operation. Skip unverified, changed, busy or active files.
    internal void Complete(bool succeeded)
    {
        try
        {
            WriteProof(_proof with { Status = succeeded ? "committed" : "rolled-back" });
            RecordFilePaths.Check(_directory);
            var ordered = Directory.EnumerateFiles(_directory, "*.sqlite3")
                .Where(file => !file.Equals(BackupPath, StringComparison.OrdinalIgnoreCase))
                .Select(file => (Path: file, At: ExpectedName(file, out var at) ? at : DateTime.MinValue))
                .Where(item => item.At != DateTime.MinValue)
                .OrderByDescending(item => item.At).ThenByDescending(item => item.Path, StringComparer.Ordinal);
            int retained = 1;
            foreach (var item in ordered)
            {
                try
                {
                    string file = item.Path;
                    if (!File.Exists(file + ".owner") || HasCompanion(file)) continue;
                    using var lease = CaptureDatabaseLock.ReserveMaintenance(file);
                    using var marker = RecordFilePaths.OpenExclusive(file + ".owner");
                    if (ReadProof(marker, file, _database) is not { } proof) continue;
                    // A confirmed rollback only replaces the previous failed snapshot.
                    // The next success recovers all older verified rollback copies.
                    bool committed = proof.Status == "committed";
                    if (committed ? !succeeded : proof.Status != "rolled-back") continue;
                    using var snapshot = RecordFilePaths.OpenExclusive(file);
                    if (proof.FileId != RecordFilePaths.Identity(snapshot) ||
                        proof.Digest != Convert.ToHexString(SHA256.HashData(snapshot)) || HasCompanion(file)) continue;
                    if (committed && retained++ < Keep) continue;
                    RecordFilePaths.Retire(snapshot);
                    RecordFilePaths.Retire(marker);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                    InvalidOperationException or JsonException)
                {
                    System.Diagnostics.Trace.TraceWarning("保留无法核实或正在使用的历史备份：" + error.Message);
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning("无法轮换战绩备份，已保留：" + error.Message);
        }
    }
}
