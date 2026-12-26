namespace LiKanhaiTools;

internal static class QuizMasteryLibrary
{
    private const string Homecoming = "看海工具 2.7/2.8 · 败军归途高级设置与结算";
    private const string BattleTraits = "看海工具 2.7/2.8 · 新战斗个性模板及 BattleTraitRules.c";
    private const string TacticFields = "战法效果量与期间修正 · 属性与状态基准期间";
    private const string Movement = "V1.3 地形基础移动成本核验 · 共享地形字段";
    private const int MaximumOtherCities = 45;
    private const string Policy = "曲海 2.7/2.8 共享施政表 · E13/E14/E32/E37/E42";

    public static IReadOnlyList<QuizMasteryOperation> Arithmetic { get; } =
    [
        Op("add", "求和", "甲,乙", 2, x => checked(x[0] + x[1])),
        Op("sub", "相减", "甲,乙", 2, x => checked(x[0] - x[1])),
        Op("mul", "相乘", "甲,乙", 2, x => checked(x[0] * x[1])),
        Op("floor_div", "整除向下取整", "非负分子,正分母", 2, x => x[0] >= 0 && x[1] > 0 ? x[0] / x[1] : null),
        Op("ceil_div", "整除向上取整", "非负分子,正分母", 2, CeilRatio),
        Op("min", "取较小值", "甲,乙", 2, x => Math.Min(x[0], x[1])),
        Op("max", "取较大值", "甲,乙", 2, x => Math.Max(x[0], x[1])),
        Op("at_least", "达标判定", "数值,下限；是为1，否为0", 2, x => x[0] >= x[1] ? 1 : 0),
        Op("if_else", "分支选择", "判定0或1,满足时,不满足时", 3, x => x[0] switch { 0 => x[2], 1 => x[1], _ => null }),
    ];

