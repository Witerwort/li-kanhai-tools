#include "LegionSaveBridge.h"

#include <intrin.h>
#include <string.h>

enum
{
    GetModuleHandleWImport = 0x123C4D8,
    GetProcAddressImport = 0x123C318,
    FreeLibraryImport = 0x123C310,
    GetProcessHeapImport = 0x123C558,
    HeapAllocImport = 0x123C610,
    HeapFreeImport = 0x123C618,
    WorldPointer = 0x1FC91C0,
    NativeReadFinalize = 0x3A5C60,
    NativeWriteWorld = 0x2E7360,
    NativeWrite = 0x3A8D40,
    NativeCompress = 0x3A7D30,
    NativeCommit = 0x3A6330,
    SearchSystem32 = 0x800
};

typedef void *(*ModuleHandle)(const wchar_t *);
typedef void *(*FindExport)(void *, const char *);
typedef void *(*LoadLibraryEx)(const wchar_t *, void *, uint32_t);
typedef int (*ReleaseLibrary)(void *);
typedef void *(*GetHeap)(void);
typedef void *(*AllocateHeap)(void *, uint32_t, size_t);
typedef int (*ReleaseHeap)(void *, uint32_t, void *);

typedef int32_t (*OpenAlgorithm)(void **, const wchar_t *, const wchar_t *, uint32_t);
typedef int32_t (*CreateHash)(void *, void **, void *, uint32_t, void *, uint32_t, uint32_t);
typedef int32_t (*AddHashData)(void *, const void *, uint32_t, uint32_t);
typedef int32_t (*FinishHash)(void *, uint8_t *, uint32_t, uint32_t);
typedef int32_t (*DestroyHash)(void *);
typedef int32_t (*CloseAlgorithm)(void *, uint32_t);

static const uint8_t *gameImage(void)
{
    const uint8_t *peb = (const uint8_t *)(uintptr_t)__readgsqword(0x60);
    return *(const uint8_t *const *)(peb + 0x10);
}

static const void *worldAt(const LegionSaveBridge *bridge)
{
    return *(const void *const *)(bridge->image + WorldPointer);
}

void *LegionBridgeAllocate(size_t size)
{
    const uint8_t *image = gameImage();
    GetHeap heap = *(GetHeap const *)(image + GetProcessHeapImport);
    AllocateHeap allocate = *(AllocateHeap const *)(image + HeapAllocImport);
    return allocate(heap(), 0, size);
}

void LegionBridgeRelease(void *buffer)
{
    const uint8_t *image = gameImage();
    GetHeap heap = *(GetHeap const *)(image + GetProcessHeapImport);
    ReleaseHeap release = *(ReleaseHeap const *)(image + HeapFreeImport);
    release(heap(), 0, buffer);
}

static void *openSystemBcrypt(FindExport *finder, ReleaseLibrary *releaser)
{
    const uint8_t *image = gameImage();
    ModuleHandle getModule = *(ModuleHandle const *)(image + GetModuleHandleWImport);
    FindExport find = *(FindExport const *)(image + GetProcAddressImport);
    ReleaseLibrary release = *(ReleaseLibrary const *)(image + FreeLibraryImport);
    void *kernel = getModule(L"kernel32.dll");
    LoadLibraryEx load = kernel ? (LoadLibraryEx)find(kernel, "LoadLibraryExW") : NULL;
    *finder = find;
    *releaser = release;
    return load ? load(L"bcrypt.dll", NULL, SearchSystem32) : NULL;
}

int LegionBridgeCampaignIdentity(uint64_t identity[3])
{
    if (!identity) return 0;
    FindExport find;
    ReleaseLibrary release;
    void *library = openSystemBcrypt(&find, &release);
    if (!library) return 0;
    typedef int32_t (*Random)(void *, void *, uint32_t, uint32_t);
    Random random = (Random)find(library, "BCryptGenRandom");
    int valid = random && random(NULL, identity, sizeof(uint64_t) * 3, 2) >= 0 &&
        identity[0] && identity[1];
    release(library);
    return valid;
}

static int hashSnapshot(LegionSaveBytes first, LegionSaveBytes second, uint8_t digest[32])
{
    if (first.size > UINT32_MAX || second.size > UINT32_MAX)
        return 0;
    FindExport find;
    ReleaseLibrary release;
    void *library = openSystemBcrypt(&find, &release);
    if (!library)
        return 0;

    OpenAlgorithm open = (OpenAlgorithm)find(library, "BCryptOpenAlgorithmProvider");
    CreateHash create = (CreateHash)find(library, "BCryptCreateHash");
    AddHashData update = (AddHashData)find(library, "BCryptHashData");
    FinishHash finish = (FinishHash)find(library, "BCryptFinishHash");
    DestroyHash destroy = (DestroyHash)find(library, "BCryptDestroyHash");
    CloseAlgorithm close = (CloseAlgorithm)find(library, "BCryptCloseAlgorithmProvider");
    void *algorithm = NULL;
    void *hash = NULL;
    int valid = open && create && update && finish && destroy && close &&
        open(&algorithm, L"SHA256", NULL, 0) >= 0 &&
        create(algorithm, &hash, NULL, 0, NULL, 0, 0) >= 0 &&
        (!first.size || update(hash, first.data, (uint32_t)first.size, 0) >= 0) &&
        (!second.size || update(hash, second.data, (uint32_t)second.size, 0) >= 0) &&
        finish(hash, digest, 32, 0) >= 0;
    if (hash)
        destroy(hash);
    if (algorithm)
        close(algorithm, 0);
    release(library);
    return valid;
}

