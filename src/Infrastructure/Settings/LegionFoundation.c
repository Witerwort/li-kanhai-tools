#include "LegionFoundation.h"

static uint64_t readPointer(const uint8_t *bytes, uint32_t offset)
{
    return *(const uint64_t *)(bytes + offset);
}

static uint16_t slotIndex(uint64_t id)
{
    return (uint16_t)(id >> 32);
}

static int exclusive(void *context)
{
    LegionFoundation *foundation = context;
    return foundation && !foundation->blocked && foundation->host.exclusive &&
        foundation->host.exclusive(foundation->host.context);
}

void LegionFoundationBindVerifiedApi(LegionFoundationApi *api, const uint8_t *image)
{
    if (!api || !image) return;
    api->chooseForce = (uint8_t *(*)(const uint8_t *))(image + 0x27B660);
    api->resetForce = (void (*)(uint8_t *, int))(image + 0x205C20);
    api->allocate = (uint8_t *(*)(uint64_t))(image + 0x3A5130);
    api->release = (void (*)(uint8_t *))(image + 0x3A51C0);
    api->lookupForceAi = (const uint8_t *(*)(const uint8_t *, const uint8_t *))(image + 0xB02C0);
    api->attachAi = (void (*)(uint8_t *, uint8_t **, int, uint8_t *, const uint8_t *, uint8_t *))(image + 0x3AE070);
    api->clearForceAi = (void (*)(uint8_t *))(image + 0xC6B40);
    api->paletteByIndex = (uint32_t (*)(int, int))(image + 0x27EBA0);
    api->paletteColor = (uint32_t (*)(const uint8_t *, int))(image + 0x27ECB0);
    api->setRole = (void (*)(void *, int))(image + 0x21D6F0);
    api->setHome = (void (*)(void *, int, int))(image + 0x21C990);
    api->setCorps = (void (*)(void *, int))(image + 0x21CBC0);
    api->rulerLoyalty = (int (*)(const void *, const void *, int))(image + 0x242720);
}

int LegionFoundationNewForce(void *context, uint16_t commander, uint16_t *slot, uint32_t *generation)
{
    LegionFoundation *foundation = context;
    if (!exclusive(foundation) || !foundation->world || !foundation->api.chooseForce ||
        !foundation->host.forceGeneration || !slot || !generation || !commander || commander > 6000)
        return 0;
    foundation->selected = 0;
    const uint8_t *officer = foundation->world->nativePeople[commander];
    if (!officer) return 0;

    uint8_t *choice = foundation->api.chooseForce(officer);
    if (!choice) return 0;
    for (uint16_t i = 1; i <= LEGION_LAST_ORDINARY_FORCE; ++i)
    {
        if (foundation->world->forces[i] != choice) continue;
        if (foundation->world->forceIds[i] || choice[0x10] || choice[0x11]) return 0;
        uint32_t next = foundation->host.forceGeneration(foundation->host.context, i);
        if (!next || !exclusive(foundation)) return 0;
        foundation->selected = *slot = i;
        foundation->generation = *generation = next;
        foundation->force = choice;
        return 1;
    }
    return 0;
}

static uint32_t paletteComponent(uint32_t component)
{
    if (!component) return 0;
    uint32_t exponent = 127;
    while (component < 255)
    {
        component <<= 1;
        --exponent;
    }
    return (exponent << 23) + ((component << 23) + 127) / 255 - (UINT32_C(1) << 23);
}

