using System.Text.Json;
using AcceptanceDrills;

int assertions = 0;
void Check(bool condition, string description)
{
    if (!condition) throw new InvalidOperationException(description);
    assertions++;
}

switch (args)
{
    case ["ai"]:
        const string original = """{"user":{"keep":[3,null,true]},"volume":17}""";
        Check(!AiOption.Read(original), "default");
        var writes = new List<string>();
        string enabled = AiOption.Set(original, true, writes.Add);
        Check(writes.SequenceEqual([enabled]) && AiOption.Read(enabled), "one write");
        using (var json = JsonDocument.Parse(enabled))
        {
            var root = json.RootElement;
            Check(root.GetProperty("aiOptimization").GetBoolean() && root.GetProperty("volume").GetInt32() == 17 &&
                JsonSerializer.Serialize(root.GetProperty("user")) == """{"keep":[3,null,true]}""", "preserve");
        }
        Check(!AiOption.Read(AiOption.Set(enabled, false, writes.Add)) && writes.Count == 2, "disable");
        int failures = 0;
        var disk = new IOException("full");
        try { AiOption.Set(enabled, false, _ => { failures++; throw disk; }); throw new Exception("failure swallowed"); }
        catch (IOException ex) when (ex == disk) { Check(failures == 1 && AiOption.Read(enabled), "no retry"); }
        try { AiOption.Set("{", true, writes.Add); throw new Exception("damaged JSON replaced"); }
        catch (JsonException) { Check(writes.Count == 2, "reject damage"); }
        break;
    case ["roster"]:
        (int Id, string? Name)[] rows = [(1, null), (4, "beta"), (2, "Alpha"), (3, "alpha"), (5, "gamma")];
        var before = rows.ToArray();
        var page = RosterDrill.Query(rows, "A", false, 2, 2, [4, 1, 3, 99]);
        Check(page.Total == 4 && page.Page.SequenceEqual([4, 5]), "filter then page");
        Check(page.Selected.SequenceEqual([3, 4]), "retain selected across pages");
        var all = RosterDrill.Query(rows, "", true, 1, 5, [1, 2]);
        Check(all.Page.SequenceEqual([5, 4, 2, 3, 1]) && all.Selected.SequenceEqual([2, 1]), "stable descending");
        var absent = RosterDrill.Query(rows, "missing", false, 1, 5, [1, 2]);
        Check(absent.Total == 0 && absent.Page.Length == 0 && absent.Selected.Length == 0, "empty");
        Check(before.SequenceEqual(rows), "unchanged source");
        var reload = RosterDrill.Query([(3, "Alpha"), (2, "alpha"), (5, "gamma")], "00", false, 1, 2, [4, 2, 3]);
        Check(reload.Page.SequenceEqual([3, 2]) && reload.Selected.SequenceEqual([3, 2]), "D4 search, reload and deselect");
        break;
    case ["version"]:
        var adapters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["v1.0"] = "one" };
        var ok = VersionDrill.Resolve("v1.0", adapters);
        Check(ok.Available && ok.Adapter == "one", "exact match");
        foreach (var invalid in new[] { "V1.0", "v1.0 ", "v1", "v2.0", "" })
        {
            var rejected = VersionDrill.Resolve(invalid, adapters);
            Check(!rejected.Available && rejected.Adapter is null && !string.IsNullOrWhiteSpace(rejected.Reason), "reject " + invalid);
        }
        Check(adapters.Count == 1 && adapters.Single().Key == "v1.0", "unchanged registry");
        adapters["v2.0"] = "two";
        Check(VersionDrill.Resolve("v1.0", adapters).Adapter == "one" &&
            VersionDrill.Resolve("v2.0", adapters).Adapter == "two", "extend without breaking the original");
        break;
    default:
        return 2;
}

Console.WriteLine($"PASS {args[0]} {assertions}");
return 0;
