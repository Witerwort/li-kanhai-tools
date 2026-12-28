#include "LegionIdentity.h"

static const uint32_t activeBit = UINT32_C(0x80000000);
static const uint32_t serialMask = UINT32_C(0x7FFFFFFF);

static uint16_t legacyPersonIndex(uint16_t id)
{
    if (id >= 1 && id <= 1000) return id;
    if (id >= 2001 && id <= 2100) return (uint16_t)(id - 1000);
    if (id >= 3001 && id <= 3150) return (uint16_t)(id - 1900);
    if (id >= 4001 && id <= 4200) return (uint16_t)(id - 2750);
    if (id >= 5001 && id <= 5200) return (uint16_t)(id - 3650);
    return 0;
}

static uint32_t indexOf(enum LegionObjectKind kind, uint16_t slot)
{
    if (!slot) return 0;
    switch (kind)
    {
    case LegionForceObject:
        return slot < LEGION_NATIVE_SLOTS ? slot : 0;
    case LegionCorpsObject:
        return slot < LEGION_NATIVE_SLOTS ? LEGION_NATIVE_SLOTS + slot : 0;
    case LegionTownObject:
        return slot <= LEGION_WORLD_TOWNS ? 2 * LEGION_NATIVE_SLOTS + slot : 0;
    case LegionPersonObject:
    {
        uint16_t index = LegionNativePersonIndex(slot);
        return index ? 3 * LEGION_NATIVE_SLOTS + index : 0;
    }
    case LegionUnitObject:
        return slot <= LEGION_WORLD_UNITS ? 3 * LEGION_NATIVE_SLOTS + LEGION_WORLD_PEOPLE + slot : 0;
    default:
        return 0;
    }
}

static int validEpoch(const LegionIdentity *identity, uint32_t epoch)
{
    return identity && !identity->legacyAliased && epoch && epoch == identity->loadEpoch;
}

int LegionIdentityMatchesSlot(const LegionIdentity *identity, enum LegionObjectKind kind,
    uint16_t slot, int active)
{
    uint32_t index = indexOf(kind, slot);
    return identity && !identity->legacyAliased && index && !!(identity->slots[index] & activeBit) == !!active;
}

int LegionIdentityKnowsHandle(const LegionIdentity *identity, enum LegionObjectKind kind,
    uint64_t handle)
{
    if (!handle) return 1;
    uint32_t index = indexOf(kind, (uint16_t)(handle >> 32)), serial = (uint32_t)handle;
    return identity && !identity->legacyAliased && index && (handle >> 48) == (uint64_t)kind && serial &&
        serial <= (identity->slots[index] & serialMask);
}

int LegionIdentityObserve(LegionIdentity *identity, uint32_t epoch, enum LegionObjectKind kind,
    uint16_t slot, int active)
{
    uint32_t index = indexOf(kind, slot);
    if (!index || !validEpoch(identity, epoch)) return 0;
    uint32_t value = identity->slots[index];
    if (active)
    {
        if (value & activeBit) return 1;
        if (value == serialMask) return 0;
        identity->slots[index] = activeBit | (value + 1);
    }
    else identity->slots[index] = value & serialMask;
    return 1;
}

uint32_t LegionIdentityGeneration(const LegionIdentity *identity, uint32_t epoch,
    enum LegionObjectKind kind, uint16_t slot)
{
    uint32_t index = indexOf(kind, slot);
    if (!index || !validEpoch(identity, epoch)) return 0;
    uint32_t value = identity->slots[index];
    return value & activeBit ? value & serialMask : 0;
}

uint32_t LegionIdentityNextForce(const LegionIdentity *identity, uint32_t epoch, uint16_t slot)
{
    if (!slot || slot >= LEGION_NATIVE_SLOTS || !validEpoch(identity, epoch)) return 0;
    uint32_t value = identity->slots[slot];
    return value < serialMask ? value + 1 : 0;
}

int LegionIdentityMarkNativeChange(LegionIdentity *identity, uint32_t epoch, uint16_t slot,
    uint32_t nativeTurn)
{
    if (!slot || slot >= LEGION_NATIVE_SLOTS || !validEpoch(identity, epoch) || nativeTurn == UINT32_MAX)
        return 0;
    identity->changed[slot] = nativeTurn + 1;
    return 1;
}

int LegionIdentityNativeChange(const LegionIdentity *identity, uint32_t epoch, uint16_t slot,
    uint32_t nativeTurn)
{
    if (!slot || slot >= LEGION_NATIVE_SLOTS || !validEpoch(identity, epoch) || nativeTurn == UINT32_MAX)
        return -1;
    return identity->changed[slot] == nativeTurn + 1;
}

