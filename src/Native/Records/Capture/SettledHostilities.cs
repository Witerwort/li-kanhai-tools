using System.Globalization;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Capture.Probes;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

// 仅在娱乐功能订阅期间使用。复用本轮派生已加载的近期行，不另扫战绩库。
// 探针与派生可能先后到达，按唯一来源键等回链。抓捕和死亡留出改判时间再按主键复查。
internal sealed class SettledHostilities(string database, long campaign, long session, int pid)
{
    private sealed record Pending(ProbeEvent Probe, int Winner, int Loser, int WinnerForce, int LoserForce,
        DateTimeOffset CheckAt);
    private sealed record Death(BattleEventRecord Row, BattleEventRecord Duel);
    private sealed record Owner(int Force, int Ruler, int Attacker, DateTimeOffset At, int WinnerRuler, bool AllowHatred,
        HashSet<int> Attackers)
    {
        internal Dictionary<long, int[]> Helpers { get; } = [];
    }
    private sealed record Declaration(PrisonerStatusEvidence Event, int OldForce, int Lord, HashSet<int> Existing);
    private static readonly TimeSpan RosterWindow = TimeSpan.FromSeconds(3);
    private readonly Dictionary<long, Declaration> _declarations = [];
    private readonly HashSet<long> _announced = [];
    private readonly Dictionary<string, Pending> _pending = [];
    private readonly Dictionary<long, Death> _deaths = [];
    private readonly Dictionary<int, Owner> _owners = [];
    private readonly HashSet<(string Kind, long Id, int Person)> _sent = [];
    private readonly List<SettledDefeat> _ready = [];
    private static readonly DerivationTolerances Windows = new();
    private static readonly TimeSpan CaptureDelay = TimeSpan.FromSeconds(Windows.CityCaptiveSeconds + 2);

    internal void Clear()
    {
        _declarations.Clear();
        _announced.Clear();
        _pending.Clear();
        _deaths.Clear();
        _owners.Clear();
        _sent.Clear();
        _ready.Clear();
    }

    internal void Observe(IEnumerable<ProbeEvent> events, GameSnapshot previous)
    {
        foreach (var e in events)
        {
            if (e.GamePid != pid || string.IsNullOrWhiteSpace(e.SourceKey)) continue;
            (int winner, int loser) = e switch
            {
                DuelResolvedProbeEvent { WinnerId: int a, LoserId: int b } => (a, b),
                CaptureProbeEvent capture => (capture.UnitLeaderId, capture.VictimId),
                _ => (0, 0)
            };
            if (winner <= 0 || loser <= 0 || winner == loser ||
                previous.People.GetValueOrDefault(winner) is not { ForceId: > 0, Status: >= 1 and <= 4 } actor) continue;
            int victim = previous.People.GetValueOrDefault(loser)?.ForceId ?? 0;
            if (e is DuelResolvedProbeEvent && (victim <= 0 || victim == actor.ForceId)) continue;
            _pending.TryAdd(e.EventType + e.SourceKey, new(e, winner, loser, actor.ForceId, victim,
                e is CaptureProbeEvent ? e.ObservedAt + CaptureDelay : e.ObservedAt));
        }
    }

    private static Dictionary<int, ForceRosterRecord> Rulers(IReadOnlyList<ForceRosterRecord> rows)
    {
        var active = rows.Where(r => r.Active && r.ForceId > 0 && r.RulerId > 0).ToArray();
        return active.Where(r => active.Count(other => other.ForceId == r.ForceId || other.RulerId == r.RulerId) == 1)
            .ToDictionary(r => r.ForceId);
    }

    private void Queue(long id, string kind, int winner, int loser, int winnerForce, int loserForce, DateTimeOffset at, int winnerRuler = 0, bool allowHatred = true, int cityId = 0, int[]? helpers = null,
        HashSet<int>? members = null)
    {
        if (id <= 0 || winner <= 0 || loser <= 0 || winner == loser || winnerForce <= 0 || loserForce <= 0 ||
            winnerForce == loserForce || !_sent.Add((kind, id, loser))) return;
        // 只有通过城变、署名战报及灭国日志三重核实的记录，才可在旧主已归降时追认。
        SiegeSource? siege = allowHatred && kind is "city" or "destroyed"
            ? new(campaign, session, id, winner, loser, winnerForce, loserForce, cityId) { Helpers = helpers?.ToArray(), Members = members?.ToArray() } : null;
        _ready.Add(new(id, winner, loser, helpers ?? [], true, winnerForce, loserForce, at, kind, winnerRuler, allowHatred, siege));
    }

