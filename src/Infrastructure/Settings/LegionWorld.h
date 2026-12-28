#ifndef KANHAI_LEGION_WORLD_H
#define KANHAI_LEGION_WORLD_H

#include "LegionSplit.h"
#include "LegionState.h"

#define LEGION_WORLD_TOWNS 51
#define LEGION_WORLD_PEOPLE 1650
#define LEGION_WORLD_UNITS 500

enum LegionRouteDistance
{
    LegionDistanceUnknown,
    LegionDestinationUnreachable,
    LegionDestinationReachable
};

enum LegionObjectKind
{
    LegionForceObject = 1,
    LegionCorpsObject,
    LegionTownObject,
    LegionPersonObject,
    LegionUnitObject
};

typedef struct
{
    uint16_t capital;
    int nativeChange;
} LegionNativeForceFacts;

typedef struct
{
    const uint8_t *image, *root;
    void *context;
    int turn, concluded; /* Campaign calendar in absolute thirty-sixths of a year. */
    uint32_t nativeTurn; /* Native elapsed counter at calendar +0x454. */
    int (*current)(void *context);
    /* Generation is stable for this campaign object, and nonzero for a live object. */
    uint32_t (*generation)(void *context, enum LegionObjectKind kind, uint16_t slot);
    int (*forceFacts)(void *context, uint16_t slot, LegionNativeForceFacts *facts);
    int (*townAllowsCapital)(void *context, uint16_t slot);
    int (*unitOrders)(void *context, uint16_t slot, uint16_t *town, uint16_t *unit, uint16_t *owner);
    /* Returns a reserved, empty native force slot and its new nonzero generation.
       Reservation never makes the slot visible and must perform no world mutation. */
    int (*newForce)(void *context, uint16_t commander, uint16_t *slot, uint32_t *generation);
    enum LegionCommitResult (*found)(void *context, const LegionCandidate *candidate,
        const uint64_t *support, uint32_t count, uint64_t *founded);
    /* Read-only native route query from the person's actual position against planned city
       ownership. Unreachable includes illegal destinations; only unknown allows fallback. */
    enum LegionRouteDistance (*returnDistance)(void *context, uint16_t person,
        uint16_t destination, uint16_t force, uint32_t *distance);
    int (*poolExclusive)(void *context, const uint8_t *lock);
    uint64_t nativeAffectedCorps;
} LegionNativeView;

enum { LegionNativeActivityCapacity = 0x14000 };

typedef struct
{
    const uint8_t *head, *tail, *count;
} LegionNativeActivityList;

int LegionReadNativeActivityList(const uint8_t *pool, const uint8_t *handle, LegionNativeActivityList *list);

enum LegionSplitFailure
{
    LegionSplitNone, LegionSplitFounder, LegionSplitPlanRejected, LegionSplitDisplay,
    LegionSplitResident, LegionSplitOrder, LegionSplitAssets, LegionSplitMap,
    LegionSplitRegistration, LegionSplitPublication
};

enum LegionSplitFailureDetail
{
    LegionMapActivityHandle = 1, LegionMapActivityNodes, LegionMapRegion, LegionMapCells, LegionMapBuilding,
    LegionActivityForceList = 1, LegionActivityCorpsList, LegionActivityRetiredList, LegionActivityPool,
    LegionOrderGroup = 1, LegionOrderUnitPolicy, LegionOrderBusy, LegionOrderTarget,
    LegionOrderWaypoint, LegionOrderNextCell, LegionOrderJournal, LegionOrderGroupReturn
};

