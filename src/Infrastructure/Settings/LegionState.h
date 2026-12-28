#ifndef KANHAI_LEGION_STATE_H
#define KANHAI_LEGION_STATE_H

#include "LegionRules.h"

#define LEGION_NATIVE_SLOTS 52

typedef struct
{
    uint64_t force, ruler, deceasedRuler;
    int successorUntil;
} LegionForceState;

typedef struct
{
    uint64_t corps, commander, force;
    int appointed;
} LegionAppointment;

typedef struct
{
    uint64_t campaign, branch;
    LegionHistory history;
    LegionForceState forces[LEGION_NATIVE_SLOTS];
    LegionAppointment corps[LEGION_NATIVE_SLOTS];
} LegionState;

void LegionStartState(LegionState *state, uint64_t campaign, uint64_t branch,
    uint64_t seed, int start, int observed);
/* Resume a verified snapshot. A gap skips prior checks and restarts unverified appointments. */
int LegionResumeState(LegionState *state, int turn);
/* Advance over elapsed checks when current appointments are explicitly reconciled. */
int LegionResumeObservedState(LegionState *state, int turn);
int LegionObserveAppointment(LegionState *state, uint32_t slot, uint64_t corps,
    uint64_t force, uint64_t commander, int turn, int reappointed);
int LegionObserveRuler(LegionState *state, uint32_t slot, uint64_t force,
    uint64_t ruler, uint64_t deceased, int turn);
uint32_t LegionStateBytes(const LegionState *state);
uint32_t LegionEncodeState(const LegionState *state, uint8_t *bytes, uint32_t capacity);
/* Staged is caller-owned scratch and must not alias the active state or bytes.
   It may be modified on failure; the active state is replaced by the host only after native load succeeds. */
int LegionDecodeState(LegionState *staged, const uint8_t *bytes, uint32_t length);

#endif
