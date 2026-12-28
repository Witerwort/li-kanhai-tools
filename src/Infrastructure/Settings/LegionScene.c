#include "LegionScene.h"
#include <string.h>

enum
{
    RootGlobal = 0x1FC91C0,
    LoadStatus = 0x201DBA4,
    SceneStack = 0x19E6320,
    LoadTable = 0x12DBD38,
    ProgressTable = 0x12CC740,
    TurnTable = 0x12CC4F0,
    GameTable = 0x12CC988,
    GameStage = 0x470,
    TurnEvents = 0x470,
    TurnFinalEvent = 0x41,
    TurnEventContinuation = 0x10,
    LoadStage = 0x470,
    ProgressStep = 0x484,
    ScenarioId = 0xD98C,
    Calendar = 0x85130
};

static const uint8_t *readPointer(const uint8_t *address)
{
    const uint8_t *result;
    memcpy(&result, address, sizeof(result));
    return result;
}

static uint32_t readDword(const uint8_t *address)
{
    uint32_t result;
    memcpy(&result, address, sizeof(result));
    return result;
}

static int currentScene(const uint8_t *image, const uint8_t *scene, uint32_t vtable)
{
    if (!image || !scene || readPointer(scene) != image + vtable) return 0;
    size_t count;
    memcpy(&count, image + SceneStack + 0x10, sizeof(count));
    const uint8_t *items = readPointer(image + SceneStack + 0x20);
    return items && count && count <= 32 &&
        readPointer(items + (count - 1) * sizeof(scene)) == scene;
}

int LegionBeginSceneLoad(LegionSceneLoad *load, const uint8_t *image,
    const uint8_t *scene, uint32_t callRva)
{
    if (!load) return 0;
    memset(load, 0, sizeof(*load));
    if (callRva != LegionLoadLaunchRva || !currentScene(image, scene, LoadTable) ||
        readDword(scene + LoadStage) != 1) return 0;
    load->image = image;
    load->loadScene = scene;
    return 1;
}

int LegionRecordSceneLoad(LegionSceneLoad *load, const uint8_t *world,
    uint32_t callRva, uint32_t scenario, int nativeResult)
{
    if (!load || !load->image || !load->loadScene) return 0;
    const uint8_t *image = load->image;
    if (load->world || !world || world != readPointer(image + RootGlobal) || nativeResult != 1 ||
        (callRva != LegionSavedWorldCallRva && callRva != LegionScenarioWorldCallRva) ||
        (callRva == LegionScenarioWorldCallRva && readDword(world + ScenarioId) != scenario))
    {
        memset(load, 0, sizeof(*load));
        return 0;
    }
    load->world = world;
    load->source = callRva == LegionSavedWorldCallRva ? LegionSceneSavedWorld : LegionSceneScenarioWorld;
    load->scenario = scenario;
    return 1;
}

enum LegionSceneSource LegionAcceptSceneLoad(LegionSceneLoad *load, const uint8_t *scene,
    uint32_t callRva, const uint8_t *world)
{
    if (!load) return LegionSceneNoSource;
    LegionSceneLoad observed = *load;
    memset(load, 0, sizeof(*load));
    const uint8_t *image = observed.image;
    if (scene != observed.loadScene || world != observed.world || callRva != LegionLoadAcceptRva ||
        !LegionSceneLoadCurrent(image, scene, world)) return LegionSceneNoSource;
    if (observed.source == LegionSceneSavedWorld) return observed.source;
    LegionClock clock;
    return observed.source == LegionSceneScenarioWorld &&
        observed.scenario == readDword(world + ScenarioId) &&
        LegionReadClock(readPointer(world + Calendar), &clock) &&
        !clock.nativeDay && !clock.nativeTurn ? observed.source : LegionSceneNoSource;
}

int LegionSceneLoadCurrent(const uint8_t *image, const uint8_t *scene, const uint8_t *world)
{
    return world && currentScene(image, scene, LoadTable) && readDword(scene + LoadStage) == 4 &&
        readDword(image + LoadStatus) == 1 && world == readPointer(image + RootGlobal);
}

static const uint8_t *progressWorld(const uint8_t *image, const uint8_t *scene)
{
    if (!currentScene(image, scene, ProgressTable) || readDword(scene + ProgressStep) != 31)
        return NULL;
    return readPointer(image + RootGlobal);
}

int LegionCaptureSceneClock(const uint8_t *image, const uint8_t *scene, uint32_t callRva,
    LegionSceneClock *capture)
{
    if (!capture) return 0;
    memset(capture, 0, sizeof(*capture));
    if (callRva != LegionClockCallRva) return 0;
    const uint8_t *world = progressWorld(image, scene);
    if (!world) return 0;
    const uint8_t *calendar = readPointer(world + Calendar);
    LegionPhaseObservation *observation = &capture->observation;
    if (!LegionReadClock(calendar, &observation->before)) return 0;
    capture->image = image;
    capture->scene = scene;
    capture->world = world;
    observation->calendar = calendar;
    observation->callRva = callRva;
    return 1;
}

enum LegionClockStep LegionCompleteSceneClock(const uint8_t *image, const uint8_t *scene,
    uint32_t callRva, int nativeResult, LegionSceneClock *capture)
{
    if (!capture) return LegionClockInvalid;
    LegionPhaseObservation *observation = &capture->observation;
    const uint8_t *world = capture->world;
    capture->world = NULL;
    if (!world || image != capture->image || scene != capture->scene ||
        callRva != LegionClockReturnRva || progressWorld(image, scene) != world ||
        readPointer(world + Calendar) != observation->calendar ||
        !LegionReadClock(observation->calendar, &observation->after)) return LegionClockInvalid;
    observation->nativeResult = nativeResult;
    return LegionCheckClockStep(observation->callRva, &observation->before,
        &observation->after, nativeResult);
}

int LegionSceneSettlementReady(const uint8_t *image, const uint8_t *scene,
    const uint8_t *world, const uint8_t *events, const LegionPhaseObservation *observation)
{
    if (!world || !events || !observation || !currentScene(image, scene, TurnTable) ||
        readPointer(scene + TurnEvents) != events || readPointer(image + RootGlobal) != world ||
        readDword(events) != 0 || readDword(events + TurnEventContinuation) != 1)
        return 0;
    size_t count;
    memcpy(&count, image + SceneStack + 0x10, sizeof(count));
    if (count < 2 || count > 32) return 0;
    const uint8_t *items = readPointer(image + SceneStack + 0x20);
    const uint8_t *game = readPointer(items + (count - 2) * sizeof(scene));
    if (!game || readPointer(game) != image + GameTable || readDword(game + GameStage) != 1)
        return 0;
    const uint8_t *calendar = readPointer(world + Calendar);
    LegionClock now;
    return calendar == observation->calendar && LegionReadClock(calendar, &now) &&
        now.turn == observation->after.turn && now.nativeTurn == observation->after.nativeTurn &&
        now.nativeDay == observation->after.nativeDay && now.hour == observation->after.hour &&
        now.year == observation->after.year && now.month == observation->after.month &&
        now.day == observation->after.day &&
        LegionCheckClockStep(observation->callRva, &observation->before,
            &observation->after, observation->nativeResult) == LegionClockNewTurn;
}

int LegionSceneAtFinalEvent(const uint8_t *events)
{
    return events && readDword(events) == TurnFinalEvent && !readDword(events + TurnEventContinuation);
}
