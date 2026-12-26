namespace LiKanhaiTools;

internal static partial class QuizChallengeCatalog
{
    private sealed record Policy(int Id, string Name, string Category, int[] Effects);

    // Policy IDs 1–50 documented in both standard versions; unconfigured slots are omitted.
    private static readonly Policy[] Policies =
    [
        new(1, "突骑训射", "战斗", [2]), new(2, "持戈向边", "战斗", [6]),
        new(3, "试射比弩", "战斗", [3]), new(4, "禁卫统御", "战斗", [4]),
        new(5, "薄战纵猎", "战斗", [1]), new(6, "宿卫亲军", "战斗", [7]),
        new(7, "傅籍谪戍", "战斗", [5]), new(8, "军械统制", "战斗", [8]),
        new(9, "骑射并御", "战斗", [30, 2]), new(10, "演武治军", "支援", [10]),
        new(11, "屯田渠犁", "支援", [11]), new(12, "均输筑仓", "支援", [12]),
        new(13, "土木工法", "支援", [13]), new(14, "舟车创制", "支援", [14]),
        new(15, "军屯农政", "支援", [11, 12]), new(16, "巧同造化", "谋略", [24, 20, 13]),
        new(19, "猛火制法", "谋略", [19]), new(20, "城防制备", "谋略", [20]),
        new(21, "画疆墨守", "谋略", [21]), new(22, "烽火连劫", "谋略", [22]),
        new(23, "纵横捭阖", "谋略", [23]), new(24, "依山据险", "谋略", [24]),
        new(25, "侵攻墨守", "谋略", [21, 8]), new(26, "进退有度", "谋略", [24, 23]),
        new(27, "金汤禀火", "谋略", [19, 20]), new(28, "募兵军制", "内政", [28]),
        new(29, "休养生息", "内政", [29]), new(30, "宵禁律令", "内政", [30]),
        new(31, "材士练兵", "内政", [31]), new(32, "瓮城筑法", "内政", [32]),
        new(33, "三令五申", "内政", [29, 30]), new(34, "卫所兵制", "内政", [28, 31]),
        new(35, "金城汤池", "内政", [32, 21]), new(37, "王政律令", "人事", [37]),
        new(38, "政简刑清", "人事", [38]), new(39, "守时力民", "人事", [39]),
        new(40, "生聚教训", "人事", [40]), new(41, "本草医道", "人事", [41]),
        new(42, "一夜良城", "人事", [42]), new(43, "发政施仁", "人事", [37, 38]),
        new(44, "接袂成帷", "人事", [39, 42]), new(45, "张弛有道", "人事", [40, 41]),
        new(46, "三军归政", "战斗", [1, 2, 3, 4, 5, 6, 7]),
        new(47, "文事武备", "支援", [14, 9, 12, 13, 10, 11]),
        new(48, "上兵伐谋", "谋略", [24, 20, 19, 8, 23, 21]),
        new(49, "经世济民", "内政", [28, 29, 30, 31, 32]),
        new(50, "先从隗始", "人事", [37, 38, 39, 40, 41, 42])
    ];

