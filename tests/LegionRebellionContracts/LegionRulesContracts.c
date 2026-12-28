#include "LegionNativeIo.h"
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <stdlib.h>

#include "../../src/Infrastructure/Settings/LegionSplit.h"
#include "../../src/Infrastructure/Settings/LegionSave.h"
#include "../../src/Infrastructure/Settings/LegionWorld.h"
#include "../../src/Infrastructure/Settings/LegionSaveIdentity.h"
#include "../../src/Infrastructure/Settings/LegionLoyalty.h"

enum {
    ORDINARY = 0,
    SPOUSE = 1,
    OATH = 2,
    LINEAL = 4,
    LIKE = 8,
    HATE = 16,
    SELF = 32
};

static unsigned int checks;
static unsigned int errors;

static void expect(const char *name, int64_t expected, int64_t actual)
{
    ++checks;
    if (actual == expected)
        return;

    ++errors;
    fprintf(stderr, "%s: expected %lld, got %lld\n",
        name, (long long)expected, (long long)actual);
}

static void check_intent(void)
{
    uint32_t threshold = LegionIntentThreshold(100, 3, 25000, 100000, ORDINARY, 0, 100);
    expect("A01 full loyalty threshold", 5000000, threshold);
    // The scheduler's actual draw comparison is verified separately.
    expect("A01 draw 0.49% falls below the threshold", 1, 4900000 < threshold);
    expect("A01 draw 0.50% equals the threshold", 1, 5000000 == threshold);
    expect("A02 Sima Yi, ordinary period", 15000000,
        LegionIntentThreshold(100, 5, 140000, 400000, ORDINARY, 0, 100));
    expect("A02 Sima Yi, succession period", 45000000,
        LegionIntentThreshold(100, 5, 140000, 400000, ORDINARY, 1, 100));
    expect("A03 most unfavorable nonzero factors", 100000,
        LegionIntentThreshold(100, 1, 15000, 100000, LIKE, 0, 100));
    expect("A04 boosted factors", 270000000,
        LegionIntentThreshold(100, 5, 50000, 100000, HATE, 1, 100));
    expect("A04 cap after multiplication", 500000000,
        LegionIntentThreshold(69, 5, 50000, 100000, HATE, 1, 300));
    expect("A04 high base alone does not require capping", 350000000,
        LegionIntentThreshold(69, 3, 25000, 100000, ORDINARY, 0, 100));
    expect("A05 spouse overrides other relations", 0,
        LegionIntentThreshold(100, 5, 50000, 100000, SPOUSE | HATE, 1, 100));
    expect("A05 oath sibling overrides other relations", 0,
        LegionIntentThreshold(100, 5, 50000, 100000, OATH | HATE, 1, 100));
    expect("A05 direct relative takes precedence", 9000000,
        LegionIntentThreshold(100, 5, 50000, 100000, LINEAL | LIKE | HATE, 1, 100));
    expect("A05 ruler cannot lead a rebellion", 0,
        LegionIntentThreshold(100, 5, 50000, 100000, SELF, 1, 100));

    const struct {
        int loyalty;
        uint32_t expected;
    } loyalty_cases[] = {
        {100, 5000000}, {99, 10000000}, {95, 10000000}, {94, 30000000},
        {90, 30000000}, {89, 60000000}, {85, 60000000}, {84, 100000000},
        {80, 100000000}, {79, 200000000}, {70, 200000000}, {69, 350000000},
        {0, 350000000}
    };

    for (size_t index = 0; index < sizeof loyalty_cases / sizeof loyalty_cases[0]; ++index) {
        char name[64];
        snprintf(name, sizeof name, "A09 loyalty %d", loyalty_cases[index].loyalty);
        expect(name, loyalty_cases[index].expected,
            LegionIntentThreshold(loyalty_cases[index].loyalty, 3, 25000, 100000,
                ORDINARY, 0, 100));
    }

    const struct {
        uint32_t troops;
        uint32_t expected;
    } troop_cases[] = {
        {19999, 2500000}, {20000, 5000000}, {29999, 5000000}, {30000, 7500000},
        {39999, 7500000}, {40000, 10000000}, {49999, 10000000}, {50000, 15000000}
    };

    for (size_t index = 0; index < sizeof troop_cases / sizeof troop_cases[0]; ++index) {
        char name[64];
        snprintf(name, sizeof name, "A10 share %u/100000", troop_cases[index].troops);
        expect(name, troop_cases[index].expected,
            LegionIntentThreshold(100, 3, troop_cases[index].troops, 100000,
                ORDINARY, 0, 100));
    }

    expect("A10 zero multiplier survives succession", 0,
        LegionIntentThreshold(69, 5, 50000, 100000, HATE, 1, 0));
    expect("A10 ratio multiplication wider than 32 bits", 15000000,
        LegionIntentThreshold(100, 3, UINT32_C(2100000000), UINT32_C(4200000000),
            ORDINARY, 0, 100));
}

static void check_ballot(void)
{
    expect("B02 ten officers", 6, LegionRequiredSupport(10, 35));
    expect("B02 twenty officers", 7, LegionRequiredSupport(20, 35));
    expect("B02 forty officers", 14, LegionRequiredSupport(40, 35));
    expect("B02 seventy-six officers", 27, LegionRequiredSupport(76, 35));
    expect("B02 lowest setting still requires six", 6, LegionRequiredSupport(20, 25));
    expect("B02 maximum setting rounds upward", 46, LegionRequiredSupport(76, 60));

    expect("B03 ordinary", 40, LegionFollowPercent(100, ORDINARY, ORDINARY, 0));
    expect("B03 likes commander only", 75, LegionFollowPercent(100, LIKE, ORDINARY, 0));
    expect("B03 likes ruler only", 5, LegionFollowPercent(100, ORDINARY, LIKE, 0));
    expect("B03 likes both", 40, LegionFollowPercent(100, LIKE, LIKE, 0));
    expect("B03 adjustment is applied before clamp", 25,
        LegionFollowPercent(100, ORDINARY, LIKE, 20));
    expect("B03 relation modifiers accumulate before clamp", 65,
        LegionFollowPercent(100, LINEAL | LIKE, LINEAL, 0));
    expect("B03 high result clamps", 95, LegionFollowPercent(85, LINEAL, ORDINARY, 20));
    expect("B03 low result clamps", 5, LegionFollowPercent(100, HATE, LINEAL, -20));

    expect("B04 ruler's oath wins over commander's spouse", 0,
        LegionFollowPercent(100, SPOUSE, OATH, 20));
    expect("B04 commander's oath overrides adjustment", 100,
        LegionFollowPercent(100, OATH, LINEAL | LIKE, -20));
}

typedef struct
{
    LegionHistory history;
    LegionOptions options;
    LegionPhase phase;
    LegionCandidate candidates[3];
    LegionVoter voters[3][76];
    unsigned int commits, reports;
    uint64_t reportedCorps[3];
    enum LegionCommitResult outcomes[3];
    unsigned int reportedSupport[3], reportedRequired[3];
    unsigned int committedSupport;
    uint64_t firstSupport;
    enum LegionCommitResult verdict;
} PhaseFixture;

static void setup_phase(PhaseFixture *test, int candidates)
{
    *test = (PhaseFixture){0};
    test->history.seed = 19;
    test->history.lastCheck = -1;
    test->options = (LegionOptions){300, 0, 2, 35, 3, 5, 1, 1};
    test->phase = (LegionPhase){108, 0, 1, 5, 100, 69, test->candidates, candidates};
    test->verdict = LegionCommitted;

    for (int index = 0; index < candidates; ++index) {
        LegionCandidate *candidate = &test->candidates[index];
        uint64_t commander = 100 + 10 * index;
        *candidate = (LegionCandidate){
            .force = 10 + index, .corps = 20 + index, .commander = commander,
            .ruler = 900 + index, .forceCities = 6, .corpsCities = 2,
            .corpsTroops = 30000, .forceTroops = 60000, .appointed = 72,
            .successionUntil = 144, .loyalty = 69, .ambition = 5, .complete = 1,
            .voters = test->voters[index], .voterCount = 10
        };
        for (uint32_t voter = 0; voter < 10; ++voter) {
            test->voters[index][voter] = (LegionVoter){
                commander + voter, 100, OATH, ORDINARY
            };
        }
        test->voters[index][0] = (LegionVoter){commander, 69, SELF, HATE};
    }
}

