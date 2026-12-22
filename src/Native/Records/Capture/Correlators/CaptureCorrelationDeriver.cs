using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Correlators;

/// <summary>
/// 抓捕补链（correlate.py:408-503 + import_capture_hooks.py:15-90）：
/// 1) 状态 4→6 且位于城陷 3 秒内、原势力与城陷旧势力一致 → 城陷俘虏写 siege_captures，不写抓捕战绩；
/// 2) 有 120 秒内未回链的探针记录 → 直接确定抓捕者（hook 来源）并回链；
/// 3) 同一武将在 120 秒内重复进入俘虏状态 → 抑制，避免“未识别抓捕”刷屏；
/// 4) 其余写“未识别抓捕者”，绝不猜测；对历史未识别抓捕再做一次补链。
/// </summary>
internal sealed class CaptureCorrelationDeriver : ICaptureDeriver
{
    public string Name => "抓捕补链与城陷俘虏（120 秒/三分类）";

    public DerivationResult Derive(DerivationContext context)
    {
        var events = new List<DerivedEvent>();
        var notes = new List<string>();
        var warnings = new List<string>();
        var personForces = EvidenceLookup.PersonForceById(context);
        var fallBySession = context.CityOwnerEvents.GroupBy(x => x.SessionId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<CityOwnerEvidence>)g.ToList());

        var existingCaptures = context.BattleEvents.Where(x => x.Kind == "capture").ToList();
        var existingSiegeCaptures = context.SiegeCaptures
            .Select(x => (x.OwnerEventId, x.PersonId)).ToHashSet();

