#include "LegionPhase.h"
#include "LegionHost.h"
#include "LegionScene.h"
#include "LegionBoot.h"
#include "LegionNativeIo.h"
#include "LegionTrial.h"
#ifdef LEGION_SETTLEMENT_WIRING
#include "LegionDispatch.h"
#include "LegionNotice.h"
#endif
#include <stddef.h>
#include <intrin.h>
#include <string.h>

extern void *LegionPayloadConfigAddress(void);

typedef struct
{
    uint32_t codeRva, version, enabled;
    LegionOptions options;
} LegionPayloadConfig;

typedef struct
{
    LegionSaveBridge saves;
    LegionIdentity census, reconciled;
    const LegionNativeView *claimView;
    const void *acceptedWorld;
    enum LegionSceneSource acceptedSource;
    uint32_t acceptedScenario, ownerThread;
    LegionNativeIo io;
    void *saveContext;
    LegionHost host;
    LegionWorld world;
    LegionState phaseScratch, originScratch;
    LegionNativeEventBatch initialBatch;
    LegionPhaseFact nativeFacts[2 * LEGION_NATIVE_SLOTS];
    LegionNotice splitNotice;
    uint64_t support[LEGION_MAX_VOTERS];
    const uint8_t *corpsRecords[LEGION_NATIVE_SLOTS];
    uint64_t foundingResponder, foundingRefuser;
    uint32_t foundingEpoch;
} LegionPayloadState;

_Static_assert(sizeof(LegionPayloadConfig) == 44, "Legion PE configuration ABI");
_Static_assert(sizeof(LegionPayloadState) <= 0x100000 - 512, "Legion PE state section overflow");

enum { LegionRelationsOffset = 0xC0000, LegionMaxFollowers = 1100 };

typedef struct
{
    uint16_t person;
    uint8_t draw, reserved;
} LegionRelationsFollower;

typedef struct
{
    uint32_t sequence, turn;
    uint16_t oldRuler, newRuler;
    uint8_t oldForce, newForce, enabled, reserved;
    uint16_t followers, padding;
    uint32_t event, oldName, newName;
    LegionRelationsFollower members[LegionMaxFollowers];
    uint8_t tail[48];
} LegionRelationsEntry;

typedef struct
{
    uint32_t magic, loadEpoch, published, reserved;
    uint64_t campaign, branch;
    LegionRelationsEntry entries[LEGION_MAX_SUCCESSES];
} LegionRelationsRing;

_Static_assert(sizeof(LegionPayloadState) <= LegionRelationsOffset - 512, "Legion PE workspace overlaps the event ring");
_Static_assert(sizeof(LegionRelationsEntry) == 4480, "Legion relations entry wire layout");
_Static_assert(offsetof(LegionRelationsRing, entries) == 32, "Legion relations ring header");
_Static_assert(sizeof(LegionRelationsRing) <= 0x100000 - LegionRelationsOffset, "Legion relations event ring overflows");

enum { LegionGateOffset = 0xC8000, LegionAuditOffset = 0xD0000, LegionAuditCapacity = 32 };

typedef struct
{
    volatile long sequence;
    uint32_t magic, count, latestDecision;
    int latestTurn;
} LegionGateRecord;

_Static_assert(LegionRelationsOffset + sizeof(LegionRelationsRing) <= LegionGateOffset &&
    LegionGateOffset + 4 * sizeof(LegionGateRecord) <= LegionTrialOffset &&
    LegionTrialOffset + sizeof(LegionTrialMailbox) <= LegionAuditOffset, "Legion diagnostics overlap");
_Static_assert(offsetof(LegionTrialMailbox, requestEpoch) == 32 &&
    offsetof(LegionTrialMailbox, root) == 40 && sizeof(LegionTrialMailbox) == 48, "Legion trial wire layout");

typedef struct
{
    uint32_t sequence, turn;
    uint64_t force, corps, commander, ruler, founded;
    uint32_t threshold, draw, loyalty, ambition, corpsTroops, forceTroops, corpsCities, forceCities;
    uint32_t voters, supports, required;
    int appointed, successionUntil, cooldownUntil, foundedProtectedUntil, outcome;
    uint16_t selected[LEGION_WORLD_PEOPLE];
} LegionAuditRecord;

typedef struct
{
    uint32_t magic, loadEpoch, latest, capacity;
    uint64_t campaign, branch;
    uint32_t skippedPhases, latestSkippedTurn;
    LegionAuditRecord records[LegionAuditCapacity];
} LegionAuditRing;

_Static_assert(LegionRelationsOffset + sizeof(LegionRelationsRing) <= LegionAuditOffset, "Legion audit overlap");
_Static_assert(sizeof(LegionAuditRing) <= 0x100000 - LegionAuditOffset, "Legion audit ring overflow");

static const LegionPayloadConfig *config(void)
{
    /* Resolve the independently mapped writable area without C object provenance. */
    return LegionPayloadConfigAddress();
}

void LegionEntryRecordGate(enum LegionGateStage stage, enum LegionGateDecision decision, int turn)
{
    if (!config()->enabled || (unsigned)stage > LegionResolutionGate) return;
    LegionGateRecord *records = (LegionGateRecord *)((uintptr_t)config() + LegionGateOffset);
    LegionGateRecord *record = &records[stage];
    _InterlockedIncrement(&record->sequence);
    record->magic = UINT32_C(0x3144474C); /* LGD1 */
    record->latestDecision = decision;
    record->latestTurn = turn;
    if (record->count != UINT32_MAX) ++record->count;
    _InterlockedIncrement(&record->sequence);
}

static LegionPayloadState *state(void)
{
    return (LegionPayloadState *)((const uint8_t *)config() + 512);
}

static LegionTrialMailbox *trialMailbox(void)
{
    return (LegionTrialMailbox *)((uintptr_t)config() + LegionTrialOffset);
}