static enum LegionCommitResult fixture_commit(void *context, const LegionCandidate *candidate,
    const uint64_t *support, uint32_t count, uint64_t *founded)
{
    PhaseFixture *test = context;
    ++test->commits;
    test->committedSupport = count;
    test->firstSupport = support[0];
    *founded = candidate->force + 1000;
    return test->verdict;
}

static void fixture_report(void *context, const LegionCandidate *candidate, uint32_t support,
    uint32_t required, enum LegionCommitResult outcome)
{
    PhaseFixture *test = context;
    unsigned int index = test->reports++;
    if (index >= 3)
        return;

    test->reportedCorps[index] = candidate->corps;
    test->outcomes[index] = outcome;
    test->reportedSupport[index] = support;
    test->reportedRequired[index] = required;
}

static void resolve(PhaseFixture *test)
{
    uint64_t support[LEGION_MAX_VOTERS];
    LegionResolvePhase(&test->history, &test->options, &test->phase,
        fixture_commit, fixture_report, test, support);
}

static void check_eligibility(void)
{
    PhaseFixture test;
    setup_phase(&test, 1);
    resolve(&test);
    expect("B01 all exact minimums qualify", 1, test.commits);
    expect("B02 every supporter counted once", 10, test.committedSupport);
    expect("B02 commander occupies one entry", 100, test.firstSupport);

    setup_phase(&test, 1);
    test.candidates[0].forceCities = 5;
    resolve(&test);
    expect("B01 five force cities", 0, test.commits);

    setup_phase(&test, 1);
    test.candidates[0].corpsCities = 1;
    resolve(&test);
    expect("B01 one corps city", 0, test.commits);

    setup_phase(&test, 1);
    test.candidates[0].voterCount = 9;
    resolve(&test);
    expect("B01 nine members", 0, test.commits);

    setup_phase(&test, 1);
    test.candidates[0].corpsTroops = 29999;
    resolve(&test);
    expect("B01 29999 troops", 0, test.commits);

    setup_phase(&test, 1);
    test.candidates[0].appointed = 73;
    resolve(&test);
    expect("B01 35-turn appointment", 0, test.commits);

    setup_phase(&test, 1);
    test.candidates[0].direct = 1;
    resolve(&test);
    expect("B01 ruler's direct corps", 0, test.commits);

    setup_phase(&test, 1);
    test.candidates[0].containsCapital = 1;
    resolve(&test);
    expect("C07 old capital cannot be taken", 0, test.commits);

    setup_phase(&test, 1);
    test.voters[0][1].id = test.voters[0][0].id;
    resolve(&test);
    expect("B02 duplicate commander invalidates snapshot", 0, test.commits);
    expect("B02 duplicate commander incurs no penalty", 0, test.history.coolingCount);

    setup_phase(&test, 1);
    test.voters[0][9].loyalty = 255;
    resolve(&test);
    expect("A09 unknown fixed loyalty invalidates ballot", 0, test.commits);
    expect("A09 unknown fixed loyalty incurs no penalty", 0, test.history.coolingCount);

    setup_phase(&test, 1);
    test.candidates[0].nativeChange = 1;
    resolve(&test);
    expect("C08 native rebellion excludes affected corps", 0, test.commits);
    expect("C08 no annual use", 0, test.history.successCount);

    setup_phase(&test, 1);
    test.options.allowPlayer = 0;
    test.candidates[0].player = 1;
    resolve(&test);
    expect("D07 player force exempt", 0, test.commits);
    setup_phase(&test, 1);
    test.options.allowPlayer = 0;
    resolve(&test);
    expect("D07 AI force still qualifies", 1, test.commits);
}

static void setup_close_ballot(PhaseFixture *test, unsigned int yes)
{
    setup_phase(test, 1);
    test->candidates[0].voterCount = 76;
    for (unsigned int index = 1; index < 76; ++index)
        test->voters[0][index] = (LegionVoter){
            100 + index, 100, OATH, index < yes ? ORDINARY : OATH
        };
}

static void check_phase_ballot(void)
{
    PhaseFixture test;
    setup_close_ballot(&test, 26);
    resolve(&test);
    expect("B05 26 supporting officers", 26, test.reportedSupport[0]);
    expect("B05 minimum total", 27, test.reportedRequired[0]);
    expect("B05 26 fails", LegionInsufficientSupport, test.outcomes[0]);
    expect("B05 failure does not commit", 0, test.commits);
    expect("B05 failure does not spend annual use", 0, test.history.successCount);
    expect("B05 failed leader cooldown", 1, test.history.coolingCount);
    expect("B05 failed leader expiry", 144, test.history.cooling[0].until);

    setup_close_ballot(&test, 27);
    resolve(&test);
    expect("B05 27 supporting officers", 27, test.reportedSupport[0]);
    expect("B05 passes without second draw", LegionCommitted, test.outcomes[0]);
    expect("B05 commit exactly once", 1, test.commits);
    resolve(&test);
    expect("B05 same phase replay", 1, test.commits);

    setup_phase(&test, 3);
    test.history.seed = 81;
    for (unsigned int index = 1; index < 10; ++index)
        test.voters[0][index].rulerRelation = OATH;
    resolve(&test);
    expect("B08 seed 81 first corps fails", 20, test.reportedCorps[0]);
    expect("B08 first result", LegionInsufficientSupport, test.outcomes[0]);
    expect("B08 second corps succeeds", 21, test.reportedCorps[1]);
    expect("B08 second result", LegionCommitted, test.outcomes[1]);
    expect("B08 third corps was not reported", 2, test.reports);
    expect("B08 third corps incurred no penalty", 1, test.history.coolingCount);
    expect("B08 winner consumed one annual use", 1, test.history.successCount);

    setup_phase(&test, 1);
    test.verdict = LegionCancelled;
    resolve(&test);
    expect("C07 technical cancellation gets no penalty", 0, test.history.coolingCount);
    expect("C07 technical cancellation consumes no use", 0, test.history.successCount);
    resolve(&test);
    expect("C07 technical cancellation does not reattempt", 1, test.commits);

    setup_phase(&test, 1);
    test.verdict = LegionRollbackFailed;
    resolve(&test);
    expect("C07 unrecovered failure locks further work", LegionRestoreFailed, test.history.stop);
    expect("C07 unrecovered failure does not consume use", 0, test.history.successCount);
    setup_phase(&test, 1);
    test.verdict = LegionCommittedPublicationFailed;
    resolve(&test);
    expect("C07 publication failure reports committed outcome", LegionCommittedPublicationFailed, test.outcomes[0]);
    expect("C07 publication failure records founded force", 1, test.history.successCount);
    expect("C07 publication failure stops future checks", LegionPublicationFailed, test.history.stop);
    expect("C07 publication failure does not punish votes", 0, test.history.coolingCount);
    test.phase.turn += 18;
    resolve(&test);
    expect("C07 publication failure never retries a founded force", 1, test.commits);
}