    public static IReadOnlyList<QuizFactTable> Tables(string version)
    {
        var tables = new List<QuizFactTable>
        {
            Table("M1", version, "归途", "败军归途已启用", Homecoming,
                [Fact("K1", "默认人数上限百分比", 60), Fact("K2", "默认基础士兵", 500),
                 Fact("K3", "默认基础伤兵", 1000), Fact("K4", "普通城权重乘2", 2),
                 Fact("K5", "旧部城权重乘2", 3), Fact("K6", "亲爱在职城权重乘2", 4),
                 Fact("K7", "亲爱君主城权重乘2", 6), Fact("K8", "至亲城权重乘2", 8), Fact("K9", "两名候选人数", 2), Fact("K10", "未入仕实收士兵", 0)],
                [Op("hero_score", "名将评分百分位", "基础五维，内部排序；最高×50＋次高×30＋五维和×4（80分写8000）", 5, Score, "eligibility"),
                 Op("escape", "新俘突围百分比", "名将评分百分位；已达门槛、电脑胜方看押：8500/9000/9500/10000处升至55/70/85/90，以下40", 1,
                     x => x[0] is >= 0 and <= 15000 ? x[0] switch { < 8500 => 40, < 9000 => 55, < 9500 => 70, < 10000 => 85, _ => 90 } : null, "eligibility"),
                 Op("quota", "抽选名额", "旧势力在职数含君主,百分比；向下取整，实际合格池另限", 2,
                     x => x[0] >= 0 && Percent(x[1]) ? (int)((long)x[0] * x[1] / 100) : null, "limit"),
                 Op("carry", "本次实收兵或伤兵", "基础统率,对应基础兵种数量,对应城市余量；统率70/80/90/100/110跳至80/100/140/180/200%，更低60%，先取整再按容量限", 3,
                     Carry, "reinforce"),
                 Op("city_weight", "单城最高关系权重", "两个可用权重×2；同城只取最高，不相加", 2,
                     x => x.All(IsCityWeight) ? Math.Max(x[0], x[1]) : null, "relation"),
                 Op("city_chance_bp", "抽城概率基点", "单城权重×2,所有合格城总权重×2；未触发旧部追随时的权重抽签条件概率，向下取整到基点", 2,
                     x => IsCityWeightTotal(x[0], x[1]) ? (int)((long)x[0] * 10000 / x[1]) : null, "probability"),
                 Op("later_pick_bp", "一席时后序者入选的联合概率基点", "先序者突围百分比,后序者突围百分比；题设独立，先失败且后成功", 2,
                     x => Percent(x[0]) && Percent(x[1]) ? (100 - x[0]) * x[1] : null, "quota_probability"),
                 Op("weighted_entry_bp", "最终入指定城的联合概率基点", "已入选概率基点,目标城权重×2,合格城总权重×2；未触发追随，按权重缩放后向下取整", 3,
                     x => x[0] is >= 0 and <= 10000 && IsCityWeightTotal(x[1], x[2]) ? (int)((long)x[0] * x[1] / x[2]) : null, "probability")]),
            Table("M2", version, "个性", "应用最新战斗个性模板", BattleTraits,
                [Fact("K1", "每点士气折合兵损", 50), Fact("K2", "单次兑换士气上限", 8),
                 Fact("K3", "同旬受击层数上限", 4), Fact("K4", "击破增伤层数上限", 10)],
                [Op("segment", "限制后的单段兵损", "出征兵力,本段原始兵损,比例；下限1，使用出征兵力而非当前兵力", 3,
                     x => x[0] > 0 && x[1] >= 0 && PositivePercent(x[2]) ? Math.Min(x[1], Math.Max(1, (int)((long)x[0] * x[2] / 100))) : null, "cap"),
                 Op("transfer", "可转移兵损", "待转移战法兵损,百分比,已选承接队剩余容量；扣掉本值后才是本队待结算损失", 3,
                     x => x[0] >= 0 && PositivePercent(x[1]) && x[2] >= 0 ? Math.Min(x[2], (int)((long)x[0] * x[1] / 100)) : null, "redirect"),
                 Op("morale_points", "实际可兑换士气点", "待结算兵损,兑换百分比,题设允许实扣士气；每50兵一分，最多8点", 3,
                     x => x[0] >= 0 && PositivePercent(x[1]) && x[2] >= 0 ? Math.Min(x[2], Math.Min(8, (int)((long)x[0] * x[1] / 5000))) : null, "morale"),
                 Op("loss_after_morale", "兑换后的实际兵损", "待结算兵损,实际扣掉士气点,当前目标兵力；按实扣减兵损，并以目标现存兵力为上限", 3,
                     x => x[0] >= 0 && x[1] is >= 0 and <= 8 && x[2] >= 0 && x[0] >= x[1] * 50
                         ? Math.Min(x[2], x[0] - x[1] * 50) : null, "morale"),
                 Op("reflect", "反弹兵损", "本队实际兵损,比例；实损向下取整计算，反弹不再触发", 2,
                     x => x[0] >= 0 && PositivePercent(x[1]) ? (int)((long)x[0] * x[1] / 100) : null, "reflect"),
                 Op("hit_bonus", "同旬攻军加成百分比", "同旬损兵发动次数,每层比例；同一战法多段只记一次，至多4层", 2,
                     x => x[0] >= 0 && PositivePercent(x[1]) ? Math.Min(x[0], 4) * x[1] : null, "stack"),
                 Op("kill_bonus", "势力击破增伤百分比", "出征后击破数,每层比例；至多10层", 2,
                     x => x[0] >= 0 && PositivePercent(x[1]) ? Math.Min(x[0], 10) * x[1] : null, "victory"),
                 Op("low_bonus", "低兵增伤百分比", "出征兵力,当前兵力,每少一成倍率；至多8档", 3,
                     x => x[0] > 0 && x[1] >= 0 && PositivePercent(x[2]) ? (int)Math.Min(8, Math.Max(0L, (long)x[0] - x[1]) * 10 / x[0]) * x[2] : null, "low"),
                 Op("stamina_chance", "普攻扣体力概率百分比", "个性参数；1–99固定50%，长码末两位00为必定", 1,
                     x => x[0] is >= 1 and <= 9999 ? x[0] < 100 ? 50 : x[0] % 100 == 0 ? 100 : x[0] % 100 : null, "stamina"),
                 Op("stamina_cost", "命中时实扣体力", "个性参数,攻击主将武力,防守主将武力,剩余体力；差15/30调1/2，至少保留1", 4,
                     StaminaCost, "stamina")]),
            Table("M3", version, "战法", "战法编辑的基准期间；时间窗为题设", TacticFields,
                [Fact("K1", "每个基准日的期间参数", 4), Fact("K2", "武穆军魂示例期间参数", 24),
                 Fact("K3", "投鞭断流示例期间参数", 28), Fact("K4", "定鼎创夏示例期间参数", 60),
                 Fact("K5", "武穆军魂槽1效果类型", 6), Fact("K6", "投鞭断流槽1效果类型", 2),
                 Fact("K7", "定鼎创夏槽1效果类型", 8), Fact("K8", "投鞭断流槽2效果类型", 15),
                 Fact("K9", "投鞭断流槽2效果参数", 10), Fact("K10", "题设观察起始日", 0)],
                [Op("duration", "解码基准期间", "效果类型号,期间字节；2–14/17/21–23右移两位，其他类型无期间计0", 2,
                     x => x[0] is >= 1 and <= 23 && x[1] is >= 0 and <= 255
                         ? x[0] is >= 2 and <= 14 or 17 or 21 or 22 or 23 ? x[1] / 4 : 0 : null, "duration"),
                 Op("tail_days", "进入窗口后所余期间", "基准持续日数,已经消耗的日数；可表示延后才开始观察的残余窗口", 2,
                     x => x[0] >= 0 && x[1] >= 0 ? Math.Max(0, x[0] - x[1]) : null, "schedule"),
                 Op("overlap", "半开区间共同覆盖天数", "甲开始日,甲长度,乙开始日,乙长度；题设活动窗[start,start+len)", 4,
                     x => x.All(value => value >= 0) ? OverlapDays(x) : null, "schedule"),
                 Op("union", "两半开区间总覆盖天数", "甲开始日,甲长度,乙开始日,乙长度；重叠只计一次", 4,
                     x => x.All(value => value >= 0) ? checked((int)((long)x[1] + x[3] - OverlapDays(x))) : null, "schedule")]),
            Table("M4", version, "地图", "只按基础地形权重作题设规划，不代表实战行军", Movement,
                [Fact("K1", "平地基础权重", 225), Fact("K2", "干道基础权重", 150),
                 Fact("K3", "低山基础权重", 420), Fact("K4", "中山基础权重", 500), Fact("K5", "高山基础权重", 750),
                 Fact("K6", "山路基础权重", 350), Fact("K7", "大河基础权重", 525), Fact("K8", "河川基础权重", 450)],
                [Op("terrain_weight", "该路段累计基础权重", "上表正权重,地形格数；不判定通行性，题设选可通行路线", 2,
                     x => x[0] is 150 or 225 or 350 or 420 or 450 or 500 or 525 or 750 && x[1] >= 0 ? checked(x[0] * x[1]) : null, "weight"),
                 Op("route_batches", "按题设权重预算所需批次", "非负路线总权重,每批预算；题设无逐格截断，向上取整", 2,
                     CeilRatio, "budget"),
                 Op("route_limit", "剩余预算可多含几格", "总权重预算,已用权重,追加地形单格权重；超预算的方案用0作下界", 3,
                     x => x[0] >= 0 && x[1] >= 0 && x[2] > 0 ? Math.Max(0, x[0]-x[1]) / x[2] : null, "budget")]),
        };
        tables.Add(Table("M5", version, "政策", "施政效果等级与原始记录值", Policy,
                [Fact("K1", "土木工法效果编号", 13), Fact("K2", "舟车创制效果编号", 14),
                 Fact("K3", "瓮城筑法效果编号", 32), Fact("K4", "王政律令效果编号", 37), Fact("K5", "一夜良城效果编号", 42),
                 Fact("K6", "土木工法政策编号", 13), Fact("K7", "巧同造化政策编号", 16), Fact("K8", "文事武备政策编号", 47),
                 Fact("K9", "舟车创制政策编号", 14), Fact("K10", "舳舻竞发政策编号", 56),
                 Fact("K11", "瓮城筑法政策编号", 32), Fact("K12", "金城汤池政策编号", 35), Fact("K13", "经世济民政策编号", 49),
                 Fact("K14", "王政律令政策编号", 37), Fact("K15", "发政施仁政策编号", 43), Fact("K16", "铁鹰执锐政策编号", 55),
                 Fact("K17", "一夜良城政策编号", 42), Fact("K18", "接袂成帷政策编号", 44), Fact("K19", "先从隗始政策编号", 50), Fact("K20", "零级基准", 0)],
                [Op("policy_share", "单项政策有效等级贡献", "效果编号,政策编号,该政策等级；政策包含该效果才贡献，否则为0", 3,
                     x => PolicyRows.ContainsKey(x[0]) && PolicyEffects.TryGetValue(x[1], out var effects) && x[2] is >= 0 and <= 10
                         ? effects.Contains(x[0]) ? x[2] : 0 : null, "membership"),
                 Op("policy_level", "同一效果累计等级", "该效果的三项等级贡献；每项0–10，合计封顶10", 3,
                     x => x.All(value => value is >= 0 and <= 10) ? Math.Min(10, x.Sum()) : null, "stack"),
                 Op("policy_value", "当前等级原始效果值", "效果编号,累计等级；0级取0，E42的9级值低于8级", 2,
                     x => PolicyRows.TryGetValue(x[0], out var row) && x[1] is >= 0 and <= 10 ? row[x[1]] : null, "value"),
                 Op("policy_at_least", "达到记录目标的最小等级", "效果编号,原始效果值下限；遍历各级，若达不到返回-1", 2,
                     x => PolicyRows.TryGetValue(x[0], out var row) && x[1] >= 0 ? Array.FindIndex(row, value => value >= x[1]) : null, "inverse"),
                 Op("policy_at_least_from", "从当前等级起达到目标的最小级", "效果编号,当前累计等级,目标记录值；从当前级逐级检查，未满足返回-1", 3,
                     x => PolicyRows.TryGetValue(x[0], out var row) && x[1] is >= 0 and <= 10 && x[2] >= 0
                         ? Array.FindIndex(row, x[1], value => value >= x[2]) : null, "inverse")]));

        return tables;
    }

