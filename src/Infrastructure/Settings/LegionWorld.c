#include "LegionWorld.h"
#include "LegionLoyalty.h"

enum
{
    NativePeople = 0x148, NativeCities = 0xDAA8, NativeForces = 0xDCA0,
    NativeCorps = 0xDE40, NativeUnits = 0x7DF60, NativeCalendar = 0x85130,
    NativeRoot = 0x1FC91C0
};

static uint16_t word(const uint8_t *entry, uint32_t offset)
{
    return (uint16_t)(entry[offset] | (entry[offset + 1] << 8));
}

static uint32_t number(const uint8_t *entry, uint32_t offset)
{
    return word(entry, offset) | ((uint32_t)word(entry, offset + 2) << 16);
}

static const uint8_t *pointer(const uint8_t *entry, uint32_t offset)
{
    return *(const uint8_t * const *)(entry + offset);
}

static const uint8_t *slot(const LegionNativeView *view, uint32_t table, uint32_t index)
{
    return pointer(view->root, table + index * 8);
}

static uint64_t identity(enum LegionObjectKind kind, uint16_t index, uint32_t generation)
{
    return generation ? ((uint64_t)kind << 48) | ((uint64_t)index << 32) | generation : 0;
}

static uint16_t indexOf(uint64_t id)
{
    return (uint16_t)(id >> 32);
}

static uint64_t liveId(const LegionNativeView *view, enum LegionObjectKind kind, uint16_t index)
{
    return identity(kind, index, view->generation(view->context, kind, index));
}

static int current(const LegionNativeView *view)
{
    return view->current(view->context) &&
        pointer(view->image, NativeRoot) == view->root;
}

int LegionReadPoliticalComposition(const uint8_t *image, const uint8_t *root,
    uint32_t *ordinaryCount, int *concluded)
{
    if (!image || !root || !concluded || pointer(image, NativeRoot) != root) return 0;
    const LegionNativeView view = { .image = image, .root = root };
    const uint8_t *calendar = slot(&view, NativeCalendar, 0);
    if (!calendar || calendar[0x3A] >= LEGION_NATIVE_SLOTS) return 0;
    uint8_t player = calendar[0x3A];
    int playerAlive = !player;
    uint32_t active = 0, ordinary = 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *force = slot(&view, NativeForces, i);
        if (!force || pointer(force, 0) != image + 0x129FE58) return 0;
        if (!word(force, 0x10)) continue;
        ++active;
        if (LegionOrdinaryForceSlot(i)) ++ordinary;
        if (i == player) playerAlive = 1;
    }
    if (pointer(image, NativeRoot) != root || slot(&view, NativeCalendar, 0) != calendar ||
        calendar[0x3A] != player) return 0;
    if (ordinaryCount) *ordinaryCount = ordinary;
    *concluded = active <= 1 || !playerAlive;
    return 1;
}

/* The native reserve holds map actors even with no sovereign. Its corps
   cannot own a formal city, join a vote, or be reused by a new ordinary force. */
enum { NativeReserveForce = 51 };

static int reserveCorps(const uint8_t *corps)
{
    return corps && corps[0x10] == NativeReserveForce && corps[0x11] == 1 &&
        word(corps, 0x12) && LegionNativePersonIndex(word(corps, 0x12));
}

static int reserveDivision(const LegionWorld *world, uint16_t division)
{
    return division == NativeReserveForce && !world->forceIds[NativeReserveForce] &&
        !world->corpsIds[division] && reserveCorps(world->corps[division]);
}

int LegionReadDormantCorps(const uint8_t *image, const uint8_t *root, uint64_t *mask)
{
    const LegionNativeView view = { .image = image, .root = root };
    uint64_t activeForces = 0, dormant = 0, protectedActors = 0;
    if (!image || !root || !mask || pointer(image, NativeRoot) != root) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *force = slot(&view, NativeForces, i);
        if (!force || pointer(force, 0) != image + 0x129FE58) return 0;
        if (word(force, 0x10)) activeForces |= UINT64_C(1) << i;
    }
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *corps = slot(&view, NativeCorps, i);
        if (!corps || pointer(corps, 0) != image + 0x129FEC8 || corps[0x10] >= LEGION_NATIVE_SLOTS)
            return 0;
        if ((corps[0x10] || corps[0x11] || word(corps, 0x12)) &&
            !(activeForces & (UINT64_C(1) << corps[0x10])))
        {
            dormant |= UINT64_C(1) << i;
            if (i == NativeReserveForce && reserveCorps(corps)) protectedActors |= UINT64_C(1) << i;
        }
    }
    if (dormant)
    {
        for (uint16_t i = 1; i <= LEGION_WORLD_TOWNS; ++i)
        {
            const uint8_t *town = slot(&view, NativeCities, i);
            if (!town || pointer(town, 0) != image + 0x129FD10) return 0;
            if (!town[0x69] && town[0x30] < LEGION_NATIVE_SLOTS &&
                (dormant & (UINT64_C(1) << town[0x30]))) return 0;
        }
        uint64_t forbiddenActors = dormant & ~protectedActors;
        static const uint16_t ranges[][2] = { {1,1000}, {2001,2100}, {3001,3150}, {4001,4200}, {5001,5200} };
        for (uint32_t r = 0; r < sizeof ranges / sizeof ranges[0]; ++r)
            for (uint16_t i = ranges[r][0]; i <= ranges[r][1]; ++i)
            {
                const uint8_t *person = slot(&view, NativePeople, i);
                if (!person || !person[0x11E] || person[0x11E] > 4) continue;
                if (person[0x118] < LEGION_NATIVE_SLOTS &&
                    (forbiddenActors & (UINT64_C(1) << person[0x118]))) return 0;
            }
        for (uint16_t i = 1; i <= LEGION_WORLD_UNITS; ++i)
        {
            const uint8_t *unit = slot(&view, NativeUnits, i);
            if (!unit || pointer(unit, 0) != image + 0x123E288) return 0;
            if (!unit[0x10]) continue;
            uint16_t leader = word(unit, 0x12);
            if (leader > 6000) return 0;
            const uint8_t *person = leader ? slot(&view, NativePeople, leader) : 0;
            if (!person) return 0;
            if (person[0x118] < LEGION_NATIVE_SLOTS &&
                (forbiddenActors & (UINT64_C(1) << person[0x118]))) return 0;
        }
    }
    *mask = dormant;
    return pointer(image, NativeRoot) == root;
}

