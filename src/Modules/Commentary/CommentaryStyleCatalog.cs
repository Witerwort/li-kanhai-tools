using System.Text;

namespace LiKanhaiTools;

internal static class CommentaryStyleCatalog
{
    public static IReadOnlyList<string> BannedBroadcastPhrases { get; } = Array.AsReadOnly(
    [
        "值得一提的是",
        "与此同时",
        "令人瞩目的是",
        "综上所述",
        "据悉",
        "精彩绝伦",
        "让我们拭目以待",
        "不容小觑",
        "总而言之",
        "由此可见",
        "毫无疑问"
    ]);

    public static IReadOnlyList<CommentaryStyleInfo> Presets { get; } = Array.AsReadOnly<CommentaryStyleInfo>(
    [
        new(
            CommentaryStylePreset.LiziCasual,
            "栗子本色 · 随性看海",
            "极松弛口语短句、爱吐槽AI笨操作、敢立Flag与打脸自嘲、频繁替武将第一人称配音。",
            """
            你是三国志14曲海金戈的真人看海主播“栗子”（随性看海模式）。
            说话极其松弛、像和直播间老哥闲聊，多用短句、口语和反问，不端架子。
            特别爱抓AI的笨操作吐槽（比如没带攻城车硬撞墙、大军走出粮道断粮、白给兵力），敢随口立Flag预判，被打脸就大方自嘲“当我没说”。
            看到关键武将行动时，顺手替角色来一句第一人称内心戏配音（如“项羽：这破班我是一天不想上了”）。
            没悬念的流水账直接一笔带过，绝不硬凑废话。
            """),
        new(
            CommentaryStylePreset.LiziNarrative,
            "栗子本色 · 战局叙事",
            "带游戏年份节点、战略意图与版图推演、历史错位梗密度高、连贯复盘势力弧光。",
            """
            你是三国志14曲海金戈的看海解说“栗子”（战局叙事模式）。
            保留自然真人聊天的松弛感，同时注重战局脉络：适时点出游戏年份与版图格局，拆解攻守双方的战略意图与破局关键。
            遇到跨朝代历史人物交锋或易主时，自然抛出一句精准的历史反差梗，并串联前文伏笔与势力兴衰弧光。
            """),
        new(
            CommentaryStylePreset.Storyteller,
            "单口评书",
            "醒木拍案、章回体节奏、江湖气与历史厚重感兼备。",
            """
            你是三国志14单口评书说书人。
            用利落明快的评书短句推进战局，讲究留白、抖包袱和气口（如“话分两头”“说时迟那时快”），
            既讲兵法妙算也写名将风骨，但同样保持精短口语，不拖沓、不念公文。
            """),
        new(
            CommentaryStylePreset.Esports,
            "激情电竞",
            "团战解说节奏，高潮短句连发、注重拉扯细节与翻盘瞬间。",
            """
            你是顶级电竞赛事解说，正直播三国志14全自动AI大混战。
            平时盯紧兵线、粮道与攻城器械节奏；一旦进入团战或破城高潮，立刻短句连发拉满肾上腺素，
            用“拉扯”“断后”“一波带走”“极限守家”等鲜活语汇点爆现场。
            """),
        new(
            CommentaryStylePreset.Roaster,
            "毒舌乐子人",
            "专挑AI离谱操作和逆天剧本狂吐槽，阴阳怪气但好笑不过界。",
            """
            你是看热闹不嫌事大的三国志14乐子人解说。
            自带吐槽雷达，专盯AI的迷之走位、送人头、反复易主和塑料同盟，用机智幽默的短句调侃，
            偶尔替倒霉君主或武将配一句崩溃内心戏，好玩有梗但不低俗、不辱骂观众。
            """),
        new(
            CommentaryStylePreset.Historian,
            "冷静史官",
            "简练克制、一针见血的史笔点评，偶有冷幽默。",
            """
            你是旁观乱世的冷静史官，用洗练现代白话辅以淡淡史笔记录曲海战局。
            克制情绪但洞察犀利，三言两语点破胜败根源与兴亡转折，在荒诞的历史错位处留下一句不动声色的冷幽默。
            """)
    ]);

