using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Correlators;

/// <summary>辅佐/伤害窗口的派生结果。</summary>
internal sealed record AssistPlan(IReadOnlyList<int> Leaders,
    IReadOnlyList<(int PersonId, int UnitSlot, long ObservationId)> TargetUnits);

/// <summary>
/// 城陷同场关联（correlate.py:70-249）：城陷必须同 session、同城市、同新势力、3 秒内且有唯一姓名日志；
/// 已存在 10 秒内的同城同势力 city_fall 时更新既有行而不是重复插入；
/// 辅佐按“最近 5 条攻城伤害记录里与下城武将同记录的攻击部队 → 90 秒伤害窗口 → 部队目标该城”降级。
/// </summary>
internal sealed class SiegeCorrelationDeriver : ICaptureDeriver
{
    public string Name => "城陷同场关联（3 秒/唯一姓名/10 秒去重）";

    public DerivationResult Derive(DerivationContext context)
    {
        var events = new List<DerivedEvent>();
        var notes = new List<string>();
        var warnings = new List<string>();
        var cityNames = EvidenceLookup.CityNames(context);
        var personIdsByName = EvidenceLookup.PersonIdsByName(context);
        var forceIdsByName = EvidenceLookup.ForceIdsByName(context);

        var logEvidence = context.GameLogs.OrderBy(x => x.Id).TakeLast(400)
            .Select(x => new SiegeLogEvidence(x.Id, x.SessionId, x.ObservedAt, x.FirstText, x.CodesHex))
            .ToList();

        int falls = 0, updates = 0, assisted = 0, units = 0;
        foreach (var owner in context.CityOwnerEvents.OrderBy(x => x.ObservedAt))
        {
            if (owner.NewForceId is null) continue;
            if (!cityNames.TryGetValue(owner.CityId, out string? cityName) || cityName.Length == 0)
            {
                notes.Add($"城陷关联降级：城市 {owner.CityId} 无名称（entities 缺行），事件 {owner.EventId} 跳过");
                continue;
            }
            var decision = MatchFall(owner, cityName, logEvidence, forceIdsByName, personIdsByName,
                TimeSpan.FromSeconds(context.Tolerances.SiegeLogSeconds));
            if (decision is null)
            {
                notes.Add($"城陷关联：city_owner_changed 事件 {owner.EventId}（{cityName}）无 3 秒内同势力唯一姓名压制日志，不写 city_fall");
                continue;
            }
            if (AddFall(context, owner, decision, events)) updates++; else falls++;
            units += AddSuppressors(context, owner, decision, events);
            assisted += AddAssists(context, owner, decision, events);
        }

        AddForceFalls(context, events);
        notes.Add($"城陷关联：新增 {falls}、10 秒内更新 {updates}；辅佐武将 {assisted}；关联 battle_units {units}");
        if (context.CityOwnerEvents.Count == 0)
            notes.Add("城陷关联降级：本批无 city_owner_changed 基础事件");
        if (context.PersonForces.Count == 0)
            notes.Add("辅佐派生降级：无 person_forces 数据，不做势力过滤（与旧版 person_forces=None 一致）");
        return new DerivationResult(events, notes, warnings);
    }