static int readPoliticalTables(LegionWorld *world, LegionPhase *phase)
{
    const LegionNativeView *view = &world->view;
    uint64_t dormant;
    if (!LegionReadDormantCorps(view->image, view->root, &dormant)) return 0;
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *force = slot(view, NativeForces, i);
        const uint8_t *corps = slot(view, NativeCorps, i);
        if (!force || !corps || pointer(force, 0) != view->image + 0x129FE58 ||
            pointer(corps, 0) != view->image + 0x129FEC8) return 0;
        world->forces[i] = force;
        world->corps[i] = corps;
        world->forceIds[i] = 0;
        world->corpsIds[i] = 0;
        world->directCorps[i] = 0;
        world->forceCapital[i] = 0;
        world->forceUncertain[i] = 0;
        if (word(force, 0x10))
        {
            if (!(world->forceIds[i] = liveId(view, LegionForceObject, i))) return 0;
            if (LegionOrdinaryForceSlot(i)) ++phase->forceCount;
        }
        if (!(dormant & (UINT64_C(1) << i)) && (corps[0x10] || corps[0x11] || word(corps, 0x12)))
        {
            if (corps[0x10] >= LEGION_NATIVE_SLOTS ||
                !(world->corpsIds[i] = liveId(view, LegionCorpsObject, i))) return 0;
        }
    }

    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const uint8_t *corps = world->corps[i];
        uint16_t owner = corps[0x10];
        if (!world->corpsIds[i]) continue;
        if (!owner || !world->forceIds[owner]) return 0;
        if (corps[0x11] != 1 && word(corps, 0x12) != word(world->forces[owner], 0x10)) continue;
        if (world->directCorps[owner] || corps[0x11] != 1 ||
            word(corps, 0x12) != word(world->forces[owner], 0x10))
        {
            world->forceUncertain[owner] = 1;
            continue;
        }
        world->directCorps[owner] = i;
    }
    return 1;
}

static int readTowns(LegionWorld *world, LegionPhase *phase, int includeCandidates)
{
    const LegionNativeView *view = &world->view;
    uint32_t cities[LEGION_NATIVE_SLOTS] = { 0 };
    world->townIds[0] = 0;
    for (uint16_t i = 1; i <= LEGION_WORLD_TOWNS; ++i)
    {
        const uint8_t *town = slot(view, NativeCities, i);
        world->nativeTowns[i] = town;
        world->townIds[i] = 0;
        world->governorUnresolved[i] = 0;
        if (!town || pointer(town, 0) != view->image + 0x129FD10) return 0;
        if (town[0x69]) continue;
        if (word(town, 0x4E) != i || town[0x30] >= LEGION_NATIVE_SLOTS ||
            !(world->townIds[i] = liveId(view, LegionTownObject, i))) return 0;
        uint16_t division = town[0x30];
        uint16_t owner = division ? world->corps[division][0x10] : 0;
        if (division && !world->corpsIds[division]) return 0;

        LegionTown *entry = &world->towns[world->townCount++];
        entry->id = world->townIds[i];
        entry->force = world->forceIds[owner];
        entry->corps = world->corpsIds[division];
        /* Governor identities need the people table and are filled afterwards. */
        entry->governor = 0;
        entry->troops = number(town, 0x3C);
        entry->capitalAllowed = includeCandidates && view->townAllowsCapital(view->context, i) > 0;
        ++phase->totalCities;
        if (owner && ++cities[owner] > phase->largestForceCities) phase->largestForceCities = cities[owner];
    }
    return 1;
}

uint16_t LegionNativePersonIndex(uint16_t id)
{
    if (id >= 1 && id <= 1000) return id;
    if (id >= 2001 && id <= 2100) return id - 1000;
    if (id >= 3001 && id <= 3150) return id - 1600;
    if (id >= 4001 && id <= 4200) return id - 2900;
    if (id >= 5001 && id <= 5100) return id - 3700;
    if (id >= 5101 && id <= 5200) return id - 3550;
    return 0;
}

