#include "LegionHost.h"

enum
{
    NativeRoot = 0x1FC91C0, NativeCalendar = 0x85130, NativeForceTable = 0xDCA0,
    NativeCorpsTable = 0xDE40, NativeTownTable = 0xDAA8, NativePersonTable = 0x148,
    NativeUnitTable = 0x7DF60, NativeCorpView = 0x1A15FE8, NativeSceneView = 0x1A23D70,
    NativeCityView = 0x1A15FC8, NativeDisplayPool = 0x201C340,
    NativeInvalidation = 0x1A37F08, NativeTerritoryManager = 0x1A37F10,
    NativeTerritoryTextureDirty = 0x30B20, NativeAllocationFailure = 0x18EA938
};

static const uint8_t *pointer(const uint8_t *address, uint32_t offset)
{
    return *(const uint8_t * const *)(address + offset);
}

static uint16_t word(const uint8_t *address, uint32_t offset)
{
    return (uint16_t)(address[offset] | (address[offset + 1] << 8));
}

static uint32_t number(const uint8_t *address, uint32_t offset)
{
    return word(address, offset) | ((uint32_t)word(address, offset + 2) << 16);
}

static const uint8_t *slot(const LegionHost *host, uint32_t table, uint16_t id)
{
    return pointer(host->root, table + 8u * id);
}

static uint16_t slotOf(uint64_t id)
{
    return (uint16_t)(id >> 32);
}

static int current(void *context)
{
    LegionHost *host = context;
    return host && !host->blocked && host->evidence.exclusive(host->evidence.context) &&
        (!host->evidence.identity || host->evidence.identity->loadEpoch == host->identityEpoch) &&
        pointer(host->image, NativeRoot) == host->root &&
        slot(host, NativeCalendar, 0) == host->calendar &&
        number(host->calendar, 0x454) == host->nativeTurn;
}

static uint32_t generation(void *context, enum LegionObjectKind kind, uint16_t id)
{
    LegionHost *host = context;
    if (!id || !current(host)) return 0;

    uint32_t table;
    switch (kind)
    {
    case LegionForceObject:
        if (id >= LEGION_NATIVE_SLOTS) return 0;
        table = NativeForceTable;
        break;
    case LegionCorpsObject:
        if (id >= LEGION_NATIVE_SLOTS) return 0;
        table = NativeCorpsTable;
        break;
    case LegionTownObject:
        if (id > LEGION_WORLD_TOWNS) return 0;
        table = NativeTownTable;
        break;
    case LegionPersonObject:
        if (id > 6000) return 0;
        table = NativePersonTable;
        break;
    case LegionUnitObject:
        if (id > LEGION_WORLD_UNITS) return 0;
        table = NativeUnitTable;
        break;
    default:
        return 0;
    }
    const uint8_t *object = slot(host, table, id);
    if (!object) return 0;
    return host->evidence.identity ?
        LegionIdentityGeneration(host->evidence.identity, host->identityEpoch, kind, id) :
        host->evidence.generation(host->evidence.context, kind, id, object);
}

static int townAllowsCapital(void *context, uint16_t id)
{
    LegionHost *host = context;
    if (!id || id > LEGION_WORLD_TOWNS || !current(host)) return 0;
    const uint8_t *town = slot(host, NativeTownTable, id);
    if (!town || pointer(town, 0) != host->image + 0x129FD10 || word(town, 0x4E) != id) return 0;
    /* CCityData validity also requires the corresponding city building. */
    int (*isValidCity)(const uint8_t *) = (int (*)(const uint8_t *))(host->image + 0x210FC0);
    return isValidCity(town);
}

static int forceFacts(void *context, uint16_t id, LegionNativeForceFacts *facts)
{
    LegionHost *host = context;
    if (!facts || !id || id >= LEGION_NATIVE_SLOTS || !current(host)) return 0;
    const uint8_t *force = slot(host, NativeForceTable, id);
    if (!force || pointer(force, 0) != host->image + 0x129FE58) return 0;
    uint16_t ruler = word(force, 0x10);
    if (!ruler || ruler > 6000) return 0;
    const uint8_t *person = slot(host, NativePersonTable, ruler);
    if (!person || pointer(person, 0) != host->image + 0x12A00D0 ||
        word(person, 0x10) != ruler || person[0x11E] != 1) return 0;
    uint16_t home = word(person, 0x11A);
    if (!home || home > 61) return 0;
    /* The game's own player headquarters resolver (396CB0) goes from the ruler's
       foothold to its parent city. The same lookup also handles a ruler at a gate. */
    const uint8_t *(*foothold)(const uint8_t *, int) =
        (const uint8_t *(*)(const uint8_t *, int))(host->image + 0x2EFDC0);
    const uint8_t *(*parentCity)(const uint8_t *) =
        (const uint8_t *(*)(const uint8_t *))(host->image + 0x208820);
    const uint8_t *base = foothold(host->root, home);
    if (!base || word(base, 0x4E) != home) return 0;
    const uint8_t *town = parentCity(base);
    if (!town || pointer(town, 0) != host->image + 0x129FD10) return 0;
    uint16_t capital = word(town, 0x4E);
    if (!townAllowsCapital(host, capital)) return 0;
    if (slot(host, NativeTownTable, capital) != town) return 0;
    uint8_t division = town[0x30];
    if (!division || division >= LEGION_NATIVE_SLOTS ||
        slot(host, NativeCorpsTable, division)[0x10] != id) return 0;
    int changed = host->evidence.identity ?
        LegionIdentityNativeChange(host->evidence.identity, host->identityEpoch, id, host->nativeTurn) :
        host->evidence.nativeChange(host->evidence.context, id);
    if (changed < 0) return 0;
    *facts = (LegionNativeForceFacts){ capital, changed != 0 };
    return 1;
}

int LegionReadNativeUnitTarget(const uint8_t *record, LegionNativeUnitTarget *target)
{
    if (!record || !target || !record[0x10] || record[0x37] > 17) return 0;
    *target = (LegionNativeUnitTarget){ record[0x37], record[0x38], word(record, 0x3A) };
    return 1;
}

static int unitOrders(void *context, uint16_t id, uint16_t *town, uint16_t *unit, uint16_t *owner)
{
    LegionHost *host = context;
    if (!id || id > LEGION_WORLD_UNITS || !current(host)) return 0;
    const uint8_t *record = slot(host, NativeUnitTable, id);
    if (!record || pointer(record, 0) != host->image + 0x123E288) return 0;
    LegionNativeUnitTarget target;
    if (!LegionReadNativeUnitTarget(record, &target)) return 0;

    /* The primary order uses type 5 for cities and type 27 for unit slots.
       A stale target remains a cancellation prerequisite, even on unaffected teams. */
    *town = target.type == 5 ? target.target : 0;
    *unit = target.type == 27 ? target.target : 0;
    *owner = 0;
    return *town <= LEGION_WORLD_TOWNS && *unit <= LEGION_WORLD_UNITS;
}

static enum LegionRouteDistance returnDistance(void *context, uint16_t id,
    uint16_t destination, uint16_t force, uint32_t *distance)
{
    LegionHost *host = context;
    if (!distance || !id || id > 6000 || !force || force >= LEGION_NATIVE_SLOTS ||
        !destination || destination > LEGION_WORLD_TOWNS || !current(host))
        return LegionDistanceUnknown;
    const uint8_t *person = slot(host, NativePersonTable, id);
    const uint8_t *town = slot(host, NativeTownTable, destination);
    if (!person || pointer(person, 0) != host->image + 0x12A00D0 ||
        word(person, 0x10) != id || person[0x11E] < 1 || person[0x11E] > 4 ||
        !town || pointer(town, 0) != host->image + 0x129FD10 ||
        word(town, 0x4E) != destination) return LegionDistanceUnknown;
    if (!townAllowsCapital(host, destination)) return LegionDestinationUnreachable;
    int (*townCell)(const uint8_t *) = (int (*)(const uint8_t *))(host->image + 0x20AD00);
    int end = townCell(town);
    if (end < 0 || end >= 48400) return LegionDestinationUnreachable;

    const LegionWorld *world = host->foundation.world;
    uint16_t unitId = 0;
    for (uint32_t i = 0; i < world->unitCount; ++i)
    {
        if (slotOf(world->units[i].general) != id) continue;
        unitId = slotOf(world->units[i].id);
        break;
    }
    int start;
    if (unitId)
    {
        const uint8_t *unit = slot(host, NativeUnitTable, unitId);
        if (!unit || pointer(unit, 0) != host->image + 0x123E288 ||
            !unit[0x10] || word(unit, 0x12) != id || word(person, 0x11C) != unitId + 61u)
            return LegionDistanceUnknown;
        start = word(unit, 0x2A);
    }
    else
    {
        /* 2AA020 uses this same personnel-position query for direct relocation. */
        if (!slot(host, 0x85128, 0)) return LegionDistanceUnknown;
        const uint8_t *(*personCell)(const uint8_t *) =
            (const uint8_t *(*)(const uint8_t *))(host->image + 0x20AB40);
        int (*cellIndex)(const uint8_t *) = (int (*)(const uint8_t *))(host->image + 0x20B1D0);
        const uint8_t *cell = personCell(person);
        if (!cell) return LegionDistanceUnknown;
        start = cellIndex(cell);
        if (start < 0 || start >= 48400 || cell != slot(host, 0xDFE0, (uint16_t)start))
            return LegionDistanceUnknown;
    }
    if (start != end) return LegionDistanceUnknown;
    *distance = 0;
    return current(host) ? LegionDestinationReachable : LegionDistanceUnknown;
}

