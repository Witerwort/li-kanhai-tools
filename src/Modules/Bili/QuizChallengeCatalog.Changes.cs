namespace LiKanhaiTools;

internal static partial class QuizChallengeCatalog
{
    private static readonly Candidate[] TraitChanges =
    [
        new(6, "骁勇", ["old-ship", "own", "siege", "flat-30"]),
        new(8, "先登", ["old-ship", "own", "break", "flat-30"]),
        new(9, "机巧", ["own", "weapon", "siege", "break", "20-to-30"]),
        new(11, "破阵", ["old-ship", "ally", "siege", "flat-15"]),
        new(13, "陷阵", ["old-ship", "ally", "break", "flat-15"]),
        new(65, "守御", ["own", "own-all", "10-to-20", "site", "confusion"]),
        new(86, "护卫", ["near", "duel", "replace"]),
        new(87, "血路", ["near", "injury", "ally", "excludes-self"]),
        new(158, "心学", ["near", "damage", "old-25", "new-20", "duration"]),
        new(160, "天骄", ["own", "own-all", "old-ship", "10-to-15", "zoc"]),
        new(201, "英主", ["own", "old-ship", "damage", "old-25", "new-30", "siege immunity"]),
        new(207, "摧城", ["own", "weapon", "siege", "range", "tower"]),
        new(239, "缮甲", ["own", "damage", "old-25", "new-50", "shield"]),
        new(256, "淑范", ["added", "own", "near", "women", "occupy"]),
        new(257, "清白", ["added", "own", "shield", "new-50", "damage", "range"]),
        new(258, "怖慑", ["added", "own", "tiger", "morale", "chance"])
    ];

    private static void AddTraits(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, QuizFactBuilder? facts)
    {
        var available = TraitChanges.Where(item => version == "2.8" || !item.Tags.Contains("added")).ToArray();
        void Card(string id, string hint, string method, params Condition<Candidate>[] conditions) =>
            Add(cards, version, difficulty, "个性", "trait-" + id, "两版固定个性对照", hint, method, available,
                row => row.Name, row => $"武将 API · 个性 #{row.Id}，{version} 标准说明及 2.8 差异表", facts, conditions);
        if (difficulty == QuizDifficulty.Hard)
        {
            Card("friendly-siege", "三格友军型个性", "看的是攻城而非破城",
                Tag("2.8 三格效果面向己方部队", "ally"), Tag("增加攻城", "siege"));
            Card("all-stance", "不是针对特定兵器", "基础表的全能力幅度从两档变成三档",
                Tag("提高自部队全能力", "own-all"),
                Tag("2.8 说明把10%改为15%", "10-to-15"));
            Card("shield", "2.7 时三个减伤个性都是25%", "查看盾卫这一出战条件",
                Tag("2.7 说明减伤25%", "old-25"), Tag("要求盾卫出战", "shield"));
            Card("near", "从作用范围入手", "同时影响异常状态",
                Tag("与邻近部队有关", "near"), Tag("效果包含减伤", "damage"));
            return;
        }
        Condition<Candidate> Under35() => When<Candidate>("2.8 减伤比例低于35%", row =>
            row.Tags.Contains("new-20") || row.Tags.Contains("new-30"));
        Card("drop", "只比较说明中的减伤比例", "受益者是相邻部队",
            Tag("2.7 减伤25%", "old-25"), Under35(),
            When<Candidate>("2.7 说明未列舰船或兵器例外", row => !row.Tags.Contains("old-ship")));
        Card("lead", "先比较同为25%减伤的三条旧记录", "免包围条件保留舰船与兵器例外",
            Tag("2.7 减伤25%", "old-25"), Tag("2.7 说明含有排除舰船和兵器的条件", "old-ship"), Under35());
        Card("weapon", "从攻城攻坚个性中筛选", "同时改变守军与耐久两个方向",
            Tag("2.8 效果涉及自部队", "own"), Tag("2.7 以自部队使用兵器为条件", "weapon"),
            When<Candidate>("2.8 不含扩大射程的效果", row => !row.Tags.Contains("range")));
        Card("support", "对比破阵、陷阵的友军效果", "守军和耐久是不同列",
            Tag("2.7 说明含有排除舰船和兵器的条件", "old-ship"), Tag("2.8 三格效果面向己方部队", "ally"),
            When<Candidate>("2.8 提升破城而不提升攻城", row => row.Tags.Contains("break") && !row.Tags.Contains("siege")),
            Tag("加成幅度保持15%", "flat-15"));
        Card("guard", "看看府上停驻的个性", "异常免疫只针对特定状态",
            Tag("2.8 效果涉及自部队", "own"), Tag("提高自部队全能力", "own-all"),
            When<Candidate>("不包含无视敌军控制区", row => !row.Tags.Contains("zoc")));
        if (version == "2.8")
        {
            Card("shield-range", "区分两条盾卫减伤记录与井阑射程", "盾卫减伤效果的比例相同",
                Tag("要求盾卫出战", "shield"), Tag("减伤50%", "new-50"), Tag("还会扩大射程", "range"),
                Tag("2.8 新增", "added"));
            Card("tiger", "三项2.8新增个性之一", "比较攻防加成与攻击触发",
                Tag("2.8 新增", "added"),
                When<Candidate>("2.8 说明要求使用特定阵型", row =>
                    row.Tags.Contains("tower") || row.Tags.Contains("shield") || row.Tags.Contains("tiger")),
                When<Candidate>("说明未列受到伤害减少的效果", row => !row.Tags.Contains("damage")));
        }
    }