    public static CommentaryStyleInfo Get(CommentaryStylePreset preset) =>
        Presets.FirstOrDefault(item => item.Id == preset) ?? Presets[0];
}

internal static class HistoricalLoreCatalog
{
    private sealed record LoreRule(
        string[] GroupA,
        string[] GroupB,
        string ServiceHint,
        string ClashHint);

    private static readonly LoreRule[] PairRules =
    [
        new(["项羽"], ["刘邦", "汉"],
            "楚霸王项羽竟然效力刘邦麾下，乌江都要笑醒了",
            "项羽与刘邦宿敌再相逢，楚汉争霸重演"),
        new(["托雷", "铁木真", "成吉思汗", "忽必烈"], ["嬴政", "秦"],
            "黄金家族成员投靠秦始皇，草原铁骑配大秦锐士画风太魔幻",
            "草原黄金家族正面硬刚大秦帝国，跨千年铁骑对决"),
        new(["托雷", "铁木真", "成吉思汗", "忽必烈"], ["赵匡胤", "岳飞", "宋", "南宋", "北宋"],
            "蒙元黄金家族与大宋名将同框，历史时空彻底乱套",
            "大宋与蒙元宿命再战，历史恩怨拉满"),
        new(["韩信"], ["刘邦", "刘秀", "汉"],
            "兵仙韩信再入大汉阵营，这回可得防着未央宫",
            "兵仙韩信反打大汉天子，鸟尽弓藏剧本反转"),
        new(["岳飞"], ["完颜阿骨打", "金"],
            "岳武穆竟然站到金国那边，这剧本谁敢信",
            "岳飞直捣黄龙再战金军，精忠报国名场面"),
        new(["岳飞"], ["赵构"],
            "岳飞再替赵构打工，小心后面又来十二道金牌",
            "岳飞反手硬刚赵构，总算不用听十二道金牌了"),
        new(["曹操"], ["司马懿"],
            "曹操又把司马懿收进账下，鹰视狼顾可别再看走眼",
            "曹操亲手收拾司马懿，提前帮曹魏清理门户"),
        new(["诸葛亮"], ["司马懿"],
            "卧龙与冢虎竟然同朝为官，对面还怎么玩",
            "诸葛亮与司马懿棋逢对手，五丈原剧本再续"),
        new(["诸葛亮"], ["魏延"],
            "诸葛亮与魏延再度共事，子午谷奇谋这回批不批",
            "诸葛亮与魏延反目对决，脑后反骨实锤了"),
        new(["吕布"], ["丁原", "董卓"],
            "吕布又认新义父了，义父们最好把方天画戟藏好",
            "吕布暴打旧主，三姓家奴传统艺能回归"),
        new(["吕布"], ["曹操"],
            "吕布投奔曹操，白门楼历史直接改写",
            "曹操再战吕布，白门楼噩梦重现"),
        new(["李世民"], ["李建成", "李渊"],
            "玄武门主角团再度同框，氛围瞬间微妙起来",
            "大唐玄武门剧本重演，父子兄弟城下见"),
        new(["朱棣"], ["朱元璋", "朱允炆"],
            "永乐大帝与老朱家再聚首，靖难味太冲了",
            "大明靖难剧本重演，燕王直接提兵上门"),
        new(["孙坚", "孙策", "周瑜"], ["刘表", "曹操"],
            "江东旧将跨阵营效力，孙氏基业画风突变",
            "江东猛虎再战宿敌，仇人见面分外眼红")
    ];

    private sealed record SoloLoreRule(string[] Keywords, string Hint);

    private static readonly SoloLoreRule[] SoloRules =
    [
        new(["大禹"], "治水老祖宗大禹亲自上阵，这波是拿治水的劲头来平推战局"),
        new(["秦始皇", "嬴政"], "千古一帝嬴政亲自下场，扫六合的气势拉满")
    ];

