using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LiKanhaiTools;
using LiKanhaiTools.Native.Game;
using static LiKanhaiTools.Native.Game.NativeGameReader;

// A test-only implementation in the existing friend assembly. Reader delegates are never invoked.
public static class SyntheticLiveSession
{
    public static object Create(Func<Type, bool, Task<object>> reply) => new Fake(reply);

    private sealed class Fake(Func<Type, bool, Task<object>> reply) : ILiveSession<NativeGameReader>
    {
        public async Task<T> ReadAsync<T>(int processId, Func<NativeGameReader,T> read) =>
            (T)await reply(typeof(T), false);

        public async Task<T> WriteAsync<T>(int processId, Func<NativeGameReader,T> write) =>
            (T)await reply(typeof(T), true);

        public async Task<T> ForGameAsync<T>(string path, bool writable, Func<NativeGameReader,T> apply) =>
            (T)await reply(typeof(T), writable);
    }
}

internal static class LivePageContracts
{
    public static async Task RandomOfficersAsync(Action<bool,string> check)
    {
        var level = LiveFields.Single(field => field.Offset == 0x1BA);
        var record = RandomRecord(1);
        var write = PlanLiveEdits(record, new Dictionary<LiveField,string> { [level] = "5" }, null, 200, null).Single();
        check(FormatLiveField(record, level) == "1" && write.Offset == 0x1BA && write.After is [5],
            "F10 policy level must be one byte, independent of 0x1BB");
        RandomTraitOrder(check);
        RandomFields(check);
        RandomAbilityRanges(check);
        RandomPolicyPool(check);
        RandomTacticPool(check);
        RandomSelections(check);
        RandomBatch(check);
        RandomScope(check);
        await RandomSessionsAsync(check);
    }

    private static void RandomPolicyPool(Action<bool,string> check)
    {
        const int policyTable = 0x78478, recordStart = 0x100000, recordSize = 0xB0;
        byte[] memory = new byte[0x21B2C5];
        var pinned = GCHandle.Alloc(memory, GCHandleType.Pinned);
        try
        {
            long start = pinned.AddrOfPinnedObject().ToInt64();
            void Pointer(int slot, int target) => BitConverter.GetBytes(start + target).CopyTo(memory, slot);
            Convert.FromHexString("488D561C").CopyTo(memory, 0x21B2C1);
            Pointer(0x2000 - sizeof(long), 0x3000);
            BitConverter.GetBytes(0x4000).CopyTo(memory, 0x3000 + 12);
            Encoding.ASCII.GetBytes(".?AVCPolicyData@@\0").CopyTo(memory, 0x4000 + 16);
            for (int id = 0; id <= 120; id++)
            {
                int row = recordStart + id * recordSize;
                Pointer(policyTable + id * sizeof(long), row);
                Pointer(row, 0x2000);
                string name = id switch { 0 or 6 => "无效", 5 => "", 17 or 120 => "政策", _ => "测试政策" };
                Encoding.Unicode.GetBytes(name)
                    .CopyTo(memory, row + 0x10);
            }
            int FirstEffect(int id) => recordStart + id * recordSize + 0x98;
            memory[FirstEffect(1)] = 1;
            memory[FirstEffect(4)] = 101;
            memory[FirstEffect(5)] = memory[FirstEffect(6)] = 1;
            memory[FirstEffect(36) + 1] = 2;
            memory[FirstEffect(120)] = 100;

            // Point the native reader at pinned bytes in the test runner's own process.
            var readerType = typeof(NativeGameReader);
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            var reader = (NativeGameReader)RuntimeHelpers.GetUninitializedObject(readerType);
            using var process = Process.GetCurrentProcess();
            readerType.GetField("_handle", members)!.SetValue(reader, process.SafeHandle);
            readerType.GetField("_moduleBase", members)!.SetValue(reader, start);
            readerType.GetField("_root", members)!.SetValue(reader, start);
            var readPool = readerType.GetMethod("ReadRandomPool", members)!;
            OfficerRandomPool Load(OfficerRandomOptions request) =>
                (OfficerRandomPool)readPool.Invoke(reader, [request])!;
            var options = new OfficerRandomOptions { Policy = true };
            var pool = Load(options);
            check(pool.Policies.SequenceEqual([1, 120]),
                $"F10 policy pool must exclude effectless rows. Actual: {string.Join(",", pool.Policies)}");

            var original = RandomRecord(1);
            original[0x185] = 17;
            int[] drawn = Enumerable.Range(0, 32).Select(seed =>
                (int)PlanOfficerRandom(original, options, pool, new Random(seed), 200).Single().After[0])
                .Distinct().Order().ToArray();
            check(drawn.SequenceEqual([1, 120]), "F10 policy randomization retains both usable policy IDs");
            memory[FirstEffect(1)] = memory[FirstEffect(120)] = 0;
            var empty = Load(options);
            check(empty.Policies.Length == 0, "F10 changed policy definitions produce a refreshed empty pool");
            RejectRandom(check, () => PlanOfficerRandom(original, options, empty, new Random(1), 200),
                "effectless policy pool cannot produce a write plan");
            memory[0x21B2C1] = 0;
            check(Load(new() { PolicyLevel = new(4, 4) }).Policies.Length == 0,
                "F10 policy level alone does not access the policy definition table");
        }
        finally
        {
            pinned.Free();
        }
    }