static void publishTrial(enum LegionTrialStatus status, uint32_t epoch, const void *root, int turn,
    const LegionTrialMailbox *result)
{
    LegionTrialMailbox *mail = trialMailbox();
    _InterlockedIncrement(&mail->sequence);
    mail->magic = LegionTrialMagic;
    mail->epoch = epoch;
    mail->status = status;
    mail->turn = turn;
    mail->root = (uintptr_t)root;
    mail->corps = result ? result->corps : 0;
    mail->source = result ? result->source : 0;
    mail->founded = result ? result->founded : 0;
    mail->capital = result ? result->capital : 0;
    mail->support = result ? result->support : 0;
    mail->required = result ? result->required : 0;
    mail->reserved = status == LegionTrialRejected && result ? result->reserved : 0;
    if (!epoch) _InterlockedExchange(&mail->requestEpoch, 0);
    _InterlockedIncrement(&mail->sequence);
}

static void offerTrial(const LegionSaveBridge *saves, const LegionNativeView *view)
{
    LegionTrialMailbox *mail = trialMailbox();
    uint32_t epoch = saves->activeIdentity.loadEpoch;
    if (saves->activeValid && saves->activeWorld == view->root && epoch && mail->epoch != epoch)
        publishTrial(LegionTrialReady, epoch, view->root, view->turn, NULL);
}

static int trialPending(const LegionSaveBridge *saves, const LegionNativeView *view)
{
    LegionTrialMailbox *mail = trialMailbox();
    long sequence = _InterlockedCompareExchange(&mail->sequence, 0, 0);
    return !(sequence & 1) && mail->magic == LegionTrialMagic && !mail->reserved &&
        saves->activeValid && !saves->pending && saves->activeWorld == view->root &&
        mail->status == LegionTrialReady && mail->epoch && mail->epoch == saves->activeIdentity.loadEpoch &&
        mail->root == (uintptr_t)view->root && view->turn > mail->turn &&
        (uint32_t)_InterlockedCompareExchange(&mail->requestEpoch, 0, 0) == mail->epoch &&
        sequence == _InterlockedCompareExchange(&mail->sequence, 0, 0);
}

static LegionSaveBridge *bridge(void)
{
    const LegionPayloadConfig *settings = config();
    LegionSaveBridge *saves = &state()->saves;
    saves->image = (const uint8_t *)((uintptr_t)settings - 0x100000 - settings->codeRva);
    return saves;
}

static LegionRelationsRing *relations(void)
{
    return (LegionRelationsRing *)((const uint8_t *)config() + LegionRelationsOffset);
}

static void resetRelations(const LegionState *active)
{
    LegionRelationsRing *ring = relations();
    _InterlockedExchange((volatile long *)&ring->magic, 0);
    _InterlockedExchange((volatile long *)&ring->published, 0);

    ring->reserved = 0;
    ring->campaign = active ? active->campaign : 0;
    ring->branch = active ? active->branch : 0;
    if (ring->loadEpoch < UINT32_MAX) ++ring->loadEpoch;
    _InterlockedExchange((volatile long *)&ring->magic, 0x3145524cL);
}

static uint32_t rawName(const LegionWorld *world, uint16_t slot)
{
    if (slot >= sizeof world->nativePeople / sizeof world->nativePeople[0] ||
        !world->nativePeople[slot])
        return 0;
    const uint8_t *row = world->nativePeople[slot];
    uint32_t hash = 0;
    for (uint32_t start = 0x12; start <= 0x24; start += 0x12)
        for (uint32_t i = 0; i < 16; i += 2)
        {
            uint16_t character = row[start + i] | (uint16_t)(row[start + i + 1] << 8);
            if (!character) break;
            hash = hash * 31 + character;
        }
    return hash;
}

static uint16_t slotOf(uint64_t id)
{
    return (uint16_t)(id >> 32);
}

static void recordFoundingWitnesses(LegionPayloadState *runtime, const LegionCandidate *candidate,
    uint32_t count, int turn)
{
    for (uint32_t i = 0, j = 0; i < candidate->voterCount; ++i)
    {
        uint64_t voter = candidate->voters[i].id;
        while (j < count && runtime->support[j] < voter) ++j;
        if (voter == candidate->commander || voter == candidate->ruler) continue;
        if (j < count && runtime->support[j] == voter)
        {
            if (!runtime->foundingResponder) runtime->foundingResponder = voter;
        }
        /* This cosmetic choice never consumes either gameplay random stream. */
        else if (!runtime->foundingRefuser &&
            (uint32_t)((slotOf(voter) * 2654435761u) ^ ((uint32_t)turn * 2246822519u)) % 5u == 0)
            runtime->foundingRefuser = voter;
    }
}

static void recordTrialSplit(LegionPayloadState *runtime, const LegionPhase *phase,
    const LegionTrialMailbox *result)
{
    for (uint32_t i = 0; i < phase->candidateCount; ++i)
    {
        const LegionCandidate *candidate = &phase->candidates[i];
        if (slotOf(candidate->corps) != result->corps || slotOf(candidate->force) != result->source)
            continue;
        const LegionIdentity *identity = &runtime->reconciled;
        uint32_t generation = LegionIdentityGeneration(identity, identity->loadEpoch,
            LegionForceObject, result->founded);
        if (generation)
        {
            uint64_t founded = ((uint64_t)LegionForceObject << 48) |
                ((uint64_t)result->founded << 32) | generation;
            runtime->splitNotice = (LegionNotice){ LegionNoticeSplit, phase->turn, candidate->force,
                founded, candidate->ruler, candidate->commander, runtime->world.committedCapital,
                candidate->corpsCities, result->support, candidate->voterCount };
            recordFoundingWitnesses(runtime, candidate, result->support, phase->turn);
        }
        return;
    }
}

