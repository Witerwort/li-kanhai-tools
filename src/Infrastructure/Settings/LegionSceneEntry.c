#include "LegionScene.h"
#include "LegionEvents.h"
#include <intrin.h>
#include <stddef.h>

extern void *LegionPayloadConfigAddress(void);

enum { StateDistance = 0x100000, SceneOffset = 0xF0000 };

typedef struct
{
    /* External observers read an even sequence before and after copying this record. */
    volatile long sequence;
    uint32_t magic, source, scenario, acceptedLoads, clockSteps, newTurns;
    LegionClock before, after;
} LegionSceneTelemetry;

typedef struct
{
    LegionSceneTelemetry telemetry;
    LegionSceneLoad loading;
    const uint8_t *settlingWorld, *eventOwner, *executingEvents;
    int finalizedEvents;
    LegionPhaseObservation settlement;
    LegionNativeEventBatch eventBatch;
} LegionSceneEntryState;

_Static_assert(sizeof(LegionSceneEntryState) <= 0x10000, "scene state exceeds private range");
_Static_assert(offsetof(LegionSceneTelemetry, before) == 28, "scene telemetry wire layout");
_Static_assert(sizeof(LegionSceneTelemetry) == 68, "scene telemetry wire size");

static const uint8_t *gameImage(void)
{
    const uint8_t *config = LegionPayloadConfigAddress();
    return (const uint8_t *)((uintptr_t)config - StateDistance - *(const uint32_t *)config);
}

static LegionSceneEntryState *sceneState(void)
{
    return (LegionSceneEntryState *)((uintptr_t)LegionPayloadConfigAddress() + SceneOffset);
}

static void publishClock(LegionSceneTelemetry *telemetry, const LegionSceneClock *capture,
    enum LegionClockStep step)
{
    _InterlockedIncrement(&telemetry->sequence);
    telemetry->magic = 0x3143534C;
    ++telemetry->clockSteps;
    telemetry->newTurns += step == LegionClockNewTurn;
    telemetry->before = capture->observation.before;
    telemetry->after = capture->observation.after;
    _InterlockedIncrement(&telemetry->sequence);
}

void LegionSceneLaunchTask(void *task, const uint8_t *scene)
{
    typedef void (*Call)(void *);
    const uint8_t *image = gameImage();
    LegionSceneEntryState *state = sceneState();
    state->settlingWorld = NULL;
    state->eventOwner = NULL;
    if (LegionBeginSceneLoad(&state->loading, image, scene, LegionLoadLaunchRva))
        LegionEntryBeginNativeLoad(image);
    ((Call)(image + 0x834490))(task);
}

int LegionSceneLoadSaved(const uint8_t *world, int slot, const void *name)
{
    typedef int (*Call)(const uint8_t *, int, const void *);
    const uint8_t *image = gameImage();
    int result = ((Call)(image + 0x2EDAF0))(world, slot, name);
    if (!LegionRecordSceneLoad(&sceneState()->loading, world, LegionSavedWorldCallRva, 0, result))
        LegionEntryAbortNativeLoad(image);
    return result;
}

int LegionSceneLoadScenario(const uint8_t *world, uint32_t scenario)
{
    typedef int (*Call)(const uint8_t *, uint32_t);
    const uint8_t *image = gameImage();
    int result = ((Call)(image + 0x2F7690))(world, scenario);
    if (!LegionRecordSceneLoad(&sceneState()->loading, world, LegionScenarioWorldCallRva, scenario, result))
        LegionEntryAbortNativeLoad(image);
    return result;
}

static int initialWorldCurrent(void *context)
{
    const LegionSceneLoad *identity = context;
    return LegionSceneLoadCurrent(identity->image, identity->loadScene, identity->world);
}

static void initializeAcceptedWorld(const uint8_t *image, const uint8_t *scene,
    const uint8_t *world, enum LegionSceneSource source)
{
    const uint8_t *calendar = *(const uint8_t *const *)(world + 0x85130);
    LegionClock clock;
    if (!LegionReadClock(calendar, &clock)) return;
    LegionSceneLoad identity = { image, scene, world, source, 0 };
    LegionNativeView view = {
        .image = image, .root = world, .context = &identity, .turn = clock.turn,
        .nativeTurn = clock.nativeTurn, .current = initialWorldCurrent
    };
    LegionEntryInitializeAcceptedScenario(&view);
}

