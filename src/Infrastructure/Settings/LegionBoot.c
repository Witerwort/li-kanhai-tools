#include "LegionBoot.h"

int LegionSeedActiveOffices(const LegionState *active, LegionState *staged,
    LegionNativeEventBatch *snapshot, const LegionIdentity *identity, int turn,
    LegionPhaseFact facts[2 * LEGION_NATIVE_SLOTS])
{
    if (!active || !staged || active == staged || !snapshot || !identity || !facts)
        return 0;
    snapshot->forceChanged = snapshot->corpsChanged = snapshot->deceasedRuler = 0;
    for (uint16_t slot = 1; slot < LEGION_NATIVE_SLOTS; ++slot)
    {
        const LegionNativeEventSlot *row = &snapshot->after[slot];
        if (row->ruler || active->forces[slot].force)
            snapshot->forceChanged |= UINT64_C(1) << slot;
        if (row->forceSlot || active->corps[slot].corps)
            snapshot->corpsChanged |= UINT64_C(1) << slot;
    }

    uint32_t count;
    if (!LegionNativeEventFacts(snapshot, identity, turn, facts, 2 * LEGION_NATIVE_SLOTS, &count) ||
        !LegionStagePhaseFacts(active, staged, turn, facts, count))
        return 0;
    for (uint16_t slot = 1; slot < LEGION_NATIVE_SLOTS; ++slot)
    {
        if (staged->corps[slot].commander) staged->corps[slot].appointed = turn;
        staged->forces[slot].deceasedRuler = 0;
    }
    return 1;
}