    internal void Derived(DateTimeOffset now, GameSnapshot previous, GameSnapshot current,
        IReadOnlyList<ForceRosterRecord> before, IReadOnlyList<ForceRosterRecord> after,
        IReadOnlyList<BattleEventRecord> battles, IReadOnlyList<GameLogEvidence> logs,
        IReadOnlyList<PrisonerStatusEvidence>? changes = null) =>
        DerivedWithAssists(now, previous, current, before, after, battles, logs, changes, null);

    internal void DerivedWithAssists(DateTimeOffset now, GameSnapshot previous, GameSnapshot current,
        IReadOnlyList<ForceRosterRecord> before, IReadOnlyList<ForceRosterRecord> after,
        IReadOnlyList<BattleEventRecord> battles, IReadOnlyList<GameLogEvidence> logs,
        IReadOnlyList<PrisonerStatusEvidence>? changes, Func<BattleEventRecord, int[]>? siegeAssists)
    {
        var old = Rulers(before);
        var rulers = Rulers(after);
        bool InOffice(int id, int force) => id > 0 && rulers.GetValueOrDefault(force)?.RulerId == id &&
            current.People.GetValueOrDefault(id) is { Status: 1 } p && p.ForceId == force;
        foreach (var (city, owner) in previous.Cities)
        {
            if (city is < 1 or > 46 || !old.TryGetValue(owner, out var prior) ||
                !current.Cities.TryGetValue(city, out int next) || next <= 0 || next == owner) continue;
            // 城陷后可能数秒才补到战报。固定城变前后在位的胜方君主，不追授给继任者。
            int ruler = old.GetValueOrDefault(next)?.RulerId ?? 0;
            if (!InOffice(ruler, next) || previous.People.GetValueOrDefault(ruler) is not { Status: 1 } p ||
                p.ForceId != next) ruler = 0;
            // 势力名册可能慢一帧。旧主先被俘或转为在野也可确认，已离任或另有君主则只论功。
            int lord = prior.RulerId!.Value;
            var person = previous.People.GetValueOrDefault(lord);
            bool verified = (person is { Status: 1 } && person.ForceId == owner ||
                person is { Status: 5 or 6 } && (person.ForceId == 0 || person.ForceId == owner)) &&
                !previous.People.Any(p => p.Key != lord && p.Value.Status == 1 && p.Value.ForceId == owner);
            _owners[city] = new(owner, lord, next, now, ruler, verified, previous.People
                .Where(p => p.Value.ForceId == next && p.Value.Status is >= 1 and <= 4)
                .Select(p => p.Key).ToHashSet());
        }
        var recent = battles.Where(b => b.SessionId == session && b.ActorId > 0 &&
            b.ObservedAt <= now && now - b.ObservedAt <= TimeSpan.FromSeconds(60)).ToArray();
        foreach (var row in recent)
        {
            if (row.Kind == "death" && row.TargetId > 0 && row.OldForceId > 0 && row.NewForceId > 0 &&
                row.Evidence.StartsWith("status_9_changed_to_dead:", StringComparison.Ordinal) &&
                row.Evidence.Contains(";duel_slain", StringComparison.Ordinal) &&
                row.Evidence.EndsWith($";killer_officer={row.ActorId}", StringComparison.Ordinal) &&
                current.People.GetValueOrDefault(row.TargetId.Value)?.Status == 9)
            {
                var fights = recent.Where(b => b.Kind == "duel" && b.TargetId == row.TargetId &&
                    b.Evidence == "duel_result_flags_and_hp_hook" && b.ObservedAt <= row.ObservedAt &&
                    (row.ObservedAt - b.ObservedAt).TotalSeconds <= 30).ToArray();
                if (fights.Length == 1 && fights[0].ActorId == row.ActorId && !_sent.Contains(("death",row.Id,row.TargetId.Value)))
                    _deaths[row.Id] = new(row, fights[0]);
                continue;
            }
            if (row.Kind != "city_fall" || row.CityId is not int id ||
                row.Evidence != "city_state_plus_named_suppression_log" ||
                !_owners.TryGetValue(id, out var city) || city.Force != row.OldForceId || city.Attacker != row.NewForceId ||
                Math.Abs((city.At - row.ObservedAt).TotalSeconds) > Windows.CityFallDedupSeconds) continue;
            int incumbent = InOffice(city.WinnerRuler, city.Attacker) ? city.WinnerRuler : 0;
            // 署名城陷、灭国可能分轮到达，固定城变前的势力和同一批已提交辅佐者。
            if (!city.Helpers.TryGetValue(row.Id, out var helpers))
            {
                helpers = [];
                if (siegeAssists != null && city.AllowHatred)
                {
                    try
                    {
                        helpers = siegeAssists(row).Where(i => i != row.ActorId && city.Attackers.Contains(i) &&
                            current.People.GetValueOrDefault(i) is { Status: >= 1 and <= 4 } helper &&
                            helper.ForceId == city.Attacker).Distinct().ToArray();
                    }
                    catch (Exception error) when (error is InvalidOperationException or FormatException or IOException)
                    {
                        // 可选的辅佐证据缺失时，仍保留原本已核实的城陷和灭国。
                        System.Diagnostics.Trace.TraceWarning("无法核实城战助攻：" + error.Message);
                    }
                }
                city.Helpers[row.Id] = helpers;
            }
            Queue(row.Id, "city", row.ActorId!.Value, city.Ruler, city.Attacker, city.Force, row.ObservedAt, incumbent, city.AllowHatred, id, helpers);
            foreach (var end in recent.Where(b => b.Kind == "force_fall" && b.CityId == id && b.ActorId == row.ActorId &&
                b.OldForceId == city.Force && b.NewForceId == city.Attacker &&
                Math.Abs((b.ObservedAt - row.ObservedAt).TotalSeconds) <= 15))
            {
                if (!logs.Any(l => l.SessionId == session && l.Id > 0 && end.Evidence == $"force_destroyed:{l.Id}" &&
                    Math.Abs((l.ObservedAt - end.ObservedAt).TotalSeconds) <= 1 &&
                    GameLogDeriver.Parse(l.FirstText)?.Kind == "force_destroyed")) continue;
                Queue(row.Id, "destroyed", row.ActorId.Value, city.Ruler, city.Attacker, city.Force,
                    end.ObservedAt < row.ObservedAt ? end.ObservedAt : row.ObservedAt, incumbent, city.AllowHatred, id, helpers, city.Attackers);
            }
        }
        CheckDeclarations(now, previous, current, before, after, old, rulers, changes);
        foreach (var log in logs)
        {
            if (log.SessionId != session || log.ObservedAt > now || now - log.ObservedAt > TimeSpan.FromSeconds(15) ||
                !log.FirstText.Contains("自立为帝", StringComparison.Ordinal) ||
                GameLogDeriver.Parse(log.FirstText) is not { Kind: "force_founded" } parsed) continue;
            var matches = rulers.Values.Where(r => r.RulerName == parsed.Subject &&
                current.People.GetValueOrDefault(r.RulerId!.Value)?.Status == 1).ToArray();
            // 一条公告只发给首次核实时在位的君主，重读日志不能把后继者也算进去。
            if (matches.Length != 1 || !_announced.Add(log.Id)) continue;
            var emperor = matches[0];
            foreach (var other in rulers.Values.Where(r => r.ForceId != emperor.ForceId &&
                current.People.GetValueOrDefault(r.RulerId!.Value)?.Status == 1))
                Queue(log.Id, "emperor", emperor.RulerId!.Value, other.RulerId!.Value, emperor.ForceId, other.ForceId, log.ObservedAt);
        }
    }

