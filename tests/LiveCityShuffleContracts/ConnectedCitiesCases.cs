using System.Diagnostics;
using LiKanhaiTools;

internal static class ConnectedCitiesCases
{
    // The 91 mutual city pairs found in both registered maps. Gate IDs are outside this graph.
    private const string RealEdges =
        "1-2,1-8,2-3,2-5,2-47,3-4,3-5,3-6,3-47,4-6,4-48,4-18,5-6,5-7,6-7,6-14,7-8,7-14,8-9," +
        "9-10,9-11,10-12,10-14,10-15,11-12,11-25,12-13,12-17,13-28,13-32,13-25,14-15,15-18,15-16," +
        "16-17,16-19,16-33,17-33,17-32,18-20,19-20,19-21,19-33,20-22,20-23,20-41,20-48,21-33,21-41," +
        "22-23,22-24,22-48,23-24,23-41,23-49,25-26,25-28,26-27,27-29,27-50,28-29,28-32,28-35,28-36," +
        "28-50,29-30,30-31,30-38,31-39,32-33,32-35,33-34,34-35,35-36,35-37,35-40,36-37,36-38,37-39," +
        "37-40,38-39,40-43,41-42,41-49,42-43,42-44,43-44,43-45,44-45,45-46,46-51";

    internal static void Run(Action<bool, string> check)
    {
        var line = Enumerable.Range(1, 10).ToArray();
        var chain = new CityShuffleCityGraph(line, Enumerable.Range(1, 9).Select(id => (id, id + 1)));
        check(chain.IsConnected([1, 2, 3, 4]) && chain.IsConnected([5]) && !chain.IsConnected([1, 2, 4, 5]),
            "Links propagate through the faction's own chain, but separate adjacent pairs do not qualify.");
        check(!chain.IsConnected([1, 3]), "A city owned by another faction cannot bridge two holdings.");
        CityShuffleFaction[] originals = [new(1, [1, 2, 3]), new(2, [4, 5, 6, 7]), new(3, [8, 9, 10])];
        var chainResults = new HashSet<string>();
        for (int seed = 0; seed < 12; seed++)
        {
            var draft = new CityShuffleDraft(originals, [new(501, 1)], line, null, chain);
            draft.DrawFactions(new Random(seed), avoidOriginal: false);
            var preview = draft.Snapshot();
            CheckAssignment(preview, chain, check);
            chainResults.Add(Key(preview));
            check(preview.Wanderers.Single().TargetCityId == 1, "Factions-only preserves wanderer placements.");
        }
        check(chainResults.Count > 1, "Different seeds can produce different valid partitions.");

        var allowVacant = new CityShuffleDraft([new(1, [1, 2])], [], line, [3, 4], chain);
        allowVacant.DrawFactions(new Random(0), includeEmpty: true, avoidOriginal: true);
        var moved = allowVacant.Snapshot().Factions.Single();
        check(moved.TargetCityIds.Order().SequenceEqual([3, 4]),
            "Avoid original uses the connected vacant pair when it permits all cities to leave the original group.");
        allowVacant.SetFactionLocked(1, true);
        allowVacant.DrawFactions(new Random(1), includeEmpty: false, avoidOriginal: true);
        check(allowVacant.Snapshot().Factions.Single().TargetCityIds.SequenceEqual(moved.TargetCityIds),
            "Locking the displayed group retains its empty-city destinations when the option is then cleared.");

        var thinCities = Enumerable.Range(1, 8).ToArray();
        var thinEdges = Enumerable.Range(1, 5).Select(id => (id, id + 1)).Append((7, 8)).ToArray();
        var thinGraph = new CityShuffleCityGraph(thinCities, thinEdges);
        var reserve = new CityShuffleDraft(
            [new(1, [1, 2, 3, 4, 7, 8]), new(2, [5, 6])], [], thinCities, null, thinGraph);
        reserve.DrawFactions(new Random(3), avoidOriginal: true);
        var reserved = reserve.Snapshot();
        CheckAssignment(reserved, thinGraph, check);
        check(reserved.Factions[0].TargetCityIds.Order().SequenceEqual(Enumerable.Range(1, 6)) &&
            reserved.Factions[1].TargetCityIds.Order().SequenceEqual([7, 8]),
            "A small faction's original pair cannot consume the only feasible six-city component.");

        var combinedCities = Enumerable.Range(1, 16).ToArray();
        var combinedGraph = new CityShuffleCityGraph(combinedCities,
            thinEdges.Concat(thinEdges.Select(edge => (edge.Item1 + 8, edge.Item2 + 8))));
        CityShuffleFaction[] mixed =
        [
            new(1, [1, 2, 3, 4, 7, 8]), new(2, [5, 6]),
            new(3, [9, 10, 11, 12, 15, 16]), new(4, [13, 14]),
        ];
        for (int seed = 0; seed < 4; seed++)
        {
            var combined = new CityShuffleDraft(mixed, [], combinedCities, null, combinedGraph);
            combined.DrawFactions(new Random(seed), avoidOriginal: seed % 2 == 0);
            CheckAssignment(combined.Snapshot(), combinedGraph, check);
        }

        var isolated = new CityShuffleCityGraph([1, 2, 3, 4], [(1, 2), (3, 4)]);
        var impossible = new CityShuffleDraft([new(1, [1, 2, 3, 4])], [new(502, 1)], [1, 2, 3, 4], null, isolated);
        var baseline = impossible.Snapshot();
        try
        {
            impossible.DrawAll(new Random(1));
            check(false, "An impossible connected draw must not be reported as success.");
        }
        catch (CityShufflePreflightException)
        {
            check(Key(impossible.Snapshot()) == Key(baseline) &&
                impossible.Snapshot().Wanderers.SequenceEqual(baseline.Wanderers),
                "No connected solution keeps the prior faction and wanderer previews.");
        }
        impossible.DrawWanderers(new Random(1));
        check(Key(impossible.Snapshot()) == Key(baseline), "Wanderer-only still works when no connected faction result exists.");

        var guarded = new CityShuffleDraft(originals, [], line, null, chain);
        var invalid = guarded.Snapshot() with
        {
            Factions =
            [
                guarded.Snapshot().Factions[0] with { TargetCityIds = [4, 6, 8] },
                guarded.Snapshot().Factions[1] with { TargetCityIds = [1, 2, 3, 5] },
                guarded.Snapshot().Factions[2] with { TargetCityIds = [7, 9, 10] },
            ]
        };
        try
        {
            CityShuffleDraft.PlanFactionMoves(invalid, originals, [], chain);
            check(false, "Commit must refuse a forged disconnected mapping even with correct counts and no duplicate cities.");
        }
        catch (Exception error) when (error is InvalidDataException or CityShufflePreflightException)
        {
            check(true, "Commit rejects disconnected destination groups.");
        }

        var edges = RealEdges.Split(',').Select(edge =>
        {
            var parts = edge.Split('-');
            return (int.Parse(parts[0]), int.Parse(parts[1]));
        }).ToArray();
        var cityIds = Enumerable.Range(1, 51).ToArray();
        var real = new CityShuffleCityGraph(cityIds, edges);
        int[][] grouping =
        [
            [25, 28, 36, 37], [7, 14, 15, 18], [13, 32, 34, 35], [40, 42, 43, 45],
            [3, 4, 6, 47], [16, 17, 19, 33], [10, 11, 12], [30, 31, 38],
            [20, 22, 41], [26, 27, 29], [1, 2, 8], [23, 24, 49],
            [5], [9], [21], [39], [44], [48],
        ];
        int[] empty = [46, 50, 51];
        var connected = grouping.Select((group, index) => new CityShuffleFaction(index + 1, group)).ToArray();
        check(connected.All(faction => real.IsConnected(faction.CityIds)), "The full-map fixture has a known connected packing.");
        var watch = Stopwatch.StartNew();
        var variants = new HashSet<string>();
        for (int seed = 0; seed < 8; seed++)
        {
            var draft = new CityShuffleDraft(connected, [new(501, 25)], cityIds, empty, real);
            draft.SetFactionLocked(1, true);
            draft.DrawFactions(new Random(seed), includeEmpty: seed % 2 == 0, avoidOriginal: seed % 2 != 0);
            var preview = draft.Snapshot();
            CheckAssignment(preview, real, check);
            check(preview.Factions[0].TargetCityIds.SequenceEqual(grouping[0]), "The whole locked connected group retains its displayed destinations.");
            check(seed % 2 == 0 || !preview.Factions.SelectMany(row => row.TargetCityIds).Intersect(empty).Any(),
                "Turning off empty cities avoids unused empty destinations.");
            variants.Add(Key(preview));
        }
        check(variants.Count > 1, "Real 3/4-city mixed assignments retain random variety.");

        var scatteredCities = cityIds.Except(empty).OrderBy(id => id * 17 % 53).ToArray();
        int cursor = 0;
        var scattered = grouping.Select((group, i) =>
        {
            var targets = scatteredCities.Skip(cursor).Take(group.Length).ToArray();
            cursor += group.Length;
            return new CityShuffleFaction(i + 1, targets);
        }).ToArray();
        check(scattered.Take(12).All(faction => !real.IsConnected(faction.CityIds)), "Every initial multi-city faction is disconnected in the repair fixture.");
        var repair = new CityShuffleDraft(scattered, [], cityIds, empty, real);
        repair.DrawFactions(new Random(17), avoidOriginal: true);
        CheckAssignment(repair.Snapshot(), real, check);

        CityShuffleFaction[] late =
        [
            new(1, Enumerable.Range(1, 24).ToArray()), new(2, [25, 26, 27]),
            new(3, [30, 31]), new(4, [39]), new(5, [44]), new(6, [48]),
        ];
        int[] unused = cityIds.Except(late.SelectMany(faction => faction.CityIds)).ToArray();
        for (int seed = 0; seed < 4; seed++)
        {
            var draft = new CityShuffleDraft(late, [], cityIds, unused, real);
            draft.DrawFactions(new Random(seed), includeEmpty: seed % 2 != 0, avoidOriginal: false);
            CheckAssignment(draft.Snapshot(), real, check);
        }
        int[][] fourLarge =
        [
            [5, 6, 14, 15, 16, 17, 19, 20, 22, 23, 24, 33, 48],
            [21, 31, 37, 39, 40, 41, 42, 43, 44, 45, 46, 49, 51],
            [1, 2, 3, 4, 7, 8, 9, 11, 18, 25, 26, 27, 47],
            [10, 12, 13, 28, 29, 30, 32, 34, 35, 36, 38, 50],
        ];
        int[][] twoLarge =
        [
            [1, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 21, 25, 26, 27, 28, 32, 33, 34, 35, 36, 38, 50],
            [2, 3, 4, 5, 18, 19, 20, 22, 23, 24, 29, 30, 31, 37, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 51],
        ];
        VerifyLargePartition(fourLarge, cityIds, real, check);
        VerifyLargePartition(twoLarge, cityIds, real, check);
        int[] largeVacancies = [50, 51];
        var withVacancies = twoLarge.Select((group, i) =>
            new CityShuffleFaction(i + 1, group.Except(largeVacancies).ToArray())).ToArray();
        check(withVacancies.Select(faction => faction.CityIds.Count).SequenceEqual([24, 25]) &&
            withVacancies.All(faction => real.IsConnected(faction.CityIds)),
            "The real graph also has two connected late-game holdings and two vacant leaf cities.");
        for (int seed = 0; seed < 4; seed++)
        {
            var draft = new CityShuffleDraft(withVacancies, [], cityIds, largeVacancies, real);
            bool includeVacancies = seed % 2 == 0;
            draft.DrawFactions(new Random(seed), includeEmpty: includeVacancies, avoidOriginal: false);
            var preview = draft.Snapshot();
            CheckAssignment(preview, real, check);
            check(includeVacancies || !preview.Factions.SelectMany(row => row.TargetCityIds).Intersect(largeVacancies).Any(),
                "Multiple large forces do not consume vacant cities when the option is off.");
        }
        Console.WriteLine($"F10 real city graph connected draw elapsed {watch.ElapsedMilliseconds} ms");
        check(watch.Elapsed < TimeSpan.FromSeconds(20), "The real 51-city covered cases finish inside a generous regression bound.");
    }

