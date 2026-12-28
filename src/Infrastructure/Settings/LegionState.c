#include "LegionState.h"

static int validTime(const LegionState *state, int turn)
{
    return state && state->campaign && state->branch && turn >= state->history.lastTurn &&
        turn >= state->history.firstObserved && turn <= INT32_MAX - 180;
}

void LegionStartState(LegionState *state, uint64_t campaign, uint64_t branch,
    uint64_t seed, int start, int observed)
{
    if (!state) return;
    for (uint32_t i = 0; i < sizeof(*state); ++i) ((uint8_t *)state)[i] = 0;
    state->campaign = campaign;
    state->branch = branch;
    state->history.seed = seed;
    state->history.start = start;
    state->history.firstObserved = observed;
    state->history.lastTurn = observed;
    state->history.lastCheck = -1;
    if (!campaign || !branch || start < 0 || observed < start || observed > INT32_MAX - 180)
        state->history.stop = LegionHistoryUncertain;
}

int LegionResumeObservedState(LegionState *state, int turn)
{
    if (!validTime(state, turn))
        return 0;
    LegionHistory *history = &state->history;
    if (turn == history->lastTurn)
        return 1;

    history->lastTurn = turn;
    int lastElapsedCheck = turn - turn % 18;
    if (lastElapsedCheck > history->firstObserved && lastElapsedCheck > history->lastCheck)
        history->lastCheck = lastElapsedCheck;
    return 1;
}

int LegionResumeState(LegionState *state, int turn)
{
    int advanced = state && state->history.lastTurn < turn;
    if (!LegionResumeObservedState(state, turn)) return 0;
    if (!advanced) return 1;
    for (uint32_t slot = 0; slot < LEGION_NATIVE_SLOTS; ++slot)
    {
        if (state->corps[slot].commander)
            state->corps[slot].appointed = turn;
        state->forces[slot].deceasedRuler = 0;
    }
    return 1;
}

int LegionObserveAppointment(LegionState *state, uint32_t slot, uint64_t corps,
    uint64_t force, uint64_t commander, int turn, int reappointed)
{
    if (!validTime(state, turn) || !slot || slot >= LEGION_NATIVE_SLOTS ||
        ((!corps || !force) && (corps || force || commander)))
        return 0;
    LegionAppointment *item = &state->corps[slot];
    if (item->corps != corps || item->force != force || item->commander != commander || reappointed)
    {
        item->corps = corps;
        item->force = force;
        item->commander = commander;
        item->appointed = commander ? turn : 0;
    }
    return 1;
}

int LegionObserveRuler(LegionState *state, uint32_t slot, uint64_t force,
    uint64_t ruler, uint64_t deceased, int turn)
{
    if (!validTime(state, turn) || !slot || slot >= LEGION_NATIVE_SLOTS ||
        (!force && (ruler || deceased)) || (deceased && deceased == ruler))
        return 0;
    LegionForceState *item = &state->forces[slot];
    if (item->force != force)
    {
        if (deceased) return 0;
        item->force = force;
        item->ruler = ruler;
        item->deceasedRuler = 0;
        item->successorUntil = 0;
        return 1;
    }

    if (deceased && (deceased != item->ruler && deceased != item->deceasedRuler)) return 0;
    if (item->ruler != ruler)
    {
        item->successorUntil = ruler && (deceased || item->deceasedRuler) ? turn + 36 : 0;
        item->ruler = ruler;
        item->deceasedRuler = ruler ? 0 : deceased;
    }
    return 1;
}

#define STATE_TAG UINT32_C(0x314C484B)
#define STATE_VERSION UINT32_C(1)
#define FIXED_BYTES (56 + (28 + 28) * LEGION_NATIVE_SLOTS)
#define SUCCESS_BYTES 36
#define COOLING_BYTES 12

static void put32(uint8_t **out, uint32_t value)
{
    for (int i = 0; i < 4; ++i)
    {
        *(*out)++ = (uint8_t)value;
        value >>= 8;
    }
}