int LegionNativeEmptyPersonSlot(const uint8_t *image, const uint8_t *root, uint16_t id)
{
    int index = LegionNativePersonIndex(id);
    const uint8_t *base = pointer(root, NativePeople);
    if (!index || !base) return 0;
    const uint8_t *physical = base + (uint32_t)index * 0x200;
    const uint8_t *type = pointer(physical, 0);
    uint16_t identity = word(physical, 0x10);
    return !physical[0x11E] && ((!type && !identity) ||
        (type == image + 0x12A00D0 && (!identity || identity == id)));
}

static uint16_t gateParent(const LegionWorld *world, uint16_t home, uint16_t owner)
{
    if (home < 52 || home > 61 || !owner) return 0;
    const LegionNativeView *view = &world->view;
    const uint8_t *base = slot(view, NativeCities, 0);
    const uint8_t *gateObject = slot(view, 0x6D808, home);
    if (!base || !gateObject || pointer(gateObject, 0) != view->image + 0x129FDF0 ||
        gateObject[0x12] != 2 || gateObject[0x13] != owner ||
        word(base + 0xD410 + (home - 52u) * 0xC0, 0x4E) != home) return 0;
    uint16_t anchor = word(gateObject, 0x10);
    const uint8_t *cell = anchor < 48400 ? slot(view, 0xDFE0, anchor) : 0;
    if (!cell || word(cell, 0x1A) != home || cell[0x14] != owner) return 0;
    uint16_t region = word(cell, 0x12);
    const uint8_t *area = region && region <= 500 ? slot(view, 0x6C860, region) : 0;
    if (!area || pointer(area, 0) != view->image + 0x129FF98) return 0;
    uint16_t representative = word(area, 0x3A);
    const uint8_t *center = representative < 48400 ? slot(view, 0xDFE0, representative) : 0;
    uint8_t city = area[0x35];
    if (!center || word(center, 0x12) != region || center[0x14] != owner ||
        !city || city > LEGION_WORLD_TOWNS || !world->townIds[city]) return 0;
    uint8_t division = world->nativeTowns[city][0x30];
    return division && division < LEGION_NATIVE_SLOTS && world->corps[division][0x10] == owner ? city : 0;
}

static int readPeople(LegionWorld *world)
{
    const LegionNativeView *view = &world->view;
    const uint8_t *base = slot(view, NativePeople, 0);
    if (!base) return 0;
    for (uint16_t i = 0; i <= 6000; ++i)
    {
        world->nativePeople[i] = 0;
        world->personIds[i] = 0;
    }
    for (uint16_t i = 1; i <= LEGION_WORLD_PEOPLE; ++i)
    {
        const uint8_t *person = base + i * 0x200;
        if (!pointer(person, 0) && !person[0x11E] && !word(person, 0x10)) continue;
        if (pointer(person, 0) != view->image + 0x12A00D0) return 0;
        if (!person[0x11E]) continue;
        uint16_t id = word(person, 0x10);
        if (LegionNativePersonIndex(id) != i || slot(view, NativePeople, id) != person || person[0x11E] > 9)
            return 0;
        world->nativePeople[id] = person;
        if (!(world->personIds[id] = liveId(view, LegionPersonObject, id))) return 0;
    }
    for (uint16_t i = 1; i <= 6000; ++i)
    {
        const uint8_t *person = world->nativePeople[i];
        if (!person) continue;
        uint16_t division = person[0x118], home = word(person, 0x11A);
        if (division >= LEGION_NATIVE_SLOTS) return 0;
        uint16_t owner = division ? world->corps[division][0x10] : 0;
        LegionPerson *entry = &world->people[world->personCount++];
        entry->id = world->personIds[i];
        entry->force = world->forceIds[owner];
        entry->corps = world->corpsIds[division];
        uint16_t parent = home <= LEGION_WORLD_TOWNS ? home : gateParent(world, home, owner);
        entry->town = world->townIds[parent];
        entry->nativeHome = home;
        entry->unit = 0;
        entry->loyalty = person[0x120];
        entry->active = person[0x11E] >= 1 && person[0x11E] <= 4;
        entry->tiedToOldForce = (person[0x196] & 1) != 0;
        if (entry->active && (!entry->corps || !entry->force) &&
            !reserveDivision(world, division)) return 0;
    }
    for (uint32_t i = 0; i < world->townCount; ++i)
    {
        LegionTown *town = &world->towns[i];
        uint16_t id = indexOf(town->id);
        uint16_t governor = word(world->nativeTowns[id], 0x2E);
        if (governor > 6000 || (governor && !world->personIds[governor]))
        {
            world->governorUnresolved[id] = 1;
            continue;
        }
        town->governor = world->personIds[governor];
    }
    return 1;
}

static LegionPerson *findPerson(LegionWorld *world, uint16_t index)
{
    uint32_t first = 0, count = world->personCount;
    while (first < count)
    {
        uint32_t mid = first + (count - first) / 2;
        uint16_t id = indexOf(world->people[mid].id);
        if (id == index) return &world->people[mid];
        if (id < index) first = mid + 1;
        else count = mid;
    }
    return 0;
}