static void reportSplit(void *context, const LegionCandidate *candidate, uint32_t supportCount,
    uint32_t required, enum LegionCommitResult result)
{
    (void)required;
    if (result != LegionCommitted || supportCount < 1) return;
    const LegionPayloadState *runtime = state();
    const LegionState *active = &runtime->saves.active;
    const LegionHistory *history = &active->history;
    if (!history->successCount || history->successCount > LEGION_MAX_SUCCESSES) return;

    const LegionSuccess *split = &history->successes[history->successCount - 1];
    const LegionWorld *world = context;
    LegionNotice *notice = &state()->splitNotice;
    notice->kind = LegionNoticeSplit;
    notice->turn = split->turn;
    notice->oldForce = split->source;
    notice->newForce = split->founded;
    notice->oldRuler = candidate->ruler;
    notice->newRuler = split->commander;
    notice->towns = candidate->corpsCities;
    notice->supports = supportCount;
    notice->electorate = candidate->voterCount;
    notice->capital = world->committedCapital;
    recordFoundingWitnesses(state(), candidate, supportCount, split->turn);

    LegionRelationsRing *ring = relations();
    if (supportCount - 1 > LegionMaxFollowers || ring->published >= LEGION_MAX_SUCCESSES ||
        !ring->loadEpoch || ring->loadEpoch == UINT32_MAX ||
        ring->campaign != active->campaign || ring->branch != active->branch)
        return;

    uint16_t oldRuler = slotOf(candidate->ruler), newRuler = slotOf(split->commander);
    uint16_t oldForce = slotOf(split->source), newForce = slotOf(split->founded);
    uint32_t oldName = rawName(world, oldRuler), newName = rawName(world, newRuler);
    if (!oldRuler || !newRuler || !oldName || !newName || oldForce > 51 || newForce > 51 ||
        !oldForce || !newForce || oldForce == newForce)
        return;

    uint32_t sequence = ring->published + 1;
    LegionRelationsEntry *entry = &ring->entries[sequence - 1];
    for (uint32_t i = 0; i < sizeof(*entry); ++i) ((volatile uint8_t *)entry)[i] = 0;
    entry->sequence = sequence;
    entry->turn = (uint32_t)split->turn;
    entry->oldRuler = oldRuler;
    entry->newRuler = newRuler;
    entry->oldForce = (uint8_t)oldForce;
    entry->newForce = (uint8_t)newForce;
    entry->enabled = config()->options.relations ? 1 : 0;
    entry->event = history->successCount;
    entry->oldName = oldName;
    entry->newName = newName;
    for (uint32_t i = 0; i < supportCount; ++i)
    {
        uint64_t member = runtime->support[i];
        if (member == split->commander) continue;
        uint16_t person = slotOf(member);
        if (!person || !rawName(world, person)) return;
        LegionRelationsFollower *follower = &entry->members[entry->followers++];
        follower->person = person;
        follower->draw = (uint8_t)LegionRelationsDraw(history->seed, split->turn, split->source,
            candidate->corps, member);
    }
    if (entry->followers + 1u != supportCount) return;
    _InterlockedExchange((volatile long *)&ring->published, (long)sequence);
}

static void traceAttempt(void *context, int turn, const LegionCandidate *candidate,
    uint32_t threshold, uint32_t drawn, const uint64_t *support, uint32_t count,
    uint32_t required, int outcome, const LegionHistory *history)
{
    LegionAuditRing *audit = (LegionAuditRing *)((const uint8_t *)config() + LegionAuditOffset);
    const LegionRelationsRing *epoch = relations();
    if (count > LEGION_WORLD_PEOPLE || !epoch->loadEpoch) return;
    if (audit->loadEpoch != epoch->loadEpoch)
    {
        _InterlockedExchange((volatile long *)&audit->latest, 0);
        audit->capacity = LegionAuditCapacity;
        audit->loadEpoch = epoch->loadEpoch;
        audit->campaign = epoch->campaign;
        audit->branch = epoch->branch;
        audit->magic = 0x3144474c;
    }
    uint32_t sequence = audit->latest + 1;
    if (!sequence) return;
    LegionAuditRecord *record = &audit->records[(sequence - 1) % LegionAuditCapacity];
    _InterlockedExchange((volatile long *)&record->sequence, 0);
    record->turn = (uint32_t)turn;
    record->force = candidate->force;
    record->corps = candidate->corps;
    record->commander = candidate->commander;
    record->ruler = candidate->ruler;
    record->founded = 0;
    record->threshold = threshold;
    record->draw = drawn;
    record->loyalty = (uint32_t)candidate->loyalty;
    record->ambition = (uint32_t)candidate->ambition;
    record->corpsTroops = candidate->corpsTroops;
    record->forceTroops = candidate->forceTroops;
    record->corpsCities = candidate->corpsCities;
    record->forceCities = candidate->forceCities;
    record->voters = candidate->voterCount;
    record->supports = count;
    record->required = required;
    record->outcome = outcome;
    record->appointed = candidate->appointed;
    record->successionUntil = candidate->successionUntil;
    record->cooldownUntil = candidate->forceProtectedUntil;
    record->foundedProtectedUntil = 0;
    if ((outcome == LegionCommitted || outcome == LegionCommittedPublicationFailed) && history->successCount)
    {
        const LegionSuccess *success = &history->successes[history->successCount - 1];
        record->founded = success->founded;
        record->cooldownUntil = success->sourceProtectedUntil;
        record->foundedProtectedUntil = success->foundedProtectedUntil;
    }
    else if (outcome == LegionInsufficientSupport)
        record->cooldownUntil = turn + 36;
    if (outcome == LegionCommittedPublicationFailed && history->successCount)
    {
        const LegionWorld *world = context;
        state()->splitNotice = (LegionNotice){ LegionNoticePublicationFault, turn, candidate->force, record->founded,
            candidate->ruler, candidate->commander, world->committedCapital, candidate->corpsCities,
            count, candidate->voterCount };
    }
    for (uint32_t i = 0; i < count; ++i) record->selected[i] = slotOf(support[i]);
    _InterlockedExchange((volatile long *)&record->sequence, (long)sequence);
    _InterlockedExchange((volatile long *)&audit->latest, (long)sequence);
}

void LegionEntryAcceptedSource(const void *world, enum LegionSceneSource source)
{
    if (!config()->enabled || !world || source == LegionSceneNoSource) return;
    LegionPayloadState *runtime = state();
    runtime->acceptedWorld = world;
    runtime->acceptedSource = source;
}

static uint32_t nativeThread(const uint8_t *image)
{
    typedef uint32_t (*GetThreadId)(void);
    GetThreadId current = *(GetThreadId const *)(image + 0x123C108);
    return current ? current() : 0;
}

