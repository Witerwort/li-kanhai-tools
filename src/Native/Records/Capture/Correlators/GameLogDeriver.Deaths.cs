using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Correlators;

internal sealed partial class GameLogDeriver
{
    private sealed record DeathDecision(int? KillerForceId, int? KillerOfficerId, string Evidence);

    private static (HashSet<int> Pending, int Deaths) AddStatusDeaths(DerivationContext context,
        Dictionary<int, string> personNames, Dictionary<string, int> forceIdsByName,
        Dictionary<string, IReadOnlyList<int>> personIdsByName, List<DerivedEvent> events)
    {
        // —— 死亡：状态 9 归因（correlate.py:292-406）——
        var pendingDeaths = new HashSet<int>();
        int deaths = 0;
        foreach (var status in context.StatusEvents.Where(x => x.NewStatus == 9).OrderBy(x => x.StateEventId))
        {
            if (!EvidenceLookup.IsValidPersonId(status.PersonId)) continue;
            var decision = CorrelateDeath(context, status, personNames, forceIdsByName, personIdsByName);
            var existing = context.BattleEvents
                .Where(x => x.Kind == "death" && x.TargetId == status.PersonId)
                .OrderByDescending(x => x.Id).FirstOrDefault();
            events.Add(existing is null
                ? new DerivedEvent(DerivedEventKind.Death)
                {
                    PersonId = status.PersonId,
                    OldForceId = status.OldForceId,
                    NewForceId = decision.KillerForceId,
                    ActorId = decision.KillerOfficerId,
                    SessionId = status.SessionId,
                    ObservedAt = status.ObservedAt,
                    Evidence = decision.Evidence,
                    SourceStateEventId = status.StateEventId,
                }
                : new DerivedEvent(DerivedEventKind.Death, DerivedAction.Update)
                {
                    TargetRowId = existing.Id,
                    PersonId = status.PersonId,
                    NewForceId = decision.KillerForceId,
                    ActorId = decision.KillerOfficerId,
                    ObservedAt = status.ObservedAt,
                    Evidence = decision.Evidence,
                    SourceStateEventId = status.StateEventId,
                });
            pendingDeaths.Add(status.PersonId);
            deaths++;
        }
        return (pendingDeaths, deaths);
    }

    private static int AddLogDeaths(DerivationContext context, List<(GameLogEvidence Log, LogParseResult Parsed)> parsedLogs,
        Dictionary<string, IReadOnlyList<int>> personIdsByName, HashSet<int> pendingDeaths, List<DerivedEvent> events)
    {
        // —— 死亡：无状态事件时的日志兜底（correlate.py:616-680）——
        int logDeaths = 0;
        var existingDeathTargets = context.BattleEvents
            .Where(x => x.Kind == "death" && x.TargetId is not null)
            .Select(x => x.TargetId!.Value).ToHashSet();
        foreach (var (log, parsed) in parsedLogs)
        {
            if (parsed.Kind is not ("death_in_battle" or "executed" or "death_plain")) continue;
            if (!parsed.Groups.TryGetValue("leader", out string? leader)) continue;
            int? personId = ResolvePersonByName(personIdsByName, leader);
            if (personId is null || pendingDeaths.Contains(personId.Value) ||
                existingDeathTargets.Contains(personId.Value)) continue;
            events.Add(LogDeath(context, parsed, log, personId.Value));
            existingDeathTargets.Add(personId.Value);
            logDeaths++;
        }
        return logDeaths;
    }

    private static DerivedEvent LogDeath(DerivationContext context, LogParseResult parsed, GameLogEvidence log, int personId)
    {
        int? actor = null;
        int? killerForce = null;
        string evidence;
        if (parsed.Kind == "death_in_battle")
        {
            var duel = context.BattleEvents
                .Where(x => x.Kind == "duel" && x.TargetId == personId)
                .OrderByDescending(x => x.Id).Take(5).FirstOrDefault();
            if (duel?.ActorId is not null)
            {
                actor = duel.ActorId;
                evidence = "battle_death_duel";
            }
            else evidence = "battle_death_natural";
        }
        else
        {
            // “某军的某人”是死者所属势力，不能当作处决方。
            evidence = parsed.Kind == "executed" ? "executed" : "death_plain";
            if (parsed.Kind == "executed")
            {
                string name = KillerForceFromLog(log.FirstText, log.SecondText,
                    parsed.Subject, parsed.Groups.GetValueOrDefault("force", ""));
                if (name.Length != 0) killerForce = ResolveForceByName(context, name);
            }
        }
        return new DerivedEvent(DerivedEventKind.Death)
        {
            PersonId = personId,
            ActorId = actor,
            NewForceId = killerForce,
            SessionId = log.SessionId,
            ObservedAt = log.ObservedAt,
            Evidence = evidence,
            SourceLogId = log.Id,
        };
    }