static int readUnits(LegionWorld *world)
{
    const LegionNativeView *view = &world->view;
    world->unitIds[0] = 0;
    for (uint16_t i = 1; i <= LEGION_WORLD_UNITS; ++i)
    {
        const uint8_t *unit = slot(view, NativeUnits, i);
        world->nativeUnits[i] = unit;
        world->unitIds[i] = 0;
        if (!unit || pointer(unit, 0) != view->image + 0x123E288) return 0;
        if (!unit[0x10]) continue;
        if (!(world->unitIds[i] = liveId(view, LegionUnitObject, i))) return 0;
    }
    for (uint16_t i = 1; i <= LEGION_WORLD_UNITS; ++i)
    {
        if (!world->unitIds[i]) continue;
        const uint8_t *unit = world->nativeUnits[i];
        uint16_t commander = word(unit, 0x12), targetTown = 0, targetUnit = 0, owner = 0;
        LegionPerson *leader = findPerson(world, commander);
        if (!leader || !leader->active || leader->unit ||
            word(world->nativePeople[commander], 0x11C) != (uint16_t)(i + 61)) return 0;
        if (!view->unitOrders(view->context, i, &targetTown, &targetUnit, &owner) ||
            targetTown > LEGION_WORLD_TOWNS || targetUnit > LEGION_WORLD_UNITS ||
            owner >= LEGION_NATIVE_SLOTS || (targetTown && !world->townIds[targetTown]) ||
            (targetUnit && !world->unitIds[targetUnit]) || (owner && !world->forceIds[owner]))
        {
            world->forceUncertain[indexOf(leader->force)] = 1;
            targetTown = targetUnit = owner = 0;
        }
        leader->unit = world->unitIds[i];
        LegionFieldUnit *entry = &world->units[world->unitCount++];
        entry->id = leader->unit;
        entry->force = leader->force;
        entry->corps = leader->corps;
        entry->general = leader->id;
        entry->targetTown = world->townIds[targetTown];
        entry->targetUnit = world->unitIds[targetUnit];
        entry->taskOwner = world->forceIds[owner];
    }
    return 1;
}

static int ancestor(LegionWorld *world, uint16_t child, uint16_t target)
{
    uint16_t *pending = world->familyPending, count = 0;
    uint8_t *seen = world->familySeen;
    for (int i = 0; i <= LEGION_WORLD_PEOPLE; ++i) seen[i] = 0;

    pending[count++] = child;
    seen[LegionNativePersonIndex(child)] = 1;
    while (count)
    {
        const uint8_t *entry = world->nativePeople[pending[--count]];
        for (uint32_t offset = 0xEC; offset <= 0xEE; offset += 2)
        {
            uint16_t parent = word(entry, offset);
            int index = LegionNativePersonIndex(parent);
            if (parent == target) return 1;
            if (!index || seen[index] || !world->nativePeople[parent]) continue;
            seen[index] = 1;
            pending[count++] = parent;
        }
    }
    return 0;
}

static uint32_t relation(LegionWorld *world, uint16_t person, uint16_t target)
{
    if (person == target) return LegionSelf;
    const uint8_t *source = world->nativePeople[person], *other = world->nativePeople[target];
    uint32_t flags = 0;
    if (word(source, 0xF2) == target || word(other, 0xF2) == person) flags |= LegionSpouse;
    uint16_t group = word(source, 0xF4);
    if (group && group == word(other, 0xF4)) flags |= LegionOath;
    if (ancestor(world, person, target) || ancestor(world, target, person)) flags |= LegionLineal;
    for (int i = 0; i < 8; ++i)
    {
        if (word(source, 0xF8 + 2 * i) == target) flags |= LegionLike;
        if (word(source, 0x108 + 2 * i) == target) flags |= LegionHate;
    }
    return flags;
}

