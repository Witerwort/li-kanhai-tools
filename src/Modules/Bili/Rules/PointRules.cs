namespace LiKanhaiTools;

internal sealed record Viewer(string Platform, string UserId, string Name)
{
    public bool Identified => Platform is "bili" or "douyin" &&
        (IsOpenLive || ulong.TryParse(UserId, out var id) && id > 0 && UserId == id.ToString()) &&
        Name.Length <= 512 && !Name.Contains('\0');

    public bool IsOpenLive => Platform == "bili" && OpenLiveId(UserId);

    public string Key => Identified ? Platform + "/" + UserId : throw new InvalidOperationException("无法核实水友账号。");
    public string Label => $"{(IsOpenLive ? "B站主播授权" : Platform == "bili" ? "B站" : "抖音")} · {Name}  ({UserId})";

    private static bool OpenLiveId(string userId)
    {
        if (userId.Length > 367 || !userId.StartsWith("open:", StringComparison.Ordinal)) return false;
        int separator = userId.IndexOf(':', 5);
        if (separator < 0) return false;
        string app = userId[5..separator];
        if (!long.TryParse(app, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
            out long id) || id <= 0 || app != id.ToString(System.Globalization.CultureInfo.InvariantCulture)) return false;
        string encoded = userId[(separator + 1)..];
        if (encoded.Length is < 2 or > 342 || encoded.Length % 4 == 1 ||
            !encoded.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')) return false;
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";
        int last = alphabet.IndexOf(encoded[^1]);
        return (encoded.Length % 4) switch { 2 => last % 16 == 0, 3 => last % 4 == 0, _ => true };
    }

    public static bool IsNamed(string name) => !string.IsNullOrWhiteSpace(name) &&
        name.Trim() is not ("匿名用户" or "匿名");

    public bool HasVisibleName => IsNamed(Name) && (Platform != "bili" || !Name.Contains('*') && !Name.Contains('＊'));
}

internal sealed record PointRules
{
    public bool Enabled { get; init; }
    public int Troops { get; init; } = 10;
    public int Gold { get; init; } = 10;
    public int Food { get; init; } = 10;
    public int Gift { get; init; } = 1;
    public bool GiftEnabled { get; init; } = true;
    public bool ByValue { get; init; } = true;
    public int DouyinCoins { get; init; } = 10;
    public int DouyinAward { get; init; } = 1;
    public int BiliCoins { get; init; } = 10;
    public int BiliAward { get; init; } = 1;
    public int Soldiers { get; init; } = 1000;
    public int Award { get; init; } = 1;
    public int Slay { get; init; } = 10;

    public static bool ExplicitSlay(string evidence, long killer)
    {
        const string prefix = "status_9_changed_to_dead:";
        if (!evidence.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var fields = evidence[prefix.Length..].Split(';');
        return fields.Length is 3 or 4 && fields[1] == "duel_slain" &&
            fields[^1] == $"killer_officer={killer}" &&
            (fields.Length == 3 || fields[2].StartsWith("killer=", StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(fields[2][7..])) &&
            long.TryParse(fields[0], out long state) && state > 0 && fields[0] == state.ToString();
    }

    public static long SplitAmount(string value)
    {
        if (!long.TryParse(value.Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out long amount))
            throw new InvalidOperationException("副账号分得的积分请填写非负整数。");
        return amount;
    }

    public static int Number(string value)
    {
        if (!int.TryParse(value.Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out var amount) || amount > 1000000)
            throw new InvalidOperationException("分值请填写 0 至 1000000 的整数。");
        return amount;
    }

    public PointRules Validate()
    {
        foreach (int amount in new[] { Troops, Gold, Food, Gift, Soldiers, Award, Slay, DouyinCoins, DouyinAward, BiliCoins, BiliAward })
            Number(amount.ToString());
        if (Soldiers == 0) throw new InvalidOperationException("每档兵数必须大于 0。");
        if (DouyinCoins == 0 || BiliCoins == 0) throw new InvalidOperationException("兑换所需抖币和电池必须大于 0。");
        return this;
    }

    // Bilibili reports hundredths of one battery. Keep the remainder in the original
    // platform unit across restarts, ratio changes, and temporary per-item pricing.
    public (long Credit, long Left) ConvertGift(string platform, long total, int count, long added,
        bool cumulative, long previous)
    {
        if (!GiftEnabled) return (0, previous);
        if (!ByValue) return (added * Gift, previous);
        long unit = platform == "bili" ? BiliCoins * 100L : DouyinCoins;
        long award = platform == "bili" ? BiliAward : DouyinAward;
        if (award == 0 || total is <= 0 or > 1000000000000 || cumulative && total % count != 0)
            return (0, previous);
        long delta = cumulative ? total / count * added : total;
        long value = checked(previous + delta);
        return (checked(value / unit * award), value % unit);
    }

    public int Cost(string resource) => !Enabled ? 0 : resource switch
    {
        "troops" => Troops, "gold" => Gold, "food" => Food,
        _ => throw new InvalidOperationException("资源类型无效。")
    };
}
