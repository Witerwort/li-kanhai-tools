using System.Text.Json;

namespace LiKanhaiTools.Native.Bili;

/// <summary>One room, dispatcher thread. Prefer protocol messages; page-only rows are read-only.</summary>
internal sealed class DouyinChatFeed
{
    private const int Capacity = 2048;
    private readonly Dictionary<(string User, string Text), BiliDanmakuMessage> _pending = [];
    private readonly Dictionary<(string User, string Text), BiliDanmakuMessage> _sent = [];
    private long _lastIndex = -1;
    private bool _initialized;

    public bool Push(BiliDanmakuMessage message)
    {
        var key = (message.UserName.Trim(), message.Text.Trim());
        _pending.Remove(key);
        if (Recent(key, message.ReceivedAt) && _sent[key].QueryOnly) return false;
        Remember(key, message);
        return true;
    }

    public IReadOnlyList<BiliDanmakuMessage> Page(string json, DateTimeOffset now)
    {
        if (json.Length > 512 * 1024) return [];
        try
        {
            using var data = JsonDocument.Parse(json);
            var array = data.RootElement;
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > 256) return [];
            foreach (var row in array.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != 3
                    || row[0].ValueKind != JsonValueKind.Number || !row[0].TryGetInt64(out var index)
                    || index <= _lastIndex || index > int.MaxValue
                    || row[1].ValueKind != JsonValueKind.String || row[2].ValueKind != JsonValueKind.String) continue;
                _lastIndex = index;
                if (!_initialized || _pending.Count >= Capacity) continue;
                var key = (User: row[1].GetString()!.Trim(), Text: row[2].GetString()!.Trim());
                if (key.User.Length is 0 or > 128 || key.Text.Length is 0 or > 1024 || Recent(key, now)) continue;
                _pending.TryAdd(key, new BiliDanmakuMessage(now, key.User, key.Text) { QueryOnly = true });
            }
            _initialized = true;
        }
        catch (JsonException) { return []; }

        List<BiliDanmakuMessage> ready = [];
        foreach (var (key, message) in _pending)
        {
            if (now - message.ReceivedAt < TimeSpan.FromSeconds(2)) continue;
            _pending.Remove(key);
            if (now - message.ReceivedAt > TimeSpan.FromSeconds(10)) continue;
            Remember(key, message);
            ready.Add(message);
        }
        return ready;
    }

    private bool Recent((string, string) key, DateTimeOffset now) =>
        _sent.TryGetValue(key, out var prior) && now - prior.ReceivedAt <= TimeSpan.FromSeconds(10);

    private void Remember((string, string) key, BiliDanmakuMessage message)
    {
        if (_sent.Count >= Capacity) _sent.Remove(_sent.MinBy(pair => pair.Value.ReceivedAt).Key);
        _sent[key] = message;
    }
}
