#ifndef KANHAI_LEGION_NOTICE_H
#define KANHAI_LEGION_NOTICE_H

#include "LegionPhase.h"

/* Native CLogData, restricted to a verified participant in the current world. */
int LegionNativeNoticeVisible(const LegionNativeView *view, const LegionNotice *notice);
int LegionNativeNoticePublish(const LegionNativeView *view, const LegionNotice *notice);

/* Original portrait event and capital focus, after native settlement has released its locks. */
void LegionNativePresentFounding(const LegionNativeView *view, const LegionNotice *notice,
    uint64_t responder, uint64_t refuser);
void LegionNativeLogFounding(const LegionNativeView *view, const LegionNotice *notice, uint64_t responder);

#endif
