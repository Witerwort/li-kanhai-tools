#include "LegionSave.h"
#include "LegionSaveIdentity.h"

#include <string.h>

enum
{
    SaveHeaderSize = 0x126,
    MaxBodySize = 32 * 1024 * 1024,
    MaxAlliancePayload = 2 * 1024 * 1024,
    VersionOffset = 12,
    BodySizeOffset = 16,
    PayloadSizeOffset = 20,
    BodyDigestOffset = 24,
    PayloadOffset = 56,
    DigestSize = 32
};

static const uint8_t saveMagic[16] = "SN14SVEXVER0000";
static const uint8_t nativeEnd[] = { 101, 0, 0, 0, 102, 0, 0, 0, 104, 0, 0, 0, 105, 0, 0, 0 };
static const uint8_t allianceMagic[] = "KANHAI-EXILE";
static const uint8_t legionMagic[] = "KANHAI-LEGIO";

static uint32_t read32(const uint8_t *data)
{
    return (uint32_t)data[0] | ((uint32_t)data[1] << 8) |
        ((uint32_t)data[2] << 16) | ((uint32_t)data[3] << 24);
}

static void write32(uint8_t *data, uint32_t value)
{
    data[0] = (uint8_t)value;
    data[1] = (uint8_t)(value >> 8);
    data[2] = (uint8_t)(value >> 16);
    data[3] = (uint8_t)(value >> 24);
}

static int viewValid(LegionSaveView view)
{
    return view.header.data && view.header.size == SaveHeaderSize && read32(view.header.data) == 92 &&
        !memcmp(view.header.data + 4, saveMagic, sizeof saveMagic) &&
        view.body.data && view.body.size >= 4 + sizeof nativeEnd && view.body.size <= MaxBodySize &&
        read32(view.body.data) == 92 &&
        !memcmp(view.body.data + view.body.size - sizeof nativeEnd, nativeEnd, sizeof nativeEnd) &&
        (view.suffix.data || !view.suffix.size) && view.suffix.size <= MaxBodySize - view.body.size;
}

static size_t validatedFrame(LegionSaveView view, const uint8_t magic[12], size_t maxPayload,
    LegionSaveHash hash)
{
    const uint8_t *frame = view.suffix.data;
    if (view.suffix.size < PayloadOffset + DigestSize || memcmp(frame, magic, 12) ||
        read32(frame + VersionOffset) != 1 || read32(frame + BodySizeOffset) != view.body.size)
        return 0;
    size_t payloadSize = read32(frame + PayloadSizeOffset);
    if (!payloadSize || payloadSize > maxPayload || payloadSize > view.suffix.size - PayloadOffset - DigestSize)
        return 0;

    size_t digestOffset = PayloadOffset + payloadSize;
    LegionSaveBytes framePrefix = { frame, digestOffset };
    LegionSaveBytes empty = { NULL, 0 };
    uint8_t digest[DigestSize];
    if (!hash(view.header, view.body, digest) || memcmp(frame + BodyDigestOffset, digest, sizeof digest) ||
        !hash(framePrefix, empty, digest) || memcmp(frame + digestOffset, digest, sizeof digest))
        return 0;
    return digestOffset + DigestSize;
}

static int skipAllianceFrame(LegionSaveView *view, LegionSaveHash hash)
{
    if (view->suffix.size < VersionOffset ||
        memcmp(view->suffix.data, allianceMagic, VersionOffset))
        return 1;
    size_t length = validatedFrame(*view, allianceMagic, MaxAlliancePayload, hash);
    if (!length)
        return 0;
    view->suffix.data += length;
    view->suffix.size -= length;
    return 1;
}