static uint32_t reserveGeneration(void *context, uint16_t id)
{
    LegionHost *host = context;
    if (!current(host) || !LegionOrdinaryForceSlot(id)) return 0;
    const uint8_t *force = slot(host, NativeForceTable, id);
    if (!force || word(force, 0x10)) return 0;
    return host->evidence.identity ?
        LegionIdentityNextForce(host->evidence.identity, host->identityEpoch, id) :
        host->evidence.reserveForceGeneration(host->evidence.context, id, force);
}

static int newForce(void *context, uint16_t commander, uint16_t *slotId, uint32_t *generationId)
{
    LegionHost *host = context;
    return LegionFoundationNewForce(&host->foundation, commander, slotId, generationId);
}

static int paletteExclusive(void *context, const uint8_t *manager)
{
    LegionHost *host = context;
    return current(host) && host->evidence.paletteExclusive &&
        host->evidence.paletteExclusive(host->evidence.context, manager);
}

static int invalidationReady(const LegionHost *host)
{
    return host->invalidation && pointer(host->image, NativeInvalidation) == host->invalidation;
}

enum LegionDisplayState LegionHostInspectDisplay(const uint8_t *image)
{
    if (!image) return LegionDisplayUnverified;
    const uint8_t *display = pointer(image, NativeCorpView);
    if (!display) return LegionDisplayInactive;
    const uint8_t *scene = pointer(image, NativeSceneView);
    const uint8_t *vtable = pointer(display, 0);
    if (!scene || !vtable || pointer(vtable, 0x140) != image + 0x19F570 ||
        pointer(vtable, 0x148) != image + 0x19FCE0) return LegionDisplayUnverified;
    if (pointer(scene, 0x210)) return LegionDisplayForceRegistrationRequired;

    /* 194CA0 has no shared writes if its native display list is empty, even
       when the list handle itself has already been allocated. */
    const uint8_t *handle = pointer(display, 0x90);
    if (!handle) return LegionDisplayInactive;
    LegionNativeActivityList list;
    if (!LegionReadNativeActivityList(image + NativeDisplayPool, handle, &list))
        return LegionDisplayUnverified;
    return pointer(list.head, 0) || pointer(list.tail, 0) ||
        number(list.count, 0) || number(list.count, 4) ?
        LegionDisplayCityRefreshRequired : LegionDisplayInactive;
}

static int noDisplayObservers(const LegionHost *host)
{
    return LegionHostInspectDisplay(host->image) == LegionDisplayInactive;
}

static int displayList(LegionHost *host, int capture, int committed)
{
    if (!current(host) || pointer(host->image, NativeCorpView) != host->display ||
        pointer(host->image, NativeSceneView) != host->displayScene ||
        pointer(host->displayScene, 0x210) != host->displayParent ||
        pointer(host->image, NativeCityView) != host->displayCity ||
        LegionHostInspectDisplay(host->image) != LegionDisplayForceRegistrationRequired) return 0;
    const uint8_t *pool = host->image + NativeDisplayPool;
    const uint8_t *handle = pointer(host->display, 0x90);
    if (!handle || number(handle, 0) != host->displayKey ||
        host->displayKey >= number(pool, 0x40)) return 0;
    LegionNativeActivityList list;
    if (!LegionReadNativeActivityList(pool, handle, &list)) return 0;
    uint32_t count = number(list.count, 0);
    if (number(list.count, 4) || count >= LEGION_NATIVE_SLOTS) return 0;
    if (capture) host->displayCount = count;
    if (count != host->displayCount + (uint32_t)committed) return 0;
    const uint8_t *node = pointer(list.head, 0), *previous = 0;
    uint64_t seen = 0;
    for (uint32_t i = 0; i < count; ++i)
    {
        if (!node || pointer(node, 0x10) != previous) return 0;
        const uint8_t *entry = pointer(node, 0);
        if (!entry || pointer(entry, 0) != host->image + 0x1296468) return 0;
        const uint8_t *force = pointer(entry, 0x1E0);
        uint16_t id = 1;
        while (id < LEGION_NATIVE_SLOTS && slot(host, NativeForceTable, id) != force) ++id;
        if (!force || id >= LEGION_NATIVE_SLOTS || !word(force, 0x10) ||
            (seen & (UINT64_C(1) << id))) return 0;
        seen |= UINT64_C(1) << id;
        if (i == host->displayCount)
        {
            if (force != host->foundation.force) return 0;
        }
        else if (force == host->foundation.force) return 0;
        else if (capture)
        {
            host->displayNodes[i] = node;
            host->displayEntries[i] = entry;
        }
        else if (host->displayNodes[i] != node || host->displayEntries[i] != entry) return 0;
        previous = node;
        node = pointer(node, 8);
    }
    return !node && previous == pointer(list.tail, 0);
}

static int stageDisplay(LegionHost *host)
{
    enum LegionDisplayState display = LegionHostInspectDisplay(host->image);
    host->displayActive = display == LegionDisplayForceRegistrationRequired;
    if (!host->displayActive) return display == LegionDisplayInactive;
    host->display = pointer(host->image, NativeCorpView);
    host->displayScene = pointer(host->image, NativeSceneView);
    host->displayParent = pointer(host->displayScene, 0x210);
    host->displayCity = pointer(host->image, NativeCityView);
    if (host->displayCity && pointer(host->displayCity, 0) != host->image + 0x1297EB0)
        return 0;
    const uint8_t *handle = pointer(host->display, 0x90);
    if (!handle) return 0;
    host->displayKey = number(handle, 0);
    /* Count the explicitly identified registrations: world activity, renderer
       list at 77B835 and diplomacy list at 19F636. This does not reserve nodes. */
    const uint8_t *node = pointer(host->image, NativeDisplayPool + 0x20);
    const uint8_t *previous[3];
    for (uint32_t i = 0; i < sizeof previous / sizeof previous[0]; ++i)
    {
        if (!node) return 0;
        for (uint32_t j = 0; j < i; ++j)
            if (previous[j] == node) return 0;
        previous[i] = node;
        node = pointer(node, 8);
    }
    return displayList(host, 1, 0);
}

static int publishDisplay(LegionHost *host)
{
    if (!displayList(host, 0, 0) || !invalidationReady(host)) return 0;
    void (*refreshCities)(const uint8_t *) =
        (void (*)(const uint8_t *))(host->image + 0x194CA0);
    void (*registerForce)(const uint8_t *, const uint8_t *) =
        (void (*)(const uint8_t *, const uint8_t *))(host->image + 0x19F570);
    void (*invalidate)(uint8_t *) = (void (*)(uint8_t *))(host->image + 0x16FC60);
    if (host->displayCity) refreshCities(host->displayCity);
    if (!displayList(host, 0, 0)) return 0;
    registerForce(host->display, host->foundation.force);
    if (!displayList(host, 0, 1) || !number(host->display, 0x98) || !invalidationReady(host))
        return 0;
    invalidate(host->invalidation);
    return current(host) && invalidationReady(host) &&
        !number(host->invalidation, 0x14) && !number(host->invalidation, 0x18) &&
        !number(host->invalidation, 0x1C) && !number(host->invalidation, 0x20) &&
        number(host->invalidation, 0x24) == 1;
}

