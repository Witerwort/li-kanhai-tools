using LiKanhaiTools;

const int Chengdu = 12;
const int Kaifeng = 23;
const int Xiangyang = 34;
const int EmptyCity = 45;
const int LiShimin = 512;
const int AnotherWanderer = 513;

int checks = 0;

var draft = new CityShuffleDraft(
    new CityShuffleFaction[]
    {
        new(1, new[] { Chengdu }),
        new(2, new[] { Xiangyang }),
        new(3, new[] { Kaifeng })
    },
    new CityShuffleWanderer[]
    {
        new(LiShimin, Chengdu),
        new(AnotherWanderer, Xiangyang)
    },
    new[] { Chengdu, Kaifeng, Xiangyang, EmptyCity });

Check(draft.Snapshot().Factions.All(line => line.OriginalCityIds.SequenceEqual(line.TargetCityIds)),
    "Faction preview starts at original placements.");
Check(draft.Snapshot().Wanderers.All(line => line.OriginalCityId == line.TargetCityId),
    "Wanderer preview starts at original placements.");

draft.SetFactionLocked(1, true);
var sawFactionMove = false;
for (int seed = 0; seed < 10; seed++)
{
    draft.DrawFactions(new Random(seed));
    var preview = draft.Snapshot();
    Check(preview.Factions.Single(line => line.Id == 1).TargetCityIds.SequenceEqual(new[] { Chengdu }),
        "Faction locked before the draw keeps Chengdu.");
    Check(preview.Factions.SelectMany(line => line.TargetCityIds).Distinct().Count() == 3,
        "Faction destinations must be exclusive.");
    Check(preview.Wanderers.All(line => line.OriginalCityId == line.TargetCityId),
        "Faction-only draw cannot update the wanderer preview.");
    sawFactionMove |= preview.Factions.Any(line => !line.OriginalCityIds.SequenceEqual(line.TargetCityIds));
}
Check(sawFactionMove, "Unlocked factions can get another city's territory.");

var selected = false;
for (int seed = 0; seed < 128; seed++)
{
    draft.DrawWanderers(new Random(seed));
    if (draft.Snapshot().Wanderers.Any(line => line.Id == LiShimin && line.TargetCityId == Kaifeng))
    {
        selected = true;
        break;
    }
}
Check(selected, "Unlocked Li Shimin can move to Kaifeng even with the Chengdu faction locked.");
draft.SetWandererLocked(LiShimin, true);
var beforeWandererRedraw = draft.Snapshot();
var factionDestinations = beforeWandererRedraw.Factions.SelectMany(line => line.TargetCityIds).ToArray();
for (int seed = 0; seed < 10; seed++)
{
    draft.DrawWanderers(new Random(seed));
    var preview = draft.Snapshot();
    var liShimin = preview.Wanderers.Single(line => line.Id == LiShimin);
    Check(liShimin.IsLocked && liShimin.TargetCityId == Kaifeng && liShimin.OriginalCityId == Chengdu,
        "Locking Li Shimin after drawing preserves Kaifeng and original Chengdu.");
    Check(preview.Factions.SelectMany(line => line.TargetCityIds).SequenceEqual(factionDestinations),
        "Wanderer-only draw leaves faction results intact.");
}

var sawCoLocation = false;
for (int seed = 0; seed < 128; seed++)
{
    draft.DrawWanderers(new Random(seed));
    if (draft.Snapshot().Wanderers.All(line => line.TargetCityId == Kaifeng))
    {
        sawCoLocation = true;
        break;
    }
}
Check(sawCoLocation, "Wanderers can draw the same city independently.");

foreach (var faction in draft.Snapshot().Factions)
{
    draft.SetFactionLocked(faction.Id, true);
}
draft.DrawAll(new Random(114));
Check(draft.Snapshot().Factions.SelectMany(line => line.TargetCityIds).SequenceEqual(factionDestinations),
    "All locked factions keep the preview after a combined redraw.");
