namespace LiKanhaiTools.Native.Bili;

/// <summary>
/// A live-connection error that retrying cannot fix (invalid room, rejected
/// authentication, incompatible API shape). The client stops instead of
/// entering the transient-error backoff loop.
/// </summary>
internal sealed class BiliFatalException(string message, Exception? inner = null)
    : Exception(message, inner);
