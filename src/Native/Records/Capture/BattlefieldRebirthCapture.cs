using System.Buffers.Binary;
using System.Text.RegularExpressions;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture;

internal sealed record RebirthCaptureEvent(RebirthDeathEvidence Evidence, string Name, byte[] Origin, DateTimeOffset At)
{
    internal byte[]? AfterDeath { get; init; }
}

internal sealed class BattlefieldRebirthCapture
{
    private static readonly TimeSpan EvidenceWindow = TimeSpan.FromSeconds(15);
    private static readonly Regex Styled = new(@"\^[0-9A-Fa-f]{2}", RegexOptions.Compiled);
    private sealed record Pending(PrisonerStatusEvidence Status, RebirthCaptureEvent Capture);
    private readonly Dictionary<long, Pending> _pending = [];
    internal bool HasPending => _pending.Count != 0;

    internal void Observe(DecodedSnapshot before, DecodedSnapshot after, RebirthMonth month,
        IReadOnlyList<PrisonerStatusEvidence> changes)
    {
        foreach (var status in changes)
        {
            if (status is not { OldStatus: >= 1 and <= 8, NewStatus: 9, StateEventId: > 0 } ||
                status.OldForceId is >= 46 and <= 50 ||
                before.Pointers != after.Pointers ||
                before.Snapshot.People.GetValueOrDefault(status.PersonId)?.Status != status.OldStatus ||
                after.Snapshot.People.GetValueOrDefault(status.PersonId)?.Status != 9 ||
                !before.PersonNames.TryGetValue(status.PersonId, out string? name) || string.IsNullOrWhiteSpace(name) ||
                !string.Equals(name, after.PersonNames.GetValueOrDefault(status.PersonId), StringComparison.Ordinal) ||
                before.PersonNames.Values.Count(other => other == name) != 1 ||
                after.PersonNames.Values.Count(other => other == name) != 1 ||
                NativeGameReader.RebirthCaptureRecord(before.RawPeople, status.PersonId) is not byte[] baseline ||
                NativeGameReader.RebirthCaptureRecord(after.RawPeople, status.PersonId) is not byte[] final) continue;
            string fingerprint = NativeGameReader.RebirthFingerprint(baseline);
            if (fingerprint != NativeGameReader.RebirthFingerprint(final)) continue;
            var evidence = new RebirthDeathEvidence(status.StateEventId, status.PersonId, month, fingerprint,
                BattleDeath: false, DuelSlain: false, Execution: false, UniqueIdentity: true);
            _pending.TryAdd(status.StateEventId, new(status, new(evidence, name, baseline, status.ObservedAt) { AfterDeath = final }));
        }
    }

    internal RebirthCaptureEvent[] Settle(DateTimeOffset now, GameSnapshot current, DerivationContext context)
    {
        var settled = new List<RebirthCaptureEvent>();
        foreach (var item in _pending.Values.Where(item => now - item.Status.ObservedAt >= EvidenceWindow).ToArray())
        {
            var status = item.Status;
            _pending.Remove(status.StateEventId);
            if (current.People.GetValueOrDefault(status.PersonId)?.Status != 9) continue;
            var (battle, duel, execution) = Classify(status, item.Capture.Name, context);
            var evidence = item.Capture.Evidence with { BattleDeath = battle, DuelSlain = duel, Execution = execution };
            if (RebirthRules.Eligible(evidence)) settled.Add(item.Capture with { Evidence = evidence });
        }
        return settled.ToArray();
    }

    internal static (bool Battle, bool Duel, bool Execution) Classify(PrisonerStatusEvidence status, string name,
        DerivationContext context)
    {
        bool execution = GameLogDeriver.IsExplicitExecution(context, status);
        bool battle = false, other = false;
        var namedSlays = new HashSet<string>(StringComparer.Ordinal);
        foreach (var log in context.GameLogs.Where(log => log.SessionId == status.SessionId &&
            (log.ObservedAt - status.ObservedAt).Duration() <= EvidenceWindow))
        {
            foreach (string line in new[] { log.FirstText, log.SecondText })
            {
                if (NamedSlayer(line, name) is { } killer) namedSlays.Add(killer);
                if (GameLogDeriver.Parse(line) is not { } parsed || parsed.Subject != name &&
                    !(parsed.Kind == "death_in_battle" && parsed.Subject == name + "队")) continue;
                battle |= parsed.Kind is "death_in_battle" or "death_simple";
                execution |= parsed.Kind == "executed";
                other |= parsed.Kind == "death_plain";
            }
        }
        var matched = context.BattleEvents.Where(row => row.SessionId == status.SessionId && row.Kind == "death" &&
            row.TargetId == status.PersonId && (row.SourceStateEventId == status.StateEventId ||
                row.Evidence.Split(';', 2)[0] == $"status_9_changed_to_dead:{status.StateEventId}")).ToArray();
        execution |= matched.Any(row => row.Evidence.Split(';').Contains("executed", StringComparer.Ordinal));
        var fought = context.BattleEvents.Where(row => row.SessionId == status.SessionId && row.Kind == "duel" &&
            row.TargetId == status.PersonId && row.ActorId is > 0 && row.ActorId != status.PersonId &&
            row.ObservedAt <= status.ObservedAt && (status.ObservedAt - row.ObservedAt).TotalSeconds <= 30 &&
            row.Evidence == "duel_result_flags_and_hp_hook").ToArray();
        bool duel = namedSlays.Count == 1 && status.OldStatus is >= 1 and <= 4 && (fought.Length == 0 ||
            matched.Length == 1 && fought.Length == 1 && matched[0].ActorId == fought[0].ActorId &&
            matched[0].Evidence.Split(';').Contains("duel_slain", StringComparer.Ordinal) &&
            EvidenceLookup.PersonNames(context).TryGetValue(fought[0].ActorId!.Value, out var killerName) && namedSlays.Contains(killerName));
        return (battle && !other, duel && !other, execution || other);
    }

    private static string? NamedSlayer(string line, string victim)
    {
        if (SiegeLogAttribution.IsArrival(line)) return null;
        string text = Styled.Replace(line ?? "", "").Trim().TrimEnd('。', '！', '!');
        string? winner = null;
        foreach (string verb in new[] { "阵斩了", "讨取了" })
            if (text.EndsWith(verb + victim, StringComparison.Ordinal)) winner = text[..^(verb.Length + victim.Length)];
        if (text.StartsWith(victim + "被", StringComparison.Ordinal) && text.EndsWith("阵斩", StringComparison.Ordinal))
            winner = text[(victim.Length + 1)..^2];
        return winner is { Length: > 0 and <= 16 } && winner != victim && winner.All(character => !char.IsWhiteSpace(character) &&
            !char.IsPunctuation(character) && !char.IsControl(character)) ? winner : null;
    }

    internal static RebirthMonth? ReadMonth(IGameMemorySource memory, ulong root)
    {
        try
        {
            ulong calendar = BinaryPrimitives.ReadUInt64LittleEndian(memory.Read(root + 0x85130, sizeof(ulong)));
            if (calendar < 0x10000) return null;
            byte[] date = memory.Read(calendar + 0x34, 4);
            var month = new RebirthMonth(BinaryPrimitives.ReadUInt16LittleEndian(date), date[2]);
            return month is { Year: >= 1 and <= 349, Month: >= 1 and <= 12 } && date[3] is >= 1 and <= 31 ? month : null;
        }
        catch (Exception error) when (error is IOException or ArgumentException) { return null; }
    }
}