void LegionEntryBeginNativeLoad(const uint8_t *image)
{
    if (!config()->enabled || !image || bridge()->image != image) return;
    LegionPayloadState *runtime = state();
    _InterlockedExchange(&runtime->io.loadInFlight, 1);
    publishTrial(LegionTrialUnavailable, 0, NULL, -1, NULL);
    runtime->acceptedWorld = NULL;
    runtime->acceptedSource = LegionSceneNoSource;
    runtime->ownerThread = 0;
}

void LegionEntryAbortNativeLoad(const uint8_t *image)
{
    if (!config()->enabled || !image || bridge()->image != image) return;
    LegionPayloadState *runtime = state();
    if (!_InterlockedCompareExchange(&runtime->io.loadInFlight, 0, 0)) return;
    runtime->acceptedWorld = NULL;
    runtime->acceptedSource = LegionSceneNoSource;
    runtime->ownerThread = 0;
    runtime->saves.activeValid = 0;
    runtime->saves.activeWorld = NULL;
    runtime->saves.pending = 0;
    runtime->saves.pendingWorld = NULL;
    memset(&runtime->saves.active, 0, sizeof runtime->saves.active);
    memset(&runtime->saves.activeIdentity, 0, sizeof runtime->saves.activeIdentity);
    memset((void *)runtime->corpsRecords, 0, sizeof runtime->corpsRecords);
    _InterlockedExchange(&runtime->io.loadInFlight, 0);
}

void LegionEntryAcceptNativeLoad(const uint8_t *image, const uint8_t *world,
    enum LegionSceneSource source, uint32_t scenario)
{
    if (!config()->enabled || !image || !world || source == LegionSceneNoSource ||
        bridge()->image != image || *(const void *const *)(image + 0x1FC91C0) != world)
        return;
    LegionPayloadState *runtime = state();
    if (runtime->saves.busy) return;
    publishTrial(LegionTrialUnavailable, 0, NULL, -1, NULL);
    runtime->saves.activeValid = 0;
    runtime->saves.activeWorld = NULL;
    memset(&runtime->saves.active, 0, sizeof runtime->saves.active);
    memset(&runtime->saves.activeIdentity, 0, sizeof runtime->saves.activeIdentity);
    memset((void *)runtime->corpsRecords, 0, sizeof runtime->corpsRecords);
    if (source == LegionSceneScenarioWorld)
    {
        runtime->saves.pending = 0;
        resetRelations(0);
    }
    LegionEntryAcceptedSource(world, source);
    runtime->acceptedScenario = scenario;
    runtime->ownerThread = nativeThread(image);
    _InterlockedExchange(&runtime->io.loadInFlight, 0);
}

static int validateClaim(const void *world, const LegionState *history, const LegionIdentity *identity)
{
    const LegionNativeView *view = state()->claimView;
    return view && view->root == world && LegionHostValidateIdentity(view, history, identity);
}

static void rememberCorpsRecords(LegionPayloadState *runtime);
static int applyOrdinaryStop(LegionState *ledger, const LegionNativeView *view);

static int claimSavedIdentity(LegionPayloadState *runtime, const LegionNativeView *view)
{
    LegionSaveBridge *saves = &runtime->saves;
    int turn = view->turn;
    if (runtime->acceptedSource != LegionSceneSavedWorld || runtime->acceptedWorld != view->root ||
        !saves->pending || saves->pendingResult != LegionSaveReady || saves->pendingWorld != view->root ||
        !saves->stagedBound || saves->stagedIdentity.legacyAliased || saves->loadEpoch == UINT32_MAX ||
        turn < saves->staged.history.lastTurn || turn < saves->staged.history.firstObserved ||
        turn > INT32_MAX - 180 || !saves->staged.campaign || !saves->staged.branch)
        return 0;
    uint32_t nextEpoch = saves->loadEpoch + 1;
    runtime->census.loadEpoch = 0;
    runtime->reconciled.loadEpoch = 0;
    if (!LegionIdentityBegin(&runtime->reconciled, &saves->stagedIdentity, nextEpoch) ||
        !LegionHostCensusIdentity(view, &runtime->census, nextEpoch) ||
        !LegionIdentityReconcile(&runtime->reconciled, &runtime->reconciled, &runtime->census) ||
        !LegionCaptureNativeEventSlots(view->image, view->root, runtime->initialBatch.after))
        return 0;
    LegionState *synced = &runtime->phaseScratch;
    memcpy(synced, &saves->staged, sizeof(*synced));
    if (!LegionReconcileNativeAppointments(synced, view, runtime->initialBatch.after, &runtime->reconciled) ||
        !LegionReconcileLoadedRulers(synced, view, runtime->initialBatch.after, &runtime->reconciled) ||
        !LegionResumeObservedState(synced, turn) || !applyOrdinaryStop(synced, view) ||
        !view->current(view->context) ||
        !LegionBridgeClaimSyncedLoad(saves, view->root, synced, &runtime->reconciled))
        return 0;
    runtime->acceptedSource = LegionSceneNoSource;
    runtime->acceptedWorld = NULL;
    rememberCorpsRecords(runtime);
    offerTrial(saves, view);
    return 1;
}

uint8_t LegionEntryRead(void *stream, const void *context)
{
    LegionSaveBridge *saves = bridge();
    LegionPayloadState *runtime = state();
    if (!LegionIoTryRead(&runtime->io))
    {
        typedef uint8_t (*Finalize)(void *);
        if (stream)
        {
            ((Finalize)(saves->image + 0x3A5C60))(stream);
            LegionSaveRejectNativeWrite(stream);
        }
        return 0;
    }
    uint8_t result = LegionBridgeRead(stream, context, saves);
    if (result && saves->pending)
    {
        state()->acceptedWorld = NULL;
        state()->acceptedSource = LegionSceneNoSource;
        resetRelations(0);
        if (config()->enabled) publishTrial(LegionTrialUnavailable, 0, NULL, -1, NULL);
    }
    LegionIoEndRead(&runtime->io);
    return result;
}

void LegionEntryWrite(void *context, void *stream)
{
    LegionPayloadState *runtime = state();
    LegionIoBeginSerialization(&runtime->io);
    /* Save serialization must not take a partial world snapshot. The native
       caller sees the checked stream error and takes its own save failure path. */
    LegionSaveBridge *saves = bridge();
    if (_InterlockedCompareExchange(&runtime->io.settling, 0, 0))
    {
        LegionSaveRejectNativeWrite(stream);
        saves->protectedStream = stream;
    }
    else
        LegionBridgeWrite(context, stream, saves);
    LegionIoEndRead(&runtime->io);
}