size_t LegionSaveAppend(LegionSaveView view, const uint8_t *payload, size_t payloadLength,
    uint8_t *output, size_t capacity, LegionSaveHash hash)
{
    if (!hash || !payload || !payloadLength || payloadLength > LEGION_SAVE_MAX_PAYLOAD || !output ||
        !viewValid(view))
        return 0;
    size_t length = PayloadOffset + payloadLength + DigestSize;
    if (length > capacity || length > MaxBodySize - view.body.size - view.suffix.size ||
        !skipAllianceFrame(&view, hash) || view.suffix.size)
        return 0;

    memcpy(output, legionMagic, VersionOffset);
    write32(output + VersionOffset, 1);
    write32(output + BodySizeOffset, (uint32_t)view.body.size);
    write32(output + PayloadSizeOffset, (uint32_t)payloadLength);
    if (!hash(view.header, view.body, output + BodyDigestOffset))
        return 0;
    memcpy(output + PayloadOffset, payload, payloadLength);
    LegionSaveBytes framePrefix = { output, PayloadOffset + payloadLength };
    LegionSaveBytes empty = { NULL, 0 };
    return hash(framePrefix, empty, output + framePrefix.size) ? length : 0;
}

LegionSaveResult LegionSaveRead(LegionSaveView view, const uint8_t **payload,
    size_t *payloadLength, LegionSaveHash hash)
{
    if (!payload || !payloadLength)
        return LegionSaveInvalid;
    *payload = NULL;
    *payloadLength = 0;
    if (!hash || !viewValid(view) || !skipAllianceFrame(&view, hash))
        return LegionSaveInvalid;
    if (!view.suffix.size)
        return LegionSaveMissing;
    size_t length = validatedFrame(view, legionMagic, LEGION_SAVE_MAX_PAYLOAD, hash);
    if (!length || length != view.suffix.size)
        return LegionSaveInvalid;
    *payload = view.suffix.data + PayloadOffset;
    *payloadLength = length - PayloadOffset - DigestSize;
    return LegionSaveReady;
}

enum
{
    StreamMode = 0x20,
    StreamCurrentBytes = 0x28,
    StreamCursor = 0x30,
    StreamEnd = 0x38,
    StreamBase = 0x40,
    StreamError = 0x50,
    StreamBlockBegin = 0x58,
    StreamBlockEnd = 0x60,
    StreamLengthBegin = 0x70,
    StreamLengthEnd = 0x78,
    StreamByteSwap = 0x8f,
    MaxBlocks = 128
};

static uintptr_t streamAddress(const uint8_t *stream, size_t offset)
{
    uintptr_t address;
    memcpy(&address, stream + offset, sizeof address);
    return address;
}

static LegionSaveResult stageNativeLoad(const void *nativeStream, int nativeStatus,
    uint32_t headerLength, LegionState *staged, LegionSaveHash hash, LegionIdentity *identity, int *bound)
{
    if (bound) *bound = 0;
    const uint8_t *stream = nativeStream;
    if (!stream || nativeStatus || !staged || headerLength != SaveHeaderSize ||
        read32(stream + StreamMode) != 1 || read32(stream + StreamError) || stream[StreamByteSwap])
        return LegionSaveInvalid;
    uintptr_t base = streamAddress(stream, StreamBase);
    uintptr_t cursor = streamAddress(stream, StreamCursor);
    uintptr_t end = streamAddress(stream, StreamEnd);
    if (!base || cursor < base || end < cursor || cursor - base < headerLength ||
        end - base > SaveHeaderSize + MaxBodySize)
        return LegionSaveInvalid;
    LegionSaveView view = {
        { (const uint8_t *)base, headerLength },
        { (const uint8_t *)(base + headerLength), cursor - base - headerLength },
        { (const uint8_t *)cursor, end - cursor }
    };
    const uint8_t *payload;
    size_t payloadLength;
    LegionSaveResult result = LegionSaveRead(view, &payload, &payloadLength, hash);
    if (result == LegionSaveReady)
    {
        if (!identity)
            return LegionDecodeState(staged, payload, (uint32_t)payloadLength) ? result : LegionSaveInvalid;
        LegionSaveIdentityResult decoded = LegionSaveIdentityDecode(staged, identity, payload, (uint32_t)payloadLength);
        if (bound) *bound = decoded == LegionSaveIdentityBound;
        if (decoded == LegionSaveIdentityInvalid)
            return LegionSaveInvalid;
    }
    return result;
}

