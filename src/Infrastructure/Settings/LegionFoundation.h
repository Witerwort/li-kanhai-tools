#ifndef KANHAI_LEGION_FOUNDATION_H
#define KANHAI_LEGION_FOUNDATION_H

#include "LegionWorld.h"

typedef struct
{
    uint8_t *(*chooseForce)(const uint8_t *commander);
    void (*resetForce)(uint8_t *detachedForce, int resetColor);
    uint8_t *(*allocate)(uint64_t length);
    void (*release)(uint8_t *allocation);
    const uint8_t *(*lookupForceAi)(const uint8_t *manager, const uint8_t *force);
    void (*attachAi)(uint8_t *tree, uint8_t **placed, int left, uint8_t *parent, const uint8_t *key, uint8_t *node);
    void (*clearForceAi)(uint8_t *treeHeader);
    uint32_t (*paletteByIndex)(int color, int mode);
    uint32_t (*paletteColor)(const uint8_t *force, int mode);
    void (*setRole)(void *person, int role);
    void (*setHome)(void *person, int kind, int slot);
    void (*setCorps)(void *person, int corps);
    int (*rulerLoyalty)(const void *person, const void *calendar, int options);
} LegionFoundationApi;

typedef struct
{
    void *context;
    int (*exclusive)(void *context);
    /* Proves that this exact slot, key and lifetime can be reused. */
    uint32_t (*forceGeneration)(void *context, uint16_t slot);
    /* Separately proves the renderer neither reads nor consumes these cache entries. */
    int (*paletteExclusive)(void *context, const uint8_t *manager);
} LegionFoundationHost;

#define LEGION_FORCE_RECORD_BYTES 0x1D0

typedef struct
{
    LegionWorld *world;
    LegionNativeJournal *journal;
    LegionFoundationApi api;
    LegionFoundationHost host;
    uint16_t selected;
    uint32_t generation;
    uint8_t *force;
    uint8_t before[LEGION_FORCE_RECORD_BYTES], prepared[LEGION_FORCE_RECORD_BYTES];
    uint8_t attempted[LEGION_FORCE_RECORD_BYTES];
    uint64_t manager[0x90 / 8];
    uint8_t *paletteManager;
    uint32_t paletteAttempted;
    uint32_t paletteOffsets[10], paletteBefore[10], paletteAfter[10];
    int published, blocked;
} LegionFoundation;

/* Call only for an image whose listed native entries were verified by the owner.
   This populates call targets, without examining or modifying the game. */
void LegionFoundationBindVerifiedApi(LegionFoundationApi *api, const uint8_t *image);
int LegionFoundationNewForce(void *context, uint16_t commander, uint16_t *slot, uint32_t *generation);
int LegionStageFoundingPalette(LegionFoundation *foundation, LegionNativeJournal *journal);
int LegionStageFoundingAi(LegionFoundation *foundation, LegionNativeJournal *journal);
void LegionFinishFoundingAi(LegionFoundation *foundation, const uint8_t *oldRoot,
    uint64_t oldCount, enum LegionCommitResult result);

/* Acquires no pool lock and mutates no live object. Caller proves retired native lists are empty. */
int LegionPrepareFoundingForce(const LegionFoundationApi *api, const uint8_t *oldSlot,
    uint16_t leader, uint8_t prepared[LEGION_FORCE_RECORD_BYTES]);

/* Result of the native personnel substeps, before any live memory is touched. */
typedef struct
{
    uint16_t home;
    uint8_t corps, role, loyalty;
} LegionFoundingPerson;

int LegionJournalFoundingPerson(LegionNativeJournal *journal, const uint8_t *person,
    const LegionFoundingPerson *target, int moveResident);
int LegionPrepareFoundingPerson(const LegionFoundationApi *api, const uint8_t *person,
    const uint8_t *calendar, int detachedTransferVerified, LegionFoundingPerson *target);
/* The phase owner certifies destination ownership and whole-group membership. */
int LegionJournalFoundingReturn(LegionNativeJournal *journal, const uint8_t *unit,
    uint16_t oldCity, uint16_t newCity);
int LegionJournalFoundingReturnGroup(LegionNativeJournal *journal, const uint8_t *group,
    uint16_t oldCity, uint16_t newCity);
#endif





