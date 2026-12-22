using LiKanhaiTools.Native.Records.Capture.Apply;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

internal sealed partial class RecordCaptureHost
{
    /// <summary>
    /// 跑一轮派生：第一阶段只写日志基础事件（city_owner_changed/君主/称号/日志死亡）以取得自增 id，
    /// 第二阶段用这些基础事件 + 本帧状态变化 + 补充证据跑完整管线（城陷/辅佐/抓捕/关隘补充）。
    /// 全部按 source_key/唯一键幂等，重复帧不会重复插入。
    /// </summary>
    private static DerivationContext ApplyDerivation(ICaptureGameSession session, long campaignId, long sessionId,
        DerivedEventApplier applier, DecodedSnapshot current, GameSnapshot previousSnapshot,
        IReadOnlyList<PrisonerStatusEvidence> tickStatusEvents,
        CaptureEvidenceFrame? frame, CaptureObservationBatch? observations,
        IReadOnlyList<CaptureHookRecord> hooks, DateTimeOffset boundary, Dictionary<string, DerivedEvent> roster)
    {
        var baseContext = BuildContext(session, campaignId, sessionId, applier, current,
            previousSnapshot, frame, observations);
        baseContext = baseContext with
        {
            GameLogs = baseContext.GameLogs.Where(x => x.SessionId == sessionId && x.ObservedAt >= boundary).ToArray(),
            CaptureHooks = hooks,
            BattleEvents = baseContext.BattleEvents.Where(x => x.SessionId == sessionId && x.ObservedAt >= boundary).ToArray(),
            CityOwnerEvents = baseContext.CityOwnerEvents.Where(x => x.SessionId == sessionId && x.ObservedAt >= boundary).ToArray(),
        };
        var logResult = new GameLogDeriver().Derive(baseContext with { StatusEvents = tickStatusEvents });
        applier.Apply(campaignId, sessionId, logResult.Events);

        var fullContext = baseContext with
        {
            // 日志中的立国事件刚把国号写入 forces，城陷归因须在同一轮看见该别名。
            Forces = applier.LoadForces(campaignId),
            CityOwnerEvents = applier.LoadRecentCityOwnerEvents(campaignId)
                .Where(x => x.SessionId == sessionId && x.ObservedAt >= boundary).ToArray(),
            BattleEvents = applier.LoadRecentBattleEvents(campaignId)
                .Where(x => x.SessionId == sessionId && x.ObservedAt >= boundary).ToArray(),
            StatusEvents = tickStatusEvents,
        };
        var result = AfterLogs.Run(fullContext);
        var writes = new List<DerivedEvent>();
        var updated = new List<DerivedEvent>();
        foreach (var item in result.Events)
        {
            if (item.SourceKey is string key && item.Kind is DerivedEventKind.PersonForce
                or DerivedEventKind.PersonStatus or DerivedEventKind.CityCurrentForce)
            {
                var value = item with { ObservedAt = default };
                if (roster.TryGetValue(key, out var old) && value == old) continue;
                updated.Add(value);
            }
            writes.Add(item);
        }
        applier.Apply(campaignId, sessionId, writes);
        foreach (var value in updated) roster[value.SourceKey!] = value;
        return fullContext;
    }

    private static readonly CaptureDerivationPipeline AfterLogs = new(new SiegeCorrelationDeriver(),
        new CaptureCorrelationDeriver(), new GateRosterDeriver());

    private static List<EntityNameRecord> CollectEntities(DecodedSnapshot current,
        CaptureEvidenceFrame? frame, ICaptureDerivationEvidence? evidence)
    {
        var entities = new List<EntityNameRecord>();
        foreach (var (personId, name) in current.PersonNames)
            if (!string.IsNullOrWhiteSpace(name)) entities.Add(new EntityNameRecord("person", personId, name));
        var cityNames = frame is { CityNames.Count: > 0 } ? frame.CityNames :
            evidence?.CityNames ?? new Dictionary<int, string>();
        foreach (var (cityId, name) in cityNames)
            if (!string.IsNullOrWhiteSpace(name)) entities.Add(new EntityNameRecord("city", cityId, name));
        foreach (var (gateId, gateName) in GateRosterDeriver.GateNames)
            entities.Add(new EntityNameRecord("city", gateId, gateName));
        return entities;
    }

