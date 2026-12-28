#include "LegionSplit.h"

static const LegionTown *findTown(const LegionTown *towns, uint32_t count, uint64_t id)
{
    if (id)
        for (uint32_t i = 0; i < count; ++i)
            if (towns[i].id == id) return &towns[i];
    return 0;
}

static const LegionPerson *findPerson(const LegionPerson *people, uint32_t count, uint64_t id)
{
    if (!id) return 0;
    uint32_t first = 0;
    while (first < count)
    {
        uint32_t middle = first + (count - first) / 2;
        if (people[middle].id == id) return &people[middle];
        if (people[middle].id < id)
            first = middle + 1;
        else
            count = middle;
    }
    return 0;
}

static const LegionFieldUnit *findUnit(const LegionFieldUnit *units, uint32_t count, uint64_t id)
{
    if (id)
        for (uint32_t i = 0; i < count; ++i)
            if (units[i].id == id) return &units[i];
    return 0;
}

static int supports(const LegionSplitInput *input, uint64_t id)
{
    uint32_t first = 0, count = input->supportCount;
    while (first < count)
    {
        uint32_t middle = first + (count - first) / 2;
        if (input->support[middle] == id) return 1;
        if (input->support[middle] < id)
            first = middle + 1;
        else
            count = middle;
    }
    return 0;
}

static int validPeople(const LegionSplitInput *input)
{
    uint64_t previous = 0;
    for (uint32_t i = 0; i < input->personCount; ++i)
    {
        const LegionPerson *person = &input->people[i];
        if (person->id <= previous || person->force == input->newForce) return 0;
        previous = person->id;
    }

    previous = 0;
    for (uint32_t i = 0; i < input->supportCount; ++i)
    {
        uint64_t id = input->support[i];
        if (id <= previous || id == input->ruler) return 0;
        const LegionPerson *person = findPerson(input->people, input->personCount, id);
        if (!person || !person->active || person->force != input->force || person->corps != input->corps)
            return 0;
        previous = id;
    }

    const LegionPerson *ruler = findPerson(input->people, input->personCount, input->ruler);
    return ruler && ruler->active && ruler->force == input->force &&
        ruler->corps == input->oldDirectCorps && supports(input, input->commander);
}

static int planTowns(const LegionSplitInput *input, LegionSplitPlan *plan)
{
    const LegionPerson *commander = findPerson(input->people, input->personCount, input->commander);
    const LegionTown *best = 0;
    int keepingCapital = 0;
    uint32_t moving = 0;
    uint64_t previous = 0;
    for (uint32_t i = 0; i < input->townCount; ++i)
    {
        const LegionTown *town = &input->towns[i];
        if (town->id <= previous || town->force == input->newForce) return 0;
        previous = town->id;
        LegionTown *next = &plan->towns[i];
        *next = *town;
        if (town->corps == input->corps)
        {
            if (town->force != input->force || town->id == input->oldCapital) return 0;
            ++moving;
            next->force = input->newForce;
            if (!supports(input, town->governor)) next->governor = 0;
            if (town->capitalAllowed &&
                (!best || (!commander->unit && town->id == commander->town) ||
                    ((commander->unit || best->id != commander->town) && town->troops > best->troops)))
                best = town;
        }
        else if (town->force == input->force)
        {
            if (town->id == input->oldCapital && town->capitalAllowed && town->corps == input->oldDirectCorps)
                keepingCapital = 1;
            if (supports(input, town->governor)) next->governor = 0;
        }
    }
    if (moving < 2 || !best || !keepingCapital) return 0;
    plan->capital = best->id;
    return 1;
}

static int planUnits(const LegionSplitInput *input, LegionSplitPlan *plan)
{
    uint64_t previous = 0;
    for (uint32_t i = 0; i < input->unitCount; ++i)
    {
        const LegionFieldUnit *unit = &input->units[i];
        if (unit->id <= previous || unit->force == input->newForce) return 0;
        previous = unit->id;
        LegionFieldUnit *next = &plan->units[i];
        *next = *unit;
        if (unit->force != input->force) continue;
        const LegionPerson *general = findPerson(input->people, input->personCount, unit->general);
        if (!general || !general->active || general->unit != unit->id ||
            general->force != unit->force || general->corps != unit->corps)
            return 0;
        if (supports(input, general->id))
            next->force = input->newForce;
        else if (unit->corps == input->corps)
            next->corps = input->oldDirectCorps;
    }
    for (uint32_t i = 0; i < input->unitCount; ++i)
    {
        const LegionFieldUnit *oldUnit = &input->units[i];
        LegionFieldUnit *unit = &plan->units[i];
        if (oldUnit->force != input->force) continue;
        const LegionTown *town = findTown(plan->towns, input->townCount, unit->targetTown);
        const LegionFieldUnit *target = findUnit(plan->units, input->unitCount, unit->targetUnit);
        const LegionTown *oldTown = findTown(input->towns, input->townCount, unit->targetTown);
        const LegionFieldUnit *oldTarget = findUnit(input->units, input->unitCount, unit->targetUnit);
        if ((unit->targetTown && (!town || !oldTown)) ||
            (unit->targetUnit && (!target || !oldTarget))) return 0;
        /* An existing friendly return or reinforcement stays legal while both
           sides of the order share a force, including if they move together. */
        int townAllegianceChanged = town && oldTown &&
            ((oldTown->force == oldUnit->force) != (town->force == unit->force));
        int unitAllegianceChanged = target && oldTarget &&
            ((oldTarget->force == oldUnit->force) != (target->force == unit->force));
        int taskOwnerChanged = oldUnit->force != unit->force &&
            unit->taskOwner && unit->taskOwner != unit->force;
        if (townAllegianceChanged || unitAllegianceChanged || taskOwnerChanged)
        {
            unit->targetTown = 0;
            unit->targetUnit = 0;
            unit->taskOwner = 0;
        }
    }
    return 1;
}