static int canRebase(const LegionHost *host, const LegionPerson *old, const LegionPerson *next)
{
    if (old->town == next->town && (!next->nativeHome || old->nativeHome == next->nativeHome))
        return 1;
    const uint8_t *person = slot(host, NativePersonTable, slotOf(old->id));
    uint16_t home = old->nativeHome ? old->nativeHome : slotOf(old->town);
    if (!old->town || !next->town || (person[0x196] & 1) ||
        word(person, 0x11A) != home) return 0;
    if (old->unit)
        return word(person, 0x11C) == slotOf(old->unit) + 61u && old->unit == next->unit;

    /* A rebase of a resident must not remove or duplicate a native movement
       registration. 208A30 searches the native position-index lists for this ID. */
    const uint8_t *(*pendingPosition)(const uint8_t *) =
        (const uint8_t *(*)(const uint8_t *))(host->image + 0x208A30);
    return word(person, 0x11C) == home && slot(host, 0x85128, 0) &&
        !pendingPosition(person);
}

static int groupOfficerFollows(const LegionHost *host, uint16_t officer,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    if (!officer || officer > 6000) return 0;
    const LegionWorld *world = host->foundation.world;
    for (uint32_t i = 0; i < world->personCount; ++i)
    {
        const LegionPerson *before = &world->people[i], *after = &world->plannedPeople[i];
        if (slotOf(before->id) != officer) continue;
        return before->active && after->active && before->force == old->force &&
            before->corps == old->corps && after->force == next->force && after->corps == next->corps;
    }
    return 0;
}

/* Read the existing native registration without invoking the engine's
   lookup-or-insert path. A0 holds Troops; B0 holds individual units. */
static const uint8_t *registeredAi(const uint8_t *manager, uint32_t tree, const uint8_t *object)
{
    if (!manager || !object || !number(manager, tree + 8) ||
        number(manager, tree + 8) > LEGION_WORLD_UNITS || number(manager, tree + 12)) return 0;
    const uint8_t *sentinel = pointer(manager, tree);
    if (!sentinel || sentinel[0x19] != 1) return 0;
    const uint8_t *parent = sentinel;
    const uint8_t *node = pointer(sentinel, 8);
    uintptr_t minimum = 0, maximum = UINTPTR_MAX, key = (uintptr_t)object;
    for (uint32_t depth = 0; depth < 20 && node && node != sentinel; ++depth)
    {
        if (node[0x19] || pointer(node, 8) != parent) return 0;
        uintptr_t entry = (uintptr_t)pointer(node, 0x20);
        if (entry <= minimum || entry >= maximum) return 0;
        if (entry == key) return pointer(node, 0x28);
        parent = node;
        if (key < entry)
        {
            maximum = entry;
            node = pointer(node, 0);
        }
        else
        {
            minimum = entry;
            node = pointer(node, 0x10);
        }
    }
    return 0;
}

static int keepsCity(const LegionWorld *world, uint16_t city,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    for (uint32_t i = 0; i < world->townCount; ++i)
        if (slotOf(world->towns[i].id) == city)
            return world->towns[i].force == old->force && world->plannedTowns[i].force == next->force;
    return 0;
}

static int keepsCell(const LegionHost *host, uint16_t id,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    if (id == 48400) return 1;
    if (id > 48400) return 0;
    const LegionWorld *world = host->foundation.world;
    const uint8_t *base = slot(host, 0xDFE0, 0);
    const uint8_t *cell = slot(host, 0xDFE0, id);
    if (!base || !cell || cell != base + 0x20u * id) return 0;
    uint8_t owner = cell[0x14];
    if (!owner) return 1;
    uint16_t from = slotOf(old->force), to = slotOf(next->force);
    if (owner == from)
    {
        uint16_t region = word(cell, 0x12);
        if (!region) return from == to;
        const uint8_t *area = region <= 500 ? slot(host, 0x6C860, region) : 0;
        if (!area || pointer(area, 0) != host->image + 0x129FF98) return 0;
        uint8_t city = area[0x35];
        for (uint32_t i = 0; i < world->townCount; ++i)
        {
            if (slotOf(world->towns[i].id) != city) continue;
            uint64_t force = world->towns[i].force == old->force ? world->plannedTowns[i].force : old->force;
            return force == next->force;
        }
        return from == to;
    }

    /* Movement into third-party ground can keep its coordinates only when
       there was no bilateral treaty to lose. The new force starts unallied. */
    return owner < LEGION_NATIVE_SLOTS && from && from < LEGION_NATIVE_SLOTS && owner != to &&
        world->forceIds[owner] && (from == to ||
            (!world->forces[from][0xEA + owner] && !world->forces[owner][0xEA + from]));
}

static int plainMoveAcrossNewBorder(const LegionHost *host, uint16_t id,
    const LegionFieldUnit *old, const LegionFieldUnit *next, int requireClear)
{
    if (id >= 48400 || old->force == next->force || !LegionOrdinaryForceSlot(slotOf(old->force))) return 0;
    const LegionWorld *world = host->foundation.world;
    const uint8_t *base = slot(host, 0xDFE0, 0), *cell = slot(host, 0xDFE0, id);
    if (!base || cell != base + 0x20u * id || cell[0x14] != slotOf(old->force) ||
        word(cell, 0x1A)) return 0;
    const uint8_t *unit = world->nativeUnits[slotOf(old->id)];
    if (!unit || unit[0x10] != 1 || unit[0x37] != 1 || unit[0x38] != 9 ||
        unit[0x140] || unit[0x3C] != 0xFF || old->targetUnit || old->targetTown || old->taskOwner)
        return 0;
    uint16_t region = word(cell, 0x12);
    const uint8_t *area = region && region <= 500 ? slot(host, 0x6C860, region) : 0;
    if (!area || pointer(area, 0) != host->image + 0x129FF98) return 0;
    uint8_t city = area[0x35];
    if (!city || city > LEGION_WORLD_TOWNS || city == world->forceCapital[slotOf(old->force)]) return 0;
    if (requireClear)
    {
        uint16_t recorded = word(cell, 0x1C);
        if (recorded > LEGION_WORLD_UNITS) return 0;
        for (unsigned i = 0; i < world->unitCount; ++i)
        {
            uint16_t occupant = slotOf(world->units[i].id);
            if (word(world->nativeUnits[occupant], 0x2A) != id) continue;
            if (world->plannedUnits[i].force != next->force) return 0;
            if (occupant == recorded) recorded = 0;
        }
        if (recorded) return 0;
    }
    for (unsigned i = 0; i < world->townCount; ++i)
        if (slotOf(world->towns[i].id) == city)
            return world->towns[i].force == old->force && world->plannedTowns[i].force == old->force;
    return 0;
}

static int keepsMoveCell(const LegionHost *host, uint16_t id,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    return keepsCell(host, id, old, next) || plainMoveAcrossNewBorder(host, id, old, next, 1);
}

static int groupStable(const LegionHost *host, uint16_t id,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    if (!id || id > LEGION_WORLD_UNITS) return 0;
    const uint8_t *record = slot(host, 0x7F000, id);
    const uint8_t *base = slot(host, 0x7F000, 0);
    if (!record || !base || record != base + 0x40u * id || record[0x38]) return 0;
    const LegionWorld *world = host->foundation.world;
    uint16_t officer = word(record, 0x10);
    if (!groupOfficerFollows(host, word(record, 0x2C), old, next) ||
        (officer && !groupOfficerFollows(host, officer, old, next))) return 0;
    for (uint32_t i = 0; i < world->unitCount; ++i)
    {
        const LegionFieldUnit *member = &world->units[i], *planned = &world->plannedUnits[i];
        const uint8_t *unit = slot(host, NativeUnitTable, slotOf(member->id));
        if (word(unit, 0x58) != id) continue;
        if (member->force != old->force || member->corps != old->corps ||
            planned->force != next->force || planned->corps != next->corps) return 0;
    }
    const uint8_t *manager = pointer(host->image, 0x1A1E6A0);
    const uint8_t *policy = registeredAi(manager, 0xA0, record);
    /* The native group-policy factory A27350 installs this table at A2737E. */
    return policy && pointer(policy, 0) == host->image + 0x1563B38;
}