Check(draft.Snapshot().Wanderers.Single(line => line.Id == LiShimin).TargetCityId == Kaifeng,
    "A combined redraw respects wanderer locks.");
Check(beforeWandererRedraw.Wanderers.Single(line => line.Id == LiShimin).TargetCityId == Kaifeng,
    "Previously obtained preview stays stable across subsequent draws.");
foreach (var wanderer in draft.Snapshot().Wanderers)
{
    draft.SetWandererLocked(wanderer.Id, true);
}
var allLocked = draft.Snapshot();
draft.DrawAll(new Random(115));
Check(draft.Snapshot().Factions.SequenceEqual(allLocked.Factions) &&
      draft.Snapshot().Wanderers.SequenceEqual(allLocked.Wanderers),
    "A combined redraw keeps both groups intact when all rows are locked.");

var multiCity = new CityShuffleDraft(
    new CityShuffleFaction[]
    {
        new(1, new[] { Chengdu, Kaifeng }),
        new(2, new[] { Xiangyang, EmptyCity }),
        new(3, new[] { 56 })
    },
    Array.Empty<CityShuffleWanderer>(),
    new[] { Chengdu, Kaifeng, Xiangyang, EmptyCity, 56, 67 });
multiCity.DrawFactions(new Random(41));
var originalMultiCityDraw = multiCity.Snapshot();
Check(originalMultiCityDraw.Factions.All(row => row.TargetCityIds.Count == row.OriginalCityIds.Count),
    "A map draw preserves each faction's city count across differently sized territories.");
Check(originalMultiCityDraw.Factions.All(row => !row.TargetCityIds.Intersect(row.OriginalCityIds).Any()),
    "A full derangement is used when every original city can change ownership.");
Check(!originalMultiCityDraw.Factions.SelectMany(line => line.TargetCityIds).Contains(67),
    "An empty city is not selected when no empty-city option is enabled.");
multiCity.SetFactionLocked(1, true);
multiCity.DrawFactions(new Random(49));
var lockedMultiCity = multiCity.Snapshot();
var preservedGroup = originalMultiCityDraw.Factions[0].TargetCityIds;
Check(lockedMultiCity.Factions[0].TargetCityIds.SequenceEqual(preservedGroup),
    "A faction locked after drawing reserves the entire new territory.");
Check(!lockedMultiCity.Factions.Skip(1).SelectMany(row => row.TargetCityIds).Intersect(preservedGroup).Any(),
    "Every displaced faction receives only cities outside the locked territory.");

var noCities = new CityShuffleDraft(
    Array.Empty<CityShuffleFaction>(),
    new CityShuffleWanderer[] { new(LiShimin, Chengdu) },
    Array.Empty<int>());
try
{
    noCities.DrawWanderers(new Random(0));
    throw new Exception("Wanderer draw with no valid destination should fail.");
}
catch (InvalidDataException)
{
    Check(noCities.Snapshot().Wanderers.Single().TargetCityId == Chengdu,
        "Rejected draw leaves the prior preview untouched.");
}

var sameName = new Dictionary<int, string> { [LiShimin] = "李世民", [AnotherWanderer] = "李世民" };
var singleCity = new CityShuffleDraft(
    Array.Empty<CityShuffleFaction>(),
    sameName.Keys.Select(id => new CityShuffleWanderer(id, Chengdu)),
    new[] { Kaifeng });
singleCity.SetWandererLocked(LiShimin, true);
singleCity.DrawWanderers(new Random(91));
var singleCityPreview = singleCity.Snapshot();
Check(singleCityPreview.Wanderers.Single(line => line.Id == LiShimin).TargetCityId == Chengdu &&
      singleCityPreview.Wanderers.Single(line => line.Id == AnotherWanderer).TargetCityId == Kaifeng,
    "Same-name officers retain independent locks and an unlocked row takes the sole candidate.");
