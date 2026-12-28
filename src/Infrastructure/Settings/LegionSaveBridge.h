#ifndef KANHAI_LEGION_SAVE_BRIDGE_H
#define KANHAI_LEGION_SAVE_BRIDGE_H

#include "LegionSave.h"

typedef struct
{
    const uint8_t *image;
    const void *activeWorld, *pendingWorld, *protectedStream;
    LegionState active, staged, decoding;
    LegionIdentity activeIdentity, stagedIdentity, decodingIdentity;
    uint32_t loadEpoch;
    int stagedBound, decodedBound;
    LegionSaveResult pendingResult;
    int activeValid, pending, busy;
} LegionSaveBridge;

typedef enum
{
    LegionSourceUnproven,
    LegionSourceNativeNewCampaign,
    LegionSourceVerifiedLegacy,
    LegionSourceDeferredScenario
} LegionSourceProof;

uint8_t LegionBridgeRead(void *stream, const void *context, LegionSaveBridge *bridge);
void LegionBridgeWrite(void *context, void *stream, LegionSaveBridge *bridge);
uint8_t LegionBridgeCompress(void *stream, uint32_t headerLength, LegionSaveBridge *bridge);
uint8_t LegionBridgeCommit(void *stream, LegionSaveBridge *bridge);

LegionState *LegionBridgeBind(LegionSaveBridge *bridge, const void *world, int turn, int factsVerified);
/* Only call after the entire native load succeeds. The validator compares all live
   slots and rule references against the same stable native world. */
typedef int (*LegionBridgeValidateIdentity)(const void *world, const LegionState *state,
    const LegionIdentity *identity);
int LegionBridgeClaimSyncedLoad(LegionSaveBridge *bridge, const void *world,
    const LegionState *state, const LegionIdentity *identity);
int LegionBridgeClaimNew(LegionSaveBridge *bridge, const void *world,
    const LegionIdentity *identity, LegionBridgeValidateIdentity validate);
int LegionBridgeClaimOrigin(LegionSaveBridge *bridge, const void *world, const LegionState *staged,
    const LegionIdentity *identity, LegionBridgeValidateIdentity validate);
int LegionBridgeStart(LegionSaveBridge *bridge, const void *world, LegionSourceProof proof,
    uint64_t campaign, uint64_t branch, uint64_t seed, int start, int observed);

void *LegionBridgeAllocate(size_t size);
void LegionBridgeRelease(void *buffer);

int LegionBridgeCampaignIdentity(uint64_t identity[3]);

#endif
