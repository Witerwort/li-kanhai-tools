#include "LegionRules.h"

static int optionsValid(const LegionOptions *o)
{
    return o->probabilityPercent >= 0 && o->probabilityPercent <= 300 &&
        o->followAdjustment >= -20 && o->followAdjustment <= 20 &&
        o->minimumCities >= 2 && o->minimumCities <= 5 &&
        o->supportPercent >= 25 && o->supportPercent <= 60 &&
        o->sourceCooldownYears >= 1 && o->sourceCooldownYears <= 5 &&
        o->limit >= 1 && o->limit <= LEGION_MAX_SUCCESSES;
}

static uint64_t nextRandom(uint64_t *sequence)
{
    uint64_t value = (*sequence += UINT64_C(0x9e3779b97f4a7c15));
    value = (value ^ (value >> 30)) * UINT64_C(0xbf58476d1ce4e5b9);
    value = (value ^ (value >> 27)) * UINT64_C(0x94d049bb133111eb);
    return value ^ (value >> 31);
}

static uint64_t mix(uint64_t seed, uint64_t field)
{
    seed ^= field;
    return nextRandom(&seed);
}

static uint32_t draw(uint64_t *sequence, uint32_t range)
{
    uint64_t value;
    uint64_t reject = (UINT64_C(0) - range) % range;
    do value = nextRandom(sequence); while (value < reject);
    return (uint32_t)(value % range);
}

uint32_t LegionRelationsDraw(uint64_t seed, int turn, uint64_t force, uint64_t corps, uint64_t person)
{
    uint64_t period = mix(seed, (uint64_t)turn);
    uint64_t corpsSeed = mix(mix(period, force), corps);
    uint64_t sequence = mix(mix(corpsSeed, 4), person);
    return draw(&sequence, 100);
}

void LegionStopIfFewOrdinaryForces(LegionHistory *history, uint32_t ordinaryForces)
{
    if (history && history->stop == LegionCanContinue && ordinaryForces <= 4)
        history->stop = LegionFewForces;
}

static void updateStop(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase)
{
    if (history->successCount >= (uint32_t)options->limit)
        history->stop = LegionLimitReached;
    else if (phase->turn - history->start >= 720)
        history->stop = LegionElapsed;
    else if (phase->forceCount <= 4)
        LegionStopIfFewOrdinaryForces(history, phase->forceCount);
    else if ((uint64_t)phase->largestForceCities * 100 >= (uint64_t)phase->totalCities * 70)
        history->stop = LegionDominantForce;
}

void LegionAdvanceTrialTurn(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase)
{
    if (!history || !options || !phase || !phase->complete || phase->concluded || phase->turn < history->lastTurn)
        return;
    history->lastTurn = phase->turn;
    if (history->stop == LegionCanContinue) updateStop(history, options, phase);
}

static int eligible(const LegionHistory *history, const LegionOptions *options,
    const LegionCandidate *candidate, int turn)
{
    if (!candidate->complete || !candidate->force || !candidate->corps ||
        !candidate->commander || !candidate->ruler || candidate->commander == candidate->ruler ||
        candidate->direct || candidate->containsCapital || candidate->nativeChange ||
        (candidate->player && !options->allowPlayer) ||
        candidate->forceCities < 6 || candidate->corpsCities < (uint32_t)options->minimumCities ||
        candidate->corpsCities >= candidate->forceCities || candidate->corpsTroops < 30000 ||
        candidate->corpsTroops > candidate->forceTroops ||
        candidate->appointed < history->start || candidate->appointed > turn - 36 ||
        candidate->forceProtectedUntil > turn || candidate->voterCount < 10 ||
        candidate->voterCount > LEGION_MAX_VOTERS || !candidate->voters)
        return 0;

    for (uint32_t i = 0; i < history->successCount; ++i)
    {
        const LegionSuccess *success = &history->successes[i];
        if (success->commander == candidate->commander ||
            (success->source == candidate->force && success->sourceProtectedUntil > turn) ||
            (success->founded == candidate->force && success->foundedProtectedUntil > turn))
            return 0;
    }
    for (uint32_t i = 0; i < history->coolingCount; ++i)
        if (history->cooling[i].commander == candidate->commander && history->cooling[i].until > turn)
            return 0;
    return 1;
}

static const LegionVoter *commanderVoter(const LegionCandidate *candidate)
{
    const LegionVoter *commander = 0;
    uint64_t previous = 0;
    for (uint32_t i = 0; i < candidate->voterCount; ++i)
    {
        const LegionVoter *voter = &candidate->voters[i];
        if (voter->id <= previous || voter->id == candidate->ruler || voter->loyalty < 0 || voter->loyalty > 100)
            return 0;
        if (voter->id == candidate->commander)
            commander = voter;
        previous = voter->id;
    }
    return commander;
}

static void expirePersonalCooldown(LegionHistory *history, int turn)
{
    uint32_t retained = 0;
    for (uint32_t i = 0; i < history->coolingCount; ++i)
        if (history->cooling[i].until > turn)
            history->cooling[retained++] = history->cooling[i];
    history->coolingCount = retained;
}