    private static void AddPolicies(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, QuizFactBuilder? facts)
    {
        Condition<Policy> Has(int value, string text) => When<Policy>(text, policy => policy.Effects.Contains(value));
        Condition<Policy> Lacks(int value, string text) => When<Policy>(text, policy => !policy.Effects.Contains(value));
        Condition<Policy> Count(int value) => When<Policy>($"恰含{value}项效果", policy => policy.Effects.Length == value);
        Condition<Policy> Category(string text) => When<Policy>($"归类为{text}", policy => policy.Category == text);
        void Card(string id, string hint, string method, params Condition<Policy>[] conditions) =>
            Add(cards, version, difficulty, "政策", "policy-" + id, "政策表前50号", hint, method, Policies,
                row => row.Name, row => $"武将 API · {version} 政策 #{row.Id}", facts, conditions);
        if (difficulty == QuizDifficulty.Normal)
        {
            Card("walls", "都市耐久类内政政策", "只问单效果政策",
                Has(32, "提高都市耐久上限"), Count(1));
            Card("movement", "与运送队有关", "只问单效果政策",
                Has(12, "提高运送队机动和运量"), Count(1));
            Card("orders", "属于人事", "只问单效果政策",
                Has(37, "增加命令书"), Count(1));
            return;
        }
        if (difficulty == QuizDifficulty.Hard)
        {
            Card("draft", "归类为内政", "同时看募兵和训练效果", Has(28, "增加募兵委任官的产兵"),
                Has(31, "增加训练带来的士气"), Count(2));
            Card("construction", "用途跨都市和部队", "排除汇总人事效果的政策",
                Has(39, "增加都市耐久的恢复量"), Has(42, "提高部队建设速度"), Count(2));
            Card("research", "归类为人事", "两个效果都作用于武将",
                Has(40, "提高经验取得量"), Has(41, "提高伤病恢复率"), Count(2));
            Card("food-train", "归类为支援", "排除覆盖全部支援项目的政策",
                Has(11, "减少部队军粮消费"), Has(12, "提高运送队机动和运量"), Count(2));
            return;
        }
        Card("army-siege", "先比较兵科与兵器的效果", "禁卫统御和宿卫亲军都在其范围内",
            Has(4, "强化盾卫"), Has(7, "强化铁车"), Lacks(8, "不给井阑、霹雳和冲车加成"),
            When<Policy>("包含至少5项效果", policy => policy.Effects.Length >= 5));
        Card("city-combo", "比较耐久、反击和一般战斗三类效果", "注意耐久上限和恢复量的区别",
            Has(32, "提高都市耐久上限"), Has(21, "引用都市反击增伤效果"), Lacks(39, "不含都市耐久恢复效果"));
        Card("diplomacy", "先筛含外交减费的综合政策", "铁索、射台同属一个效果",
            Has(23, "降低外交交涉消耗"), Has(24, "引用铁索与射台的解锁效果"),
            Lacks(20, "不包含落石及投石台的解锁效果"));
        Card("support-no-fire", "将船舰解锁与建筑解锁分开", "留意是否覆盖舟师属性",
            Has(13, "解锁石墙、军乐台、砦"), Has(14, "解锁蒙冲与楼船"), Has(12, "提高运送队机动和运量"),
            Lacks(19, "没有火陷阱效果"));
        Card("strategies", "比较谋略和战斗引述的交叉项目", "少一项削减敌方地区开发的效果",
            Category("谋略"), Has(8, "提升井阑、冲车、霹雳属性"), Has(23, "降低外交交涉消耗"),
            Lacks(22, "不减少所经敌方地区开发"));
        Card("interior", "找多种城市或人事效果的同类汇总", "核对数目和都市耐久上限",
            Category("内政"), Has(32, "提高都市耐久上限"), Has(30, "增加治安上升量"),
            When<Policy>("包含至少3项效果", policy => policy.Effects.Length >= 3));
        Card("tech", "落石与投石台属于城防制备效果", "石墙、军乐台与砦共用一个解锁效果",
            Category("谋略"), Has(20, "引用落石及投石台的解锁效果"), Has(13, "引用石墙、军乐台、砦的解锁效果"),
            Has(24, "引用铁索与射台的解锁效果"));
        Card("court", "涵盖的是人事效果", "该政策同时涉及书令、武将、建筑",
            Has(37, "增加命令书"), Has(41, "提高武将伤病恢复率"), Has(42, "提升部队建设速度"), Count(6));
    }

    private static readonly string[] CityNames =
    [
        "盛京", "北平", "代", "晋阳", "河间", "安阳", "清河", "临淄", "下邳", "睢阳", "扬州", "寿春", "庐江",
        "濮阳", "开封", "许昌", "汝南", "洛阳", "南阳", "长安", "上庸", "安定", "天水", "敦煌", "南京",
        "苏州", "绍兴", "豫章", "福州", "广州", "交趾", "黄州", "新野", "襄阳", "江陵", "长沙", "常德",
        "郴州", "桂林", "巴东", "汉中", "梓潼", "重庆", "成都", "昆明", "永昌", "龙城", "朔州", "拉萨",
        "衢州", "日南"
    ];

    private static readonly string[] GateNames =
        ["壶关", "虎牢关", "潼关", "韶关", "武关", "阳平关", "白水关", "剑阁", "山海关", "绵竹关"];