    private static void RandomAbilityRanges(Action<bool,string> check)
    {
        var original = RandomRecord(1);
        var options = new OfficerRandomOptions
        {
            AbilityRanges = new(Leadership: new(4, 7), Intelligence: new(112, 115), Charisma: new(67, 67))
        };
        byte[] Draw(OfficerRandomOptions request, int seed)
        {
            var result = original.ToArray();
            foreach (var edit in PlanOfficerRandom(original, request, RandomPool, new Random(seed), 200))
            {
                check(edit.After.Length == 1 && edit.Offset is 0x124 or 0x126 or 0x128,
                    "F10 per-ability plan writes only selected ability bytes");
                edit.After.CopyTo(result, edit.Offset);
            }
            return result;
        }
        foreach (int seed in Enumerable.Range(0, 16))
        {
            var absolute = Draw(options, seed);
            check(absolute[0x124] is >= 4 and <= 7 && absolute[0x126] is >= 112 and <= 115 && absolute[0x128] == 67,
                "F10 independent absolute bounds");
            var relative = Draw(options with
            {
                AbilityRanges = new(Leadership: new(0, 10, true, 3, 6), Intelligence: new(0, 4, true, 89, 91),
                    Charisma: new(0, 1, true, 40, 77))
            }, seed);
            check(relative[0x124] is >= 3 and <= 6 && relative[0x126] is >= 89 and <= 91 && relative[0x128] == 77,
                "F10 independent relative bounds, including nonoverlap");
            foreach (var result in new[] { absolute, relative })
                check(result.Where((_, offset) => offset is not (0x124 or 0x126 or 0x128)).SequenceEqual(
                    original.Where((_, offset) => offset is not (0x124 or 0x126 or 0x128))),
                    "F10 unchecked strength, politics, and adjacent fields retain original bytes");
        }
        RejectRandom(check, () => (options with { AbilityRanges = new() }).Validate(), "all five abilities unselected");
        RejectRandom(check, () => (options with { AbilityRanges = new(Strength: new(80, 79)) }).Validate(),
            "one selected ability has reversed bounds");
        var remaining = PlanOfficerRandom(original, new()
        {
            AbilityRanges = new(Strength: new(26, 26), Politics: new(88, 88))
        }, RandomPool, new Random(1), 200);
        check(remaining.Select(edit => (edit.Offset, edit.After.Single())).SequenceEqual(
            new (int, byte)[] { (0x125, 26), (0x127, 88) }), "F10 strength and politics select their own ability slots");
    }

    private static void RandomTacticPool(Action<bool,string> check)
    {
        const int table = 0x76C00, recordStart = 0x100000, stride = 0x100;
        byte[] memory = new byte[0x21BC87];
        var pinned = GCHandle.Alloc(memory, GCHandleType.Pinned);
        try
        {
            long start = pinned.AddrOfPinnedObject().ToInt64();
            void Pointer(int slot, int target) => BitConverter.GetBytes(start + target).CopyTo(memory, slot);
            Convert.FromHexString("498D571A").CopyTo(memory, 0x21BC65);
            Convert.FromHexString("498D5740488BCE").CopyTo(memory, 0x21BC80);
            Pointer(0x2000 - sizeof(long), 0x3000);
            BitConverter.GetBytes(0x4000).CopyTo(memory, 0x3000 + 12);
            Encoding.ASCII.GetBytes(".?AVCTacticsData@@\0").CopyTo(memory, 0x4000 + 16);
            for (int id = 0; id <= 200; id++)
            {
                int row = recordStart + id * stride;
                Pointer(table + id * sizeof(long), row);
                Pointer(row, 0x2000);
                Encoding.Unicode.GetBytes(id == 3 ? "" : "战法").CopyTo(memory, row + 0x10);
            }
            int Category(int id) => recordStart + id * stride + 0x40;
            memory[Category(1)] = memory[Category(3)] = 1;
            memory[Category(2)] = 10;
            memory[Category(200)] = 7;

            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            var readerType = typeof(NativeGameReader);
            var reader = (NativeGameReader)RuntimeHelpers.GetUninitializedObject(readerType);
            using var process = Process.GetCurrentProcess();
            readerType.GetField("_handle", members)!.SetValue(reader, process.SafeHandle);
            readerType.GetField("_moduleBase", members)!.SetValue(reader, start);
            readerType.GetField("_root", members)!.SetValue(reader, start);
            var readPool = readerType.GetMethod("ReadRandomPool", members)!;
            var options = new OfficerRandomOptions { Tactics = true, TacticCount = new(2, 2) };
            OfficerRandomPool Load() => (OfficerRandomPool)readPool.Invoke(reader, [options])!;
            var pool = Load();
            check(pool.Tactics.SequenceEqual([1, 200]),
                $"F10 tactic pool excludes named empty slots like T27 and keeps initialized high IDs. Actual: {string.Join(",", pool.Tactics.Take(12))} (count {pool.Tactics.Length})");
            var original = RandomRecord(1);
            var edit = PlanOfficerRandom(original, options, pool, new Random(1), 200).Single();
            check(edit.Offset == 0x168 && edit.After.Where(id => id != 0).Order().SequenceEqual(new byte[] { 1, 200 }),
                "F10 tactic write plan uses both registered definitions, including initialized T200");
            memory[Category(1)] = memory[Category(200)] = 0;
            var empty = Load();
            check(empty.Tactics.Length == 0, "F10 removed tactic definitions disappear from the pool");
            RejectRandom(check, () => PlanOfficerRandom(original, options, empty, new Random(1), 200),
                "F10 empty tactic pool rejects a positive draw");
            var clear = PlanOfficerRandom(original, options with { TacticCount = new(0, 0) }, empty, new Random(1), 200).Single();
            check(clear.Offset == 0x168 && clear.After.All(id => id == 0), "F10 zero-count tactic draw can clear existing slots");
            memory[0x21BC80] = 0;
            try
            {
                Load();
                check(false, "F10 mismatched tactic category instruction rejected");
            }
            catch (TargetInvocationException error) when (error.InnerException is NotSupportedException)
            {
                check(true, "F10 mismatched tactic category instruction rejected");
            }
            var abilityOnly = (OfficerRandomPool)readPool.Invoke(reader,
                [new OfficerRandomOptions { AbilityRanges = new(Strength: new(10, 20)) }])!;
            check(abilityOnly.Tactics.Length == 0, "F10 ability-only plan skips incompatible tactic layout");
        }
        finally
        {
            pinned.Free();
        }
    }