static void put64(uint8_t **out, uint64_t value)
{
    put32(out, (uint32_t)value);
    put32(out, (uint32_t)(value >> 32));
}

static uint32_t get32(const uint8_t **in)
{
    uint32_t value = 0;
    for (int i = 0; i < 32; i += 8) value |= (uint32_t)*(*in)++ << i;
    return value;
}

static uint64_t get64(const uint8_t **in)
{
    uint64_t value = get32(in);
    return value | (uint64_t)get32(in) << 32;
}

static int validHistory(const LegionState *state)
{
    const LegionHistory *history = &state->history;
    if (!state->campaign || !state->branch || history->start < 0 ||
        history->firstObserved < history->start || history->lastTurn < history->firstObserved ||
        history->lastTurn > INT32_MAX - 180 || history->lastCheck > history->lastTurn ||
        history->lastCheck < -1 ||
        (history->lastCheck != -1 && (history->lastCheck <= history->firstObserved || history->lastCheck % 18)) ||
        history->stop < LegionCanContinue || history->stop > LegionPublicationFailed ||
        history->successCount > LEGION_MAX_SUCCESSES || history->coolingCount > LEGION_MAX_COOLING)
        return 0;

    int previousYear = -1;
    for (uint32_t i = 0; i < history->successCount; ++i)
    {
        const LegionSuccess *item = &history->successes[i];
        if (!item->commander || !item->source || !item->founded || item->source == item->founded ||
            item->turn <= history->firstObserved || item->turn - history->start < 108 ||
            item->turn > history->lastCheck || item->turn % 18 || item->turn / 36 <= previousYear ||
            item->sourceProtectedUntil < item->turn + 36 || item->sourceProtectedUntil > item->turn + 180 ||
            (item->sourceProtectedUntil - item->turn) % 36 || item->foundedProtectedUntil != item->turn + 180)
            return 0;
        for (uint32_t j = 0; j < i; ++j)
            if (history->successes[j].commander == item->commander || history->successes[j].founded == item->founded)
                return 0;
        previousYear = item->turn / 36;
    }
    for (uint32_t i = 0; i < history->coolingCount; ++i)
    {
        const LegionCooling *item = &history->cooling[i];
        if (!item->commander || item->until < 36 || item->until - 36 <= history->firstObserved ||
            item->until - 36 > history->lastCheck || (item->until - 36) % 18)
            return 0;
        for (uint32_t j = 0; j < i; ++j)
            if (history->cooling[j].commander == item->commander) return 0;
    }
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionForceState *force = &state->forces[i];
        const LegionAppointment *corps = &state->corps[i];
        if ((!force->force && (force->ruler || force->deceasedRuler || force->successorUntil)) ||
            (force->ruler && force->deceasedRuler) || (!force->ruler && force->successorUntil) ||
            (force->successorUntil && (force->successorUntil < 36 ||
                force->successorUntil - 36 < history->firstObserved ||
                force->successorUntil - 36 > history->lastTurn)) ||
            ((!corps->corps || !corps->force) && (corps->corps || corps->force || corps->commander)) ||
            (corps->commander ? corps->appointed < history->firstObserved || corps->appointed > history->lastTurn :
                corps->appointed != 0) ||
            (i == 0 && (force->force || corps->corps)))
            return 0;
        for (uint32_t j = 1; j < i; ++j)
            if ((force->force && force->force == state->forces[j].force) ||
                (corps->corps && corps->corps == state->corps[j].corps)) return 0;
    }
    return 1;
}

uint32_t LegionStateBytes(const LegionState *state)
{
    if (!state || !validHistory(state)) return 0;
    return FIXED_BYTES + state->history.successCount * SUCCESS_BYTES +
        state->history.coolingCount * COOLING_BYTES;
}