uint8_t LegionEntryCompress(void *stream, uint32_t headerLength)
{
    return LegionBridgeCompress(stream, headerLength, bridge());
}

uint8_t LegionEntryCommit(void *stream)
{
    return LegionBridgeCommit(stream, bridge());
}

void *LegionEntrySaveBegin(void *world, int mode, const void *directory, const void *name, uintptr_t flags)
{
    typedef void *(*Begin)(void *, int, const void *, const void *, uintptr_t);
    const uint8_t *image = bridge()->image;
    Begin nativeBegin = (Begin)(image + 0x2EDD90);
    LegionPayloadState *runtime = state();
    if (!LegionIoTrySave(&runtime->io)) return NULL;
    void *context = nativeBegin(world, mode, directory, name, flags);
    if (!context)
    {
        LegionIoEndSave(&runtime->io);
        return NULL;
    }
    runtime->saveContext = context;
    return context;
}

int LegionEntrySaveEnd(void *world, void *context)
{
    typedef int (*End)(void *, void *);
    const uint8_t *image = bridge()->image;
    End nativeEnd = (End)(image + 0x2FC4A0);
    LegionPayloadState *runtime = state();
    if (!_InterlockedCompareExchange(&runtime->io.saveWorker, 0, 0) ||
        !context || runtime->saveContext != context)
        return nativeEnd(world, context);
    int result = nativeEnd(world, context);
    runtime->saveContext = NULL;
    runtime->saves.protectedStream = NULL;
    LegionIoEndSave(&runtime->io);
    return result;
}

static void dispatchNotice(const LegionPhaseObservation *observation, const LegionNativeView *view,
    void *context, const LegionNotice *notice)
{
    if (!view->current(view->context)) return;
    if (observation->canSeeNotice && observation->queueNotice)
    {
        if (observation->canSeeNotice(context, notice) && view->current(view->context))
            observation->queueNotice(context, notice);
    }
#ifdef LEGION_SETTLEMENT_WIRING
    else if (LegionNativeNoticeVisible(view, notice))
        LegionNativeNoticePublish(view, notice);
#endif
}

