namespace LiKanhaiTools;

// 这些设置只用于实际攻城结算。试演有独立的流亡、改道及名额假设。
internal sealed record AllianceOptions(int StarScore = 80, int MinStaff = 8, int MinStars = 2,
    int BatchLimit = 5, int WeakPercent = 40, int MaxCities = 5, int MinGarrison = 3000,
    int Loyalty = 95, int TroopPercent = 150, bool Chronicle = true, bool Enhanced = true, bool Breakout = true,
    int MaxHops = 3, int QuotaPercent = 60, int Soldiers = 500, int Wounded = 1000)
{
    internal static readonly (string Label, int Min, int Max)[] HomeFields =
    [
        ("名将评分", 0, 150), ("城市距离", 1, 50), ("人数比例", 0, 100),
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

    internal AllianceOptions AsHomecoming() => Homecoming(HomeValues());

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