static int keepsHostileUnitTarget(const LegionHost *host,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    if (!old->targetUnit || old->targetUnit != next->targetUnit || old->targetTown ||
        old->taskOwner || next->taskOwner) return 0;
    const LegionWorld *world = host->foundation.world;
    const uint8_t *unit = world->nativeUnits[slotOf(old->id)];
    LegionNativeUnitTarget order;
    if (!LegionReadNativeUnitTarget(unit, &order) || order.action != 7 ||
        order.type != 27 || order.target != slotOf(old->targetUnit)) return 0;
    /* 2863B0 gives the secondary target precedence. A duplicate points to
       the same unit and preserves the same action; a different one does not. */
    if (unit[0x3C] != 0xFF && (unit[0x3C] != 27 || word(unit, 0x3E) != order.target))
        return 0;
    for (unsigned i = 0; i < world->unitCount; ++i)
    {
        const LegionFieldUnit *target = &world->units[i];
        if (target->id != old->targetUnit) continue;
        uint16_t from = slotOf(old->force), enemy = slotOf(target->force);
        if (!from || from >= LEGION_NATIVE_SLOTS || !enemy || enemy >= LEGION_NATIVE_SLOTS ||
            target->force == old->force || target->force == next->force ||
            target->force != world->plannedUnits[i].force || target->corps != world->plannedUnits[i].corps)
            return 0;
        const uint8_t *object = world->nativeUnits[order.target];
        return world->forceIds[enemy] == target->force && object &&
            slot(host, NativeUnitTable, order.target) == object && object[0x10] &&
            word(object, 0x12) == slotOf(target->general) && word(object, 0x2A) < 48400 &&
            !world->forces[from][0xEA + enemy] && !world->forces[enemy][0xEA + from];
    }
    return 0;
}

static int canKeepGroup(const LegionHost *host, uint16_t id,
    const LegionFieldUnit *old, const LegionFieldUnit *next)
{
    if (!groupStable(host, id, old, next)) return 0;
    const uint8_t *record = slot(host, 0x7F000, id);
    const LegionWorld *world = host->foundation.world;
    uint16_t mode = word(record, 0x14), anchor = word(record, 0x16);
    if (mode == 1)
    {
        /* These two intercept variants use an unambiguous individual target.
           The 1/18 variant must also hold that same target in the override. */
        if ((anchor != 7 && anchor != 18) || !keepsHostileUnitTarget(host, old, next)) return 0;
        for (uint32_t i = 0; i < world->unitCount; ++i)
        {
            const LegionFieldUnit *member = &world->units[i];
            const uint8_t *unit = world->nativeUnits[slotOf(member->id)];
            if (word(unit, 0x58) != id) continue;
            if (member->targetUnit != old->targetUnit || !keepsHostileUnitTarget(host, member, &world->plannedUnits[i]) ||
                (anchor == 18 && unit[0x3C] != 27))
                return 0;
        }
        for (uint32_t offset = 0x18; offset < 0x2C; offset += 2)
            if (word(record, offset) != 48400) return 0;
        return 1;
    }
    if (mode == 12)
    {
        /* Native A8B4B/3EB114 dispatch this mode only for type-2 armies.
           They can retain an exact whole-group return to a city that stays friendly. */
        if (!keepsCity(world, anchor, old, next)) return 0;
        for (uint32_t i = 0; i < world->unitCount; ++i)
        {
            const uint8_t *unit = slot(host, NativeUnitTable, slotOf(world->units[i].id));
            if (word(unit, 0x58) != id) continue;
            LegionNativeUnitTarget target;
            if (unit[0x10] != 2 || !LegionReadNativeUnitTarget(unit, &target) ||
                target.action != 2 || target.type != 5 || target.target != anchor) return 0;
        }
        for (uint32_t offset = 0x18; offset < 0x2C; offset += 2)
            if (word(record, offset) != 48400) return 0;
        return 1;
    }
    switch (mode)
    {
    case 0:
        if (anchor && anchor != 48400)
        {
            LegionNativeUnitTarget target;
            const uint8_t *unit = slot(host, NativeUnitTable, slotOf(old->id));
            if (!LegionReadNativeUnitTarget(unit, &target) || target.type != 5 ||
                (target.action != 2 && target.action != 11) || target.target != anchor ||
                !keepsCity(world, anchor, old, next)) return 0;
        }
        break;
    case 13:
        if (!keepsMoveCell(host, anchor, old, next)) return 0;
        break;
    case 14:
        if (!keepsCell(host, anchor, old, next)) return 0;
        break;
    case 17:
        if (!keepsCity(world, anchor, old, next)) return 0;
        break;
    default:
        return 0;
    }
    for (uint32_t offset = 0x18; offset < 0x2C; offset += 2)
    {
        uint16_t point = word(record, offset);
        if ((mode == 0 && point != 48400) ||
            !(mode == 13 ? keepsMoveCell(host, point, old, next) : keepsCell(host, point, old, next)))
            return 0;
    }

    return 1;
}

static int canRebuildNextCell(const LegionHost *host, const uint8_t *unit,
    const LegionFieldUnit *old, const LegionNativeUnitTarget *target)
{
    if (target->type != 5 || (target->action != 2 && target->action != 11)) return 0;
    for (unsigned offset = 0x2C; offset <= 0x34; offset += 2)
        if (word(unit, offset) != 48400) return 0;
    uint16_t next = word(unit, 0x48);
    if (next >= 48400) return 0;
    const uint8_t *base = slot(host, 0xDFE0, 0);
    const uint8_t *cell = slot(host, 0xDFE0, next);
    if (!base || !cell || cell != base + 0x20u * next || cell[0x14] != slotOf(old->force)) return 0;
    uint16_t region = word(cell, 0x12);
    const uint8_t *area = region && region <= 500 ? slot(host, 0x6C860, region) : 0;
    return area && pointer(area, 0) == host->image + 0x129FF98;
}

static enum LegionSplitFailureDetail keptOrderProblem(const LegionHost *host,
    const LegionFieldUnit *old, const LegionFieldUnit *next, int *resetNextCell)
{
    if (old->force == next->force && old->corps == next->corps) return 0;
    const uint8_t *unit = slot(host, NativeUnitTable, slotOf(old->id));
    uint16_t group = word(unit, 0x58);
    if (group && !canKeepGroup(host, group, old, next)) return LegionOrderGroup;
    if (unit[0x140] || (unit[0x3C] != 0xFF && !keepsHostileUnitTarget(host, old, next)))
        return LegionOrderBusy;
    if ((old->targetTown || old->targetUnit) && !next->targetTown && !next->targetUnit && !next->taskOwner)
    {
        /* An idle group's member can drop a stale command; an active group
           can issue it again, so its dependent members must remain intact. */
        const uint8_t *record = group ? slot(host, 0x7F000, group) : 0;
        return !record || !word(record, 0x14) ? 0 : LegionOrderGroupReturn;
    }
    LegionNativeUnitTarget target;
    if (!LegionReadNativeUnitTarget(unit, &target)) return LegionOrderTarget;
    int simpleMove = target.action == 1 && target.type == 9 &&
        (!group || word(slot(host, 0x7F000, group), 0x14) == 13);
    for (uint32_t offset = 0x2C; offset <= 0x34; offset += 2)
    {
        uint16_t point = word(unit, offset);
        if (!(simpleMove ? keepsMoveCell(host, point, old, next) : keepsCell(host, point, old, next)))
            return LegionOrderWaypoint;
    }
    if (!keepsCell(host, word(unit, 0x48), old, next))
    {
        if (!canRebuildNextCell(host, unit, old, &target) &&
            !(simpleMove && plainMoveAcrossNewBorder(host, word(unit, 0x48), old, next, 0)))
            return LegionOrderNextCell;
        *resetNextCell = 1;
    }
    if (target.action == 13 && target.type == 9)
        return target.target == word(unit, 0x2A) ? 0 : LegionOrderTarget;
    if ((target.action == 2 || target.action == 11) && target.type == 5)
        return keepsCity(host->foundation.world, target.target, old, next) ? 0 : LegionOrderTarget;
    if (target.action == 7 && target.type == 27)
        return keepsHostileUnitTarget(host, old, next) ? 0 : LegionOrderTarget;
    return target.action == 1 && target.type == 9 &&
        (simpleMove ? keepsMoveCell(host, target.target, old, next) : keepsCell(host, target.target, old, next)) ?
        0 : LegionOrderTarget;
}

static int foundingSupport(const LegionSplitInput *split, uint64_t person)
{
    for (unsigned i = 0; i < split->supportCount; ++i)
        if (split->support[i] == person) return 1;
    return 0;
}

static LegionPerson *foundingOfficer(LegionWorld *world, uint64_t id)
{
    for (unsigned i = 0; i < world->personCount; ++i)
        if (world->plannedPeople[i].id == id) return &world->plannedPeople[i];
    return 0;
}

static const LegionTown *foundingTown(LegionWorld *world, uint64_t id)
{
    for (unsigned i = 0; i < world->townCount; ++i)
        if (world->plannedTowns[i].id == id) return &world->plannedTowns[i];
    return 0;
}