ExpectInvalidData(
    () => new CityShuffleDraft(Array.Empty<CityShuffleFaction>(),
        new CityShuffleWanderer[] { new(LiShimin, Chengdu), new(LiShimin, Xiangyang) },
        new[] { Chengdu, Kaifeng, Xiangyang }),
    "Duplicate wanderer identifiers are rejected even when the original cities differ.");
ExpectInvalidData(
    () => new CityShuffleDraft(new CityShuffleFaction[] { new(1, new[] { Chengdu }), new(1, new[] { Kaifeng }) },
        Array.Empty<CityShuffleWanderer>(), new[] { Chengdu, Kaifeng }),
    "Duplicate faction identifiers are rejected even when the original territories differ.");
ExpectInvalidData(
    () => new CityShuffleDraft(new CityShuffleFaction[] { new(1, new[] { Chengdu }), new(2, new[] { Chengdu }) },
        Array.Empty<CityShuffleWanderer>(), new[] { Chengdu, Kaifeng }),
    "The same city cannot already belong to two factions.");

var atomicDraw = MakeAtomicDrawDraft();
var beforeFailedDraw = atomicDraw.Snapshot();
var injectedRandomFailure = new WandererDrawFailure();
var controlDraw = MakeAtomicDrawDraft();
controlDraw.DrawFactions(new WandererDrawFailure());
Check(controlDraw.Snapshot().Factions.Single(line => line.Id == 1).TargetCityIds.SequenceEqual(new[] { Xiangyang }),
    "The same faction draw, run alone, would exchange the two territories.");
ExpectInvalidData(() => atomicDraw.DrawAll(injectedRandomFailure),
    "A failure while drawing the wanderers rejects the combined draw.");
Check(injectedRandomFailure.WandererCalls == 1, "The combined draw reached the injected wanderer failure.");
var afterFailedDraw = atomicDraw.Snapshot();
Check(afterFailedDraw.Factions.SequenceEqual(beforeFailedDraw.Factions) &&
      afterFailedDraw.Wanderers.SequenceEqual(beforeFailedDraw.Wanderers),
    "A combined draw rejected in the second group leaves both previews intact.");

int applyCalls = 0;
var selectedPreview = draft.Snapshot();
draft.Confirm(preview =>
{
    applyCalls++;
    Check(preview.Factions.SequenceEqual(selectedPreview.Factions) &&
          preview.Wanderers.SequenceEqual(selectedPreview.Wanderers),
        "Confirm sends the last preview to the writer.");
    ExpectInvalidOperation(() => draft.Confirm(_ => applyCalls++),
        "A second confirmation inside the write callback is rejected.");
});
ExpectInvalidOperation(() => draft.Confirm(_ => applyCalls++),
    "A second confirmation after successful commit is rejected.");
Check(applyCalls == 1, "Only one confirm reaches the writer.");

noCities.Cancel();
ExpectInvalidOperation(() => noCities.Confirm(_ => applyCalls++),
    "Closing or cancelling the draft prevents later confirmation.");
Check(applyCalls == 1, "Cancellation performs zero writes.");

var writeFailure = new IOException("Synthetic readback failure");
try
{
    multiCity.Confirm(_ =>
    {
        applyCalls++;
        throw writeFailure;
    });
    throw new Exception("Synthetic writer failure should propagate.");
}
catch (IOException error)
{
    Check(ReferenceEquals(error, writeFailure), "The original writer failure reaches the caller.");
}
ExpectInvalidOperation(() => multiCity.Confirm(_ => applyCalls++),
    "A failed commit cannot be resubmitted from the same draft.");
Check(applyCalls == 2, "The synthetic write failure and rejected retry add only one writer call.");

var concurrent = new CityShuffleDraft(
    Array.Empty<CityShuffleFaction>(),
    Array.Empty<CityShuffleWanderer>(),
    Array.Empty<int>());
