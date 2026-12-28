#include "LegionSaveIdentity.h"

#include <string.h>

enum { PrefixBytes = 12 };
static const uint8_t magic[] = { 'L', 'S', 'I', '2' };

static void store32(uint8_t *data, uint32_t value)
{
    for (unsigned i = 0; i < 4; ++i)
        data[i] = (uint8_t)(value >> (i * 8));
}

static uint32_t load32(const uint8_t *data)
{
    uint32_t value = 0;
    for (unsigned i = 0; i < 4; ++i)
        value |= (uint32_t)data[i] << (i * 8);
    return value;
}

uint32_t LegionSaveIdentityBytes(const LegionState *state, const LegionIdentity *identity)
{
    const uint32_t overhead = PrefixBytes + LegionIdentityWireBytes;
    uint32_t length = state && identity && identity->loadEpoch ? LegionStateBytes(state) : 0;
    return length && length <= LEGION_SAVE_MAX_PAYLOAD - overhead ? length + overhead : 0;
}

uint32_t LegionSaveIdentityEncode(const LegionState *state, const LegionIdentity *identity,
    uint8_t *output, uint32_t capacity)
{
    uint32_t length = LegionSaveIdentityBytes(state, identity);
    if (!output || !length || length > capacity)
        return 0;
    uint32_t stateLength = length - PrefixBytes - LegionIdentityWireBytes;
    if (LegionEncodeState(state, output + PrefixBytes, stateLength) != stateLength ||
        LegionIdentityEncode(identity, output + PrefixBytes + stateLength,
            LegionIdentityWireBytes) != LegionIdentityWireBytes)
        return 0;
    memcpy(output, magic, sizeof magic);
    store32(output + 4, stateLength);
    store32(output + 8, LegionIdentityWireBytes);
    return length;
}

LegionSaveIdentityResult LegionSaveIdentityDecode(LegionState *state, LegionIdentity *identity,
    const uint8_t *input, uint32_t length)
{
    if (!state || !identity || !input || length < sizeof magic || length > LEGION_SAVE_MAX_PAYLOAD)
        return LegionSaveIdentityInvalid;
    if (memcmp(input, magic, sizeof magic))
    {
        memset(identity, 0, sizeof *identity);
        return LegionDecodeState(state, input, length) ? LegionSaveIdentityLegacyUnbound :
            LegionSaveIdentityInvalid;
    }
    if (length <= PrefixBytes + LegionIdentityWireBytes)
        return LegionSaveIdentityInvalid;
    uint32_t stateLength = load32(input + 4);
    if (load32(input + 8) != LegionIdentityWireBytes ||
        stateLength != length - PrefixBytes - LegionIdentityWireBytes ||
        !LegionDecodeState(state, input + PrefixBytes, stateLength) ||
        !LegionIdentityDecode(identity, input + PrefixBytes + stateLength, LegionIdentityWireBytes))
        return LegionSaveIdentityInvalid;
    return LegionSaveIdentityBound;
}