        int cityCaptives = 0, captured = 0, unknown = 0, suppressed = 0, linked = 0;
        foreach (var status in context.StatusEvents
            .Where(x => x.OldStatus != 6 && x.NewStatus is 6 or 9)
            .OrderBy(x => x.StateEventId))
        {
            if (!EvidenceLookup.IsValidPersonId(status.PersonId)) continue;
            bool instant = status.NewStatus == 9;
            var hook = MatchHook(context, status.PersonId, status.ObservedAt, status.SessionId, instant);
            if (hook is not null && HasOtherCandidate(context, hook, null, status.StateEventId)) hook = null;
            if (instant && (hook is null || !GameLogDeriver.IsExplicitExecution(context, status))) continue;
            if (hook is not null && events.Any(e => e.CaptureHookObservationId == hook.Id)) continue;
            int? actorForce = CaptorForce(hook, personForces);
            var fall = FindCityCaptive(fallBySession, status, actorForce, context.Tolerances.CityCaptiveSeconds);
            if (fall is not null)
            {
                if (!existingSiegeCaptures.Contains((fall.EventId, status.PersonId)))
                    AddCityCaptive(events, fall, status);
                cityCaptives++;
                continue;
            }
            if (IsDuplicate(context, status, existingCaptures) ||
                events.Any(x => x.Kind == DerivedEventKind.Capture && x.TargetId == status.PersonId))
            {
                suppressed++;
                continue;
            }
            AddCapture(events, status, hook, status.OldStatus == 1);
            if (hook is null) unknown++;
            else { captured++; linked++; }
        }
        var converted = Reclassify(context, existingCaptures, personForces, events, ref cityCaptives);
        int backfilled = Backfill(context, existingCaptures, converted, events);
        notes.Add($"抓捕补链：城陷俘虏 {cityCaptives}；hook 识别 {captured}；未识别 {unknown}；" +
                  $"120 秒重复抑制 {suppressed}；hook 回链 {linked}；历史补链 {backfilled}");
        if (context.StatusEvents.Count == 0)
            notes.Add("抓捕补链降级：本批无 person_status_changed 事件");
        if (context.CaptureHooks.Count == 0)
            notes.Add("抓捕补链降级：无 capture_hook_observations，全部抓捕者留空（不猜测）");
        return new DerivationResult(events, notes, warnings);
    }

    private static int? CaptorForce(CaptureHookRecord? hook, Dictionary<int, int> personForces)
    {
        int? actor = hook?.UnitLeaderId;
        int? actorForce = hook?.UnitLeaderForceId;
        if (actorForce is null && actor is not null)
            actorForce = personForces.TryGetValue(actor.Value, out int force) ? force : null;
        return actorForce;
    }

    private static void AddCityCaptive(List<DerivedEvent> events, CityOwnerEvidence fall, PrisonerStatusEvidence status)
    {
        events.Add(new DerivedEvent(DerivedEventKind.SiegeCapture)
        {
            OwnerEventId = fall.EventId,
            CityId = fall.CityId,
            PersonId = status.PersonId,
            FallTime = fall.ObservedAt,
            ObservedAt = status.ObservedAt,
            SourceStateEventId = status.StateEventId,
            SessionId = status.SessionId,
            SourceKey = $"siegecapture:{fall.EventId}:{status.PersonId}",
        });
    }

    private static bool IsDuplicate(DerivationContext context, PrisonerStatusEvidence status, List<BattleEventRecord> existingCaptures)
    {
        var recent = existingCaptures.FirstOrDefault(x =>
            x.SessionId == status.SessionId && x.TargetId == status.PersonId &&
            Math.Abs((x.ObservedAt - status.ObservedAt).TotalSeconds) <=
            context.Tolerances.CaptureDuplicateSeconds);
        return recent is not null;
    }

    private static void AddCapture(List<DerivedEvent> events, PrisonerStatusEvidence status, CaptureHookRecord? hook, bool ruler)
    {
        events.Add(new DerivedEvent(DerivedEventKind.Capture)
        {
            TargetId = status.PersonId,
            ActorId = hook?.UnitLeaderId,
            OldForceId = status.OldForceId,
            NewForceId = status.NewForceId,
            SessionId = status.SessionId,
            ObservedAt = status.ObservedAt,
            Evidence = (hook is null ? "person_entered_prisoner_status_captor_unknown" : "capture_hook")
                + (status.NewStatus == 9 ? ";executed" : "") + (ruler ? ";ruler" : ""),
            SourceStateEventId = status.StateEventId,
            SourceKey = $"capture:{status.StateEventId}",
        });
        if (hook is not null)
        {
            events.Add(new DerivedEvent(DerivedEventKind.CaptureHookLink, DerivedAction.Link)
            {
                CaptureHookObservationId = hook.Id,
                SourceStateEventId = status.StateEventId,
                ObservedAt = status.ObservedAt,
                SourceKey = $"hooklink:{hook.Id}",
            });
        }
    }

    private static HashSet<long> Reclassify(DerivationContext context, List<BattleEventRecord> existingCaptures,
        Dictionary<int, int> personForces, List<DerivedEvent> events, ref int cityCaptives)
    {
        // The city-owner event can arrive a fraction of a second after prisoner
        // transitions. Reclassify a capture only when a matching city-fall row is
        // present and the same-session/old-force/time evidence has one owner.
        var convertedCaptures = new HashSet<long>();
        foreach (var capture in existingCaptures.Where(x => x.TargetId is > 0 && x.OldForceId is > 0))
        {
            var matchingFalls = context.CityOwnerEvents.Where(fall =>
                fall.SessionId == capture.SessionId && fall.OldForceId == capture.OldForceId &&
                fall.NewForceId is > 0 &&
                Math.Abs((capture.ObservedAt - fall.ObservedAt).TotalSeconds) <=
                    context.Tolerances.CityCaptiveSeconds &&
                context.BattleEvents.Any(battle => battle.Kind == "city_fall" &&
                    battle.SourceStateEventId == fall.EventId &&
                    battle.CityId == fall.CityId && battle.NewForceId == fall.NewForceId) &&
                (capture.ActorId is null ||
                 (personForces.TryGetValue(capture.ActorId.Value, out int actorOwner) &&
                  actorOwner == fall.NewForceId) ||
                 context.BattleEvents.Any(battle => battle.Kind == "city_fall" &&
                     battle.SourceStateEventId == fall.EventId &&
                     battle.ActorId == capture.ActorId)))
                .Take(2).ToList();
            if (matchingFalls.Count != 1) continue;
            var owner = matchingFalls[0];
            events.Add(new DerivedEvent(DerivedEventKind.SiegeCapture)
            {
                TargetRowId = capture.Id,
                OwnerEventId = owner.EventId,
                CityId = owner.CityId,
                PersonId = capture.TargetId,
                FallTime = owner.ObservedAt,
                ObservedAt = capture.ObservedAt,
                SessionId = capture.SessionId,
                SourceKey = $"siegecapture:{owner.EventId}:{capture.TargetId}",
            });
            convertedCaptures.Add(capture.Id);
            cityCaptives++;
        }
        return convertedCaptures;
    }

    private static int Backfill(DerivationContext context, List<BattleEventRecord> existingCaptures,
        HashSet<long> convertedCaptures, List<DerivedEvent> events)
    {
        // 补链：历史“抓捕者未识别”的抓捕记录与探针数据对上（correlate.py:491-502）。
        int backfilled = 0;
        foreach (var capture in existingCaptures.Where(x => x.ActorId is null && x.TargetId is not null &&
                                                        !convertedCaptures.Contains(x.Id))
                     .OrderBy(x => x.Id))
        {
            var hook = MatchHook(context, capture.TargetId!.Value, capture.ObservedAt, capture.SessionId);
            if (hook is null || events.Any(e => e.CaptureHookObservationId == hook.Id) ||
                HasOtherCandidate(context, hook, capture.Id, capture.SourceStateEventId)) continue;
            events.Add(new DerivedEvent(DerivedEventKind.Capture, DerivedAction.Update)
            {
                TargetRowId = capture.Id,
                TargetId = capture.TargetId,
                ActorId = hook.UnitLeaderId,
                OldForceId = capture.OldForceId,
                NewForceId = capture.NewForceId,
                SessionId = capture.SessionId,
                ObservedAt = capture.ObservedAt,
                Evidence = capture.Evidence.Contains(";ruler", StringComparison.Ordinal) ? "capture_hook;ruler" : "capture_hook",
                SourceStateEventId = capture.SourceStateEventId,
            });
            events.Add(new DerivedEvent(DerivedEventKind.CaptureHookLink, DerivedAction.Link)
            {
                CaptureHookObservationId = hook.Id,
                TargetRowId = capture.Id,
                ObservedAt = capture.ObservedAt,
                SourceKey = $"hooklink:{hook.Id}",
            });
            backfilled++;
        }
        return backfilled;
    }

    private static bool HasOtherCandidate(DerivationContext context, CaptureHookRecord hook,
        long? battleId, long? stateId)
    {
        // 反向核实同一个探针是否还能解释其他抓捕。不得让先遍历的行抢到抓手。
        bool Matches(DateTimeOffset time) =>
            Math.Abs((time - hook.ObservedAt).TotalSeconds) <= context.Tolerances.CaptureHookSeconds;
        return context.BattleEvents.Any(x => x.Kind == "capture" && x.Id != battleId &&
                x.SessionId == hook.SessionId && x.TargetId == hook.VictimId && x.ActorId is null &&
                Matches(x.ObservedAt)) ||
            context.StatusEvents.Any(x => x.StateEventId != stateId && x.SessionId == hook.SessionId &&
                x.PersonId == hook.VictimId && x.OldStatus != 6 && x.NewStatus == 6 && Matches(x.ObservedAt));
    }

    // 直接处决须有独立、唯一的同会话结算。读档和多候选时不能按时间最近猜人。
    internal static CaptureHookRecord? MatchHook(DerivationContext context, int victimId,
        DateTimeOffset observedAt, long? sessionId = null, bool instant = false)
    {
        double tolerance = instant ? 3 : context.Tolerances.CaptureHookSeconds;
        var matches = context.CaptureHooks.Where(h => h.SessionId == (sessionId ?? context.SessionId) &&
            h.VictimId == victimId && h.UnitLeaderId != victimId && EvidenceLookup.IsValidPersonId(h.UnitLeaderId) &&
            h.LinkedBattleEventId is null && Math.Abs((h.ObservedAt - observedAt).TotalSeconds) <= tolerance)
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static CityOwnerEvidence? FindCityCaptive(
        Dictionary<long, IReadOnlyList<CityOwnerEvidence>> fallBySession,
        PrisonerStatusEvidence status, int? actorForce, double windowSeconds)
    {
        if (!fallBySession.TryGetValue(status.SessionId, out var falls)) return null;
        foreach (var fall in falls)
        {
            if (Math.Abs((status.ObservedAt - fall.ObservedAt).TotalSeconds) > windowSeconds) continue;
            if (SameCaptiveForces(fall, status, actorForce)) return fall;
        }
        return null;
    }

    private static bool SameCaptiveForces(CityOwnerEvidence fall, PrisonerStatusEvidence status, int? actorForce)
    {
        return actorForce is null
            ? fall.OldForceId is null || status.OldForceId is null ||
              status.OldForceId == fall.OldForceId
            : fall.NewForceId is not null && actorForce == fall.NewForceId &&
              (fall.OldForceId is null || status.OldForceId == fall.OldForceId);
    }
}