static void check_clock(void)
{
    PhaseFixture test;
    setup_phase(&test, 1);
    test.phase.turn = 107;
    resolve(&test);
    expect("D01 no attempt at 107 elapsed", 0, test.commits);
    test.phase.turn = 108;
    resolve(&test);
    expect("D01 attempt at 108 elapsed", 1, test.commits);

    setup_phase(&test, 0);
    test.phase.turn = 719;
    resolve(&test);
    expect("D01 no permanent stop at 719 elapsed", LegionCanContinue, test.history.stop);
    test.phase.turn = 720;
    resolve(&test);
    expect("D01 elapsed stop at 720", LegionElapsed, test.history.stop);

    setup_phase(&test, 1);
    test.phase.turn = 109;
    resolve(&test);
    expect("D01 later ordinary day does not draw", 0, test.commits);

    setup_phase(&test, 1);
    resolve(&test);
    expect("D02 stored source protection", 216, test.history.successes[0].sourceProtectedUntil);
    expect("D02 stored founded protection", 288, test.history.successes[0].foundedProtectedUntil);
    test.options.sourceCooldownYears = 1;
    test.phase.turn = 126;
    resolve(&test);
    expect("D03 same-year July does not draw", 1, test.commits);
    expect("D02 old source protection did not shrink", 216, test.history.successes[0].sourceProtectedUntil);

    test.phase.turn = 144;
    test.candidates[0].force = 30;
    test.candidates[0].commander = 101;
    test.voters[0][0] = (LegionVoter){99, 100, OATH, ORDINARY};
    test.voters[0][1] = (LegionVoter){101, 69, SELF, HATE};
    // Start from a known next-period random input, independent of earlier outcomes.
    test.history.seed = 2;
    resolve(&test);
    expect("D03 new January marked as checked", 144, test.history.lastCheck);
    expect("D03 eligible other force can spend the new annual use", 2, test.history.successCount);

    setup_phase(&test, 1);
    test.phase.forceCount = 4;
    resolve(&test);
    expect("D04 four forces permanent stop", LegionFewForces, test.history.stop);
    test.phase.forceCount = 5;
    test.phase.turn = 126;
    resolve(&test);
    expect("D04 count recovery cannot restart", LegionFewForces, test.history.stop);

    setup_phase(&test, 0);
    resolve(&test);
    expect("D04 69 occupied cities is below boundary", LegionCanContinue, test.history.stop);
    test.phase.largestForceCities = 70;
    test.phase.turn = 109;
    resolve(&test);
    expect("D04 70/100 locks on non-boundary day", LegionDominantForce, test.history.stop);

    setup_phase(&test, 0);
    test.history.successCount = 5;
    resolve(&test);
    expect("D04 fifth success exhausts limit", LegionLimitReached, test.history.stop);

    setup_phase(&test, 1);
    test.phase.concluded = 1;
    test.phase.forceCount = 4;
    resolve(&test);
    expect("D05 native conclusion wins", LegionCanContinue, test.history.stop);
    expect("D05 native conclusion prevents checks", -1, test.history.lastCheck);
    expect("D05 native conclusion prevents writes", 0, test.commits);

    setup_phase(&test, 1);
    test.history.successCount = 1;
    test.history.successes[0] = (LegionSuccess){100, 80, 81, 36, 0, 0};
    resolve(&test);
    expect("D05 commander cannot repeat after changing forces", 0, test.commits);

    setup_phase(&test, 1);
    test.history.coolingCount = 1;
    test.history.cooling[0] = (LegionCooling){100, 109};
    resolve(&test);
    expect("B06 elapsed 35 keeps personal cooldown in another corps", 0, test.commits);
    setup_phase(&test, 1);
    test.history.coolingCount = 1;
    test.history.cooling[0] = (LegionCooling){100, 108};
    resolve(&test);
    expect("B06 elapsed 36 expires personal cooldown", 1, test.commits);
    expect("B06 expired record removed", 0, test.history.coolingCount);

    setup_phase(&test, 1);
    test.history.lastTurn = 109;
    resolve(&test);
    expect("D10 backward time blocks unknown branch", LegionHistoryUncertain, test.history.stop);
    expect("D10 unknown branch does not commit", 0, test.commits);

    setup_phase(&test, 1);
    test.history.firstObserved = 108;
    resolve(&test);
    expect("D10 first observed fixed date does not draw", 0, test.commits);
}
static uint64_t fixture_return(void *context, uint64_t person, uint64_t force, uint64_t capital)
{
    unsigned int *unplaced = context;
    (void)force;
    return person == *unplaced ? 0 : capital;
}

static void check_split_plan(void)
{
    LegionTown towns[28];
    LegionTown plannedTowns[28];
    LegionPerson people[260];
    LegionPerson plannedPeople[260];
    uint64_t support[32];
    LegionFieldUnit units[2] = {
        {300, 10, 21, 2, 9, 0, 0},
        {301, 10, 21, 35, 2, 0, 10}
    };
    LegionFieldUnit plannedUnits[2];

    for (uint32_t index = 0; index < 28; ++index)
        towns[index] = (LegionTown){
            index + 1, 10, index < 8 ? 21 : 20, 0,
            index == 0 || index == 1 ? 20000 :
                index < 8 ? (index == 7 ? 15000 : 17000) : 13000,
            1
        };
    towns[0].governor = 34;
    for (uint32_t index = 0; index < 260; ++index)
        people[index] = (LegionPerson){
            index + 1, 10, index && index <= 76 ? 21 : 20,
            index && index <= 76 ? 1 : 9, 0, 100, 1, 0
        };
    for (uint32_t index = 0; index < 32; ++index)
        support[index] = index + 2;

    people[33].loyalty = 255;
    people[1].town = 2;
    people[1].unit = 300;
    people[2].unit = 301;
    people[34].unit = 301;
    LegionSplitInput input = {
        10, 21, 2, 1, 9, 20, 11, towns, 28, people, 260, units, 2, support, 32
    };
    LegionSplitPlan plan = {plannedTowns, plannedPeople, plannedUnits, 0};
    unsigned int unplaced = 0;

    expect("C01 complete plan", 1, LegionPlanSplit(&input, &plan, fixture_return, &unplaced));
    if (plan.capital == 0)
        return;

    uint32_t newTowns = 0, oldTowns = 0, newPeople = 0, oldPeople = 0;
    uint32_t newTroops = 0, oldTroops = 0;
    for (uint32_t index = 0; index < 28; ++index) {
        expect("C01 town id preserved", towns[index].id, plannedTowns[index].id);
        expect("C01 each garrison conserved", towns[index].troops, plannedTowns[index].troops);
        if (plannedTowns[index].force == 11) {
            ++newTowns;
            newTroops += plannedTowns[index].troops;
        } else if (plannedTowns[index].force == 10) {
            ++oldTowns;
            oldTroops += plannedTowns[index].troops;
        }
    }
    for (uint32_t index = 0; index < 260; ++index) {
        expect("C01 unique person id preserved", people[index].id, plannedPeople[index].id);
        newPeople += plannedPeople[index].force == 11;
        oldPeople += plannedPeople[index].force == 10;
    }
    expect("C01 transferred cities", 8, newTowns);
    expect("C01 retained cities", 20, oldTowns);
    expect("C01 transferred officers", 32, newPeople);
    expect("C01 retained officers", 228, oldPeople);
    expect("C01 transferred garrison", 140000, newTroops);
    expect("C01 retained garrison", 260000, oldTroops);
    expect("C02 governor refuses but garrison remains", 20000, plannedTowns[0].troops);
    expect("C02 governor's position removed", 0, plannedTowns[0].governor);
    expect("C02 governor retains allegiance", 10, plannedPeople[33].force);
    expect("C02 refusing governor retains exact raw loyalty byte", 255, plannedPeople[33].loyalty);
    expect("C02 governor sent to old capital in fallback", 9, plannedPeople[33].town);
    expect("C03 smaller best-garrison id", 1, plan.capital);
    expect("C03 commander keeps unit 300", 300, plannedPeople[1].unit);
    expect("C03 unit 300 retains id", 300, plannedUnits[0].id);
    expect("C03 unit 300 retains commander", 2, plannedUnits[0].general);
    expect("C03 commander stays in the founding army", 11, plannedUnits[0].force);
    expect("C04 refused general's unit stays", 10, plannedUnits[1].force);
    expect("C04 supporting deputy leaves old unit", 0, plannedPeople[2].unit);
    expect("C04 supporting deputy placed in new capital", 1, plannedPeople[2].town);
    expect("C04 supporting deputy loyalty set to 95", 95, plannedPeople[2].loyalty);
    expect("C05 changed allegiance invalidates old order", 0, plannedUnits[0].targetTown);
    expect("C05 former unit does not turn an allied order into an attack", 0, plannedUnits[1].targetTown);

    units[0].targetTown = 3;
    units[1].targetTown = 9;
    expect("C05 legal return destination plan succeeds",
        1, LegionPlanSplit(&input, &plan, fixture_return, &unplaced));
    expect("C05 legal allied return destination is retained", 3, plannedUnits[0].targetTown);
    expect("C05 retained unit can still return to its own capital", 9, plannedUnits[1].targetTown);

    support[1] = 4;
    for (uint32_t index = 2; index < 31; ++index)
        support[index] = index + 3;
    support[31] = 35;
    expect("C04 same number of supporters, reversed unit allegiances",
        1, LegionPlanSplit(&input, &plan, fixture_return, &unplaced));
    expect("C04 supporting general's unit transfers", 11, plannedUnits[1].force);
    expect("C04 refusing deputy leaves transferred unit", 0, plannedPeople[2].unit);
    expect("C04 refusing deputy placed in old capital", 9, plannedPeople[2].town);

    unplaced = 3;
    expect("C07 no legal return city rejects plan",
        0, LegionPlanSplit(&input, &plan, fixture_return, &unplaced));
    expect("C07 original person data not mutated", 301, people[2].unit);
    expect("C07 original city not moved", 10, towns[0].force);
    unplaced = 0;
    input.oldCapital = 1;
    expect("C07 original capital in transferred region rejects plan",
        0, LegionPlanSplit(&input, &plan, fixture_return, &unplaced));
    input.oldCapital = 9;
    input.newForce = 10;
    expect("C07 occupied force identity rejects plan",
        0, LegionPlanSplit(&input, &plan, fixture_return, &unplaced));
}

