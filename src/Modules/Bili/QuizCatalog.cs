namespace LiKanhaiTools;

internal static class QuizCatalog
{
    private static readonly (int Id, string Name, string Clue)[] Traits =
    [
        (4, "疾走", "自部队机动+20%，排除舰船和兵器"),
        (5, "扫荡", "自部队攻军+20%，排除舰船和兵器"),
        (7, "坚守", "自部队防御+20%，排除舰船和兵器"),
        (10, "猛战", "三格内友军攻军+10%，排除本队、舰船和兵器"),
        (12, "刚毅", "三格内友军防御+10%，排除本队、舰船和兵器"),
        (14, "魏武", "三格内友军全能力+10%且兵粮消耗-18%，排除本队、舰船和兵器"),
        (15, "术数", "三格内敌军攻军-10%，排除舰船和兵器"),
        (18, "庙算", "三格内敌军防御-10%，排除舰船和兵器"),
        (20, "兵心", "自部队士气衰减-30%"),
        (21, "戮力", "三格内友军士气衰减-15%，排除本队"),
        (22, "威风", "三格内敌军士气衰减+15%"),
        (23, "琴瑟", "回合开始时，自部队范围内恢复士气8"),
        (24, "妩媚", "回合开始时，三格内敌军士气-8"),
        (25, "逆搏", "自部队受到攻击时，士气衰减-50%"),
        (26, "昂扬", "三格内我军击破敌军，自部队士气+20"),
        (27, "诗想", "三格内我军击破敌军，范围内我军士气+10"),
        (28, "怒发", "三格内我军被击破，自部队士气+20"),
        (29, "消沉", "范围内自势力部队溃灭，自部队士气-10"),
        (30, "俭德", "自部队的军粮消费减少30%"),
        (31, "靡费", "自部队兵粮消耗+25%"),
        (32, "屯田", "三格内友军兵粮消耗-15%，排除本队"),
        (33, "不屈", "粮道被切断时，自部队士气衰减-20%"),
    ];

    private static readonly (int Id, string Name, string Older, string Newer)[] Tactics =
    [
        (5, "火矢", "智力", "统率"), (7, "激励", "武力", "统率"), (8, "铁壁", "武力", "统率"),
        (9, "阵鼓", "武力", "统率"), (22, "冲车", "智力", "统率"), (26, "箭雨", "武力", "统率"),
        (32, "雄威四夷", "武力", "统率"), (33, "天阵御守", "武力", "统率"), (34, "长恨倾国", "智力", "魅力"),
        (35, "谪仙诗想", "武力", "魅力"), (37, "百战强兵", "武力", "统率"),
        (38, "死志固守", "武力", "统率"), (40, "尊王攘夷", "智力", "政治"),
        (42, "速战合围", "武力", "统率"), (44, "龙德开皇", "智力", "政治"),
        (46, "盈月虎躯", "武力", "统率"), (47, "韬光养晦", "智力", "政治"), (58, "礼乐衣冠", "智力", "魅力"),
    ];

    private static readonly (string Id, string Prompt, string Answer, string Hint, string Source)[] History =
    [
        ("h1", "2.7 为哪个新增剧本的主要武将绘制了全新立绘？", "长河东流", "版本名为 V2.7", "V2.7 第1条"),
        ("h2", "2.7 给哪个剧本追加在野武将，登场人数约650？", "梁晋争霸", "这部剧本在 V2.62 加入", "V2.7 第5条"),
        ("h3", "2.62 哪部剧本由都比灵重制？", "类人群星闪耀时", "这部剧本在 V2.61 加入", "V2.62 第5条"),
        ("h4", "2.61 为哪个新增剧本的主要武将绘制了全新立绘？", "太平之梦", "与类人群星闪耀时同时加入", "V2.61 第1条"),
        ("h5", "2.6 增加的丙午马年节庆剧本叫什么？", "万马奔腾", "这部剧本的名称与马有关", "V2.6 第2条"),
        ("h6", "2.503 的第一条更新重制了哪个剧本？", "赤壁之战", "原型为三国时期著名战役", "V2.503 第1条"),
        ("h7", "2.61 修正了哪位武将的战法图错误？", "史万岁", "他是隋朝武将", "V2.61 第3条"),
        ("h8", "2.8 新剧本里，标题取自杜甫《春望》的是哪一部？", "国破山河在", "标题是《春望》的第一句", "V2.8 第5条"),
    ];

    public static IReadOnlyList<QuizQuestion> Standard(string version) => Standard(version, QuizDifficulty.Normal);

