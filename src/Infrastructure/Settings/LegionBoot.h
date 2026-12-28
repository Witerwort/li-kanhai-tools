#ifndef KANHAI_LEGION_BOOT_H
#define KANHAI_LEGION_BOOT_H

#include "LegionEvents.h"

/* The owner validates the identity census and supplies the genuine current slots.
   On success the staged state preserves all history but observes offices afresh. */
int LegionSeedActiveOffices(const LegionState *active, LegionState *staged,
    LegionNativeEventBatch *snapshot, const LegionIdentity *identity, int turn,
    LegionPhaseFact facts[2 * LEGION_NATIVE_SLOTS]);

#endif