static void stageRead(void *host, LegionSaveResult result, const LegionState *staged)
{
    LegionSaveBridge *bridge = host;
    bridge->pending = 1;
    bridge->pendingWorld = worldAt(bridge);
    bridge->pendingResult = staged || result != LegionSaveReady ? result : LegionSaveInvalid;
    bridge->stagedBound = bridge->pendingResult == LegionSaveReady && bridge->decodedBound;
    if (bridge->pendingResult == LegionSaveReady)
        memcpy(&bridge->staged, staged, sizeof bridge->staged);
    if (bridge->stagedBound)
        memcpy(&bridge->stagedIdentity, &bridge->decodingIdentity, sizeof bridge->stagedIdentity);
}

static int selectWrite(void *host, const LegionState **state)
{
    LegionSaveBridge *bridge = host;
    const void *world = worldAt(bridge);
    if (!world)
        return 0;
    if (bridge->busy)
        return -1;
    if (bridge->pending && bridge->pendingWorld == world)
    {
        if (bridge->pendingResult == LegionSaveReady)
        {
            *state = &bridge->staged;
            return 1;
        }
        return bridge->pendingResult == LegionSaveMissing ? 0 : -1;
    }
    if (bridge->activeValid && bridge->activeWorld == world)
    {
        if (!bridge->activeIdentity.loadEpoch)
            return -1;
        *state = &bridge->active;
        return 1;
    }
    return 0;
}

static void makeHooks(LegionSaveBridge *bridge, LegionSaveHooks *hooks)
{
    bridge->image = gameImage();
    hooks->host = bridge;
    hooks->staged = &bridge->decoding;
    hooks->io.allocate = LegionBridgeAllocate;
    hooks->io.release = LegionBridgeRelease;
    hooks->io.write = (uint8_t (*)(void *, const void *, uint32_t))(bridge->image + NativeWrite);
    hooks->io.hash = hashSnapshot;
    hooks->selectWrite = selectWrite;
    hooks->stageRead = stageRead;
    hooks->finalizeRead = (uint8_t (*)(void *))(bridge->image + NativeReadFinalize);
    hooks->serializeWorld = (void (*)(void *, void *))(bridge->image + NativeWriteWorld);
    hooks->compress = (uint8_t (*)(void *, uint32_t))(bridge->image + NativeCompress);
    hooks->commit = (uint8_t (*)(void *))(bridge->image + NativeCommit);
    hooks->decodeIdentity = &bridge->decodingIdentity;
    hooks->decodedBound = &bridge->decodedBound;
    hooks->writeIdentity = NULL;
}

uint8_t LegionBridgeRead(void *stream, const void *context, LegionSaveBridge *bridge)
{
    LegionSaveHooks hooks;
    makeHooks(bridge, &hooks);
    return LegionSaveHookRead(stream, context, &hooks);
}

void LegionBridgeWrite(void *context, void *stream, LegionSaveBridge *bridge)
{
    LegionSaveHooks hooks;
    makeHooks(bridge, &hooks);
    const void *world = worldAt(bridge);
    if (bridge->pending && bridge->pendingWorld == world && bridge->stagedBound)
    {
        /* Temporary copy for byte-preserving compatibility save, never published as live. */
        bridge->decodingIdentity.loadEpoch = 0;
        LegionIdentityBegin(&bridge->decodingIdentity, &bridge->stagedIdentity, 1);
        hooks.writeIdentity = &bridge->decodingIdentity;
    }
    else if (!bridge->pending && world == bridge->activeWorld && bridge->activeIdentity.loadEpoch)
        hooks.writeIdentity = &bridge->activeIdentity;
    int result = LegionSaveHookWrite(context, stream, &hooks);
    bridge->protectedStream = result != LegionSaveWriteOrdinary ? stream : NULL;
}

uint8_t LegionBridgeCompress(void *stream, uint32_t headerLength, LegionSaveBridge *bridge)
{
    LegionSaveHooks hooks;
    makeHooks(bridge, &hooks);
    return bridge->protectedStream == stream ? LegionSaveHookCompress(stream, headerLength, &hooks) :
        hooks.compress(stream, headerLength);
}

uint8_t LegionBridgeCommit(void *stream, LegionSaveBridge *bridge)
{
    LegionSaveHooks hooks;
    makeHooks(bridge, &hooks);
    if (bridge->protectedStream != stream)
        return hooks.commit(stream);
    bridge->protectedStream = NULL;
    return LegionSaveHookCommit(stream, &hooks);
}

