using System.Text.RegularExpressions;

namespace LiKanhaiTools.Native.Records.Engine;

internal sealed record SiegeLogEvidence(long Id, long SessionId, DateTimeOffset ObservedAt,
    string FirstText, string CodesHex);
internal sealed record ParsedSiegeLog(string LeaderName, string CityName, string ForceName,
    int FallbackCode);
internal sealed record SiegeFallDecision(long OwnerEventId, int CityId, int? ActorId,
    IReadOnlyDictionary<int, long> NamedParticipants);

/// <summary>Pure subset of correlate.py: city falls need same-session, same-city, same-force named logs.</summary>
internal static partial class SiegeLogAttribution
{
    [GeneratedRegex(@"\^[0-9A-Fa-f]{2}")]
    private static partial Regex StyleCode();
    [GeneratedRegex(@"^(?<force>.+?)军?的(?<leader>.+?)队压制了(?<city>.+?)[。！!]?$",
        RegexOptions.Singleline)]
    private static partial Regex SiegePattern();

    // 保留原始履历及其进度。投奔合报中的自建姓名即使恰含战报动词也不能充当原生事件。
    internal static bool IsArrival(string? raw) =>
        raw?.StartsWith("败军归途：^02", StringComparison.Ordinal) == true;

    public static ParsedSiegeLog? Parse(string raw, string codesHex)
    {
        if (IsArrival(raw)) return null;
        byte[] codes;
        try { codes = Convert.FromHexString(codesHex); }
        catch (FormatException) { return null; }
        if (codes.Length < 3) return null;
        var match = SiegePattern().Match(StyleCode().Replace(raw, "").Trim());
        if (!match.Success) return null;
        return new ParsedSiegeLog(match.Groups["leader"].Value,
            match.Groups["city"].Value,
            match.Groups["force"].Value.Replace("势力", "").Trim(), codes[2]);
    }

    public static SiegeFallDecision? Match(CityOwnerEvidence owner,
        string cityName, IReadOnlyList<SiegeLogEvidence> logs,
        IReadOnlyDictionary<string, int> forceIdsByName,
        IReadOnlyDictionary<string, IReadOnlyList<int>> personIdsByName,
        TimeSpan? tolerance = null)
    {
        if (owner.NewForceId is null || string.IsNullOrEmpty(cityName)) return null;
        double seconds = (tolerance ?? TimeSpan.FromSeconds(3)).TotalSeconds;
        var participants = new Dictionary<int, long>();
        foreach (var log in logs)
        {
            var id = MatchParticipant(owner, log, cityName, seconds, forceIdsByName, personIdsByName);
            if (id.HasValue) participants[id.Value] = log.Id;
        }
        if (participants.Count == 0) return null;
        return new SiegeFallDecision(owner.EventId, owner.CityId,
            participants.Count == 1 ? participants.Keys.First() : null, participants);
    }

    private static int? MatchParticipant(CityOwnerEvidence owner, SiegeLogEvidence log, string cityName,
        double seconds, IReadOnlyDictionary<string, int> forceIdsByName,
        IReadOnlyDictionary<string, IReadOnlyList<int>> personIdsByName)
    {
        if (log.SessionId != owner.SessionId ||
            Math.Abs((owner.ObservedAt - log.ObservedAt).TotalSeconds) > seconds) return null;
        var parsed = Parse(log.FirstText, log.CodesHex);
        if (parsed is null || parsed.CityName != cityName) return null;
        int force = forceIdsByName.TryGetValue(parsed.ForceName, out int found)
            ? found : parsed.FallbackCode;
        if (force != owner.NewForceId ||
            !personIdsByName.TryGetValue(parsed.LeaderName, out var ids) || ids.Count != 1)
            return null;
        return ids[0];
    }
}
