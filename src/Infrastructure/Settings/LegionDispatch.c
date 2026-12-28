#include "LegionDispatch.h"

#include <string.h>

enum
{
    NativeThread = 0x123C108,
    NativePoolLeave = 0x123C0D8,
    NativePoolTry = 0x123C340,
    NativePoolLockEnabled = 0x201C310,
    NativePoolLock = 0x201C318,
    NativePalette = 0x1A37F10,
    NativeCalendar = 0x85130,
    NativeTurnWork = 0x20A8
};

typedef struct
{
    const uint8_t *image, *root, *scene, *events, *palette;
    const LegionPhaseObservation *observation;
    uint32_t thread, poolMode;
    int lockHeld;
} TurnDispatch;

static const uint8_t *pointer(const uint8_t *base, uint32_t offset)
{
    const uint8_t *value;
    memcpy(&value, base + offset, sizeof(value));
    return value;
}

static uint32_t number(const uint8_t *base, uint32_t offset)
{
    uint32_t value;
    memcpy(&value, base + offset, sizeof(value));
    return value;
}

static uint32_t threadId(const uint8_t *image)
{
    typedef uint32_t (*Thread)(void);
    return (*(Thread const *)(image + NativeThread))();
}

/* The enclosing CGameState/CTurnState guard rejects scene transitions. Also
   reject finished or inconsistent political worlds before constructing a view. */
static int current(void *context)
{
    const TurnDispatch *dispatch = context;
    const uint8_t *calendar = pointer(dispatch->root, NativeCalendar);
    return dispatch->thread == threadId(dispatch->image) &&
        number(dispatch->image, NativePoolLockEnabled) == dispatch->poolMode &&
        (!dispatch->poolMode || (dispatch->lockHeld &&
            (uintptr_t)pointer(dispatch->image, NativePoolLock + 0x10) == dispatch->thread &&
            number(dispatch->image, NativePoolLock + 0x0C))) &&
        calendar == dispatch->observation->calendar &&
        !number(calendar, NativeTurnWork) &&
        LegionSceneSettlementReady(dispatch->image, dispatch->scene,
            dispatch->root, dispatch->events, dispatch->observation);
}

static int poolCurrent(void *context, const uint8_t *lock)
{
    const TurnDispatch *dispatch = context;
    return dispatch->poolMode && dispatch->lockHeld && lock == dispatch->image + NativePoolLock &&
        current(context);
}

static int paletteCurrent(void *context, const uint8_t *manager)
{
    const TurnDispatch *dispatch = context;
    return current(context) && manager && manager == dispatch->palette &&
        pointer(dispatch->image, NativePalette) == manager;
}

int LegionDispatchNativeSettlement(const uint8_t *image, const uint8_t *root,
    const uint8_t *scene, const uint8_t *events, const LegionPhaseObservation *observation,
    LegionVerifiedResolver resolver)
{
    if (!image || !root || !scene || !events || !observation || !resolver ||
        !observation->nativeBatch ||
        !LegionSceneSettlementReady(image, scene, root, events, observation))
        return 0;

    /* The native display list and registration use the same recursive pool
       lock at 0x201C318. Contentions skip this turn without blocking the game. */
    typedef int (*TryLock)(void *);
    typedef void (*LeaveLock)(void *);
    TryLock acquire = *(TryLock const *)(image + NativePoolTry);
    LeaveLock release = *(LeaveLock const *)(image + NativePoolLeave);
    void *poolLock = (void *)(image + NativePoolLock);
    uint32_t poolMode = number(image, NativePoolLockEnabled);
    if (poolMode && (!acquire || !release || !acquire(poolLock))) return 0;

    TurnDispatch dispatch = { image, root, scene, events, pointer(image, NativePalette),
        observation, threadId(image), poolMode, poolMode != 0 };
    int concluded = 0;
    LegionNativeView bootstrap = { image, root, &dispatch, observation->after.turn, 0,
        observation->after.nativeTurn, current, NULL, NULL, NULL, NULL, NULL, NULL, NULL, poolCurrent };
    LegionHostEvidence evidence = { &dispatch, current, paletteCurrent, NULL, NULL, NULL, NULL, poolCurrent };
    int result = 0;
    if (dispatch.thread && current(&dispatch) && LegionReadPoliticalComposition(image, root, NULL, &concluded))
    {
        bootstrap.concluded = concluded;
        result = resolver(&bootstrap, observation, &evidence);
    }
    if (poolMode) release(poolLock);
    return result;
}
