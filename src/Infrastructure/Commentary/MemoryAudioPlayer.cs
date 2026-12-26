using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace LiKanhaiTools;

/// <summary>
/// Pure in-memory audio player supporting PCM WAV via winmm waveOut and MP3 via Windows Media Foundation
/// in-memory byte stream decoding. Never creates temporary files on disk.
/// Gracefully degrades when no audio output device or decoder is available.
/// </summary>
internal sealed class MemoryAudioPlayer : ICommentaryAudioPlayer
{
    private const int WaveFormatPcm = 1;
    private const int MaxDecodedPcmBytes = 32 * 1024 * 1024;
    private const uint CallbackEvent = 0x00050000;
    private const uint WhdrDone = 0x00000001;

    private readonly object _sync = new();
    private IntPtr _activeWaveOut;
    private CancellationTokenSource? _activePlayCts;
    private bool _disposed;

    public bool IsSupported => OperatingSystem.IsWindows() && SafeGetWaveOutDeviceCount() > 0;

    public string LastDiagnostic { get; private set; } = "";

    public Task PlayAsync(byte[] audioBytes, VoiceAudioFormat format, int volumePercent, CancellationToken token)
    {
        if (_disposed || audioBytes is null || audioBytes.Length == 0)
        {
            return Task.CompletedTask;
        }

        if (!OperatingSystem.IsWindows())
        {
            LastDiagnostic = "当前平台不支持原生音频播放。";
            return Task.CompletedTask;
        }

        int clampedVolume = Math.Clamp(volumePercent, 0, 100);
        byte[] copy = audioBytes.ToArray();

        return Task.Run(() =>
        {
            LastDiagnostic = "";
            token.ThrowIfCancellationRequested();
            if (!TryDecodeToPcm(copy, format, out PcmBuffer pcm, out string diagnostic))
            {
                LastDiagnostic = diagnostic;
                return;
            }

            if (pcm.Data.Length == 0 || clampedVolume == 0)
            {
                return;
            }

            byte[] scaled = ApplyVolume(pcm, clampedVolume);
            PlayPcmBlocking(pcm.Channels, pcm.SampleRate, pcm.BitsPerSample, scaled, token);
        }, token);
    }

