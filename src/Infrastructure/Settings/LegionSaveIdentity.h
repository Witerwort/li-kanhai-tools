#ifndef KANHAI_LEGION_SAVE_IDENTITY_H
#define KANHAI_LEGION_SAVE_IDENTITY_H

#include "LegionIdentity.h"
#include "LegionSave.h"

typedef enum
{
    LegionSaveIdentityInvalid,
    LegionSaveIdentityLegacyUnbound,
    LegionSaveIdentityBound
} LegionSaveIdentityResult;

uint32_t LegionSaveIdentityBytes(const LegionState *state, const LegionIdentity *identity);
uint32_t LegionSaveIdentityEncode(const LegionState *state, const LegionIdentity *identity,
    uint8_t *output, uint32_t capacity);
/* Both outputs are scratch. The native host still has to validate the loaded objects
   and assign a fresh successful-load epoch before publishing either output. */
LegionSaveIdentityResult LegionSaveIdentityDecode(LegionState *state, LegionIdentity *identity,
    const uint8_t *input, uint32_t length);

#endif