using var writerEntered = new ManualResetEventSlim();
using var releaseWriter = new ManualResetEventSlim();
var firstConfirmation = Task.Factory.StartNew(() => concurrent.Confirm(_ =>
{
    writerEntered.Set();
    if (!releaseWriter.Wait(TimeSpan.FromSeconds(5)))
    {
        throw new TimeoutException("The synthetic writer was not released.");
    }
}), TaskCreationOptions.LongRunning);
try
{
    Check(writerEntered.Wait(TimeSpan.FromSeconds(5)), "The initial confirmation reached the writer.");
    ExpectInvalidOperation(() => concurrent.Confirm(_ => applyCalls++),
        "Concurrent confirmation is rejected while the first writer is still running.");
}
finally
{
    releaseWriter.Set();
    firstConfirmation.GetAwaiter().GetResult();
}
Check(applyCalls == 2, "Concurrent confirmation cannot reach a second writer.");

var originals = new CityShuffleWanderer[] { new(LiShimin, Chengdu), new(AnotherWanderer, Chengdu) };
var destinations = new[] { Chengdu, Kaifeng, Xiangyang };
var moved = CityShuffleDraft.PlanWandererMoves(singleCityPreview, originals, destinations);
Check(moved.Length == 1 && moved[0].Id == AnotherWanderer &&
      moved[0].OriginalCityId == Chengdu && moved[0].TargetCityId == Kaifeng,
    "The production write planner returns only the officer whose location changed.");
ExpectInvalidData(() => CityShuffleDraft.PlanWandererMoves(singleCityPreview,
        new CityShuffleWanderer[] { new(LiShimin, Chengdu), new(AnotherWanderer, Xiangyang) }, destinations),
    "A preview whose original location no longer matches the snapshot is rejected.");
ExpectInvalidData(() => CityShuffleDraft.PlanWandererMoves(singleCityPreview,
        new CityShuffleWanderer[] { new(LiShimin, Chengdu) }, destinations),
    "A preview whose roster no longer matches the snapshot is rejected.");
ExpectInvalidData(() => CityShuffleDraft.PlanWandererMoves(singleCityPreview, originals, new[] { Chengdu, Xiangyang }),
    "A preview whose destination is no longer valid is rejected.");
try
{
    CityShuffleDraft.PlanWandererMoves(
        singleCityPreview with { Factions = lockedMultiCity.Factions }, originals, destinations);
    throw new Exception("Unvalidated faction writes should reject the mixed batch.");
}
catch (NotSupportedException)
{
    Check(true, "An unvalidated faction exchange rejects the full batch before producing wanderer writes.");
}

var forceOrigins = new CityShuffleFaction[]
{
    new(1, new[] { Chengdu }), new(2, new[] { Kaifeng }), new(3, new[] { Xiangyang })
};
var cycle = singleCityPreview with
{
    Factions = new CityShuffleFactionRow[]
    {
        new(1, new[] { Chengdu }, new[] { Xiangyang }, true),
        new(2, new[] { Kaifeng }, new[] { Chengdu }, false),
        new(3, new[] { Xiangyang }, new[] { Kaifeng }, false)
    }
};
var cycleMoves = CityShuffleDraft.PlanSingleCityFactionMoves(cycle, forceOrigins);
Check(cycleMoves.Select(move => (move.Id, move.OriginalCityId, move.TargetCityId)).SequenceEqual(
        new[] { (1, Chengdu, Xiangyang), (2, Kaifeng, Chengdu), (3, Xiangyang, Kaifeng) }),
    "The single-city planner preserves the exact three-faction cycle shown by the preview.");
var mixedMoves = CityShuffleDraft.PlanWandererMoves(cycle, originals, destinations, factionMovesValidated: true);
Check(mixedMoves.Length == 1 && mixedMoves[0].Id == AnotherWanderer && mixedMoves[0].TargetCityId == Kaifeng,
    "The validated faction cycle and a wanderer destination remain independent in a mixed batch.");
