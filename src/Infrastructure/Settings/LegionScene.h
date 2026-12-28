#ifndef KANHAI_LEGION_SCENE_H
#define KANHAI_LEGION_SCENE_H

#include "LegionPhase.h"

enum
{
    LegionLoadLaunchRva = 0x4D9F1F,
    LegionSavedWorldCallRva = 0x508887,
    LegionScenarioWorldCallRva = 0x5088BB,
    LegionLoadAcceptRva = 0x465333
};

enum LegionSceneSource
{
    LegionSceneNoSource,
    LegionSceneSavedWorld,
    LegionSceneScenarioWorld
};

typedef struct
{
    const uint8_t *image, *loadScene, *world;
    enum LegionSceneSource source;
    uint32_t scenario;
} LegionSceneLoad;

/* Main thread opens the record before releasing the scenario/load worker. Only this worker
   records the selected branch after its native call. Consume after the native task join. */
int LegionBeginSceneLoad(LegionSceneLoad *load, const uint8_t *image,
    const uint8_t *scene, uint32_t callRva);
int LegionRecordSceneLoad(LegionSceneLoad *load, const uint8_t *world,
    uint32_t callRva, uint32_t scenario, int nativeResult);
enum LegionSceneSource LegionAcceptSceneLoad(LegionSceneLoad *load, const uint8_t *scene,
    uint32_t callRva, const uint8_t *world);
int LegionSceneLoadCurrent(const uint8_t *image, const uint8_t *scene, const uint8_t *world);

/* Scene acceptance publishes private evidence. Only the verified host may claim it. */
void LegionEntryBeginNativeLoad(const uint8_t *image);
void LegionEntryAbortNativeLoad(const uint8_t *image);
void LegionEntryAcceptNativeLoad(const uint8_t *image, const uint8_t *world,
    enum LegionSceneSource source, uint32_t scenario);
int LegionEntryInitializeAcceptedScenario(const LegionNativeView *view);

enum LegionGateStage { LegionOriginGate, LegionSceneGate, LegionDispatchGate, LegionResolutionGate };
enum LegionGateDecision
{
    LegionGateSuccess = 1, LegionGateProvenance, LegionGateClock, LegionGateArchive,
    LegionGateEntropy, LegionGateBusy, LegionGateCensus, LegionGateOffices, LegionGateClaim,
    LegionGateBeforeImage, LegionGateTerminal, LegionGateAfterImage, LegionGateNativeOwner,
    LegionGateContext, LegionGateHistory, LegionGateIdentity, LegionGateHost,
    LegionGateGap, LegionGateFacts, LegionGateWorld, LegionGateCandidateSnapshot,
    LegionGateJournal
};
void LegionEntryRecordGate(enum LegionGateStage stage, enum LegionGateDecision decision, int turn);

/* Capture at the actual progress scene's calendar call, where its step counter is 31.
   The result proves the clock transition. It carries no exclusion or event ordering claim. */
typedef struct
{
    const uint8_t *image, *scene, *world;
    LegionPhaseObservation observation;
} LegionSceneClock;

int LegionCaptureSceneClock(const uint8_t *image, const uint8_t *scene, uint32_t callRva,
    LegionSceneClock *capture);
enum LegionClockStep LegionCompleteSceneClock(const uint8_t *image, const uint8_t *scene,
    uint32_t callRva, int nativeResult, LegionSceneClock *capture);

enum { LegionTurnEventCallRva = 0x3F92A6, LegionTurnFinalizeCallRva = 0x3D6695 };

/* This boundary covers the native turn event loop. The host still verifies
   the lifetime of shared world readers and its own identity ledger. */
int LegionSceneSettlementReady(const uint8_t *image, const uint8_t *scene,
    const uint8_t *world, const uint8_t *events, const LegionPhaseObservation *observation);
int LegionSceneAtFinalEvent(const uint8_t *events);
int LegionEntryNativeSettlement(const uint8_t *image, const uint8_t *root,
    const uint8_t *scene, const uint8_t *events, const LegionPhaseObservation *observation);
void LegionEntryPresentFounding(const uint8_t *image, const uint8_t *root,
    const uint8_t *scene, const uint8_t *events, const LegionPhaseObservation *observation);

#endif