    private static readonly IReadOnlyDictionary<int, int[]> PolicyRows = new Dictionary<int, int[]>
    {
        [13] = [0,1,3,5,7,10,14,18,22,25,30],
        [14] = [0,1,3,5,7,10,14,18,22,25,30],
        [32] = [0,400,800,1200,1600,2000,2200,2400,2600,3000,3500],
        [37] = [0,1,3,5,7,10,14,18,22,25,30],
        [42] = [0,4,8,12,16,20,24,28,32,26,40],
    };

    private static readonly IReadOnlyDictionary<int, int[]> PolicyEffects = new Dictionary<int, int[]>
    {
        [13] = [13], [14] = [14], [16] = [24,20,13], [32] = [32], [35] = [32,21],
        [37] = [37], [42] = [42], [43] = [37,38], [44] = [39,42], [47] = [14,9,12,13,10,11],
        [49] = [28,29,30,31,32], [50] = [37,38,39,40,41,42], [55] = [6,37], [56] = [14,9],
    };

    public static string PolicyRecord(int effect) =>
        PolicyRows.TryGetValue(effect, out int[]? row) ? $"E{effect}零至十级记录={string.Join("/", row)}" : "";

    public static string PolicyValues => string.Join("；", PolicyRows.Select(row =>
        $"E{row.Key}:Lv0至10={string.Join("/", row.Value)}")) + "。政策效果归属：" +
        string.Join("；", PolicyEffects.Select(row => $"P{row.Key}:{string.Join("/", row.Value)}"));

