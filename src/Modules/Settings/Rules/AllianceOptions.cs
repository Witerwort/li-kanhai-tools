namespace LiKanhaiTools;

// 这些设置只用于实际攻城结算。试演有独立的流亡、改道及名额假设。
internal sealed record AllianceOptions(int StarScore = 80, int MinStaff = 8, int MinStars = 2,
    int BatchLimit = 5, int WeakPercent = 40, int MaxCities = 5, int MinGarrison = 3000,
    int Loyalty = 95, int TroopPercent = 150, bool Chronicle = true, bool Enhanced = true, bool Breakout = true,
    int MaxHops = 3, int QuotaPercent = 60, int Soldiers = 500, int Wounded = 1000,
    int FrontierWeight = 2, bool FrontierTransfer = false, bool FrontierCombat = true,
    int LeaderMinPermille = 125, int LeaderMaxPermille = 375,
    int DeputyMin = 1, int DeputyMax = 1, int OrdinaryMin = 2, int OrdinaryMax = 4,
    int OrdinaryEscapePercent = 50, int EscapeInfluencePercent = 100)
{
    internal static readonly (string Label, int Min, int Max)[] HomeFields =
    [
        ("名将评分", 0, 150), ("城市距离", 1, 50), ("全部投奔比例", 0, 100),
        ("每人士兵", 0, 300000), ("每人伤兵", 0, 300000)
    ];

    internal int[] HomeValues() => [StarScore, MaxHops, QuotaPercent, Soldiers, Wounded];

    internal static AllianceOptions Homecoming(ReadOnlySpan<int> values)
    {
        if (values.Length != HomeFields.Length) throw new ArgumentException("请填写全部五项败军归途设置。");
        for (int i = 0; i < values.Length; i++)
        {
            var (label, min, max) = HomeFields[i];
            if (values[i] < min || values[i] > max)
                throw new ArgumentOutOfRangeException(label, $"{label}需为 {min}–{max} 的整数。");
        }
        return new(StarScore: values[0], MaxHops: values[1], QuotaPercent: values[2],
            Soldiers: values[3], Wounded: values[4]);
    }

    internal AllianceTuning Tuning { get; init; } = new();

    internal static bool ValidLeaderRange(int minimum, int maximum) =>
        minimum >= 0 && maximum <= 1000 && minimum <= maximum;

    internal static int LeaderCount(int eligible, int permille) =>
        eligible == 0 || permille == 0 ? 0 : Math.Max(1, eligible * permille / 1000);

    internal const int DeputyLimit = 5;
    internal const int OrdinaryLimit = 10;

    internal AllianceOptions AsHomecoming()
    {
        if (FrontierWeight is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(FrontierWeight), "赴边倍率需为 1–10 的整数。");
        if (!ValidLeaderRange(LeaderMinPermille, LeaderMaxPermille))
            throw new ArgumentOutOfRangeException(nameof(LeaderMinPermille), "名将领队比例需为 0–100%，且下限不得高于上限。");
        if (DeputyMin < 0 || DeputyMin > DeputyMax || DeputyMax > DeputyLimit)
            throw new ArgumentOutOfRangeException(nameof(DeputyMin), "名将副手每队需为 0–5 人，且下限不得高于上限。");
        if (OrdinaryMin < 0 || OrdinaryMin > OrdinaryMax || OrdinaryMax > OrdinaryLimit)
            throw new ArgumentOutOfRangeException(nameof(OrdinaryMin), "普通旧部每队需为 0–10 人，且下限不得高于上限。");
        if (OrdinaryEscapePercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(OrdinaryEscapePercent), "普通旧部突围基础率需为 0–100% 的整数。");
        if (EscapeInfluencePercent is < 0 or > 200)
            throw new ArgumentOutOfRangeException(nameof(EscapeInfluencePercent), "内心与旧主相性修正强度需为 0–200% 的整数。");
        Tuning.Validate();
        return Homecoming(HomeValues()) with
        {
            FrontierWeight = FrontierWeight, FrontierTransfer = FrontierTransfer, FrontierCombat = FrontierCombat,
            LeaderMinPermille = LeaderMinPermille, LeaderMaxPermille = LeaderMaxPermille,
            DeputyMin = DeputyMin, DeputyMax = DeputyMax, OrdinaryMin = OrdinaryMin, OrdinaryMax = OrdinaryMax,
            OrdinaryEscapePercent = OrdinaryEscapePercent, EscapeInfluencePercent = EscapeInfluencePercent,
            Tuning = Tuning
        };
    }

    // 以下九个参数及三个标志仅用于逐字节验证旧模板。
    internal static readonly AllianceOptions Boosted = new();
    internal static readonly AllianceOptions Legacy = new(85, 12, 4, 5, 30, 4, 5000, 95, 100, false, false, false);
    internal static readonly (string Label, int Min, int Max)[] Fields =
    [
        ("名将评分", 60, 100), ("旧臣至少", 2, 100), ("名将至少", 1, 50),
        ("每批上限", 1, 5), ("弱方范围", 1, 100), ("最多城池", 1, 46),
        ("驻军至少", 0, 300000), ("入仕忠诚", 0, 100), ("携兵倍率", 0, 300)
    ];

    internal int[] Values() => [StarScore, MinStaff, MinStars, BatchLimit, WeakPercent,
        MaxCities, MinGarrison, Loyalty, TroopPercent];

    internal static AllianceOptions FromValues(ReadOnlySpan<int> values)
    {
        if (values.Length != Fields.Length) throw new ArgumentException("请填写全部九项败者联盟设置。");
        var result = new AllianceOptions(values[0], values[1], values[2], values[3], values[4],
            values[5], values[6], values[7], values[8], Chronicle: false, Enhanced: false, Breakout: false);
        result.Validate();
        return result;
    }

    internal void Validate()
    {
        var values = Values();
        for (int i = 0; i < Fields.Length; i++)
        {
            var (label, min, max) = Fields[i];
            if (values[i] < min || values[i] > max)
                throw new ArgumentOutOfRangeException(label, $"{label}需为 {min}–{max} 的整数。");
        }
    }
}


