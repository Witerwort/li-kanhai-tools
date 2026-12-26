using System.Text;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools;

/// <summary>
/// Pure in-memory tactical translator turning F03 live capture frames (units, damage ring,
/// game logs and city ownership diffs) into deduplicated CommentaryEvent items.
/// Zero process or disk dependencies for deterministic offline testing.
/// </summary>
internal sealed class LiveTacticalTranslator
{
    private static readonly TimeSpan MarchDedupeWindow = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan CombatAggregateCooldown = TimeSpan.FromSeconds(12);
    private const int MinCombatDamageToReport = 800;
    private const int MinCombatHitsToReport = 3;

    private sealed class CombatBucket
    {
        public int CityId { get; init; }
        public bool IsSiege { get; set; }
        public int TotalDamage { get; set; }
        public int HitCount { get; set; }
        public int AttackerForceId { get; set; }
        public int DefenderForceId { get; set; }
        public HashSet<int> Officers { get; } = [];
        public DateTimeOffset LastReportedAt { get; set; } = DateTimeOffset.MinValue;
    }

    private readonly Dictionary<int, int> _previousCities = [];
    private readonly Dictionary<int, string> _cityNames = [];
    private readonly Dictionary<int, string> _forceNames = [];
    private readonly Dictionary<int, string> _personNames = [];
    private readonly Dictionary<(int LeaderId, int TargetCityId), DateTimeOffset> _recentMarches = [];
    private readonly Dictionary<int, CombatBucket> _combatBuckets = [];
    private readonly HashSet<string> _activeFronts = new(StringComparer.Ordinal);
    private ulong _lastDamageCounter;
    private bool _hasBaseline;

    public IReadOnlyList<CommentaryEvent> ProcessFrame(
        DateTimeOffset observedAt,
        CaptureEvidenceFrame evidence,
        GameSnapshot snapshot,
        IReadOnlyDictionary<int, string> personNames,
        IReadOnlyList<DecodedGameLog> newLogs,
        bool isSaveBoundary)
    {
        UpdateDictionaries(evidence, personNames);

        if (isSaveBoundary || !_hasBaseline)
        {
            ResetBaseline(snapshot, evidence);
            return Array.Empty<CommentaryEvent>();
        }

        var events = new List<CommentaryEvent>(8);
        CollectCityAndFactionChanges(observedAt, snapshot, events);
        CollectMarchAndSiegeApproaches(observedAt, evidence, snapshot, events);
        CollectLiveCombatDamage(observedAt, evidence, snapshot, events);
        CollectLogEvents(observedAt, newLogs, events);

        _previousCities.Clear();
        foreach (var (cityId, forceId) in snapshot.Cities)
        {
            _previousCities[cityId] = forceId;
        }

        return Array.AsReadOnly(events.ToArray());
    }

    public string BuildWorldRecapSummary()
    {
        if (_previousCities.Count == 0)
        {
            return "暂未读取到完整城池版图，等待战绩监控同步最新战局。";
        }

        var topForces = _previousCities
            .Where(pair => pair.Value > 0)
            .GroupBy(pair => pair.Value)
            .Select(group => (ForceId: group.Key, Cities: group.Count()))
            .OrderByDescending(item => item.Cities)
            .ThenBy(item => item.ForceId)
            .Take(4)
            .Select(item => $"{ResolveForceName(item.ForceId)}（{item.Cities}城）")
            .ToArray();

        var sb = new StringBuilder(128);
        if (topForces.Length > 0)
        {
            sb.Append("当前天下格局领先势力：").Append(string.Join("、", topForces)).Append('。');
        }

        if (_activeFronts.Count > 0)
        {
            sb.Append("近期活跃战区：").Append(string.Join("、", _activeFronts.Take(3))).Append('。');
        }

        return sb.Length > 0 ? sb.ToString() : "天下诸侯暂呈对峙态势。";
    }

    public void Reset()
    {
        _previousCities.Clear();
        _recentMarches.Clear();
        _combatBuckets.Clear();
        _activeFronts.Clear();
        _lastDamageCounter = 0;
        _hasBaseline = false;
    }

    /// <summary>
    /// SAN14 CArmyUnitData+0x1B verified 0-based land formation index:
    /// 7 = 井阑, 8 = 冲车, 9 = 投石/霹雳.
    /// </summary>
    public static bool IsSiegeWeaponFormation(byte landFormation) => landFormation is 7 or 8 or 9;