    public void Stop()
    {
        IntPtr handle;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            handle = _activeWaveOut;
            cts = _activePlayCts;
        }

        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (handle != IntPtr.Zero)
        {
            try
            {
                _ = waveOutReset(handle);
            }
            catch (Exception)
            {
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    internal static bool TryParseWav(byte[] wavBytes, out PcmBuffer pcm)
    {
        pcm = default;
        if (wavBytes.Length < 44 ||
            wavBytes[0] != (byte)'R' || wavBytes[1] != (byte)'I' ||
            wavBytes[2] != (byte)'F' || wavBytes[3] != (byte)'F' ||
            wavBytes[8] != (byte)'W' || wavBytes[9] != (byte)'A' ||
            wavBytes[10] != (byte)'V' || wavBytes[11] != (byte)'E')
        {
            return false;
        }

        ushort audioFormat = 0;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;
        bool hasFmt = false;
        int offset = 12;

        while (offset + 8 <= wavBytes.Length)
        {
            uint chunkId = BinaryPrimitives.ReadUInt32LittleEndian(wavBytes.AsSpan(offset, 4));
            int chunkSize = BinaryPrimitives.ReadInt32LittleEndian(wavBytes.AsSpan(offset + 4, 4));
            offset += 8;
            if (chunkSize < 0 || offset + chunkSize > wavBytes.Length)
            {
                break;
            }

            if (chunkId == 0x20746D66 && chunkSize >= 16) // "fmt "
            {
                audioFormat = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.AsSpan(offset, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.AsSpan(offset + 2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(wavBytes.AsSpan(offset + 4, 4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wavBytes.AsSpan(offset + 14, 2));
                hasFmt = audioFormat == WaveFormatPcm && channels is >= 1 and <= 2 &&
                         sampleRate is >= 8000 and <= 192000 && bitsPerSample is 8 or 16;
            }
            else if (chunkId == 0x61746164 && hasFmt) // "data"
            {
                if (chunkSize > MaxDecodedPcmBytes)
                {
                    return false;
                }

                byte[] data = new byte[chunkSize];
                Buffer.BlockCopy(wavBytes, offset, data, 0, chunkSize);
                pcm = new PcmBuffer(channels, sampleRate, bitsPerSample, data);
                return true;
            }

            offset += chunkSize + (chunkSize & 1);
        }

        return false;
    }

    internal static byte[] ApplyVolume(PcmBuffer pcm, int volumePercent)
    {
        if (volumePercent >= 100)
        {
            return pcm.Data;
        }

        double scale = Math.Clamp(volumePercent, 0, 100) / 100.0;
        byte[] output = new byte[pcm.Data.Length];

        if (pcm.BitsPerSample == 16)
        {
            for (int index = 0; index + 1 < pcm.Data.Length; index += 2)
            {
                short sample = BinaryPrimitives.ReadInt16LittleEndian(pcm.Data.AsSpan(index, 2));
                int scaled = (int)Math.Round(sample * scale);
                short clamped = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(index, 2), clamped);
            }

            return output;
        }

        for (int index = 0; index < pcm.Data.Length; index++)
        {
            int centered = pcm.Data[index] - 128;
            int scaled = (int)Math.Round(centered * scale) + 128;
            output[index] = (byte)Math.Clamp(scaled, 0, 255);
        }

        return output;
    }

    private static bool TryDecodeToPcm(byte[] audioBytes, VoiceAudioFormat format, out PcmBuffer pcm,
        out string diagnostic)
    {
        if (TryParseWav(audioBytes, out pcm))
        {
            diagnostic = "";
            return true;
        }

        if (format == VoiceAudioFormat.Wav)
        {
            diagnostic = "音频流不是有效的 PCM WAV 格式。";
            return false;
        }

        if (TryDecodeViaMediaFoundation(audioBytes, out pcm))
        {
            diagnostic = "";
            return true;
        }

        diagnostic = "本机 MP3 内存解码暂不可用（可切换为 WAV 格式进行内存播放）。";
        return false;
    }

    private static bool TryDecodeViaMediaFoundation(byte[] audioBytes, out PcmBuffer pcm)
    {
        pcm = default;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        bool mfStarted = false;
        IntPtr memStreamPtr = IntPtr.Zero;
        object? byteStreamObj = null;
        object? readerObj = null;
        object? partialTypeObj = null;
        object? currentTypeObj = null;

        try
        {
            if (MFStartup(0x00020070, 0) != 0)
            {
                return false;
            }

            mfStarted = true;
            memStreamPtr = SHCreateMemStream(audioBytes, (uint)audioBytes.Length);
            if (memStreamPtr == IntPtr.Zero)
            {
                return false;
            }

            if (MFCreateMFByteStreamOnStream(memStreamPtr, out byteStreamObj) != 0 || byteStreamObj is null)
            {
                return false;
            }

            if (byteStreamObj is IMFAttributes streamAttrs)
            {
                _ = streamAttrs.SetString(MF_BYTESTREAM_CONTENT_TYPE, "audio/mpeg");
                _ = streamAttrs.SetString(MF_BYTESTREAM_ORIGIN_NAME, "stream.mp3");
            }

            if (MFCreateSourceReaderFromByteStream(byteStreamObj, IntPtr.Zero, out readerObj) != 0 || readerObj is null)
            {
                return false;
            }

            var reader = (IMFSourceReader)readerObj;
            if (MFCreateMediaType(out partialTypeObj) != 0 || partialTypeObj is null)
            {
                return false;
            }

            var partialType = (IMFMediaType)partialTypeObj;
            partialType.SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Audio);
            partialType.SetGUID(MF_MT_SUBTYPE, MFAudioFormat_PCM);
            if (reader.SetCurrentMediaType(unchecked((uint)-3), IntPtr.Zero, partialType) != 0)
            {
                return false;
            }

            if (reader.GetCurrentMediaType(unchecked((uint)-3), out currentTypeObj) != 0 || currentTypeObj is null)
            {
                return false;
            }

            var currentType = (IMFMediaType)currentTypeObj;
            currentType.GetUINT32(MF_MT_AUDIO_NUM_CHANNELS, out uint channels);
            currentType.GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND, out uint sampleRate);
            currentType.GetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE, out uint bitsPerSample);
            if (channels is < 1 or > 2 || sampleRate is < 8000 or > 192000 || bitsPerSample is not (8 or 16))
            {
                return false;
            }

            using var bufferStream = new MemoryStream();
            while (true)
            {
                int hr = reader.ReadSample(unchecked((uint)-3), 0, out _, out uint flags, out _, out object? sampleObj);
                if (hr != 0)
                {
                    break;
                }

                if (sampleObj is not null)
                {
                    try
                    {
                        var sample = (IMFSample)sampleObj;
                        if (sample.ConvertToContiguousBuffer(out object? mediaBufObj) == 0 && mediaBufObj is not null)
                        {
                            try
                            {
                                var mediaBuf = (IMFMediaBuffer)mediaBufObj;
                                if (mediaBuf.Lock(out IntPtr dataPtr, out _, out uint curLen) == 0)
                                {
                                    try
                                    {
                                        if (curLen > 0)
                                        {
                                            if (bufferStream.Length + curLen > MaxDecodedPcmBytes)
                                            {
                                                return false;
                                            }

                                            byte[] chunk = new byte[curLen];
                                            Marshal.Copy(dataPtr, chunk, 0, (int)curLen);
                                            bufferStream.Write(chunk, 0, chunk.Length);
                                        }
                                    }
                                    finally
                                    {
                                        mediaBuf.Unlock();
                                    }
                                }
                            }
                            finally
                            {
                                Marshal.ReleaseComObject(mediaBufObj);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(sampleObj);
                    }
                }

                if ((flags & 0x00000002) != 0) // MF_SOURCE_READERF_ENDOFSTREAM
                {
                    break;
                }
            }

            if (bufferStream.Length == 0)
            {
                return false;
            }

            pcm = new PcmBuffer((ushort)channels, (int)sampleRate, (ushort)bitsPerSample, bufferStream.ToArray());
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (currentTypeObj is not null) Marshal.ReleaseComObject(currentTypeObj);
            if (partialTypeObj is not null) Marshal.ReleaseComObject(partialTypeObj);
            if (readerObj is not null) Marshal.ReleaseComObject(readerObj);
            if (byteStreamObj is not null) Marshal.ReleaseComObject(byteStreamObj);
            if (memStreamPtr != IntPtr.Zero) Marshal.Release(memStreamPtr);
            if (mfStarted)
            {
                try { _ = MFShutdown(); }
                catch (Exception) { }
            }
        }
    }

    private void PlayPcmBlocking(ushort channels, int sampleRate, ushort bitsPerSample, byte[] data,
        CancellationToken externalToken)
    {
        if (SafeGetWaveOutDeviceCount() == 0)
        {
            LastDiagnostic = "未检测到可用音频输出设备。";
            return;
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
        using var doneEvent = new ManualResetEvent(false);
        var format = new WaveFormatEx
        {
            FormatTag = WaveFormatPcm,
            Channels = channels,
            SamplesPerSec = (uint)sampleRate,
            BitsPerSample = bitsPerSample,
            BlockAlign = (ushort)(channels * (bitsPerSample / 8)),
            AvgBytesPerSec = (uint)(sampleRate * channels * (bitsPerSample / 8)),
            ExtraSize = 0
        };

        IntPtr waveOut = IntPtr.Zero;
        int openResult = waveOutOpen(out waveOut, unchecked((uint)-1), ref format,
            doneEvent.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
        if (openResult != 0 || waveOut == IntPtr.Zero)
        {
            LastDiagnostic = $"音频设备打开失败（错误码 {openResult}）。";
            return;
        }

        lock (_sync)
        {
            _activeWaveOut = waveOut;
            _activePlayCts = linked;
        }

        GCHandle dataPin = GCHandle.Alloc(data, GCHandleType.Pinned);
        GCHandle headerPin = default;
        bool prepared = false;
        try
        {
            var header = new WaveHdr
            {
                Data = dataPin.AddrOfPinnedObject(),
                BufferLength = (uint)data.Length,
                Flags = 0,
                Loops = 0
            };
            headerPin = GCHandle.Alloc(header, GCHandleType.Pinned);
            IntPtr headerPtr = headerPin.AddrOfPinnedObject();
            int hdrSize = Marshal.SizeOf<WaveHdr>();

            if (waveOutPrepareHeader(waveOut, headerPtr, hdrSize) != 0)
            {
                LastDiagnostic = "音频缓冲区准备失败。";
                return;
            }

            prepared = true;
            doneEvent.Reset();
            if (waveOutWrite(waveOut, headerPtr, hdrSize) != 0)
            {
                LastDiagnostic = "音频写入输出设备失败。";
                return;
            }

            using var cancelRegistration = linked.Token.Register(() =>
            {
                try { _ = waveOutReset(waveOut); }
                catch (Exception) { }
            });

            while (!linked.Token.IsCancellationRequested)
            {
                var currentHeader = Marshal.PtrToStructure<WaveHdr>(headerPtr);
                if ((currentHeader.Flags & WhdrDone) != 0)
                {
                    break;
                }

                WaitHandle.WaitAny([doneEvent, linked.Token.WaitHandle], 50);
            }

            if (linked.Token.IsCancellationRequested)
            {
                _ = waveOutReset(waveOut);
            }

            LastDiagnostic = "";
        }
        finally
        {
            if (prepared && headerPin.IsAllocated)
            {
                _ = waveOutUnprepareHeader(waveOut, headerPin.AddrOfPinnedObject(), Marshal.SizeOf<WaveHdr>());
            }

            if (headerPin.IsAllocated)
            {
                headerPin.Free();
            }

            if (dataPin.IsAllocated)
            {
                dataPin.Free();
            }

            lock (_sync)
            {
                if (_activeWaveOut == waveOut)
                {
                    _activeWaveOut = IntPtr.Zero;
                }

                if (ReferenceEquals(_activePlayCts, linked))
                {
                    _activePlayCts = null;
                }
            }

            _ = waveOutClose(waveOut);
        }
    }

    private static uint SafeGetWaveOutDeviceCount()
    {
        try
        {
            return waveOutGetNumDevs();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    internal readonly record struct PcmBuffer(ushort Channels, int SampleRate, ushort BitsPerSample, byte[] Data);

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    [DllImport("winmm.dll")]
    private static extern int waveOutOpen(out IntPtr hWaveOut, uint deviceId, ref WaveFormatEx format,
        IntPtr callback, IntPtr instance, uint flags);

    [DllImport("winmm.dll")]
    private static extern int waveOutPrepareHeader(IntPtr hWaveOut, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutWrite(IntPtr hWaveOut, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr header, int size);

    [DllImport("winmm.dll")]
    private static extern int waveOutReset(IntPtr hWaveOut);

    [DllImport("winmm.dll")]
    private static extern int waveOutClose(IntPtr hWaveOut);

    [DllImport("shlwapi.dll")]
    private static extern IntPtr SHCreateMemStream(byte[] pInit, uint cbInit);

    [DllImport("mfplat.dll")]
    private static extern int MFStartup(uint version, uint flags);

    [DllImport("mfplat.dll")]
    private static extern int MFShutdown();

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMediaType([MarshalAs(UnmanagedType.IUnknown)] out object mediaType);

    [DllImport("mfplat.dll")]
    private static extern int MFCreateMFByteStreamOnStream(IntPtr stream,
        [MarshalAs(UnmanagedType.IUnknown)] out object byteStream);

    [DllImport("mfreadwrite.dll")]
    private static extern int MFCreateSourceReaderFromByteStream([MarshalAs(UnmanagedType.IUnknown)] object byteStream,
        IntPtr attributes, [MarshalAs(UnmanagedType.IUnknown)] out object sourceReader);

    private static readonly Guid MF_MT_MAJOR_TYPE = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MF_MT_SUBTYPE = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid MFMediaType_Audio = new("73647561-0000-0010-8000-00aa00389b71");
    private static readonly Guid MFAudioFormat_PCM = new("00000001-0000-0010-8000-00aa00389b71");
    private static readonly Guid MF_MT_AUDIO_NUM_CHANNELS = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    private static readonly Guid MF_MT_AUDIO_SAMPLES_PER_SECOND = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    private static readonly Guid MF_MT_AUDIO_BITS_PER_SAMPLE = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    private static readonly Guid MF_BYTESTREAM_ORIGIN_NAME = new("fc358288-3cb6-460c-a424-b6681260375a");
    private static readonly Guid MF_BYTESTREAM_CONTENT_TYPE = new("fc358289-3cb6-460c-a424-b6681260375a");

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFAttributes
    {
        [PreserveSig] int GetItem(in Guid guidKey, IntPtr pValue);
        [PreserveSig] int GetItemType(in Guid guidKey, out int pType);
        [PreserveSig] int CompareItem(in Guid guidKey, IntPtr value, out bool pbResult);
        [PreserveSig] int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
        [PreserveSig] int GetUINT32(in Guid guidKey, out uint punValue);
        [PreserveSig] int GetUINT64(in Guid guidKey, out ulong punValue);
        [PreserveSig] int GetDouble(in Guid guidKey, out double pfValue);
        [PreserveSig] int GetGUID(in Guid guidKey, out Guid pguidValue);
        [PreserveSig] int GetStringLength(in Guid guidKey, out uint pcchLength);
        [PreserveSig] int GetString(in Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] int GetAllocatedString(in Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] int GetBlobSize(in Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] int GetBlob(in Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] int GetAllocatedBlob(in Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] int GetUnknown(in Guid guidKey, in Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] int SetItem(in Guid guidKey, IntPtr value);
        [PreserveSig] int DeleteItem(in Guid guidKey);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(in Guid guidKey, uint unValue);
        [PreserveSig] int SetUINT64(in Guid guidKey, ulong unValue);
        [PreserveSig] int SetDouble(in Guid guidKey, double fValue);
        [PreserveSig] int SetGUID(in Guid guidKey, in Guid guidValue);
        [PreserveSig] int SetString(in Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] int SetBlob(in Guid guidKey, IntPtr pBuf, uint cbBufSize);
        [PreserveSig] int SetUnknown(in Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out uint pcItems);
        [PreserveSig] int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] int CopyAllItems(IMFAttributes pDest);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaType : IMFAttributes
    {
        [PreserveSig] new int GetItem(in Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType(in Guid guidKey, out int pType);
        [PreserveSig] new int CompareItem(in Guid guidKey, IntPtr value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
        [PreserveSig] new int GetUINT32(in Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64(in Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble(in Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID(in Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength(in Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString(in Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString(in Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize(in Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob(in Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob(in Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown(in Guid guidKey, in Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem(in Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem(in Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32(in Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64(in Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble(in Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID(in Guid guidKey, in Guid guidValue);
        [PreserveSig] new int SetString(in Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob(in Guid guidKey, IntPtr pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown(in Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
        [PreserveSig] int GetMajorType(out Guid pguidMajorType);
        [PreserveSig] int IsCompressedFormat(out bool pfCompressed);
        [PreserveSig] int IsEqual(IMFMediaType pIMediaType, out uint pdwFlags);
        [PreserveSig] int GetRepresentation(Guid guidRepresentation, out IntPtr ppvRepresentation);
        [PreserveSig] int FreeRepresentation(Guid guidRepresentation, IntPtr pvRepresentation);
    }

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        [PreserveSig] int GetStreamSelection(uint dwStreamIndex, out bool pfSelected);
        [PreserveSig] int SetStreamSelection(uint dwStreamIndex, bool fSelected);
        [PreserveSig] int GetNativeMediaType(uint dwStreamIndex, uint dwMediaTypeIndex, [MarshalAs(UnmanagedType.IUnknown)] out object ppMediaType);
        [PreserveSig] int GetCurrentMediaType(uint dwStreamIndex, [MarshalAs(UnmanagedType.IUnknown)] out object ppMediaType);
        [PreserveSig] int SetCurrentMediaType(uint dwStreamIndex, IntPtr pdwReserved, IMFMediaType pMediaType);
        [PreserveSig] int SetCurrentPosition(in Guid guidTimeFormat, IntPtr varPosition);
        [PreserveSig] int ReadSample(uint dwStreamIndex, uint dwControlFlags, out uint pdwActualStreamIndex,
            out uint pdwStreamFlags, out long pllTimestamp, [MarshalAs(UnmanagedType.IUnknown)] out object? ppSample);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSample : IMFAttributes
    {
        [PreserveSig] new int GetItem(in Guid guidKey, IntPtr pValue);
        [PreserveSig] new int GetItemType(in Guid guidKey, out int pType);
        [PreserveSig] new int CompareItem(in Guid guidKey, IntPtr value, out bool pbResult);
        [PreserveSig] new int Compare(IMFAttributes pTheirs, int matchType, out bool pbResult);
        [PreserveSig] new int GetUINT32(in Guid guidKey, out uint punValue);
        [PreserveSig] new int GetUINT64(in Guid guidKey, out ulong punValue);
        [PreserveSig] new int GetDouble(in Guid guidKey, out double pfValue);
        [PreserveSig] new int GetGUID(in Guid guidKey, out Guid pguidValue);
        [PreserveSig] new int GetStringLength(in Guid guidKey, out uint pcchLength);
        [PreserveSig] new int GetString(in Guid guidKey, IntPtr pwszValue, uint cchBufSize, out uint pcchLength);
        [PreserveSig] new int GetAllocatedString(in Guid guidKey, out IntPtr ppwszValue, out uint pcchLength);
        [PreserveSig] new int GetBlobSize(in Guid guidKey, out uint pcbBlobSize);
        [PreserveSig] new int GetBlob(in Guid guidKey, IntPtr pBuf, uint cbBufSize, out uint pcbBlobSize);
        [PreserveSig] new int GetAllocatedBlob(in Guid guidKey, out IntPtr ppBuf, out uint pcbSize);
        [PreserveSig] new int GetUnknown(in Guid guidKey, in Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        [PreserveSig] new int SetItem(in Guid guidKey, IntPtr value);
        [PreserveSig] new int DeleteItem(in Guid guidKey);
        [PreserveSig] new int DeleteAllItems();
        [PreserveSig] new int SetUINT32(in Guid guidKey, uint unValue);
        [PreserveSig] new int SetUINT64(in Guid guidKey, ulong unValue);
        [PreserveSig] new int SetDouble(in Guid guidKey, double fValue);
        [PreserveSig] new int SetGUID(in Guid guidKey, in Guid guidValue);
        [PreserveSig] new int SetString(in Guid guidKey, [MarshalAs(UnmanagedType.LPWStr)] string wszValue);
        [PreserveSig] new int SetBlob(in Guid guidKey, IntPtr pBuf, uint cbBufSize);
        [PreserveSig] new int SetUnknown(in Guid guidKey, [MarshalAs(UnmanagedType.IUnknown)] object pUnknown);
        [PreserveSig] new int LockStore();
        [PreserveSig] new int UnlockStore();
        [PreserveSig] new int GetCount(out uint pcItems);
        [PreserveSig] new int GetItemByIndex(uint unIndex, out Guid pguidKey, IntPtr pValue);
        [PreserveSig] new int CopyAllItems(IMFAttributes pDest);
        [PreserveSig] int GetSampleFlags(out uint pdwSampleFlags);
        [PreserveSig] int SetSampleFlags(uint dwSampleFlags);
        [PreserveSig] int GetSampleTime(out long phnsSampleTime);
        [PreserveSig] int SetSampleTime(long hnsSampleTime);
        [PreserveSig] int GetSampleDuration(out long phnsSampleDuration);
        [PreserveSig] int SetSampleDuration(long hnsSampleDuration);
        [PreserveSig] int GetBufferCount(out uint pdwBufferCount);
        [PreserveSig] int GetBufferByIndex(uint dwIndex, [MarshalAs(UnmanagedType.IUnknown)] out object ppBuffer);
        [PreserveSig] int ConvertToContiguousBuffer([MarshalAs(UnmanagedType.IUnknown)] out object ppBuffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr ppbBuffer, out uint pcbMaxLength, out uint pcbCurrentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out uint pcbCurrentLength);
        [PreserveSig] int SetCurrentLength(uint cbCurrentLength);
        [PreserveSig] int GetMaxLength(out uint pcbMaxLength);
    }
}
