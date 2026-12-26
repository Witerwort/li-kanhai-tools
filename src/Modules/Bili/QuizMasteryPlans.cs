namespace LiKanhaiTools;

internal sealed record QuizMasteryVariable(string Label, int Min, int Max, int[]? Allowed = null)
{
    public bool Accepts(int value) => value >= Min && value <= Max && (Allowed is null || Allowed.Contains(value));
}
internal sealed record QuizMasteryPlan(string Id, string Goal, string Context, QuizMasteryVariable[] Variables,
    (string Operation, string[] Args)[] Steps);

internal static class QuizMasteryPlans
{
    // Each plan fixes only game-mechanic dependencies. The question author picks a situation,
    // all variable values, the wording, the progressive hints and the explanation.
    public static IReadOnlyList<QuizMasteryPlan> For(string table) => table switch
    {
        "M1" =>
        [
            new("city_three", "求甲城抽中的条件概率（基点）", "三座城均合格；未触发追随。关系权重按表列数值乘二表示。",
                [Weight("甲城第一关系权重"), Weight("甲城第二关系权重"), Weight("乙城第一关系权重"),
                 Weight("乙城第二关系权重"), Weight("丙城第一关系权重"), Weight("丙城第二关系权重")],
                [Step("city_weight","p1","p2"), Step("city_weight","p3","p4"), Step("city_weight","p5","p6"),
                 Step("add","s1","s2"), Step("add","s4","s3"), Step("city_chance_bp","s1","s5")]),
            new("city_change", "求变动后甲城抽中概率减去变动前的差（基点，带符号）",
                "只有甲、乙两座合格城；未触发追随；乙城关系保持。",
                [Weight("甲城原关系一权重"), Weight("甲城原关系二权重"), Weight("甲城新关系一权重"),
                 Weight("甲城新关系二权重"), Weight("乙城关系一权重"), Weight("乙城关系二权重")],
                [Step("city_weight","p1","p2"), Step("city_weight","p3","p4"), Step("city_weight","p5","p6"),
                 Step("add","s1","s3"), Step("add","s2","s3"), Step("city_chance_bp","s1","s4"),
                 Step("city_chance_bp","s2","s5"), Step("sub","s7","s6")]),
            new("escape_city_chain", "求乙最终成功投效目标城的联合概率（基点，最后一步向下取整）",
                "甲乙均为电脑胜方看押的新俘且满足除评分外条件；评分门槛75。仅一席，甲成功会占满；必须甲失败且乙成功，乙才入选抽城。两人突围独立且未触发追随。",
                [V("甲基础统率",75,118), V("甲基础武力",75,118), V("甲基础智力",75,118), V("甲基础政治",75,118), V("甲基础魅力",75,118),
                 V("乙基础统率",75,118), V("乙基础武力",75,118), V("乙基础智力",75,118), V("乙基础政治",75,118), V("乙基础魅力",75,118),
                 Weight("乙目标城最高权重乘二"), Weight("乙另一个合格城最高权重乘二")],
                [Step("hero_score","p1","p2","p3","p4","p5"), Step("hero_score","p6","p7","p8","p9","p10"),
                 Step("escape","s1"), Step("escape","s2"), Step("later_pick_bp","s3","s4"), Step("add","p11","p12"),
                 Step("weighted_entry_bp","s5","p11","s6")]),
            new("second_recruit", "求两人按名额实际加入同一城的总实收士兵数",
                "甲乙已合格且依次抽中，若名额不足按甲优先。至少够一名；只问士兵，不计伤兵。",
                [V("原势力在职人数含君主",4,20), V("抽选名额百分比",25,75), V("甲基础统率",62,120),
                 V("乙基础统率",65,125), V("城内剩余士兵容量",300,2600)],
                [Step("quota","p1","p2"), Step("carry","p3","K2","p5"), Step("sub","p5","s2"),
                 Step("carry","p4","K2","s3"), Step("at_least","s1","K9"),
                 Step("if_else","s5","s4","K10"), Step("add","s2","s6")]),
        ],
        "M2" =>
        [
            new("rebound", "求防守方反弹兵数", "一段普攻；攻方把守方部分兵损兑成守方士气损失；守方限制单段兵损并反弹。攻方余兵充足。",
                [V("守军出征兵力",1000,30000), V("原始兵损",180,9000), V("限伤百分比",3,50),
                 V("兑换百分比",15,90), V("允许实扣士气上限",1,8), V("反弹百分比",5,80), V("当前守军兵力",200,30000)],
                [Step("segment","p1","p2","p3"), Step("min","s1","p7"), Step("morale_points","s2","p4","p5"),
                 Step("loss_after_morale","s2","s3","p7"), Step("reflect","s4","p6")]),
            new("redirect_saving", "求换成新承接队后守军少损失多少兵（旧损失减新损失，带符号）",
                "同一战法段仅承接容量变化；转移伤害全部兑现。旧队方案和新队方案实际兑换的士气点数必须不同，输入前按上限和取整验算。守军兵力按题设。",
                [V("原始战法兵损",250,10000), V("可转移百分比",10,90), V("旧队承接容量",30,9990),
                 V("新队承接容量",30,9990), V("兑换百分比",10,90), V("允许实扣士气上限",1,8), V("当前守军兵力",200,30000)],
                [Step("min","p1","p7"), Step("transfer","s1","p2","p3"), Step("sub","s1","s2"), Step("morale_points","s3","p5","p6"),
                 Step("loss_after_morale","s3","s4","p7"), Step("transfer","s1","p2","p4"),
                 Step("sub","s1","s6"), Step("morale_points","s7","p5","p6"), Step("loss_after_morale","s7","s8","p7"),
                 Step("sub","s5","s9")]),
            new("two_rebounds", "求两次独立普攻累计反弹给攻击者的兵数",
                "两次之间没有补兵或其他触发。攻击者余兵充足，未溃败；题设给两次可实际扣的士气上限。",
                [V("守军出征兵力",1000,30000), V("初始守军兵力",1000,30000), V("首段原始兵损",180,9000),
                 V("再击原始兵损",180,9000), V("限伤百分比",3,50), V("兑换百分比",10,90),
                 V("首击实扣士气上限",1,8), V("再击实扣士气上限",1,8), V("反弹百分比",5,80)],
                [Step("segment","p1","p3","p5"), Step("min","s1","p2"), Step("morale_points","s2","p6","p7"),
                 Step("loss_after_morale","s2","s3","p2"), Step("reflect","s4","p9"), Step("sub","p2","s4"),
                 Step("segment","p1","p4","p5"), Step("min","s7","s6"), Step("morale_points","s8","p6","p8"),
                 Step("loss_after_morale","s8","s9","s6"), Step("reflect","s10","p9"), Step("add","s5","s11")]),
        ],
        "M3" =>
        [
            new("overlap_delay", "求旧方案与新方案共同覆盖日数之差（旧减新）",
                "甲为武穆军魂槽1，乙为定鼎创夏槽1。观察日统一从0起，甲两方案已消耗不同天数；乙在所列日开始。",
                [V("旧甲已消耗日数",0,5), V("新甲已消耗日数",0,5), V("乙效果开始日",0,5)],
                [Step("duration","K5","K2"), Step("duration","K7","K4"), Step("tail_days","s1","p1"),
                 Step("tail_days","s1","p2"), Step("overlap","K10","s3","p3","s2"), Step("overlap","K10","s4","p3","s2"),
                 Step("sub","s5","s6")]),
            new("coverage_arrival", "求观察日起两种剩余效果的总共同覆盖外天数（两窗并集减交集）",
                "甲为定鼎创夏槽1，乙为投鞭断流槽1。从第0日计甲剩余期，乙按题设延后开始，两窗须部分交错。",
                [V("甲此前已生效日数",2,12), V("乙效果开始日",1,8)],
                [Step("duration","K7","K4"), Step("duration","K6","K3"), Step("tail_days","s1","p1"),
                 Step("union","K10","s3","p2","s2"), Step("overlap","K10","s3","p2","s2"), Step("sub","s4","s5")]),
        ],
        "M4" =>
        [
            new("route_dispatch_gap", "求甲路线所需预算批次减乙路线所需批次（带符号）",
                "两条题设路线分别混合低山与山路、干道与中山。仅比较累计基础权重。",
                [V("甲低山格数",1,18), V("甲山路格数",1,20), V("乙干道格数",1,30), V("乙中山格数",1,15),
                 V("每批权重预算",100,2600)],
                [Step("terrain_weight","K3","p1"), Step("terrain_weight","K6","p2"), Step("terrain_weight","K2","p3"),
                 Step("terrain_weight","K4","p4"), Step("add","s1","s2"), Step("add","s3","s4"),
                 Step("route_batches","s5","p5"), Step("route_batches","s6","p5"), Step("sub","s7","s8")]),
            new("route_reserve_boundary", "求保留最低紧急余量后，原批次数不变最多还能加几格中山",
                "题设必须能支持原路及绕行任一方案，两路线均共用同一平地段。原路干道和低山，绕路山路和高山。先按较重路线留紧急储备，再用整批预算反推安全冗余。",
                [V("原路独有干道格数",1,24), V("原路独有低山格数",1,16), V("绕路独有山路格数",1,20),
                 V("绕路独有高山格数",1,13), V("共用平地格数",1,20), V("每批权重预算",700,2600), V("紧急储备权重下限",150,950)],
                [Step("terrain_weight","K2","p1"), Step("terrain_weight","K3","p2"), Step("terrain_weight","K6","p3"),
                 Step("terrain_weight","K5","p4"), Step("terrain_weight","K1","p5"), Step("add","s1","s2"),
                 Step("add","s3","s4"), Step("max","s6","s7"), Step("add","s8","s5"), Step("add","s9","p7"),
                 Step("route_batches","s10","p6"), Step("mul","s11","p6"), Step("route_limit","s12","s10","K4")]),
            new("route_reserve", "求任选甲乙通道都不超预算时，最多可额外规划几格低山",
                "甲为干道与山路，乙为高山与平地。若任一路线的基本预算已耗尽，额外格数取零；只算题设权重。",
                [V("甲干道格数",1,24), V("甲山路格数",1,14), V("乙高山格数",1,12), V("乙平地格数",1,22),
                 V("总权重预算",1500,18000)],
                [Step("terrain_weight","K2","p1"), Step("terrain_weight","K6","p2"), Step("terrain_weight","K5","p3"),
                 Step("terrain_weight","K1","p4"), Step("add","s1","s2"), Step("add","s3","s4"),
                 Step("max","s5","s6"), Step("route_limit","p5","s7","K3")]),
        ],
        "M5" =>
        [
            new("level_needed", "求从未达标的现等级升到满足目标，最少还需几级",
                "只比较E42原始记录；三个政策均贡献E42；当前累计等级的记录值低于目标，目标可达到。",
                [V("一夜良城政策等级",0,10), V("接袂成帷政策等级",0,10), V("先从隗始政策等级",0,10),
                 V("目标原始记录值",9,40)],
                [Step("policy_share","K5","K17","p1"), Step("policy_share","K5","K18","p2"), Step("policy_share","K5","K19","p3"),
                 Step("policy_level","s1","s2","s3"), Step("policy_at_least_from","K5","s4","p4"), Step("sub","s5","s4"), Step("max","s6","K20")]),
            new("policy_swap", "求换成新组合后的瓮城筑法记录值减去旧组合（带符号）",
                "比较同一E32，旧组合瓮城筑法与金城汤池，新组合金城汤池与经世济民；三者都贡献E32，金城汤池等级相同。",
                [V("旧瓮城筑法等级",1,10), V("共同金城汤池等级",1,10), V("新经世济民等级",1,10)],
                [Step("policy_share","K3","K11","p1"), Step("policy_share","K3","K12","p2"), Step("policy_share","K3","K13","p3"),
                 Step("policy_level","s1","s2","K20"), Step("policy_level","s2","s3","K20"),
                 Step("policy_value","K3","s4"), Step("policy_value","K3","s5"), Step("sub","s7","s6")]),
        ],
        _ => []
    };

    public static IReadOnlyList<QuizMasteryPlan> PreferUnused(string table, IReadOnlyList<string>? recent)
    {
        var plans = For(table);
        if (recent is not { Count: > 0 }) return plans;
        var unused = plans.Where(plan => !recent.Contains(plan.Id, StringComparer.Ordinal)).ToArray();
        return unused.Length > 0 ? unused : plans;
    }

    private static QuizMasteryVariable Weight(string label) => new(label, 2, 8, [2,3,4,6,8]);
    private static QuizMasteryVariable V(string label, int min, int max) => new(label, min, max);
    private static (string, string[]) Step(string op, params string[] args) => (op, args);
}