    // 身份变化逐帧提交，势力表最多每秒读取一次。只暂存能确认旧主的原始身份事件；
    // 后续帧继续用首次看到的势力集合排除继位，不使用后来的快照猜测旧归属。
    private void CheckDeclarations(DateTimeOffset now, GameSnapshot previous, GameSnapshot current,
        IReadOnlyList<ForceRosterRecord> before, IReadOnlyList<ForceRosterRecord> after,
        Dictionary<int, ForceRosterRecord> old, Dictionary<int, ForceRosterRecord> rulers,
        IReadOnlyList<PrisonerStatusEvidence>? changes)
    {
        foreach (var change in changes ?? [])
        {
            int id = change.PersonId;
            if (change.SessionId != session || change.StateEventId <= 0 || change.NewStatus != 1 ||
                change.OldStatus is < 2 or > 4 || change.NewForceId is not > 0 ||
                previous.People.GetValueOrDefault(id) is not { } officer || officer.Status != change.OldStatus ||
                officer.ForceId != change.OldForceId || !old.TryGetValue(officer.ForceId, out var lord) ||
                current.People.GetValueOrDefault(id) is not { Status: 1 } appointed ||
                appointed.ForceId != change.NewForceId || before.Any(x => x.Active && x.RulerId == id)) continue;
            _declarations.TryAdd(change.StateEventId, new(change, officer.ForceId, lord.RulerId!.Value,
                before.Where(x => x.Active).Select(x => x.ForceId).ToHashSet()));
        }
        if (_declarations.Count == 0) return;
        foreach (var (key, pending) in _declarations.ToArray())
        {
            var change = pending.Event;
            int id = change.PersonId;
            _declarations.Remove(key);
            if (now < change.ObservedAt || now - change.ObservedAt > RosterWindow ||
                !rulers.TryGetValue(pending.OldForce, out var lord) || lord.RulerId != pending.Lord ||
                current.People.GetValueOrDefault(id) is not { Status: 1, ForceId: > 0 } appointed ||
                (appointed.ForceId != pending.OldForce && pending.Existing.Contains(appointed.ForceId)) ||
                (change.NewForceId != pending.OldForce && appointed.ForceId != change.NewForceId)) continue;

            var leader = rulers.Values.FirstOrDefault(x => x.RulerId == id);
            if (leader == null)
            {
                // 未看到新君主才等待。遇到重复君主或已被别人占用的势力编号即作废。
                if (!after.Any(x => x.Active && (x.RulerId == id ||
                    appointed.ForceId != pending.OldForce && x.ForceId == appointed.ForceId)))
                    _declarations.Add(key, pending);
                continue;
            }
            int force = leader.ForceId;
            if (pending.Existing.Contains(force) ||
                (change.NewForceId != force && change.NewForceId != pending.OldForce) ||
                (appointed.ForceId != force && appointed.ForceId != pending.OldForce)) continue;
            Queue(key, "independence", id, pending.Lord, force, pending.OldForce, change.ObservedAt);
        }
    }