    private void UpdateDictionaries(CaptureEvidenceFrame evidence, IReadOnlyDictionary<int, string> personNames)
    {
        foreach (var (id, name) in evidence.CityNames)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                _cityNames[id] = name.Trim();
            }
        }

        foreach (var force in evidence.ForceRoster)
        {
            if (force.ForceId > 0 && !string.IsNullOrWhiteSpace(force.RulerName))
            {
                _forceNames[force.ForceId] = force.RulerName.Trim();
            }
        }

        foreach (var (id, name) in personNames)
        {
            if (id > 0 && !string.IsNullOrWhiteSpace(name))
            {
                _personNames[id] = name.Trim();
            }
        }
    }

    private void ResetBaseline(GameSnapshot snapshot, CaptureEvidenceFrame evidence)
    {
        _previousCities.Clear();
        foreach (var (cityId, forceId) in snapshot.Cities)
        {
            _previousCities[cityId] = forceId;
        }

        _recentMarches.Clear();
        _combatBuckets.Clear();
        _activeFronts.Clear();
        if (evidence.RawDamageEvents.Count > 0)
        {
            _lastDamageCounter = evidence.RawDamageEvents.Max(item => item.Counter);
        }

        _hasBaseline = true;
    }

    private void CollectCityAndFactionChanges(DateTimeOffset observedAt, GameSnapshot snapshot,
        List<CommentaryEvent> events)
    {
        var remainingCityCounts = snapshot.Cities
            .Where(pair => pair.Value > 0)
            .GroupBy(pair => pair.Value)
            .ToDictionary(group => group.Key, group => group.Count());

        foreach (var (cityId, newForceId) in snapshot.Cities)
        {
            if (!_previousCities.TryGetValue(cityId, out int oldForceId) || oldForceId == newForceId || newForceId <= 0)
            {
                continue;
            }

            string cityName = ResolveCityName(cityId);
            string attacker = ResolveForceName(newForceId);
            string defender = oldForceId > 0 ? ResolveForceName(oldForceId) : "空城";
            TrackActiveFront(cityName);

            bool eliminated = oldForceId > 0 && remainingCityCounts.GetValueOrDefault(oldForceId) == 0;
            events.Add(new CommentaryEvent(
                Timestamp: observedAt,
                Kind: CommentaryEventKind.CityCaptured,
                Region: cityName,
                AttackerFaction: attacker,
                DefenderFaction: defender,
                IsCapital: eliminated,
                Detail: oldForceId > 0 ? $"{attacker}攻占{defender}的{cityName}" : $"{attacker}进占空城{cityName}"));

            if (eliminated)
            {
                events.Add(new CommentaryEvent(
                    Timestamp: observedAt,
                    Kind: CommentaryEventKind.FactionEliminated,
                    Region: cityName,
                    AttackerFaction: attacker,
                    DefenderFaction: defender,
                    IsCapital: true,
                    Detail: $"{defender}末城{cityName}陷落，势力彻底覆灭"));
            }
        }
    }

    private void CollectMarchAndSiegeApproaches(DateTimeOffset observedAt, CaptureEvidenceFrame evidence,
        GameSnapshot snapshot, List<CommentaryEvent> events)
    {
        if (!evidence.UnitsValid || evidence.RawUnits.Count == 0)
        {
            return;
        }

        var footholdsById = evidence.RawFootholds.ToDictionary(item => item.CityId);

        foreach (var unit in evidence.RawUnits)
        {
            if (unit.TargetKind != "city" || unit.TargetId <= 0 || unit.LeaderId <= 0)
            {
                continue;
            }

            int attackerForceId = snapshot.People.TryGetValue(unit.LeaderId, out var leaderSnap) ? leaderSnap.ForceId : 0;
            int defenderForceId = snapshot.Cities.TryGetValue(unit.TargetId, out int cityForce)
                ? cityForce
                : footholdsById.TryGetValue(unit.TargetId, out var fh) ? fh.ForceId : 0;

            if (attackerForceId <= 0 || attackerForceId == defenderForceId)
            {
                continue;
            }

            var key = (unit.LeaderId, unit.TargetId);
            if (_recentMarches.TryGetValue(key, out var lastSeen) && (observedAt - lastSeen) < MarchDedupeWindow)
            {
                continue;
            }

            _recentMarches[key] = observedAt;
            string cityName = ResolveCityName(unit.TargetId);
            string leaderName = ResolvePersonName(unit.LeaderId);
            string attacker = ResolveForceName(attackerForceId);
            string defender = defenderForceId > 0 ? ResolveForceName(defenderForceId) : "无主据点";
            int defenderTroops = footholdsById.TryGetValue(unit.TargetId, out var foothold) ? foothold.Soldiers : 0;
            bool hasSiegeWeapon = IsSiegeWeaponFormation(unit.LandFormation);
            bool isSiege = defenderForceId > 0 && unit.Troops >= 3000;

            TrackActiveFront(cityName);
            events.Add(new CommentaryEvent(
                Timestamp: observedAt,
                Kind: isSiege ? CommentaryEventKind.SiegeStart : CommentaryEventKind.March,
                Region: cityName,
                AttackerFaction: attacker,
                DefenderFaction: defender,
                KeyOfficers: string.IsNullOrEmpty(leaderName) ? null : [leaderName],
                AttackerTroops: unit.Troops,
                DefenderTroops: defenderTroops,
                HasSiegeWeapon: hasSiegeWeapon,
                Detail: hasSiegeWeapon
                    ? $"{leaderName}携带攻城器械直奔{cityName}"
                    : $"{leaderName}率部逼近{cityName}，未见攻城器械"));
        }

        if (_recentMarches.Count > 128)
        {
            var expired = _recentMarches.Where(pair => (observedAt - pair.Value) > MarchDedupeWindow)
                .Select(pair => pair.Key).ToArray();
            foreach (var key in expired)
            {
                _recentMarches.Remove(key);
            }
        }
    }

    private void CollectLiveCombatDamage(DateTimeOffset observedAt, CaptureEvidenceFrame evidence,
        GameSnapshot snapshot, List<CommentaryEvent> events)
    {
        if (!evidence.DamageValid || evidence.RawDamageEvents.Count == 0)
        {
            return;
        }

        var unitTargetCityByLeader = new Dictionary<int, int>();
        foreach (var unit in evidence.RawUnits)
        {
            if (unit.LeaderId > 0 && unit.TargetKind == "city" && unit.TargetId > 0)
            {
                unitTargetCityByLeader[unit.LeaderId] = unit.TargetId;
            }
        }

        foreach (var hit in evidence.RawDamageEvents)
        {
            if (hit.Counter <= _lastDamageCounter || hit.Damage <= 0)
            {
                continue;
            }

            _lastDamageCounter = hit.Counter;
            int cityId = hit.CityId > 0
                ? hit.CityId
                : hit.AttackerCityId is > 0
                    ? hit.AttackerCityId.Value
                    : unitTargetCityByLeader.GetValueOrDefault(hit.AttackerId ?? 0,
                        unitTargetCityByLeader.GetValueOrDefault(hit.LeaderId, 0));

            if (!_combatBuckets.TryGetValue(cityId, out var bucket))
            {
                bucket = new CombatBucket { CityId = cityId };
                _combatBuckets[cityId] = bucket;
            }

            bucket.TotalDamage += hit.Damage;
            bucket.HitCount++;
            if (hit.Kind != "unit")
            {
                bucket.IsSiege = true;
            }

            if (hit.AttackerId is > 0)
            {
                bucket.Officers.Add(hit.AttackerId.Value);
                if (snapshot.People.TryGetValue(hit.AttackerId.Value, out var atkSnap) && atkSnap.ForceId > 0)
                {
                    bucket.AttackerForceId = atkSnap.ForceId;
                }
            }

            if (hit.LeaderId > 0)
            {
                bucket.Officers.Add(hit.LeaderId);
                if (snapshot.People.TryGetValue(hit.LeaderId, out var defSnap) && defSnap.ForceId > 0)
                {
                    bucket.DefenderForceId = defSnap.ForceId;
                }
            }

            if (bucket.DefenderForceId == 0 && cityId > 0 && snapshot.Cities.TryGetValue(cityId, out int cityOwner))
            {
                bucket.DefenderForceId = cityOwner;
            }
        }

        foreach (var bucket in _combatBuckets.Values)
        {
            if (bucket.TotalDamage < MinCombatDamageToReport && bucket.HitCount < MinCombatHitsToReport)
            {
                continue;
            }

            if (bucket.LastReportedAt != DateTimeOffset.MinValue &&
                (observedAt - bucket.LastReportedAt) < CombatAggregateCooldown)
            {
                continue;
            }

            string region = bucket.CityId > 0 ? ResolveCityName(bucket.CityId) : "前线战场";
            string attacker = bucket.AttackerForceId > 0 ? ResolveForceName(bucket.AttackerForceId) : "";
            string defender = bucket.DefenderForceId > 0 ? ResolveForceName(bucket.DefenderForceId) : "";
            var officerNames = bucket.Officers
                .Select(ResolvePersonName)
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct(StringComparer.Ordinal)
                .Take(4)
                .ToArray();

            TrackActiveFront(region);
            events.Add(new CommentaryEvent(
                Timestamp: observedAt,
                Kind: bucket.IsSiege ? CommentaryEventKind.SiegeStalemate : CommentaryEventKind.Skirmish,
                Region: region,
                AttackerFaction: attacker,
                DefenderFaction: defender,
                KeyOfficers: officerNames,
                DefenderLosses: bucket.TotalDamage,
                Detail: bucket.IsSiege ? $"{region}城下攻防激战正酣" : $"{region}野外部队正在激烈交火"));

            bucket.TotalDamage = 0;
            bucket.HitCount = 0;
            bucket.Officers.Clear();
            bucket.LastReportedAt = observedAt;
        }
    }

    private void CollectLogEvents(DateTimeOffset observedAt, IReadOnlyList<DecodedGameLog> newLogs,
        List<CommentaryEvent> events)
    {
        if (newLogs.Count == 0)
        {
            return;
        }

        foreach (var log in newLogs)
        {
            string combined = string.Join(" ",
                new[] { log.FirstText?.Trim(), log.SecondText?.Trim() }
                    .Where(text => !string.IsNullOrEmpty(text)));
            if (combined.Length == 0)
            {
                continue;
            }

            string region = MatchMentionedCity(combined) ?? "前线战区";
            if (combined.Contains("断粮", StringComparison.Ordinal) ||
                combined.Contains("兵粮断绝", StringComparison.Ordinal) ||
                combined.Contains("粮道", StringComparison.Ordinal))
            {
                TrackActiveFront(region);
                events.Add(new CommentaryEvent(
                    Timestamp: observedAt,
                    Kind: CommentaryEventKind.SupplyCut,
                    Region: region,
                    SupplyCut: true,
                    Detail: combined));
            }
            else if (combined.Contains("单挑", StringComparison.Ordinal))
            {
                TrackActiveFront(region);
                events.Add(new CommentaryEvent(
                    Timestamp: observedAt,
                    Kind: CommentaryEventKind.Duel,
                    Region: region,
                    Detail: combined));
            }
            else if (combined.Contains("阵斩", StringComparison.Ordinal) ||
                     combined.Contains("讨取", StringComparison.Ordinal) ||
                     combined.Contains("战死", StringComparison.Ordinal))
            {
                TrackActiveFront(region);
                events.Add(new CommentaryEvent(
                    Timestamp: observedAt,
                    Kind: CommentaryEventKind.OfficerSlain,
                    Region: region,
                    Detail: combined));
            }
            else if (combined.Contains("俘虏", StringComparison.Ordinal) ||
                     combined.Contains("捕获", StringComparison.Ordinal) ||
                     combined.Contains("生擒", StringComparison.Ordinal))
            {
                TrackActiveFront(region);
                events.Add(new CommentaryEvent(
                    Timestamp: observedAt,
                    Kind: CommentaryEventKind.OfficerCaptured,
                    Region: region,
                    Detail: combined));
            }
            else if (combined.Contains("府", StringComparison.Ordinal) &&
                     (combined.Contains("压制", StringComparison.Ordinal) ||
                      combined.Contains("占领", StringComparison.Ordinal) ||
                      combined.Contains("夺取", StringComparison.Ordinal)))
            {
                TrackActiveFront(region);
                events.Add(new CommentaryEvent(
                    Timestamp: observedAt,
                    Kind: CommentaryEventKind.March,
                    Region: region,
                    Detail: $"占府涂色动态：{combined}"));
            }
        }
    }

    private string? MatchMentionedCity(string text)
    {
        foreach (string cityName in _cityNames.Values)
        {
            if (cityName.Length >= 2 && text.Contains(cityName, StringComparison.Ordinal))
            {
                return cityName;
            }
        }

        return null;
    }

    private void TrackActiveFront(string region)
    {
        if (string.IsNullOrWhiteSpace(region) || region == "前线战区" || region == "前线战场")
        {
            return;
        }

        if (_activeFronts.Count >= 6)
        {
            _activeFronts.Clear();
        }

        _activeFronts.Add(region);
    }

    private string ResolveCityName(int cityId) =>
        _cityNames.TryGetValue(cityId, out string? name) ? name : $"城池#{cityId}";

    private string ResolveForceName(int forceId) =>
        _forceNames.TryGetValue(forceId, out string? name) ? name : $"势力#{forceId}";

    private string ResolvePersonName(int personId) =>
        _personNames.TryGetValue(personId, out string? name) ? name : "";
}

