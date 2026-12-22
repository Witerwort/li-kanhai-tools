namespace LiKanhaiTools;

[AttributeUsage(AttributeTargets.Property)]
internal sealed class KarmaRangeAttribute(string group, string title, int max, int min = 0) : Attribute
{
    public string Group => group;
    public string Title => title;
    public int Max => max;
    public int Min => min;
}

internal enum KarmaPreset { Easy, Medium, Hard, Custom }

internal sealed record KarmaSettings
{
    public bool Cooperate { get; set; } = true;
    public bool Defeat { get; set; } = true;
    public bool Assist { get; set; } = true;
    public bool Friends { get; set; } = true;
    public bool Reverse { get; set; } = true;
    public bool Replace { get; set; } = true;
    public bool Decay { get; set; } = true;
    public bool Full { get; set; } = true;
    public bool ReleaseDead { get; set; } = true;

    [KarmaRange("恩怨", "被击破", 30)] public int Loss { get; set; } = 14;
    [KarmaRange("恩怨", "被助攻", 30)] public int Assisted { get; set; } = 5;
    [KarmaRange("恩怨", "第二败额外", 20)] public int Second { get; set; } = 4;
    [KarmaRange("恩怨", "第三败起额外", 20)] public int Third { get; set; } = 6;
    [KarmaRange("交锋", "单挑落败", 50)] public int DuelLoss { get; set; } = 10;
    [KarmaRange("交锋", "被俘", 50)] public int Captured { get; set; } = 12;
    [KarmaRange("交锋", "再输单挑", 50)] public int DuelRepeat { get; set; } = 6;
    [KarmaRange("交锋", "再遭抓捕", 50)] public int CaptureRepeat { get; set; } = 10;
    [KarmaRange("交锋", "再次被助攻", 50)] public int AssistRepeat { get; set; } = 4;
    [KarmaRange("交锋", "围攻击破", 50)] public int Surrounded { get; set; } = 5;
    [KarmaRange("交锋", "首次互败", 50)] public int MutualLoss { get; set; } = 5;
    [KarmaRange("交锋", "复仇失败", 50)] public int FailedRevenge { get; set; } = 8;
    [KarmaRange("交锋", "搭档反目", 50)] public int Betrayal { get; set; } = 10;
    [KarmaRange("牵连", "亲友单挑落败", 50)] public int FriendDuel { get; set; } = 3;
    [KarmaRange("牵连", "亲友被俘", 50)] public int FriendCapture { get; set; } = 6;
    [KarmaRange("牵连", "亲友被杀", 50)] public int FriendKilled { get; set; } = 30;
    [KarmaRange("牵连", "战友被杀", 50)] public int PartnerKilled { get; set; } = 16;
    [KarmaRange("牵连", "失城", 50)] public int CityLost { get; set; } = 18;
    [KarmaRange("牵连", "灭国", 50)] public int Destroyed { get; set; } = 50;
    [KarmaRange("牵连", "部下自立", 50)] public int Independence { get; set; } = 30;
    [KarmaRange("牵连", "自立为帝", 50)] public int Emperor { get; set; } = 15;
    [KarmaRange("牵连", "投奔后记仇", 50)] public int Homecoming { get; set; } = 20;
    private int _hateAt = 45;
    [KarmaRange("恩怨", "产生厌恶", 100, 1)]
    public int HateAt
    {
        get => _hateAt;
        set { UnhateAt = Follow(_hateAt, value, UnhateAt); _hateAt = value; }
    }
    [KarmaRange("恩怨", "解除厌恶", 99)] public int UnhateAt { get; set; } = 44;
    [KarmaRange("复仇", "击破减仇", 50)] public int KillRelief { get; set; } = 20;
    [KarmaRange("复仇", "助攻减仇", 50)] public int AidRelief { get; set; } = 7;
    [KarmaRange("复仇", "好友代偿", 50)] public int FriendRelief { get; set; } = 3;
    [KarmaRange("复仇", "好友连带", 15)] public int Indirect { get; set; } = 1;
    [KarmaRange("复仇", "参战连带", 15)] public int Witness { get; set; } = 3;
    [KarmaRange("复仇", "战友连带", 15)] public int PartnerHate { get; set; } = 3;
    [KarmaRange("情义", "代友复仇", 15)] public int AvengeBond { get; set; } = 5;
    [KarmaRange("同袍", "连续配合", 15)] public int Consecutive { get; set; } = 2;
    [KarmaRange("同袍", "久别再战", 15)] public int Reunion { get; set; } = 3;
    [KarmaRange("同袍", "助友雪耻", 15)] public int HelpRevenge { get; set; } = 4;
    [KarmaRange("同袍", "同袍共患难", 15)] public int SharedDefeat { get; set; } = 3;
    [KarmaRange("同袍", "单挑代友", 15)] public int DuelAvenge { get; set; } = 4;
    [KarmaRange("同袍", "抓捕代友", 15)] public int CaptureAvenge { get; set; } = 6;
    [KarmaRange("协力", "同旬再战", 15)] public int RepeatDirect { get; set; } = 4;
    [KarmaRange("协力", "第五次配合", 15)] public int FifthDirect { get; set; } = 5;
    [KarmaRange("协力", "击破敌君", 15)] public int DefeatRuler { get; set; } = 6;
    [KarmaRange("协力", "同仇敌忾", 15)] public int CommonFoe { get; set; } = 6;
    [KarmaRange("协力", "昔日敌手", 15)] public int FormerRival { get; set; } = 5;
    [KarmaRange("君臣", "攻城论功", 15)] public int CityMerit { get; set; } = 6;
    [KarmaRange("君臣", "灭国论功", 15)] public int DestroyMerit { get; set; } = 12;
    [KarmaRange("君臣", "在野入仕", 15)] public int Recruit { get; set; } = 6;
    [KarmaRange("君臣", "升任太守", 15)] public int Promote { get; set; } = 5;
    [KarmaRange("情义", "直接配合", 30)] public int Direct { get; set; } = 9;
    [KarmaRange("情义", "同为助攻", 30)] public int Shared { get; set; } = 4;
    [KarmaRange("情义", "首次互助", 20)] public int Mutual { get; set; } = 10;
    [KarmaRange("情义", "复仇配合额外", 20)] public int Bonus { get; set; } = 3;
    private int _likeAt = 40;
    [KarmaRange("情义", "产生亲爱", 100, 1)]
    public int LikeAt
    {
        get => _likeAt;
        set { UnlikeAt = Follow(_likeAt, value, UnlikeAt); _likeAt = value; }
    }
    [KarmaRange("情义", "解除亲爱", 99)] public int UnlikeAt { get; set; } = 39;
    [KarmaRange("反转", "直接配合减仇", 30)] public int DirectPeace { get; set; } = 7;
    [KarmaRange("反转", "同为助攻减仇", 30)] public int SharedPeace { get; set; } = 2;
    [KarmaRange("反转", "击破旧友减情义", 30)] public int Break { get; set; } = 10;
    [KarmaRange("反转", "助攻旧友减情义", 30)] public int BreakAid { get; set; } = 3;
    [KarmaRange("名单", "亲爱动态上限", 8)] public int LikeLimit { get; set; } = 8;
    [KarmaRange("名单", "厌恶动态上限", 8)] public int HateLimit { get; set; } = 8;
    [KarmaRange("名单", "亲爱领先值", 50, 1)] public int LikeLead { get; set; } = 15;
    [KarmaRange("名单", "厌恶领先值", 50, 1)] public int HateLead { get; set; } = 10;
    [KarmaRange("名单", "亲爱建立保护月", 36)] public int LikeGuard { get; set; } = 6;
    [KarmaRange("名单", "厌恶建立保护月", 36)] public int HateGuard { get; set; } = 3;
    [KarmaRange("名单", "亲爱近期保护月", 12)] public int LikeRecent { get; set; } = 3;
    [KarmaRange("名单", "厌恶近期保护月", 12)] public int HateRecent { get; set; } = 2;
    [KarmaRange("消退", "第 7–12 月", 10)] public int Early { get; set; } = 0;
    [KarmaRange("消退", "第 13–24 月", 10)] public int Middle { get; set; } = 1;
    [KarmaRange("消退", "第 25 月起", 10)] public int Late { get; set; } = 2;

