#ifndef KANHAI_LEGION_SAVE_H
#define KANHAI_LEGION_SAVE_H

#include <stddef.h>
#include <stdint.h>
#include "LegionState.h"
#include "LegionIdentity.h"

#define LEGION_SAVE_MAX_PAYLOAD 65536u
#define LEGION_SAVE_MAX_EXTENSION (LEGION_SAVE_MAX_PAYLOAD + 88u)

typedef struct
{
    const uint8_t *data;
    size_t size;
} LegionSaveBytes;

/* The serializer must supply the original header and exact native body ending at 105.
   The suffix starts at the original read cursor after 105, before native stream finalization. */
typedef struct
{
    LegionSaveBytes header;
    LegionSaveBytes body;
    LegionSaveBytes suffix;
} LegionSaveView;

typedef int (*LegionSaveHash)(LegionSaveBytes first, LegionSaveBytes second, uint8_t digest[32]);

typedef enum
{
    LegionSaveMissing,
    LegionSaveReady,
    LegionSaveInvalid
} LegionSaveResult;

/* Returns only the bytes to append after the existing suffix, or zero on failure.
   The caller owns scratch output and must discard it on failure. It must not alias inputs. */
size_t LegionSaveAppend(LegionSaveView view, const uint8_t *payload, size_t payloadLength,
    uint8_t *output, size_t capacity, LegionSaveHash hash);

/* Missing provides no evidence of a new campaign. Ready borrows a span from the original suffix.
   The caller still has to validate the state codec and await successful native load. */
LegionSaveResult LegionSaveRead(LegionSaveView view, const uint8_t **payload,
    size_t *payloadLength, LegionSaveHash hash);

/* Native bridge. Only use these entry points with the checked 2.7/2.8 signatures.
   The host owns the state scratch, allocator and serialization lifetime. */
typedef struct
{
    void *(*allocate)(size_t);
    void (*release)(void *);
    uint8_t (*write)(void *, const void *, uint32_t);
    LegionSaveHash hash;
} LegionSaveNativeIo;

/* Stage before 3A5C60 consumes the cursor, after native parse and status checks.
   The host commits staged only after the entire native load succeeds. */
LegionSaveResult LegionSaveStageNativeLoad(const void *stream, int nativeStatus,
    uint32_t headerLength, LegionState *staged, LegionSaveHash hash);

/* Call after 2E7360 returns to 2F7268's caller and before native compression.
   On failure marks stream error so native save takes its existing failure path. */
int LegionSaveAppendNative(void *stream, uint32_t headerLength, const LegionState *state,
    const LegionSaveNativeIo *io);

typedef struct
{
    void *host;
    LegionState *staged;
    LegionSaveNativeIo io;
    /* Return -1 to prevent erasing history, 0 for an ordinary save, 1 with a bound state. */
    int (*selectWrite)(void *host, const LegionState **state);
    /* Finalize must subsequently be complemented by the host's stable world check. */
    void (*stageRead)(void *host, LegionSaveResult result, const LegionState *state);
    uint8_t (*finalizeRead)(void *stream);
    void (*serializeWorld)(void *saveContext, void *stream);
    uint8_t (*compress)(void *stream, uint32_t headerLength);
    uint8_t (*commit)(void *stream);
    LegionIdentity *decodeIdentity;
    const LegionIdentity *writeIdentity;
    int *decodedBound;
} LegionSaveHooks;

uint8_t LegionSaveHookRead(void *stream, const void *saveContext, const LegionSaveHooks *hooks);
enum LegionSaveWriteResult
{
    LegionSaveWriteOrdinary = 0,
    LegionSaveWriteAppended = 1,
    LegionSaveWriteFailed = -1
};

/* Appended and failed streams both need guarded compression and commit. */
int LegionSaveHookWrite(void *saveContext, void *stream, const LegionSaveHooks *hooks);
uint8_t LegionSaveHookCompress(void *stream, uint32_t headerLength, const LegionSaveHooks *hooks);
uint8_t LegionSaveHookCommit(void *stream, const LegionSaveHooks *hooks);

void LegionSaveRejectNativeWrite(void *stream);

#endif