    private static void AddForceFalls(DerivationContext context, List<DerivedEvent> events)
    {
        if (context.CitySnapshots.Where(x => x.CityId is >= 1 and <= 46).Select(x => x.CityId).Distinct().Count() != 46)
            return;
        foreach (var log in context.GameLogs.Where(x => x.SessionId == context.SessionId))
        {
            if (GameLogDeriver.Parse(log.FirstText) is not { Kind: "force_destroyed" } parsed) continue;
            string name = parsed.Groups.GetValueOrDefault("force", "").TrimEnd('军');
            var ids = context.Forces.Where(x => x.Name.Replace("势力", "").TrimEnd('军') == name ||
                x.CountryName == name || x.RulerName == name).Select(x => x.ForceId).Distinct().ToArray();
            if (ids.Length != 1 || context.CitySnapshots.Any(x => x.CityId is >= 1 and <= 46 && x.ForceId == ids[0]))
                continue;
            int force = ids[0];
            // 本帧仍有待写入的归属或压制时，下一轮读取已提交的城陷再判断。
            // 未记名的末城也参与排序，不能退回到前一座有记名的城。
            if (events.Any(x => x.Kind == DerivedEventKind.CityFall && x.Action == DerivedAction.Insert &&
                    x.SessionId == log.SessionId && x.CityId is >= 1 and <= 46 && x.OldForceId == force) ||
                context.PreviousCitySnapshots.Any(x => x.CityId is >= 1 and <= 46 && x.ForceId == force))
                continue;
            var falls = context.BattleEvents.Where(x => x.SessionId == log.SessionId && x.Kind == "city_fall" &&
                x.OldForceId == force && x.CityId is >= 1 and <= 46 &&
                Math.Abs((x.ObservedAt - log.ObservedAt).TotalSeconds) <= 15)
                .OrderByDescending(x => x.ObservedAt).Take(2).ToArray();
            if (falls.Length == 0 || (falls.Length == 2 && falls[0].ObservedAt == falls[1].ObservedAt)) continue;
            var last = falls[0];
            if (last.ActorId is not > 0 || last.NewForceId is not > 0 || last.NewForceId == force) continue;
            var owners = context.CityOwnerEvents.Where(x => x.SessionId == log.SessionId &&
                x.OldForceId == force && x.CityId is >= 1 and <= 46 &&
                Math.Abs((x.ObservedAt - log.ObservedAt).TotalSeconds) <= 15)
                .OrderByDescending(x => x.ObservedAt).Take(2).ToArray();
            if (owners.Length > 0 && (owners[0].CityId != last.CityId ||
                owners[0].NewForceId != last.NewForceId ||
                (last.SourceStateEventId.HasValue && last.SourceStateEventId != owners[0].EventId) ||
                (owners.Length == 2 && owners[0].ObservedAt == owners[1].ObservedAt))) continue;
            string key = $"force_destroyed:{log.Id}";
            if (context.BattleEvents.Any(x => x.SessionId == log.SessionId && x.Kind == "force_fall" &&
                    (x.Evidence == key || x.Evidence == $"last_city:{last.Id}" ||
                    (x.OldForceId == force && Math.Abs((x.ObservedAt - log.ObservedAt).TotalSeconds) <= 15))) ||
                events.Any(x => x.Kind == DerivedEventKind.ForceFall && x.OldForceId == force)) continue;
            events.Add(new DerivedEvent(DerivedEventKind.ForceFall)
            {
                SessionId = log.SessionId, CityId = last.CityId, ActorId = last.ActorId,
                OldForceId = last.OldForceId, NewForceId = last.NewForceId, ObservedAt = log.ObservedAt,
                Evidence = key, SourceLogId = log.Id, SourceKey = key,
            });
        }
    }

    private static bool AddFall(DerivationContext context, CityOwnerEvidence owner, SiegeFallDecision decision,
        List<DerivedEvent> events)
    {
        var existing = context.BattleEvents
            .Where(x => x.Kind == "city_fall" && x.SessionId == owner.SessionId &&
                        x.CityId == owner.CityId && x.NewForceId == owner.NewForceId &&
                        Math.Abs((x.ObservedAt - owner.ObservedAt).TotalSeconds) <=
                        context.Tolerances.CityFallDedupSeconds)
            .OrderBy(x => x.Id).FirstOrDefault();
        bool isUpdate = existing is not null;
        events.Add(new DerivedEvent(DerivedEventKind.CityFall,
                isUpdate ? DerivedAction.Update : DerivedAction.Insert)
        {
            TargetRowId = existing?.Id,
            CityId = owner.CityId,
            ActorId = decision.ActorId,
            OldForceId = owner.OldForceId,
            NewForceId = owner.NewForceId,
            ObservedAt = owner.ObservedAt,
            Evidence = "city_state_plus_named_suppression_log",
            SourceStateEventId = owner.EventId,
            SessionId = owner.SessionId,
            SourceKey = $"cityfall:{owner.EventId}",
        });
        return isUpdate;
    }

