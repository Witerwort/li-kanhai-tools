#include "LegionEvents.h"
#include <string.h>

enum
{
    NativeRoot = 0x1FC91C0, ForceTable = 0xDCA0, CorpsTable = 0xDE40, PersonTable = 0x148,
    TownTable = 0xDAA8, TownTableType = 0x129FD10,
    ForceTableType = 0x129FE58, CorpsTableType = 0x129FEC8, PersonTableType = 0x12A00D0,
    PersonDead = 9
};

_Static_assert(LEGION_NATIVE_SLOTS <= 64, "event slot mask size");

static const uint8_t *pointer(const uint8_t *object, size_t offset)
{
    const uint8_t *value;
    memcpy(&value, object + offset, sizeof(value));
    return value;
}

static uint16_t word(const uint8_t *object, size_t offset)
{
    uint16_t value;
    memcpy(&value, object + offset, sizeof(value));
    return value;
}

static const uint8_t *slot(const uint8_t *image, const uint8_t *root,
    size_t table, uint16_t index, size_t type)
{
    const uint8_t *object = pointer(root, table + index * sizeof(void *));
    return object && pointer(object, 0) == image + type ? object : NULL;
}

int LegionCaptureNativeEventSlots(const uint8_t *image, const uint8_t *root,
    LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS])
{
    uint64_t dormant;
    if (!slots || !LegionReadDormantCorps(image, root, &dormant)) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *force = slot(image, root, ForceTable, i, ForceTableType);
        const uint8_t *corps = slot(image, root, CorpsTable, i, CorpsTableType);
        if (!force || !corps) return 0;
        uint16_t ruler = word(force, 0x10), commander = word(corps, 0x12);
        int corpsActive = !(dormant & (UINT64_C(1) << i));
        if (ruler > 6000) return 0;
        const uint8_t *person = ruler ? slot(image, root, PersonTable, ruler, PersonTableType) : NULL;
        if (ruler && (!person || word(person, 0x10) != ruler)) return 0;
        slots[i] = (LegionNativeEventSlot){
            force, corps, person, ruler, corpsActive ? commander : 0,
            corpsActive ? corps[0x10] : 0, corpsActive ? corps[0x11] : 0, person ? person[0x11E] : 0
        };
    }
    return root == pointer(image, NativeRoot);
}

static int townCorps(const uint8_t *image, const uint8_t *root, uint8_t *divisions)
{
    for (uint16_t i = 1; i <= LEGION_WORLD_TOWNS; ++i)
    {
        const uint8_t *town = slot(image, root, TownTable, i, TownTableType);
        if (!town) return 0;
        if (town[0x69])
        {
            divisions[i] = 0;
            continue;
        }
        uint8_t corps = town[0x30];
        if (word(town, 0x4E) != i || corps >= LEGION_NATIVE_SLOTS) return 0;
        divisions[i] = corps;
    }
    return root == pointer(image, NativeRoot);
}

int LegionCaptureNativeEventBatch(const uint8_t *image, const uint8_t *root,
    LegionNativeEventBatch *batch)
{
    return batch && LegionCaptureNativeEventSlots(image, root, batch->before) &&
        townCorps(image, root, batch->townCorpsBefore);
}

static uint64_t affected(uint8_t force)
{
    return force ? UINT64_C(1) << force : 0;
}

int LegionCompleteNativeEventBatch(const uint8_t *image, const uint8_t *root,
    LegionNativeEventBatch *batch)
{
    if (!batch || !LegionCaptureNativeEventSlots(image, root, batch->after)) return 0;
    uint8_t divisions[LEGION_WORLD_TOWNS + 1];
    if (!townCorps(image, root, divisions)) return 0;
    batch->forceChanged = batch->corpsChanged = batch->deceasedRuler = 0;
    batch->nativeAffectedForces = batch->nativeAffectedCorps = 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionNativeEventSlot *before = &batch->before[i], *after = &batch->after[i];
        uint64_t bit = UINT64_C(1) << i;
        if (before->force != after->force || before->ruler != after->ruler)
        {
            batch->forceChanged |= bit;
            batch->nativeAffectedForces |= bit;
            if (before->ruler && before->rulerRole == 1 && before->force == after->force &&
                after->ruler && after->rulerRole == 1)
            {
                const uint8_t *old = slot(image, root, PersonTable, before->ruler, PersonTableType);
                if (old == before->rulerObject && old && word(old, 0x10) == before->ruler &&
                    old[0x11E] == PersonDead)
                    batch->deceasedRuler |= bit;
            }
        }
        if (before->corps != after->corps || before->forceSlot != after->forceSlot ||
            before->corpsNumber != after->corpsNumber || before->commander != after->commander)
            batch->corpsChanged |= bit;
        if (before->forceSlot != after->forceSlot)
        {
            batch->nativeAffectedForces |= affected(before->forceSlot) | affected(after->forceSlot);
            batch->nativeAffectedCorps |= bit;
        }
    }
    for (uint16_t i = 1; i <= LEGION_WORLD_TOWNS; ++i)
    {
        uint8_t before = batch->townCorpsBefore[i], after = divisions[i];
        uint8_t oldForce = before ? batch->before[before].forceSlot : 0;
        uint8_t newForce = after ? batch->after[after].forceSlot : 0;
        if (oldForce == newForce) continue;
        batch->nativeAffectedForces |= affected(oldForce) | affected(newForce);
        batch->nativeAffectedCorps |= affected(before) | affected(after);
    }
    return root == pointer(image, NativeRoot);
}