/// <summary>
/// Live bridge subscribing to F03 RecordCaptureHost's read-only 50ms tactical feed.
/// </summary>
internal sealed class LiveCommentaryBridge : ICommentaryLiveFeed
{
    private readonly object _sync = new();
    private readonly LiveTacticalTranslator _translator = new();
    private RecordCaptureHost.CommentaryFeedHandle? _attached;
    private bool _listening;
    private bool _disposed;

    public LiveCommentaryBridge()
    {
        RecordCaptureHost.CommentaryFeedChanged += OnFeedChanged;
    }

    public CommentaryFeedState CurrentState => Describe(RecordCaptureHost.CurrentCommentaryFeed);

    public event Action<CommentaryFeedState>? StateChanged;
    public event Action<CommentaryEvent>? EventRaised;

    public string BuildWorldRecapSummary()
    {
        lock (_sync)
        {
            return _translator.BuildWorldRecapSummary();
        }
    }

    public void StartListening()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _listening = true;
            AttachLocked(RecordCaptureHost.CurrentCommentaryFeed);
        }
    }

    public void StopListening()
    {
        lock (_sync)
        {
            _listening = false;
            DetachLocked();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _listening = false;
            DetachLocked();
        }

        RecordCaptureHost.CommentaryFeedChanged -= OnFeedChanged;
    }

    private void OnFeedChanged(RecordCaptureHost.CommentaryFeedHandle? handle)
    {
        CommentaryFeedState state;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_listening)
            {
                AttachLocked(handle);
            }
            else
            {
                DetachLocked();
            }

            state = Describe(handle);
        }

        StateChanged?.Invoke(state);
    }

    private void AttachLocked(RecordCaptureHost.CommentaryFeedHandle? handle)
    {
        if (ReferenceEquals(_attached, handle))
        {
            return;
        }

        DetachLocked();
        if (handle is null || handle.Stop.IsCancellationRequested)
        {
            return;
        }

        _translator.Reset();
        _attached = handle;
        Volatile.Write(ref handle.Subscriber, OnTacticalFrame);
    }

    private void DetachLocked()
    {
        if (_attached is { } current)
        {
            Interlocked.CompareExchange(ref current.Subscriber, null, OnTacticalFrame);
            _attached = null;
        }

        _translator.Reset();
    }

    private void OnTacticalFrame(RecordCaptureHost.CommentaryTacticalFrame frame)
    {
        IReadOnlyList<CommentaryEvent> events;
        lock (_sync)
        {
            if (_disposed || !_listening)
            {
                return;
            }

            events = _translator.ProcessFrame(
                frame.ObservedAt,
                frame.Evidence,
                frame.Snapshot,
                frame.PersonNames,
                frame.NewLogs,
                frame.IsSaveBoundary);
        }

        foreach (var item in events)
        {
            EventRaised?.Invoke(item);
        }
    }

    private static CommentaryFeedState Describe(RecordCaptureHost.CommentaryFeedHandle? handle) =>
        handle is not null && !handle.Stop.IsCancellationRequested
            ? new CommentaryFeedState(true, $"战绩监控运行中 · {handle.CampaignName}（PID {handle.Pid}）")
            : new CommentaryFeedState(false, "战绩监控未运行（请先在 F03 战绩监控页开始采集）");
}