typedef struct
{
    uint64_t words[3];
    unsigned int writes, order[6], failAt, checkPass, restorePass, stable;
    unsigned int refuseRestore;
} TransactionFixture;

static int transaction_current(void *context)
{
    return ((TransactionFixture *)context)->stable != 0;
}

static int transaction_read(void *context, uint64_t object, uint32_t field, uint64_t *value)
{
    TransactionFixture *test = context;
    if (object == 0 || object > 3 || field != 1)
        return 0;
    *value = test->words[object - 1];
    return 1;
}

static int transaction_write(void *context, uint64_t object, uint32_t field, uint64_t value)
{
    TransactionFixture *test = context;
    (void)field;
    if (test->writes < 6)
        test->order[test->writes] = (unsigned int)object;
    ++test->writes;
    if (test->refuseRestore && value == object)
        return 0;
    test->words[object - 1] = value;
    return test->writes != test->failAt;
}

static int transaction_check(void *context)
{
    TransactionFixture *test = context;
    return test->checkPass && test->words[0] == 10 && test->words[1] == 20 && test->words[2] == 30;
}

static int transaction_restored(void *context)
{
    TransactionFixture *test = context;
    return test->restorePass && test->words[0] == 1 && test->words[1] == 2 && test->words[2] == 3;
}

static void check_split_transaction(void)
{
    const LegionWriteAccess access = {
        transaction_current, transaction_read, transaction_write, transaction_check, transaction_restored
    };
    const LegionChange changes[] = {{1, 1, 1, 10}, {2, 1, 2, 20}, {3, 1, 3, 30}};
    const TransactionFixture initial = {.words = {1, 2, 3}, .checkPass = 1, .restorePass = 1, .stable = 1};
    TransactionFixture test = initial;
    expect("C07 all staged writes verified", LegionCommitted,
        LegionCommitChanges(changes, 3, &access, &test));
    expect("C07 exactly one write per change", 3, test.writes);

    for (unsigned int failAt = 1; failAt <= 3; ++failAt) {
        test = initial;
        test.failAt = failAt;
        expect("C07 injected write mutates then fails", LegionCancelled,
            LegionCommitChanges(changes, 3, &access, &test));
        expect("C07 complete original values restored", 1, transaction_restored(&test));
        expect("C07 no write beyond failure point", failAt * 2, test.writes);
        for (unsigned int offset = 0; offset < failAt; ++offset)
            expect("C07 rollback is reverse order", failAt - offset, test.order[failAt + offset]);
    }

    test = initial;
    test.checkPass = 0;
    expect("C07 conservation check failure restores all writes", LegionCancelled,
        LegionCommitChanges(changes, 3, &access, &test));
    expect("C07 conservation failure leaves original values", 1, transaction_restored(&test));
    expect("C07 conservation rollback starts at last write", 3, test.order[3]);

    test = initial;
    test.failAt = 2;
    test.refuseRestore = 1;
    expect("C07 lost rollback access is distinguished", LegionRollbackFailed,
        LegionCommitChanges(changes, 3, &access, &test));

    test = initial;
    test.words[1] = 99;
    expect("C07 stale world refuses to start", LegionWorldChanged,
        LegionCommitChanges(changes, 3, &access, &test));
    expect("C07 stale world has no writes", 0, test.writes);

    test = initial;
    test.stable = 0;
    expect("C07 in-flight save or reentry refuses to start", LegionWorldChanged,
        LegionCommitChanges(changes, 3, &access, &test));
    expect("C07 in-flight save or reentry has no writes", 0, test.writes);
}
/* Test double only for the injectable digest provider. Codec, checks and state are production. */
static int fixture_digest(LegionSaveBytes first, LegionSaveBytes second, uint8_t digest[32])
{
    uint32_t value = UINT32_C(2166136261);
    LegionSaveBytes spans[] = {first, second};
    for (unsigned int part = 0; part < 2; ++part)
        for (size_t index = 0; index < spans[part].size; ++index)
            value = (value ^ spans[part].data[index]) * UINT32_C(16777619);
    for (unsigned int index = 0; index < 32; ++index)
        digest[index] = (uint8_t)(value >> (8 * (index % 4)));
    return 1;
}