LegionSaveResult LegionSaveStageNativeLoad(const void *stream, int nativeStatus,
    uint32_t headerLength, LegionState *staged, LegionSaveHash hash)
{
    return stageNativeLoad(stream, nativeStatus, headerLength, staged, hash, NULL, NULL);
}

static size_t nativeBlockCount(const uint8_t *stream)
{
    uintptr_t begin = streamAddress(stream, StreamBlockBegin);
    uintptr_t end = streamAddress(stream, StreamBlockEnd);
    uintptr_t lengths = streamAddress(stream, StreamLengthBegin);
    uintptr_t lengthsEnd = streamAddress(stream, StreamLengthEnd);
    if (!begin || !lengths || end <= begin || lengthsEnd < lengths ||
        (end - begin) % sizeof(uintptr_t) || (lengthsEnd - lengths) % sizeof(uint32_t))
        return 0;
    size_t count = (end - begin) / sizeof(uintptr_t);
    return count <= MaxBlocks && count == (lengthsEnd - lengths) / sizeof(uint32_t) ? count : 0;
}

static size_t nativeBlockLength(const uint8_t *stream, size_t index, size_t blockCount)
{
    const uint8_t *lengths = (const uint8_t *)streamAddress(stream, StreamLengthBegin);
    return index + 1 == blockCount ? read32(stream + StreamCurrentBytes) :
        read32(lengths + index * sizeof(uint32_t));
}

static uint8_t *copyNativeBlocks(const uint8_t *stream, size_t *length, const LegionSaveNativeIo *io)
{
    size_t count = nativeBlockCount(stream);
    if (!count)
        return NULL;
    const uint8_t *addresses = (const uint8_t *)streamAddress(stream, StreamBlockBegin);
    uintptr_t base = streamAddress(stream, StreamBase);
    uintptr_t cursor = streamAddress(stream, StreamCursor);
    uintptr_t end = streamAddress(stream, StreamEnd);
    size_t limit = SaveHeaderSize + MaxBodySize;
    if (!base || base > cursor || cursor > end ||
        streamAddress(addresses, (count - 1) * sizeof(uintptr_t)) != base ||
        cursor - base != nativeBlockLength(stream, count - 1, count))
        return NULL;
    size_t total = 0;
    for (size_t i = 0; i < count; ++i)
    {
        size_t bytes = nativeBlockLength(stream, i, count);
        if (!streamAddress(addresses, i * sizeof(uintptr_t)) || bytes > limit - total)
            return NULL;
        total += bytes;
    }
    if (total < SaveHeaderSize + 4 + sizeof nativeEnd)
        return NULL;
    uint8_t *copy = io->allocate(total);
    if (!copy)
        return NULL;
    size_t position = 0;
    for (size_t i = 0; i < count; ++i)
    {
        size_t bytes = nativeBlockLength(stream, i, count);
        memcpy(copy + position, (const void *)streamAddress(addresses, i * sizeof(uintptr_t)), bytes);
        position += bytes;
    }
    *length = total;
    return copy;
}