    public static readonly (System.Reflection.PropertyInfo Property, KarmaRangeAttribute Range)[] Fields =
        typeof(KarmaSettings).GetProperties().Where(p => p.PropertyType == typeof(int))
            .Select(p => (p, (KarmaRangeAttribute)p.GetCustomAttributes(typeof(KarmaRangeAttribute), false).Single())).ToArray();

    internal static readonly (System.Reflection.PropertyInfo Property, KarmaRangeAttribute Range)[] Events =
        Fields.Where(x => x.Range.Group is not ("名单" or "消退") &&
            x.Property.Name is not (nameof(HateAt) or nameof(UnhateAt) or nameof(LikeAt) or nameof(UnlikeAt))).ToArray();

    // 始终从中等原值取数，整数四舍五入。复仇页同时包含扣分和连带加分。
    internal static KarmaSettings Preset(KarmaPreset mode)
    {
        var values = new KarmaSettings();
        if (mode == KarmaPreset.Medium) return values;
        if (mode is not (KarmaPreset.Easy or KarmaPreset.Hard)) throw new ArgumentOutOfRangeException(nameof(mode));
        foreach (var (property, range) in Events)
        {
            bool deduction = property.Name is nameof(KillRelief) or nameof(AidRelief) or nameof(FriendRelief)
                or nameof(DirectPeace) or nameof(SharedPeace) or nameof(Break) or nameof(BreakAid);
            int scale = (mode == KarmaPreset.Easy) != deduction ? 13 : 7;
            int value = (int)property.GetValue(values)!;
            if (value > 0) property.SetValue(values, Math.Clamp((value * scale + 5) / 10, 1, range.Max));
        }
        return values;
    }

