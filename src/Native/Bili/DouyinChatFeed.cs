using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

/// <summary>One room, dispatcher thread. Prefer protocol messages and preserve the first observation time.</summary>
internal sealed class DouyinChatFeed
{
    private const int Capacity = 2048;
    private static readonly TimeSpan PairWindow = TimeSpan.FromSeconds(10);
    private readonly Observations _pending = new();
    private readonly Observations _sent = new();
    // First-batch rows have no confirmed live identity. Their display and query
    // deduplication must never consume the pairing slot for a live resource action.
    private readonly Observations _initialPending = new();
    private readonly Observations _initialShown = new();
    private readonly Dictionary<string, DateTimeOffset> _firstPageObservations = [];
    private readonly Queue<string> _recentPageIds = [];
    private long _lastIndex = -1;
    private bool _initialized;

    public bool Push(BiliDanmakuMessage message, out BiliDanmakuMessage received)
    {
        received = message;
        if (message.LateIdentity)
        {
            if (message.MessageId is { } id && _firstPageObservations.Remove(id, out var first) &&
                first < received.ReceivedAt)
                received = received with { ReceivedAt = first };
            return true;
        }
        if (message.GiftId is not null) return true;
        // A late push accounts for exactly one already displayed page row. A push
        // during the grace period replaces one pending row and consumes its match.
        if (_sent.TakeCounterpart(message, out var sent))
        {
            if (message.UserId is null)
            {
                RememberPageObservation(message, sent.ReceivedAt);
                return false;
            }
            received = message with { ReceivedAt = sent.ReceivedAt, LateIdentity = true };
            return true;
        }
        if (_pending.TakeCounterpart(message, out var page))
        {
            if (page.ReceivedAt < message.ReceivedAt)
            {
                RememberPageObservation(message, page.ReceivedAt);
                received = message with { ReceivedAt = page.ReceivedAt };
            }
        }
        else
        {
            _sent.Add(message);
            if (_lastIndex < 0) _initialShown.Add(message);
            else if (!_initialPending.TakeCounterpart(message, out _) && _initialShown.TakeCounterpart(message, out _))
                received = message with { HistoryAlreadyDisplayed = true };
        }
        return true;
    }

    private void RememberPageObservation(BiliDanmakuMessage message, DateTimeOffset first)
    {
        // The codec can complete a verified timed push with a second frame for the same ID.
        if (message.UserId is not null || message.SentAt is null || message.MessageId is not { } id ||
            first >= message.ReceivedAt || !_firstPageObservations.TryAdd(id, first)) return;
        _recentPageIds.Enqueue(id);
        if (_recentPageIds.Count > DouyinPacketCodec.ReplayCapacity)
            _firstPageObservations.Remove(_recentPageIds.Dequeue());
    }

    public IReadOnlyList<BiliDanmakuMessage> Page(string json, DateTimeOffset now)
    {
        if (json.Length > 512 * 1024) return [];
        try
        {
            using var data = JsonDocument.Parse(json);
            var array = data.RootElement;
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > 256) return [];
            // An initially empty list can populate asynchronously with history. Keep those
            // queries visible, but only an identified live push can authorize a write.
            bool uncertain = _lastIndex < 0;
            foreach (var row in array.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3
                    || row[0].ValueKind != JsonValueKind.Number || !row[0].TryGetInt64(out var index)
                    || index <= _lastIndex || index > int.MaxValue
                    || row[1].ValueKind != JsonValueKind.String || row[2].ValueKind != JsonValueKind.String) continue;
                _lastIndex = index;
                if (!_initialized) continue;
                var user = row[1].GetString()!.Trim();
                var text = row[2].GetString()!.Trim();
                if (user.Length is 0 or > 128 || text.Length is 0 or > 1024) continue;
                var page = new BiliDanmakuMessage(now, user, text)
                {
                    FromPage = true,
                    UnconfirmedHistory = uncertain,
                };
                var shown = uncertain ? _initialShown : _sent;
                var pending = uncertain ? _initialPending : _pending;
                if (!shown.TakeCounterpart(page, out _) && pending.Count < Capacity) pending.Add(page);
            }
            _initialized = true;
        }
        catch (JsonException) { return []; }

        List<BiliDanmakuMessage> ready = [];
        Collect(_initialPending, _initialShown);
        Collect(_pending, _sent);
        return ready;

        void Collect(Observations pending, Observations shown)
        {
            while (pending.First is { } first && now - first.ReceivedAt >= TimeSpan.FromSeconds(2))
            {
                var message = pending.RemoveFirst();
                if (now - message.ReceivedAt > PairWindow) continue;
                shown.Add(message);
                ready.Add(message);
            }
        }
    }

    // Same-channel identity comes from the DOM index or packet ID. Keep one FIFO
    // entry per occurrence, indexed by source and text for cross-channel pairing.
    private sealed class Observations
    {
        private readonly LinkedList<BiliDanmakuMessage> _order = new();
        private readonly Dictionary<(bool Page, string User, string Text),
            Queue<LinkedListNode<BiliDanmakuMessage>>> _groups = [];

        public int Count => _order.Count;
        public BiliDanmakuMessage? First => _order.First?.Value;

        public void Add(BiliDanmakuMessage message)
        {
            if (Count == Capacity) RemoveFirst();
            var key = (message.FromPage, message.UserName.Trim(), message.Text.Trim());
            if (!_groups.TryGetValue(key, out var group)) _groups[key] = group = new();
            group.Enqueue(_order.AddLast(message));
        }

        public bool TakeCounterpart(BiliDanmakuMessage message, out BiliDanmakuMessage matched)
        {
            var key = (!message.FromPage, message.UserName.Trim(), message.Text.Trim());
            while (_groups.TryGetValue(key, out var group))
            {
                matched = Remove(group.Peek().Value);
                if (message.ReceivedAt - matched.ReceivedAt <= PairWindow) return true;
            }
            matched = default;
            return false;
        }

        public BiliDanmakuMessage RemoveFirst() => Remove(_order.First!.Value);

        private BiliDanmakuMessage Remove(BiliDanmakuMessage message)
        {
            var key = (message.FromPage, message.UserName.Trim(), message.Text.Trim());
            var group = _groups[key];
            _order.Remove(group.Dequeue());
            if (group.Count == 0) _groups.Remove(key);
            return message;
        }
    }
}