LegionState *LegionBridgeBind(LegionSaveBridge *bridge, const void *world, int turn, int factsVerified)
{
    if (!world || !factsVerified || turn < 0 || turn > INT32_MAX - 180)
        return NULL;
    if (bridge->pending)
    {
        if (bridge->pendingWorld != world)
            return NULL;
        if (bridge->pendingResult == LegionSaveInvalid ||
            (bridge->pendingResult == LegionSaveReady && turn < bridge->staged.history.lastTurn))
        {
            bridge->pendingResult = LegionSaveInvalid;
            bridge->activeValid = 0;
            return NULL;
        }
        if (bridge->pendingResult == LegionSaveReady &&
            (!bridge->stagedBound || !bridge->activeIdentity.loadEpoch))
            return NULL;
        bridge->activeValid = bridge->pendingResult == LegionSaveReady;
        bridge->activeWorld = world;
        if (bridge->activeValid)
        {
            memcpy(&bridge->active, &bridge->staged, sizeof bridge->active);
            if (!LegionResumeState(&bridge->active, turn))
                bridge->activeValid = 0;
        }
        bridge->pending = 0;
    }
    return bridge->activeValid && bridge->activeWorld == world && bridge->activeIdentity.loadEpoch ?
        &bridge->active : NULL;
}

static int claimIdentity(LegionSaveBridge *bridge, const void *world, const LegionState *state,
    const LegionIdentity *identity, LegionBridgeValidateIdentity validate)
{
    if (!world || !identity || identity->legacyAliased || !validate || bridge->loadEpoch == UINT32_MAX ||
        !validate(world, state, identity))
        return 0;
    uint32_t next = bridge->loadEpoch + 1;
    if (!LegionIdentityBegin(&bridge->activeIdentity, identity, next))
        return 0;
    bridge->loadEpoch = next;
    return 1;
}

int LegionBridgeClaimSyncedLoad(LegionSaveBridge *bridge, const void *world,
    const LegionState *state, const LegionIdentity *identity)
{
    if (!world || !state || !identity || !bridge->pending || bridge->pendingResult != LegionSaveReady ||
        !bridge->stagedBound || bridge->pendingWorld != world || bridge->activeIdentity.loadEpoch ||
        identity->legacyAliased || bridge->loadEpoch == UINT32_MAX) return 0;
    uint32_t next = bridge->loadEpoch + 1;
    if (identity->loadEpoch != next || !LegionIdentityBegin(&bridge->activeIdentity, identity, next))
        return 0;
    memcpy(&bridge->active, state, sizeof bridge->active);
    bridge->loadEpoch = next;
    bridge->activeWorld = world;
    bridge->activeValid = 1;
    bridge->pending = 0;
    return 1;
}

int LegionBridgeClaimNew(LegionSaveBridge *bridge, const void *world, const LegionIdentity *identity,
    LegionBridgeValidateIdentity validate)
{
    return !bridge->pending && bridge->activeValid && bridge->activeWorld == world &&
        !bridge->activeIdentity.loadEpoch && identity && identity->loadEpoch &&
        claimIdentity(bridge, world, &bridge->active, identity, validate);
}

int LegionBridgeClaimOrigin(LegionSaveBridge *bridge, const void *world, const LegionState *staged,
    const LegionIdentity *identity, LegionBridgeValidateIdentity validate)
{
    if (!staged || !identity || !identity->loadEpoch || bridge->loadEpoch == UINT32_MAX ||
        identity->loadEpoch != bridge->loadEpoch + 1 ||
        (bridge->pending && (bridge->pendingResult != LegionSaveMissing || bridge->pendingWorld != world)) ||
        !claimIdentity(bridge, world, staged, identity, validate)) return 0;
    memcpy(&bridge->active, staged, sizeof bridge->active);
    bridge->activeWorld = world;
    bridge->activeValid = 1;
    bridge->pending = 0;
    return 1;
}

int LegionBridgeStart(LegionSaveBridge *bridge, const void *world, LegionSourceProof proof,
    uint64_t campaign, uint64_t branch, uint64_t seed, int start, int observed)
{
    if (!world || !campaign || !branch || start < 0 || observed < start || observed > INT32_MAX - 180 ||
        (proof != LegionSourceNativeNewCampaign && proof != LegionSourceVerifiedLegacy) ||
        (proof == LegionSourceNativeNewCampaign && observed != start) ||
        (proof == LegionSourceVerifiedLegacy && (!bridge->pending || bridge->pendingWorld != world ||
            bridge->pendingResult != LegionSaveMissing)))
        return 0;
    LegionStartState(&bridge->active, campaign, branch, seed, start, observed);
    bridge->activeIdentity.loadEpoch = 0;
    bridge->activeValid = 1;
    bridge->activeWorld = world;
    bridge->pending = 0;
    return 1;
}