    private static void RandomScope(Action<bool,string> check)
    {
        var battle = new LiveBattle(1,2,3,4,5,6,200);
        var options = new OfficerRandomOptions { PolicyLevel = new(5,5) };
        LiveOfficerRow Row(ushort id, byte state = 4, int force = 1, int city = 1) =>
            new(id, "同名", state, city, "城") { ForceId = force };
        LiveOfficerRow[] eligible = [Row(1), Row(1000,7), Row(3001), Row(3150,8)];
        var catalog = new LiveOfficerCatalog(battle,
            [..eligible, Row(9,9), Row(3002,0), Row(3,7,46), Row(4,7,1,47), Row(2001), Row(4001), Row(5001), Row(5101)], []);
        check(options.IncludeHistorical && options.IncludeCustom && options.ExcludedIds.Length == 0,
            "F10 initial scope includes historical and custom");
        check(RandomRoster(catalog).SequenceEqual(eligible), "F10 category boundaries, foreign and unavailable rows");
        RequireRandomRoster(catalog, catalog with { Officers = [..eligible.Reverse(), Row(19) with { Name = " " }] });
        RejectRandom(check, () => RandomRoster(catalog with { Officers = [..eligible, Row(1)] }), "duplicate ID");
        foreach (var bad in new ushort[][] { [0], [4], [1001], [2], [1,1], [3002], [3151] })
            RejectRandom(check, () => SelectTargets(catalog, options with { ExcludedIds = bad }), "invalid exclusions");
        var snapshots = eligible.Select(row => new LiveOfficerSnapshot(battle, row.Id, RandomRecord(row.Id,row.Status))).ToArray();
        var baseBytes = snapshots.ToDictionary(row => row.Id, row => row.Bytes.ToArray());
        foreach (bool history in new[] { false, true })
        foreach (bool custom in new[] { false, true })
        for (int mask = 0; mask < 16; mask++)
        {
            var omitted = eligible.Where((_, i) => (mask & (1 << i)) != 0).Select(row => row.Id).ToArray();
            var request = options with { IncludeHistorical = history, IncludeCustom = custom, ExcludedIds = omitted };
            var expected = eligible.Where(row => (row.Id <= 1000 ? history : custom) && !omitted.Contains(row.Id))
                .Select(row => row.Id).ToArray();
            (ushort Id, LiveOfficerWrite Edit)[] Plan() =>
                PlanOfficerRandomBatch(battle, snapshots, request, RandomPool, new Random(10));
            if (expected.Length == 0)
            {
                RejectRandom(check, () => SelectTargets(catalog, request), "empty preview");
                RejectRandom(check, () => Plan(), "empty batch");
                continue;
            }
            var preview = SelectTargets(catalog, request).Select(row => row.Id);
            var edits = Plan();
            check(preview.SequenceEqual(expected) && edits.Select(e => e.Id).SequenceEqual(expected),
                "F10 same IDs through preview and batch");
            var memory = snapshots.ToDictionary(p => p.Id, p => p.Bytes.ToArray());
            ApplyOfficerRandomBatch(edits, () => RequireRandomRoster(catalog, catalog),
                (id, change) => memory[id].AsSpan(change.Offset, change.Before.Length).ToArray(),
                (id, change, bytes) => bytes.CopyTo(memory[id], change.Offset));
            foreach (var row in snapshots)
            {
                var bytes = baseBytes[row.Id].ToArray();
                if (expected.Contains(row.Id)) bytes[0x1BA] = 5;
                check(bytes.SequenceEqual(memory[row.Id]) && row.Bytes.SequenceEqual(baseBytes[row.Id]),
                    "F10 excluded rows and unrelated bytes untouched");
            }
        }
        foreach (ushort id in new ushort[] { 0, 1001, 2001, 3000, 3151, 4001, 5001, 5101, 65535 })
            check(!OfficerRandomRules.Included(id, options), "F10 outside participating ranges " + id);
        foreach (var changed in new[]
        {
            catalog with { Battle = battle with { Year = 201 } },
            catalog with { Battle = battle with { ProcessStarted = 777 } },
            catalog with { Officers = eligible.Skip(1).ToArray() },
            catalog with { Officers = [..eligible, Row(20)] },
            catalog with { Officers = [eligible[0] with { Name = "改名" }, ..eligible.Skip(1)] },
            catalog with { Officers = [eligible[0] with { Status = 9 }, ..eligible.Skip(1)] }
        })
        {
            int writes = 0;
            var jobs = PlanOfficerRandomBatch(battle, snapshots, options, RandomPool, new Random(2));
            try
            {
                ApplyOfficerRandomBatch(jobs, () => RequireRandomRoster(catalog, changed),
                    (_, edit) => edit.Before, (_, _, _) => writes++);
                throw new Exception("F10 accepted stale roster");
            }
            catch (IOException) { check(writes == 0, "F10 stale roster blocks write"); }
        }
    }

    private static byte[] RandomRecord(ushort id, byte state = 4)
    {
        var record = new byte[0x200];
        BitConverter.GetBytes(id).CopyTo(record, 0x10);
        record[0x11E] = state;
        record[0x120] = 99;
        new byte[] { 0, 30, 90, 200, 255 }.CopyTo(record, 0x124);
        new byte[] { 1, 0, 2, 0, 3, 0, 99, 0 }.CopyTo(record, 0x150);
        BitConverter.GetBytes(0x8000000Bu).CopyTo(record, 0x164);
        new byte[] { 1, 2, 3 }.CopyTo(record, 0x168);
        record[0x185] = record[0x1BA] = 1;
        record[0x1BB] = 0x7F;
        short[] hearts = [-20, -10, 0, 20, 0, 0, 10, 20, 0, -10, 20, 10];
        Buffer.BlockCopy(hearts, 0, record, 0x1A2, 24);
        return record;
    }

    private static readonly OfficerRandomPool RandomPool = new(
        new Dictionary<int,byte> { [1] = 3, [2] = 1, [3] = 2, [4] = 3, [5] = 1, [355] = 2 },
        Enumerable.Range(10, 10).ToArray(), [120]);