var twoForces = forceOrigins.Take(2).ToArray();
var swap = cycle with
{
    Factions = new CityShuffleFactionRow[]
    {
        new(1, new[] { Chengdu }, new[] { Kaifeng }, false),
        new(2, new[] { Kaifeng }, new[] { Chengdu }, false)
    }
};
Check(CityShuffleDraft.PlanSingleCityFactionMoves(swap, twoForces).Select(move => move.TargetCityId)
        .SequenceEqual(new[] { Kaifeng, Chengdu }), "Two single-city factions can exchange destinations.");
ExpectInvalidData(() => CityShuffleDraft.PlanSingleCityFactionMoves(swap with
    {
        Factions = new[] { swap.Factions[0], swap.Factions[1] with { TargetCityIds = new[] { Kaifeng } } }
    }, twoForces), "Simultaneous claims on the same target city reject the whole faction plan.");
ExpectInvalidData(() => CityShuffleDraft.PlanSingleCityFactionMoves(swap with
    {
        Factions = new[] { swap.Factions[0], swap.Factions[1] with { TargetCityIds = new[] { EmptyCity } } }
    }, twoForces), "An unowned or out-of-snapshot target cannot be substituted into the validated plan.");
ExpectInvalidData(() => CityShuffleDraft.PlanSingleCityFactionMoves(lockedMultiCity,
        lockedMultiCity.Factions.Select(row => new CityShuffleFaction(row.Id, row.OriginalCityIds)).ToArray()),
    "Multi-city previews cannot be submitted through the single-city adapter.");

var mapForces = new CityShuffleFaction[]
{
    new(1, new[] { Chengdu, Kaifeng }),
    new(2, new[] { Xiangyang })
};
var mapCities = new[] { Chengdu, Kaifeng, Xiangyang, EmptyCity };
var mapDraft = new CityShuffleDraft(mapForces, new[] { new CityShuffleWanderer(LiShimin, Xiangyang) },
    mapCities, new[] { EmptyCity });
var mapOriginal = mapDraft.Snapshot();
mapDraft.DrawFactions(new Random(25), includeEmpty: false);
var withoutEmpty = mapDraft.Snapshot();
Check(withoutEmpty.Factions.SelectMany(row => row.TargetCityIds).Order().SequenceEqual(mapCities.Take(3).Order()),
    "Restricting empty cities preserves exactly the original occupied geography.");
Check(withoutEmpty.Factions.All(row => row.TargetCityIds.Count == row.OriginalCityIds.Count),
    "Factions of unlike sizes retain each original city count.");
Check(withoutEmpty.Factions.Sum(row => row.OriginalCityIds.Intersect(row.TargetCityIds).Count()) == 1,
    "When a two-city force has only one other occupied target, the optimal assignment keeps exactly one city.");
Check(withoutEmpty.Wanderers.SequenceEqual(mapOriginal.Wanderers),
    "Faction map drawing does not change the independent wanderer list.");

var explicitMapPreview = mapOriginal with
{
    Factions =
    [
        mapOriginal.Factions[0] with { TargetCityIds = [Xiangyang, EmptyCity] },
        mapOriginal.Factions[1] with { TargetCityIds = [Kaifeng] }
    ]
};
var mapMoves = CityShuffleDraft.PlanFactionMoves(explicitMapPreview, mapForces, new[] { EmptyCity });
Check(mapMoves.Length == 3,
    "A two-city faction and a one-city faction can exchange geography and use an eligible empty city.");
ExpectInvalidData(() => CityShuffleDraft.PlanFactionMoves(explicitMapPreview, mapForces, Array.Empty<int>()),
    "The same exact map cannot be committed when the empty city is outside the authorized pool.");