    private static readonly Candidate[] TacticChanges =
    [
        new(5, "火矢", ["old-int", "new-cmd", "offense", "city", "fire"]),
        new(7, "激励", ["old-war", "new-cmd", "defense", "friendly-morale", "unit-attack"]),
        new(8, "铁壁", ["old-war", "new-cmd", "defense", "friendly-defense"]),
        new(9, "阵鼓", ["old-war", "new-cmd", "defense", "city", "siege", "break"]),
        new(26, "箭雨", ["old-war", "new-cmd", "offense", "enemy-defense", "area"]),
        new(33, "天阵御守", ["old-war", "new-cmd", "defense", "friendly-morale", "friendly-defense", "area"]),
        new(34, "长恨倾国", ["old-int", "new-charm", "strategy", "all-ailments", "enemy-morale"]),
        new(35, "谪仙诗想", ["old-war", "new-charm", "support", "friendly-morale", "area", "morale-less"]),
        new(38, "死志固守", ["old-war", "new-cmd", "defense", "friendly-defense", "enemy-morale", "morale-less"]),
        new(40, "尊王攘夷", ["old-int", "new-politics", "support", "friendly-morale", "heal", "both-less", "morale-less"]),
        new(44, "龙德开皇", ["old-int", "new-politics", "offense", "friendly-defense", "enemy-move"]),
        new(47, "韬光养晦", ["old-int", "new-politics", "support", "friendly-defense", "duration-less"]),
        new(58, "礼乐衣冠", ["old-int", "new-charm", "all-friendly-stats", "area", "enemy-morale"]),
        new(181, "车猿戡夷", ["added", "new-cmd", "defense", "friendly-defense", "enemy-move"]),
        new(182, "靖边兴辽", ["added", "new-politics", "dispel", "all-friendly-stats"]),
        new(183, "破胡安朔", ["added", "new-cmd"])
    ];

