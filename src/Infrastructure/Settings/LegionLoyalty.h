#ifndef KANHAI_LEGION_LOYALTY_H
#define KANHAI_LEGION_LOYALTY_H

#include <stdint.h>

/* Game eligibility and display cap the unsigned officer byte at 100.
   The original byte remains the value used for validation and rollback. */
static inline int LegionVotingLoyalty(uint8_t recorded)
{
    return recorded > 100 ? 100 : recorded;
}

#endif