    internal KarmaPreset IdentifyPreset()
    {
        foreach (var mode in new[] { KarmaPreset.Medium, KarmaPreset.Easy, KarmaPreset.Hard })
        {
            var candidate = Preset(mode);
            if (Events.All(x => Equals(x.Property.GetValue(this), x.Property.GetValue(candidate)))) return mode;
        }
        return KarmaPreset.Custom;
    }

    // 未加载档案时的编辑只覆盖明确修改过的项目，保留档案内已有的自定义设置。
    internal KarmaSettings Merge(KarmaSettings changes, IReadOnlySet<string> edited)
    {
        var result = this with { };
        foreach (var property in typeof(KarmaSettings).GetProperties())
            if (edited.Contains(property.Name)) property.SetValue(result, property.GetValue(changes));
        result.Validate();
        return result;
    }

    // 仅当原解除值紧随建立值时联动。玩家主动留出的缓冲区保持不变。
    internal static int Follow(int before, int next, int release) =>
        release == before - 1 && next is >= 1 and <= 100 ? next - 1 : release;

    private static KarmaSettings Fall() => new()
    {
        KillRelief = 30, AidRelief = 10, FriendRelief = 5, DirectPeace = 10, SharedPeace = 3,
        Break = 15, BreakAid = 5
    };

    private static KarmaSettings Previous() => Fall() with
    {
        Loss = 12, Assisted = 4, DuelLoss = 8, Captured = 10, CityLost = 15, Destroyed = 35,
        Direct = 8, Shared = 3, Mutual = 8, CityMerit = 5, DestroyMerit = 10
    };

    public static KarmaSettings Legacy() => Previous() with
    {
        Loss = 15, Assisted = 5, Second = 5, Third = 10, Indirect = 3,
        Witness = 5, Direct = 10, Shared = 3, Mutual = 10, Bonus = 5, UnhateAt = 15, UnlikeAt = 20, Early = 1, Middle = 2, Late = 3
    };

    // 只按旧版实际保存的整套字段比较。缺整组的旧格式可补齐，缺个别字段不推断为推荐。
    internal bool WasRecommended(bool fallDefaults, bool hostilityDefaults, HashSet<string> stored)
    {
        bool bond = stored.Contains(nameof(CityMerit));
        bool hostility = stored.Contains(nameof(DuelLoss));
        bool balance = stored.Contains(nameof(PartnerHate));
        if ((hostilityDefaults || bond) && !hostility || hostility && !balance) return false;
        if (typeof(KarmaSettings).GetProperties().Any(p => p.PropertyType == typeof(bool) && !stored.Contains(p.Name)))
            return false;
        var sample = this with { };
        var previous = Previous();
        foreach (var (property, range) in Fields)
        {
            // 旧版归途固定为 20，进度不含这一项。缺少其他单项仍不迁移。
            if (property.Name == nameof(Homecoming) && !stored.Contains(property.Name)) continue;
            bool present = range.Group switch
            {
                "同袍" or "协力" or "君臣" => bond,
                "交锋" or "牵连" => hostility,
                _ when property.Name is nameof(PartnerHate) or nameof(AvengeBond) => balance,
                _ => true
            };
            if (present != stored.Contains(property.Name)) return false;
            if (!present) property.SetValue(sample, property.GetValue(previous));
        }
        // 已迁移至上版的档案若主动调回更早参数，视为个人设置。
        if (fallDefaults) return bond && sample == Fall();
        if (hostility) return sample == previous;
        var earlier = previous with { Early = 1, Middle = 2, Late = 3 };
        return balance ? sample == earlier : sample == Legacy() || sample == Compact();
    }

    private static KarmaSettings Compact() => Previous() with
    {
        Loss = 8, Assisted = 3, Second = 2, Third = 4, Direct = 6, Shared = 2, Mutual = 5,
        UnhateAt = 15, UnlikeAt = 20, Early = 1, Middle = 2, Late = 3
    };

    public void Validate()
    {
        foreach (var (property, range) in Fields)
        {
            int value = (int)property.GetValue(this)!;
            if (value < range.Min || value > range.Max)
                throw new ArgumentException($"{range.Title} 应为 {range.Min}–{range.Max} 的整数");
        }
        if (LikeAt <= UnlikeAt || HateAt <= UnhateAt)
            throw new ArgumentException("解除值必须小于相应建立值");
        if (Witness < Indirect) throw new ArgumentException("参战连带不得低于好友连带");
    }

    // 仅用于核对策划档位。普通交战隔离尚未验收，禁止接入任何属性写入。
    public static (int Attack, int Defense) Combat(int hate) => hate switch
    {
        < 15 => (0, 0), < 30 => (1, 0), < 45 => (2, 0), < 60 => (3, 0),
        < 80 => (4, -1), < 100 => (5, -2), _ => (6, -3)
    };
}