    private static void RandomFields(Action<bool,string> check)
    {
        var original = RandomRecord(1);
        var before = original.ToArray();
        byte[] Draw(OfficerRandomOptions options, Func<int,bool> allowed, int seed = 121)
        {
            var edits = PlanOfficerRandom(original, options, RandomPool, new Random(seed), 200);
            var next = before.ToArray();
            var touched = new HashSet<int>();
            foreach (var edit in edits)
            {
                check(edit.Before.Length == edit.After.Length && before.AsSpan(edit.Offset, edit.After.Length).SequenceEqual(edit.Before)
                    && Enumerable.Range(edit.Offset, edit.After.Length).All(i => allowed(i) && touched.Add(i)),
                    "F10 only selected bytes, no overlapping edits");
                edit.After.CopyTo(next, edit.Offset);
            }
            check(original.SequenceEqual(before), "F10 planning changed input");
            return next;
        }

        static bool Ability(int i) => i is >= 0x124 and <= 0x128;
        foreach (int value in new[] { 0, 115, 120 })
            check(Draw(new() { Abilities = new(value, value) }, Ability).Skip(0x124).Take(5).All(n => n == value),
                "F10 fixed ability endpoint");
        var capped = Draw(new() { Abilities = new(0, 0, true) }, Ability);
        check(capped[0x124..0x129].SequenceEqual(new byte[] { 0, 30, 90, 120, 120 }),
            "F10 no variation within bounds, existing values above cap land on 120");
        var samples = Enumerable.Range(0, 24).Select(seed => Draw(new() { Abilities = new(0, 4, true) }, Ability, seed)).ToArray();
        foreach (int i in Enumerable.Range(0x124, 3))
            check(samples.All(bytes => Math.Abs(bytes[i] - before[i]) <= 4) && samples.Any(bytes => bytes[i] != before[i]),
                "F10 relative range around each stat");
        check(samples.All(row => row[0x127] == 120 && row[0x128] == 120), "F10 cap oversize originals");
        var bounded = Draw(new() { Abilities = new(0, 3, true, 10, 85) }, Ability);
        check(bounded[0x124] == 10 && bounded[0x125] is >= 27 and <= 33 &&
            bounded[0x126..0x129].All(n => n == 85), "F10 configured lower/upper bounds with empty intersection");
        var exact = Draw(new() { Abilities = new(0, 10, true, 66, 66) }, Ability);
        check(exact[0x124..0x129].All(n => n == 66), "F10 equal relative endpoints");
        check(samples.Any(row => row[0x125] - before[0x125] != row[0x126] - before[0x126]), "F10 independent stat draws");
        check(Draw(new() { Policy = true }, i => i == 0x185)[0x185] == 120, "F10 policy pool");
        check(Draw(new() { Doctrine = true }, i => i == 0x184)[0x184] is >= 1 and <= 6, "F10 doctrine only");
        check(Draw(new() { PolicyLevel = new(6, 6) }, i => i == 0x1BA)[0x1BA] == 6, "F10 level only");
        static bool Inclination(int i) => i is >= 0x1A2 and < 0x1A8 or >= 0x1AE and < 0x1BA;
        static short[] Heart(byte[] data) => Enumerable.Range(0, 12).Select(i => BitConverter.ToInt16(data, 0x1A2 + i * 2)).ToArray();
        int[] nine = [0, 1, 2, 6, 7, 8, 9, 10, 11];
        var low = Heart(Draw(new() { Heart = new(1, 1) }, Inclination));
        check(nine.All(i => low[i] == -20), "F10 nine heart inclinations");
        var fixedHeart = Heart(Draw(new() { Heart = new(0, 0, true, 4, 4) }, Inclination));
        check(nine.All(i => fixedHeart[i] == 10), "F10 relative heart equal endpoints");
        var clipped = Heart(Draw(new() { Heart = new(0, 0, true, 2, 4) }, Inclination));
        check(nine.All(i => clipped[i] == Math.Clamp((int)Heart(before)[i], -10, 10)), "F10 disjoint heart boundaries");
        var inside = Heart(Draw(new() { Heart = new(0, 4, true, 2, 4) }, Inclination));
        check(nine.All(i => inside[i] is -10 or 0 or 10), "F10 relative heart within integer levels");
        var vary = Heart(Draw(new() { Heart = new(0, 1, true) }, Inclination));
        check(nine.All(i => vary[i] is >= -20 and <= 20 && vary[i] % 10 == 0 &&
            Math.Abs(vary[i] - Heart(before)[i]) <= 10) && !vary.SequenceEqual(Heart(before)), "F10 relative heart levels");
        HashSet<int> selected = [];
        foreach (int seed in Enumerable.Range(0, 16))
        {
            var supplies = Heart(Draw(new() { Supplies = true }, i => i is >= 0x1A8 and < 0x1AE, seed))[3..6];
            check(supplies.Order().SequenceEqual(new short[] { 0, 0, 20 }), "F10 one preferred supply");
            selected.Add(Array.IndexOf(supplies, (short)20));
        }
        check(selected.Count == 3, "F10 supply choices covered");

        static int[] Traits(byte[] row) => Enumerable.Range(0, 5).Select(i => (int)BitConverter.ToUInt16(row, 0x150 + i * 2)).ToArray();
        static bool Trait(int i) => i is >= 0x150 and < 0x15A;
        var colors = Enumerable.Range(0, 12).Select(seed => Traits(Draw(new() { Traits = TraitDraw.SameColor }, Trait, seed))).ToArray();
        check(colors.All(ids => ids[0] is 1 or 4 && ids[1] is 2 or 5 && ids[2] is 3 or 355 && ids[3] == 99 && ids[4] == 0)
            && colors.Any(ids => ids.Contains(355)), "F10 preserve gold/blue/red and unknown IDs");
        int[] mixed = [1, 0, 99, 1, 3];
        var preserved = OfficerRandomRules.DrawTraits(new Random(17), new() { Traits = TraitDraw.SameColor }, RandomPool, mixed);
        check(preserved[4] == 0 && preserved[3] == 99 && preserved[0] != preserved[1] &&
            preserved[0] is 1 or 4 && preserved[1] is 1 or 4 && mixed[3] == 1, "F10 holes and repeated colors");
        var counted = Traits(Draw(new() { Traits = TraitDraw.SameCount }, Trait)).Where(i => i != 0).ToArray();
        check(counted.Length == 4 && counted.Distinct().Count() == 4, "F10 preserve total traits");
        foreach (int n in new[] { 0, 5 })
        {
            var traits = Traits(Draw(new() { Traits = TraitDraw.CustomCount, TraitCount = new(n, n) }, Trait));
            check(traits.Count(i => i > 0) == n && traits.Where(i => i > 0).Distinct().Count() == n &&
                traits.Where(i => i > 0).All(RandomPool.Traits.ContainsKey), "F10 exact trait count");
        }
        foreach (int? n in new int?[] { 0, 10, null })
        {
            var tactics = Draw(new() { Tactics = true, TacticCount = n is int count ? new(count, count) : null },
                i => i is >= 0x168 and < 0x172).Skip(0x168).Take(10).Where(i => i != 0).ToArray();
            check(tactics.Length == (n ?? 3) && tactics.Distinct().Count() == tactics.Length &&
                tactics.All(i => RandomPool.Tactics.Contains(i)), "F10 unique tactics and counts");
        }
        foreach (int? n in new int?[] { 1, 10, null })
        {
            var row = Draw(new() { Formations = true, FormationCount = n is int count ? new(count, count) : null },
                i => i is >= 0x164 and < 0x168);
            check(LiveFormations(row).Length == (n ?? 2) && (BitConverter.ToUInt32(row, 0x164) & ~0x7FEu) == 0x80000001u,
                "F10 formation count and unrelated mask bits");
        }
    }