ExpectInvalidData(() => CityShuffleDraft.PlanFactionMoves(explicitMapPreview with
    {
        Factions = [explicitMapPreview.Factions[0], explicitMapPreview.Factions[1] with { TargetCityIds = [Xiangyang] }]
    }, mapForces, new[] { EmptyCity }), "Two forces cannot claim one map city.");
ExpectInvalidData(() => CityShuffleDraft.PlanFactionMoves(explicitMapPreview with
    {
        Factions = [explicitMapPreview.Factions[0] with { TargetCityIds = [EmptyCity] }, explicitMapPreview.Factions[1]]
    }, mapForces, new[] { EmptyCity }), "Confirming a draft that loses a city for one force must fail.");

var seenEmptyCity = false;
for (int seed = 0; seed < 20; seed++)
{
    mapDraft.DrawFactions(new Random(seed), includeEmpty: true);
    var targets = mapDraft.Snapshot().Factions.SelectMany(row => row.TargetCityIds).ToArray();
    Check(targets.Length == 3 && targets.Distinct().Count() == 3 && targets.All(mapCities.Contains),
        "Every map draw claims each chosen city once and keeps exactly three occupied cities.");
    seenEmptyCity |= targets.Contains(EmptyCity);
}
Check(seenEmptyCity, "An enabled empty-city candidate can be selected.");
mapDraft.SetFactionLocked(1, true);
var lockedMap = mapDraft.Snapshot().Factions.Single(row => row.Id == 1).TargetCityIds.ToArray();
mapDraft.DrawFactions(new Random(2026), includeEmpty: true);
var redrawnMap = mapDraft.Snapshot();
Check(redrawnMap.Factions[0].TargetCityIds.SequenceEqual(lockedMap) &&
      !redrawnMap.Factions[1].TargetCityIds.Intersect(lockedMap).Any(),
    "Locking a map faction preserves its entire drawn territory and reserves it from the other faction.");
var mapCommits = 0;
mapDraft.Confirm(last =>
{
    mapCommits++;
    Check(last.Factions.SequenceEqual(redrawnMap.Factions), "Confirmation commits the final visible map.");
});
ExpectInvalidOperation(() => mapDraft.Confirm(_ => mapCommits++), "The same map cannot commit twice.");
Check(mapCommits == 1, "Exactly one callback applies the final map.");

var cancellingMap = new CityShuffleDraft(mapForces, Array.Empty<CityShuffleWanderer>(), mapCities);
cancellingMap.DrawFactions(new Random(12));
try
{
    cancellingMap.Confirm(_ =>
    {
        cancellingMap.Cancel();
        throw new CityShufflePreflightException("Synthetic battle switched during confirmation.");
    });
    Check(false, "A blocked confirmation must not appear successful.");
}
catch (CityShufflePreflightException)
{
    Check(true, "The preflight refusal reaches the controller after cancellation inside confirmation.");
}
ExpectInvalidOperation(() => cancellingMap.Confirm(_ => mapCommits++),
    "A recoverable preflight failure may not reopen a cancelled battle.");
Check(mapCommits == 1, "A cancelled battle cannot apply through a replacement preview.");

var oneForce = new CityShuffleDraft(new[] { new CityShuffleFaction(1, new[] { Chengdu }) },
    Array.Empty<CityShuffleWanderer>(), new[] { Chengdu, EmptyCity }, new[] { EmptyCity });
oneForce.DrawFactions(new Random(9), includeEmpty: true);
Check(oneForce.Snapshot().Factions.Single().TargetCityIds.SequenceEqual(new[] { EmptyCity }),
    "The only force need not remain in place when an empty city is available.");
oneForce.SetFactionLocked(1, true);
oneForce.DrawFactions(new Random(10), includeEmpty: false);
Check(oneForce.Snapshot().Factions.Single().TargetCityIds.SequenceEqual(new[] { EmptyCity }),
    "Turning off empty-city draws does not revoke a locked empty destination.");

