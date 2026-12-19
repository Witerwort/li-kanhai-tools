using System.Text;
using CityAdjacencyLauncher;
using LiKanhaiTools;

internal static class SharedDataContracts
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
        string maps = Directory.CreateDirectory(Path.Combine(root, "0000")).FullName;
        string scene = Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName;
        string[] files = [Path.Combine(maps, "Map.bin"), Path.Combine(maps, "MapEx.bin"), Path.Combine(scene, "fixdataex.s14")];
        byte[][] before = [new byte[774404], new byte[774404], Cities()];
        before[0][8] = before[1][774392] = 17;
        for (int i = 0; i < files.Length; i++)
        {
            File.WriteAllBytes(files[i], before[i]);
            string variant = Path.Combine(root, "关隘地区化备份", "地区化", Path.GetRelativePath(root, files[i]));
            Directory.CreateDirectory(Path.GetDirectoryName(variant)!);
            File.WriteAllBytes(variant, i == 2 ? before[i] : new byte[774404]);
        }

        bool rejected = false;
        using (File.Open(files[1], FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { GateService.Save(root, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { rejected = true; }
        }
        check(rejected && files.Select((file, i) => File.ReadAllBytes(file).SequenceEqual(before[i])).All(x => x),
            "F01 locked second map preserves all three files");
        bool tempClean = !Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories).Any();
        string dir = Directory.CreateDirectory(Path.Combine(root, "邻接切换备份")).FullName;
        string legacy = Path.Combine(dir, "fixdataex-20000101.s14");
        string backup = Path.Combine(dir, "fixdataex.s14");
        byte[] sentinel = [31, 45, 55];
        File.WriteAllBytes(legacy, sentinel);
        var store = new AdjacencyStore(root);
        store.Save(true);
        check(AdjacencyFile.Inspect(File.ReadAllBytes(files[2])).State == LinkState.Enabled, "F01 adjacency enabled");
        store.Save(false);
        check(File.ReadAllBytes(files[2]).SequenceEqual(before[2]) && File.ReadAllBytes(backup).SequenceEqual(before[2]),
            "F01 adjacency restores scenario and keeps fixed original");
        bool retained = File.Exists(legacy) && File.ReadAllBytes(legacy).SequenceEqual(sentinel)
            && Directory.GetFiles(dir).Length == 2;
        Console.WriteLine($"F01 locked gate cleanup={tempClean}, adjacency backup retention={retained}");
        check(tempClean, "F01 failed gate switch removes temporary files");
        check(retained, "F01 preserve prior backups without adding timestamped copies");
        VerifySnapshots(root, check);
    }

    private static void VerifySnapshots(string root, Action<bool, string> check)
    {
        byte[] foreign = [7, 8, 9];
        SharedDataFile Seed(string name, bool changed)
        {
            var row = new SharedDataFile(Path.Combine(root, name), [1], [changed ? (byte)2 : (byte)1]);
            File.WriteAllBytes(row.Path, row.Before);
            return row;
        }
        foreach (bool mixed in new[] { false, true })
        {
            var first = Seed("first", mixed);
            var same = Seed("same", false);
            bool rejected = false;
            try
            {
                SharedDataTransaction.Commit([first, same], "verify", mixed,
                    () => File.WriteAllBytes(same.Path, foreign));
            }
            catch (IOException e) when (e.Message.Contains(same.Path)) { rejected = true; }
            check(rejected && File.ReadAllBytes(first.Path).SequenceEqual(first.Before) &&
                File.ReadAllBytes(same.Path).SequenceEqual(foreign), $"F01 unchanged input conflict mixed={mixed}");
        }
        var a = Seed("a", true);
        var b = Seed("b", true);
        var c = Seed("c", true);
        var original = new IOException("verify");
        AggregateException? errors = null;
        try
        {
            SharedDataTransaction.Commit([a, b, c], "reverse", false, () =>
            {
                File.WriteAllBytes(b.Path, foreign);
                File.WriteAllBytes(c.Path, foreign);
                throw original;
            });
        }
        catch (IOException e) { errors = e.InnerException as AggregateException; }
        check(errors?.InnerExceptions is [var initial, var last, var middle] && ReferenceEquals(initial, original) &&
            last.Message.Contains(c.Path) && middle.Message.Contains(b.Path) &&
            File.ReadAllBytes(a.Path).SequenceEqual(a.Before) && File.ReadAllBytes(b.Path).SequenceEqual(foreign) &&
            File.ReadAllBytes(c.Path).SequenceEqual(foreign), "F01 reverse recovery preserves conflicts and original error");
    }

    private static byte[] Cities()
    {
        var bytes = new byte[355632];
        Encoding.ASCII.GetBytes("SN14SCEXVER0001\0").CopyTo(bytes, 4);
        foreach (var (id, name) in new[] { (31, "交趾"), (45, "昆明") })
        {
            int start = 0x70f + (id - 1) * 53;
            Encoding.Unicode.GetBytes(name).CopyTo(bytes, start);
            bytes[start + 39] = (byte)id;
        }
        int sum = 0;
        for (int i = 0x2f2; i < bytes.Length; i++) sum = (sum + bytes[i]) & 0xffff;
        var checksum = System.Numerics.BigInteger.ModPow(sum, 0xaa4d601, 0x3fde03a3);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(0x1cf), (uint)checksum);
        return bytes;
    }
}