static uint64_t foundingDestination(LegionHost *host, const LegionPerson *person,
    uint64_t force, uint64_t capital)
{
    LegionWorld *world = host->foundation.world;
    uint64_t best = 0;
    uint32_t bestDistance = UINT32_MAX;
    int fallback = 0;
    for (unsigned i = 0; i < world->townCount; ++i)
    {
        const LegionTown *town = &world->plannedTowns[i];
        if (town->force != force || !town->capitalAllowed) continue;
        uint32_t distance = 0;
        enum LegionRouteDistance result = returnDistance(host, slotOf(person->id),
            slotOf(town->id), slotOf(force), &distance);
        if (town->id == capital && result != LegionDestinationUnreachable) fallback = 1;
        if (result == LegionDestinationReachable && (!best || distance < bestDistance ||
            (distance == bestDistance && slotOf(town->id) < slotOf(best))))
        {
            best = town->id;
            bestDistance = distance;
        }
    }
    return best ? best : (fallback ? capital : 0);
}

static uint16_t foundingActualCity(const LegionHost *host, const LegionSplitInput *split,
    const uint8_t *leader)
{
    uint16_t position = word(leader, 0x11C);
    if (position <= LEGION_WORLD_TOWNS) return position;
    /* 20F2A0 decodes 562..1061 as a region, distinct from a unit slot.
       Preserve this placement only when its native city and region transfer together. */
    if (position < 562 || position > 1061) return 0;
    uint16_t region = position - 561;
    const uint8_t *record = slot(host, 0x6C860, region);
    if (!record || pointer(record, 0) != host->image + 0x129FF98) return 0;
    uint16_t center = word(record, 0x3A);
    uint8_t city = record[0x35];
    if (!city || city > LEGION_WORLD_TOWNS || center >= 48400 || city != word(leader, 0x11A)) return 0;
    const uint8_t *cell = slot(host, 0xDFE0, center);
    const uint8_t *town = slot(host, NativeTownTable, city);
    if (!cell || word(cell, 0x12) != region || cell[0x14] != slotOf(split->force) ||
        !town || town[0x30] != slotOf(split->corps)) return 0;
    return city;
}

static int classifyFoundingCities(LegionHost *host, const LegionSplitInput *split, LegionSplitPlan *plan,
    uint64_t *transferred)
{
    LegionWorld *world = host->foundation.world;
    const uint8_t *leader = world->nativePeople[slotOf(split->commander)];
    const LegionTown *capital = 0;
    uint16_t site = foundingActualCity(host, split, leader);
    unsigned count = 0, remaining = 0;
    for (unsigned i = 0; i < split->townCount; ++i)
    {
        const LegionTown *old = &split->towns[i];
        LegionTown *next = &plan->towns[i];
        *next = *old;
        if (old->force != split->force) continue;
        if (old->corps != split->corps)
        {
            ++remaining;
            continue;
        }
        uint16_t id = slotOf(old->id);
        if (old->id == split->oldCapital || world->governorUnresolved[id]) return 0;
        next->force = split->newForce;
        *transferred |= UINT64_C(1) << id;
        ++count;
        if (old->capitalAllowed && (!capital || id == site ||
            (slotOf(capital->id) != site && (old->troops > capital->troops ||
                (old->troops == capital->troops && id < slotOf(capital->id)))))) capital = old;
    }
    if (count < 2 || !remaining || !capital) return 0;
    plan->capital = capital->id;
    return 1;
}

static int classifyFoundingPeople(LegionHost *host, const LegionSplitInput *split, LegionSplitPlan *plan)
{
    LegionWorld *world = host->foundation.world;
    unsigned supporters = 0;
    for (unsigned i = 0; i < split->personCount; ++i)
    {
        const LegionPerson *old = &split->people[i];
        LegionPerson *next = &plan->people[i];
        *next = *old;
        const LegionTown *home = foundingTown(world, old->town);
        int follows = foundingSupport(split, old->id);
        if (follows && (!old->active || old->force != split->force || old->corps != split->corps ||
            old->id == split->ruler)) return 0;
        if (old->force != split->force)
        {
            if (home && home->force == split->newForce && old->tiedToOldForce) return 0;
            continue;
        }
        if (!old->active)
        {
            if (old->corps == split->corps) return 0;
            continue;
        }
        if (follows)
        {
            ++supporters;
            next->force = split->newForce;
            if (old->id != split->commander) next->loyalty = 95;
        }
        else if (old->corps == split->corps) next->corps = split->oldDirectCorps;

        if (old->id == split->commander) next->town = plan->capital;
        else if (!home || home->force != next->force)
        {
            if (old->corps != split->corps && (!home || home->force != split->newForce)) continue;
            next->town = foundingDestination(host, old, next->force, follows ? plan->capital : split->oldCapital);
            if (!next->town) return 0;
        }
        if (old->town != next->town || old->id == split->commander)
            next->nativeHome = slotOf(next->town);
    }
    return supporters == split->supportCount && foundingSupport(split, split->commander);
}

static int classifyFoundingUnits(LegionHost *host, const LegionSplitInput *split, LegionSplitPlan *plan)
{
    LegionWorld *world = host->foundation.world;
    for (unsigned i = 0; i < split->unitCount; ++i)
    {
        const LegionFieldUnit *old = &split->units[i];
        LegionFieldUnit *next = &plan->units[i];
        *next = *old;
        LegionPerson *general = foundingOfficer(world, old->general);
        if (!general || general->unit != old->id) return 0;
        next->force = general->force;
        next->corps = general->corps;
    }
    for (unsigned i = 0; i < split->unitCount; ++i)
    {
        const LegionFieldUnit *old = &split->units[i];
        LegionFieldUnit *next = &plan->units[i];
        const LegionTown *target = foundingTown(world, old->targetTown);
        if (old->targetTown && !target) return 0;
        if (target && target->force != next->force && split->towns[target - plan->towns].force == old->force)
        {
            LegionNativeUnitTarget order;
            const LegionPerson *general = foundingOfficer(world, old->general);
            const LegionTown *home = foundingTown(world, general->town);
            if (!LegionReadNativeUnitTarget(world->nativeUnits[slotOf(old->id)], &order) ||
                order.type != 5 || (order.action != 2 && order.action != 11) ||
                order.target != slotOf(target->id) || !home || home->force != next->force) return 0;
            next->targetTown = home->id;
        }
        if (old->targetUnit)
        {
            unsigned j = 0;
            while (j < split->unitCount && plan->units[j].id != old->targetUnit) ++j;
            if (j == split->unitCount ||
                ((split->units[j].force == old->force) != (plan->units[j].force == next->force))) return 0;
        }
        if (old->force != next->force && (old->taskOwner ||
            (old->targetUnit && !keepsHostileUnitTarget(host, old, next)))) return 0;
    }
    return 1;
}

static int stageFoundingCities(LegionHost *host, const LegionSplitInput *split, LegionSplitPlan *plan)
{
    LegionWorld *world = host->foundation.world;
    LegionNativeJournal *journal = host->foundation.journal;
    for (unsigned i = 0; i < split->townCount; ++i)
    {
        const LegionTown *old = &split->towns[i];
        LegionTown *next = &plan->towns[i];
        if (next->force != split->newForce) continue;
        uint16_t id = slotOf(old->id);
        const uint8_t *town = world->nativeTowns[id];
        if (slot(host, NativeTownTable, id) != town || town[0x30] != slotOf(split->corps) ||
            word(town, 0x2E) != slotOf(old->governor) || number(town, 0x3C) != old->troops) return 0;
        LegionPerson *governor = foundingOfficer(world, old->governor);
        if (next->id == plan->capital) next->governor = split->commander;
        else if (!governor || governor->force != split->newForce || governor->town != next->id || governor->unit)
        {
            next->governor = 0;
            for (unsigned j = 0; j < split->personCount; ++j)
            {
                const LegionPerson *person = &plan->people[j];
                const uint8_t *native = world->nativePeople[slotOf(person->id)];
                if (person->force != split->newForce || person->id == split->commander ||
                    person->town != next->id || person->unit || native[0x11E] != 4 ||
                    word(native, 0x11A) != id || word(native, 0x11C) != id || (native[0x196] & 1)) continue;
                next->governor = person->id;
                break;
            }
        }
        for (unsigned b = 0x30; b <= 0x44; b += 4)
            if (!LegionStageNativeValue(journal, town + b, 4, number(town, b))) return 0;
        if (!LegionStageNativeValue(journal, town + 0x2E, 2, slotOf(next->governor))) return 0;
    }
    return 1;
}

