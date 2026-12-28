#include "LegionRules.h"

uint32_t LegionIntentThreshold(int loyalty, int ambition, uint32_t corpsTroops,
    uint32_t forceTroops, uint32_t relation, int succession, int percent)
{
    if (loyalty < 0 || loyalty > 100 || ambition < 1 || ambition > 5 ||
        forceTroops == 0 || corpsTroops > forceTroops || percent < 0 || percent > 300 ||
        (relation & (LegionSelf | LegionSpouse | LegionOath)))
        return 0;

    int base = loyalty >= 100 ? 50 : loyalty >= 95 ? 100 : loyalty >= 90 ? 300 :
        loyalty >= 85 ? 600 : loyalty >= 80 ? 1000 : loyalty >= 70 ? 2000 : 3500;
    int ambitionFactor = ambition == 1 ? 2 : (ambition - 1) * 5;
    uint64_t troops = (uint64_t)corpsTroops * 100;
    uint64_t total = forceTroops;
    int troopFactor = troops < total * 20 ? 5 : troops < total * 30 ? 10 :
        troops < total * 40 ? 15 : troops < total * 50 ? 20 : 30;
    int relationFactor = relation & LegionLineal ? 1 :
        relation & LegionLike ? 2 : relation & LegionHate ? 30 : 10;
    uint64_t threshold = (uint64_t)base * ambitionFactor * troopFactor * relationFactor *
        (succession ? 3 : 1) * percent;
    return threshold < LEGION_DRAW_RANGE / 2 ? (uint32_t)threshold : LEGION_DRAW_RANGE / 2;
}

int LegionFollowPercent(int loyalty, uint32_t leaderRelation, uint32_t rulerRelation, int adjustment)
{
    if (loyalty < 0 || loyalty > 100 || adjustment < -20 || adjustment > 20)
        return -1;
    if (rulerRelation & (LegionSpouse | LegionOath | LegionSelf))
        return 0;
    if (leaderRelation & (LegionSpouse | LegionOath | LegionSelf))
        return 100;

    int result = loyalty >= 100 ? 40 : loyalty >= 95 ? 45 : loyalty >= 90 ? 60 :
        loyalty >= 85 ? 75 : loyalty >= 80 ? 85 : 95;
    if (leaderRelation & LegionLineal) result += 50;
    if (leaderRelation & LegionLike) result += 35;
    if (leaderRelation & LegionHate) result -= 50;
    if (rulerRelation & LegionLineal) result -= 60;
    if (rulerRelation & LegionLike) result -= 35;
    if (rulerRelation & LegionHate) result += 35;
    result += adjustment;
    return result < 5 ? 5 : result > 95 ? 95 : result;
}

uint32_t LegionRequiredSupport(uint32_t people, int supportPercent)
{
    if (supportPercent < 25 || supportPercent > 60)
        return UINT32_MAX;
    uint32_t minimum = (uint32_t)(((uint64_t)people * supportPercent + 99) / 100);
    return minimum < 6 ? 6 : minimum;
}
