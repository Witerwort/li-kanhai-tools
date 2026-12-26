using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>Only newly created artifacts in this database's private directories can be retired.</summary>
internal static class RecordFilePaths
{
    internal static string Work(string database) => Location(database, "采集工作");
    internal static string Backups(string database) => Location(database, "战绩备份");

    private static string Location(string database, string group)
    {
        string key = CaptureDatabaseLock.MutexName(database)[^16..];
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(database))!, group, key);
    }

    internal static void EnsureDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            string parent = Path.GetDirectoryName(path) ?? throw new IOException("战绩目录不存在。");
            EnsureDirectory(parent);
            Directory.CreateDirectory(path);
        }
        Check(path);
    }

    internal static void Check(string path)
    {
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("战绩工作文件和自动备份不支持链接文件或联接目录。");
    }

    // A replacement under the same name, including a hard link, must never inherit ownership.
    internal static string Identity(FileStream file)
    {
        if (!GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1 ||
            (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.ReadOnly)) != 0)
            throw new IOException("无法确认工作文件或备份的唯一身份。");
        return $"{info.Volume:X8}{info.IndexHigh:X8}{info.IndexLow:X8}{info.CreatedHigh:X8}{info.CreatedLow:X8}";
    }

    // Verify and retire the very same exclusive handle. Never close and delete by name.
    internal static FileStream OpenExclusive(string path)
    {
        Check(path);
        const uint readAndDelete = 0x80010000, openExisting = 3, openReparsePoint = 0x00200000;
        var handle = CreateFileW(path, readAndDelete, 0, IntPtr.Zero, openExisting, openReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            handle.Dispose();
            throw new IOException("文件正在使用或无法独占。");
        }
        try { return new FileStream(handle, FileAccess.Read); }
        catch { handle.Dispose(); throw; }
    }

    internal static void Retire(FileStream file)
    {
        const int disposition = 4;
        uint delete = 1;
        if (!SetFileInformationByHandle(file.SafeFileHandle, disposition, ref delete, sizeof(uint)))
            throw new IOException("系统未允许回收工作文件或旧备份。");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        internal FileAttributes Attributes;
        internal uint CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
        internal uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll")]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int type, ref uint value, uint size);
}