int LegionStageFoundingPalette(LegionFoundation *foundation, LegionNativeJournal *journal)
{
    if (!exclusive(foundation) || !journal) return 0;
    foundation->paletteManager = 0;
    if (foundation->selected < 38) return 1;
    const LegionWorld *world = foundation->world;
    const uint8_t *manager = (const uint8_t *)(uintptr_t)readPointer(world->view.image, 0x1A37F10);
    if (!manager || !foundation->api.paletteByIndex || !foundation->host.paletteExclusive ||
        !foundation->host.paletteExclusive(foundation->host.context, manager)) return 0;

    unsigned used = 0, color = 50;
    for (unsigned i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        if (!world->forceIds[i]) continue;
        unsigned other = world->forces[i][0x49];
        if (other >= 50 && other < 60) used |= 1u << (other - 50);
    }
    while (color < 60 && (used & (1u << (color - 50)))) ++color;
    if (color == 60) return 0;

    unsigned slot = 25;
    for (; slot < 128; ++slot)
    {
        uint32_t entry = *(const uint32_t *)(manager + 0x2F920 + 4 * slot);
        if (entry == color || entry == 60) break;
    }
    if (slot == 128) return 0;
    uint32_t packed = foundation->api.paletteByIndex((int)color, 1);
    uint32_t first = journal->count;
    for (unsigned i = 0; i < 4; ++i)
    {
        uint32_t bits = paletteComponent((packed >> (i * 8)) & 255u);
        if (LegionStageNativeValue(journal, manager + 0x2FB20 + 16 * slot + 4 * i, 4, bits) &&
            LegionStageNativeValue(journal, manager + 0x30320 + 16 * slot + 4 * i, 4, bits)) continue;
        journal->count = first;
        return 0;
    }
    if (LegionStageNativeValue(journal, manager + 0x2F920 + 4 * slot, 4, color) &&
        LegionStageNativeValue(journal, manager + 0x2F8B4, 4, UINT32_MAX) &&
        foundation->host.paletteExclusive(foundation->host.context, manager))
    {
        foundation->prepared[0x49] = (uint8_t)color;
        foundation->paletteManager = (uint8_t *)(uintptr_t)manager;
        return 1;
    }
    journal->count = first;
    return 0;
}

static void discardFoundingAi(const LegionFoundationApi *api, uint64_t manager[18])
{
    uint8_t *tree = (uint8_t *)&manager[0x80 / 8];
    uint8_t *sentinel = (uint8_t *)(uintptr_t)manager[0x80 / 8];
    if (!sentinel) return;
    api->clearForceAi(tree);
    api->release(sentinel);
    manager[0x80 / 8] = manager[0x88 / 8] = 0;
}

static int insertFoundingAi(const LegionFoundationApi *api, uint64_t manager[18],
    const uint8_t *force, const uint8_t *policy)
{
    uint8_t *tree = (uint8_t *)&manager[0x80 / 8];
    uint8_t *sentinel = (uint8_t *)(uintptr_t)manager[0x80 / 8];
    uint8_t *parent = sentinel, *cursor = (uint8_t *)(uintptr_t)readPointer(sentinel, 8);
    int left = 1;
    while (cursor && cursor != sentinel)
    {
        uintptr_t key = (uintptr_t)readPointer(cursor, 0x20);
        if ((uintptr_t)force == key) return 0;
        left = (uintptr_t)force < key;
        parent = cursor;
        cursor = (uint8_t *)(uintptr_t)readPointer(cursor, left ? 0 : 0x10);
    }
    if (!cursor) return 0;
    uint8_t *node = api->allocate(48);
    if (!node) return 0;
    uint64_t *data = (uint64_t *)node;
    data[0] = data[1] = data[2] = (uintptr_t)sentinel;
    data[3] = 0;
    data[4] = (uintptr_t)force;
    data[5] = (uintptr_t)policy;
    uint8_t *placed = 0;
    api->attachAi(tree, &placed, left, parent, node + 0x20, node);
    return placed == node && api->lookupForceAi((const uint8_t *)manager, force) == policy;
}

int LegionStageFoundingAi(LegionFoundation *foundation, LegionNativeJournal *journal)
{
    if (!exclusive(foundation) || !foundation->world || !foundation->force || !journal)
        return 0;
    const LegionFoundationApi *api = &foundation->api;
    const LegionWorld *world = foundation->world;
    const uint8_t *live = (const uint8_t *)(uintptr_t)readPointer(world->view.image, 0x1A1E6A0);
    uint64_t *manager = foundation->manager;
    if (!live || manager[0x80 / 8] || !api->allocate || !api->attachAi || !api->release ||
        !api->clearForceAi || !api->lookupForceAi || api->lookupForceAi(live, foundation->force))
        return 0;
    const uint8_t *defaults = (const uint8_t *)(uintptr_t)readPointer(live, 8);
    if (!defaults) return 0;
    const uint8_t *newPolicy = (const uint8_t *)(uintptr_t)readPointer(defaults, 0x30);
    if (!newPolicy) return 0;

    uint8_t *head = api->allocate(48);
    if (!head) return 0;
    uint64_t *sentinel = (uint64_t *)head;
    sentinel[0] = sentinel[1] = sentinel[2] = (uintptr_t)head;
    sentinel[3] = UINT64_C(0x101);
    sentinel[4] = sentinel[5] = 0;
    manager[0x80 / 8] = (uintptr_t)head;
    manager[0x88 / 8] = 0;

    uint64_t count = 0;
    for (unsigned i = 1; exclusive(foundation) && i < LEGION_NATIVE_SLOTS; ++i)
    {
        if (!world->forceIds[i]) continue;
        const uint8_t *policy = api->lookupForceAi(live, world->forces[i]);
        if (!policy || !insertFoundingAi(api, manager, world->forces[i], policy))
        {
            discardFoundingAi(api, manager);
            return 0;
        }
        ++count;
    }
    uint32_t first = journal->count;
    if (exclusive(foundation) && readPointer(live, 0x88) == count &&
        insertFoundingAi(api, manager, foundation->force, newPolicy) &&
        manager[0x88 / 8] == count + 1 &&
        LegionStageNativeValue(journal, live + 0x80, 8, manager[0x80 / 8]) &&
        LegionStageNativeValue(journal, live + 0x88, 8, manager[0x88 / 8])) return 1;
    journal->count = first;
    discardFoundingAi(api, manager);
    return 0;
}

