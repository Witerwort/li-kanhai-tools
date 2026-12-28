#ifndef KANHAI_LEGION_HOST_H
#define KANHAI_LEGION_HOST_H

#include "LegionFoundation.h"
#include "LegionIdentity.h"

typedef struct
{
    void *context;
    /* The phase owner certifies native worker, event and renderer lifetimes. */
    int (*exclusive)(void *context);
    int (*paletteExclusive)(void *context, const uint8_t *manager);
    /* Rebound at native object creation, removal and successful load boundaries. */
    uint32_t (*generation)(void *context, enum LegionObjectKind kind, uint16_t slot,
        const uint8_t *object);
    uint32_t (*reserveForceGeneration)(void *context, uint16_t slot, const uint8_t *object);
    int (*nativeChange)(void *context, uint16_t force);
    LegionIdentity *identity;
    int (*poolExclusive)(void *context, const uint8_t *lock);
} LegionHostEvidence;

typedef struct
{
    uint8_t action, type;
    uint16_t target;
} LegionNativeUnitTarget;

typedef struct
{
    LegionHostEvidence evidence;
    LegionFoundation foundation;
    const uint8_t *image, *root, *calendar;
    const LegionSplitInput *splitBefore;
    const LegionSplitPlan *splitAfter;
    const uint8_t *splitGroupPolicy[LEGION_WORLD_UNITS];
    const uint8_t *oldForceAiHead;
    uint64_t oldForceAiCount;
    const uint8_t *display, *displayScene, *displayParent, *displayCity;
    const uint8_t *displayNodes[LEGION_NATIVE_SLOTS], *displayEntries[LEGION_NATIVE_SLOTS];
    uint32_t displayKey, displayCount;
    uint8_t *invalidation;
    uint32_t nativeTurn, refreshBefore[5];
    uint16_t commander, capital, origin, corps;
    uint8_t refreshWritten;
    int displayActive;
    uint32_t identityEpoch;
    int blocked;
} LegionHost;

/* Requires the bound native ranges to be checked for the loaded version before use.
   Storage must be initialized to zero and retained through any rollback failure. */
int LegionHostBindVerified(LegionHost *host, LegionNativeView *view, LegionWorld *world,
    LegionNativeJournal *journal, const uint8_t *image, const uint8_t *root,
    int turn, uint32_t nativeTurn, int concluded, const LegionHostEvidence *evidence);

int LegionReadNativeUnitTarget(const uint8_t *record, LegionNativeUnitTarget *target);

enum LegionDisplayState
{
    LegionDisplayUnverified,
    LegionDisplayInactive,
    LegionDisplayCityRefreshRequired,
    LegionDisplayForceRegistrationRequired
};

enum LegionDisplayState LegionHostInspectDisplay(const uint8_t *image);

/* The calling phase certifies native load completion and an unchanged world
   through validation. world points to a LegionNativeView of that world. */
int LegionHostValidateIdentity(const void *world, const LegionState *state,
    const LegionIdentity *identity);
/* Read verified current activity into scratch before seeding or reconciling a ledger.
   Discard scratch entirely on failure. */
int LegionHostCensusIdentity(const LegionNativeView *view, LegionIdentity *identity, uint32_t epoch);

#endif
