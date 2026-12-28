#ifndef KANHAI_LEGION_SPLIT_H
#define KANHAI_LEGION_SPLIT_H

#include "LegionRules.h"

/* Native objects are identified by generation-bearing handles. Zero is unassigned. */
typedef struct
{
    uint64_t id, force, corps, governor;
    uint32_t troops;
    int capitalAllowed;
} LegionTown;

typedef struct
{
    uint64_t id, force, corps, town, unit;
    int loyalty, active, tiedToOldForce;
    uint16_t nativeHome;
} LegionPerson;

typedef struct
{
    uint64_t id, force, corps, general;
    uint64_t targetTown, targetUnit, taskOwner;
} LegionFieldUnit;

typedef struct
{
    uint64_t force, corps, commander, ruler, oldCapital, oldDirectCorps, newForce;
    const LegionTown *towns;
    uint32_t townCount;
    const LegionPerson *people;
    uint32_t personCount;
    const LegionFieldUnit *units;
    uint32_t unitCount;
    const uint64_t *support;
    uint32_t supportCount;
} LegionSplitInput;

/* Return the nearest legal destination by engine distance, then by smallest town ID.
   When distance evidence is absent use the supplied capital. */
typedef uint64_t (*LegionReturnTown)(void *context, uint64_t person, uint64_t force, uint64_t capital);

typedef struct
{
    LegionTown *towns;
    LegionPerson *people;
    LegionFieldUnit *units;
    uint64_t capital;
} LegionSplitPlan;

/* The caller supplies output arrays matching the lengths of the frozen input arrays. */
int LegionPlanSplit(const LegionSplitInput *input, LegionSplitPlan *plan,
    LegionReturnTown returnTown, void *context);

typedef struct
{
    uint64_t object;
    uint32_t field;
    uint64_t before, after;
} LegionChange;

typedef struct
{
    int (*current)(void *context); /* Frozen world, exclusive phase and no in-flight save. */
    int (*read)(void *context, uint64_t object, uint32_t field, uint64_t *value);
    int (*write)(void *context, uint64_t object, uint32_t field, uint64_t value);
    int (*check)(void *context); /* Read-only validation of both sides and conserved assets. */
    int (*restored)(void *context); /* Entire original world and registrations still accounted for. */
} LegionWriteAccess;

/* Changes contain no untracked native side effects and are strictly ordered by object/field. */
enum LegionCommitResult LegionCommitChanges(const LegionChange *changes, uint32_t count,
    const LegionWriteAccess *access, void *context);

#endif