static int stageFoundingPeople(LegionHost *host, const LegionSplitInput *split, const LegionSplitPlan *plan)
{
    LegionFoundation *f = &host->foundation;
    LegionWorld *world = f->world;
    uint16_t origin = slotOf(split->force);
    for (unsigned i = 0; i < split->personCount; ++i)
    {
        const LegionPerson *old = &split->people[i], *next = &plan->people[i];
        if (old->force != split->force || !old->active) continue;
        const uint8_t *person = world->nativePeople[slotOf(old->id)];
        const LegionTown *home = foundingTown(world, next->town);
        const LegionTown *oldHome = foundingTown(world, old->town);
        int governor = home && home->governor == next->id;
        int displaced = oldHome && split->towns[oldHome - plan->towns].governor == old->id &&
            oldHome->governor != next->id;
        uint8_t role = person[0x11E];
        if (old->id == split->commander) role = 1;
        else if (governor && role == 4) role = 3;
        else if (role == 3 && !governor && (displaced || old->town != next->town)) role = 4;
        if (old->force == next->force && old->corps == next->corps && old->town == next->town &&
            role == person[0x11E]) continue;
        world->failureObject = slotOf(old->id);
        if (!canRebase(host, old, next) || slot(host, NativePersonTable, slotOf(old->id)) != person ||
            word(person, 0x11A) != old->nativeHome || person[0x118] != slotOf(old->corps) ||
            (old->unit && word(person, 0x11C) != slotOf(old->unit) + 61u)) return 0;
        LegionFoundingPerson desired = { next->nativeHome, (uint8_t)slotOf(next->corps),
            role, (uint8_t)next->loyalty };
        if (!LegionPrepareFoundingPerson(&f->api, person, host->calendar,
                host->calendar[0x3A] != origin, &desired) ||
            !LegionJournalFoundingPerson(f->journal, person, &desired,
                !old->unit && desired.home != old->nativeHome)) return 0;
        if (next->force == split->newForce && word(world->forces[origin], 0x52) == slotOf(old->id) &&
            !LegionStageNativeValue(f->journal, world->forces[origin] + 0x52, 2, 0)) return 0;
    }
    return 1;
}

static int stageFoundingDiplomacy(LegionHost *host, uint16_t origin, uint16_t fresh)
{
    LegionFoundation *f = &host->foundation;
    for (unsigned i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        if (!f->world->forceIds[i]) continue;
        f->prepared[0x13 + i] = i == origin ? 0 : 50;
        const uint8_t *other = f->world->forces[i];
        if ((other[0xEA + fresh] & 0x80) || (f->force[0xEA + i] & 0x80) ||
            !LegionStageNativeValue(f->journal, other + 0x13 + fresh, 1, i == origin ? 0 : 50) ||
            !LegionStageNativeValue(f->journal, other + 0xEA + fresh, 1, 0)) return 0;
    }
    return 1;
}

static int stageFoundingOrders(LegionHost *host, const LegionSplitInput *split, const LegionSplitPlan *plan)
{
    LegionWorld *world = host->foundation.world;
    LegionNativeJournal *journal = host->foundation.journal;
    uint8_t seen[LEGION_WORLD_UNITS + 1] = { 0 };
    const uint8_t *manager = pointer(host->image, 0x1A1E6A0);
    const uint8_t *defaults = manager ? pointer(manager, 8) : 0;
    for (unsigned i = 0; i < split->unitCount; ++i)
    {
        const LegionFieldUnit *old = &split->units[i], *next = &plan->units[i];
        const uint8_t *unit = world->nativeUnits[slotOf(old->id)];
        uint16_t group = word(unit, 0x58);
        int moved = old->force != next->force || old->corps != next->corps;
        int redirected = old->targetTown != next->targetTown;
        int resetNextCell = 0;
        world->failureObject = slotOf(old->id);
        world->failureDetail = LegionOrderGroup;
        if (old->force != split->force && !redirected) continue;
        if (group > LEGION_WORLD_UNITS) return 0;
        const uint8_t *record = group ? slot(host, 0x7F000, group) : 0;
        host->splitGroupPolicy[i] = 0;
        if (moved || redirected)
        {
            const uint8_t *policy = defaults ? pointer(defaults, 0x40) : 0;
            world->failureDetail = LegionOrderUnitPolicy;
            if (!policy || registeredAi(manager, 0xB0, unit) != policy) return 0;
            if (!redirected)
            {
                world->failureDetail = (uint8_t)keptOrderProblem(host, old, next, &resetNextCell);
                if (world->failureDetail) return 0;
            }
            if (group)
            {
                world->failureDetail = LegionOrderGroup;
                if (!record || !groupStable(host, group, old, next)) return 0;
                host->splitGroupPolicy[i] = registeredAi(manager, 0xA0, record);
            }
        }
        if (redirected)
        {
            world->failureDetail = LegionOrderGroupReturn;
            uint16_t from = slotOf(old->targetTown), to = slotOf(next->targetTown);
            if (!LegionJournalFoundingReturn(journal, unit, from, to)) return 0;
            if (!group || seen[group]) continue;
            uint16_t mode = word(record, 0x14), anchor = word(record, 0x16);
            if (mode != 0 && mode != 12) return 0;
            for (unsigned route = 0x18; route < 0x2C; route += 2)
                if (word(record, route) != 48400) return 0;
            for (unsigned j = 0; j < split->unitCount; ++j)
            {
                const uint8_t *member = world->nativeUnits[slotOf(split->units[j].id)];
                if (word(member, 0x58) != group) continue;
                if (split->units[j].targetTown != old->targetTown ||
                    plan->units[j].targetTown != next->targetTown ||
                    (mode == 12 && (member[0x10] != 2 || member[0x37] != 2))) return 0;
            }
            if (mode || (anchor && anchor != 48400))
            {
                if (!LegionJournalFoundingReturnGroup(journal, record, from, to)) return 0;
                seen[group] = 1;
                continue;
            }
        }
        else
        {
            world->failureDetail = LegionOrderJournal;
            for (unsigned b = 0; b < 0x200; b += 4)
            {
                uint32_t value = number(unit, b);
                /* Native movement recomputes a cleared next-step cache before walking. */
                if (resetNextCell && b == 0x48) value = (value & UINT32_C(0xFFFF0000)) | 48400u;
                if (!LegionStageNativeValue(journal, unit + b, 4, value)) return 0;
            }
        }
        if (!group || seen[group]) continue;
        if (!record) return 0;
        for (unsigned b = 0; b < 0x40; b += 4)
            if (!LegionStageNativeValue(journal, record + b, 4, number(record, b))) return 0;
        seen[group] = 1;
    }
    world->failureDetail = 0;
    return 1;
}

static uint32_t refreshAfter(uint32_t i)
{
    return i == 4 ? 1u : 0u;
}

static volatile uint32_t *refreshField(const LegionHost *host, uint32_t i)
{
    return (volatile uint32_t *)(host->invalidation + 0x14 + 4 * i);
}

static int publish(void *context)
{
    LegionHost *host = context;
    if (host->displayActive) return displayList(host, 0, 0) && invalidationReady(host);
    if (!current(host) || !invalidationReady(host) || !noDisplayObservers(host)) return 0;
    for (uint32_t i = 0; i < 5; ++i)
    {
        if (!current(host) || *refreshField(host, i) != host->refreshBefore[i]) return 0;
        ++host->refreshWritten;
        *refreshField(host, i) = refreshAfter(i);
    }
    return 1;
}

static int withdraw(void *context)
{
    LegionHost *host = context;
    if (!current(host) || !invalidationReady(host)) return 0;
    int restored = 1;
    for (uint32_t i = host->refreshWritten; i-- > 0;)
    {
        if (*refreshField(host, i) != refreshAfter(i))
        {
            restored = 0;
            continue;
        }
        *refreshField(host, i) = host->refreshBefore[i];
    }
    return restored;
}

