using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records;
using LiKanhaiTools.Native.Records.Interaction;

internal static class HistoryReplay
{
    [StructLayout(LayoutKind.Explicit, Size = 52)]
    private struct Information { [FieldOffset(40)] public uint Links; }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Information info);

    private static void Require(bool ok, string stage)
    {
        if (!ok) throw new InvalidDataException(stage);
    }

    private static void Validate(string path)
    {
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        var work = new DirectoryInfo(Environment.CurrentDirectory);
        Require(checks?.Name == "checks" && checks.Parent?.Parent?.Name == "栗子看海工具" &&
            work.Parent?.FullName == Path.Combine(checks.FullName, "fixtures") &&
            work.Name.StartsWith("gate-", StringComparison.Ordinal) &&
            path == Path.Combine(work.FullName, "work.sqlite3"), "work path");
        for (string? p = path; p != null; p = Path.GetDirectoryName(p))
            Require(!File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint), "link");
        Require(work.EnumerateFileSystemInfos().All(f => f.Name is "work.sqlite3" or "build.log"), "unexpected files");
        using var file = File.OpenRead(path);
        Require(GetFileInformationByHandle(file.SafeFileHandle, out var info) && info.Links == 1 &&
            Convert.ToHexString(SHA256.HashData(file)).Equals(Environment.GetEnvironmentVariable("KANHAI_HISTORY_COPY_SHA256"),
                StringComparison.OrdinalIgnoreCase), "copy digest");
    }

    public static int Run(string path)
    {
        try
        {
            Validate(path);
            var read = new RecordReadService(path);
            var campaign = read.ListCampaigns().First(c => Count(path, c.Id) >= 2);
            var summary = read.GetSummary(campaign.Name);
            Require(summary.Campaign.Id == campaign.Id, "ambiguous campaign");
            var details = new RecordDetailService(path).GetBattleDetails(campaign.Name, 500);
            CheckRows(path, campaign, summary, details);
            CheckPages(details);
            Validate(path);
            string failed = Path.Combine(Environment.CurrentDirectory, "abort.sqlite3");
            File.Copy(path, failed);
            Abort(failed, campaign, summary, details);
            var change = new RecordDeleteService(path).DeleteBattleEvents([details[0].Id, details[1].Id]);
            Require(change.DeletedEvents == 2 && change.BackupPath != null &&
                Count(path, campaign.Id) + 2 == Count(change.BackupPath, campaign.Id) &&
                new RecordDetailService(path).GetBattleDetails(campaign.Name, 1).FirstOrDefault()?.Id ==
                    details.Skip(2).FirstOrDefault()?.Id, "delete");
            CheckRows(change.BackupPath!, campaign, summary, details);
            string restored = Path.Combine(Environment.CurrentDirectory, "restore.sqlite3");
            File.Copy(change.BackupPath!, restored);
            CheckRows(restored, campaign, summary, details);
            Console.WriteLine($"summary, details={details.Count}, rollback, backup and restored copy verified");
            Console.WriteLine("PASS records-history");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL records-history " + error.GetType().Name +
                (error is InvalidDataException ? " " + error.Message : ""));
            return 1;
        }
    }

    private static long Count(string path, long campaign)
    {
        using var db = new RecordReadService(path).Open();
        using var q = db.Prepare("SELECT count(*) FROM battle_events WHERE campaign_id=?1");
        q.BindInt64(1, campaign);
        Require(q.Step(), "count");
        return q.Int64(0);
    }

    private static void CheckRows(string path, RecordCampaign campaign, RecordSummary summary,
        IReadOnlyList<BattleDetailRow> rows)
    {
        var reader = new RecordReadService(path);
        Require(reader.GetSummary(campaign.Name) == summary &&
            new RecordDetailService(path).GetBattleDetails(campaign.Name, 500).SequenceEqual(rows), "readback");
        var events = reader.GetRecentBattleEvents(campaign.Name, 500);
        Require(rows.Count == Math.Min(500, Count(path, campaign.Id)) &&
            events.Select(e => (e.Id,e.Kind,e.ObservedAtUtc)).SequenceEqual(rows.Select(r => (r.Id,r.Kind,r.ObservedAtUtc))),
            "detail order");
        using var db = reader.Open();
        using var q = db.Prepare("SELECT kind,count(*) FROM battle_events WHERE campaign_id=?1 GROUP BY kind");
        q.BindInt64(1, campaign.Id);
        var groups = new Dictionary<string,long>();
        while (q.Step()) groups.Add(q.Text(0)!, q.Int64(1));
        Require(summary.Captures == groups.GetValueOrDefault("capture") &&
            summary.CityFalls == groups.GetValueOrDefault("city_fall") &&
            summary.Duels == groups.GetValueOrDefault("duel"), "summary counts");
    }

    private static void CheckPages(IReadOnlyList<BattleDetailRow> rows)
    {
        var pages = new ListQuery<BattleDetailRow> { PageSize = rows.Count > 50 ? 50 : rows.Count - 1 };
        var all = new List<long>();
        for (int offset = 0; offset < rows.Count; offset += pages.PageSize)
        {
            var page = pages.Apply(rows);
            Require(page.Count == Math.Min(pages.PageSize, rows.Count - offset), "page length");
            all.AddRange(page.Select(r => r.Id));
            pages.Move(1);
        }
        Require(pages.Pages >= 2 && !pages.HasNext && pages.HasPrevious &&
            all.SequenceEqual(all.Distinct().OrderDescending()) && all.SequenceEqual(rows.Select(r => r.Id)), "paging");
        Console.WriteLine($"pages={pages.Pages}, pageSize={pages.PageSize}");
    }

    private static void Abort(string path, RecordCampaign campaign, RecordSummary summary,
        IReadOnlyList<BattleDetailRow> rows)
    {
        long id = rows[1].Id;
        Fx.Exec(path, $"CREATE TRIGGER probe_abort BEFORE DELETE ON battle_events WHEN OLD.id={id} " +
            "BEGIN SELECT RAISE(ABORT,'fixture rollback'); END;");
        var before = SHA256.HashData(File.ReadAllBytes(path));
        try
        {
            new RecordDeleteService(path).DeleteBattleEvents([rows[0].Id, id]);
            throw new InvalidDataException("missing rollback");
        }
        // NativeWriteStatement.Step preserves SQLITE_CONSTRAINT but omits the trigger message.
        catch (RecordWriteException e) when (e.Message.Contains("SQLite 19）")) { }
        Require(before.SequenceEqual(SHA256.HashData(File.ReadAllBytes(path))), "partial commit");
        CheckRows(path, campaign, summary, rows);
        string backup = Directory.GetFiles(Environment.CurrentDirectory, "abort.sqlite3.kanhai-*.sqlite3").Single();
        CheckRows(backup, campaign, summary, rows);
    }
}
