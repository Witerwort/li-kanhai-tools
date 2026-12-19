using System.Text.Json;
using LiKanhaiTools;

internal static class PolicyEditorContracts
{
    public static async Task Run(Action<bool,string> check)
    {
        const string config = "fixture/policy.json", preset = "fixture/personal.json";
        var model = new CapacityViewModel();
        int[] given = Enumerable.Repeat(2, 30).ToArray(), cap = Enumerable.Repeat(6, 30).ToArray();
        var reads = new List<string>();
        (int[] Initial, int[] Maximum) Read(string path)
        {
            reads.Add(path);
            return (given, cap);
        }
        var first = model.Load(config, preset, path => path == config, Read);
        check(reads.SequenceEqual([config]) && first.Initial[0] == 2 && first.Maximum[29] == 6, "S1 prefer explicit");
        first.Initial[0] = 0;
        first.Maximum[29] = 7;
        var restored = model.Restore(() => (given, cap));
        restored.Initial[1] = 4;
        check(given.All(x => x == 2) && cap.All(x => x == 6), "S2 independent input arrays");
        reads.Clear();
        model.Load(config, preset, _ => false, Read);
        check(reads.SequenceEqual([preset]), "S1 absent config");
        reads.Clear();
        try
        {
            model.Load(config, preset, _ => true, path =>
            {
                reads.Add(path);
                throw new InvalidDataException("corrupt");
            });
            throw new Exception("S1 failed load accepted");
        }
        catch (InvalidDataException ex) when (ex.Message == "corrupt")
        {
            check(reads.SequenceEqual([config]), "S1 no fallback after failure");
        }

        for (int i = 0; i < 30; i++)
        {
            model.Update(0, i, "1");
            model.Update(1, i, "6");
        }
        var targets = new List<string>();
        void Write(string path, int[] initial, int[] maximum)
        {
            targets.Add(path);
            check(initial.Length == 30 && maximum.Length == 30 && initial.All(x => x == 1) &&
                maximum.All(x => x == 6), "S3 validated snapshot");
        }
        var personal = model.Save(true, config, preset, Write);
        personal.Initial[1] = 5;
        model.Save(false, config, preset, Write);
        check(targets.SequenceEqual([preset, config]) && model.Snapshot().Initial[1] == 1, "S3 save target");
        model.Update(0, 2, "7");
        try { model.Save(false, config, preset, Write); throw new Exception("S3 initial higher than final"); }
        catch (ArgumentException) { check(targets.Count == 2, "S3 invalid snapshot never saved"); }

        var defaults = VersionDllService.DefaultWeights;
        var hidden = SettingsGuard.WeightRows(false, defaults);
        var shown = SettingsGuard.WeightRows(true, defaults);
        int[] ids = [1,2,3,4,5,6,7,8,9,10,11,12,13,14,19,20,21,22,23,24,28,29,30,31,32,37,38,39,40,41,42,43];
        int[] expected = [10,10,5,5,8,8,5,8,6,10,7,7,5,3,8,6,7,7,2,6,10,8,3,7,8,6,3,5,5,2,6,6];
        check(hidden.Select(x => x.Id).SequenceEqual(ids[..^1]) && shown.Select(x => x.Id).SequenceEqual(ids),
            "S4 visible effects");
        check(shown.Select(x => x.Default).SequenceEqual(expected) && shown.Last().Name == "幕府协同" &&
            shown.GroupBy(x => x.Group).Select(g => g.Count()).SequenceEqual([8,6,6,5,7]), "S4 defaults and groups");

        var scanned = new List<string>();
        var names = ShellViewModel.LegacyComponents("fixture", path => { scanned.Add(path); return true; });
        check(names.SequenceEqual([@"features\bili", @"features\records", "B站今日牢房查询.exe",
            "WarRecordSystem.exe", "WarRecordEngine.exe"]) && scanned.All(p => p.StartsWith(@"fixture\")) &&
            scanned.Distinct().Count() == 5, "S5 known components once");
        check(!ShellViewModel.LegacyComponents("fixture", _ => false).Any(), "S5 no residual components");
        check(!ShellViewModel.GameRunning([]) && !ShellViewModel.GameRunning(["otherSAN14PK_SC", "SAN14PK"]) &&
            ShellViewModel.GameRunning(["other", "san14pk_sc_1"]) && ShellViewModel.GameRunning(["SAN14PK_TC"]),
            "S6 existing running prefixes");
        for (int mask = 0; mask < 64; mask++)
        {
            bool On(int bit) => (mask & bit) != 0;
            var draft = new SettingsDraft
            {
                Percent040 = On(1), TacticReduction = On(2), Confusion = On(4),
                Morale = On(8), Range = On(16), OfficerSelection = On(32)
            };
            var effects = draft.SelectedEffects(1, 2, 4, 8, 16, 32);
            check(effects.Order().SequenceEqual(new[] { 1, 2, 4, 8, 16, 32 }.Where(On)),
                $"S6 exact feature mapping {mask}");
        }
        check(ShellViewModel.LegacyHint("fixture", _ => false) == null &&
            ShellViewModel.LegacyHint("fixture", path => path.EndsWith("WarRecordEngine.exe"))
                ?.Contains("WarRecordEngine.exe") == true, "S5 bind and clear");
        int[] points = [1, 8, 32, 71, 90, 100];
        var copy = SettingsGuard.CurveDefaults(points);
        check(copy.SequenceEqual(points) && !ReferenceEquals(points, copy), "S4 independent curve");
        foreach (int[] invalid in new int[][] { [], [1, 2, 3, 4, 5, 0], [1, 2, 3, 4, 5, 101] })
        {
            try { SettingsGuard.CurveDefaults(invalid); throw new Exception("invalid curve accepted"); }
            catch (ArgumentException) { check(true, "S4 invalid default refused"); }
        }
        var launches = new List<(string, string)>();
        string Launch(string exe) => ShellViewModel.StartGame("fixture", exe, path => path == "synthetic.exe",
            (root, app) => launches.Add((root, app)));
        check(Launch("").Contains("请先选择") && Launch("missing.exe").Contains("请先选择") &&
            launches.Count == 0, "S6 missing target");
        check(Launch("synthetic.exe") == "游戏已启动。" && launches.SequenceEqual([("fixture", "synthetic.exe")]),
            "S6 synthetic launch arguments");
        check(ShellViewModel.StartGame("fixture", "synthetic.exe", _ => true,
            (_, _) => throw new IOException("fixture")) == "启动失败：fixture", "S6 launch failure");
        var shell = new ShellViewModel();
        int attempts = 0, errors = 0;
        var offer = new ShellUpdate("offline", false, () => { }, (_, _) =>
        {
            attempts++;
            throw new InvalidOperationException("unexpected preparation");
        });
        await shell.CheckUpdatesAsync(true, () => Task.FromResult<ShellUpdate?>(offer), _ => ShellUpdateChoice.Install);
        check(!await shell.DownloadUpdateAsync(false, () => ShellViewModel.GameRunning(["san14pk_tc"]),
            _ => errors++) && !shell.IsDownloading && errors == 1 && attempts == 0, "S6 no download during game");

        string failure = "";
        check(!await shell.DownloadUpdateAsync(false, () => throw new IOException("synthetic process failure"),
            reason => failure = reason) && failure == "synthetic process failure" &&
            !shell.IsDownloading && attempts == 0, "S6 uncertain running state blocks preparation");

        var directory = Directory.CreateTempSubdirectory("kanhai-policy-check-");
        string file = Path.Combine(directory.FullName, "synthetic.json");
        try
        {
            File.WriteAllText(file, "{\"external\":13}");
            check(PolicyCapacity.Load(file).Initial[0] == 3, "S1 absent section uses built-in capacity");
            string zeros = JsonSerializer.Serialize(new int[30]);
            foreach (var malformed in new[] { "[]", "null", "{broken", "{\"policyCapacity\":null}",
                "{\"policyCapacity\":{\"Initial\":[99],\"Maximum\":[2],\"unknown\":\"safe\"},\"external\":13}",
                "{\"policyCapacity\":{\"Initial\":" + zeros + "}}",
                "{\"policyCapacity\":{\"Maximum\":" + zeros + "}}",
                JsonSerializer.Serialize(new { policyCapacity = new { Initial = Enumerable.Repeat(7, 30), Maximum = new int[30] } }) })
            {
                File.WriteAllText(file, malformed);
                var original = File.ReadAllBytes(file);
                bool readFailed = false, writeFailed = false;
                try { PolicyCapacity.Load(file); }
                catch (Exception error) when (error is InvalidDataException or JsonException) { readFailed = true; }
                try { PolicyCapacity.Save(file, new PolicyCapacity()); }
                catch (Exception error) when (error is InvalidDataException or JsonException) { writeFailed = true; }
                check(readFailed && writeFailed && original.SequenceEqual(File.ReadAllBytes(file)),
                    "S1/S3 preserve corrupt document " + malformed);
            }
        }
        finally
        {
            File.Delete(file);
            directory.Delete();
        }
        Console.WriteLine("PASS S1-S6 isolated policy editor");
    }
}