    private static void RandomTraitOrder(Action<bool,string> check)
    {
        foreach (int id in new[] { 256, 257, 258, 259, 355 })
            check(OfficerRandomRules.ValidTrait(id, 5, "自建"), "F10 valid named custom " + id);
        foreach (string name in new[] { "", "  ", "无", "无效", "未使用", "错\u0001字" })
            check(!OfficerRandomRules.ValidTrait(256, 5, name), "F10 reject empty custom or placeholder");
        check(!OfficerRandomRules.ValidTrait(255, 5, "甲") && !OfficerRandomRules.ValidTrait(356, 5, "乙") &&
            !OfficerRandomRules.ValidTrait(257, 4, "丙") && OfficerRandomRules.ValidTrait(258, 1, "丁"),
            "F10 type and ID both required");
        var pool = new OfficerRandomPool(new Dictionary<int,byte> { [1] = 3, [2] = 1, [3] = 2, [260] = 5 }, [], []);
        int[] Plan(int[] ids, OfficerRandomOptions options, OfficerRandomPool source)
        {
            var record = RandomRecord(1);
            for (int i = 0; i < ids.Length; i++) BitConverter.GetBytes((ushort)ids[i]).CopyTo(record, 0x150 + i * 2);
            var edits = PlanOfficerRandom(record, options, source, new Random(1), 200);
            foreach (var edit in edits) edit.After.CopyTo(record, edit.Offset);
            return Enumerable.Range(0, 5).Select(i => (int)BitConverter.ToUInt16(record, 0x150 + 2 * i)).ToArray();
        }
        int[] slots = [3, 0, 2, 260, 1];
        foreach (var mode in new[] { TraitDraw.SameColor, TraitDraw.SameCount, TraitDraw.CustomCount })
        {
            var options = new OfficerRandomOptions { Traits = mode, TraitCount = mode == TraitDraw.CustomCount ? new(4, 4) : null };
            check(Plan(slots, options, pool).SequenceEqual([1, 260, 2, 3, 0]), "F10 sorted gold/custom/blue/red " + mode);
        }
        var keep = new OfficerRandomOptions { Traits = TraitDraw.SameColor };
        var multi = new OfficerRandomPool(new Dictionary<int,byte> { [258] = 5, [256] = 5, [257] = 5, [1] = 3 }, [], []);
        check(Plan([93, 257, 1, 256, 89], keep, multi).SequenceEqual([1, 257, 256, 93, 89]),
            "F10 stable custom and unknown order, no replacement");
        check(Plan([0, 0, 258, 0, 1], keep, multi).SequenceEqual([1, 258, 0, 0, 0]), "F10 holes sorted to end");
        check(Plan(slots, new() { Policy = true }, pool with { Policies = [120] }).SequenceEqual(slots),
            "F10 no trait selection leaves original order");
    }

    private static void RejectRandom(Action<bool,string> check, Action act, string reason)
    {
        try { act(); }
        catch (InvalidDataException) { check(true, reason); return; }
        throw new InvalidOperationException("F10 accepted " + reason);
    }

    private static void RandomSelections(Action<bool,string> check)
    {
        OfficerRandomOptions[] invalid =
        [
            new(), new() { Abilities = new(-1, 10) }, new() { Abilities = new(1, 256) },
            new() { Abilities = new(1, 0) }, new() { Abilities = new(1, 5, true) },
            new() { Abilities = new(121, 121) }, new() { Abilities = new(0, 2, true, -1, 120) },
            new() { Abilities = new(0, 1, true, 80, 79) }, new() { Abilities = new(0, 0, true, 0, 121) },
            new() { Heart = new(0, 2, true, 0, 4) }, new() { Heart = new(0, 1, true, 2, 6) },
            new() { Heart = new(0, 0, true, 4, 3) }, new() { Heart = new(2, 5, false, 2, 4) },
            new() { PolicyLevel = new(0, 6) }, new() { PolicyLevel = new(3, 7) },
            new() { Traits = TraitDraw.CustomCount }, new() { Traits = TraitDraw.CustomCount, TraitCount = new(0, 6) },
            new() { Tactics = true, TacticCount = new(0, 11) }, new() { Formations = true, FormationCount = new(0, 1) },
            new() { Heart = new(1, 6) }, new() { Heart = new(0, 5, true) }
        ];
        foreach (var options in invalid) RejectRandom(check, options.Validate, options.ToString());
        void Empty(OfficerRandomOptions options) => RejectRandom(check, () => PlanOfficerRandom(RandomRecord(1), options,
            new(new Dictionary<int,byte> { [1] = 3 }, [4], []), new Random(1), 200), "insufficient pool " + options);
        RejectRandom(check, () => OfficerRandomRules.Draw(new Random(1), "战法", [1, 1], 2, null), "duplicates in pool");
        RejectRandom(check, () => OfficerRandomRules.Draw(new Random(1), "个性", [1, 2], 2, new(0, 3)), "upper bound exceeds pool");
        Empty(new() { Policy = true });
        Empty(new() { Tactics = true });
        Empty(new() { Traits = TraitDraw.CustomCount, TraitCount = new(2, 2) });
        var raw = RandomRecord(1);
        BitConverter.GetBytes((short)7).CopyTo(raw, 0x1A2);
        RejectRandom(check, () => PlanOfficerRandom(raw, new() { Heart = new(0, 1, true) },
            RandomPool, new Random(19), 200), "invalid relative heart");
        var heart = LiveFields.Single(field => field.Offset == 0x1A2);
        check(PlanLiveEdits(raw, new Dictionary<LiveField,string> { [heart] = "3" }, null, 200, null).Length == 0 &&
            PlanOfficerRandom(raw, new() { Heart = new(3, 3) }, RandomPool, new Random(19), 200)
                .Any(edit => edit.Offset == 0x1A2 && edit.After is [0, 0]),
            "F10 normalizes same displayed heart, F11 preserves untouched bytes");
        check(LiveFields.Single(field => field.Offset == 0x124).Max == 255, "F11 remains independent of F10 cap");
        var filtered = new OfficerRandomPool(new Dictionary<int,byte> { [0] = 1, [355] = 3, [356] = 2, [99] = 0 },
            [0, 201, 11, 11], [-1, 0, 120, 121]);
        var picks = PlanOfficerRandom(RandomRecord(2), new()
        {
            Abilities = new(31, 31), Traits = TraitDraw.CustomCount, TraitCount = new(1, 1), Tactics = true,
            TacticCount = new(1, 1), Policy = true, Doctrine = true, PolicyLevel = new(6, 6),
            Heart = new(5, 5), Supplies = true, Formations = true, FormationCount = new(10, 10)
        }, filtered, new Random(45), 200);
        var all = RandomRecord(2);
        foreach (var edit in picks) edit.After.CopyTo(all, edit.Offset);
        check(BitConverter.ToUInt16(all, 0x150) == 355 && all.Skip(0x152).Take(8).All(i => i == 0) &&
            all[0x168] == 11 && all.Skip(0x169).Take(9).All(i => i == 0) && all[0x185] == 120,
            "F10 omit invalid or unknown candidates");
        check(all.Skip(0x124).Take(5).All(i => i == 31) && all[0x1BA] == 6 && all[0x1BB] == 0x7F &&
            BitConverter.ToInt16(all, 0x1B8) == 20 && LiveFormations(all).Length == 10, "F10 combined selections");
    }