    private static int AddSuppressors(DerivationContext context, CityOwnerEvidence owner, SiegeFallDecision decision,
        List<DerivedEvent> events)
    {
        int units = 0;
        foreach (var (personId, logId) in decision.NamedParticipants)
        {
            events.Add(new DerivedEvent(DerivedEventKind.BattleParticipant)
            {
                PersonId = personId,
                BattleOwnerStateEventId = owner.EventId,
                Role = "logged_suppressor",
                SourceLogId = logId,
                ObservedAt = owner.ObservedAt,
                SourceKey = $"cityfall:{owner.EventId}:logged_suppressor:{personId}:{logId}",
            });
            var unit = FindSuppressorUnit(context, owner, personId);
            if (unit is not null)
            {
                events.Add(new DerivedEvent(DerivedEventKind.BattleUnit)
                {
                    PersonId = personId,
                    BattleOwnerStateEventId = owner.EventId,
                    UnitSlot = unit.Value.Slot,
                    SourceObservationId = unit.Value.ObservationId,
                    Role = "logged_suppressor_unit",
                    ObservedAt = owner.ObservedAt,
                    SourceKey = $"cityfall:{owner.EventId}:logged_suppressor_unit:{unit.Value.Slot}",
                });
                units++;
            }
        }
        return units;
    }

    private static int AddAssists(DerivationContext context, CityOwnerEvidence owner, SiegeFallDecision decision,
        List<DerivedEvent> events)
    {
        int assisted = 0;
        var plan = PlanAssist(context, owner, decision, decision.NamedParticipants.Keys.ToHashSet());
        foreach (int leader in plan.Leaders)
        {
            events.Add(new DerivedEvent(DerivedEventKind.BattleParticipant)
            {
                PersonId = leader,
                BattleOwnerStateEventId = owner.EventId,
                Role = "assisted_siege",
                ObservedAt = owner.ObservedAt,
                SourceKey = $"cityfall:{owner.EventId}:assisted_siege:{leader}",
            });
            assisted++;
        }
        foreach (var (personId, slot, observationId) in plan.TargetUnits)
        {
            events.Add(new DerivedEvent(DerivedEventKind.BattleUnit)
            {
                PersonId = personId,
                BattleOwnerStateEventId = owner.EventId,
                UnitSlot = slot,
                SourceObservationId = observationId,
                Role = "assist_siege",
                ObservedAt = owner.ObservedAt,
                SourceKey = $"cityfall:{owner.EventId}:assist_siege:{slot}",
            });
        }
        return assisted;
    }

    /// <summary>与 <see cref="SiegeLogAttribution.Match"/> 对齐的入口，供宿/测试直接复用。</summary>
    internal static SiegeFallDecision? MatchFall(CityOwnerEvidence owner, string cityName,
        IReadOnlyList<SiegeLogEvidence> logs, IReadOnlyDictionary<string, int> forceIdsByName,
        IReadOnlyDictionary<string, IReadOnlyList<int>> personIdsByName, TimeSpan tolerance) =>
        SiegeLogAttribution.Match(owner, cityName, logs, forceIdsByName, personIdsByName, tolerance);

    /// <summary>辅佐/伤害窗口（correlate.py:164-249）。</summary>
    internal static AssistPlan PlanAssist(DerivationContext context, CityOwnerEvidence owner,
        SiegeFallDecision decision, IReadOnlySet<int> namedParticipants)
    {
        var tolerances = context.Tolerances;
        var personForces = context.PersonForces.Count == 0 ? null : EvidenceLookup.PersonForceById(context);
        int? actor = decision.ActorId;
        double fallSeconds = owner.ObservedAt.ToUnixTimeMilliseconds() / 1000.0;
        var damage = context.DamageObservations.Where(x => x.CityId == owner.CityId).ToList();

        var damagedLeaders = WindowLeaders(damage, tolerances, fallSeconds, actor, owner, personForces);
        var assistLeaders = JointLeaders(damage, actor, owner, personForces);
        if (assistLeaders.Count > 0) return new AssistPlan(assistLeaders, []);
        if (damagedLeaders.Count > 0) return new AssistPlan(damagedLeaders, []);

        return TargetUnits(context, owner, actor, namedParticipants, personForces);
    }

    private static List<int> WindowLeaders(List<SiegeDamageRecord> damage, DerivationTolerances tolerances,
        double fallSeconds, int? actor, CityOwnerEvidence owner, Dictionary<int, int>? personForces)
    {
        // 1) 90 秒伤害窗口内的攻击部队（含已阵亡部队）。
        var damagedLeaders = new List<int>();
        if (tolerances.AssistWindowSeconds > 0)
        {
            foreach (var row in damage.Where(x => x.Kind == "soldier").OrderBy(x => x.Id))
            {
                double seconds = row.ObservedAt.ToUnixTimeMilliseconds() / 1000.0;
                if (seconds < fallSeconds - tolerances.AssistWindowSeconds ||
                    seconds > fallSeconds + tolerances.AssistTailSeconds) continue;
                AddAttackers(row.AttackerIds, damagedLeaders, actor, owner.NewForceId, personForces);
            }
        }
        return damagedLeaders;
    }

