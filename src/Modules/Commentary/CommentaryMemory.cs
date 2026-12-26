namespace LiKanhaiTools;

/// <summary>
/// Maintains the rolling 5-line anti-repetition memory ring, campaign arc ledger and viewer-officer bindings.
/// Pure in-memory domain state (not thread-safe; callers synchronize access).
/// </summary>
internal sealed class CommentaryMemory
{
    public const int MaxRecentEntries = 5;

    private readonly Queue<string> _recent = new();
    private readonly Dictionary<string, int> _cityCaptures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _supplyCutCounts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _siegeFailures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _factionStreaks = new(StringComparer.Ordinal);
    private readonly List<string> _eliminatedFactions = [];
    private readonly Dictionary<string, string> _viewerByOfficer = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> RecentEntries => Array.AsReadOnly(_recent.ToArray());

    public IReadOnlyDictionary<string, string> ViewerBindings =>
        new Dictionary<string, string>(_viewerByOfficer, StringComparer.OrdinalIgnoreCase);

    public void AddRecent(string line)
    {
        string trimmed = (line ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        if (trimmed.Length > 100)
        {
            trimmed = trimmed[..100] + "…";
        }

        _recent.Enqueue(trimmed);
        while (_recent.Count > MaxRecentEntries)
        {
            _recent.Dequeue();
        }
    }

    public void SetViewerOfficer(string officerName, string viewerNickname)
    {
        string officer = (officerName ?? "").Trim();
        string viewer = (viewerNickname ?? "").Trim();
        if (officer.Length == 0 || viewer.Length == 0)
        {
            return;
        }

        _viewerByOfficer[officer] = viewer;
    }

    public void RemoveViewerOfficer(string officerName)
    {
        string officer = (officerName ?? "").Trim();
        if (officer.Length > 0)
        {
            _viewerByOfficer.Remove(officer);
        }
    }

    public void UpdateViewerBindings(IReadOnlyDictionary<string, string> bindings)
    {
        _viewerByOfficer.Clear();
        foreach (var (officer, viewer) in bindings)
        {
            SetViewerOfficer(officer, viewer);
        }
    }

    public bool TryGetViewerForOfficer(string officerName, out string viewerNickname)
    {
        string officer = (officerName ?? "").Trim();
        if (officer.Length > 0 && _viewerByOfficer.TryGetValue(officer, out string? found))
        {
            viewerNickname = found;
            return true;
        }

        viewerNickname = "";
        return false;
    }

    public (string Viewer, string Officer)? FindViewerMatch(CommentaryEvent gameEvent)
    {
        if (!string.IsNullOrWhiteSpace(gameEvent.ViewerNickname) &&
            !string.IsNullOrWhiteSpace(gameEvent.ViewerOfficer))
        {
            return (gameEvent.ViewerNickname.Trim(), gameEvent.ViewerOfficer.Trim());
        }

        foreach (string officer in gameEvent.Officers)
        {
            if (TryGetViewerForOfficer(officer, out string viewer))
            {
                return (viewer, officer.Trim());
            }
        }

        return null;
    }

    public void RecordEvent(CommentaryEvent gameEvent)
    {
        string region = gameEvent.Region.Trim();
        string attacker = gameEvent.AttackerFaction.Trim();
        string defender = gameEvent.DefenderFaction.Trim();

        if (gameEvent.Kind == CommentaryEventKind.CityCaptured && region.Length > 0)
        {
            _cityCaptures[region] = _cityCaptures.GetValueOrDefault(region) + 1;
            if (attacker.Length > 0)
            {
                _factionStreaks[attacker] = _factionStreaks.GetValueOrDefault(attacker) + 1;
            }

            if (defender.Length > 0)
            {
                _factionStreaks[defender] = 0;
            }
        }

        if (gameEvent.Kind == CommentaryEventKind.FactionEliminated && defender.Length > 0)
        {
            if (!_eliminatedFactions.Contains(defender, StringComparer.Ordinal))
            {
                _eliminatedFactions.Add(defender);
            }

            if (attacker.Length > 0)
            {
                _factionStreaks[attacker] = _factionStreaks.GetValueOrDefault(attacker) + 1;
            }
        }

        if (gameEvent.Kind == CommentaryEventKind.SiegeStalemate && attacker.Length > 0 && region.Length > 0)
        {
            string key = $"{attacker}@{region}";
            _siegeFailures[key] = _siegeFailures.GetValueOrDefault(key) + 1;
        }

        if (gameEvent.Kind == CommentaryEventKind.SupplyCut || gameEvent.SupplyCut)
        {
            if (gameEvent.Officers.Count > 0)
            {
                foreach (string officer in gameEvent.Officers)
                {
                    string name = officer.Trim();
                    if (name.Length > 0)
                    {
                        _supplyCutCounts[name] = _supplyCutCounts.GetValueOrDefault(name) + 1;
                    }
                }
            }
            else if (attacker.Length > 0)
            {
                _supplyCutCounts[attacker] = _supplyCutCounts.GetValueOrDefault(attacker) + 1;
            }
        }
    }

    public IReadOnlyList<string> BuildArcTags(string? focusRegion = null, string? attackerFaction = null,
        string? defenderFaction = null, IReadOnlyList<string>? officers = null)
    {
        var tags = new List<string>(6);

        string region = (focusRegion ?? "").Trim();
        if (region.Length > 0 && _cityCaptures.TryGetValue(region, out int captures) && captures >= 2)
        {
            tags.Add($"{region}已是本局第{captures}次易手");
        }

        string attacker = (attackerFaction ?? "").Trim();
        if (attacker.Length > 0 && region.Length > 0 &&
            _siegeFailures.TryGetValue($"{attacker}@{region}", out int failures) && failures >= 2)
        {
            tags.Add($"{attacker}在{region}已是第{failures}次久攻不下");
        }

        if (attacker.Length > 0 && _factionStreaks.TryGetValue(attacker, out int streak) && streak >= 2)
        {
            tags.Add($"{attacker}近期已连下{streak}城势头正盛");
        }

        if (officers is not null)
        {
            foreach (string rawOfficer in officers)
            {
                string officer = rawOfficer.Trim();
                if (officer.Length > 0 && _supplyCutCounts.TryGetValue(officer, out int cuts) && cuts >= 2)
                {
                    tags.Add($"{officer}本局已第{cuts}次被断粮");
                }
            }
        }

        if (attacker.Length > 0 && _supplyCutCounts.TryGetValue(attacker, out int factionCuts) && factionCuts >= 2)
        {
            tags.Add($"{attacker}已第{factionCuts}次遭遇断粮");
        }

        if (_eliminatedFactions.Count > 0)
        {
            string latest = _eliminatedFactions[^1];
            string defender = (defenderFaction ?? "").Trim();
            if (!string.Equals(latest, defender, StringComparison.Ordinal))
            {
                tags.Add($"本局已出局势力：{string.Join("、", _eliminatedFactions.TakeLast(3))}");
            }
        }

        return Array.AsReadOnly(tags.ToArray());
    }

    public int GetCityCaptureCount(string region) =>
        _cityCaptures.GetValueOrDefault((region ?? "").Trim());

    public int GetSupplyCutCount(string target) =>
        _supplyCutCounts.GetValueOrDefault((target ?? "").Trim());

    public void Reset(bool keepViewerBindings = true)
    {
        _recent.Clear();
        _cityCaptures.Clear();
        _supplyCutCounts.Clear();
        _siegeFailures.Clear();
        _factionStreaks.Clear();
        _eliminatedFactions.Clear();
        if (!keepViewerBindings)
        {
            _viewerByOfficer.Clear();
        }
    }
}
