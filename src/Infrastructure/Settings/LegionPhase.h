#ifndef KANHAI_LEGION_PHASE_H
#define KANHAI_LEGION_PHASE_H

#include "LegionSaveBridge.h"
#include "LegionHost.h"
#include "LegionWorld.h"

enum
{
    LegionClockCallRva = 0x3F8D92,
    LegionClockReturnRva = 0x3F8D97,
    LegionCalendarBytes = 0x458
};

typedef struct
{
    int turn;
    uint32_t nativeTurn, nativeDay;
    uint16_t year;
    uint8_t month, day, hour;
} LegionClock;

enum LegionClockStep
{
    LegionClockInvalid,
    LegionClockSameTurn,
    LegionClockNewTurn
};

int LegionReadClock(const uint8_t *calendar, LegionClock *clock);
enum LegionClockStep LegionCheckClockStep(uint32_t callRva, const LegionClock *before,
    const LegionClock *after, int nativeResult);

enum LegionPhaseFactKind
{
    LegionAppointmentFact,
    LegionRulerFact
};

typedef struct
{
    enum LegionPhaseFactKind kind;
    uint16_t slot;
    uint64_t force, corps, commander, ruler, deceased;
    int turn, reappointed;
} LegionPhaseFact;

/* Facts are ordered by native completion and use the stable IDs observed at each operation.
   The owner must exclude concurrent writers through bind, observation and resolution. */
int LegionStagePhaseFacts(const LegionState *state, LegionState *scratch, int turn,
    const LegionPhaseFact *facts, uint32_t count);

typedef struct
{
    LegionSourceProof proof;
    uint64_t campaign, branch, seed;
    int start;
} LegionCampaignOrigin;

/* A date match alone is not origin proof. Only verified new-campaign or legacy callers may start. */
int LegionStartFromOrigin(LegionSaveBridge *bridge, const LegionNativeView *view,
    const LegionClock *clock, const LegionCampaignOrigin *origin);
int LegionStageOrigin(const LegionSaveBridge *bridge, const LegionNativeView *view,
    const LegionClock *clock, const LegionCampaignOrigin *origin, LegionState *staged);

typedef struct
{
    int kind, turn;
    uint64_t oldForce, newForce, oldRuler, newRuler, capital;
    uint32_t towns, supports, electorate;
} LegionNotice;

enum { LegionNoticeSuccessor = 1, LegionNoticeSplit = 2, LegionNoticePublicationFault = 3 };

struct LegionNativeEventBatch;

typedef struct
{
    const uint8_t *calendar;
    LegionClock before, after;
    uint32_t callRva;
    int nativeResult;
    const LegionPhaseFact *facts;
    uint32_t factCount;
    /* Host verifies native intelligence visibility and queues one nonblocking message. */
    int (*canSeeNotice)(void *context, const LegionNotice *notice);
    void (*queueNotice)(void *context, const LegionNotice *notice);
    /* Endpoints of the original native dispatcher call, before any tool mutation. */
    const struct LegionNativeEventBatch *nativeBatch;
} LegionPhaseObservation;

/* Call only while view.current guarantees settled death, succession, native rebellion, ownership
   and conclusion facts, and exclusive access until normal AI dispatch. */
int LegionVerifySettledClock(const LegionNativeView *view, const LegionPhaseObservation *observation);
int LegionEntryResolveHost(const LegionNativeView *verifiedBootstrap,
    const LegionPhaseObservation *observation, const LegionHostEvidence *evidence, LegionNativeJournal *journal);
int LegionEntryStartOrigin(const LegionNativeView *view, const LegionCampaignOrigin *origin);

#endif