uint32_t LegionEncodeState(const LegionState *state, uint8_t *bytes, uint32_t capacity)
{
    uint32_t size = LegionStateBytes(state);
    if (!bytes || !size || capacity < size) return 0;
    const LegionHistory *h = &state->history;
    uint8_t *out = bytes;
    put32(&out, STATE_TAG);
    put32(&out, STATE_VERSION);
    put64(&out, state->campaign);
    put64(&out, state->branch);
    put64(&out, h->seed);
    put32(&out, (uint32_t)h->start);
    put32(&out, (uint32_t)h->firstObserved);
    put32(&out, (uint32_t)h->lastTurn);
    put32(&out, (uint32_t)h->lastCheck);
    put32(&out, (uint32_t)h->stop);
    put32(&out, h->successCount | h->coolingCount << 8);
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionForceState *force = &state->forces[i];
        const LegionAppointment *corps = &state->corps[i];
        put64(&out, force->force);
        put64(&out, force->ruler);
        put64(&out, force->deceasedRuler);
        put32(&out, (uint32_t)force->successorUntil);
        put64(&out, corps->corps);
        put64(&out, corps->force);
        put64(&out, corps->commander);
        put32(&out, (uint32_t)corps->appointed);
    }
    for (uint32_t i = 0; i < h->successCount; ++i)
    {
        const LegionSuccess *item = &h->successes[i];
        put64(&out, item->commander);
        put64(&out, item->source);
        put64(&out, item->founded);
        put32(&out, (uint32_t)item->turn);
        put32(&out, (uint32_t)item->sourceProtectedUntil);
        put32(&out, (uint32_t)item->foundedProtectedUntil);
    }
    for (uint32_t i = 0; i < h->coolingCount; ++i)
    {
        put64(&out, h->cooling[i].commander);
        put32(&out, (uint32_t)h->cooling[i].until);
    }
    return size;
}

int LegionDecodeState(LegionState *staged, const uint8_t *bytes, uint32_t length)
{
    if (!staged || !bytes || length < FIXED_BYTES) return 0;
    const uint8_t *in = bytes;
    if (get32(&in) != STATE_TAG || get32(&in) != STATE_VERSION) return 0;
    uint64_t campaign = get64(&in);
    uint64_t branch = get64(&in);
    uint64_t seed = get64(&in);
    int start = (int)get32(&in);
    int observed = (int)get32(&in);
    int last = (int)get32(&in);
    int check = (int)get32(&in);
    uint32_t stop = get32(&in);
    uint32_t counts = get32(&in);
    uint32_t success = counts & 0xFF;
    uint32_t cooling = counts >> 8;
    if (stop > LegionPublicationFailed || success > LEGION_MAX_SUCCESSES || cooling > LEGION_MAX_COOLING ||
        length != FIXED_BYTES + success * SUCCESS_BYTES + cooling * COOLING_BYTES)
        return 0;

    LegionStartState(staged, campaign, branch, seed, start, observed);
    LegionHistory *h = &staged->history;
    h->lastTurn = last;
    h->lastCheck = check;
    h->stop = (enum LegionStopReason)stop;
    h->successCount = success;
    h->coolingCount = cooling;
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i)
    {
        LegionForceState *force = &staged->forces[i];
        LegionAppointment *corps = &staged->corps[i];
        force->force = get64(&in);
        force->ruler = get64(&in);
        force->deceasedRuler = get64(&in);
        force->successorUntil = (int)get32(&in);
        corps->corps = get64(&in);
        corps->force = get64(&in);
        corps->commander = get64(&in);
        corps->appointed = (int)get32(&in);
    }
    for (uint32_t i = 0; i < success; ++i)
    {
        LegionSuccess *item = &h->successes[i];
        item->commander = get64(&in);
        item->source = get64(&in);
        item->founded = get64(&in);
        item->turn = (int)get32(&in);
        item->sourceProtectedUntil = (int)get32(&in);
        item->foundedProtectedUntil = (int)get32(&in);
    }
    for (uint32_t i = 0; i < cooling; ++i)
    {
        h->cooling[i].commander = get64(&in);
        h->cooling[i].until = (int)get32(&in);
    }
    return validHistory(staged);
}
