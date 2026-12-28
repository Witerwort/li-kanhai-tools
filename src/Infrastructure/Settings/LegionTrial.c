#include "LegionTrial.h"

static uint16_t slotOf(uint64_t handle)
{
    return (uint16_t)(handle >> 32);
}

static uint32_t supporters(const LegionCandidate *candidate, uint64_t *output)
{
    uint64_t previous = 0;
    uint32_t count = 0;
    int foundCommander = 0;
    for (uint32_t i = 0; i < candidate->voterCount; ++i)
    {
        const LegionVoter *voter = &candidate->voters[i];
        if (voter->id <= previous || voter->id == candidate->ruler ||
            voter->loyalty < 0 || voter->loyalty > 100) return 0;
        previous = voter->id;
        int eligible = !(voter->rulerRelation & (LegionSelf | LegionSpouse | LegionOath));
        if (voter->id == candidate->commander) foundCommander = eligible;
        if (!eligible) continue;
        if (output) output[count] = voter->id;
        ++count;
    }
    return foundCommander ? count : 0;
}

static int hasFieldUnit(const LegionWorld *world, uint64_t corps)
{
    for (uint32_t i = 0; i < world->unitCount; ++i)
        if (world->units[i].corps == corps) return 1;
    return 0;
}

enum LegionTrialStatus LegionTrialSplit(LegionWorld *world, const LegionPhase *phase,
    const LegionOptions *options, uint64_t voters[LEGION_MAX_VOTERS], LegionTrialMailbox *result)
{
    if (!world || !phase || !options || !voters || !result || !phase->complete ||
        phase->candidateCount > LEGION_NATIVE_SLOTS || (phase->candidateCount && !phase->candidates))
        return LegionTrialSnapshotUnavailable;
    if (phase->concluded) return LegionTrialConcluded;

    uint8_t rejected[LEGION_NATIVE_SLOTS] = { 0 };
    int tried = 0;
    for (;;)
    {
        const LegionCandidate *selected = 0;
        uint32_t selectedIndex = 0;
        int selectedInField = 0;
        for (uint32_t i = 0; i < phase->candidateCount; ++i)
        {
            if (rejected[i]) continue;
            const LegionCandidate *candidate = &phase->candidates[i];
            if (!candidate->complete || !candidate->corps || !candidate->commander || !candidate->ruler ||
                !LegionOrdinaryForceSlot(slotOf(candidate->force)) || candidate->commander == candidate->ruler ||
                candidate->direct || candidate->containsCapital || candidate->nativeChange ||
                (candidate->player && !options->allowPlayer) || candidate->forceCities < 6 ||
                candidate->corpsCities < (uint32_t)options->minimumCities || candidate->corpsCities < 2 ||
                candidate->corpsCities >= candidate->forceCities || candidate->corpsTroops < 30000 ||
                candidate->corpsTroops > candidate->forceTroops || !candidate->voters ||
                candidate->voterCount < 10 || candidate->voterCount > LEGION_MAX_VOTERS) continue;
            if (supporters(candidate, 0) < LegionRequiredSupport(candidate->voterCount, options->supportPercent)) continue;
            int inField = hasFieldUnit(world, candidate->corps);
            if (!selected || inField > selectedInField ||
                (inField == selectedInField && candidate->corpsCities > selected->corpsCities))
            {
                selected = candidate;
                selectedIndex = i;
                selectedInField = inField;
            }
        }
        if (!selected) return tried ? LegionTrialRejected : LegionTrialNoCandidate;

        uint64_t founded = 0;
        uint32_t count = supporters(selected, voters);
        result->corps = slotOf(selected->corps);
        result->source = slotOf(selected->force);
        result->support = (uint16_t)count;
        result->required = (uint16_t)LegionRequiredSupport(selected->voterCount, options->supportPercent);
        enum LegionCommitResult outcome = LegionCommitWorld(world, selected, voters, count, &founded);
        result->founded = slotOf(founded);
        result->capital = slotOf(world->committedCapital);
        result->reserved = outcome == LegionCancelled || outcome == LegionWorldChanged ?
            (uint32_t)world->failure | ((uint32_t)world->failureDetail << 8) |
                ((uint32_t)world->failureObject << 16) : 0;
        if (outcome == LegionCommitted) return LegionTrialCommitted;
        if (outcome == LegionCommittedPublicationFailed) return LegionTrialPublicationFailed;
        if (outcome == LegionRollbackFailed) return LegionTrialRollbackFailed;
        if (outcome != LegionCancelled) return LegionTrialRejected;
        rejected[selectedIndex] = 1;
        tried = 1;
    }
}