    private static void AddTactics(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, QuizFactBuilder? facts)
    {
        var available = TacticChanges.Where(item => version == "2.8" || !item.Tags.Contains("added")).ToArray();
        void Card(string id, string hint, string method, params Condition<Candidate>[] conditions) =>
            Add(cards, version, difficulty, "战法", "tactic-" + id, "两版战法对照", hint, method, available,
                row => row.Name, row => $"武将 API · 战法 #{row.Id}，{version} 表及 2.8 差异表", facts, conditions);
        if (difficulty == QuizDifficulty.Hard)
        {
            Card("twinned", "同时看攻城和破城", "是对我方提供加成的防御战法",
                Tag("2.8 依存统率", "new-cmd"), Tag("同时提升攻城与破城", "siege"), Tag("可指定据点", "city"));
            Card("charisma", "同样改依存魅力的有不止一项", "有降低敌方士气的效果",
                Tag("2.8 依存魅力", "new-charm"), Tag("附加全状态异常", "all-ailments"));
            Card("def-move", "比较增益和敌军减益的方向", "2.8 改依存政治",
                Tag("2.8 依存政治", "new-politics"), Tag("降低敌方机动", "enemy-move"));
            Card("morale-less", "不是所有士气数值改动都作用于我方", "关注2.8参照的属性",
                Tag("2.8 士气效果量调低", "morale-less"), Tag("2.8 依存统率", "new-cmd"));
            return;
        }
        Card("healing", "先查从智力改为政治的战法", "两个效果都在2.8重新定量",
            Tag("2.7 依存智力", "old-int"), Tag("2.8 依存政治", "new-politics"),
            Tag("属于支援战法", "support"), Tag("有提升我方士气的效果", "friendly-morale"));
        Card("charisma-values", "从改参照魅力的战法中找", "受影响的是我方士气而非敌方士气",
            Tag("2.7 依存武力", "old-war"), Tag("2.8 依存魅力", "new-charm"),
            Tag("有提升我方士气的效果", "friendly-morale"), Tag("2.8 士气效果量调低", "morale-less"));
        Card("offense-fort", "攻城守军与耐久同时加成", "属于防御分类",
            Tag("2.7 依存武力", "old-war"), Tag("2.8 依存统率", "new-cmd"),
            Tag("允许指定据点", "city"), Tag("属于防御战法", "defense"));
        Card("endurance", "比较两版同类型战法对双方的影响", "2.8降低的是作用于敌军的士气量",
            Tag("2.7 依存武力", "old-war"), Tag("2.8 依存统率", "new-cmd"),
            Tag("提升我方防御", "friendly-defense"), Tag("降低敌方士气", "enemy-morale"));
        Card("duration", "改为参照政治的不只一个", "变化发生在防御增益的持续时间",
            Tag("2.7 依存智力", "old-int"), Tag("2.8 依存政治", "new-politics"),
            Tag("提升我方防御", "friendly-defense"),
            When<Candidate>("没有降低敌方机动的效果", row => !row.Tags.Contains("enemy-move")));
        Card("afflict", "区分智力改魅力的战法效果", "将异常状态与降低敌方士气一起看",
            Tag("2.7 依存智力", "old-int"), Tag("2.8 依存魅力", "new-charm"),
            Tag("降低敌方士气", "enemy-morale"),
            When<Candidate>("不提升我方全能力", row => !row.Tags.Contains("all-friendly-stats")));
        if (version == "2.8")
            Card("dispel", "对比新增三个专属战法", "清除异常不同于免疫异常",
                Tag("2.8 新增", "added"), Tag("依存政治", "new-politics"), Tag("提升我方全能力", "all-friendly-stats"));
    }