    private static void RandomBatch(Action<bool,string> check)
    {
        check(Enumerable.Range(1, 8).All(s => OfficerRandomRules.Eligible((byte)s, 1, 1)) &&
            !OfficerRandomRules.Eligible(0, 0, 0) && !OfficerRandomRules.Eligible(9, 1, 1) &&
            !OfficerRandomRules.Eligible(255, 0, 0) && !OfficerRandomRules.Eligible(4, 46, 1) &&
            !OfficerRandomRules.Eligible(4, 1, 51), "F10 exclude unused, dead and foreign");
        var battle = new LiveBattle(101, 1, 2, 3, 4, 5, 200);
        var first = new LiveOfficerSnapshot(battle, 1, RandomRecord(1));
        var second = new LiveOfficerSnapshot(battle, 2, RandomRecord(2, 7));
        var options = new OfficerRandomOptions { PolicyLevel = new(5, 5) };
        (ushort Id, LiveOfficerWrite Edit)[] Plan(params LiveOfficerSnapshot[] people) =>
            PlanOfficerRandomBatch(battle, people, options, RandomPool, new Random(31));
        RejectRandom(check, () => Plan(), "empty roster");
        RejectRandom(check, () => Plan(first, first), "duplicate target");
        RejectRandom(check, () => Plan(first, second with { Id = 3 }), "record ID mismatch");
        RejectRandom(check, () => Plan(first, second with { Battle = battle with { Year = 201 } }), "wrong battle");
        RejectRandom(check, () => Plan(first, second with { Bytes = RandomRecord(2, 9) }), "dead target");
        var edits = Plan(first, second);
        check(edits.Length == 2 && edits.Select(pair => pair.Id).Order().SequenceEqual(new ushort[] { 1, 2 })
            && edits.All(pair => pair.Edit is { Offset: 0x1BA, Before: [1], After: [5] }),
            "F10 one level per eligible officer, including undeployed");
        var plan = new OfficerRandomPlan(battle, options, RandomPool, new() { [1] = first, [2] = second }, edits);
        plan.Claim();
        bool rejected = false;
        try { plan.Claim(); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected && plan.Changed == 2, "F10 single-use plan and changed headcount");
        foreach (string mode in new[] { "commit", "changed", "identity", "write", "readback", "foreign" })
        {
            var memory = new Dictionary<ushort,byte[]> { [1] = first.Bytes.ToArray(), [2] = second.Bytes.ToArray() };
            if (mode == "changed") memory[2][0x1BA] = 6;
            List<ushort> writes = [];
            bool injected = false;
            void Verify()
            {
                if (mode == "identity") throw new IOException("identity changed");
            }
            byte[] Read(ushort id, LiveOfficerWrite edit)
            {
                if (mode == "readback" && writes.Count == 2 && !injected)
                {
                    injected = true;
                    return [0];
                }
                return memory[id].AsSpan(edit.Offset, edit.Before.Length).ToArray();
            }
            void Write(ushort id, LiveOfficerWrite edit, byte[] bytes)
            {
                writes.Add(id);
                bytes.CopyTo(memory[id], edit.Offset);
                if (writes.Count == 2 && mode is "write" or "foreign")
                {
                    if (mode == "foreign") memory[1][0x1BA] = 6;
                    throw new IOException("synthetic failure");
                }
            }
            string? error = null;
            try { ApplyOfficerRandomBatch(edits, Verify, Read, Write); }
            catch (IOException ex) { error = ex.Message; }
            check((mode == "commit") == (error == null), "F10 batch result " + mode);
            if (mode is "changed" or "identity") check(writes.Count == 0, "F10 preflight " + mode);
            if (mode is "write" or "readback")
                check(writes.SequenceEqual(new ushort[] { 1, 2, 2, 1 }) && error!.Contains("回退"), "F10 reverse rollback " + mode);
            if (mode == "foreign") check(error!.Contains("重新读档"), "F10 report incomplete recovery");
            foreach (var person in new[] { first, second })
            {
                var expected = person.Bytes.ToArray();
                if (mode == "commit") expected[0x1BA] = 5;
                if ((person.Id == 1 && mode == "foreign") || (person.Id == 2 && mode == "changed")) expected[0x1BA] = 6;
                check(memory[person.Id].SequenceEqual(expected), "F10 all record bytes " + mode);
            }
        }
    }

    private sealed class RandomSession : ILiveSession<int>
    {
        public readonly TaskCompletionSource<int> Prepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action? OnSubmit;
        public readonly List<bool> Access = [];
        public async Task<T> ForGameAsync<T>(string path, bool writable, Func<int,T> apply)
        {
            Access.Add(writable);
            if (path != "A") throw new IOException("wrong game");
            if (writable) OnSubmit?.Invoke();
            return apply(writable ? 42 : await Prepared.Task);
        }
        public Task<T> ReadAsync<T>(int id, Func<int,T> read) => throw new NotSupportedException();
        public Task<T> WriteAsync<T>(int id, Func<int,T> write) => throw new NotSupportedException();
    }