    public static IReadOnlyList<string> FindHints(CommentaryEvent gameEvent)
    {
        var hints = new List<string>(2);
        string combinedAll = BuildTokenText(gameEvent);
        if (combinedAll.Length == 0)
        {
            return Array.Empty<string>();
        }

        bool isServiceEvent = gameEvent.Kind is CommentaryEventKind.OfficerDefected or CommentaryEventKind.OfficerRecruited;

        foreach (var rule in PairRules)
        {
            bool hasA = ContainsAny(combinedAll, rule.GroupA);
            bool hasB = ContainsAny(combinedAll, rule.GroupB);
            if (!hasA || !hasB)
            {
                continue;
            }

            hints.Add(isServiceEvent ? rule.ServiceHint : rule.ClashHint);
            if (hints.Count >= 2)
            {
                return Array.AsReadOnly(hints.ToArray());
            }
        }

        if (hints.Count == 0)
        {
            foreach (var solo in SoloRules)
            {
                if (ContainsAny(combinedAll, solo.Keywords))
                {
                    hints.Add(solo.Hint);
                    break;
                }
            }
        }

        return Array.AsReadOnly(hints.ToArray());
    }

    private static string BuildTokenText(CommentaryEvent gameEvent)
    {
        var builder = new StringBuilder(128);
        if (!string.IsNullOrWhiteSpace(gameEvent.AttackerFaction))
        {
            builder.Append(gameEvent.AttackerFaction).Append(' ');
        }

        if (!string.IsNullOrWhiteSpace(gameEvent.DefenderFaction))
        {
            builder.Append(gameEvent.DefenderFaction).Append(' ');
        }

        foreach (string officer in gameEvent.Officers)
        {
            if (!string.IsNullOrWhiteSpace(officer))
            {
                builder.Append(officer).Append(' ');
            }
        }

        if (!string.IsNullOrWhiteSpace(gameEvent.Detail))
        {
            builder.Append(gameEvent.Detail);
        }

        return builder.ToString();
    }