    private static readonly Candidate[] Updates =
    [
        new(23, "2.3", ["new-story", "danxin", "split-damage", "lvshang", "policy"]),
        new(24, "2.4", ["new-story", "multi", "dian-shu", "bai-pao", "iron-armor", "effect-rebalance", "tactic-change"]),
        new(25, "2.5", ["new-story", "multi", "triple", "beiwang", "beiwang-new", "bio", "effect-rebalance", "tiger-cost", "wengao", "policy", "tactic-change"]),
        new(2502, "2.502", ["fix", "beiwang", "siege-fix", "yuema"]),
        new(2503, "2.503", ["redo", "chibi", "ai-policy"]),
        new(26, "2.6", ["new-story", "multi", "triple", "horses", "xuanwu", "effect-rebalance", "damage-three", "portrait"]),
        new(261, "2.61", ["new-story", "multi", "tai-ping", "groups", "portrait", "shi-wansui", "fix"]),
        new(262, "2.62", ["new-story", "liang-jin", "groups", "groups-redo", "portrait", "luanxin", "fix", "tactic-change"]),
        new(27, "2.7", ["new-story", "liang-jin", "portrait", "chang-he", "ai-policy", "fix"]),
        new(28, "2.8", ["new-story", "multi", "triple", "beiwang", "beiwang-new", "portrait", "new-refs", "bgm", "fix", "tactic-change"])
    ];

    private static void AddHistory(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, QuizFactBuilder? facts)
    {
        var available = Updates.Where(item => version == "2.8" || item.Id != 28).ToArray();
        void Card(string id, string hint, string method, params Condition<Candidate>[] conditions) =>
            Add(cards, version, difficulty, "版本", "history-" + id, "曲海更新记录", hint, method, available,
                row => row.Name, row => $"曲海更新内容 · V{row.Name}", facts, conditions);
        if (difficulty == QuizDifficulty.Hard)
        {
            Card("historical", "按更新记录找共同出现的两项", "剧本更动比长河东流早",
                Tag("重制赤壁之战", "chibi"), Tag("优化AI政策", "ai-policy"));
            Card("portfolio", "两条对应剧本和列传", "查江山北望主题更新",
                Tag("新增北望主题剧本", "beiwang-new"), Tag("重写蒙古与元朝人物列传", "bio"));
            Card("season", "节庆剧本与固定个性同时出现", "查丙午马年的条目",
                Tag("新增万马奔腾", "horses"), Tag("修复三条减伤个性", "damage-three"));
            Card("parade", "新增剧本和战法图修正在不同条目", "同一次更新",
                Tag("新增太平之梦", "tai-ping"), Tag("修复史万岁战法图", "shi-wansui"));
            return;
        }
        Card("merge", "对照题本增补、数值及画师更新", "重点区分新增和重制类人群星闪耀时",
            Tag("新增梁晋争霸或补加该剧本人物", "liang-jin"), Tag("更新了武将立绘", "portrait"),
            Tag("涉及类人群星闪耀时", "groups"));
        Card("river", "梁晋争霸并非该版本第一次出现", "同一版本还调整了AI的施政",
            Tag("新增或补充梁晋争霸", "liang-jin"), Tag("更新武将立绘", "portrait"), Tag("优化AI政策", "ai-policy"));
        Card("military", "把剧本和常用政策放在一起对照", "虎铠基础费用的改动发生在这里",
            Tag("涉及神州北望系列剧本", "beiwang"), Tag("新增剧本", "new-story"),
            Tag("调整个性或战法效果量", "effect-rebalance"), Tag("涉及具体政策调整", "policy"));
        Card("holiday", "比较成套剧本与固定个性修复", "同一版本同时收录节庆剧本",
            Tag("新增至少三部剧本", "triple"), Tag("调整或修复效果数值", "effect-rebalance"),
            When<Candidate>("没有涉及神州北望系列剧本", row => !row.Tags.Contains("beiwang")));
        Card("games-together", "区分新增与重制同一剧本的两次更新", "另一个新增剧本的主要武将获得新立绘",
            Tag("新增剧本", "new-story"), Tag("更新武将立绘", "portrait"),
            Tag("收录类人群星闪耀时相关改动", "groups"), Tag("新增至少两部剧本", "multi"));
        if (version == "2.8")
            Card("soundtrack", "战法变更与音乐功能出现在同一版", "这次还扩充了部分主题剧本",
                Tag("涉及神州北望系列剧本", "beiwang"), Tag("更新武将立绘", "portrait"),
                Tag("调整战法效果、参数或依存能力", "tactic-change"));
    }
}