static int verify(void *context, int committed)
{
    LegionHost *host = context;
    if (!current(host) || !invalidationReady(host) ||
        !(host->displayActive ? displayList(host, 0, 0) : noDisplayObservers(host))) return 0;
    for (uint32_t i = 0; i < 5; ++i)
        if (*refreshField(host, i) != (committed && !host->displayActive ?
            refreshAfter(i) : host->refreshBefore[i])) return 0;

    const uint8_t *fresh = host->foundation.force;
    if (!committed) return !word(fresh, 0x10);
    const uint8_t *manager = pointer(host->image, 0x1A1E6A0);
    const uint8_t *defaults = manager ? pointer(manager, 8) : 0;
    const uint8_t *policy = defaults ? pointer(defaults, 0x30) : 0;
    if (!policy || host->foundation.api.lookupForceAi(manager, fresh) != policy) return 0;
    uint64_t previousManager[18] = { 0 };
    previousManager[0x80 / 8] = (uintptr_t)host->oldForceAiHead;
    previousManager[0x88 / 8] = host->oldForceAiCount;
    LegionWorld *world = host->foundation.world;
    for (unsigned i = 1; i < LEGION_NATIVE_SLOTS; ++i)
        if (world->forceIds[i] && host->foundation.api.lookupForceAi(manager, world->forces[i]) !=
            host->foundation.api.lookupForceAi((const uint8_t *)previousManager, world->forces[i])) return 0;
    const uint8_t *corps = slot(host, NativeCorpsTable, host->corps);
    const uint8_t *person = slot(host, NativePersonTable, host->commander);
    const uint8_t *(*direct)(const uint8_t *) =
        (const uint8_t *(*)(const uint8_t *))(host->image + 0x20BBB0);
    const uint8_t *original = slot(host, NativeForceTable, host->origin);
    const uint8_t *oldDirect = direct(original);
    if (!(word(fresh, 0x10) == host->commander && person[0x11E] == 1 &&
        word(person, 0x11A) == host->capital && direct(fresh) == corps && oldDirect != corps &&
        oldDirect && oldDirect[0x10] == host->origin && oldDirect[0x11] == 1 &&
        slot(host, NativeTownTable, host->capital)[0x30] == host->corps)) return 0;
    const uint8_t *(*unitForce)(const uint8_t *) =
        (const uint8_t *(*)(const uint8_t *))(host->image + 0x209F70);
    const uint8_t *(*unitCorps)(const uint8_t *) =
        (const uint8_t *(*)(const uint8_t *))(host->image + 0x209400);
    for (uint32_t i = 0; i < host->splitBefore->unitCount; ++i)
    {
        const LegionFieldUnit *old = &host->splitBefore->units[i], *next = &host->splitAfter->units[i];
        if (old->force == next->force && old->corps == next->corps) continue;
        const uint8_t *unit = slot(host, NativeUnitTable, slotOf(next->id));
        uint16_t group = word(unit, 0x58);
        /* The journal has already verified the committed map and exact unit/group
           bytes. Recheck the retained binding and actual unit identity here;
           the pre-ownership route validator must not read the new map as old. */
        if ((group && (!groupStable(host, group, old, next) ||
                registeredAi(pointer(host->image, 0x1A1E6A0), 0xA0, slot(host, 0x7F000, group)) !=
                    host->splitGroupPolicy[i])) ||
            unitForce(unit) != slot(host, NativeForceTable, slotOf(next->force)) ||
            unitCorps(unit) != slot(host, NativeCorpsTable, slotOf(next->corps))) return 0;
    }
    return 1;
}

static int prepareFoundingPublication(LegionHost *host, const LegionSplitInput *split,
    const LegionSplitPlan *plan)
{
    if (!current(host) || !stageDisplay(host)) return 0;
    const uint8_t *failure = pointer(host->image, NativeAllocationFailure);
    if (failure && (failure != host->image + 0xF08F00 ||
        failure[0] != 0x33 || failure[1] != 0xC0 || failure[2] != 0xC3)) return 0;
    host->invalidation = (uint8_t *)(uintptr_t)pointer(host->image, NativeInvalidation);
    if (!invalidationReady(host)) return 0;
    host->commander = slotOf(split->commander);
    host->capital = slotOf(plan->capital);
    host->origin = slotOf(split->force);
    host->corps = slotOf(split->corps);
    host->refreshWritten = 0;
    for (unsigned i = 0; i < 5; ++i) host->refreshBefore[i] = number(host->invalidation, 0x14 + 4 * i);
    return 1;
}

static int foundingPublicationCurrent(void *context)
{
    LegionHost *host = context;
    const uint8_t *manager = host->foundation.paletteManager;
    return current(host) && (!manager ||
        (pointer(host->image, 0x1A37F10) == manager && paletteExclusive(host, manager)));
}

static int stageNewNativeNation(LegionHost *host, const LegionSplitInput *split, LegionSplitPlan *plan,
    uint64_t transferred)
{
    LegionFoundation *f = &host->foundation;
    LegionWorld *world = f->world;
    LegionNativeJournal *journal = f->journal;
    uint16_t origin = slotOf(split->force), division = slotOf(split->corps), fresh = slotOf(split->newForce);
    world->failure = LegionSplitDisplay;
    if (!prepareFoundingPublication(host, split, plan)) return 0;
    world->failure = LegionSplitRegistration;
    if (!LegionPrepareFoundingForce(&f->api, f->force, slotOf(split->commander), f->prepared) ||
        !LegionStageFoundingPalette(f, journal) || !stageFoundingDiplomacy(host, origin, fresh)) return 0;
    world->failure = LegionSplitResident;
    if (!stageFoundingCities(host, split, plan) || !stageFoundingPeople(host, split, plan)) return 0;

    for (unsigned b = 0x10; b < 0x196; ++b)
        if (!LegionStageNativeValue(journal, f->force + b, 1, f->prepared[b])) return 0;
    const uint8_t *corps = world->corps[division];
    if (!LegionStageNativeValue(journal, corps + 0x10, 1, fresh) ||
        !LegionStageNativeValue(journal, corps + 0x11, 1, 1) ||
        !LegionStageNativeValue(journal, corps + 0x12, 2, slotOf(split->commander)) ||
        !LegionStageNativeValue(journal, corps + 0x18, 2, 0)) return 0;

    world->failure = LegionSplitOrder;
    if (!stageFoundingOrders(host, split, plan)) return 0;
    world->failure = LegionSplitMap;
    if (!LegionStageFoundingTerritory(world, journal, transferred, (uint8_t)origin, (uint8_t)fresh)) return 0;
    world->failure = LegionSplitRegistration;
    return LegionStageFoundingActivity(world, journal, (uint8_t)fresh) && LegionStageFoundingAi(f, journal);
}

static enum LegionCommitResult found(void *context, const LegionCandidate *candidate,
    const uint64_t *support, uint32_t count, uint64_t *founded)
{
    LegionHost *host = context;
    if (!current(host)) return LegionWorldChanged;
    LegionFoundation *f = &host->foundation;
    LegionWorld *world = f->world;
    uint16_t origin = slotOf(candidate->force), corps = slotOf(candidate->corps);
    uint16_t chief = slotOf(candidate->commander), fresh = 0;
    uint32_t generationId = 0;
    if (!LegionOrdinaryForceSlot(origin) || !corps || corps >= LEGION_NATIVE_SLOTS || !chief ||
        chief > 6000 || count < 6 || count > world->personCount || world->forceUncertain[origin] ||
        world->forceIds[origin] != candidate->force || world->corpsIds[corps] != candidate->corps ||
        world->personIds[chief] != candidate->commander || !world->directCorps[origin] ||
        world->directCorps[origin] == corps || !world->forceCapital[origin] ||
        world->corps[corps][0x10] != origin || world->corps[corps][0x11] < 2 ||
        word(world->corps[corps], 0x12) != chief ||
        word(world->forces[origin], 0x10) != slotOf(candidate->ruler)) return LegionCancelled;
    if (!LegionFoundationNewForce(f, chief, &fresh, &generationId)) return LegionCancelled;
    for (unsigned i = 1; i < LEGION_NATIVE_SLOTS; ++i)
        if (world->corps[i] && world->corps[i][0x10] == fresh) return LegionCancelled;

    uint64_t newForce = ((uint64_t)LegionForceObject << 48) | ((uint64_t)fresh << 32) | generationId;
    LegionSplitInput split = { candidate->force, candidate->corps, candidate->commander, candidate->ruler,
        world->townIds[world->forceCapital[origin]], world->corpsIds[world->directCorps[origin]], newForce,
        world->towns, world->townCount, world->people, world->personCount, world->units, world->unitCount,
        support, count };
    LegionSplitPlan plan = { world->plannedTowns, world->plannedPeople, world->plannedUnits, 0 };
    uint64_t transferred = 0;
    world->failure = LegionSplitPlanRejected;
    if (!classifyFoundingCities(host, &split, &plan, &transferred) ||
        !classifyFoundingPeople(host, &split, &plan) ||
        !classifyFoundingUnits(host, &split, &plan)) return LegionCancelled;

    f->journal->count = 0;
    if (!stageNewNativeNation(host, &split, &plan, transferred)) return LegionCancelled;
    const uint8_t *manager = pointer(host->image, 0x1A1E6A0);
    host->oldForceAiHead = pointer(manager, 0x80);
    host->oldForceAiCount = number(manager, 0x88);
    host->splitBefore = &split;
    host->splitAfter = &plan;
    const uint8_t *territory = pointer(host->image, NativeTerritoryManager);
    world->failure = LegionSplitPublication;
    LegionNativePublication publication = { host, foundingPublicationCurrent, publish, withdraw, verify, 0 };
    enum LegionCommitResult result = LegionApplyNativeJournal(f->journal, &publication);
    LegionFinishFoundingAi(f, host->oldForceAiHead, host->oldForceAiCount, result);
    host->splitBefore = 0;
    host->splitAfter = 0;
    if (result == LegionCommitted)
    {
        *founded = newForce;
        world->committedCapital = plan.capital;
        int recorded = !host->evidence.identity ||
            LegionIdentityObserve(host->evidence.identity, host->identityEpoch, LegionForceObject, fresh, 1);
        /* The stock occupation setter schedules layer zero after changing ownership.
           Let the stock renderer read the committed grid and its final palette. */
        if (territory && pointer(host->image, NativeTerritoryManager) == territory &&
            paletteExclusive(host, territory))
            *(volatile uint32_t *)(uintptr_t)(territory + NativeTerritoryTextureDirty) = 1;
        int displayed = !host->displayActive || publishDisplay(host);
        if (!recorded || !displayed) result = LegionCommittedPublicationFailed;
        else world->failure = LegionSplitNone;
    }
    if (result == LegionRollbackFailed || result == LegionCommittedPublicationFailed) host->blocked = 1;
    return result;
}

