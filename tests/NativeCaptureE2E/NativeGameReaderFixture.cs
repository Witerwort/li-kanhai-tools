namespace LiKanhaiTools.Native.Game;

// This synthetic capture runner never subscribes to the live rebirth reader.
// Fail loudly if a test attempts to use that adapter without the full game host.
internal static class NativeGameReader
{
    internal static byte[]? RebirthCaptureRecord(byte[]? rows, int id) =>
        throw new InvalidOperationException("The synthetic capture runner cannot read rebirth officer records.");

    internal static string RebirthFingerprint(byte[] row) =>
        throw new InvalidOperationException("The synthetic capture runner cannot fingerprint rebirth officer records.");
}