void LegionResolvePhaseTraced(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase,
    LegionCommit commit, LegionResult report, LegionTrace trace, void *context, uint64_t supportBuffer[LEGION_MAX_VOTERS])
{
    if (!history || !options || !phase || !optionsValid(options) || !phase->complete || phase->concluded ||
        history->start < 0 || phase->turn > INT32_MAX - 180 ||
        history->firstObserved < history->start || phase->turn < history->firstObserved ||
        history->successCount > LEGION_MAX_SUCCESSES || history->coolingCount > LEGION_MAX_COOLING ||
        !phase->totalCities || phase->largestForceCities > phase->totalCities)
        return;
    int turn = phase->turn;
    if (turn < history->lastTurn)
    {
        if (history->stop == LegionCanContinue) history->stop = LegionHistoryUncertain;
        return;
    }
    history->lastTurn = turn;
    if (history->stop != LegionCanContinue) return;
    updateStop(history, options, phase);
    if (history->stop != LegionCanContinue || turn == history->firstObserved ||
        turn % 18 != 0 || turn <= history->lastCheck)
        return;
    history->lastCheck = turn;
    if (turn - history->start < 108 ||
        (history->successCount && history->successes[history->successCount - 1].turn / 36 == turn / 36) ||
        !commit || !supportBuffer || phase->candidateCount > LEGION_MAX_CANDIDATES ||
        (phase->candidateCount && !phase->candidates))
        return;

    uint16_t order[LEGION_MAX_CANDIDATES];
    uint32_t candidates = 0;
    uint64_t previous = 0;
    expirePersonalCooldown(history, turn);
    for (uint32_t i = 0; i < phase->candidateCount; ++i)
    {
        const LegionCandidate *candidate = &phase->candidates[i];
        if (candidate->corps <= previous) return;
        previous = candidate->corps;
        if (eligible(history, options, candidate, turn))
            order[candidates++] = (uint16_t)i;
    }
    uint64_t periodSeed = mix(history->seed, (uint64_t)turn);
    uint64_t shuffle = mix(periodSeed, 1);
    for (uint32_t i = candidates; i > 1; --i)
    {
        uint32_t j = draw(&shuffle, i);
        uint16_t old = order[i - 1];
        order[i - 1] = order[j];
        order[j] = old;
    }
    for (uint32_t i = 0; i < candidates; ++i)
    {
        const LegionCandidate *candidate = &phase->candidates[order[i]];
        if (!eligible(history, options, candidate, turn)) continue;
        const LegionVoter *commander = commanderVoter(candidate);
        if (!commander || commander->loyalty != candidate->loyalty) continue;
        uint64_t corpsSeed = mix(mix(periodSeed, candidate->force), candidate->corps);
        uint64_t leaderSeed = mix(mix(corpsSeed, 2), commander->id);
        uint32_t threshold = LegionIntentThreshold(candidate->loyalty, candidate->ambition,
            candidate->corpsTroops, candidate->forceTroops, commander->rulerRelation,
            candidate->successionUntil > turn, options->probabilityPercent);
        uint32_t drawValue = draw(&leaderSeed, LEGION_DRAW_RANGE);
        if (drawValue >= threshold)
        {
            if (trace) trace(context, turn, candidate, threshold, drawValue, 0, 0, 0, -1, history);
            continue;
        }

        uint32_t count = 0;
        for (uint32_t j = 0; j < candidate->voterCount; ++j)
        {
            const LegionVoter *voter = &candidate->voters[j];
            uint64_t voteSeed = mix(mix(corpsSeed, 3), voter->id);
            int percent = LegionFollowPercent(voter->loyalty, voter->leaderRelation,
                voter->rulerRelation, options->followAdjustment);
            if (voter == commander || draw(&voteSeed, 100) < (uint32_t)percent)
                supportBuffer[count++] = voter->id;
        }
        uint32_t required = LegionRequiredSupport(candidate->voterCount, options->supportPercent);
        if (count < required)
        {
            if (history->coolingCount == LEGION_MAX_COOLING)
            {
                history->stop = LegionHistoryUncertain;
                return;
            }
            LegionCooling *cooling = &history->cooling[history->coolingCount++];
            cooling->commander = commander->id;
            cooling->until = turn + 36;
            if (trace) trace(context, turn, candidate, threshold, drawValue, supportBuffer, count,
                required, LegionInsufficientSupport, history);
            if (report) report(context, candidate, count, required, LegionInsufficientSupport);
            continue;
        }
        uint64_t founded = 0;
        enum LegionCommitResult result = commit(context, candidate, supportBuffer, count, &founded);
        if (result == LegionCommitted || result == LegionCommittedPublicationFailed)
        {
            if (!founded || founded == candidate->force)
                result = LegionRollbackFailed;
            else
            {
                LegionSuccess *success = &history->successes[history->successCount++];
                success->commander = commander->id;
                success->source = candidate->force;
                success->founded = founded;
                success->turn = turn;
                success->sourceProtectedUntil = turn + options->sourceCooldownYears * 36;
                success->foundedProtectedUntil = turn + 180;
                if (history->successCount >= (uint32_t)options->limit)
                    history->stop = LegionLimitReached;
            }
        }
        if (result == LegionRollbackFailed) history->stop = LegionRestoreFailed;
        if (result == LegionCommittedPublicationFailed) history->stop = LegionPublicationFailed;
        if (trace) trace(context, turn, candidate, threshold, drawValue, supportBuffer, count, required, result, history);
        if (report) report(context, candidate, count, required, result);
        if (result != LegionCancelled) return;
    }
}


void LegionResolvePhase(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase,
    LegionCommit commit, LegionResult report, void *context, uint64_t supportBuffer[LEGION_MAX_VOTERS])
{
    LegionResolvePhaseTraced(history, options, phase, commit, report, 0, context, supportBuffer);
}