static int poolExclusive(void *context, const uint8_t *lock)
{
    LegionHost *host = context;
    return current(host) && host->evidence.poolExclusive &&
        host->evidence.poolExclusive(host->evidence.context, lock);
}

int LegionHostBindVerified(LegionHost *host, LegionNativeView *view, LegionWorld *world,
    LegionNativeJournal *journal, const uint8_t *image, const uint8_t *root,
    int turn, uint32_t nativeTurn, int concluded, const LegionHostEvidence *evidence)
{
    if (!host || !view || !world || !journal || !image || !root || !evidence ||
        !evidence->exclusive ||
        (evidence->identity ? !evidence->identity->loadEpoch :
            (!evidence->generation || !evidence->reserveForceGeneration || !evidence->nativeChange)) ||
        host->blocked || host->foundation.blocked ||
        !evidence->exclusive(evidence->context) || pointer(image, NativeRoot) != root) return 0;
    host->evidence = *evidence;
    host->identityEpoch = evidence->identity ? evidence->identity->loadEpoch : 0;
    host->image = image;
    host->root = root;
    host->calendar = slot(host, NativeCalendar, 0);
    host->nativeTurn = nativeTurn;
    if (!host->calendar || !current(host)) return 0;
    host->foundation.world = world;
    host->foundation.journal = journal;
    LegionFoundationBindVerifiedApi(&host->foundation.api, image);
    host->foundation.host = (LegionFoundationHost){ host, current, reserveGeneration,
        paletteExclusive };
    *view = (LegionNativeView){ image, root, host, turn, concluded, nativeTurn, current,
        generation, forceFacts, townAllowsCapital, unitOrders, newForce, found, returnDistance, poolExclusive };
    return 1;
}

static const uint8_t *validationSlot(const LegionNativeView *view, uint32_t table,
    uint16_t id, uint32_t vtable)
{
    const uint8_t *record = pointer(view->root, table + 8u * id);
    return record && pointer(record, 0) == view->image + vtable ? record : 0;
}

static int identitySlot(const LegionIdentity *identity, LegionIdentity *census,
    enum LegionObjectKind kind, uint16_t slot, int active)
{
    return census ? LegionIdentityObserve(census, census->loadEpoch, kind, slot, active) :
        LegionIdentityMatchesSlot(identity, kind, slot, active);
}

static int scanIdentity(const void *world, const LegionState *state, LegionIdentity *census,
    const LegionIdentity *identity)
{
    const LegionNativeView *view = world;
    if (!view || !view->image || !view->root || !view->current || !identity ||
        !view->current(view->context) || pointer(view->image, NativeRoot) != view->root) return 0;
    const uint8_t *calendar = pointer(view->root, NativeCalendar);
    if (!calendar || number(calendar, 0x454) != view->nativeTurn) return 0;
    uint64_t dormant;
    if (!LegionReadDormantCorps(view->image, view->root, &dormant)) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *force = validationSlot(view, NativeForceTable, i, 0x129FE58);
        const uint8_t *corps = validationSlot(view, NativeCorpsTable, i, 0x129FEC8);
        if (!force || !corps ||
            !identitySlot(identity, census, LegionForceObject, i, word(force, 0x10)) ||
            !identitySlot(identity, census, LegionCorpsObject, i,
                !(dormant & (UINT64_C(1) << i)) && (corps[0x10] || corps[0x11] || word(corps, 0x12)))) return 0;
        if (!state) continue;
        const LegionForceState *ruler = &state->forces[i];
        const LegionAppointment *appointment = &state->corps[i];
        if ((ruler->force && slotOf(ruler->force) != i) ||
            (appointment->corps && slotOf(appointment->corps) != i) ||
            !LegionIdentityKnowsHandle(identity, LegionForceObject, ruler->force) ||
            !LegionIdentityKnowsHandle(identity, LegionPersonObject, ruler->ruler) ||
            !LegionIdentityKnowsHandle(identity, LegionPersonObject, ruler->deceasedRuler) ||
            !LegionIdentityKnowsHandle(identity, LegionCorpsObject, appointment->corps) ||
            !LegionIdentityKnowsHandle(identity, LegionForceObject, appointment->force) ||
            !LegionIdentityKnowsHandle(identity, LegionPersonObject, appointment->commander)) return 0;
    }
    for (uint16_t i = 1; i <= LEGION_WORLD_TOWNS; ++i)
    {
        const uint8_t *town = validationSlot(view, NativeTownTable, i, 0x129FD10);
        if (!town || !identitySlot(identity, census, LegionTownObject, i, !town[0x69])) return 0;
    }
    for (uint16_t i = 1; i <= LEGION_WORLD_UNITS; ++i)
    {
        const uint8_t *unit = validationSlot(view, NativeUnitTable, i, 0x123E288);
        if (!unit || !identitySlot(identity, census, LegionUnitObject, i, unit[0x10])) return 0;
    }
    static const uint16_t ranges[][2] = { {1,1000}, {2001,2100}, {3001,3150},
        {4001,4200}, {5001,5200} };
    for (uint32_t r = 0; r < sizeof ranges / sizeof ranges[0]; ++r)
        for (uint16_t i = ranges[r][0]; i <= ranges[r][1]; ++i)
        {
            const uint8_t *person = pointer(view->root, NativePersonTable + 8u * i);
            if (!person && !LegionNativeEmptyPersonSlot(view->image, view->root, i)) return 0;
            if (person && (pointer(person, 0) != view->image + 0x12A00D0 ||
                (person[0x11E] && word(person, 0x10) != i))) return 0;
            if (!identitySlot(identity, census, LegionPersonObject, i, person && person[0x11E]))
                return 0;
        }
    if (state)
    {
        const LegionHistory *history = &state->history;
        if (history->coolingCount > LEGION_MAX_COOLING ||
            history->successCount > LEGION_MAX_SUCCESSES) return 0;
        for (uint32_t i = 0; i < history->successCount; ++i)
        {
            const LegionSuccess *success = &history->successes[i];
            if (!LegionIdentityKnowsHandle(identity, LegionForceObject, success->source) ||
                !LegionIdentityKnowsHandle(identity, LegionForceObject, success->founded) ||
                !LegionIdentityKnowsHandle(identity, LegionPersonObject, success->commander)) return 0;
        }
        for (uint32_t i = 0; i < history->coolingCount; ++i)
            if (!LegionIdentityKnowsHandle(identity, LegionPersonObject,
                history->cooling[i].commander)) return 0;
    }
    return view->current(view->context) && pointer(view->image, NativeRoot) == view->root &&
        pointer(view->root, NativeCalendar) == calendar && number(calendar, 0x454) == view->nativeTurn;
}

int LegionHostValidateIdentity(const void *world, const LegionState *state,
    const LegionIdentity *identity)
{
    return scanIdentity(world, state, 0, identity);
}

int LegionHostCensusIdentity(const LegionNativeView *view, LegionIdentity *identity, uint32_t epoch)
{
    if (!identity || !view || !view->current || !view->current(view->context) ||
        !LegionIdentityBegin(identity, 0, epoch)) return 0;
    return scanIdentity(view, 0, identity, identity);
}