void *LegionSceneConfirmLoad(const uint8_t *scene)
{
    typedef void *(*Call)(void);
    const uint8_t *image = gameImage();
    LegionSceneEntryState *state = sceneState();
    const uint8_t *world = *(const uint8_t *const *)(image + 0x1FC91C0);
    uint32_t scenario = state->loading.scenario;
    enum LegionSceneSource source = LegionAcceptSceneLoad(&state->loading,
        scene, LegionLoadAcceptRva, world);
    if (source != LegionSceneNoSource)
    {
        LegionEntryAcceptNativeLoad(image, world, source, scenario);
        initializeAcceptedWorld(image, scene, world, source);
        LegionSceneTelemetry *telemetry = &state->telemetry;
        _InterlockedIncrement(&telemetry->sequence);
        telemetry->magic = 0x3143534C;
        telemetry->source = source;
        telemetry->scenario = scenario;
        ++telemetry->acceptedLoads;
        telemetry->clockSteps = 0;
        telemetry->newTurns = 0;
        telemetry->before = (LegionClock){ 0 };
        telemetry->after = (LegionClock){ 0 };
        _InterlockedIncrement(&telemetry->sequence);
    }
    else LegionEntryAbortNativeLoad(image);
    return ((Call)(image + 0xF450))();
}

int LegionSceneAdvanceClock(const uint8_t *scene)
{
    typedef int (*Call)(void);
    const uint8_t *image = gameImage();
    LegionSceneClock capture;
    int armed = LegionCaptureSceneClock(image, scene, LegionClockCallRva, &capture);
    int result = ((Call)(image + 0x2FC290))();
    if (armed)
    {
        const uint8_t *world = capture.world;
        enum LegionClockStep step = LegionCompleteSceneClock(image, scene,
            LegionClockReturnRva, result, &capture);
        if (step != LegionClockInvalid) publishClock(&sceneState()->telemetry, &capture, step);
        if (step == LegionClockNewTurn)
        {
            LegionSceneEntryState *state = sceneState();
            state->settlement = capture.observation;
            state->settlingWorld = world;
            state->eventOwner = NULL;
        }
    }
    return result;
}

void LegionSceneSettleTurn(uint8_t *events, const uint8_t *scene)
{
    typedef void (*Call)(uint8_t *);
    const uint8_t *image = gameImage();
    LegionSceneEntryState *state = sceneState();
    const uint8_t *world = state->settlingWorld;
    LegionNativeEventBatch *batch = &state->eventBatch;
    if (world && !state->eventOwner && LegionCaptureNativeEventBatch(image, world, batch))
        state->eventOwner = events;
    state->finalizedEvents = 0;
    state->executingEvents = events;
    ((Call)(image + 0x3DB590))(events);
    state->executingEvents = NULL;
    if (!world || state->eventOwner != events)
    {
        LegionEntryRecordGate(LegionSceneGate, world ? LegionGateBeforeImage : LegionGateClock,
            world ? state->settlement.after.turn : -1);
        return;
    }
    int turn = state->settlement.after.turn;
    if (!state->finalizedEvents || !LegionSceneSettlementReady(image, scene, world, events, &state->settlement))
    {
        LegionEntryRecordGate(LegionSceneGate, LegionGateTerminal, turn);
        return;
    }
    if (!LegionCompleteNativeEventBatch(image, world, batch))
    {
        LegionEntryRecordGate(LegionSceneGate, LegionGateAfterImage, turn);
        return;
    }
    LegionEntryRecordGate(LegionSceneGate, LegionGateSuccess, turn);
    LegionPhaseObservation current = state->settlement;
    current.nativeBatch = batch;
    if (LegionEntryNativeSettlement(image, world, scene, events, &current))
    {
        state->settlingWorld = NULL;
        LegionEntryPresentFounding(image, world, scene, events, &current);
    }
}

void LegionSceneFinalizeTurn(const uint8_t *world, const uint8_t *events)
{
    typedef void (*Call)(const uint8_t *);
    const uint8_t *image = gameImage();
    LegionSceneEntryState *state = sceneState();
    int terminal = world == state->settlingWorld && state->executingEvents == events &&
        state->eventOwner == events && LegionSceneAtFinalEvent(events);
    ((Call)(image + 0x2EA4B0))(world);
    if (terminal && LegionSceneAtFinalEvent(events)) state->finalizedEvents = 1;
}
