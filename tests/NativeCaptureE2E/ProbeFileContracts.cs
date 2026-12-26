using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Probes;

internal static class ProbeFileContracts
{
    private const string Event = """
        {"event_type":"capture","observed_at":"2026-11-07T01:02:03Z","pid":1234,"victim_id":55,"unit_leader_id":66,"person_pointer":"0x20000000","unit_pointer":"0x10000200"}
        """;

    public static void Run(string root, Action<bool,string> check)
    {
        string db = Path.Combine(root, "sample.sqlite3");
        File.WriteAllText(db, "original database sentinel");
        string legacy = Path.Combine(root, "sample.session-1.123-abcd1234.capture-hooks.jsonl");
        File.WriteAllText(legacy, "legacy");
        string work = RecordFilePaths.Work(db);
        check(Path.GetDirectoryName(work) == Path.Combine(root, "采集工作") &&
            work != RecordFilePaths.Work(Path.Combine(root, "other.sqlite3")), "per-database session folders");
        static string[] Paths(ProbeWorkFiles files) =>
            [files.JsonlPath, files.GuardLogPath, files.WorkerLogPath, files.StartSignalPath, files.StopPath];
        static ProbeEventReader Reader(ProbeWorkFiles files) => new(files.JsonlPath, 1234, 0x10000000);
        ProbeWorkFiles Open()
        {
            var files = new ProbeWorkFiles(db, 1);
            string folder = Path.GetDirectoryName(files.JsonlPath)!;
            check(Path.GetDirectoryName(folder) == work &&
                Paths(files).All(path => Path.GetDirectoryName(path) == folder), "own isolated session");
            File.AppendAllText(files.WorkerLogPath, "READY capture=1 duel=1 pid=1234\n");
            File.AppendAllText(files.GuardLogPath, "GUARD READY\nGUARD COMPLETE\n");
            files.SignalStart();
            files.SignalStop("stop");
            check(Paths(files).All(File.Exists), "all five session files created");
            return files;
        }

        var active = Open();
        File.AppendAllText(active.JsonlPath, Event + "\n");
        foreach (string stream in new[] { "empty", "event", "calibration", "event" })
        {
            var files = Open();
            using var reader = Reader(files);
            if (stream == "calibration")
            {
                File.AppendAllText(files.JsonlPath, "{\"event_type\":\"unverified_defeat\",\"pid\":1234}\n");
                check(reader.ReadPending().Count == 0 && reader.Errors.Count == 0, "expected no-op marker");
            }
            if (stream == "event")
            {
                File.AppendAllText(files.JsonlPath, Event + "\n");
                check(reader.ReadPending().Count == 1, "complete final record consumed");
            }
            check(files.TryClean(reader, true, true, true) && !Directory.Exists(Path.GetDirectoryName(files.JsonlPath)),
                "successful stop removes only the completed session");
            check(Paths(active).All(File.Exists) && File.ReadAllText(active.JsonlPath) == Event + "\n" &&
                Directory.EnumerateDirectories(work).Count() == 1, "no normal session accumulation or neighbor cleanup");
        }
        Console.WriteLine("PASS clean stop, empty stream, consumed event, concurrent session and reuse");

        foreach (string issue in new[] { "abnormal", "child failure", "uncommitted", "unread", "tail",
                     "invalid", "appended", "rewritten", "guard error", "locked", "replaced", "foreign reader",
                     "unknown file", "truncated", "calibration mismatch", "altered stop" })
        {
            var files = Open();
            using var current = Reader(files);
            using var foreign = Reader(active);
            var reader = current;
            File.AppendAllText(files.JsonlPath, Event + "\n");
            if (issue != "unread") check(reader.ReadPending().Count == 1, "consume " + issue);
            switch (issue)
            {
                case "tail":
                    File.AppendAllText(files.JsonlPath, Event);
                    check(reader.ReadPending().Count == 0, "hold incomplete final line");
                    break;
                case "invalid":
                    File.AppendAllText(files.JsonlPath, "{bad}\n");
                    check(reader.ReadPending().Count == 0 && reader.Errors.Count != 0, "unparseable event");
                    break;
                case "appended": File.AppendAllText(files.JsonlPath, Event + "\n"); break;
                case "truncated":
                    File.WriteAllText(files.JsonlPath, "");
                    reader.ReadPending();
                    break;
                case "calibration mismatch":
                    File.AppendAllText(files.JsonlPath, "{\"event_type\":\"unverified_defeat\",\"pid\":9999}\n");
                    reader.ReadPending();
                    break;
                case "altered stop": File.WriteAllText(files.StopPath, "exit\n"); break;
                case "rewritten": File.WriteAllText(files.JsonlPath, Event.Replace("55", "44") + "\n"); break;
                case "guard error": File.AppendAllText(files.GuardLogPath, "【错误】失败\n"); break;
                case "unknown file": File.WriteAllText(Path.Combine(Path.GetDirectoryName(files.JsonlPath)!, "custom.txt"), "user"); break;
                case "replaced":
                    File.Move(files.WorkerLogPath, Path.Combine(root, "old-helper.log"));
                    File.WriteAllText(files.WorkerLogPath, "READY capture=1 duel=1 pid=1234\n");
                    break;
                case "foreign reader":
                    reader = foreign;
                    check(reader.ReadPending().Count == 1, "same content different session");
                    break;
            }
            var before = Paths(files).Select(File.ReadAllText).ToArray();
            using (var held = issue == "locked" ? File.Open(files.GuardLogPath, FileMode.Open, FileAccess.Read,
                FileShare.None) : null)
            {
                check(!files.TryClean(reader, issue != "abnormal", issue != "child failure", issue != "uncommitted"),
                    "retain session: " + issue);
            }
            check(Paths(files).All(File.Exists) && Paths(files).Select(File.ReadAllText).SequenceEqual(before),
                "all evidence intact: " + issue);
            Console.WriteLine("PASS retained files: " + issue);
        }
        check(File.ReadAllText(legacy) == "legacy" && File.ReadAllText(db) == "original database sentinel" &&
            Directory.EnumerateFiles(root, "*.capture-hooks.*").Single() == legacy, "legacy and database untouched");
    }

    public static void CheckJunctions(Action<bool, string> check)
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../fixtures/record-files-link"));
        if (!root.EndsWith(@"\outputs\dev\栗子看海工具\2.0.4\checks\fixtures\record-files-link", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Unexpected junction fixture");
        string db = Path.Combine(root, "sample.sqlite3");
        string target = Path.Combine(root, "empty");
        foreach (string group in new[] { "采集工作", "战绩备份" })
        {
            var link = new DirectoryInfo(Path.Combine(root, group));
            check(link.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                link.ResolveLinkTarget(true)?.FullName == target, "isolated junction");
            bool refused = false;
            try
            {
                if (group == "采集工作") _ = new ProbeWorkFiles(db, 7);
                else RecordFilePaths.EnsureDirectory(RecordFilePaths.Backups(db));
            }
            catch (IOException) { refused = true; }
            check(refused && !Directory.EnumerateFileSystemEntries(target).Any(), "junction rejected before writing " + group);
        }
    }
}
