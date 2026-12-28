#ifndef KANHAI_LEGION_EVENTS_H
#define KANHAI_LEGION_EVENTS_H

#include "LegionPhase.h"
#include "LegionIdentity.h"

typedef struct
{
    const uint8_t *force, *corps, *rulerObject;
    uint16_t ruler, commander;
    uint8_t forceSlot, corpsNumber, rulerRole;
} LegionNativeEventSlot;

typedef struct LegionNativeEventBatch
{
    LegionNativeEventSlot before[LEGION_NATIVE_SLOTS], after[LEGION_NATIVE_SLOTS];
    uint64_t forceChanged, corpsChanged, deceasedRuler;
    uint8_t townCorpsBefore[LEGION_WORLD_TOWNS + 1];
    uint64_t nativeAffectedForces, nativeAffectedCorps;
} LegionNativeEventBatch;

int LegionCaptureNativeEventSlots(const uint8_t *image, const uint8_t *root,
    LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS]);
int LegionCaptureNativeEventBatch(const uint8_t *image, const uint8_t *root,
    LegionNativeEventBatch *batch);
int LegionCompleteNativeEventBatch(const uint8_t *image, const uint8_t *root,
    LegionNativeEventBatch *batch);
/* Materialize endpoint facts for objects already present in a verified ledger.
   A slot with a proven lifecycle edge must be advanced by its owner first. */
int LegionNativeEventFacts(const LegionNativeEventBatch *batch, const LegionIdentity *identity,
    int turn, LegionPhaseFact *facts, uint32_t capacity, uint32_t *count);
int LegionReconcileNativeAppointments(LegionState *staged, const LegionNativeView *view,
    const LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS], const LegionIdentity *identity);
int LegionReconcileLoadedRulers(LegionState *staged, const LegionNativeView *view,
    const LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS], const LegionIdentity *identity);
int LegionReconcileNativeCorpsGeneration(LegionIdentity *identity, const LegionNativeEventBatch *batch,
    const uint8_t *const previous[LEGION_NATIVE_SLOTS],
    const LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS]);

#endif
