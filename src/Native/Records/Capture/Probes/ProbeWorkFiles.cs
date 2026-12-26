using System.Text;

namespace LiKanhaiTools.Native.Records.Capture.Probes;

/// <summary>One private workspace. No enumeration of old sessions, even on startup.</summary>
internal sealed class ProbeWorkFiles
{
    private readonly string _directory;
    private readonly Dictionary<string, string> _created = [];

    internal ProbeWorkFiles(string databasePath, long sessionId)
    {
        string folder = RecordFilePaths.Work(databasePath);
        RecordFilePaths.Check(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        if (File.Exists(databasePath)) RecordFilePaths.Check(databasePath);
        RecordFilePaths.EnsureDirectory(folder);
        _directory = Path.Combine(folder, $"{sessionId}-{Guid.NewGuid():N}");
        RecordFilePaths.EnsureDirectory(_directory);
        string stem = Path.Combine(_directory, "capture-hooks");
        JsonlPath = stem + ".jsonl";
        StopPath = stem + ".stop";
        StartSignalPath = stem + ".go";
        WorkerLogPath = stem + ".helper.log";
        GuardLogPath = stem + ".guard.log";
        Create(JsonlPath);
        Create(WorkerLogPath);
        Create(GuardLogPath);
    }

    internal string JsonlPath { get; }
    internal string StopPath { get; }
    internal string StartSignalPath { get; }
    internal string WorkerLogPath { get; }
    internal string GuardLogPath { get; }

    internal void SignalStart() => Create(StartSignalPath, "start\n");
    internal void SignalStop(string reason) => Create(StopPath, reason + "\n");

    private void Create(string path, string? text = null)
    {
        RecordFilePaths.Check(_directory);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        _created.Add(path, RecordFilePaths.Identity(file));
        if (text != null) file.Write(Encoding.UTF8.GetBytes(text));
    }

    internal bool TryClean(ProbeEventReader reader, bool normalStop, bool childrenSucceeded, bool allCommitted)
    {
        if (!normalStop || !childrenSucceeded || !allCommitted || _created.Count != 5) return false;
        try
        {
            RecordFilePaths.Check(_directory);
            if (Directory.EnumerateFileSystemEntries(_directory).Any(item => !_created.ContainsKey(item))) return false;
            Dictionary<string, FileStream> files = [];
            try
            {
                foreach (var (path, identity) in _created)
                {
                    var file = RecordFilePaths.OpenExclusive(path);
                    files.Add(path, file);
                    if (RecordFilePaths.Identity(file) != identity) return false;
                }
                if (!reader.FullyConsumed(JsonlPath, files[JsonlPath]) ||
                    !Signal(files[StartSignalPath], "start\n") || !Signal(files[StopPath], "stop\n") ||
                    !CleanLog(files[WorkerLogPath], "READY capture=1 duel=1") ||
                    !CleanLog(files[GuardLogPath], "GUARD READY", "GUARD COMPLETE")) return false;
                foreach (var file in files.Values) RecordFilePaths.Retire(file);
            }
            finally
            {
                foreach (var file in files.Values) file.Dispose();
            }
            RecordFilePaths.Check(_directory);
            Directory.Delete(_directory, recursive: false);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            System.Diagnostics.Trace.TraceWarning("保留探针工作文件：" + error.Message);
            return false;
        }
    }

    private static bool Signal(FileStream stream, string expected)
    {
        if (stream.Length != expected.Length) return false;
        using var reader = new StreamReader(stream, Encoding.ASCII, false, 128, true);
        return reader.ReadToEnd() == expected;
    }

    private static bool CleanLog(FileStream stream, string ready, string? complete = null)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), true, 4096, true);
        bool started = false, finished = complete == null;
        while (reader.ReadLine() is string line)
        {
            if (line.Contains("【错误】", StringComparison.Ordinal) || line.Contains("失败", StringComparison.Ordinal)
                || line.Contains("failed", StringComparison.OrdinalIgnoreCase)) return false;
            started |= line.Contains(ready, StringComparison.Ordinal);
            if (started && complete != null && line.Contains(complete, StringComparison.Ordinal)) finished = true;
        }
        return started && finished;
    }
}