int LegionIdentityBegin(LegionIdentity *identity, const LegionIdentity *restored, uint32_t newEpoch)
{
    if (!identity || !newEpoch || newEpoch <= identity->loadEpoch) return 0;
    for (uint32_t i = 0; i < LegionIdentitySlots; ++i)
        identity->slots[i] = restored ? restored->slots[i] : 0;
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i)
        identity->changed[i] = restored ? restored->changed[i] : 0;
    identity->loadEpoch = newEpoch;
    identity->legacyAliased = restored ? restored->legacyAliased : 0;
    return 1;
}

static void put(uint8_t *bytes, uint32_t value)
{
    for (unsigned i = 0; i < 4; ++i) bytes[i] = (uint8_t)(value >> (8 * i));
}

static uint32_t take(const uint8_t *bytes)
{
    uint32_t value = 0;
    for (unsigned i = 0; i < 4; ++i) value |= (uint32_t)bytes[i] << (8 * i);
    return value;
}

uint32_t LegionIdentityEncode(const LegionIdentity *identity, uint8_t *output, uint32_t capacity)
{
    if (!identity || !identity->loadEpoch || !output || capacity < LegionIdentityWireBytes) return 0;
    put(output, identity->legacyAliased ? UINT32_C(0x4947454C) : UINT32_C(0x3247454C)); /* LEGI / LEG2 */
    put(output + 4, LegionIdentityWireBytes);
    uint8_t *cursor = output + 8;
    for (uint32_t i = 0; i < LegionIdentitySlots; ++i, cursor += 4) put(cursor, identity->slots[i]);
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i, cursor += 4) put(cursor, identity->changed[i]);
    return LegionIdentityWireBytes;
}

int LegionIdentityDecode(LegionIdentity *scratch, const uint8_t *input, uint32_t size)
{
    if (!scratch || !input || size != LegionIdentityWireBytes ||
        take(input + 4) != size) return 0;
    uint32_t format = take(input);
    if (format != UINT32_C(0x4947454C) && format != UINT32_C(0x3247454C)) return 0;
    int legacy = format == UINT32_C(0x4947454C);
    enum { PersonBase = 3 * LEGION_NATIVE_SLOTS, LegacyOverlapStart = 1351, LegacyOverlapEnd = 1450 };
    const uint8_t *cursor = input + 8;
    scratch->loadEpoch = 0;
    scratch->legacyAliased = 0;
    for (uint32_t i = 0; i < LegionIdentitySlots; ++i, cursor += 4)
    {
        uint32_t value = take(cursor);
        if (value == activeBit ||
            (value && (i == 0 || i == LEGION_NATIVE_SLOTS || i == 2 * LEGION_NATIVE_SLOTS ||
                i == 3 * LEGION_NATIVE_SLOTS))) return 0;
        if (legacy && i > PersonBase + 1550 && i <= PersonBase + LEGION_WORLD_PEOPLE && value)
            return 0;
        if (legacy && i >= PersonBase + LegacyOverlapStart && i <= PersonBase + LegacyOverlapEnd && value)
            scratch->legacyAliased = 1;
        scratch->slots[i] = value;
    }
    if (legacy && !scratch->legacyAliased)
    {
        static const uint16_t ranges[][2] = { {1,1000}, {2001,2100}, {3001,3150}, {4001,4200}, {5001,5200} };
        const uint8_t *personWire = input + 8 + 4 * PersonBase;
        for (uint32_t r = 0; r < sizeof ranges / sizeof ranges[0]; ++r)
            for (uint16_t id = ranges[r][0]; id <= ranges[r][1]; ++id)
                scratch->slots[PersonBase + LegionNativePersonIndex(id)] = take(personWire + 4 * legacyPersonIndex(id));
    }
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i, cursor += 4)
        scratch->changed[i] = take(cursor);
    return scratch->changed[0] == 0;
}

int LegionIdentityReconcile(LegionIdentity *staged, const LegionIdentity *before,
    const LegionIdentity *census)
{
    if (!staged || !before || !census || before->legacyAliased || census->legacyAliased || !before->loadEpoch ||
        census->loadEpoch != before->loadEpoch || staged == census)
        return 0;

    for (uint32_t i = 0; i < LegionIdentitySlots; ++i)
        if ((census->slots[i] & activeBit) && !(before->slots[i] & activeBit) &&
            (before->slots[i] & serialMask) == serialMask)
            return 0;
    for (uint32_t i = 0; i < LegionIdentitySlots; ++i)
    {
        uint32_t value = before->slots[i];
        if (!(census->slots[i] & activeBit))
            staged->slots[i] = value & serialMask;
        else if (!(value & activeBit))
            staged->slots[i] = activeBit | (value + 1);
        else
            staged->slots[i] = value;
    }
    for (uint32_t i = 0; i < LEGION_NATIVE_SLOTS; ++i)
        staged->changed[i] = before->changed[i];
    staged->loadEpoch = before->loadEpoch;
    staged->legacyAliased = 0;
    return 1;
}