static uint64_t handle(const LegionIdentity *identity, enum LegionObjectKind kind, uint16_t id)
{
    uint32_t generation = LegionIdentityGeneration(identity, identity->loadEpoch, kind, id);
    return generation ? ((uint64_t)kind << 48) | ((uint64_t)id << 32) | generation : 0;
}

int LegionNativeEventFacts(const LegionNativeEventBatch *batch, const LegionIdentity *identity,
    int turn, LegionPhaseFact *facts, uint32_t capacity, uint32_t *count)
{
    if (!count) return 0;
    *count = 0;
    if (!batch || !identity || !identity->loadEpoch || !facts || turn < 0) return 0;
    uint32_t used = 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        uint64_t bit = UINT64_C(1) << i;
        const LegionNativeEventSlot *row = &batch->after[i];
        if (batch->forceChanged & bit)
        {
            uint64_t force = handle(identity, LegionForceObject, i);
            uint64_t ruler = handle(identity, LegionPersonObject, row->ruler);
            int dead = (batch->deceasedRuler & bit) != 0;
            uint64_t deceased = dead ? handle(identity, LegionPersonObject, batch->before[i].ruler) : 0;
            if (used >= capacity || (row->ruler && (!force || !ruler || row->rulerRole != 1)) ||
                (!row->ruler && force) || (dead && !deceased)) return 0;
            facts[used++] = (LegionPhaseFact){
                .kind = LegionRulerFact, .slot = i, .force = force,
                .ruler = ruler, .deceased = deceased, .turn = turn
            };
        }
        if (batch->corpsChanged & bit)
        {
            uint64_t corps = handle(identity, LegionCorpsObject, i);
            uint64_t force = handle(identity, LegionForceObject, row->forceSlot);
            uint64_t commander = handle(identity, LegionPersonObject, row->commander);
            if (used >= capacity) return 0;
            if (!corps || !force) corps = force = commander = 0;
            facts[used++] = (LegionPhaseFact){
                .kind = LegionAppointmentFact, .slot = i, .force = force,
                .corps = corps, .commander = commander, .turn = turn
            };
        }
    }
    *count = used;
    return 1;
}

int LegionReconcileNativeAppointments(LegionState *staged, const LegionNativeView *view,
    const LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS], const LegionIdentity *identity)
{
    if (!staged || !view || !view->image || !view->root || !view->current || !slots ||
        !identity || !identity->loadEpoch || !view->current(view->context) ||
        pointer(view->image, NativeRoot) != view->root) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionNativeEventSlot *row = &slots[i];
        uint64_t corps = handle(identity, LegionCorpsObject, i);
        uint64_t force = handle(identity, LegionForceObject, row->forceSlot);
        uint64_t commander = 0;
        if (!corps || !force)
            corps = force = 0;
        else if (row->commander && row->corpsNumber && LegionNativePersonIndex(row->commander))
        {
            const uint8_t *person = slot(view->image, view->root, PersonTable, row->commander, PersonTableType);
            if (person && word(person, 0x10) == row->commander && person[0x118] == i &&
                person[0x11E] >= 1 && person[0x11E] <= 4)
                commander = handle(identity, LegionPersonObject, row->commander);
        }
        if (!LegionObserveAppointment(staged, i, corps, force, commander, view->turn, 0)) return 0;
    }
    return pointer(view->image, NativeRoot) == view->root && view->current(view->context);
}

int LegionReconcileLoadedRulers(LegionState *staged, const LegionNativeView *view,
    const LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS], const LegionIdentity *identity)
{
    if (!view->current(view->context)) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionNativeEventSlot *row = &slots[i];
        uint64_t force = handle(identity, LegionForceObject, i);
        uint64_t ruler = row->rulerRole == 1 ? handle(identity, LegionPersonObject, row->ruler) : 0;
        LegionForceState *old = &staged->forces[i];
        if (old->force != force || old->ruler != ruler)
        {
            /* A load boundary does not prove a death or succession event. */
            old->deceasedRuler = 0;
            if (!LegionObserveRuler(staged, i, force, ruler, 0, view->turn)) return 0;
        }
    }
    return view->current(view->context);
}

int LegionReconcileNativeCorpsGeneration(LegionIdentity *identity, const LegionNativeEventBatch *batch,
    const uint8_t *const previous[LEGION_NATIVE_SLOTS], const LegionNativeEventSlot slots[LEGION_NATIVE_SLOTS])
{
    if (!identity || !identity->loadEpoch || !previous || !slots) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionNativeEventSlot *now = &slots[i];
        if (!now->forceSlot || !now->corps) continue;
        const LegionNativeEventSlot *before = batch ? &batch->before[i] : NULL;
        const LegionNativeEventSlot *after = batch ? &batch->after[i] : NULL;
        int replaced = (previous[i] && previous[i] != now->corps) ||
            (before && before->forceSlot && before->corps && after->forceSlot &&
                after->corps == now->corps && before->corps != now->corps);
        if (replaced &&
            (!LegionIdentityObserve(identity, identity->loadEpoch, LegionCorpsObject, i, 0) ||
                !LegionIdentityObserve(identity, identity->loadEpoch, LegionCorpsObject, i, 1))) return 0;
    }
    return 1;
}