static void check_state_and_save(void)
{
    LegionState active, decoded;
    LegionStartState(&active, 1, 101, 19, 7200, 7380);
    expect("A08 initial ruler observed", 1, LegionObserveRuler(&active, 1, 10, 90, 0, 7380));
    expect("A08 initial ruler does not grant succession", 0, active.forces[1].successorUntil);
    expect("A06 death and selection observed", 1, LegionObserveRuler(&active, 1, 10, 91, 90, 7389));
    expect("A06 expiry 206 April upper", 7425, active.forces[1].successorUntil);
    expect("A07 second death accepted", 1, LegionObserveRuler(&active, 1, 10, 92, 91, 7398));
    expect("A07 second death renews interval", 7434, active.forces[1].successorUntil);
    expect("A08 abdication accepted", 1, LegionObserveRuler(&active, 1, 10, 93, 0, 7399));
    expect("A08 abdication cancels interval", 0, active.forces[1].successorUntil);
    expect("B01 first appointment", 1, LegionObserveAppointment(&active, 1, 20, 10, 100, 7380, 0));
    expect("B01 same commander without new event", 1, LegionObserveAppointment(&active, 1, 20, 10, 100, 7398, 0));
    expect("B01 established appointment retained", 7380, active.corps[1].appointed);
    expect("B01 same commander reappointed", 1, LegionObserveAppointment(&active, 1, 20, 10, 100, 7398, 1));
    expect("B01 appointment reset on confirmed event", 7398, active.corps[1].appointed);

    expect("D08 death state before save", 1, LegionObserveRuler(&active, 1, 10, 94, 93, 7399));
    active.history.lastTurn = 7399;
    active.history.lastCheck = 7398;
    uint8_t payload[8192];
    uint32_t bytes = LegionEncodeState(&active, payload, sizeof payload);
    expect("D08 state size matches codec", LegionStateBytes(&active), bytes);
    if (!bytes)
        return;

    uint8_t header[0x126] = {92};
    memcpy(header + 4, "SN14SVEXVER0000", 16);
    uint8_t body[] = {92, 0, 0, 0, 77, 0, 0, 0, 101, 0, 0, 0, 102, 0, 0, 0,
        104, 0, 0, 0, 105, 0, 0, 0};
    uint8_t suffix[2 * (sizeof payload + 88)];
    LegionSaveView view = {{header, sizeof header}, {body, sizeof body}, {0, 0}};
    const uint8_t *borrowed;
    size_t borrowedSize;
    expect("D10 unmarked does not establish new campaign", LegionSaveMissing,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
    size_t frame = LegionSaveAppend(view, payload, bytes, suffix, sizeof suffix, fixture_digest);
    expect("D08 frame contains exact bounded payload", bytes + 88, frame);
    if (!frame)
        return;

    view.suffix = (LegionSaveBytes){suffix, frame};
    expect("D08 verified round trip", LegionSaveReady,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
    expect("D08 round trip decodes", 1, LegionDecodeState(&decoded, borrowed, (uint32_t)borrowedSize));
    expect("D08 branch identity", 101, decoded.branch);
    expect("D08 no expiration drift", 7435, decoded.forces[1].successorUntil);
    expect("D08 retained processed period", 7398, decoded.history.lastCheck);

    body[4] ^= 1;
    expect("D08 same-length different native branch refused", LegionSaveInvalid,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
    expect("D08 no stale payload on failure", 1, borrowed == NULL && borrowedSize == 0);
    body[4] ^= 1;
    suffix[frame - 1] ^= 1;
    expect("D10 corrupted digest refused", LegionSaveInvalid,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
    suffix[frame - 1] ^= 1;
    view.suffix.size = frame - 1;
    expect("D10 truncated suffix refused", LegionSaveInvalid,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
    memcpy(suffix + frame, suffix, frame);
    view.suffix.size = frame * 2;
    expect("D10 duplicate suffix refused", LegionSaveInvalid,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
    expect("D09 resume after compatibility-only interval", 1, LegionResumeState(&decoded, 7416));
    expect("D09 resume date already processed", 7416, decoded.history.lastCheck);
    expect("D09 proven succession expiry unchanged", 7435, decoded.forces[1].successorUntil);
    expect("D09 appointment across gap restarts at observation", 7416, decoded.corps[1].appointed);
    expect("D09 rollback in time rejected", 0, LegionResumeState(&decoded, 7415));
    view.suffix.size = 0;
    expect("D09 closed native rebuild loses suffix evidence", LegionSaveMissing,
        LegionSaveRead(view, &borrowed, &borrowedSize, fixture_digest));
}
typedef struct {
    int published, withdrawals, allow, fail;
} NativeJournalFixture;

static int native_exclusive(void *context) { return ((NativeJournalFixture *)context)->allow; }

static int native_publish(void *context)
{
    NativeJournalFixture *fixture = context;
    fixture->published = 1;
    return !fixture->fail;
}

static int native_withdraw(void *context)
{
    NativeJournalFixture *fixture = context;
    fixture->published = 0;
    ++fixture->withdrawals;
    return 1;
}

static int native_verify(void *context, int committed)
{
    return ((NativeJournalFixture *)context)->published == committed;
}

static void check_native_journal(void)
{
    uint8_t addresses[] = {7, 80, 9};
    LegionNativeEdit edits[] = {{addresses, 7, 17, 1}, {addresses + 2, 9, 19, 1}};
    LegionNativeJournal journal = {edits, 2, 2};
    NativeJournalFixture fixture = {0, 0, 1, 1};
    LegionNativePublication publication = {
        &fixture, native_exclusive, native_publish, native_withdraw, native_verify, NULL
    };
    expect("C07 native publication failure rolls back", LegionCancelled,
        LegionApplyNativeJournal(&journal, &publication));
    expect("C07 native rollback withdraws partial publication", 1, fixture.withdrawals);
    expect("C07 native rollback restores first word", 7, addresses[0]);
    expect("C07 native rollback restores final word", 9, addresses[2]);
    expect("C07 unrelated native byte unchanged", 80, addresses[1]);
    fixture.fail = 0;
    expect("C06 isolated native journal commits", LegionCommitted,
        LegionApplyNativeJournal(&journal, &publication));
    expect("C06 native byte verified after publish", 19, addresses[2]);
    expect("C07 stale journal cannot republish", LegionWorldChanged,
        LegionApplyNativeJournal(&journal, &publication));
}
enum HookCase { Uncertain, Uncompressed, Allocation, Hashing, NoAppend, PartialAppend,
    Compression, Ordinary, Success, BoundSuccess };

static enum HookCase hookCase;
static unsigned int writes, compressions, commits, serializations;

static void *hook_allocate(size_t bytes) { return hookCase == Allocation ? NULL : malloc(bytes); }
static int hook_hash(LegionSaveBytes a, LegionSaveBytes b, uint8_t digest[32])
{
    return hookCase != Hashing && fixture_digest(a, b, digest);
}
static uint8_t hook_append(void *stream, const void *data, uint32_t bytes)
{
    ++writes;
    if (hookCase == NoAppend) return 0;
    uintptr_t cursor;
    memcpy(&cursor, (uint8_t *)stream + 0x30, sizeof cursor);
    memcpy((void *)cursor, data, hookCase == PartialAppend ? 1 : bytes);
    return hookCase != PartialAppend;
}
static void hook_serialize(void *context, void *stream)
{
    (void)context;
    (void)stream;
    ++serializations;
}
static int hook_select(void *host, const LegionState **state)
{
    *state = host;
    return hookCase == Uncertain ? -1 : hookCase == Ordinary ? 0 : 1;
}
static uint8_t hook_compress(void *stream, uint32_t bytes)
{
    (void)stream;
    (void)bytes;
    ++compressions;
    return hookCase != Compression;
}
static uint8_t hook_commit(void *stream)
{
    (void)stream;
    ++commits;
    return 1;
}

static void check_save_hooks(void)
{
    LegionState state;
    LegionStartState(&state, 1, 2, 3, 0, 0);
    LegionSaveHooks hooks = {
        .host = &state, .io = {hook_allocate, free, hook_append, hook_hash},
        .selectWrite = hook_select, .serializeWorld = hook_serialize,
        .compress = hook_compress, .commit = hook_commit
    };
    LegionIdentity boundIdentity = {0};
    expect("D09 successful-load epoch for bound write", 1, LegionIdentityBegin(&boundIdentity, NULL, 6));
    for (hookCase = Uncertain; hookCase <= BoundSuccess; ++hookCase) {
        uint8_t context[0x40] = {0}, stream[0x90] = {0}, raw[32768] = {92};
        const uint8_t body[] = {92, 0, 0, 0, 101, 0, 0, 0, 102, 0, 0, 0,
            104, 0, 0, 0, 105, 0, 0, 0};
        uint32_t header = 0x126, used = header + sizeof body;
        uintptr_t block[] = {(uintptr_t)raw};
        uint32_t length[] = {used};
        uintptr_t pointers[] = {(uintptr_t)(raw + used), (uintptr_t)(raw + sizeof raw),
            (uintptr_t)raw, (uintptr_t)block, (uintptr_t)(block + 1),
            (uintptr_t)length, (uintptr_t)(length + 1)};
        size_t offsets[] = {0x30, 0x38, 0x40, 0x58, 0x60, 0x70, 0x78};
        memcpy(raw + 4, "SN14SVEXVER0000", 16);
        memcpy(raw + header, body, sizeof body);
        memcpy(context + 0x1c, &header, sizeof header);
        context[0x28] = hookCase != Uncompressed;
        memcpy(stream + 0x28, &used, sizeof used);
        for (size_t i = 0; i < sizeof offsets / sizeof offsets[0]; ++i)
            memcpy(stream + offsets[i], &pointers[i], sizeof pointers[i]);

        writes = compressions = commits = serializations = 0;
        char label[80];
        hooks.writeIdentity = hookCase == BoundSuccess ? &boundIdentity : NULL;
        int writeExpected = hookCase == Ordinary ? LegionSaveWriteOrdinary :
            hookCase == Success || hookCase == BoundSuccess || hookCase == Compression ? LegionSaveWriteAppended : LegionSaveWriteFailed;
        snprintf(label, sizeof label, "D09 save hook %d write result", hookCase);
        expect(label, writeExpected, LegionSaveHookWrite(context, stream, &hooks));
        expect("D09 original serialization runs once", 1, serializations);
        expect("D09 native append called only after validation",
            hookCase == NoAppend || hookCase == PartialAppend || hookCase == Compression || hookCase == Success || hookCase == BoundSuccess, writes);
        if (hookCase == PartialAppend)
            expect("D09 partial mutation reaches only scratch stream", 'K', raw[used]);

        if (hookCase == BoundSuccess)
            expect("D09 hook appends bound-state payload", 0, memcmp(raw + used + 56, "LSI2", 4));
        int allowed = hookCase == Ordinary || hookCase == Success || hookCase == BoundSuccess;
        expect("D09 compression result", allowed, LegionSaveHookCompress(stream, header, &hooks));
        expect("D09 compressor reached only on valid stream", allowed || hookCase == Compression, compressions);
        expect("D09 disk commit outcome", allowed, LegionSaveHookCommit(stream, &hooks));
        snprintf(label, sizeof label, "D09 save hook %d count of native commit calls", hookCase);
        expect(label, allowed, commits);
    }
}
static int routeMode;
static uint64_t routeDestination;
static uint64_t routeUnitOwner, routeUnitLeader;
static unsigned int routeTransferredTowns;

static int route_current(void *context) { (void)context; return 1; }
static enum LegionRouteDistance route_distance(void *context, uint16_t person,
    uint16_t destination, uint16_t force, uint32_t *distance)
{
    (void)context;
    (void)person;
    (void)force;
    if (routeMode == 2) return LegionDestinationUnreachable;
    if (routeMode == 1 && destination == 4) return LegionDistanceUnknown;
    *distance = routeMode == 3 && destination == 5 ? 0 : destination == 3 ? 20 : 8;
    return LegionDestinationReachable;
}
static uint64_t route_fixture_destination(void *context, uint64_t person, uint64_t force, uint64_t capital)
{
    const LegionWorld *world = context;
    uint64_t selected = 0;
    uint32_t best = UINT32_MAX;
    int incomplete = 0;
    for (uint32_t i = 0; i < world->townCount; ++i) {
        const LegionTown *town = &world->towns[i];
        if (town->force != force || town->corps == world->corpsIds[2]) continue;
        uint16_t slot = (uint16_t)(town->id >> 32);
        uint32_t distance;
        enum LegionRouteDistance route = route_distance(context, (uint16_t)(person >> 32),
            slot, (uint16_t)(force >> 32), &distance);
        if (route == LegionDistanceUnknown) incomplete = 1;
        if (route != LegionDestinationReachable) continue;
        if (!selected || distance < best || (distance == best && town->id < selected)) {
            selected = town->id;
            best = distance;
        }
    }
    return incomplete && best ? capital : selected;
}

/* Exercise the pure plan and the normal verdict callback contract. The
   independent exact payload fixture covers actual Host route and writes. */
static enum LegionCommitResult route_plan_only(void *context, const LegionCandidate *candidate,
    const uint64_t *support, uint32_t count, uint64_t *founded)
{
    LegionWorld *world = context;
    const LegionSplitInput input = { candidate->force, candidate->corps, candidate->commander,
        candidate->ruler, world->townIds[3], world->corpsIds[1], (UINT64_C(2) << 32) | 1,
        world->towns, world->townCount, world->people, world->personCount, world->units,
        world->unitCount, support, count };
    LegionSplitPlan plan = {world->plannedTowns, world->plannedPeople, world->plannedUnits, 0};
    if (!LegionPlanSplit(&input, &plan, route_fixture_destination, world)) return LegionCancelled;
    routeDestination = plan.people[7].town;
    routeTransferredTowns = 0;
    for (uint32_t i = 0; i < input.townCount; ++i) {
        if (plan.towns[i].force == input.newForce) ++routeTransferredTowns;
        expect("C07 original city troop count preserved by plan", input.towns[i].troops, plan.towns[i].troops);
    }
    if (input.unitCount) {
        routeUnitOwner = plan.units[0].force;
        routeUnitLeader = plan.units[0].general;
    }
    *founded = input.newForce;
    return LegionCommitted;
}

static void check_return_route(void)
{
    static uint8_t image[0x1FC91C0 + sizeof(uintptr_t)];
    static LegionWorld world;
    uint8_t force[0x20] = {0}, fresh[0x20] = {0}, corps[0x20] = {0};
    uintptr_t root = (uintptr_t)image;
    memcpy(image + 0x1FC91C0, &root, sizeof root);
    force[0x10] = 1;
    corps[0x10] = 1;
    corps[0x11] = 2;
    corps[0x12] = 2;
    world.view = (LegionNativeView){.image = image, .root = image, .context = &world,
        .current = route_current, .found = route_plan_only};
    world.forces[1] = force;
    world.forces[2] = fresh;
    world.corps[2] = corps;
    world.forceIds[1] = UINT64_C(1) << 32;
    uint64_t old = world.forceIds[1];
    world.corpsIds[1] = UINT64_C(1) << 32;
    world.corpsIds[2] = UINT64_C(2) << 32;
    world.directCorps[1] = 1;
    world.forceCapital[1] = 3;
    world.townCount = 5;
    for (uint32_t i = 0; i < 5; ++i) {
        world.townIds[i + 1] = (uint64_t)(i + 1) << 32;
        world.towns[i] = (LegionTown){world.townIds[i + 1], old,
            world.corpsIds[i < 2 ? 2 : 1], 0, 1000, 1};
    }
    world.personCount = 8;
    uint64_t votes[6];
    for (uint32_t i = 0; i < 8; ++i) {
        uint64_t id = (uint64_t)(i + 1) << 32;
        world.people[i] = (LegionPerson){id, old, world.corpsIds[i ? 2 : 1],
            world.townIds[i ? 1 : 3], 0, 100, 1, 0};
        if (i && i < 7) votes[i - 1] = id;
    }
    LegionCandidate candidate = {.force = old, .corps = world.corpsIds[2],
        .commander = votes[0], .ruler = world.people[0].id};
    uint64_t founded;
    for (routeMode = 0; routeMode < 4; ++routeMode) {
        routeDestination = 0;
        expect("C07 route result", routeMode == 2 ? LegionCancelled : LegionCommitted,
            LegionCommitWorld(&world, &candidate, votes, 6, &founded));
        expect("C07 nearest tie, unknown capital fallback, or no destination",
            routeMode == 0 ? world.townIds[4] : routeMode == 1 ? world.townIds[3] :
            routeMode == 3 ? world.townIds[5] : 0,
            routeDestination);
    }
}
static void check_natural_world_split(void)
{
    static uint8_t image[0x1FC91C0 + sizeof(uintptr_t)];
    static LegionWorld world;
    static uint64_t support[LEGION_MAX_VOTERS];
    uint8_t force[0x20] = {0}, fresh[0x20] = {0}, corps[0x20] = {0};
    uintptr_t root = (uintptr_t)image;
    memcpy(image + 0x1FC91C0, &root, sizeof root);
    force[0x10] = 1;
    corps[0x10] = 1;
    corps[0x11] = 2;
    corps[0x12] = 2;
    world.view = (LegionNativeView){.image = image, .root = image, .context = &world,
        .current = route_current, .found = route_plan_only};
    world.forces[1] = force;
    world.forces[2] = fresh;
    world.corps[2] = corps;
    uint64_t oldForce = UINT64_C(1) << 32;
    world.forceIds[1] = oldForce;
    world.corpsIds[1] = UINT64_C(1) << 32;
    world.corpsIds[2] = UINT64_C(2) << 32;
    world.directCorps[1] = 1;
    world.forceCapital[1] = 3;
    world.townCount = 6;
    for (uint32_t i = 0; i < world.townCount; ++i) {
        uint64_t town = (uint64_t)(i + 1) << 32;
        world.townIds[i + 1] = town;
        world.towns[i] = (LegionTown){town, oldForce,
            world.corpsIds[i < 2 ? 2 : 1], 0, i < 2 ? 20000 : 10000, 1};
    }
    LegionVoter voters[10];
    world.personCount = 11;
    for (uint32_t i = 0; i < world.personCount; ++i) {
        uint64_t id = (uint64_t)(i + 1) << 32;
        world.people[i] = (LegionPerson){id, oldForce, world.corpsIds[i ? 2 : 1],
            world.townIds[i ? 1 : 3], 0, i == 1 ? 69 : 100, 1, 0};
        if (i) voters[i - 1] = (LegionVoter){id, i == 1 ? 69 : 100, i == 1 ? SELF : OATH, ORDINARY};
    }
    world.unitCount = 1;
    world.units[0] = (LegionFieldUnit){UINT64_C(1) << 32, oldForce, world.corpsIds[2],
        world.people[2].id, 0, 0, 0};
    world.people[2].unit = world.units[0].id;
    routeMode = 0;
    routeUnitOwner = 0;
    LegionCandidate candidate = {.force = oldForce, .corps = world.corpsIds[2],
        .commander = voters[0].id, .ruler = world.people[0].id,
        .forceCities = 6, .corpsCities = 2, .corpsTroops = 40000, .forceTroops = 80000,
        .appointed = 72, .successionUntil = 144, .loyalty = 69, .ambition = 5,
        .complete = 1, .voters = voters, .voterCount = 10};
    LegionOptions options = {300, 0, 2, 35, 3, 5, 1, 1};
    LegionPhase phase = {108, 0, 1, 5, 100, 69, &candidate, 1};
    LegionHistory history = {0};
    /* Find the first deterministic seed qualifying under the real intent gate. */
    for (uint64_t seed = 1; seed <= 64 && !history.successCount; ++seed) {
        history = (LegionHistory){.seed = seed, .lastCheck = -1};
        LegionResolvePhase(&history, &options, &phase, LegionCommitWorld, NULL, &world, support);
    }
    expect("B05 natural intent and vote reach the shared founding callback", 1, history.successCount);
    expect("C01 both cities transfer", 2, routeTransferredTowns);
    expect("C01 active unit travels with its general to founded force", history.successes[0].founded, routeUnitOwner);
    expect("C01 field general identity unchanged", world.people[2].id, routeUnitLeader);
}
static unsigned int stageCalls;
static int stageReady;
static int finalizePass;

static uint8_t identity_finalize(void *stream) { (void)stream; return (uint8_t)finalizePass; }
static void identity_stage(void *host, LegionSaveResult result, const LegionState *state)
{
    (void)host;
    ++stageCalls;
    stageReady = result == LegionSaveReady && state != NULL;
}

static void check_identity_and_load(void)
{
    LegionIdentity original = {0}, decoded = {0}, rebound = {0};
    LegionState state, staged;
    LegionStartState(&state, 10, 11, 12, 0, 1);
    expect("identity new successful load epoch", 1, LegionIdentityBegin(&original, NULL, 6));
    expect("identity stale epoch rejects changes", 0,
        LegionIdentityObserve(&original, 5, LegionPersonObject, 5001, 1));
    expect("identity person activation", 1,
        LegionIdentityObserve(&original, 6, LegionPersonObject, 5001, 1));
    expect("identity duplicate activation is idempotent", 1,
        LegionIdentityObserve(&original, 6, LegionPersonObject, 5001, 1));
    expect("identity first generation unchanged", 1,
        LegionIdentityGeneration(&original, 6, LegionPersonObject, 5001));
    expect("identity retire original generation", 1,
        LegionIdentityObserve(&original, 6, LegionPersonObject, 5001, 0));
    expect("identity retired slot is inactive", 1,
        LegionIdentityMatchesSlot(&original, LegionPersonObject, 5001, 0));
    expect("identity reuse same native person slot", 1,
        LegionIdentityObserve(&original, 6, LegionPersonObject, 5001, 1));
    expect("identity reuse advances generation", 2,
        LegionIdentityGeneration(&original, 6, LegionPersonObject, 5001));
    expect("identity unused force reservation is generation one", 1,
        LegionIdentityNextForce(&original, 6, 51));
    expect("identity mark original native change", 1,
        LegionIdentityMarkNativeChange(&original, 6, 2, 0));
    expect("identity turn zero is valid", 1, LegionIdentityNativeChange(&original, 6, 2, 0));
    expect("identity next turn is not marked", 0, LegionIdentityNativeChange(&original, 6, 2, 1));

    state.history.cooling[0] = (LegionCooling){
        ((uint64_t)LegionPersonObject << 48) | (UINT64_C(5001) << 32) | 2, 144};
    state.history.coolingCount = 1;
    state.history.lastTurn = state.history.lastCheck = 108;
    static uint8_t payload[LEGION_SAVE_MAX_PAYLOAD];
    uint32_t used = LegionSaveIdentityEncode(&state, &original, payload, sizeof payload);
    expect("D08 bound frame payload has exact declared length", LegionSaveIdentityBytes(&state, &original), used);
    expect("D08 required bound payload is nonempty", 1, used != 0);
    if (!used) return;
    expect("D08 identity payload is bound", LegionSaveIdentityBound,
        LegionSaveIdentityDecode(&staged, &decoded, payload, used));
    expect("D08 epoch was not serialized", 0, decoded.loadEpoch);
    expect("D08 saved cooldown count restored", 1, staged.history.coolingCount);
    expect("D08 saved cooldown deadline restored", 144, staged.history.cooling[0].until);
    expect("D08 saved cooldown retains full officer instance ID",
        state.history.cooling[0].commander, staged.history.cooling[0].commander);
    expect("D08 point-in-time active census lookup", 1,
        LegionIdentityMatchesSlot(&decoded, LegionPersonObject, 5001, 1));
    expect("D08 assign epoch only after validated loading", 1, LegionIdentityBegin(&rebound, &decoded, 7));
    expect("D08 restored generation stays stable", 2,
        LegionIdentityGeneration(&rebound, 7, LegionPersonObject, 5001));
    expect("D08 wrong resume epoch cannot see generation", 0,
        LegionIdentityGeneration(&rebound, 6, LegionPersonObject, 5001));
    expect("D08 truncated identity suffix rejected", LegionSaveIdentityInvalid,
        LegionSaveIdentityDecode(&staged, &decoded, payload, used - 1));

    static uint8_t raw[0x126 + 20 + LEGION_SAVE_MAX_EXTENSION];
    const uint8_t body[] = {92, 0, 0, 0, 101, 0, 0, 0, 102, 0, 0, 0, 104, 0, 0, 0, 105, 0, 0, 0};
    raw[0] = 92;
    memcpy(raw + 4, "SN14SVEXVER0000", 16);
    memcpy(raw + 0x126, body, sizeof body);
    uint8_t *suffix = raw + 0x126 + sizeof body;
    LegionSaveView view = {{raw, 0x126}, {raw + 0x126, sizeof body}, {0, 0}};
    int bound;
    LegionSaveHooks hooks = {
        .staged = &staged, .io.hash = fixture_digest, .stageRead = identity_stage,
        .finalizeRead = identity_finalize, .decodeIdentity = &decoded, .decodedBound = &bound
    };
    uint8_t context[0x40] = {0}, stream[0x90] = {0};
    const uint32_t header = 0x126;
    memcpy(context + 0x1c, &header, sizeof header);
    context[0x28] = stream[0x20] = 1;
    for (unsigned int mode = 0; mode < 3; ++mode) {
        if (mode == 2) used = LegionEncodeState(&state, payload, sizeof payload);
        size_t extension = LegionSaveAppend(view, payload, used, suffix, LEGION_SAVE_MAX_EXTENSION, fixture_digest);
        expect("D08 production suffix framed for native hook", 1, extension != 0);
        uintptr_t base = (uintptr_t)raw, cursor = (uintptr_t)suffix, end = (uintptr_t)(suffix + extension);
        memcpy(stream + 0x40, &base, sizeof base);
        memcpy(stream + 0x30, &cursor, sizeof cursor);
        memcpy(stream + 0x38, &end, sizeof end);
        stageCalls = 0;
        stageReady = 0;
        bound = -1;
        finalizePass = mode != 0;
        expect("D08 finalizer decides native read status", finalizePass, LegionSaveHookRead(stream, context, &hooks));
        expect("D08 failed finalizer cannot stage event", finalizePass, stageCalls);
        expect("D08 successful hook supplies ready staged state", finalizePass, stageReady);
        if (finalizePass)
            expect("D08 legacy state never claims bound identities", mode == 1, bound);
    }

    expect("legacy raw 255 is capped only for the vote", 100, LegionVotingLoyalty(255));
    expect("legacy raw 101 is capped only for the vote", 100, LegionVotingLoyalty(101));
    expect("legacy 99 remains 99 for the vote", 99, LegionVotingLoyalty(99));
    expect("legacy raw 255 must not reach the rule as an input", -1,
        LegionFollowPercent(255, ORDINARY, ORDINARY, 0));
}
static void check_all_person_identity_slots(void)
{
    static const uint16_t ranges[][2] = { {1,1000}, {2001,2100}, {3001,3150}, {4001,4200}, {5001,5200} };
    LegionIdentity identity = {0}, decoded = {0}, rebound = {0};
    uint16_t ids[LEGION_WORLD_PEOPLE];
    uint8_t bytes[LegionIdentityWireBytes];
    unsigned count = 0;
    expect("D09 start full logical identity namespace", 1, LegionIdentityBegin(&identity, NULL, 1));
    for (unsigned range = 0; range < sizeof ranges / sizeof ranges[0]; ++range)
        for (uint16_t slot = ranges[range][0]; slot <= ranges[range][1]; ++slot)
            ids[count++] = slot;
    expect("D09 covers each supported logical person ID", LEGION_WORLD_PEOPLE, count);
    unsigned collisions = 0;
    for (unsigned i = 0; i < count; ++i) {
        if (LegionIdentityGeneration(&identity, 1, LegionPersonObject, ids[i]) != 0)
            ++collisions;
        if (!LegionIdentityObserve(&identity, 1, LegionPersonObject, ids[i], 1))
            ++collisions;
    }
    expect("D09 all 1650 logical person slots individually unique", 0, collisions);
    expect("D09 retire ID 5001", 1, LegionIdentityObserve(&identity, 1, LegionPersonObject, 5001, 0));
    expect("D09 retire 5001 does not erase independent 4101", 1,
        LegionIdentityGeneration(&identity, 1, LegionPersonObject, 4101));
    expect("D09 identity payload fits", LegionIdentityWireBytes,
        LegionIdentityEncode(&identity, bytes, sizeof bytes));
    expect("D09 identity payload decodes", 1, LegionIdentityDecode(&decoded, bytes, sizeof bytes));
    expect("D09 wire never sets live epoch", 0, decoded.loadEpoch);
    expect("D09 readback must claim explicit new epoch", 1, LegionIdentityBegin(&rebound, &decoded, 2));
    expect("D09 older generation remains live through readback", 1,
        LegionIdentityGeneration(&rebound, 2, LegionPersonObject, 4101));
    expect("D09 retired 5001 remains inactive after readback", 0,
        LegionIdentityGeneration(&rebound, 2, LegionPersonObject, 5001));
}
static void check_legacy_identity_wire(void)
{
    LegionIdentity empty = {0}, decoded = {0}, claimed = {0};
    uint8_t original[LegionIdentityWireBytes], reencoded[LegionIdentityWireBytes];
    const unsigned unambiguousOffset = 8 + 4 * (3 * LEGION_NATIVE_SLOTS + 1350);
    const unsigned ambiguousOffset = 8 + 4 * (3 * LEGION_NATIVE_SLOTS + 1351);
    const uint32_t active = UINT32_C(0x80000003);
    expect("D09 baseline identity created", 1, LegionIdentityBegin(&empty, NULL, 1));
    expect("D09 new identity wire written", sizeof original, LegionIdentityEncode(&empty, original, sizeof original));
    expect("D09 new identity wire identifies distinct index version", 0, memcmp(original, "LEG2", 4));
    memcpy(original, "LEGI", 4);
    memcpy(original + unambiguousOffset, &active, sizeof active);
    expect("D09 unambiguous old wire accepted", 1, LegionIdentityDecode(&decoded, original, sizeof original));
    expect("D09 old wire with no collisions can bind", 0, decoded.legacyAliased);
    expect("D09 assign new epoch to old remapped wire", 1, LegionIdentityBegin(&claimed, &decoded, 1));
    expect("D09 old 4100 maps to correct live identity", 3,
        LegionIdentityGeneration(&claimed, 1, LegionPersonObject, 4100));

    memcpy(original + ambiguousOffset, &active, sizeof active);
    expect("D09 aliased old wire preserved for compatibility", 1,
        LegionIdentityDecode(&decoded, original, sizeof original));
    expect("D09 aliased wire remains explicitly non-binding", 1, decoded.legacyAliased);
    expect("D09 possibly aliased identity cannot supply ballots", 0,
        LegionIdentityMatchesSlot(&decoded, LegionPersonObject, 4101, 1));
    expect("D09 compatibility gets private serialization epoch", 1, LegionIdentityBegin(&claimed, &decoded, 2));
    expect("D09 preserve original size of ambiguous old wire", sizeof reencoded,
        LegionIdentityEncode(&claimed, reencoded, sizeof reencoded));
    expect("D09 compatibility preserves ambiguous old wire byte-for-byte",
        0, memcmp(original, reencoded, sizeof original));
}
static void check_native_io(void)
{
    LegionNativeIo io = {0};
    expect("D09 idle worker can save", 1, LegionIoTrySave(&io));
    expect("D09 another stream cannot take active save", 0, LegionIoTrySave(&io));
    expect("D09 serialization through disk commit excludes settlement", 0, LegionIoTrySettlement(&io));
    expect("D09 failed settlement does not release save", 1, io.saveWorker);
    expect("D09 read during another save cannot consume provenance", 0, LegionIoTryRead(&io));
    expect("D09 rejected read backs out", 0, io.nativeIo);
    LegionIoBeginSerialization(&io);
    expect("D09 native serialization has valid local count", 1, io.nativeIo);
    LegionIoEndRead(&io);
    LegionIoEndSave(&io);
    expect("D09 settlement permitted after save finalizer", 1, LegionIoTrySettlement(&io));
    expect("D09 recursive settlement rejected", 0, LegionIoTrySettlement(&io));
    expect("D09 late read must not enter bridge during settlement", 0, LegionIoTryRead(&io));
    expect("D09 blocked read left no counter", 0, io.nativeIo);
    expect("D09 late save cannot serialize partial world", 0, LegionIoTrySave(&io));
    expect("D09 late save rejection leaves no save token", 0, io.saveWorker);
    LegionIoEndSettlement(&io);

    io.loadInFlight = 1;
    expect("D09 native read acquires", 1, LegionIoTryRead(&io));
    expect("D09 load read blocks settlement", 0, LegionIoTrySettlement(&io));
    expect("D09 active native load blocks save", 0, LegionIoTrySave(&io));
    LegionIoEndRead(&io);
    expect("D09 after read callback but before load accepts still blocked", 0, LegionIoTrySettlement(&io));
    io.loadInFlight = 0;
    expect("D09 accepted or aborted load releases settlement", 1, LegionIoTrySettlement(&io));
    LegionIoEndSettlement(&io);

    expect("D09 native read acquires", 1, LegionIoTryRead(&io));
    expect("D09 active read alone excludes settlement", 0, LegionIoTrySettlement(&io));
    int lateSave = LegionIoTrySave(&io);
    expect("D09 active read alone excludes another save worker", 0, lateSave);
    if (lateSave) LegionIoEndSave(&io);
    LegionIoEndRead(&io);
    expect("D09 read cleanup permits later save", 1, LegionIoTrySave(&io));
    LegionIoEndSave(&io);
}
int main(void)
{
    check_intent();
    check_ballot();
    check_eligibility();
    check_phase_ballot();
    check_clock();
    check_split_plan();
    check_split_transaction();
    check_state_and_save();
    check_native_journal();
    check_save_hooks();
    check_return_route();
    check_natural_world_split();
    check_identity_and_load();
    check_all_person_identity_slots();
    check_legacy_identity_wire();
    check_native_io();
    printf("Legion rules: %u checks, %u failures\n", checks, errors);
    return errors != 0;
}























