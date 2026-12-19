namespace LiKanhaiTools.Native.Records.Engine;

internal sealed record PrisonerStatusEvidence(long StateEventId, long SessionId, int PersonId,
    int? OldForceId, int? NewForceId, DateTimeOffset ObservedAt,
    int OldStatus, int NewStatus);

internal sealed record CityOwnerEvidence(long EventId, long SessionId, int CityId,
    int? OldForceId, int? NewForceId, DateTimeOffset ObservedAt);

internal sealed record CaptureHookEvidence(int VictimId, int UnitLeaderId, int? UnitLeaderForceId,
    DateTimeOffset ObservedAt);

internal enum CaptureAttributionKind { NotPrisonerTransition, CityCaptive, RecentDuplicate, Capture }

internal sealed record CaptureAttributionResult(CaptureAttributionKind Kind,
    int? CaptorId, long? CityOwnerEventId, string? Evidence);

/// <summary>
/// Offline subset of correlate_captures(): never invent a captor. The caller supplies a
/// previously verified hook match; matching raw hook timestamps is outside this component.
/// </summary>
internal static class CaptureAttribution
{
    public static CaptureAttributionResult Evaluate(PrisonerStatusEvidence status,
        CaptureHookEvidence? verifiedHook, IEnumerable<CityOwnerEvidence> cityFalls,
        bool recentCaptureForSamePerson)
    {
        if (status.OldStatus == 6 || status.NewStatus != 6)
            return new(CaptureAttributionKind.NotPrisonerTransition, null, null, null);

        int? actor = verifiedHook is { VictimId: var victim } && victim == status.PersonId
            ? verifiedHook.UnitLeaderId : null;
        int? actorForce = actor is null ? null : verifiedHook!.UnitLeaderForceId;
        foreach (var fall in cityFalls)
        {
            if (MatchesCity(status, fall, actor, actorForce))
                return new(CaptureAttributionKind.CityCaptive, null, fall.EventId, "city_fall_captive");
        }
        if (recentCaptureForSamePerson)
            return new(CaptureAttributionKind.RecentDuplicate, null, null, null);
        return new(CaptureAttributionKind.Capture, actor, null,
            actor is null ? "person_entered_prisoner_status_captor_unknown" : "capture_hook");
    }

    private static bool MatchesCity(PrisonerStatusEvidence status, CityOwnerEvidence fall, int? actor, int? actorForce)
    {
        if (fall.SessionId != status.SessionId ||
            Math.Abs((status.ObservedAt - fall.ObservedAt).TotalSeconds) > 3.0) return false;
        return actor is null
            ? fall.OldForceId is null || status.OldForceId is null || status.OldForceId == fall.OldForceId
            : fall.NewForceId is not null && actorForce == fall.NewForceId &&
              (fall.OldForceId is null || status.OldForceId == fall.OldForceId);
    }
}