    private static async Task RandomSessionsAsync(Action<bool,string> check)
    {
        foreach (string mode in new[] { "current", "empty", "changed", "hidden" })
        {
            var session = new RandomSession();
            List<int> results = [];
            List<string> errors = [];
            var live = new LiveCommands<int>(session, _ => { }, errors.Add);
            string exe = mode == "empty" ? "" : "A";
            Task<bool> ReadList() => live.ReadScopeAsync(() => exe, value => value, results.Add);
            var reading = ReadList();
            if (mode != "empty") check(live.IsBusy && !await ReadList(), "F10 prevent overlapping roster reads");
            if (mode == "changed") exe = "B";
            if (mode == "hidden") live.Invalidate();
            session.Prepared.SetResult(12);
            check(await reading == (mode == "current") && !live.IsBusy &&
                (mode == "current" ? results is [12] : results.Count == 0) &&
                (mode == "empty" ? session.Access.Count == 0 && errors.Count == 1 : session.Access is [false]),
                "F10 roster read only when current " + mode);
        }
        foreach (string mode in new[] { "commit", "cancel", "empty", "hidden", "changed", "confirm-change", "error",
            "invalid-pid", "busy-change", "late" })
        {
            var session = new RandomSession();
            List<bool> busy = [];
            List<string> errors = [];
            List<int> published = [];
            int prompts = 0;
            string exe = mode == "empty" ? "" : "A";
            var live = new LiveCommands<int>(session, value =>
            {
                busy.Add(value);
                if (value && mode == "busy-change") exe = "B";
            }, errors.Add);
            if (mode == "late") session.OnSubmit = live.Invalidate;
            bool Confirm(int value)
            {
                prompts++;
                if (mode == "confirm-change") exe = "B";
                return value == 7 && mode != "cancel";
            }
            Task<bool> Start() => live.RandomizeAsync(() => exe, reader => reader + 1, Confirm,
                (reader, plan) => mode == "error" ? throw new IOException("合成提交失败") : reader + plan,
                published.Add, _ => new SessionKey(mode == "invalid-pid" ? 0 : 99, "scenario", "target"));
            var task = Start();
            if (mode is not ("empty" or "busy-change"))
            {
                check(live.IsBusy && !await Start() && !await live.RelationshipsAsync(() => exe, false, 1,
                    (reader, _) => reader, published.Add), "F10 relation/random mutual exclusion");
                if (mode == "hidden") live.Invalidate();
                if (mode == "changed") exe = "B";
            }
            session.Prepared.SetResult(6);
            check(await task == (mode == "commit") && !live.IsBusy, "F10 lifecycle " + mode);
            if (mode != "empty") check(busy.SequenceEqual([true, false]), "F10 busy reset " + mode);
            check(prompts == (mode is "empty" or "hidden" or "changed" or "invalid-pid" or "busy-change" ? 0 : 1),
                "F10 single confirmation " + mode);
            bool[] expected = mode switch
            {
                "empty" or "busy-change" => [],
                "commit" or "error" or "late" => [false, true],
                _ => [false]
            };
            check(session.Access.SequenceEqual(expected), "F10 prepare/submit sessions " + mode);
            check(mode == "commit" ? published.SequenceEqual([49]) : published.Count == 0, "F10 current result " + mode);
            if (mode == "error") check(errors.Single().Contains("合成提交失败"), "F10 write failure surfaced");
            else if (mode is "empty" or "invalid-pid") check(errors.Count == 1, "F10 invalid target feedback");
            else check(errors.Count == 0, "F10 no stale errors " + mode);
        }
    }

    private sealed record Row(int Id, string Name);

    private sealed class Session : ILiveSession<int>
    {
        public TaskCompletionSource<int> Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads;
        public async Task<T> ForGameAsync<T>(string path, bool writable, Func<int, T> apply)
        {
            if (path != "A" || writable) throw new Exception("wrong source");
            Reads++;
            return apply(await Gate.Task);
        }
        public Task<T> ReadAsync<T>(int id, Func<int,T> read) => throw new NotSupportedException();
        public Task<T> WriteAsync<T>(int id, Func<int,T> write) => throw new NotSupportedException();
    }

    private static void ChoiceContracts(Action<bool,string> check)
    {
        foreach (var separator in new[] { ",", "，", "、", " ", "\t" })
        {
            string text = "1" + separator + "2";
            var pair = LiveRules.OfficerChoices(text, 1, 2, [1, 2]);
            check(LiveRules.OfficerError("编号", text, false, 2, 1, 2) is null &&
                LiveRules.OfficerTokens(text).SequenceEqual(["1", "2"]) &&
                pair.Current.SequenceEqual([1, 2]), $"F11 separator U+{(int)separator[0]:X4}");
        }
        var mixed = LiveRules.OfficerChoices("0 1\t2、99，99", 1, 5, [0, 1, 2]);
        check(mixed.Current.SequenceEqual([1, 2, 99, 99]) && mixed.Additional.SequenceEqual([99]) &&
            !mixed.IncludeZero, "F11 minimum and unknown choices");
        var zero = LiveRules.OfficerChoices("0", 0, 1, [0, 1]);
        check(zero.IncludeZero && zero.Current.SequenceEqual([0]) && zero.Additional.Length == 0, "F11 single zero");
        check(LiveRules.OfficerSelection("7", 1, 0, []) == "0" &&
            LiveRules.OfficerSelection("7", 1, 1, []) == "7" &&
            LiveRules.OfficerSelection("7", 1, 1, [3]) == "3" &&
            LiveRules.OfficerSelection("7", 3, 1, [2, 1]) == "2, 1", "F11 selection text");
    }

    private static void VerifyIdentity(Action<bool, string> check)
    {
        void Reject(Action attempt, string reason)
        {
            try { attempt(); throw new Exception("accepted " + reason); }
            catch (InvalidDataException e)
            {
                check(e.Message.Contains(reason) && e.Message.Contains("重新读取"), "identity " + reason);
            }
        }
        var officer = new OfficerTarget<string>(1, "A");
        LiveRules.RequireProcess(10, 10);
        LiveRules.RequireOfficer(officer, officer);
        LiveRules.RequireCategory(2, Array.Empty<int>());
        LiveRules.RequireCategory(2, new[] { 2, 2 });
        Reject(() => LiveRules.RequireProcess(10, 11), "进程不符");
        Reject(() => LiveRules.RequireOfficer(officer, new OfficerTarget<string>(2, "A")), "战局或武将不符");
        Reject(() => LiveRules.RequireOfficer(officer, new OfficerTarget<string>(1, "B")), "战局或武将不符");
        Reject(() => LiveRules.RequireCategory(2, new[] { 2, 3 }), "类别不符");
    }