static int candidateScopeKnown(const LegionWorld *world, uint16_t force, uint16_t corps)
{
    if (world->forceUncertain[force] || !world->corps[corps][0x11]) return 0;
    for (uint32_t i = 0; i < world->townCount; ++i)
    {
        const LegionTown *town = &world->towns[i];
        if (indexOf(town->corps) == corps && world->governorUnresolved[indexOf(town->id)]) return 0;
    }
    return 1;
}
static int fillCandidate(LegionWorld *world, const LegionState *state, uint16_t i, uint8_t player)
{
    const uint8_t *entry = world->corps[i];
    uint16_t owner = entry[0x10], chief = word(entry, 0x12);
    if (!candidateScopeKnown(world, owner, i)) return 1;
    uint16_t ruler = word(world->forces[owner], 0x10);
    LegionPerson *commander = findPerson(world, chief);
    LegionPerson *sovereign = findPerson(world, ruler);
    if (!commander || !sovereign || commander->corps != world->corpsIds[i] ||
        !commander->active || !sovereign->active || sovereign->force != world->forceIds[owner] ||
        world->nativePeople[ruler][0x11E] != 1) return 1;
    LegionNativeForceFacts facts = { 0 };
    if (!world->view.forceFacts(world->view.context, owner, &facts) || facts.capital < 1 ||
        facts.capital > LEGION_WORLD_TOWNS || !world->townIds[facts.capital] ||
        !world->directCorps[owner]) return 1;
    world->forceCapital[owner] = facts.capital;
    int ambition = (int16_t)word(world->nativePeople[chief], 0x1B4);
    LegionCandidate *candidate = &world->candidates[world->candidateCount++];
    const LegionAppointment *appointment = &state->corps[i];
    const LegionForceState *succession = &state->forces[owner];
    *candidate = (LegionCandidate){ 0 };
    candidate->force = world->forceIds[owner];
    candidate->corps = commander->corps;
    candidate->commander = commander->id;
    candidate->ruler = sovereign->id;
    candidate->loyalty = LegionVotingLoyalty((uint8_t)commander->loyalty);
    candidate->ambition = (ambition + 20) / 10 + 1;
    candidate->complete = ambition >= -20 && ambition <= 20 && ambition % 10 == 0 &&
        appointment->corps == candidate->corps && appointment->commander == candidate->commander &&
        appointment->force == candidate->force;
    candidate->appointed = appointment->appointed;
    candidate->successionUntil = succession->force == candidate->force &&
        succession->ruler == candidate->ruler ? succession->successorUntil : 0;
    candidate->nativeChange = facts.nativeChange ||
        !!(world->view.nativeAffectedCorps & (UINT64_C(1) << i));
    candidate->player = player == owner;
    candidate->voters = &world->voters[world->voterCount];

    uint64_t corpsTroops = 0, forceTroops = 0;
    for (uint32_t t = 0; t < world->townCount; ++t)
    {
        const LegionTown *town = &world->towns[t];
        if (town->force != candidate->force) continue;
        ++candidate->forceCities;
        forceTroops += town->troops;
        if (town->corps != candidate->corps) continue;
        ++candidate->corpsCities;
        corpsTroops += town->troops;
        if (indexOf(town->id) == facts.capital) candidate->containsCapital = 1;
    }
    for (uint32_t u = 0; u < world->unitCount; ++u)
    {
        const LegionFieldUnit *unit = &world->units[u];
        if (unit->force != candidate->force) continue;
        uint16_t troops = word(world->nativeUnits[indexOf(unit->id)], 0x16);
        forceTroops += troops;
        if (unit->corps == candidate->corps) corpsTroops += troops;
    }
    if (forceTroops > UINT32_MAX || corpsTroops > UINT32_MAX) return 0;
    candidate->forceTroops = (uint32_t)forceTroops;
    candidate->corpsTroops = (uint32_t)corpsTroops;
    if (!candidate->complete) return 1;
    for (uint32_t p = 0; p < world->personCount; ++p)
    {
        const LegionPerson *person = &world->people[p];
        if (!person->active || person->corps != candidate->corps || person->id == candidate->ruler) continue;
        if (world->voterCount >= LEGION_WORLD_PEOPLE) return 0;
        uint16_t id = indexOf(person->id);
        LegionVoter *voter = &world->voters[world->voterCount++];
        voter->id = person->id;
        voter->loyalty = LegionVotingLoyalty((uint8_t)person->loyalty);
        voter->leaderRelation = relation(world, id, chief);
        voter->rulerRelation = relation(world, id, ruler);
        ++candidate->voterCount;
    }
    return 1;
}

static int readWorld(LegionWorld *world, const LegionNativeView *view,
    const LegionState *state, LegionPhase *phase, int includeCandidates)
{
    if (!phase) return 0;
    *phase = (LegionPhase){ 0 };
    if (!world || !view || !view->root || !view->image || !view->current ||
        !view->generation || !current(view)) return 0;
    if (includeCandidates && (!state || !view->forceFacts || !view->townAllowsCapital ||
        !view->unitOrders)) return 0;

    const uint8_t *calendar = slot(view, NativeCalendar, 0);
    if (!calendar || calendar[0x3A] >= LEGION_NATIVE_SLOTS ||
        number(calendar, 0x454) != view->nativeTurn || view->turn < 0) return 0;

    world->view = *view;
    world->townCount = 0;
    world->personCount = 0;
    world->unitCount = 0;
    world->voterCount = 0;
    world->candidateCount = 0;
    world->forceIds[0] = 0;
    world->corpsIds[0] = 0;
    if (!readPoliticalTables(world, phase) || !readTowns(world, phase, includeCandidates)) return 0;

    if (includeCandidates)
    {
        if (!readPeople(world) || !readUnits(world)) return 0;
        for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
        {
            if (!world->corpsIds[i]) continue;
            uint16_t owner = world->corps[i][0x10];
            if (!LegionOrdinaryForceSlot(owner) || world->directCorps[owner] == i) continue;
            if (!fillCandidate(world, state, i, calendar[0x3A])) return 0;
        }
    }
    if (!current(view) || calendar != slot(view, NativeCalendar, 0) ||
        number(calendar, 0x454) != view->nativeTurn) return 0;
    phase->turn = view->turn;
    phase->concluded = view->concluded;
    phase->candidateCount = world->candidateCount;
    phase->candidates = includeCandidates ? world->candidates : NULL;
    phase->complete = 1;
    return 1;
}