static int appendNative(void *nativeStream, uint32_t headerLength, const LegionState *state,
    const LegionSaveNativeIo *io, const LegionIdentity *identity)
{
    uint8_t *stream = nativeStream;
    if (!stream || read32(stream + StreamError))
        return 0;
    int success = 0;
    if (headerLength == SaveHeaderSize && read32(stream + StreamMode) == 0 &&
        !stream[StreamByteSwap] && state && io && io->allocate && io->release && io->write && io->hash)
    {
        size_t length;
        uint8_t *native = copyNativeBlocks(stream, &length, io);
        if (native)
        {
            uint32_t payloadLength = identity ? LegionSaveIdentityBytes(state, identity) : LegionStateBytes(state);
            if (payloadLength && payloadLength <= LEGION_SAVE_MAX_PAYLOAD)
            {
                size_t workspaceLength = 2u * payloadLength + PayloadOffset + DigestSize;
                uint8_t *workspace = io->allocate(workspaceLength);
                if (workspace)
                {
                    LegionSaveView view = {
                        { native, headerLength },
                        { native + headerLength, length - headerLength },
                        { NULL, 0 }
                    };
                    uint8_t *extension = workspace + payloadLength;
                    uint32_t encoded = identity ? LegionSaveIdentityEncode(state, identity, workspace, payloadLength) :
                        LegionEncodeState(state, workspace, payloadLength);
                    if (encoded == payloadLength)
                    {
                        size_t bytes = LegionSaveAppend(view, workspace, payloadLength, extension,
                            workspaceLength - payloadLength, io->hash);
                        if (bytes)
                            success = io->write(stream, extension, (uint32_t)bytes) != 0;
                    }
                    io->release(workspace);
                }
            }
            io->release(native);
        }
    }
    if (!success)
        write32(stream + StreamError, 1);
    return success;
}

int LegionSaveAppendNative(void *stream, uint32_t headerLength, const LegionState *state,
    const LegionSaveNativeIo *io)
{
    return appendNative(stream, headerLength, state, io, NULL);
}

enum
{
    ContextHeaderLength = 0x1c,
    ContextStatus = 0x24,
    ContextCompressed = 0x28
};

uint8_t LegionSaveHookRead(void *stream, const void *saveContext, const LegionSaveHooks *hooks)
{
    const uint8_t *context = saveContext;
    uint32_t status = read32(context + ContextStatus);
    LegionSaveResult result = LegionSaveMissing;
    if (hooks->decodedBound) *hooks->decodedBound = 0;
    if (!status && read32(context + ContextCompressed))
    {
        uint32_t headerLength = read32(context + ContextHeaderLength);
        if (headerLength == SaveHeaderSize)
            result = stageNativeLoad(stream, 0, headerLength, hooks->staged, hooks->io.hash,
                hooks->decodeIdentity, hooks->decodedBound);
    }
    uint8_t done = hooks->finalizeRead(stream);
    if (done && !status && !read32((const uint8_t *)stream + StreamError) && hooks->stageRead)
        hooks->stageRead(hooks->host, result, result == LegionSaveReady ? hooks->staged : NULL);
    return done;
}

void LegionSaveRejectNativeWrite(void *stream)
{
    if (stream) write32((uint8_t *)stream + StreamError, 1);
}

int LegionSaveHookWrite(void *saveContext, void *stream, const LegionSaveHooks *hooks)
{
    const uint8_t *context = saveContext;
    hooks->serializeWorld(saveContext, stream);
    if (read32(context + ContextStatus) || read32((const uint8_t *)stream + StreamError) || !hooks->selectWrite)
        return LegionSaveWriteOrdinary;
    const LegionState *state = NULL;
    int selected = hooks->selectWrite(hooks->host, &state);
    if (selected == 0)
        return LegionSaveWriteOrdinary;
    if (selected != 1 || !read32(context + ContextCompressed))
        write32((uint8_t *)stream + StreamError, 1);
    else if (appendNative(stream, read32(context + ContextHeaderLength), state, &hooks->io, hooks->writeIdentity))
        return LegionSaveWriteAppended;
    return LegionSaveWriteFailed;
}

uint8_t LegionSaveHookCompress(void *stream, uint32_t headerLength, const LegionSaveHooks *hooks)
{
    if (read32((const uint8_t *)stream + StreamError))
        return 0;
    uint8_t compressed = hooks->compress(stream, headerLength);
    if (!compressed)
        write32((uint8_t *)stream + StreamError, 1);
    return compressed;
}

uint8_t LegionSaveHookCommit(void *stream, const LegionSaveHooks *hooks)
{
    return read32((const uint8_t *)stream + StreamError) ? 0 : hooks->commit(stream);
}