typedef struct
{
    const uint8_t *forces[LEGION_NATIVE_SLOTS], *corps[LEGION_NATIVE_SLOTS];
    const uint8_t *nativeTowns[LEGION_WORLD_TOWNS + 1], *nativeUnits[LEGION_WORLD_UNITS + 1];
    const uint8_t *nativePeople[6001];
    uint64_t forceIds[LEGION_NATIVE_SLOTS], corpsIds[LEGION_NATIVE_SLOTS];
    uint64_t townIds[LEGION_WORLD_TOWNS + 1], unitIds[LEGION_WORLD_UNITS + 1];
    uint64_t personIds[6001];
    uint16_t forceCapital[LEGION_NATIVE_SLOTS], directCorps[LEGION_NATIVE_SLOTS];
    uint8_t forceUncertain[LEGION_NATIVE_SLOTS], governorUnresolved[LEGION_WORLD_TOWNS + 1];
    LegionNativeView view;
    uint64_t committedCapital;
    enum LegionSplitFailure failure;
    uint16_t failureObject;
    uint8_t failureDetail;
    LegionCandidate candidates[LEGION_NATIVE_SLOTS];
    LegionVoter voters[LEGION_WORLD_PEOPLE];
    LegionTown towns[LEGION_WORLD_TOWNS], plannedTowns[LEGION_WORLD_TOWNS];
    LegionPerson people[LEGION_WORLD_PEOPLE], plannedPeople[LEGION_WORLD_PEOPLE];
    LegionFieldUnit units[LEGION_WORLD_UNITS], plannedUnits[LEGION_WORLD_UNITS];
    uint32_t townCount, personCount, unitCount, candidateCount, voterCount;
    uint16_t familyPending[LEGION_WORLD_PEOPLE];
    uint8_t familySeen[LEGION_WORLD_PEOPLE + 1];
    const uint8_t *mapAreas[501];
    uint8_t mapAffected[501], mapRepresentatives[501], mapBuildingsSeen[3001];
    uint16_t mapAfterCounts[501];
} LegionWorld;

/* Shared native slot classification for history, event endpoints, and the world view. */
int LegionReadDormantCorps(const uint8_t *image, const uint8_t *root, uint64_t *mask);
int LegionReadPoliticalComposition(const uint8_t *image, const uint8_t *root,
    uint32_t *ordinaryCount, int *concluded);
int LegionNativeEmptyPersonSlot(const uint8_t *image, const uint8_t *root, uint16_t id);
uint16_t LegionNativePersonIndex(uint16_t id);
/* Caller owns scratch and keeps the native phase stable until the resolver returns. */
int LegionReadWorld(LegionWorld *world, const LegionNativeView *view,
    const LegionState *state, LegionPhase *phase);

/* Reads the every-turn stop counts without gathering people, orders or voting candidates. */
int LegionReadWorldSummary(LegionWorld *world, const LegionNativeView *view, LegionPhase *phase);

enum LegionCommitResult LegionCommitWorld(void *context, const LegionCandidate *candidate,
    const uint64_t *support, uint32_t count, uint64_t *founded);


/* Known native changes only. Force initialization, AI registration, order invalidation,
   notifications and cache mode require the separately verified phase owner. */
typedef struct
{
    const uint8_t *address;
    uint64_t before, after;
    uint8_t width;
} LegionNativeEdit;

typedef struct
{
    LegionNativeEdit *edits;
    uint32_t count, capacity;
} LegionNativeJournal;

int LegionStageNativeValue(LegionNativeJournal *journal, const uint8_t *address,
    uint8_t width, uint64_t after);
int LegionStageFoundingActivity(const LegionWorld *world, LegionNativeJournal *journal, uint8_t founded);
int LegionStageFoundingTerritory(LegionWorld *world, LegionNativeJournal *journal, uint64_t transferred,
    uint8_t origin, uint8_t founded);
int LegionCheckNativeEdits(const LegionNativeJournal *journal, int committed);

typedef struct
{
    void *context;
    /* Must prove that readers, AI, combat, load and save remain isolated through withdrawal. */
    int (*exclusive)(void *context);
    /* Publish prepared native activity, map cache and AI registrations.
       A false result may have partially published; withdrawal is still mandatory. */
    int (*publish)(void *context);
    int (*withdraw)(void *context);
    int (*verify)(void *context, int committed);
    /* Detached native force tree header. Owner handles old/new node lifetime and observers. */
    const uint8_t *stagedForceAi;
} LegionNativePublication;

enum LegionCommitResult LegionApplyNativeJournal(const LegionNativeJournal *journal,
    const LegionNativePublication *publication);
#endif