int LegionReadWorld(LegionWorld *world, const LegionNativeView *view,
    const LegionState *state, LegionPhase *phase)
{
    return readWorld(world, view, state, phase, 1);
}

int LegionReadWorldSummary(LegionWorld *world, const LegionNativeView *view, LegionPhase *phase)
{
    return readWorld(world, view, NULL, phase, 0);
}

enum LegionCommitResult LegionCommitWorld(void *context, const LegionCandidate *candidate,
    const uint64_t *support, uint32_t count, uint64_t *founded)
{
    LegionWorld *world = context;
    if (founded) *founded = 0;
    if (!world || !candidate || !support || !founded) return LegionCancelled;
    world->failure = LegionSplitFounder;
    world->failureObject = 0;
    world->failureDetail = 0;
    world->committedCapital = 0;
    if (!world->view.found) return LegionCancelled;
    if (!current(&world->view)) return LegionWorldChanged;
    return world->view.found(world->view.context, candidate, support, count, founded);
}

static uint64_t readEdit(const LegionNativeEdit *edit)
{
    if (edit->width == 1) return edit->address[0];
    if (edit->width == 2) return word(edit->address, 0);
    uint64_t value = number(edit->address, 0);
    if (edit->width == 8) value |= (uint64_t)number(edit->address, 4) << 32;
    return value;
}

int LegionStageNativeValue(LegionNativeJournal *journal, const uint8_t *address,
    uint8_t width, uint64_t after)
{
    if (!journal || !journal->edits || !address || journal->count >= journal->capacity ||
        (width != 1 && width != 2 && width != 4 && width != 8) ||
        (width != 8 && (after >> (8u * width)))) return 0;
    LegionNativeEdit *edit = &journal->edits[journal->count++];
    *edit = (LegionNativeEdit){ address, 0, after, width };
    edit->before = readEdit(edit);
    return 1;
}

int LegionReadNativeActivityList(const uint8_t *pool, const uint8_t *handle,
    LegionNativeActivityList *list)
{
    if (!pool || !handle || !list) return 0;
    uint32_t key = number(handle, 0), capacity = number(pool, 0x40);
    const uint8_t *heads = pointer(pool, 0x10), *tails = pointer(pool, 0x18), *counts = pointer(pool, 0x28);
    if (!heads || !tails || !counts || key >= capacity || capacity > LegionNativeActivityCapacity) return 0;
    list->head = heads + 8 * key;
    list->tail = tails + 8 * key;
    list->count = counts + 8 * key;
    return 1;
}

static int readFoundingRegistry(const LegionNativeActivityList *list,
    const uint8_t *const records[], const uint64_t live[], const uint8_t *freeNode,
    uint64_t optional)
{
    const uint8_t *last = 0;
    uint64_t seen = 0;
    unsigned count = 0;
    for (const uint8_t *node = pointer(list->head, 0); node; node = pointer(node, 8))
    {
        if (++count >= LEGION_NATIVE_SLOTS || node == freeNode || pointer(node, 0x10) != last)
            return 0;
        const uint8_t *object = pointer(node, 0);
        unsigned id = 1;
        while (id < LEGION_NATIVE_SLOTS && records[id] != object) ++id;
        if (id == LEGION_NATIVE_SLOTS || (seen & (UINT64_C(1) << id)) ||
            (!live[id] && !(optional & (UINT64_C(1) << id)))) return 0;
        seen |= UINT64_C(1) << id;
        last = node;
    }
    if (last != pointer(list->tail, 0) || number(list->count, 0) != count ||
        number(list->count, 4)) return 0;
    for (unsigned i = 1; i < LEGION_NATIVE_SLOTS; ++i)
        if (live[i] && !(seen & (UINT64_C(1) << i))) return 0;
    return 1;
}

static int foundingPoolCurrent(const LegionNativeView *view)
{
    return current(view) && (!number(view->image, 0x201C310) ||
        (view->poolExclusive && view->poolExclusive(view->context, view->image + 0x201C318)));
}

