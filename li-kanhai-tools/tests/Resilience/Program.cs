using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Interaction;

if (args is not [string revision] || revision.Length != 64 || !revision.All(Uri.IsHexDigit)) return 2;

static void Check(bool ok, string reason)
{
    if (!ok) throw new InvalidDataException(reason);
}

static async Task VerifyRecovery()
{
    var refresh = new RecordRefresh();
    var stale = refresh.Begin("stale");
    var current = refresh.Begin("latest");
    refresh.Complete(current, "new");
    refresh.Complete(stale, "old");
    Check(!refresh.Current(stale) && refresh.CanModify("latest", "new") &&
        !refresh.CanModify("stale", "old"), "out-of-order completion");
    using (var edit = refresh.TryReserve("latest", "new") ?? throw new Exception("reservation"))
    {
        var dir = Directory.CreateTempSubdirectory("kanhai-fault-");
        try
        {
            string path = Path.Combine(dir.FullName, "busy.txt");
            File.WriteAllText(path, "unchanged");
            using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try
                {
                    await edit.CommitAsync(async () =>
                    {
                        Check(refresh.Begin("latest").Blocked, "read during commit");
                        return await File.ReadAllTextAsync(path);
                    });
                    throw new Exception("file lock was not enforced");
                }
                catch (IOException) { }
            }
            Check(File.ReadAllText(path) == "unchanged", "reopen after fault");
        }
        finally { dir.Delete(true); }
    }
    Check(refresh.CanModify("latest", "new"), "release reservation");
    var delayed = refresh.Begin("latest");
    refresh.Invalidate();
    refresh.Complete(delayed, "late");
    Check(!refresh.Current(delayed) && !refresh.CanModify("latest", "late"), "exit invalidation");
}

try
{
    await VerifyRecovery();
    int rows = 10000;
    var table = new RecordTable(["name", "id"], [new(0, RecordFilterKind.Text, "name")],
        Enumerable.Range(0, rows).Select(i => new RecordRow
        {
            Texts = [$"group{i % 10} item{i}", i.ToString()], Numbers = [null, i]
        }).ToArray());
    var state = new RecordFilterState();
    var all = Enumerable.Range(0, rows).ToArray();
    double[] search = new double[100], sort = new double[100];
    for (int i = 0; i < search.Length; i++)
    {
        state.SetText(0, $"group{i % 10}");
        long started = Stopwatch.GetTimestamp();
        var filtered = RecordTableModel.Filter(table, state);
        search[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Check(filtered.Count == 1000 && filtered.All(index => index % 10 == i % 10), "search");
        bool descending = i % 2 != 0;
        started = Stopwatch.GetTimestamp();
        var sorted = RecordTableModel.Sort(table, all, 1, descending);
        sort[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Check(sorted.SequenceEqual(descending ? all.Reverse() : all), "sort");
    }
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        revision, rows, mode = "offline", cache = "single process, first call included",
        device = RuntimeInformation.OSDescription + "/" + Environment.ProcessorCount,
        arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
#if DEBUG
        configuration = "Debug",
#else
        configuration = "Release",
#endif
        samples = new { search, sort },
        checks = new[] { "out-of-order", "file-lock", "release-reservation", "invalidate" }
    }));
    Console.WriteLine("PASS 100 searches + 100 sorts, stale completion and locked file recovery (offline)");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex);
    return 1;
}
