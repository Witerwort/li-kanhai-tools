using System.IO;

namespace LiKanhaiTools;

internal readonly record struct RebirthMonth(int Year, int Month)
{
    internal int Index => Year is >= 1 and <= 349 && Month is >= 1 and <= 12
        ? Year * 12 + Month - 1 : throw new InvalidDataException("无法识别战局年月。");
    public override string ToString() => $"{Year} 年 {Month} 月";
}

internal readonly record struct RebirthDelay(int MinimumMonths, int MaximumMonths)
{
    internal void Validate()
    {
        if (MinimumMonths < 1 || MaximumMonths < MinimumMonths || MaximumMonths >= 349 * 12)
            throw new InvalidDataException("等待时间至少 1 个月，区间不得倒置或超出游戏日历。");
    }
}

internal sealed record RebirthDeathEvidence(long StateEventId, int OfficerId, RebirthMonth Month, string Fingerprint,
    bool BattleDeath, bool DuelSlain, bool Execution, bool UniqueIdentity);

internal enum RebirthState { Pending, Applying, Completed, Cancelled, Uncertain }

internal sealed record RebirthEntry(RebirthDeathEvidence Death, string Name, RebirthMonth Due, int Seed,
    OfficerRandomOptions Options, byte[] Origin)
{
    public RebirthState State { get; init; }
    public string Notice { get; init; } = "";
    public int? City { get; init; }
    public int? RetryTurn { get; init; }
    public byte[]? AfterDeath { get; init; }
}

internal sealed record RebirthSettings(RebirthDelay Delay, OfficerRandomOptions Options)
{
    internal static RebirthSettings Default { get; } = new(new(1, 60), new()
    {
        Abilities = new RandomRange(0, 10, true, 0, 120),
        Traits = TraitDraw.SameColor
    });

    internal void Validate()
    {
        Delay.Validate();
        Options.Validate(allowEmpty: true);
    }
}

internal static class RebirthRules
{
    internal static int Months(int years, int months)
    {
        if (years is < 0 or > 348 || months is < 0 or > 11 || years == 0 && months == 0)
            throw new InvalidDataException("等待年数须为 0–348，月数须为 0–11，合计至少 1 个月。");
        return years * 12 + months;
    }

    internal static RebirthMonth Due(RebirthMonth death, RebirthDelay delay, Random random)
    {
        delay.Validate();
        int from = death.Index;
        if (from + delay.MaximumMonths >= 350 * 12)
            throw new InvalidDataException("最长等待时间会超出游戏日历。");
        int due = from + random.Next(delay.MinimumMonths, delay.MaximumMonths + 1);
        return new(due / 12, due % 12 + 1);
    }

    internal static bool Eligible(RebirthDeathEvidence evidence) => evidence.StateEventId > 0 &&
        evidence.OfficerId > 0 && !string.IsNullOrWhiteSpace(evidence.Fingerprint) && evidence.UniqueIdentity &&
        !evidence.Execution && (evidence.BattleDeath || evidence.DuelSlain);

    internal static RebirthEntry? Schedule(IReadOnlyCollection<RebirthEntry> prior, RebirthDeathEvidence death,
        string name, RebirthDelay delay, OfficerRandomOptions options, byte[] origin, Random random, byte[]? afterDeath = null)
    {
        if (!Eligible(death) || prior.Any(entry => entry.Death.OfficerId == death.OfficerId ||
            entry.Death.StateEventId == death.StateEventId)) return null;
        if (string.IsNullOrWhiteSpace(name) || origin.Length == 0)
            throw new InvalidDataException("缺少可核实的阵亡武将原值。");
        options.Validate(allowEmpty: true);
        return new(death, name, Due(death.Month, delay, random), random.Next(),
            options with { ExcludedIds = options.ExcludedIds.ToArray() }, origin.ToArray()) { AfterDeath = afterDeath?.ToArray() };
    }
}