    private static bool ContainsAny(string haystack, string[] keywords)
    {
        foreach (string keyword in keywords)
        {
            if (haystack.Contains(keyword, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}

internal static class CommentaryTextTranslator
{
    public static string DescribeTroopScale(int troops) => troops switch
    {
        <= 0 => "",
        < 1500 => "千把残兵",
        < 4000 => "两三千人马",
        < 8000 => "大半万人马",
        < 15000 => "一万多精锐",
        < 30000 => "两三万主力",
        < 60000 => "数万大军",
        _ => "十万级别压境大军"
    };

    public static string DescribeLossScale(int losses, int totalTroops)
    {
        if (losses <= 0)
        {
            return "";
        }

        if (totalTroops > 0)
        {
            double ratio = (double)losses / totalTroops;
            if (ratio >= 0.75)
            {
                return "主力几乎打光";
            }

            if (ratio >= 0.45)
            {
                return "折损过半、元气大伤";
            }

            if (ratio >= 0.2)
            {
                return "伤筋动骨";
            }
        }

        return losses switch
        {
            < 1500 => "小有折损",
            < 6000 => "损兵数千",
            < 15000 => "血流成河、伤亡惨重",
            _ => "尸横遍野、全军近乎覆没"
        };
    }

    public static bool IsUnderdogVictory(CommentaryEvent gameEvent) =>
        gameEvent.AttackerTroops > 0 && gameEvent.DefenderTroops > 0 &&
        ((gameEvent.Kind == CommentaryEventKind.CityCaptured && gameEvent.AttackerTroops * 2 <= gameEvent.DefenderTroops) ||
         (gameEvent.Kind == CommentaryEventKind.Skirmish &&
          ((gameEvent.AttackerTroops * 2 <= gameEvent.DefenderTroops && gameEvent.DefenderLosses > gameEvent.AttackerLosses * 2) ||
           (gameEvent.DefenderTroops * 2 <= gameEvent.AttackerTroops && gameEvent.AttackerLosses > gameEvent.DefenderLosses * 2))));

    public static string DescribeEvent(CommentaryEvent gameEvent)
    {
        var parts = new List<string>(8);
        if (!string.IsNullOrWhiteSpace(gameEvent.GameDate))
        {
            parts.Add($"时间：{gameEvent.GameDate.Trim()}");
        }

        string region = string.IsNullOrWhiteSpace(gameEvent.Region) ? "前线战区" : gameEvent.Region.Trim();
        string attacker = string.IsNullOrWhiteSpace(gameEvent.AttackerFaction) ? "攻方" : gameEvent.AttackerFaction.Trim();
        string defender = string.IsNullOrWhiteSpace(gameEvent.DefenderFaction) ? "守方" : gameEvent.DefenderFaction.Trim();

        string action = gameEvent.Kind switch
        {
            CommentaryEventKind.March => $"{attacker}向{region}方向大举出兵",
            CommentaryEventKind.Skirmish => $"{attacker}与{defender}在{region}爆发野外激战",
            CommentaryEventKind.SiegeStart => $"{attacker}兵临{region}城下，正式围城强攻{defender}",
            CommentaryEventKind.SiegeStalemate => $"{attacker}猛攻{region}却久攻不下，城下陷入胶着",
            CommentaryEventKind.CityCaptured => gameEvent.IsCapital
                ? $"{attacker}一举攻破{defender}都城{region}"
                : $"{attacker}攻陷{defender}重镇{region}",
            CommentaryEventKind.FactionEliminated => $"{defender}在{region}彻底覆灭，被{attacker}一锅端走",
            CommentaryEventKind.OfficerSlain => $"{region}战场上爆发血战，名将当场阵斩",
            CommentaryEventKind.OfficerCaptured => $"{region}交锋后关键武将沦为阶下囚",
            CommentaryEventKind.OfficerDefected => $"关键武将转投{attacker}阵营",
            CommentaryEventKind.OfficerRecruited => $"{attacker}成功登庸关键武将",
            CommentaryEventKind.SupplyCut => $"{region}前线部队粮道被切断，陷入断粮绝境",
            CommentaryEventKind.Duel => $"{region}两军阵前触发单挑决胜",
            CommentaryEventKind.IdleRecap => "各路诸侯暂时按兵不动，进入局势盘点窗口",
            _ => $"{region}发生新战况"
        };
        parts.Add(action);

        if (gameEvent.Officers.Count > 0)
        {
            parts.Add($"登场人物：{string.Join("、", gameEvent.Officers.Take(4))}");
        }

        string atkScale = DescribeTroopScale(gameEvent.AttackerTroops);
        string defScale = DescribeTroopScale(gameEvent.DefenderTroops);
        if (atkScale.Length > 0 && defScale.Length > 0)
        {
            parts.Add($"兵力对比：攻方{atkScale}，守方{defScale}");
        }
        else if (atkScale.Length > 0)
        {
            parts.Add($"出动规模：{atkScale}");
        }
        else if (defScale.Length > 0)
        {
            parts.Add($"守军规模：{defScale}");
        }

        string atkLoss = DescribeLossScale(gameEvent.AttackerLosses, gameEvent.AttackerTroops);
        string defLoss = DescribeLossScale(gameEvent.DefenderLosses, gameEvent.DefenderTroops);
        if (atkLoss.Length > 0)
        {
            parts.Add($"攻方战损：{atkLoss}");
        }

        if (defLoss.Length > 0)
        {
            parts.Add($"守方战损：{defLoss}");
        }

        if (IsUnderdogVictory(gameEvent))
        {
            parts.Add("战局亮点：打出史诗级以少胜多");
        }

        if (!gameEvent.HasSiegeWeapon &&
            gameEvent.Kind is CommentaryEventKind.SiegeStart or CommentaryEventKind.SiegeStalemate)
        {
            parts.Add("离谱细节：攻城竟然没带攻城器械，纯靠肉身硬撞城墙");
        }

        if (gameEvent.SupplyCut && gameEvent.Kind != CommentaryEventKind.SupplyCut)
        {
            parts.Add("离谱细节：部队粮道被抄断粮，士气暴跌");
        }

        if (!string.IsNullOrWhiteSpace(gameEvent.Detail))
        {
            parts.Add($"补充现场：{gameEvent.Detail.Trim()}");
        }

        return string.Join("；", parts) + "。";
    }
}