    private static DeathDecision CorrelateDeath(DerivationContext context, PrisonerStatusEvidence status,
        Dictionary<int, string> personNames, Dictionary<string, int> forceIdsByName,
        Dictionary<string, IReadOnlyList<int>> personIdsByName)
    {
        string deadName = personNames.GetValueOrDefault(status.PersonId, "");
        string victimForceName = "";
        if (status.OldForceId is not null)
        {
            var force = context.Forces.FirstOrDefault(x => x.ForceId == status.OldForceId);
            if (force is not null) victimForceName = force.Name.Replace("势力", "").Trim();
        }
        int? killerForce = null, killerOfficer = null;
        string evidenceNote = "";
        FindExecution(context, status, deadName, victimForceName, forceIdsByName, ref killerForce, ref evidenceNote);
        if (evidenceNote.Length == 0 && personIdsByName.TryGetValue(deadName, out var ids) && ids.Count == 1 &&
            context.GameLogs.Any(log => log.SessionId == status.SessionId &&
                Math.Abs((log.ObservedAt - status.ObservedAt).TotalSeconds) <= 15 &&
                Parse(log.FirstText) is { Kind: "death_plain" } parsed && parsed.Subject == deadName))
            evidenceNote = "death_plain";
        if (evidenceNote.Length == 0 && killerForce is null && killerOfficer is null)
            FindDuel(context, status, ref killerOfficer, ref killerForce, ref evidenceNote);
        return DescribeDeath(context, status, killerOfficer, killerForce, evidenceNote);
    }

    internal static bool IsExplicitExecution(DerivationContext context, PrisonerStatusEvidence status) =>
        ExecutionLogs(context, status).Any();

    private static IEnumerable<GameLogEvidence> ExecutionLogs(DerivationContext context, PrisonerStatusEvidence status)
    {
        var names = EvidenceLookup.PersonNames(context);
        if (!names.TryGetValue(status.PersonId, out string? victim) || victim.Length == 0 ||
            names.Values.Count(name => name == victim) != 1) yield break;
        foreach (var log in context.GameLogs)
        {
            if (log.SessionId != status.SessionId ||
                Math.Abs((log.ObservedAt - status.ObservedAt).TotalSeconds) > 15) continue;
            foreach (string text in new[] { log.FirstText, log.SecondText })
            {
                if (SiegeLogAttribution.IsArrival(text)) continue;
                string line = StyleCode.Replace(text, "").Trim();
                if ((Parse(line) is { Kind: "executed" } parsed && parsed.Subject == victim) ||
                    (line.StartsWith(victim + "被", StringComparison.Ordinal) && line.Contains("处决")) ||
                    line.TrimEnd('。', '！', '!') == victim + "遭到处决")
                {
                    yield return log;
                    break;
                }
            }
        }
    }

    private static void FindExecution(DerivationContext context, PrisonerStatusEvidence status, string deadName,
        string victimForceName, Dictionary<string, int> forceIdsByName, ref int? killerForce, ref string evidenceNote)
    {
        foreach (var log in ExecutionLogs(context, status))
        {
            evidenceNote = "executed";
            string candidate = KillerForceFromLog(log.FirstText, log.SecondText, deadName, victimForceName);
            if (!forceIdsByName.TryGetValue(candidate, out int found)) continue;
            killerForce = found;
            break;
        }
    }

    private static void FindDuel(DerivationContext context, PrisonerStatusEvidence status,
        ref int? killerOfficer, ref int? killerForce, ref string evidenceNote)
    {
        // 2) 阵斩：最近 30 秒内该武将作为败方的单挑记录。
        var duel = context.BattleEvents
            .Where(x => x.Kind == "duel" && x.TargetId == status.PersonId && x.ObservedAt <= status.ObservedAt)
            .OrderByDescending(x => x.ObservedAt).FirstOrDefault();
        if (duel?.ActorId is not null)
        {
            double delta = (status.ObservedAt - duel.ObservedAt).TotalSeconds;
            if (delta is >= 0 and <= 30)
            {
                killerOfficer = duel.ActorId;
                killerForce = EvidenceLookup.PersonForceById(context).TryGetValue(duel.ActorId.Value, out int force)
                    ? force : null;
                evidenceNote = "duel_slain";
            }
        }
    }

    private static DeathDecision DescribeDeath(DerivationContext context, PrisonerStatusEvidence status,
        int? killerOfficer, int? killerForce, string evidenceNote)
    {
        string evidence = $"status_9_changed_to_dead:{status.StateEventId}";
        if (evidenceNote.Length > 0) evidence += $";{evidenceNote}";
        if (killerForce is not null)
        {
            var force = context.Forces.FirstOrDefault(x => x.ForceId == killerForce);
            string name = force?.Name.Replace("势力", "").Trim() ?? "";
            if (name.Length > 0) evidence += $";killer={name}";
        }
        if (killerOfficer is not null) evidence += $";killer_officer={killerOfficer}";
        return new DeathDecision(killerForce, killerOfficer, evidence);
    }
}