    private const string Duel = """
        SELECT b.id,b.observed_at,0,b.observed_at
        FROM duel_resolution_observations h JOIN battle_events b ON b.id=h.linked_battle_event_id
        WHERE h.source_key=?1 AND h.campaign_id=?2 AND h.session_id=?3 AND h.pid=?4 AND h.observed_at=?5
          AND b.campaign_id=?2 AND b.session_id=?3 AND b.kind='duel' AND b.observed_at=h.observed_at
          AND b.evidence='duel_result_flags_and_hp_hook' AND b.actor_id=?6 AND b.target_id=?7
          AND h.winner_id=?6 AND h.loser_id=?7 AND h.first_hp BETWEEN 0 AND 100 AND h.second_hp BETWEEN 0 AND 100
          AND ((h.first_id=?6 AND h.second_id=?7 AND h.first_result=0 AND h.second_result=1 AND h.first_hp>h.second_hp)
            OR (h.second_id=?6 AND h.first_id=?7 AND h.first_result=1 AND h.second_result=0 AND h.second_hp>h.first_hp))
        """;
    private const string Capture = """
        SELECT b.id,b.observed_at,b.old_force_id,s.observed_at
        FROM capture_hook_observations h JOIN battle_events b ON b.id=h.linked_battle_event_id
          JOIN events s ON s.id=b.source_state_event_id
        WHERE h.source_key=?1 AND h.campaign_id=?2 AND h.session_id=?3 AND h.pid=?4 AND h.observed_at=?5
          AND b.campaign_id=?2 AND b.session_id=?3 AND b.kind='capture' AND h.unit_leader_id=?6 AND h.victim_id=?7
          AND b.actor_id=?6 AND b.target_id=?7 AND b.old_force_id>0 AND s.old_force_id=b.old_force_id
          AND b.evidence IN ('capture_hook','capture_hook;ruler','capture_resolution_hook_plus_prisoner_state')
          AND s.campaign_id=?2 AND s.session_id=?3 AND s.kind='person_status_changed' AND s.person_id=?7
          AND s.old_status BETWEEN 1 AND 5 AND s.new_status=6
          AND NOT EXISTS (SELECT 1 FROM capture_hook_observations x WHERE x.campaign_id=?2 AND x.session_id=?3
              AND x.victim_id=?7 AND x.id<>h.id AND x.linked_battle_event_id=b.id)
        """;

    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private bool Confirm(SqliteConnection db, Pending p, DateTimeOffset now, DateTimeOffset boundary)
    {
        bool capture = p.Probe is CaptureProbeEvent;
        using var query = db.Prepare(capture ? Capture : Duel);
        query.Bind(1, p.Probe.SourceKey);
        query.Bind(2, campaign);
        query.Bind(3, session);
        query.Bind(4, pid);
        query.Bind(5, p.Probe.ObservedAtText);
        query.Bind(6, p.Winner);
        query.Bind(7, p.Loser);
        if (!query.ReadRow()) return !capture;
        var at = p.Probe.ObservedAt;
        if (!DateTimeOffset.TryParse(query.ColumnText(1), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var battle) ||
            !DateTimeOffset.TryParse(query.ColumnText(3), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var status) ||
            Math.Abs((at - battle).TotalSeconds) > Windows.CaptureHookSeconds ||
            Math.Abs((at - status).TotalSeconds) > Windows.CaptureHookSeconds ||
            status < boundary || battle < boundary) return true;
        if (capture && (now - battle <= CaptureDelay || now - status <= CaptureDelay)) return false;
        int force = capture ? checked((int)query.ColumnInt64(2)) : p.LoserForce;
        if (capture && p.LoserForce > 0 && force != p.LoserForce) return true;
        Queue(query.ColumnInt64(0), capture ? "capture" : "duel", p.Winner, p.Loser, p.WinnerForce, force,
            Earlier(at, Earlier(battle, status)));
        return true;
    }

