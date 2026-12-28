#ifndef KANHAI_LEGION_RULES_H
#define KANHAI_LEGION_RULES_H

#include <stdint.h>

enum LegionRelation
{
    LegionSpouse = 1,
    LegionOath = 2,
    LegionLineal = 4,
    LegionLike = 8,
    LegionHate = 16,
    LegionSelf = 32
};

#define LEGION_DRAW_RANGE UINT32_C(1000000000)
#define LEGION_LAST_ORDINARY_FORCE 45

static inline int LegionOrdinaryForceSlot(uint16_t slot)
{
    return slot && slot <= LEGION_LAST_ORDINARY_FORCE;
}

uint32_t LegionIntentThreshold(int loyalty, int ambition, uint32_t corpsTroops,
    uint32_t forceTroops, uint32_t relation, int succession, int percent);
int LegionFollowPercent(int loyalty, uint32_t leaderRelation, uint32_t rulerRelation, int adjustment);
uint32_t LegionRequiredSupport(uint32_t people, int supportPercent);

enum LegionStopReason
{
    LegionCanContinue,
    LegionLimitReached,
    LegionElapsed,
    LegionFewForces,
    LegionDominantForce,
    LegionHistoryUncertain,
    LegionRestoreFailed,
    LegionPublicationFailed
};

typedef struct
{
    int probabilityPercent, followAdjustment, minimumCities, supportPercent, sourceCooldownYears, limit;
    int allowPlayer, relations;
} LegionOptions;

typedef struct
{
    uint64_t id;
    int loyalty;
    uint32_t leaderRelation, rulerRelation;
} LegionVoter;

typedef struct
{
    uint64_t force, corps, commander, ruler;
    uint32_t forceCities, corpsCities, corpsTroops, forceTroops;
    int appointed, successionUntil, forceProtectedUntil, loyalty, ambition;
    int complete, direct, containsCapital, nativeChange, player;
    const LegionVoter *voters; /* Strictly ordered by stable person instance ID. */
    uint32_t voterCount;
} LegionCandidate;

typedef struct
{
    uint64_t commander, source, founded;
    int turn, sourceProtectedUntil, foundedProtectedUntil;
} LegionSuccess;

typedef struct
{
    uint64_t commander;
    int until;
} LegionCooling;
#define LEGION_MAX_CANDIDATES 256
#define LEGION_MAX_VOTERS 4096
#define LEGION_MAX_COOLING (LEGION_MAX_CANDIDATES * 2)
#define LEGION_MAX_SUCCESSES 5

typedef struct
{
    uint64_t seed;
    int start, firstObserved, lastTurn, lastCheck;
    enum LegionStopReason stop;
    uint32_t successCount, coolingCount;
    LegionSuccess successes[LEGION_MAX_SUCCESSES];
    LegionCooling cooling[LEGION_MAX_COOLING];
} LegionHistory;

typedef struct
{
    int turn, concluded, complete;
    uint32_t forceCount, totalCities, largestForceCities;
    const LegionCandidate *candidates; /* Strictly ordered by stable corps instance ID. */
    uint32_t candidateCount;
} LegionPhase;

enum LegionCommitResult
{
    LegionCancelled,
    LegionCommitted,
    LegionWorldChanged,
    LegionRollbackFailed,
    LegionInsufficientSupport,
    LegionCommittedPublicationFailed
};

/* Owner holds the stable native phase and excludes saves/reentry until this call returns. */
typedef enum LegionCommitResult (*LegionCommit)(void *context, const LegionCandidate *candidate,
    const uint64_t *support, uint32_t count, uint64_t *founded);
typedef void (*LegionResult)(void *context, const LegionCandidate *candidate, uint32_t support,
    uint32_t required, enum LegionCommitResult outcome);
typedef void (*LegionTrace)(void *context, int turn, const LegionCandidate *candidate,
    uint32_t threshold, uint32_t drawValue, const uint64_t *support, uint32_t count,
    uint32_t required, int outcome, const LegionHistory *history);
void LegionStopIfFewOrdinaryForces(LegionHistory *history, uint32_t ordinaryForces);
void LegionAdvanceTrialTurn(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase);
void LegionResolvePhaseTraced(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase,
    LegionCommit commit, LegionResult report, LegionTrace trace, void *context,
    uint64_t supportBuffer[LEGION_MAX_VOTERS]);
void LegionResolvePhase(LegionHistory *history, const LegionOptions *options, const LegionPhase *phase,
    LegionCommit commit, LegionResult report, void *context, uint64_t supportBuffer[LEGION_MAX_VOTERS]);
uint32_t LegionRelationsDraw(uint64_t seed, int turn, uint64_t force, uint64_t corps, uint64_t person);

#endif

