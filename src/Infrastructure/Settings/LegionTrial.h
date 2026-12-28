#ifndef KANHAI_LEGION_TRIAL_H
#define KANHAI_LEGION_TRIAL_H

#include "LegionWorld.h"

enum LegionTrialStatus
{
    LegionTrialUnavailable, LegionTrialReady, LegionTrialExecuting, LegionTrialNoCandidate,
    LegionTrialCommitted, LegionTrialRejected, LegionTrialRollbackFailed, LegionTrialPublicationFailed,
    LegionTrialConcluded, LegionTrialUnsafeHistory, LegionTrialSnapshotUnavailable
};

typedef struct
{
    volatile long sequence;
    uint32_t magic, epoch, status;
    int turn;
    uint16_t corps, source, founded, capital, support, required;
    volatile long requestEpoch;
    uint32_t reserved;
    uint64_t root;
} LegionTrialMailbox;

enum { LegionTrialOffset = 0xC9000, LegionTrialMagic = 0x3154524C };

enum LegionTrialStatus LegionTrialSplit(LegionWorld *world, const LegionPhase *phase,
    const LegionOptions *options, uint64_t voters[LEGION_MAX_VOTERS], LegionTrialMailbox *result);

#endif
