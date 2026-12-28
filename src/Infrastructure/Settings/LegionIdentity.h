#ifndef KANHAI_LEGION_IDENTITY_H
#define KANHAI_LEGION_IDENTITY_H

#include "LegionWorld.h"

enum
{
    LegionIdentitySlots = 3 * LEGION_NATIVE_SLOTS + LEGION_WORLD_PEOPLE + LEGION_WORLD_UNITS + 1,
    LegionIdentityWireBytes = 8 + 4 * (LegionIdentitySlots + LEGION_NATIVE_SLOTS)
};

typedef struct
{
    uint32_t slots[LegionIdentitySlots];
    uint32_t changed[LEGION_NATIVE_SLOTS]; /* Native turn plus one. Zero means no event. */
    uint32_t loadEpoch; /* Native successful-load epoch, never serialized. */
    int legacyAliased; /* Preserve an unverifiable old wire ledger without binding it. */
} LegionIdentity;

/* Observe confirmed native lifecycle edges. Repeated observations are idempotent.
   Reusing a live slot requires an observed retirement edge first. */
int LegionIdentityObserve(LegionIdentity *identity, uint32_t epoch, enum LegionObjectKind kind,
    uint16_t slot, int active);
uint32_t LegionIdentityGeneration(const LegionIdentity *identity, uint32_t epoch,
    enum LegionObjectKind kind, uint16_t slot);
uint32_t LegionIdentityNextForce(const LegionIdentity *identity, uint32_t epoch, uint16_t slot);
int LegionIdentityMarkNativeChange(LegionIdentity *identity, uint32_t epoch, uint16_t slot,
    uint32_t nativeTurn);
int LegionIdentityNativeChange(const LegionIdentity *identity, uint32_t epoch, uint16_t slot,
    uint32_t nativeTurn);

/* Begin only after verified load/initialization completion. A null previous ledger
   needs a full live-slot census before it can be used. For a saved ledger, callers
   must validate its active slots against the loaded native world before binding. */
int LegionIdentityBegin(LegionIdentity *identity, const LegionIdentity *restored, uint32_t newEpoch);
uint32_t LegionIdentityEncode(const LegionIdentity *identity, uint8_t *output, uint32_t capacity);
int LegionIdentityDecode(LegionIdentity *scratch, const uint8_t *input, uint32_t size);
int LegionIdentityMatchesSlot(const LegionIdentity *identity, enum LegionObjectKind kind,
    uint16_t slot, int active);
int LegionIdentityKnowsHandle(const LegionIdentity *identity, enum LegionObjectKind kind,
    uint64_t handle);

/* Apply native confirmed live/inactive edges while retaining older generations. */
int LegionIdentityReconcile(LegionIdentity *staged, const LegionIdentity *before,
    const LegionIdentity *census);

#endif
