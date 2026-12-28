namespace LiKanhaiTools.Native.Commands;

/// <summary>Per-resource and per-city deadlines. Call Mark only after a verified game write.</summary>
internal sealed class CityCooldown
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Resource, int CityId), double> _until = [];
    private Func<string, int>? _configuredSeconds;

    internal int Remaining(int cityId, double now, string resource = "troops")
    {
        lock (_gate)
            return Math.Max(0, (int)Math.Ceiling((_until.GetValueOrDefault((resource, cityId))) - now));
    }

    internal void Mark(int cityId, int minutes, double now, string resource = "troops") =>
        MarkSeconds(cityId, minutes * 60, now, resource);

    internal void MarkSeconds(int cityId, int seconds, double now, string resource = "troops")
    {
        lock (_gate)
        {
            seconds = _configuredSeconds?.Invoke(resource) ?? seconds;
            if (seconds > 0) _until[(resource, cityId)] = now + seconds;
            else _until.Remove((resource, cityId));
        }
    }

    internal void Reconfigure(double now, Func<string, int> previous, Func<string, int> next,
        Action<IReadOnlyDictionary<string, double>> save, bool reset = false) =>
        ReconfigureSeconds(now, resource => previous(resource) * 60, resource => next(resource) * 60, save, reset);

    internal void ReconfigureSeconds(double now, Func<string, int> previous, Func<string, int> next,
        Action<IReadOnlyDictionary<string, double>> save, bool reset = false)
    {
        lock (_gate)
        {
            var adjusted = new Dictionary<(string Resource, int CityId), double>();
            if (!reset)
            {
                foreach (var (key, deadline) in _until)
                {
                    int oldSeconds = previous(key.Resource);
                    int newSeconds = next(key.Resource);
                    if (deadline <= now || oldSeconds <= 0 || newSeconds <= 0) continue;
                    double adjustedDeadline = deadline + newSeconds - oldSeconds;
                    if (adjustedDeadline > now) adjusted.Add(key, adjustedDeadline);
                }
            }
            save(adjusted.ToDictionary(x => $"{x.Key.Resource}:{x.Key.CityId}", x => x.Value));
            _until.Clear();
            foreach (var (key, deadline) in adjusted) _until.Add(key, deadline);
            _configuredSeconds = next;
        }
    }

    internal void Clear()
    {
        lock (_gate) _until.Clear();
    }

    internal IReadOnlyDictionary<(string Resource, int CityId), double> Snapshot()
    {
        lock (_gate) return new Dictionary<(string, int), double>(_until);
    }

    /// <summary>Read the old settings.json city_cooldowns map, including 1.1 city-only keys.</summary>
    internal void Restore(IReadOnlyDictionary<string, double> saved, double now)
    {
        lock (_gate)
        {
            // The Python loader applies structured keys first, then legacy city-only
            // troop keys, so legacy entries win if both spellings are present.
            foreach (bool legacyOnly in new[] { false, true })
            foreach (var (key, deadline) in saved)
            {
                if (!double.IsFinite(deadline) || !(now < deadline && deadline <= now + 86400))
                    continue;
                int colon = key.IndexOf(':');
                if ((colon < 0) != legacyOnly) continue;
                RestoreEntry(key, colon, deadline);
            }
        }
    }

    private void RestoreEntry(string key, int colon, double deadline)
    {
        string resource = colon < 0 ? "troops" : key[..colon];
        string cityText = colon < 0 ? key : key[(colon + 1)..];
        if (resource is not ("troops" or "gold" or "food")
            || !int.TryParse(cityText, out int cityId)
            || cityId is < 1 or > 51
            || cityText.Length == 0
            || cityText.Any(c => c < '0' || c > '9'))
            return;
        _until[(resource, cityId)] = deadline;
    }

    internal IReadOnlyDictionary<string, double> Export(double now)
    {
        lock (_gate)
            return _until.Where(x => x.Value > now)
                .ToDictionary(x => $"{x.Key.Resource}:{x.Key.CityId}", x => x.Value);
    }
}