    private static List<ForceRecord> MergeForces(DerivedEventApplier applier, long campaignId,
        IReadOnlyList<ForceRosterRecord> forceRoster)
    {
        // Compare the live roster with every force already seen in this campaign. Building
        // Forces from forceRoster alone made the destroyed set permanently empty.
        var forcesById = applier.LoadForces(campaignId).ToDictionary(x => x.ForceId);
        foreach (var force in forceRoster)
        {
            forcesById.TryGetValue(force.ForceId, out var previousForce);
            forcesById[force.ForceId] = new ForceRecord(force.ForceId,
                force.RulerName.Length > 0 ? $"{force.RulerName}势力" : "",
                force.Color, force.RulerId, force.RulerName,
                previousForce?.Title, false, previousForce?.CurrentCities,
                previousForce?.MaxCities, previousForce?.CountryName);
        }
        return forcesById.Values.OrderBy(x => x.ForceId).ToList();
    }

    private static DerivationContext BuildContext(ICaptureGameSession session, long campaignId,
        long sessionId, DerivedEventApplier applier, DecodedSnapshot current, GameSnapshot previousSnapshot,
        CaptureEvidenceFrame? frame, CaptureObservationBatch? observations)
    {
        // 真实进程仅消费已取出的当前帧，避免属性回退在派生中额外推进伤害环。
        var evidence = session is ProcessCaptureGameSession ? null : session as ICaptureDerivationEvidence;
        var entities = CollectEntities(current, frame, evidence);
        var forceRoster = frame is { ForceRoster.Count: > 0 } ? frame.ForceRoster :
            evidence?.ForceRoster ?? [];
        var forces = MergeForces(applier, campaignId, forceRoster);
        var personRoster = RosterSnapshotBuilder.BuildPeople(current.Snapshot.People,
            current.PersonTitleIds, forceRoster);
        var citySnapshots = current.Snapshot.Cities.OrderBy(x => x.Key)
            .Select(x => new CitySnapshotRecord(x.Key, x.Value)).ToList();
        var previousCities = previousSnapshot.Cities.OrderBy(x => x.Key)
            .Select(x => new CitySnapshotRecord(x.Key, x.Value)).ToList();

        return new DerivationContext
        {
            CampaignId = campaignId,
            SessionId = sessionId,
            Now = DateTimeOffset.UtcNow,
            GameLogs = applier.LoadRecentGameLogs(campaignId),
            CityOwnerEvents = applier.LoadRecentCityOwnerEvents(campaignId),
            StatusEvents = [],
            BattleEvents = applier.LoadRecentBattleEvents(campaignId),
            DamageObservations = SelectDamage(session, observations, evidence),
            UnitObservations = SelectUnits(session, observations, evidence),
            CaptureHooks = evidence?.CaptureHooks ?? [],
            SiegeCaptures = evidence?.SiegeCaptures ?? [],
            GateHits = frame is { GateHits.Count: > 0 } ? frame.GateHits :
                evidence?.GateHits ?? [],
            Entities = entities,
            Forces = forces,
            ForceRoster = forceRoster,
            PersonRoster = personRoster,
            PersonForces = applier.LoadPersonForces(campaignId),
            CitySnapshots = citySnapshots,
            PreviousCitySnapshots = previousCities,
        };
    }

    private static IReadOnlyList<SiegeDamageRecord> SelectDamage(ICaptureGameSession session,
        CaptureObservationBatch? observations, ICaptureDerivationEvidence? evidence)
    {
        return session is ProcessCaptureGameSession
            ? observations?.DamageObservations ?? []
            : observations is { DamageObservations.Count: > 0 }
                ? observations.DamageObservations : evidence?.DamageObservations ?? [];
    }

    private static IReadOnlyList<UnitObservationRecord> SelectUnits(ICaptureGameSession session,
        CaptureObservationBatch? observations, ICaptureDerivationEvidence? evidence)
    {
        return session is ProcessCaptureGameSession
            ? observations?.UnitObservations ?? []
            : observations is { UnitObservations.Count: > 0 }
                ? observations.UnitObservations : evidence?.UnitObservations ?? [];
    }
}
