using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System;
using LiKanhaiTools;

internal static class RegionSaveProbe
{
    public static void VerifyRestricted(string restrictedFile, Action<bool, string> assert)
    {
        string restricted = Path.GetDirectoryName(restrictedFile)!;
        using (var existing = File.Open(restrictedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
            assert(existing.CanWrite, "existing file is writable");
        bool cannotCreate = false;
        try
        {
            using var probe = new FileStream(Path.Combine(restricted, "must-not-exist.tmp"),
                FileMode.CreateNew, FileAccess.Write);
        }
        catch (UnauthorizedAccessException) { cannotCreate = true; }
        assert(cannotCreate, "permission fixture forbids directory file creation");
        VerifyExisting(restrictedFile, assert, "save succeeds without directory-create permission and creates no sidecar");
    }

    public static void VerifyExisting(string file, Action<bool, string> assert, string label)
    {
        var document = RegionIncomeService.Load(file);
        assert(document.Regions[305].Food != 1000, "fixture edit changes the original value");
        document.Regions[305].Food = 1000;
        byte[] before = File.ReadAllBytes(file);
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            bool rejected = false;
            try { RegionIncomeService.Save(document, file, false); }
            catch (IOException) { rejected = true; }
            assert(rejected && document.Regions[305].Food == 1000 && before.SequenceEqual(File.ReadAllBytes(file)),
                "blocked save keeps draft and file");
        }
        byte[] expected = RegionIncomeService.Build(document);
        RegionIncomeService.Save(document, file, false);
        assert(RegionIncomeService.Load(file).Regions[305].Food == 1000 &&
            expected.SequenceEqual(File.ReadAllBytes(file)) &&
            Directory.GetFileSystemEntries(Path.GetDirectoryName(file)!).Length == 1, label);
    }

    public static void SyntheticDraft(string directory, Action<bool, string> assert)
    {
        string file = Path.Combine(directory, "synthetic.s14");
        byte[] bytes = new byte[Math.Max(TacticDataService.TableEnd, RegionIncomeService.TableOffset +
            RegionIncomeService.RegionCount * RegionIncomeService.RecordSize)];
        System.Text.Encoding.ASCII.GetBytes(TacticDataService.HeaderMagic).CopyTo(bytes, TacticDataService.HeaderMagicOffset);
        for (int i = 0; i < RegionIncomeService.RegionCount; i++)
        {
            int at = RegionIncomeService.TableOffset + i * RegionIncomeService.RecordSize;
            bytes[at] = 65;
            bytes[at + 36] = (byte)(i % 51 + 1);
        }
        TacticDataService.WriteChecksum(bytes);
        File.WriteAllBytes(file, bytes);
        VerifyExisting(file, assert, "synthetic draft retried and read back without sidecars");
    }

    public static void Rollback(string path, Action<bool, string> assert)
    {
        var method = typeof(RegionIncomeService).GetMethod("WriteAndVerify", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (string mode in new[] { "restore", "silent", "throw" })
        {
            byte[] before = new byte[32], after = new byte[32];
            after[3] = after[12] = 1;
            File.WriteAllBytes(path, before);
            using (var file = new Interrupted(path, mode))
            {
                try
                {
                    method.Invoke(null, [file, before, after, new List<(int,int)> { (3,1), (12,1) }]);
                    throw new Exception("partial write accepted");
                }
                catch (TargetInvocationException e)
                {
                    if (mode == "restore")
                        assert(e.InnerException is IOException io && io.InnerException == file.Failure, mode);
                    else
                        assert(e.InnerException is AggregateException a && a.InnerExceptions.Count == 2 &&
                            a.InnerExceptions[0] == file.Failure && (mode == "silent"
                                ? a.InnerExceptions[1] is IOException mismatch && mismatch.Message.Contains("回退后回读不一致")
                                : a.InnerExceptions[1] == file.RollbackError), mode);
                }
            }
            if (mode != "restore") before[3] = 1;
            assert(before.SequenceEqual(File.ReadAllBytes(path)), mode + " final bytes");
        }
    }

    private sealed class Interrupted(string path, string mode)
        : FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
    {
        public readonly IOException Failure = new("partial");
        public readonly IOException RollbackError = new("restore");
        private int writes;
        public override void Write(byte[] buffer, int offset, int count)
        {
            if (++writes == 2) throw Failure;
            if (writes == 3 && mode == "silent") return;
            if (writes == 3 && mode == "throw") throw RollbackError;
            base.Write(buffer, offset, count);
        }
    }
}