void LegionFinishFoundingAi(LegionFoundation *foundation, const uint8_t *oldRoot,
    uint64_t oldCount, enum LegionCommitResult result)
{
    if (!foundation || !foundation->manager[0x80 / 8]) return;
    if (result == LegionRollbackFailed)
    {
        foundation->blocked = 1;
        return;
    }
    if (result == LegionCommitted || result == LegionCommittedPublicationFailed)
    {
        foundation->manager[0x80 / 8] = (uintptr_t)oldRoot;
        foundation->manager[0x88 / 8] = oldCount;
    }
    discardFoundingAi(&foundation->api, foundation->manager);
}

int LegionPrepareFoundingForce(const LegionFoundationApi *api, const uint8_t *oldSlot,
    uint16_t leader, uint8_t prepared[LEGION_FORCE_RECORD_BYTES])
{
    if (!api || !api->resetForce || !oldSlot || !prepared || oldSlot == prepared ||
        !leader || leader > 6000 || oldSlot[0x10] || oldSlot[0x11]) return 0;

    for (unsigned byte = 0; byte < LEGION_FORCE_RECORD_BYTES; ++byte) prepared[byte] = oldSlot[byte];
    for (unsigned link = 0x1A0; link <= 0x1C0; link += 0x10)
        for (unsigned byte = 0; byte < 8; ++byte) prepared[link + byte] = 0;
    api->resetForce(prepared, 0);

    /* 2A7000 writes the ruler; 2A7013 sets the native initial government state.
       Leave identifiers, historical display color, and native retired handles intact. */
    if (prepared[0x10] || prepared[0x11] || prepared[0x49] != oldSlot[0x49]) return 0;
    for (unsigned byte = 0; byte < 0x10; ++byte)
        if (prepared[byte] != oldSlot[byte]) return 0;
    for (unsigned byte = 0x196; byte < LEGION_FORCE_RECORD_BYTES; ++byte) prepared[byte] = oldSlot[byte];
    prepared[0x10] = (uint8_t)leader;
    prepared[0x11] = (uint8_t)(leader >> 8);
    prepared[0x47] = 9;
    return 1;
}

int LegionJournalFoundingPerson(LegionNativeJournal *journal, const uint8_t *person,
    const LegionFoundingPerson *target, int moveResident)
{
    if (!journal || !person || !target || (moveResident != 0 && moveResident != 1)) return 0;
    uint32_t first = journal->count;
    uint16_t position = (uint16_t)(person[0x11C] | (person[0x11D] << 8));
    if (LegionStageNativeValue(journal, person + 0x118, 1, target->corps) &&
        LegionStageNativeValue(journal, person + 0x11A, 2, target->home) &&
        LegionStageNativeValue(journal, person + 0x11C, 2, moveResident ? target->home : position) &&
        LegionStageNativeValue(journal, person + 0x11E, 1, target->role) &&
        LegionStageNativeValue(journal, person + 0x120, 1, target->loyalty)) return 1;
    journal->count = first;
    return 0;
}

static uint16_t personHome(const uint8_t *person)
{
    return (uint16_t)(person[0x11A] | (person[0x11B] << 8));
}

