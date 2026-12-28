#include "LegionNativeIo.h"

#include <intrin.h>

void LegionIoBeginSerialization(LegionNativeIo *io)
{
    _InterlockedIncrement(&io->nativeIo);
}

int LegionIoTryRead(LegionNativeIo *io)
{
    long owners = _InterlockedIncrement(&io->nativeIo);
    if (owners != 1 || _InterlockedCompareExchange(&io->settling, 0, 0) ||
        _InterlockedCompareExchange(&io->saveWorker, 0, 0))
    {
        LegionIoEndRead(io);
        return 0;
    }
    return 1;
}

void LegionIoEndRead(LegionNativeIo *io)
{
    _InterlockedDecrement(&io->nativeIo);
}

int LegionIoTrySave(LegionNativeIo *io)
{
    if (_InterlockedCompareExchange(&io->saveWorker, 1, 0))
        return 0;
    if (_InterlockedCompareExchange(&io->settling, 0, 0) ||
        _InterlockedCompareExchange(&io->loadInFlight, 0, 0) ||
        _InterlockedCompareExchange(&io->nativeIo, 0, 0))
    {
        LegionIoEndSave(io);
        return 0;
    }
    return 1;
}

void LegionIoEndSave(LegionNativeIo *io)
{
    _InterlockedExchange(&io->saveWorker, 0);
}

int LegionIoTrySettlement(LegionNativeIo *io)
{
    if (_InterlockedCompareExchange(&io->settling, 1, 0))
        return 0;
    if (_InterlockedCompareExchange(&io->saveWorker, 0, 0) ||
        _InterlockedCompareExchange(&io->loadInFlight, 0, 0) ||
        _InterlockedCompareExchange(&io->nativeIo, 0, 0))
    {
        LegionIoEndSettlement(io);
        return 0;
    }
    return 1;
}

void LegionIoEndSettlement(LegionNativeIo *io)
{
    _InterlockedExchange(&io->settling, 0);
}