    private static void VerifyLargePartition(int[][] witness, int[] cities, CityShuffleCityGraph graph,
        Action<bool, string> check)
    {
        var connected = witness.Select((group, index) => new CityShuffleFaction(index + 1, group)).ToArray();
        check(connected.All(faction => graph.IsConnected(faction.CityIds)), "Independent witness proves this large full-map packing is solvable.");
        var alreadyConnected = new CityShuffleDraft(connected, [], cities, null, graph);
        var before = Key(alreadyConnected.Snapshot());
        var results = new HashSet<string>();
        for (int seed = 0; seed < 3; seed++)
        {
            alreadyConnected.DrawFactions(new Random(seed), avoidOriginal: false);
            CheckAssignment(alreadyConnected.Snapshot(), graph, check);
            results.Add(Key(alreadyConnected.Snapshot()));
        }
        check(results.Any(result => result != before) && results.Count > 1,
            "An already connected set of large competing forces still offers varied redistributions.");

        var shuffled = cities.OrderBy(city => 17 * city % 53).ToArray();
        int cursor = 0;
        var scattered = witness.Select((group, index) =>
        {
            var cityIds = shuffled.Skip(cursor).Take(group.Length).ToArray();
            cursor += group.Length;
            return new CityShuffleFaction(index + 1, cityIds);
        }).ToArray();
        check(scattered.All(faction => !graph.IsConnected(faction.CityIds)),
            "The large-force repair fixture starts with enclaves in every force.");
        var repair = new CityShuffleDraft(scattered, [], cities, null, graph);
        repair.DrawFactions(new Random(74), avoidOriginal: true);
        CheckAssignment(repair.Snapshot(), graph, check);
    }

    private static void CheckAssignment(CityShufflePreview preview, CityShuffleCityGraph graph, Action<bool, string> check)
    {
        var assigned = preview.Factions.SelectMany(row => row.TargetCityIds).ToArray();
        check(assigned.Length == assigned.Distinct().Count() && preview.Factions.All(row =>
            row.OriginalCityIds.Count == row.TargetCityIds.Count && graph.IsConnected(row.TargetCityIds)),
            "Every published group keeps its count, is connected, and has exclusive destinations.");
    }

    private static string Key(CityShufflePreview preview) =>
        string.Join(";", preview.Factions.Select(row => string.Join(",", row.TargetCityIds.Order())));
}
