#include "LegionPhase.h"
#include <stddef.h>

static uint32_t nativeCounter(const uint8_t *calendar, uint32_t offset)
{
    return (uint32_t)calendar[offset] | ((uint32_t)calendar[offset + 1] << 8) |
        ((uint32_t)calendar[offset + 2] << 16) | ((uint32_t)calendar[offset + 3] << 24);
}

static int absoluteTurn(uint16_t year, uint8_t month, uint8_t day)
{
    if (month < 1 || month > 12 || day < 1 || day > 30) return -1;
    return 36 * year + 3 * (month - 1) + (day - 1) / 10;
}

int LegionReadClock(const uint8_t *calendar, LegionClock *clock)
{
    if (!calendar || !clock) return 0;
    LegionClock sample;
    sample.year = (uint16_t)(calendar[0x34] | (calendar[0x35] << 8));
    sample.month = calendar[0x36];
    sample.day = calendar[0x37];
    sample.hour = calendar[0x38];
    sample.nativeDay = nativeCounter(calendar, 0x450);
    sample.nativeTurn = nativeCounter(calendar, 0x454);
    sample.turn = absoluteTurn(sample.year, sample.month, sample.day);
    if (sample.turn < 0 || sample.hour > 22 || sample.hour % 2 != 0) return 0;
    *clock = sample;
    return 1;
}

enum LegionClockStep LegionCheckClockStep(uint32_t callRva, const LegionClock *before,
    const LegionClock *after, int nativeResult)
{
    if (callRva != LegionClockCallRva || !before || !after ||
        before->turn < 0 || before->turn != absoluteTurn(before->year, before->month, before->day) ||
        after->turn < 0 || after->turn != absoluteTurn(after->year, after->month, after->day) ||
        before->hour > 22 || before->hour % 2 != 0)
        return LegionClockInvalid;

    unsigned int expectedYear = before->year;
    unsigned int expectedMonth = before->month;
    unsigned int expectedDay = before->day;
    unsigned int expectedHour = before->hour + 2u;
    int nextDay = expectedHour == 24;
    if (nextDay)
    {
        expectedHour = 0;
        if (++expectedDay == 31)
        {
            expectedDay = 1;
            if (++expectedMonth == 13)
            {
                expectedMonth = 1;
                ++expectedYear;
            }
        }
    }
    int nextTurn = nextDay && (expectedDay - 1u) % 10u == 0;
    if (nativeResult != !nextTurn || after->turn != before->turn + nextTurn ||
        after->year != expectedYear || after->month != expectedMonth || after->day != expectedDay ||
        after->hour != expectedHour ||
        (nextDay && before->nativeDay == UINT32_MAX) ||
        (nextTurn && before->nativeTurn == UINT32_MAX) ||
        after->nativeDay != before->nativeDay + (uint32_t)nextDay ||
        after->nativeTurn != before->nativeTurn + (uint32_t)nextTurn)
        return LegionClockInvalid;

    return nextTurn ? LegionClockNewTurn : LegionClockSameTurn;
}

static int isObject(uint64_t id, enum LegionObjectKind kind, uint16_t slot)
{
    return id && (id >> 48) == (uint64_t)kind && (uint16_t)(id >> 32) == slot && (uint32_t)id;
}

static int optionalObject(uint64_t id, enum LegionObjectKind kind, uint16_t max)
{
    uint16_t slot = (uint16_t)(id >> 32);
    return !id || (slot && slot <= max && isObject(id, kind, slot));
}