var originalAllowed = false;
var originalAvoidance = new CityShuffleDraft(new[] { new CityShuffleFaction(1, new[] { Chengdu }) },
    Array.Empty<CityShuffleWanderer>(), new[] { Chengdu, EmptyCity }, new[] { EmptyCity });
for (int seed = 0; seed < 32; seed++)
{
    originalAvoidance.DrawFactions(new Random(seed), includeEmpty: true, avoidOriginal: false);
    originalAllowed |= originalAvoidance.Snapshot().Factions[0].TargetCityIds.Single() == Chengdu;
}
Check(originalAllowed, "Disabling original-city avoidance allows an otherwise valid original placement.");
originalAvoidance.DrawFactions(new Random(22), includeEmpty: true);
Check(originalAvoidance.Snapshot().Factions[0].TargetCityIds.Single() == EmptyCity,
    "Original-city avoidance defaults on and finds a move when one exists.");

var fullMapCities = Enumerable.Range(1, 46).ToArray();
var fullMap = new CityShuffleDraft(
    [
        new CityShuffleFaction(1, fullMapCities.Take(24).ToArray()),
        new CityShuffleFaction(2, fullMapCities.Skip(24).Take(11).ToArray()),
        new CityShuffleFaction(3, fullMapCities.Skip(35).Take(10).ToArray())
    ], Array.Empty<CityShuffleWanderer>(), fullMapCities, [46]);
var fullMapTime = System.Diagnostics.Stopwatch.StartNew();
for (int seed = 0; seed < 24; seed++)
{
    bool includeLastEmpty = seed % 2 == 0;
    fullMap.DrawFactions(new Random(seed), includeEmpty: includeLastEmpty);
    var fullDraw = fullMap.Snapshot().Factions;
    Check(fullDraw.Select(row => row.TargetCityIds.Count).SequenceEqual(new[] { 24, 11, 10 }) &&
          fullDraw.SelectMany(row => row.TargetCityIds).Distinct().Count() == 45 &&
          fullDraw.Sum(row => row.OriginalCityIds.Intersect(row.TargetCityIds).Count()) == (includeLastEmpty ? 2 : 3),
        "A near-full map retains all city counts and reaches the provable minimum number of original destinations.");
}
Check(fullMapTime.Elapsed < TimeSpan.FromSeconds(5),
    "Twenty-four successive maximum-size map draws complete within the test's generous latency budget.");

ConnectedCitiesCases.Run(Check);
Console.WriteLine($"F10 city shuffle synthetic draft checks passed. Assertions={checks}");

static CityShuffleDraft MakeAtomicDrawDraft() => new(
    new CityShuffleFaction[] { new(1, new[] { Chengdu }), new(2, new[] { Xiangyang }) },
    new CityShuffleWanderer[] { new(LiShimin, Chengdu) },
    new[] { Chengdu, Xiangyang, Kaifeng, EmptyCity });

void ExpectInvalidOperation(Action action, string description)
{
    try
    {
        action();
    }
    catch (InvalidOperationException)
    {
        Check(true, description);
        return;
    }
    Check(false, description);
}

void ExpectInvalidData(Action action, string description)
{
    try
    {
        action();
    }
    catch (InvalidDataException)
    {
        Check(true, description);
        return;
    }
    Check(false, description);
}

void Check(bool condition, string description)
{
    if (!condition)
    {
        throw new InvalidOperationException(description);
    }
    checks++;
}

sealed class WandererDrawFailure : Random
{
    public int WandererCalls { get; private set; }

    public override int Next(int maxValue)
    {
        if (maxValue == 4)
        {
            WandererCalls++;
            throw new InvalidDataException("Synthetic failure in the four-city wanderer destination pool.");
        }
        return base.Next(maxValue);
    }

    public override int Next(int minValue, int maxValue) => maxValue - 1;
}
