using System.Diagnostics;

namespace LiKanhaiTools.Native.Overlay;

/// <summary>Bounded, monotonic-time result storage; caller owns UI-thread synchronization.</summary>
internal sealed class OverlayResultQueue
{
    private readonly Func<long> _now;
    private readonly long _frequency;
    private readonly List<(string Text, long ExpiresAt)> _entries = [];
    private int _capacity;

    public OverlayResultQueue(int capacity, Func<long>? timestamp = null, long? frequency = null)
    {
        _now = timestamp ?? Stopwatch.GetTimestamp;
        _frequency = frequency ?? Stopwatch.Frequency;
        if (_frequency <= 0) throw new ArgumentOutOfRangeException(nameof(frequency));
        Capacity = capacity;
    }

    public int Capacity
    {
        get => _capacity;
        set
        {
            if (value is < 1 or > 20) throw new ArgumentOutOfRangeException(nameof(value));
            _capacity = value;
            Trim();
        }
    }

    public void Add(string text, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero || duration > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(duration));
        Expire();
        var ticks = checked((long)Math.Ceiling(duration.TotalSeconds * _frequency));
        _entries.Add((text, checked(_now() + ticks)));
        Trim();
    }

    public bool Expire()
    {
        var current = _now();
        return _entries.RemoveAll(entry => entry.ExpiresAt <= current) > 0;
    }

    public IReadOnlyList<string> Snapshot()
    {
        Expire();
        return _entries.Select(entry => entry.Text).ToArray();
    }

    public void Clear() => _entries.Clear();

    private void Trim()
    {
        var excess = _entries.Count - _capacity;
        if (excess > 0) _entries.RemoveRange(0, excess);
    }
}