static void rememberCorpsRecords(LegionPayloadState *runtime)
{
    for (uint16_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
    {
        const LegionNativeEventSlot *row = &runtime->initialBatch.after[i];
        runtime->corpsRecords[i] = row->forceSlot ? row->corps : NULL;
    }
}

static int applyOrdinaryStop(LegionState *ledger, const LegionNativeView *view)
{
    uint32_t count;
    int concluded;
    if (!LegionReadPoliticalComposition(view->image, view->root, &count, &concluded) ||
        !view->current(view->context))
        return 0;
    if (!view->concluded && !concluded) LegionStopIfFewOrdinaryForces(&ledger->history, count);
    return 1;
}

static int resolve(const LegionNativeView *view, const LegionPhaseObservation *observation,
    const LegionHostEvidence *evidence, LegionNativeJournal *journal, int tryTrial)
{
    if (!view || !config()->enabled || !view->current || !view->current(view->context)) return 0;
    enum LegionGateDecision decision = LegionGateHistory;
    LegionPayloadState *runtime = state();
    LegionSaveBridge *saves = bridge();
    if (saves->busy || view->image != saves->image) return 0;
    if (observation && !LegionVerifySettledClock(view, observation)) return 0;

    void *noticeContext = view->context;
    saves->busy = 1;
    int bindTurn = observation ? observation->before.turn : view->turn;
    if (saves->pending && !saves->activeIdentity.loadEpoch)
    {
        /* Resume from this proven current world. Do not re-run the elapsed event batch. */
        int claimed = observation && claimSavedIdentity(runtime, view);
        saves->busy = 0;
        LegionEntryRecordGate(LegionResolutionGate, claimed ? LegionGateSuccess : LegionGateClaim, view->turn);
        return claimed;
    }
    LegionState *active = LegionBridgeBind(saves, view->root, bindTurn, 1);
    LegionNativeView bound;
    if (active)
    {
        decision = LegionGateIdentity;
        runtime->census.loadEpoch = 0;
        if (!LegionHostCensusIdentity(view, &runtime->census, saves->activeIdentity.loadEpoch) ||
            !LegionIdentityReconcile(&runtime->reconciled, &saves->activeIdentity, &runtime->census) ||
            (observation && (!LegionCaptureNativeEventSlots(view->image, view->root, runtime->initialBatch.after) ||
                !LegionReconcileNativeCorpsGeneration(&runtime->reconciled, observation->nativeBatch,
                    runtime->corpsRecords, runtime->initialBatch.after))) ||
            !LegionHostValidateIdentity(view, active, &runtime->reconciled))
            active = NULL;

    }
    if (active)
    {
        decision = LegionGateHost;
        LegionHostEvidence boundEvidence = *evidence;
        boundEvidence.identity = &runtime->reconciled;
        if (!LegionHostBindVerified(&runtime->host, &bound, &runtime->world, journal,
                view->image, view->root, view->turn, view->nativeTurn, view->concluded, &boundEvidence))
            active = NULL;
        else
        {
            if (observation && observation->nativeBatch)
                bound.nativeAffectedCorps = observation->nativeBatch->nativeAffectedCorps;
            view = &bound;
        }
    }
    const LegionState *facts = active;
    int skipped = 0, recovered = 0;
    if (active && observation && active->history.lastTurn < observation->before.turn)
    {
        /* Do not give back a missed ballot or infer deaths from the gap. Re-observe
           real offices at this turn while preserving successful counts and cooldowns. */
        skipped = 1;
        decision = LegionGateGap;
        if (LegionHostValidateIdentity(view, active, &runtime->reconciled) &&
            LegionSeedActiveOffices(active, &runtime->phaseScratch, &runtime->initialBatch,
                &runtime->reconciled, view->turn, runtime->nativeFacts) &&
            LegionReconcileNativeAppointments(&runtime->phaseScratch, view,
                runtime->initialBatch.after, &runtime->reconciled) &&
            LegionResumeState(&runtime->phaseScratch, view->turn) &&
            applyOrdinaryStop(&runtime->phaseScratch, view) &&
            LegionVerifySettledClock(view, observation))
        {
            memcpy(active, &runtime->phaseScratch, sizeof(*active));
            memcpy(&saves->activeIdentity, &runtime->reconciled, sizeof(saves->activeIdentity));
            rememberCorpsRecords(runtime);
            recovered = 1;
            LegionAuditRing *audit = (LegionAuditRing *)((const uint8_t *)config() + LegionAuditOffset);
            if (audit->skippedPhases != UINT32_MAX) ++audit->skippedPhases;
            audit->latestSkippedTurn = (uint32_t)view->turn;
        }
        facts = NULL;
    }
    if (active && observation && !skipped)
    {
        decision = LegionGateFacts;
        const LegionPhaseFact *observedFacts = observation->facts;
        uint32_t count = observation->factCount;
        int validFacts = 1;
        if (observation->nativeBatch && !count)
        {
            observedFacts = runtime->nativeFacts;
            validFacts = LegionNativeEventFacts(observation->nativeBatch, &runtime->reconciled,
                view->turn, runtime->nativeFacts, 2 * LEGION_NATIVE_SLOTS, &count);
        }
        if (!validFacts || active->history.lastTurn != observation->before.turn ||
            !LegionStagePhaseFacts(active, &runtime->phaseScratch, view->turn, observedFacts, count) ||
            !LegionReconcileNativeAppointments(&runtime->phaseScratch, view,
                runtime->initialBatch.after, &runtime->reconciled))
            facts = NULL;
        else
            facts = &runtime->phaseScratch;
    }
    LegionPhase phase;
    if (facts) decision = LegionGateWorld;
    int checkTurn = facts && facts->history.stop == LegionCanContinue && !view->concluded && view->turn % 18 == 0;
    int trial = tryTrial && trialPending(saves, view);
    int ready = facts && (checkTurn || (trial && !view->concluded)) && journal->edits && journal->capacity &&
        LegionReadWorld(&runtime->world, view, facts, &phase);
    int summaryOnly = !ready;
    if (summaryOnly && facts)
        ready = LegionReadWorldSummary(&runtime->world, view, &phase);
    if (ready && observation)
    {
        ready = LegionVerifySettledClock(view, observation);
        if (ready) memcpy(active, facts, sizeof(*active));
    }
    if (ready)
    {
        runtime->splitNotice.kind = 0;
        runtime->splitNotice.capital = 0;
        LegionRelationsRing *ring = relations();
        if (ring->campaign != active->campaign || ring->branch != active->branch)
            resetRelations(active);
        uint32_t epoch = saves->activeIdentity.loadEpoch;
        if (trial)
        {
            int offeredTurn = trialMailbox()->turn;
            publishTrial(LegionTrialExecuting, epoch, view->root, view->turn, NULL);
            trial = (uint32_t)_InterlockedCompareExchange(&trialMailbox()->requestEpoch, 0, (long)epoch) == epoch;
            if (!trial) publishTrial(LegionTrialReady, epoch, view->root, offeredTurn, NULL);
        }
        if (trial)
        {
            LegionTrialMailbox result = { 0 };
            LegionAdvanceTrialTurn(&active->history, &config()->options, &phase);
            enum LegionTrialStatus status = LegionTrialSnapshotUnavailable;
            if (phase.concluded) status = LegionTrialConcluded;
            else if (active->history.stop >= LegionHistoryUncertain) status = LegionTrialUnsafeHistory;
            else if (!summaryOnly)
                status = LegionTrialSplit(&runtime->world, &phase, &config()->options, runtime->support, &result);
            if (status == LegionTrialRollbackFailed) active->history.stop = LegionRestoreFailed;
            if (status == LegionTrialPublicationFailed) active->history.stop = LegionPublicationFailed;
            if (status == LegionTrialCommitted) recordTrialSplit(runtime, &phase, &result);
            publishTrial(status, epoch, view->root, view->turn, &result);
        }
        else
            LegionResolvePhaseTraced(&active->history, &config()->options, &phase, LegionCommitWorld,
                reportSplit, traceAttempt, &runtime->world, runtime->support);
        memcpy(&saves->activeIdentity, &runtime->reconciled, sizeof(saves->activeIdentity));
        if (runtime->splitNotice.kind == LegionNoticeSplit) runtime->foundingEpoch = epoch;
        if (observation) rememberCorpsRecords(runtime);
        offerTrial(saves, view);
        if (observation && !phase.concluded)
        {
            if (active->history.stop == LegionCanContinue)
            {
                for (uint32_t i = 1; i < LEGION_NATIVE_SLOTS; ++i)
                {
                    const LegionForceState *force = &active->forces[i];
                    if (force->successorUntil != phase.turn + 36) continue;
                    LegionNotice notice = { LegionNoticeSuccessor, phase.turn, force->force, 0,
                        0, force->ruler, 0, 0, 0, 0 };
                    dispatchNotice(observation, view, noticeContext, &notice);
                }
            }
            if (!trial && runtime->splitNotice.kind == LegionNoticePublicationFault)
                dispatchNotice(observation, view, noticeContext, &runtime->splitNotice);
        }
    }
    saves->busy = 0;
    if (ready && checkTurn && summaryOnly)
        decision = journal->edits ? LegionGateCandidateSnapshot : LegionGateJournal;
    else if (ready)
        decision = LegionGateSuccess;
    LegionEntryRecordGate(LegionResolutionGate, decision, view->turn);
    return ready || recovered;
}

int LegionEntryResolveHost(const LegionNativeView *verifiedBootstrap, const LegionPhaseObservation *observation,
    const LegionHostEvidence *evidence, LegionNativeJournal *journal)
{
    return observation && evidence && journal && resolve(verifiedBootstrap, observation, evidence, journal, 0);
}

static int initializeAcceptedOrigin(const LegionNativeView *view, int ownsSettlement);

int LegionEntryDispatchVerified(const LegionNativeView *view, const LegionPhaseObservation *observation,
    const LegionHostEvidence *evidence)
{
    if (!config()->enabled || !view || !observation || !evidence || !view->current ||
        !view->current(view->context))
        return 0;

    LegionPayloadState *runtime = state();
    if (runtime->acceptedWorld == view->root && !runtime->saves.activeValid &&
        (runtime->acceptedSource == LegionSceneScenarioWorld ||
            (runtime->acceptedSource == LegionSceneSavedWorld && runtime->saves.pending &&
                runtime->saves.pendingResult == LegionSaveMissing)))
        return initializeAcceptedOrigin(view, 1);

    enum { MaximumJournalEdits = 144000 };
    LegionNativeJournal journal = { 0 };
    int trial = trialPending(&runtime->saves, view);
    if (!view->concluded && (trial || (view->turn % 18 == 0 &&
        (!runtime->saves.activeValid || runtime->saves.active.history.stop == LegionCanContinue))))
    {
        journal.edits = LegionBridgeAllocate(sizeof(*journal.edits) * MaximumJournalEdits);
        if (journal.edits) journal.capacity = MaximumJournalEdits;
    }
    int result = resolve(view, observation, evidence, &journal, trial);
    if (journal.edits) LegionBridgeRelease(journal.edits);
    return result;
}

static int seedAppointments(LegionPayloadState *runtime, const LegionNativeView *view)
{
    return LegionCaptureNativeEventSlots(view->image, view->root, runtime->initialBatch.after) &&
        LegionSeedActiveOffices(&runtime->originScratch, &runtime->phaseScratch, &runtime->initialBatch,
            &runtime->census, view->turn, runtime->nativeFacts) &&
        LegionReconcileNativeAppointments(&runtime->phaseScratch, view, runtime->initialBatch.after, &runtime->census);
}

static int startOrigin(const LegionNativeView *view, const LegionCampaignOrigin *origin, int ownsSettlement)
{
    if (!view || !view->root || !config()->enabled || !view->current || !view->current(view->context))
        return 0;
    const uint8_t *calendar = *(const uint8_t *const *)(view->root + 0x85130);
    LegionClock now;
    LegionPayloadState *runtime = state();
    LegionSaveBridge *saves = bridge();
    if (!origin || runtime->acceptedWorld != view->root || saves->busy ||
        saves->loadEpoch == UINT32_MAX || !LegionReadClock(calendar, &now))
        return 0;
    if (origin->proof == LegionSourceNativeNewCampaign || origin->proof == LegionSourceDeferredScenario)
    {
        if (runtime->acceptedSource != LegionSceneScenarioWorld ||
            (origin->proof == LegionSourceDeferredScenario && !ownsSettlement)) return 0;
    }
    else if (origin->proof != LegionSourceVerifiedLegacy ||
        runtime->acceptedSource != LegionSceneSavedWorld ||
        !saves->pending || saves->pendingWorld != view->root ||
        saves->pendingResult != LegionSaveMissing)
        return 0;
    if (!ownsSettlement && !LegionIoTrySettlement(&runtime->io))
    {
        LegionEntryRecordGate(LegionOriginGate, LegionGateBusy, now.turn);
        return 0;
    }
    int ready = 0;
    enum LegionGateDecision decision = LegionGateProvenance;
    memset(&runtime->census, 0, sizeof runtime->census);
    if (LegionStageOrigin(saves, view, &now, origin, &runtime->originScratch))
    {
        saves->busy = 1;
        decision = LegionGateCensus;
        if (LegionHostCensusIdentity(view, &runtime->census, saves->loadEpoch + 1))
        {
            decision = LegionGateOffices;
            if (seedAppointments(runtime, view) && applyOrdinaryStop(&runtime->phaseScratch, view))
            {
                decision = LegionGateClaim;
                runtime->claimView = view;
                ready = LegionBridgeClaimOrigin(saves, view->root, &runtime->phaseScratch,
                    &runtime->census, validateClaim);
                runtime->claimView = NULL;
                if (ready)
                {
                    rememberCorpsRecords(runtime);
                    offerTrial(saves, view);
                }
            }
        }
    }
    memset(&runtime->census, 0, sizeof runtime->census);
    memset(&runtime->originScratch, 0, sizeof runtime->originScratch);
    if (ready)
    {
        runtime->acceptedWorld = NULL;
        runtime->acceptedSource = LegionSceneNoSource;
    }
    saves->busy = 0;
    LegionEntryRecordGate(LegionOriginGate, ready ? LegionGateSuccess : decision, now.turn);
    if (!ownsSettlement) LegionIoEndSettlement(&runtime->io);
    return ready;
}

int LegionEntryStartOrigin(const LegionNativeView *view, const LegionCampaignOrigin *origin)
{
    return startOrigin(view, origin, 0);
}

/* Use only a verified native scene-load completion with a coherent absolute
   calendar, or the next verified settlement for the same unconsumed load. */
static int initializeAcceptedOrigin(const LegionNativeView *view, int ownsSettlement)
{
    if (!view || !view->root || !config()->enabled || !view->current ||
        !view->current(view->context) || state()->acceptedWorld != view->root)
    {
        LegionEntryRecordGate(LegionOriginGate, LegionGateProvenance, view ? view->turn : -1);
        return 0;
    }
    const uint8_t *calendar = *(const uint8_t *const *)(view->root + 0x85130);
    LegionClock clock;
    if (!LegionReadClock(calendar, &clock) || clock.turn < 0 ||
        clock.nativeTurn > (uint32_t)clock.turn)
    {
        LegionEntryRecordGate(LegionOriginGate, LegionGateClock, view->turn);
        return 0;
    }
    LegionSourceProof proof;
    if (state()->acceptedSource == LegionSceneScenarioWorld && !clock.nativeTurn && !clock.nativeDay)
        proof = LegionSourceNativeNewCampaign;
    else if (state()->acceptedSource == LegionSceneScenarioWorld && ownsSettlement && clock.nativeTurn)
        proof = LegionSourceDeferredScenario;
    else if (state()->acceptedSource == LegionSceneSavedWorld && state()->saves.pending &&
        state()->saves.pendingResult == LegionSaveMissing)
        proof = LegionSourceVerifiedLegacy;
    else
    {
        LegionEntryRecordGate(LegionOriginGate, LegionGateArchive, view->turn);
        return 0;
    }
    uint64_t identity[3];
    if (!LegionBridgeCampaignIdentity(identity))
    {
        LegionEntryRecordGate(LegionOriginGate, LegionGateEntropy, view->turn);
        return 0;
    }
    LegionCampaignOrigin origin = { proof, identity[0], identity[1], identity[2],
        clock.turn - (int)clock.nativeTurn };
    return startOrigin(view, &origin, ownsSettlement);
}

int LegionEntryInitializeAcceptedScenario(const LegionNativeView *view)
{
    if (view && view->current && view->current(view->context) && config()->enabled)
    {
        LegionPayloadState *runtime = state();
        LegionSaveBridge *saves = &runtime->saves;
        if (runtime->acceptedSource == LegionSceneSavedWorld && saves->pending &&
            saves->pendingResult == LegionSaveReady && saves->pendingWorld == view->root &&
            saves->staged.history.lastTurn <= view->turn && LegionIoTrySettlement(&runtime->io))
        {
            saves->busy = 1;
            int claimed = claimSavedIdentity(runtime, view);
            saves->busy = 0;
            LegionEntryRecordGate(LegionOriginGate, claimed ? LegionGateSuccess : LegionGateClaim, view->turn);
            LegionIoEndSettlement(&runtime->io);
            return claimed;
        }
    }
    return initializeAcceptedOrigin(view, 0);
}

/* A scene tick is only a bookmark. The gameplay build must provide a phase owner
   which acquires and holds the native reader/writer exclusion for this callback. */
int LegionEntryNativeSettlement(const uint8_t *image, const uint8_t *root,
    const uint8_t *scene, const uint8_t *events, const LegionPhaseObservation *observation)
{
    if (!config()->enabled || !image || !root || !scene || !events || !observation ||
        bridge()->image != image)
        return 0;
#ifdef LEGION_SETTLEMENT_WIRING
    LegionPayloadState *runtime = state();
    if (!runtime->ownerThread || runtime->ownerThread != nativeThread(image) ||
        !LegionIoTrySettlement(&runtime->io))
    {
        LegionEntryRecordGate(LegionDispatchGate, LegionGateNativeOwner, observation->after.turn);
        return 0;
    }
    int dispatched = 0;
    runtime->splitNotice.kind = 0;
    runtime->foundingResponder = 0;
    runtime->foundingRefuser = 0;
    runtime->foundingEpoch = 0;
    if (LegionSceneSettlementReady(image, scene, root, events, observation))
        dispatched = LegionDispatchNativeSettlement(image, root, scene, events, observation,
            LegionEntryDispatchVerified);
    LegionEntryRecordGate(LegionDispatchGate, dispatched ? LegionGateSuccess : LegionGateContext,
        observation->after.turn);
    LegionIoEndSettlement(&runtime->io);
    return dispatched;
#else
    return 0;
#endif
}

#ifdef LEGION_SETTLEMENT_WIRING
typedef struct
{
    const uint8_t *image, *root, *scene, *events;
    const LegionPhaseObservation *observation;
    uint32_t epoch;
} LegionFoundingPresentation;

static int foundingPresentationCurrent(void *context)
{
    const LegionFoundingPresentation *event = context;
    LegionPayloadState *runtime = state();
    LegionNativeIo *io = &runtime->io;
    return runtime->ownerThread && runtime->ownerThread == nativeThread(event->image) &&
        !io->settling && !io->nativeIo && !io->loadInFlight && !io->saveWorker &&
        !runtime->saves.busy && runtime->saves.activeValid && runtime->saves.activeWorld == event->root &&
        runtime->saves.activeIdentity.loadEpoch == event->epoch &&
        LegionSceneSettlementReady(event->image, event->scene, event->root, event->events, event->observation);
}

static int foundingIdentityCurrent(const LegionIdentity *identity, enum LegionObjectKind kind,
    uint64_t handle)
{
    return handle && (handle >> 48) == (uint64_t)kind && (uint32_t)handle ==
        LegionIdentityGeneration(identity, identity->loadEpoch, kind, slotOf(handle));
}
#endif

void LegionEntryPresentFounding(const uint8_t *image, const uint8_t *root,
    const uint8_t *scene, const uint8_t *events, const LegionPhaseObservation *observation)
{
#ifdef LEGION_SETTLEMENT_WIRING
    LegionPayloadState *runtime = state();
    LegionNotice notice = runtime->splitNotice;
    uint64_t responder = runtime->foundingResponder, refuser = runtime->foundingRefuser;
    uint32_t epoch = runtime->foundingEpoch;
    runtime->splitNotice.kind = 0;
    runtime->foundingResponder = 0;
    runtime->foundingRefuser = 0;
    runtime->foundingEpoch = 0;
    if (notice.kind != LegionNoticeSplit || notice.turn != observation->after.turn) return;
    const LegionIdentity *identity = &runtime->saves.activeIdentity;
    LegionFoundingPresentation event = { image, root, scene, events, observation, epoch };
    if (!epoch || !foundingPresentationCurrent(&event) ||
        !foundingIdentityCurrent(identity, LegionForceObject, notice.oldForce) ||
        !foundingIdentityCurrent(identity, LegionForceObject, notice.newForce) ||
        !foundingIdentityCurrent(identity, LegionPersonObject, notice.newRuler) ||
        !foundingIdentityCurrent(identity, LegionTownObject, notice.capital)) return;
    LegionNativeView view = { .image = image, .root = root, .context = &event,
        .turn = notice.turn, .current = foundingPresentationCurrent };
    if (!foundingIdentityCurrent(identity, LegionPersonObject, responder)) responder = 0;
    if (!foundingIdentityCurrent(identity, LegionPersonObject, refuser) ||
        !foundingIdentityCurrent(identity, LegionPersonObject, notice.oldRuler)) refuser = 0;
    LegionNativePresentFounding(&view, &notice, responder, refuser);
    LegionNativeLogFounding(&view, &notice, responder);
#else
    (void)image; (void)root; (void)scene; (void)events; (void)observation;
#endif
}
