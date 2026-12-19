namespace LiKanhaiTools;

// Owned by one UI dispatcher. Compare on that same dispatcher after each await.
internal sealed class LatestRequest
{
    private long _generation;

    public long Begin() => ++_generation;
    public void Invalidate() => ++_generation;
    public bool Current(long generation) => generation == _generation;
}