    private static QuizFactTable Table(string id, string version, string category, string scope, string source,
        IReadOnlyList<QuizMasteryFact> facts, IReadOnlyList<QuizMasteryOperation> operations) =>
        new(id, version, category, scope, [], []) { Mastery = new(scope, source, facts, operations) };

    private static QuizMasteryFact Fact(string id, string name, int value) => new(id, name, value);
    private static QuizMasteryOperation Op(string id, string title, string args, int arity, Func<int[], int?> evaluate,
        string family = "") => new(id, title, args, arity, evaluate) { Family = family };
    private static bool Percent(int value) => value is >= 0 and <= 100;
    private static bool PositivePercent(int value) => value is >= 1 and <= 100;

    private static int? CeilRatio(int[] x) => x[0] >= 0 && x[1] > 0
        ? (int)(((long)x[0] + x[1] - 1) / x[1]) : null;

    private static bool IsCityWeight(int value) => value is 2 or 3 or 4 or 6 or 8;

    private static bool IsCityWeightTotal(int target, int total)
    {
        if (!IsCityWeight(target) || total < target) return false;
        int others = total - target;
        // The native pool has 46 slots. An odd sum needs at least one other city of weight 3.
        return others % 2 == 0 ? others <= MaximumOtherCities * 8 :
            others >= 3 && others <= (MaximumOtherCities - 1) * 8 + 3;
    }

    private static int OverlapDays(int[] x) =>
        (int)Math.Max(0, Math.Min((long)x[0] + x[1], (long)x[2] + x[3]) - Math.Max(x[0], x[2]));

    private static int? Score(int[] x)
    {
        if (x.Any(value => value is < 0 or > 150)) return null;
        Array.Sort(x);
        return x[4] * 50 + x[3] * 30 + x.Sum() * 4;
    }

    private static int? Carry(int[] x)
    {
        if (x[0] is < 0 or > 150 || x[1] is < 0 or > 300000 || x[2] < 0) return null;
        int rate = x[0] switch { < 70 => 60, < 80 => 80, < 90 => 100, < 100 => 140, < 110 => 180, _ => 200 };
        return Math.Min(x[2], x[1] * rate / 100);
    }

    private static int? StaminaCost(int[] x)
    {
        if (x[0] is < 1 or > 9999 || x[1] is < 0 or > 150 || x[2] is < 0 or > 150 || x[3] < 0) return null;
        int number = (x[0] < 100 ? x[0] : x[0] / 100) + Math.Clamp((x[1] - x[2]) / 15, -2, 2);
        return x[3] <= 1 ? 0 : Math.Min(x[3] - 1, Math.Max(1, number));
    }
}