    public static async Task Run(Action<bool,string> check)
    {
        VerifyIdentity(check);
        ChoiceContracts(check);
        var command = new LiveCommand();
        var published = new List<int>();
        var errors = new List<string>();
        int calls = 0;
        int source = 1;
        var session = new Session();
        List<bool> busy = [];
        var live = new LiveCommands<int>(session, busy.Add, errors.Add);
        double slider = 50;
        string exe = "A";
        Task<bool> Read() => live.RelationshipsAsync(() => exe, false, slider,
            (reader, hops) => hops ?? -1, published.Add);
        var current = Read();
        slider = 51;
        check(!await Read() && session.Reads == 1 && busy.SequenceEqual([true]), "L3 mutual exclusion");
        session.Gate.SetResult(1);
        check(await current && await Read() && published.SequenceEqual([50, -1]) &&
            busy.SequenceEqual([true, false, true, false]), "L1 service consumes snapshot and resets busy");
        published.Clear();
        session.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        current = Read();
        exe = "B";
        session.Gate.SetResult(1);
        check(!await current && published.Count == 0 && errors.Count == 0, "L4 changed source");
        int? distance = 50;
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<bool> Start(bool allowed = true)
        {
            int selected = source;
            int? hops = distance;
            return command.RunAsync(allowed, async () =>
            {
                calls++;
                await pending.Task;
                return hops ?? -1;
            }, () => source == selected, published.Add, errors.Add);
        }

        check(!await Start(false) && calls == 0 && !command.IsBusy, "L2 no selection");
        var first = Start();
        distance = RelationshipReport.Distance(51);
        check(command.IsBusy && !await Start() && calls == 1, "L3 no concurrent page command");
        pending.SetResult(0);
        check(await first && !command.IsBusy && published.SequenceEqual([50]), "L1 capture before await");
        check(await Start() && published.SequenceEqual([50, -1]), "L1 unlimited next request");
        published.Clear();

        foreach (var mode in new[] { "source", "aba", "error", "cancel", "retry" })
        {
            pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var work = Start();
            if (mode is "source" or "aba" or "error") source++;
            if (mode == "aba") { command.Invalidate(); source--; }
            if (mode == "cancel") pending.SetCanceled();
            else if (mode is "error" or "retry") pending.SetException(new IOException("合成错误"));
            else pending.SetResult(0);
            check(!await work && !command.IsBusy && published.Count == 0 &&
                  errors.Count == (mode == "retry" ? 1 : 0), "L4/L6 suppress stale or failed result " + mode);
        }
        check(errors.Single().Contains("合成错误"), "L6 show current error");
        int writes = 0;
        check(!await command.RunAsync(true, () => Task.FromResult(++writes), () => true,
            _ => throw new IOException("回显失败"), errors.Add) && writes == 1 && !command.IsBusy &&
            errors.Last().Contains("回显失败"), "L3 publish failed without retrying commit");
        pending = new();
        pending.SetResult(0);
        check(await Start() && published.SequenceEqual([-1]), "L3 recover after failure");

        var old = new Row(1, "甲");
        var latest = new Row(1, "甲");
        var list = new LiveListViewModel<Row>(row => row.Id);
        list.Records([latest], "甲", old.Id, row => row.Name);
        check(ReferenceEquals(list.Selected, latest) && !ReferenceEquals(list.Selected, old), "L2 same id refreshed");
        list.Records([latest], "乙", latest.Id, row => row.Name);
        check(list.Selected is null && list.Rows.Count == 0, "L2 hidden target removed");
        check(!LiveRules.CanSaveRecord(false, 1) && !LiveRules.CanSaveRecord(true, 0) &&
            LiveRules.CanSaveRecord(true, 1), "L2 require owned editable row");
        check(LiveRules.PlacementError(null, 1, false)?.Contains("城市") == true, "L5 require city");
        check(LiveRules.PlacementError(1, null, false)?.Contains("势力") == true, "L5 require owner");
        check(LiveRules.PlacementError(1, 1, true)?.Contains("改动") == true &&
              LiveRules.PlacementError(1, 1, false) is null, "L5 dirty placement guard");
        check(!LiveRules.AllowsCity(47, 1, 1) && !LiveRules.AllowsCity(1, 2, 1) &&
              LiveRules.AllowsCity(46, 1, 1) && LiveRules.AllowsCity(46, 2, 0), "L5 owner and city limits");
        check(LiveRules.CanPlace(4) && !LiveRules.CanPlace(3) && !LiveRules.AllowsForce(4, 0) &&
              LiveRules.AllowsForce(5, 0) && !LiveRules.AllowsForce(5, 46), "L5 status and force limits");
        var edits = new Dictionary<int,string> { [1] = "甲" };
        check(!LiveRules.Changed(edits, _ => "甲", [1], [1]) &&
            LiveRules.Changed(edits, _ => "乙", [1], [1]) &&
            LiveRules.Changed(edits, _ => "甲", [1], [2]), "L5 form and formation changes");
        check(LiveRules.RecordError("资源", "10", false, false, 0, 10, [10]) is null &&
              LiveRules.RecordError("资源", "9", false, false, 0, 10, [10]) is not null &&
              LiveRules.RecordError("资源", "11", false, false, 0, 10, null) is not null, "L5 range and choices");
        check(LiveRules.RecordError("值", "-32768", false, true, 0, 0, null) is null &&
              LiveRules.RecordError("值", "32768", false, true, 0, 0, null) is not null, "L5 signed");
        check(LiveRules.RecordError("名称", " ", true, false, 1, 2, null) is not null &&
              LiveRules.RecordError("名称", "甲\n", true, false, 1, 2, null) is not null &&
              LiveRules.RecordError("名称", "甲乙", true, false, 1, 2, null) is null, "L5 text");
        check(LiveRules.OfficerError("编号", "1，2、3", false, 3, 1, 3) is null &&
              LiveRules.OfficerError("编号", "1，2、3", false, 2, 1, 3) is not null &&
              LiveRules.OfficerError("编号", "", false, 1, 1, 3) is not null &&
              LiveRules.OfficerError("编号", "4", false, 1, 1, 3) is not null, "L5 count and separators");
        var folder = Path.Combine("合成", "游戏目录");
        check(LiveRules.SharedPath(Path.Combine(folder, "样例.exe")) ==
            Path.Combine(folder, "0010_SC", "fixdataex.s14"), "L5 resource path without disk access");
    }
}
