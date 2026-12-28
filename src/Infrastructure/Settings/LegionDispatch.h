#ifndef KANHAI_LEGION_DISPATCH_H
#define KANHAI_LEGION_DISPATCH_H

#include "LegionScene.h"

typedef int (*LegionVerifiedResolver)(const LegionNativeView *, const LegionPhaseObservation *,
    const LegionHostEvidence *);

int LegionDispatchNativeSettlement(const uint8_t *image, const uint8_t *root,
    const uint8_t *scene, const uint8_t *events, const LegionPhaseObservation *observation,
    LegionVerifiedResolver resolver);

#endif