int LegionStageFoundingActivity(const LegionWorld *world, LegionNativeJournal *journal, uint8_t founded)
{
    if (!world || !journal || !LegionOrdinaryForceSlot(founded) || world->forceIds[founded] ||
        !foundingPoolCurrent(&world->view)) return 0;
    const LegionNativeView *view = &world->view;
    const uint8_t *pool = view->image + 0x201C340;
    const uint8_t *force = world->forces[founded], *node = pointer(pool, 0x20);
    if (!node || !force || slot(view, NativeForces, founded) != force || word(force, 0x10)) return 0;

    LegionNativeActivityList factions, divisions;
    uint64_t reserve = 0;
    for (unsigned i = 1; i < LEGION_NATIVE_SLOTS; ++i)
        if (reserveDivision(world, (uint16_t)i)) reserve |= UINT64_C(1) << i;
    if (!LegionReadNativeActivityList(pool, pointer(view->root, 0xC0), &factions) ||
        !LegionReadNativeActivityList(pool, pointer(view->root, 0xD0), &divisions) ||
        factions.head == divisions.head ||
        !readFoundingRegistry(&factions, world->forces, world->forceIds, node, 0) ||
        !readFoundingRegistry(&divisions, world->corps, world->corpsIds, node, reserve)) return 0;

    LegionNativeActivityList retired[3];
    for (unsigned i = 0; i < 3; ++i)
    {
        if (!LegionReadNativeActivityList(pool, pointer(force, 0x1A0 + 0x10 * i), &retired[i]) ||
            retired[i].head == factions.head || retired[i].head == divisions.head ||
            pointer(retired[i].head, 0) || pointer(retired[i].tail, 0) ||
            number(retired[i].count, 0) || number(retired[i].count, 4)) return 0;
        for (unsigned previous = 0; previous < i; ++previous)
            if (retired[previous].head == retired[i].head) return 0;
    }

    const uint8_t *last = pointer(factions.tail, 0), *nextFree = pointer(node, 8);
    uint32_t used = number(pool, 0x30), first = journal->count;
    if (node == nextFree || used == UINT32_MAX || number(pool, 0x34)) return 0;
    /* The append branch in 17080 removes the free-list head and installs the
       existing node at C0's tail. The journal records that transition exactly. */
    if (LegionStageNativeValue(journal, pool + 0x20, 8, (uintptr_t)nextFree) &&
        LegionStageNativeValue(journal, node, 8, (uintptr_t)force) &&
        LegionStageNativeValue(journal, node + 8, 8, 0) &&
        LegionStageNativeValue(journal, node + 0x10, 8, (uintptr_t)last) &&
        LegionStageNativeValue(journal, last ? last + 8 : factions.head, 8, (uintptr_t)node) &&
        LegionStageNativeValue(journal, factions.tail, 8, (uintptr_t)node) &&
        LegionStageNativeValue(journal, factions.count, 8, number(factions.count, 0) + 1) &&
        LegionStageNativeValue(journal, pool + 0x30, 8, used + 1) &&
        foundingPoolCurrent(view)) return 1;
    journal->count = first;
    return 0;
}

static int stageRegionSet(LegionWorld *world, uint8_t active[501])
{
    const LegionNativeView *view = &world->view;
    LegionNativeActivityList list;
    const uint8_t *pool = view->image + 0x201C340;
    if (!LegionReadNativeActivityList(pool, pointer(view->root, 0xB0), &list)) return 0;
    const uint8_t *base = slot(view, 0x6C860, 0), *previous = 0;
    uint32_t count = number(list.count, 0), visited = 0;
    const uint8_t *firstFree = pointer(pool, 0x20);
    if (!base || count > 500 || number(list.count, 4)) return 0;
    for (const uint8_t *node = pointer(list.head, 0); node; node = pointer(node, 8))
    {
        if (++visited > count || node == firstFree || pointer(node, 0x10) != previous) return 0;
        const uint8_t *area = pointer(node, 0);
        uintptr_t delta = (uintptr_t)area - (uintptr_t)base;
        if (!delta || delta >= 501u * 0x98 || delta % 0x98) return 0;
        unsigned id = (unsigned)(delta / 0x98);
        if (area != slot(view, 0x6C860, id) || active[id] || pointer(area, 0) != view->image + 0x129FF98)
            return 0;
        active[id] = 1;
        previous = node;
    }
    return visited == count && previous == pointer(list.tail, 0);
}

static int stageFoundingLand(LegionWorld *world, LegionNativeJournal *journal, uint64_t transferred,
    uint8_t origin, uint8_t founded)
{
    const LegionNativeView *view = &world->view;
    const uint8_t *map = slot(view, 0xDFE0, 0);
    uint8_t active[501] = { 0 };
    world->failureObject = 0;
    if (!map || !stageRegionSet(world, active)) return 0;

    for (unsigned i = 0; i <= 3000; ++i) world->mapBuildingsSeen[i] = 0;
    world->mapAffected[0] = 0;
    for (unsigned i = 1; i <= 500; ++i)
    {
        world->failureObject = (uint16_t)i;
        const uint8_t *area = slot(view, 0x6C860, i);
        if (!area || area[0x35] > LEGION_WORLD_TOWNS) return 0;
        world->mapAreas[i] = area;
        world->mapAfterCounts[i] = 0;
        world->mapAffected[i] = (uint8_t)((transferred >> area[0x35]) & 1u);
        if (!world->mapAffected[i]) continue;
        uint16_t center = word(area, 0x3A);
        if (center >= 48400 || word(map + 0x20u * center, 0x12) != i) return 0;
        world->mapRepresentatives[i] = map[0x20u * center + 0x14];
    }

    for (unsigned i = 0; i < 48400; ++i)
    {
        const uint8_t *cell = map + 0x20u * i;
        uint16_t region = word(cell, 0x12);
        if (slot(view, 0xDFE0, i) != cell || region > 500) return 0;
        if (!world->mapAffected[region]) continue;
        world->failureObject = region;
        if (cell[0x14] == origin)
        {
            if (!LegionStageNativeValue(journal, cell + 0x14, 1, founded)) return 0;
            ++world->mapAfterCounts[region];
        }

        uint16_t id = word(cell, 0x1A);
        if (!id) continue;
        if (id > 3000) return 0;
        if (world->mapBuildingsSeen[id]) continue;
        const uint8_t *building = slot(view, 0x6D808, id);
        if (!building || pointer(building, 0) != view->image + 0x129FDF0) return 0;
        uint16_t anchor = word(building, 0x10);
        if (anchor >= 48400) return 0;
        const uint8_t *anchorCell = map + 0x20u * anchor;
        uint16_t anchorRegion = word(anchorCell, 0x12);
        if (word(anchorCell, 0x1A) != id || anchorRegion > 500) return 0;
        if (world->mapAffected[anchorRegion] && anchorCell[0x14] == origin && building[0x13] == origin &&
            !LegionStageNativeValue(journal, building + 0x13, 1, founded)) return 0;
        world->mapBuildingsSeen[id] = 1;
    }

    /* 2FC320 uses the B0 activity list and counts the representative cell's
       current owner. Leave neutral and third-party representatives unchanged. */
    for (unsigned i = 1; i <= 500; ++i)
    {
        if (!world->mapAffected[i] || world->mapRepresentatives[i] != origin) continue;
        world->failureObject = (uint16_t)i;
        const uint8_t *area = world->mapAreas[i];
        const uint8_t *cache = view->image + 0x1FC5CF0 + 64 + 2 * i;
        if (!active[i] || !LegionStageNativeValue(journal, cache, 2, world->mapAfterCounts[i]) ||
            !LegionStageNativeValue(journal, area + 0x68, 2, world->mapAfterCounts[i]) ||
            !LegionStageNativeValue(journal, area + 0x78, 1, founded)) return 0;
    }
    world->failureObject = 0;
    return current(view);
}

