namespace LiKanhaiTools;

/// <summary>
/// Preemptive playback queue for commentary utterances.
/// Enforces bounded capacity (default 3), 15-second expiry for non-P0 items,
/// P0 priority insertion with idle-recap interruption signaling, and pause/resume/clear state.
/// </summary>
internal sealed class CommentaryPlaybackQueue
{
    public const int DefaultMaxCapacity = 3;
    public const int DefaultNormalExpirySeconds = 15;

    private readonly object _sync = new();
    private readonly List<CommentaryPlaybackItem> _items = [];
    private readonly Func<DateTimeOffset> _clock;
    private readonly int _maxCapacity;
    private readonly TimeSpan _normalExpiry;

    public CommentaryPlaybackQueue(
        int maxCapacity = DefaultMaxCapacity,
        TimeSpan? normalExpiry = null,
        Func<DateTimeOffset>? clock = null)
    {
        _maxCapacity = Math.Max(1, maxCapacity);
        _normalExpiry = normalExpiry ?? TimeSpan.FromSeconds(DefaultNormalExpirySeconds);
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public int Count
    {
        get { lock (_sync) return _items.Count; }
    }

    public bool IsPaused
    {
        get { lock (_sync) return _isPaused; }
    }

    public CommentaryPlaybackItem? Current
    {
        get { lock (_sync) return _current; }
    }

    public int ExpiredCount
    {
        get { lock (_sync) return _expiredCount; }
    }

    public int EvictedCount
    {
        get { lock (_sync) return _evictedCount; }
    }

    private bool _isPaused;
    private CommentaryPlaybackItem? _current;
    private int _expiredCount;
    private int _evictedCount;

    /// <summary>
    /// Enqueues an item and returns true if the currently playing utterance should be interrupted immediately
    /// (e.g., a P0 critical event arrives while an idle warmup recap is playing).
    /// </summary>
    public bool Enqueue(CommentaryPlaybackItem item)
    {
        lock (_sync)
        {
            DateTimeOffset now = _clock();
            PurgeExpiredLocked(now);

            var stamped = item.EnqueuedAt == default ? item with { EnqueuedAt = now } : item;
            bool isCritical = stamped.Utterance.Priority == CommentaryPriority.P0Critical;

            if (isCritical)
            {
                int insertAt = 0;
                while (insertAt < _items.Count && _items[insertAt].Utterance.Priority == CommentaryPriority.P0Critical)
                {
                    insertAt++;
                }

                _items.Insert(insertAt, stamped);
            }
            else
            {
                _items.Add(stamped);
            }

            while (_items.Count > _maxCapacity)
            {
                int evictIndex = FindLowestPriorityOldestIndexLocked();
                _items.RemoveAt(evictIndex);
                _evictedCount++;
            }

            return isCritical && _current is not null &&
                   (_current.Utterance.IsIdleRecap || _current.Utterance.Priority == CommentaryPriority.P3Background);
        }
    }

    public bool TryDequeue(out CommentaryPlaybackItem? item)
    {
        lock (_sync)
        {
            if (_isPaused)
            {
                item = null;
                return false;
            }

            DateTimeOffset now = _clock();
            PurgeExpiredLocked(now);

            if (_items.Count == 0)
            {
                item = null;
                return false;
            }

            item = _items[0];
            _items.RemoveAt(0);
            _current = item;
            return true;
        }
    }

    public void MarkCompleted(CommentaryPlaybackItem item)
    {
        lock (_sync)
        {
            if (ReferenceEquals(_current, item))
            {
                _current = null;
            }
        }
    }

    public void Pause()
    {
        lock (_sync)
        {
            _isPaused = true;
        }
    }

    public void Resume()
    {
        lock (_sync)
        {
            _isPaused = false;
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _items.Clear();
            _current = null;
        }
    }

    public IReadOnlyList<CommentaryPlaybackItem> SnapshotPending()
    {
        lock (_sync)
        {
            return Array.AsReadOnly(_items.ToArray());
        }
    }

    private void PurgeExpiredLocked(DateTimeOffset now)
    {
        for (int index = _items.Count - 1; index >= 0; index--)
        {
            var candidate = _items[index];
            if (candidate.Utterance.Priority == CommentaryPriority.P0Critical)
            {
                continue;
            }

            if ((now - candidate.EnqueuedAt) > _normalExpiry)
            {
                _items.RemoveAt(index);
                _expiredCount++;
            }
        }
    }

    private int FindLowestPriorityOldestIndexLocked()
    {
        int bestIndex = 0;
        CommentaryPriority lowestPriority = _items[0].Utterance.Priority;
        for (int index = 1; index < _items.Count; index++)
        {
            var priority = _items[index].Utterance.Priority;
            if (priority > lowestPriority)
            {
                lowestPriority = priority;
                bestIndex = index;
            }
        }

        return bestIndex;
    }
}
