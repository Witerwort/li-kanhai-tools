#ifndef KANHAI_LEGION_NATIVE_IO_H
#define KANHAI_LEGION_NATIVE_IO_H

typedef struct
{
    volatile long settling, nativeIo, loadInFlight, saveWorker;
} LegionNativeIo;

int LegionIoTryRead(LegionNativeIo *io);
void LegionIoBeginSerialization(LegionNativeIo *io);
void LegionIoEndRead(LegionNativeIo *io);
int LegionIoTrySave(LegionNativeIo *io);
void LegionIoEndSave(LegionNativeIo *io);
int LegionIoTrySettlement(LegionNativeIo *io);
void LegionIoEndSettlement(LegionNativeIo *io);

#endif