    private void ConfirmDeath(SqliteConnection db, Death item)
    {
        var row = item.Row;
        using var query = db.Prepare("""
            SELECT 1 FROM battle_events d JOIN battle_events u ON u.id=?1 AND u.session_id=d.session_id
            WHERE d.id=?2 AND d.campaign_id=?3 AND d.session_id=?4 AND d.evidence=?5 AND d.kind='death'
              AND d.actor_id=?6 AND d.target_id=?7 AND d.new_force_id=?8 AND d.old_force_id=?9
              AND u.campaign_id=?3 AND u.kind='duel' AND u.actor_id=d.actor_id AND u.target_id=d.target_id
              AND u.evidence='duel_result_flags_and_hp_hook'
            """);
        query.Bind(1, item.Duel.Id);
        query.Bind(2, row.Id);
        query.Bind(3, campaign);
        query.Bind(4, session);
        query.Bind(5, row.Evidence);
        query.BindNullable(6, row.ActorId);
        query.BindNullable(7, row.TargetId);
        query.BindNullable(8, row.NewForceId);
        query.BindNullable(9, row.OldForceId);
        if (query.ReadRow()) Queue(row.Id, "death", row.ActorId!.Value, row.TargetId!.Value,
            row.NewForceId!.Value, row.OldForceId!.Value, item.Duel.ObservedAt);
    }

    internal IReadOnlyList<SettledDefeat> Drain(DateTimeOffset now, DateTimeOffset boundary)
    {
        if (_declarations.Count > 0)
            foreach (var (key, pending) in _declarations.ToArray())
                if (pending.Event.ObservedAt < boundary || now - pending.Event.ObservedAt > RosterWindow)
                    _declarations.Remove(key);
        if (_pending.Values.Any(x => x.CheckAt <= now) || _deaths.Values.Any(x => (now - x.Row.ObservedAt).TotalSeconds > 15))
        {
            using var db = new SqliteConnection(database, readOnly: true);
            foreach (var (key, p) in _pending.Where(x => x.Value.CheckAt <= now).ToArray())
            {
                if (p.Probe.ObservedAt < boundary || (now - p.Probe.ObservedAt).TotalSeconds > Windows.CaptureHookSeconds + 6 ||
                    Confirm(db, p, now, boundary)) _pending.Remove(key);
                else _pending[key] = p with { CheckAt = now.AddSeconds(1) };
            }
            foreach (var (key, item) in _deaths.Where(x => (now - x.Value.Row.ObservedAt).TotalSeconds > 15).ToArray())
            {
                if (item.Duel.ObservedAt >= boundary) ConfirmDeath(db, item);
                _deaths.Remove(key);
            }
        }
        if (_ready.Count == 0) return [];
        var result = _ready.Where(x => x.ObservedAt >= boundary && x.ObservedAt <= now).OrderBy(x => x.ObservedAt).ToArray();
        _ready.Clear();
        return result;
    }
}