int LegionStageFoundingTerritory(LegionWorld *world, LegionNativeJournal *journal, uint64_t transferred,
    uint8_t origin, uint8_t founded)
{
    if (!world || !journal || !transferred || (transferred & 1) ||
        (transferred >> (LEGION_WORLD_TOWNS + 1)) || !LegionOrdinaryForceSlot(origin) ||
        !LegionOrdinaryForceSlot(founded) || origin == founded || !current(&world->view)) return 0;
    uint32_t start = journal->count;
    if (stageFoundingLand(world, journal, transferred, origin, founded)) return 1;
    journal->count = start;
    return 0;
}

int LegionCheckNativeEdits(const LegionNativeJournal *journal, int committed)
{
    if (!journal || !journal->edits || !journal->count ||
        journal->count > journal->capacity) return 0;
    for (uint32_t i = 0; i < journal->count; ++i)
    {
        const LegionNativeEdit *edit = &journal->edits[i];
        if (!edit->address || (edit->width != 1 && edit->width != 2 && edit->width != 4 && edit->width != 8) ||
            readEdit(edit) != (committed ? edit->after : edit->before)) return 0;
    }
    return 1;
}

static void writeNativeEdit(const LegionNativeEdit *edit, uint64_t value)
{
    uint8_t *writable = (uint8_t *)(uintptr_t)edit->address;
    for (uint8_t byte = 0; byte < edit->width; ++byte)
        writable[byte] = (uint8_t)(value >> (8 * byte));
}

enum LegionCommitResult LegionApplyNativeJournal(const LegionNativeJournal *journal,
    const LegionNativePublication *publication)
{
    if (!publication || !publication->exclusive || !publication->publish ||
        !publication->withdraw || !publication->verify) return LegionCancelled;
    void *context = publication->context;
    if (!publication->exclusive(context) || !LegionCheckNativeEdits(journal, 0) ||
        !publication->verify(context, 0)) return LegionWorldChanged;

    uint32_t attempted = 0;
    int published = 0;
    while (attempted < journal->count && publication->exclusive(context))
    {
        const LegionNativeEdit *edit = &journal->edits[attempted];
        if (readEdit(edit) != edit->before) break;
        ++attempted;
        if (edit->before != edit->after) writeNativeEdit(edit, edit->after);
        if (readEdit(edit) != edit->after) break;
    }
    if (attempted == journal->count && publication->exclusive(context) && LegionCheckNativeEdits(journal, 1))
    {
        published = 1;
        if (publication->publish(context) && publication->exclusive(context) &&
            LegionCheckNativeEdits(journal, 1) && publication->verify(context, 1)) return LegionCommitted;
    }
    if (!attempted) return LegionWorldChanged;

    int restored = !published || (publication->exclusive(context) && publication->withdraw(context));
    while (attempted)
    {
        const LegionNativeEdit *edit = &journal->edits[--attempted];
        if (!publication->exclusive(context))
        {
            restored = 0;
            break;
        }
        uint64_t value = readEdit(edit);
        if (value == edit->before) continue;
        if (value != edit->after)
        {
            restored = 0;
            continue;
        }
        writeNativeEdit(edit, edit->before);
        if (readEdit(edit) != edit->before) restored = 0;
    }
    if (!publication->exclusive(context) || !LegionCheckNativeEdits(journal, 0) ||
        !publication->verify(context, 0)) restored = 0;
    return restored ? LegionCancelled : LegionRollbackFailed;
}