int LegionStagePhaseFacts(const LegionState *state, LegionState *scratch, int turn,
    const LegionPhaseFact *facts, uint32_t count)
{
    if (!state || !scratch || state == scratch || (count && !facts) ||
        turn < state->history.lastTurn || turn > INT32_MAX - 180)
        return 0;
    *scratch = *state;
    int lastFactTurn = state->history.lastTurn;
    for (uint32_t index = 0; index < count; ++index)
    {
        const LegionPhaseFact *fact = &facts[index];
        if (fact->turn < lastFactTurn || fact->turn > turn ||
            !fact->slot || fact->slot >= LEGION_NATIVE_SLOTS)
            return 0;
        if (fact->kind == LegionAppointmentFact)
        {
            if ((fact->corps && !isObject(fact->corps, LegionCorpsObject, fact->slot)) ||
                !optionalObject(fact->force, LegionForceObject, LEGION_NATIVE_SLOTS - 1) ||
                !optionalObject(fact->commander, LegionPersonObject, 6000) ||
                fact->ruler || fact->deceased || (fact->reappointed != 0 && fact->reappointed != 1) ||
                !LegionObserveAppointment(scratch, fact->slot, fact->corps, fact->force,
                    fact->commander, fact->turn, fact->reappointed))
                return 0;
        }
        else if (fact->kind == LegionRulerFact)
        {
            if ((fact->force && !isObject(fact->force, LegionForceObject, fact->slot)) ||
                !optionalObject(fact->ruler, LegionPersonObject, 6000) ||
                !optionalObject(fact->deceased, LegionPersonObject, 6000) ||
                fact->corps || fact->commander || fact->reappointed ||
                !LegionObserveRuler(scratch, fact->slot, fact->force, fact->ruler, fact->deceased, fact->turn))
                return 0;
        }
        else return 0;
        lastFactTurn = fact->turn;
    }
    return 1;
}

static int originCurrent(const LegionSaveBridge *bridge, const LegionNativeView *view,
    const LegionClock *clock, const LegionCampaignOrigin *origin)
{
    if (!bridge || !view || !clock || !origin || bridge->busy ||
        !view->current || !view->current(view->context) || bridge->image != view->image ||
        view->turn != clock->turn || view->nativeTurn != clock->nativeTurn)
        return 0;

    int freshLoad = bridge->pending && bridge->pendingWorld == view->root &&
        bridge->pendingResult == LegionSaveMissing;
    if ((bridge->pending && !freshLoad) ||
        (bridge->activeValid && bridge->activeWorld == view->root && !freshLoad) ||
        (origin->proof == LegionSourceNativeNewCampaign && (clock->nativeTurn || clock->nativeDay)))
        return 0;
    return 1;
}

int LegionStartFromOrigin(LegionSaveBridge *bridge, const LegionNativeView *view,
    const LegionClock *clock, const LegionCampaignOrigin *origin)
{
    if (!originCurrent(bridge, view, clock, origin)) return 0;
    return LegionBridgeStart(bridge, view->root, origin->proof, origin->campaign, origin->branch,
        origin->seed, origin->start, clock->turn);
}

int LegionStageOrigin(const LegionSaveBridge *bridge, const LegionNativeView *view,
    const LegionClock *clock, const LegionCampaignOrigin *origin, LegionState *staged)
{
    if (!staged || !originCurrent(bridge, view, clock, origin) ||
        (origin->proof == LegionSourceVerifiedLegacy && !bridge->pending) ||
        (origin->proof == LegionSourceDeferredScenario && (bridge->pending || !clock->nativeTurn)) ||
        (origin->proof != LegionSourceVerifiedLegacy && origin->proof != LegionSourceNativeNewCampaign &&
            origin->proof != LegionSourceDeferredScenario) ||
        (origin->proof == LegionSourceNativeNewCampaign && origin->start != clock->turn)) return 0;
    LegionStartState(staged, origin->campaign, origin->branch, origin->seed, origin->start, clock->turn);
    return staged->history.stop == LegionCanContinue;
}

int LegionVerifySettledClock(const LegionNativeView *view, const LegionPhaseObservation *observation)
{
    if (!view || !view->root || !view->current || !view->current(view->context) ||
        !observation || !observation->calendar ||
        LegionCheckClockStep(observation->callRva, &observation->before,
            &observation->after, observation->nativeResult) != LegionClockNewTurn)
        return 0;

    const uint8_t *calendar = *(const uint8_t *const *)(view->root + 0x85130);
    LegionClock now;
    const LegionClock *expected = &observation->after;
    if (calendar != observation->calendar || !LegionReadClock(calendar, &now)) return 0;
    return view->turn == now.turn && view->nativeTurn == now.nativeTurn &&
        now.turn == expected->turn && now.nativeTurn == expected->nativeTurn &&
        now.nativeDay == expected->nativeDay && now.hour == expected->hour &&
        now.year == expected->year && now.month == expected->month && now.day == expected->day;
}