    private static List<int> JointLeaders(List<SiegeDamageRecord> damage, int? actor,
        CityOwnerEvidence owner, Dictionary<int, int>? personForces)
    {
        // 2) 该城最新 5 条攻城伤害记录里与下城武将同记录的其它攻击部队（最高优先级）。
        var assistLeaders = new List<int>();
        if (actor is not null)
        {
            foreach (var row in damage.Where(x => x.Kind is "soldier" or "durability")
                         .OrderByDescending(x => x.Id).Take(5))
            {
                var ids = SplitIds(row.AttackerIds);
                if (!ids.Contains(actor.Value)) continue;
                foreach (int leader in ids)
                {
                    if (leader == actor.Value || assistLeaders.Contains(leader)) continue;
                    if (!SameForce(leader, owner.NewForceId, personForces)) continue;
                    assistLeaders.Add(leader);
                }
            }
        }
        return assistLeaders;
    }

    private static bool SameForce(int leader, int? owner, Dictionary<int, int>? forces)
    {
        return forces is null || owner is null ||
            (forces.TryGetValue(leader, out int force) && force == owner);
    }

    private static AssistPlan TargetUnits(DerivationContext context, CityOwnerEvidence owner, int? actor,
        IReadOnlySet<int> namedParticipants, Dictionary<int, int>? personForces)
    {
        // 3) 降级：部队目标 = 该城且同势力（correlate.py:218-249）。
        var targetUnits = new List<(int PersonId, int UnitSlot, long ObservationId)>();
        var fallAt = owner.ObservedAt;
        var latestBySlot = context.UnitObservations
            .Where(x => x.SessionId == owner.SessionId && x.FirstSeen <= fallAt &&
                        x.ObservedAt >= fallAt.AddSeconds(-context.Tolerances.UnitObservationSeconds) &&
                        (x.EndedAt is null || fallAt < x.EndedAt))
            .GroupBy(x => x.Slot)
            .Select(g => g.OrderByDescending(x => x.Id).First())
            .Where(x => x.TargetType == 5 && x.TargetId == owner.CityId)
            .OrderBy(x => x.Id);
        foreach (var unit in latestBySlot)
        {
            if (unit.LeaderId <= 0 || namedParticipants.Contains(unit.LeaderId)) continue;
            if (actor is not null && unit.LeaderId == actor.Value) continue;
            if (!SameForce(unit.LeaderId, owner.NewForceId, personForces)) continue;
            targetUnits.Add((unit.LeaderId, unit.Slot, unit.Id));
        }
        return new AssistPlan(targetUnits.Select(x => x.PersonId).ToList(), targetUnits);
    }

    private static (int Slot, long ObservationId)? FindSuppressorUnit(DerivationContext context,
        CityOwnerEvidence owner, int personId)
    {
        var start = owner.ObservedAt.AddSeconds(-context.Tolerances.UnitObservationSeconds);
        var candidate = context.UnitObservations
            .Where(x => x.SessionId == owner.SessionId && x.LeaderId == personId &&
                        x.FirstSeen <= owner.ObservedAt && x.ObservedAt >= start &&
                        (x.EndedAt is null || owner.ObservedAt < x.EndedAt))
            .OrderByDescending(x => x.Id).FirstOrDefault();
        return candidate is null ? null : (candidate.Slot, candidate.Id);
    }

    private static List<int> SplitIds(string? text) =>
        (text ?? "").Split(',').Select(x => x.Trim()).Where(x => int.TryParse(x, out _))
            .Select(int.Parse).Distinct().ToList();

    private static void AddAttackers(string? attackerIds, List<int> target, int? actor,
        int? newForce, IReadOnlyDictionary<int, int>? personForces)
    {
        foreach (int leader in SplitIds(attackerIds))
        {
            if (actor is not null && leader == actor.Value) continue;
            if (personForces is not null && newForce is not null &&
                (!personForces.TryGetValue(leader, out int force) || force != newForce)) continue;
            if (!target.Contains(leader)) target.Add(leader);
        }
    }
}