static int planPeople(const LegionSplitInput *input, LegionSplitPlan *plan,
    LegionReturnTown returnTown, void *context)
{
    for (uint32_t i = 0; i < input->personCount; ++i)
    {
        const LegionPerson *person = &input->people[i];
        LegionPerson *next = &plan->people[i];
        *next = *person;
        int moves = supports(input, person->id);
        const LegionTown *location = findTown(plan->towns, input->townCount, person->town);
        int atTransferredTown = location && location->force == input->newForce;
        if (person->force != input->force)
        {
            if (atTransferredTown && person->tiedToOldForce) return 0;
            continue;
        }
        if (!person->active)
        {
            if (person->corps == input->corps || atTransferredTown) return 0;
            continue;
        }

        if (moves)
        {
            next->force = input->newForce;
            if (person->id != input->commander) next->loyalty = 95;
        }
        else if (person->corps == input->corps)
            next->corps = input->oldDirectCorps;
        else if (!atTransferredTown && !person->unit)
            continue;

        if (person->unit)
        {
            const LegionFieldUnit *unit = findUnit(plan->units, input->unitCount, person->unit);
            if (!unit) return 0;
            if (unit->force == next->force)
            {
                if (!location || location->force != next->force)
                {
                    uint64_t capital = moves ? plan->capital : input->oldCapital;
                    uint64_t home = returnTown(context, person->id, next->force, capital);
                    const LegionTown *town = findTown(plan->towns, input->townCount, home);
                    if (!town || town->force != next->force) return 0;
                    next->town = home;
                }
                continue;
            }
            next->unit = 0;
        }
        else if (location && location->force == next->force)
            continue;

        uint64_t capital = moves ? plan->capital : input->oldCapital;
        uint64_t destination = returnTown(context, person->id, next->force, capital);
        const LegionTown *town = findTown(plan->towns, input->townCount, destination);
        if (!town || town->force != next->force) return 0;
        next->town = destination;
        next->tiedToOldForce = 0;
    }
    return 1;
}

int LegionPlanSplit(const LegionSplitInput *input, LegionSplitPlan *plan,
    LegionReturnTown returnTown, void *context)
{
    if (!input || !plan || !returnTown || !input->force || !input->newForce ||
        input->force == input->newForce || !input->commander || !input->ruler ||
        input->commander == input->ruler || !input->corps || !input->oldDirectCorps ||
        input->corps == input->oldDirectCorps || !input->oldCapital || input->supportCount < 6 ||
        input->supportCount > input->personCount || !input->towns || !input->people || !input->support ||
        !plan->towns || !plan->people || (input->unitCount && (!input->units || !plan->units)) ||
        !validPeople(input))
        return 0;
    return planTowns(input, plan) && planUnits(input, plan) &&
        planPeople(input, plan, returnTown, context);
}

static int sameValue(const LegionWriteAccess *access, void *context,
    const LegionChange *item, uint64_t expected)
{
    uint64_t actual;
    return access->read(context, item->object, item->field, &actual) && actual == expected;
}

enum LegionCommitResult LegionCommitChanges(const LegionChange *changes, uint32_t count,
    const LegionWriteAccess *access, void *context)
{
    if (!changes || !count || !access || !access->current || !access->read ||
        !access->write || !access->check || !access->restored)
        return LegionCancelled;
    if (!access->current(context)) return LegionWorldChanged;

    uint64_t object = 0;
    uint32_t field = 0;
    for (uint32_t i = 0; i < count; ++i)
    {
        const LegionChange *item = &changes[i];
        if (!item->object || item->object < object || (item->object == object && item->field <= field) ||
            item->before == item->after)
            return LegionCancelled;
        if (!sameValue(access, context, item, item->before)) return LegionWorldChanged;
        object = item->object;
        field = item->field;
    }

    uint32_t attempted = 0;
    while (attempted < count && access->current(context))
    {
        const LegionChange *item = &changes[attempted];
        if (!sameValue(access, context, item, item->before)) break;
        ++attempted; /* A failing write may have changed its destination. */
        if (!access->write(context, item->object, item->field, item->after) ||
            !sameValue(access, context, item, item->after))
            break;
        if (attempted == count && access->current(context) && access->check(context))
            return LegionCommitted;
    }

    if (!attempted) return LegionWorldChanged;
    int restored = 1;
    while (attempted)
    {
        const LegionChange *item = &changes[--attempted];
        if (!sameValue(access, context, item, item->before) &&
            (!access->current(context) || !sameValue(access, context, item, item->after) ||
                !access->write(context, item->object, item->field, item->before) ||
                !sameValue(access, context, item, item->before)))
            restored = 0;
    }
    return access->restored(context) && restored ? LegionCancelled : LegionRollbackFailed;
}

