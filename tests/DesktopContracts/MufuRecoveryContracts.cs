using System.Buffers.Binary;
using System.Text;
using LiKanhaiTools;
using RulerSwitch;

internal static class MufuRecoveryContracts
{
    public static void Run(Action<bool, string> check)
    {
        var failures = new List<string>();
        foreach (string scenario in new[] { "null", "manifest", "two-locks" })
        {
            string root = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
            string dir = Directory.CreateDirectory(Path.Combine(root, "0010_SC")).FullName;
            string shared = Path.Combine(dir, "fixdataex.s14");
            string scene = Path.Combine(dir, "scedaex001.s14");
            string manifest = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "幕府协同备份")).FullName, "manifest.json");
            byte[] source = CreateShared();
            byte[] original = CreateScene(source);
            File.WriteAllBytes(shared, source);
            File.WriteAllBytes(scene, original);
            if (scenario == "null")
            {
                File.WriteAllText(manifest, "null\r\n");
                byte[] before = File.ReadAllBytes(manifest);
                bool rejected = false;
                try { MufuDataService.Apply(root, true); }
                catch (Exception e) when (e is InvalidDataException or IOException or System.Text.Json.JsonException)
                {
                    rejected = true;
                }
                if (!rejected || !File.ReadAllBytes(manifest).SequenceEqual(before))
                    failures.Add("null manifest accepted or modified");
            }
            else
            {
                var change = MufuDataService.Apply(root, true);
                check(!File.ReadAllBytes(shared).SequenceEqual(source) && !File.ReadAllBytes(scene).SequenceEqual(original),
                    "F01 changes reached both files");
                using var first = File.Open(manifest, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var second = scenario == "two-locks" ? File.Open(scene, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
                int errors = 0;
                try { change.Rollback(); }
                catch (AggregateException e) { errors = e.Flatten().InnerExceptions.Count; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { errors = 1; }
                if (errors != (second is null ? 1 : 2)) failures.Add(scenario + " rollback failures missing");
            }
            if (!File.ReadAllBytes(shared).SequenceEqual(source)) failures.Add(scenario + " shared not restored");
            if (scenario != "two-locks" && !File.ReadAllBytes(scene).SequenceEqual(original))
                failures.Add(scenario + " scene not restored");
        }
        check(failures.Count == 0, "F01 " + string.Join(", ", failures));
        Console.WriteLine("PASS F01 null manifest and independent reverse recovery");
    }

    private static byte[] CreateShared()
    {
        const int policies = 0x3aac2, effects = 0x4f2d5;
        var bytes = new byte[0x54000];
        Encoding.ASCII.GetBytes(TacticDataService.HeaderMagic).CopyTo(bytes, 4);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(policies - 4), 121);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(effects - 4), 101);
        Encoding.Unicode.GetBytes("政策").CopyTo(bytes, policies + 58 * 148);
        Encoding.Unicode.GetBytes("0").CopyTo(bytes, effects + 43 * 134);
        bytes[policies + 44 * 148 + 144] = 4;
        new byte[] { 37, 38, 39, 40, 41, 42 }.CopyTo(bytes, policies + 50 * 148 + 136);
        TacticDataService.WriteChecksum(bytes);
        return bytes;
    }

    private static byte[] CreateScene(byte[] shared)
    {
        const int officer = 0xabe8 + 363;
        var body = new byte[0x9d100];
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(0xabe4), 1651);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(0x9d0f9), 11);
        Encoding.Unicode.GetBytes("荀彧").CopyTo(body, officer);
        body[officer + 264] = 44;
        body[officer + 356] = 2;
        return [.. shared[..TacticDataService.BodyOffset], .. LwcCodec.Compress(body)];
    }
}