// 位置与原生版的紧凑参数区一致。这些是既有分档的值，分档阈值仍由原规则确定。
internal sealed record AllianceTuning(
    int EscapeUnder85 = 40, int EscapeUnder90 = 55, int EscapeUnder95 = 70,
    int EscapeUnder100 = 85, int EscapeAtLeast100 = 90,
    int FollowSpouseOrOath = 90, int FollowFamily = 80, int FollowMutual = 70, int FollowOneWay = 40,
    int WeightRuler = 6, int WeightArrived = 3, int WeightStrong = 8, int WeightWeak = 4,
    int TroopsUnder70 = 60, int TroopsUnder80 = 80, int TroopsUnder90 = 100,
    int TroopsUnder100 = 140, int TroopsUnder110 = 180, int TroopsAtLeast110 = 200)
{
    internal const int Count = 19;

    internal int[] Values() =>
    [
        EscapeUnder85, EscapeUnder90, EscapeUnder95, EscapeUnder100, EscapeAtLeast100,
        FollowSpouseOrOath, FollowFamily, FollowMutual, FollowOneWay,
        WeightRuler, WeightArrived, WeightStrong, WeightWeak,
        TroopsUnder70, TroopsUnder80, TroopsUnder90, TroopsUnder100, TroopsUnder110, TroopsAtLeast110
    ];

    internal static (int Minimum, int Maximum) Range(int index) =>
        index < 9 ? (0, 100) : index < 13 ? (2, 20) : (0, 200);

    internal void Validate()
    {
        var values = Values();
        for (int i = 0; i < values.Length; i++)
        {
            var (min, max) = Range(i);
            if (values[i] < min || values[i] > max)
                throw new ArgumentOutOfRangeException(nameof(AllianceTuning), $"归途分档值需为 {min}–{max} 的整数。");
        }
    }

    internal static AllianceTuning FromValues(ReadOnlySpan<int> values)
    {
        if (values.Length != Count) throw new ArgumentException("归途分档设置数量有误。", nameof(values));
        var settings = new AllianceTuning(values[0], values[1], values[2], values[3], values[4], values[5],
            values[6], values[7], values[8], values[9], values[10], values[11], values[12], values[13],
            values[14], values[15], values[16], values[17], values[18]);
        settings.Validate();
        return settings;
    }
}