int LegionPrepareFoundingPerson(const LegionFoundationApi *api, const uint8_t *person,
    const uint8_t *calendar, int detachedTransferVerified, LegionFoundingPerson *target)
{
    if (!api || !api->setRole || !api->setHome || !api->setCorps || !api->rulerLoyalty ||
        !person || !calendar || !target || !target->role || target->role > 4 ||
        !target->corps || target->corps >= LEGION_NATIVE_SLOTS || !target->home || target->home > 61)
        return 0;
    union { uint64_t alignment; uint8_t person[0x200]; } detached;
    for (unsigned i = 0; i < sizeof detached.person; ++i) detached.person[i] = person[i];
    if (detached.person[0x11E] != target->role) api->setRole(detached.person, target->role);
    if (detached.person[0x118] != target->corps)
    {
        if (!detachedTransferVerified) return 0;
        api->setCorps(detached.person, target->corps);
    }
    if (personHome(detached.person) != target->home)
        api->setHome(detached.person, target->home <= 51 ? 5 : 6,
            target->home <= 51 ? target->home : target->home - 51);

    if (detached.person[0x11E] != target->role || detached.person[0x118] != target->corps ||
        personHome(detached.person) != target->home) return 0;
    if (target->role == 1 && person[0x11E] != 1)
    {
        int value = api->rulerLoyalty(detached.person, calendar, 0);
        if (value != 250) return 0;
        target->loyalty = (person[0x120] == 255 || (person[0x197] & 0x20)) ? 255 : (uint8_t)value;
    }
    else if (person[0x120] == 255 || (person[0x197] & 0x20)) target->loyalty = person[0x120];
    for (unsigned i = 0; i < sizeof detached.person; ++i)
    {
        if (i == 0x118 || i == 0x11A || i == 0x11B || i == 0x11E) continue;
        if (detached.person[i] != person[i]) return 0;
    }
    return 1;
}

static uint16_t returnWord(const uint8_t *object, uint32_t offset)
{
    return (uint16_t)(object[offset] | (object[offset + 1] << 8));
}

int LegionJournalFoundingReturn(LegionNativeJournal *journal, const uint8_t *unit,
    uint16_t oldCity, uint16_t newCity)
{
    if (!journal || !unit || !oldCity || oldCity > LEGION_WORLD_TOWNS ||
        !newCity || newCity > LEGION_WORLD_TOWNS || oldCity == newCity ||
        (unit[0x10] != 1 && unit[0x10] != 2) || (unit[0x37] != 2 && unit[0x37] != 11) ||
        unit[0x38] != 5 || returnWord(unit, 0x3A) != oldCity || unit[0x3C] != 0xFF ||
        unit[0x140]) return 0;
    uint32_t first = journal->count;
    /* Preserve the unit itself. 2B76B0's city-target branch resets these route
       words and replaces the target. Task dispatch remains the engine's job. */
    for (unsigned i = 0; i < 0x200; i += 4)
    {
        uint32_t planned = returnWord(unit, i) | ((uint32_t)returnWord(unit, i + 2) << 16);
        if (i == 0x2C || i == 0x30) planned = UINT32_C(0xBD10BD10);
        if (i == 0x34 || i == 0x48) planned = (planned & UINT32_C(0xFFFF0000)) | 48400u;
        if (i == 0x38) planned = (planned & 0xFFFFu) | ((uint32_t)newCity << 16);
        if (LegionStageNativeValue(journal, unit + i, 4, planned)) continue;
        journal->count = first;
        return 0;
    }
    return 1;
}

int LegionJournalFoundingReturnGroup(LegionNativeJournal *journal, const uint8_t *group,
    uint16_t oldCity, uint16_t newCity)
{
    if (!journal || !group || !oldCity || oldCity > LEGION_WORLD_TOWNS ||
        !newCity || newCity > LEGION_WORLD_TOWNS || oldCity == newCity ||
        (returnWord(group, 0x14) != 0 && returnWord(group, 0x14) != 12) ||
        returnWord(group, 0x16) != oldCity || group[0x38])
        return 0;
    for (unsigned i = 0x18; i < 0x2C; i += 2)
        if (returnWord(group, i) != 48400) return 0;
    uint32_t first = journal->count;
    for (unsigned i = 0; i < 0x40; i += 2)
    {
        uint16_t planned = i == 0x16 ? newCity : returnWord(group, i);
        if (LegionStageNativeValue(journal, group + i, 2, planned)) continue;
        journal->count = first;
        return 0;
    }
    return 1;
}