    public static IReadOnlyList<QuizQuestion> Standard(string version, QuizDifficulty difficulty)
    {
        if (version is not ("2.7" or "2.8") || !Enum.IsDefined(difficulty)) return [];
        var additional = QuizChallengeCatalog.Create(version, difficulty);
        return difficulty == QuizDifficulty.Normal ? Everyday(version).Concat(additional).ToArray() : additional;
    }

    private static IReadOnlyList<QuizQuestion> Everyday(string version)
    {
        bool newer = version == "2.8";
        var traits = Traits.Concat(new (int Id, string Name, string Clue)[]
        {
            (158, "心学", $"相邻部队减伤{(newer ? 20 : 25)}%，异常时间-25%"),
            (201, "英主", $"自军减伤{(newer ? 30 : 25)}%且包围无效，排除舰船和兵器"),
            (239, "缮甲", $"自部队为盾卫时减伤{(newer ? 50 : 25)}%{(newer ? "，没有射程加成" : "")}"),
        }).Concat(newer ?
            [(256, "淑范", "三格内敌我女性部队全能力+15%，自部队扩大占领所需兵力-20%"),
             (257, "清白", "自部队为盾卫时射程+1且减伤50%"),
             (258, "怖慑", "虎铠每次攻击敌军，有60%概率令其士气-3")] :
            Array.Empty<(int Id, string Name, string Clue)>()).ToArray();
        var questions = traits.Select((item, index) => Make($"trait-{item.Id}", version, "个性",
            $"哪个个性符合描述？{item.Clue}", item.Name,
            item.Id >= 256 ? "该个性在 2.8 新增" : $"名称首字为「{item.Name[0]}」",
            Options(traits.Select(trait => trait.Name), item.Name, index), $"武将 API · {version} 个性 #{item.Id}") with
            {
                Frames = [$"猜个性：{item.Clue}。", $"按个性表，哪项效果是「{item.Clue}」？"],
                Contrasts = item.Id == 257
                    ? ["缮甲同样让盾卫减伤50%，没有射程加成", "摧城的射程加成适用于井阑"] :
                    item.Id == 239 && newer ? ["清白还会增加盾卫射程"] : [],
            })
            .ToList();
        var ability = new[] { "武力", "智力", "统率", "政治", "魅力" };
        questions.AddRange(Tactics.Select((item, index) => Make($"tactic-{item.Id}", version, "战法",
            $"战法「{item.Name}」依存哪项能力？", newer ? item.Newer : item.Older,
            $"与{string.Join("、", ability.Where(name => name != (newer ? item.Newer : item.Older)).Take(2))}无关",
            Options(ability, newer ? item.Newer : item.Older, index),
            $"武将 API · {version} 战法 #{item.Id}") with
            {
                Frames = [$"施放「{item.Name}」时，战法表指定参照哪项能力？",
                          $"找出「{item.Name}」在战法表的依存能力。"],
            }));
        if (newer)
            questions.Add(Make("tactic-182", version, "战法", "新增专属战法中，哪项依存政治且能解除异常？",
                "靖边兴辽", "另两项新增专属战法依存统率", ["车猿戡夷", "靖边兴辽", "破胡安朔", "天阵御守"],
                "武将 API · 2.8 战法 #181–183"));
        var plots = History.Take(6).Select(item => item.Answer).ToArray();
        questions.AddRange(History.Where(item => newer || item.Id != "h8").Select((item, index) =>
            Make(item.Id, version, "版本", item.Prompt, item.Answer, item.Hint,
                Options(item.Id == "h7" ? ["李靖", "杨素", "韩擒虎"] : plots, item.Answer, index),
                $"曲海更新内容 · {item.Source}")));
        return questions.AsReadOnly();
    }

    internal static QuizQuestion Make(string id, string version, string category, string prompt, string answer,
        string hint, IReadOnlyList<string> options, string source) =>
        new(id, version, category, prompt, answer,
            hint, answer.Length > 1 ? $"{answer.Length} 字，末字「{answer[^1]}」" : $"共 {answer.Length} 字", options, source);

    private static IReadOnlyList<string> Options(IEnumerable<string> pool, string answer, int index)
    {
        var candidates = pool.Where(item => item != answer).ToArray();
        var options = Enumerable.Range(0, 3).Select(i => candidates[(index + i) % candidates.Length]).ToList();
        options.Insert(index % 4, answer);
        return options.ToArray();
    }
}