    // Identical entries in the sampled 2.7 and 2.8 fixed city tables (1–51).
    // The optional 交趾—昆明 toggle is intentionally absent from every prompt.
    private static readonly int[][] CityLinks =
    [
        [2, 8, 60], [1, 3, 5, 47, 60], [2, 4, 5, 6, 47], [3, 6, 18, 48, 52], [2, 3, 6, 7],
        [3, 4, 5, 7, 14, 52], [5, 6, 8, 14], [1, 7, 9], [8, 10, 11], [9, 12, 14, 15],
        [9, 12, 25], [10, 11, 13, 17], [12, 25, 28, 32], [6, 7, 10, 15], [10, 14, 16, 18, 53],
        [15, 17, 19, 33], [12, 16, 32, 33], [4, 15, 20, 53, 54], [16, 20, 21, 33, 56],
        [18, 19, 22, 23, 41, 48, 54, 56, 57], [19, 33, 41], [20, 23, 24, 48], [20, 22, 24, 41, 49, 57],
        [22, 23], [11, 13, 26, 28], [25, 27], [26, 29, 50], [13, 25, 29, 32, 35, 36, 50],
        [27, 28, 30], [29, 31, 38, 55], [30, 39, 55], [13, 17, 28, 33, 35], [16, 17, 19, 21, 32, 34],
        [33, 35], [28, 32, 34, 36, 37, 40], [28, 35, 37, 38], [35, 36, 39, 40], [30, 36, 39, 55],
        [31, 37, 38], [35, 37, 43], [20, 21, 23, 42, 49, 57, 58], [41, 43, 44, 59, 61],
        [40, 42, 44, 45], [42, 43, 45, 61], [43, 44, 46], [45, 51], [2, 3], [4, 20, 22], [23, 41], [27, 28], [46]
    ];

    private static void AddMap(List<QuizQuestion> cards, string version, QuizDifficulty difficulty, QuizFactBuilder? facts)
    {
        var cities = CityNames.Select((name, index) => new Candidate(index + 1, name, [])).ToArray();
        int Id(string name) => Array.IndexOf(CityNames, name) is >= 0 and var city ? city + 1 :
            Array.IndexOf(GateNames, name) + CityNames.Length + 1;
        Condition<Candidate> Neighbor(string name) => When<Candidate>($"直接邻接{name}", row => CityLinks[row.Id - 1].Contains(Id(name)));
        void Card(string id, string hint, string method, params Condition<Candidate>[] conditions) =>
            Add(cards, version, difficulty, "地图", "map-" + id, "曲海标准大地图", hint, method, cities,
                row => row.Name, row => $"曲海 {version} 共享剧本 · 城市邻接表 #{row.Id}", facts, conditions);
        if (difficulty == QuizDifficulty.Normal)
        {
            Card("northwest-gate", "这道关在西线的进出蜀通道上", "答案是城市，不是关隘", Neighbor("白水关"));
            Card("sword-gate", "查入蜀一带的关隘", "答案是城市，不是关隘", Neighbor("剑阁"));
            Card("southern-end", "在地图的最南侧", "按直接邻接判断", Neighbor("日南"));
            Card("southern-junction", "这是一座边缘城市", "它唯一的直接邻接来自永昌",
                When<Candidate>("只与永昌直接邻接", row => CityLinks[row.Id - 1].SequenceEqual([Id("永昌")])));
            return;
        }
        if (difficulty == QuizDifficulty.Hard)
        {
            Card("two-passes", "关口一东一西", "答案是城而非关隘", Neighbor("虎牢关"), Neighbor("潼关"));
            Card("sichuan-south", "筛选成都平原附近的城市", "两个邻接都应是直接的", Neighbor("绵竹关"), Neighbor("昆明"));
            Card("south-coast", "用关隘和沿海城同时定位", "两处都在大地图南部", Neighbor("韶关"), Neighbor("福州"));
            Card("western-connection", "分别核对入蜀方向和关中通道", "只比较共享表的直接连接", Neighbor("潼关"), Neighbor("汉中"));
            return;
        }
        foreach (var (one, two, three, hint) in new[]
        {
            ("北平", "代", "安阳", "先在大地图北段查看三座城市的共同邻接"),
            ("寿春", "南京", "黄州", "沿下游水陆城市的连线查找"),
            ("汝南", "南阳", "新野", "核对中原和荆州之间的通路"),
            ("安定", "天水", "阳平关", "先找陇右两座城的共同连接，再交叉一处关隘"),
            ("长安", "安定", "阳平关", "关中向陇右和汉中有多条联系"),
            ("庐江", "豫章", "江陵", "按三处城市的直接连接求交集"),
            ("豫章", "江陵", "常德", "从荆南方向逐条核对城与城"),
            ("长安", "天水", "阳平关", "比较通入关中、陇右与关隘的路线")
        })
        {
            Card($"{Id(one)}-{Id(two)}-{Id(three)}", hint, "任查其中两处都不够，须同时满足三个直接邻接",
                Neighbor(one), Neighbor(two), Neighbor(three));
        }
    }
}
