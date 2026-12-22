using LiKanhaiTools;
using LiKanhaiTools.Native.Game;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Probes;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;
using Feed = LiKanhaiTools.Native.Records.Capture.RecordCaptureHost.LiveFeed;
using Frame = LiKanhaiTools.Native.Game.NativeGameReader.KarmaFrame;
using System.Text.Json;

internal static class KarmaContracts
{
    internal static void Run(Action<bool, string> check)
    {
        Presets(check);
        Milder(check);
        NewPace(check);
        BondChannels(check);
        JointCampaigns(check);
        Merit(check);
        Hostility(check);
        Balance(check);
        NewChannels(check);
        Removal(check);
        Compact(check);
        Roster(check);
        Settlement(check);
        Revenge(check);
        Competition(check);
        Timeline(check);
        Session(check);
        Transaction(check);
        Options(check);
    }

    private static void Presets(Action<bool, string> check)
    {
        var positive = new Dictionary<string,int>
        {
            ["Loss"]=14, ["Assisted"]=5, ["Second"]=4, ["Third"]=6, ["DuelLoss"]=10, ["Captured"]=12,
            ["DuelRepeat"]=6, ["CaptureRepeat"]=10, ["AssistRepeat"]=4, ["Surrounded"]=5, ["MutualLoss"]=5,
            ["FailedRevenge"]=8, ["Betrayal"]=10, ["FriendDuel"]=3, ["FriendCapture"]=6, ["FriendKilled"]=30,
            ["PartnerKilled"]=16, ["CityLost"]=18, ["Destroyed"]=50, ["Independence"]=30, ["Emperor"]=15,
            ["Homecoming"]=20, ["Indirect"]=1, ["Witness"]=3, ["PartnerHate"]=3, ["AvengeBond"]=5,
            ["Consecutive"]=2, ["Reunion"]=3, ["HelpRevenge"]=4, ["SharedDefeat"]=3, ["DuelAvenge"]=4,
            ["CaptureAvenge"]=6, ["RepeatDirect"]=4, ["FifthDirect"]=5, ["DefeatRuler"]=6, ["CommonFoe"]=6,
            ["FormerRival"]=5, ["CityMerit"]=6, ["DestroyMerit"]=12, ["Recruit"]=6, ["Promote"]=5,
            ["Direct"]=9, ["Shared"]=4, ["Mutual"]=10, ["Bonus"]=3
        };
        var negative = new Dictionary<string,int>
        {
            ["KillRelief"]=20, ["AidRelief"]=7, ["FriendRelief"]=3, ["DirectPeace"]=7,
            ["SharedPeace"]=2, ["Break"]=10, ["BreakAid"]=3
        };
        var names = KarmaSettings.Events.Select(x => x.Property.Name).ToHashSet();
        check(names.Count == 52 && names.SetEquals(positive.Keys.Concat(negative.Keys)), "030 仅 52 项事件");
        var original = new KarmaSettings { Defeat = false, Friends = false, Full = false, HateAt = 61,
            UnhateAt = 41, LikeAt = 30, UnlikeAt = 21, Late = 8, HateLead = 29, LikeLimit = 3, Direct = 20 };
        check(original.IdentifyPreset() == KarmaPreset.Custom, "030 手调为自定义");
        var draft = original;
        foreach (var (mode, factor, loss, second, third, direct, home) in new[]
        {
            (KarmaPreset.Easy, 1.3m, 18, 41, 67, 12, 26),
            (KarmaPreset.Hard, 0.7m, 10, 23, 37, 6, 14),
            (KarmaPreset.Medium, 1m, 14, 32, 52, 9, 20)
        })
        {
            var preset = KarmaSettings.Preset(mode);
            draft = draft.Merge(preset, names);
            check(draft.IdentifyPreset() == mode && draft.HateAt == 61 && draft.UnhateAt == 41 &&
                draft.LikeAt == 30 && draft.UnlikeAt == 21 && !draft.Defeat && !draft.Friends && !draft.Full &&
                draft.Late == 8 && draft.HateLead == 29 && draft.LikeLimit == 3, "030 只切事件 " + mode);
            foreach (var (property, range) in KarmaSettings.Events)
            {
                decimal scaled = positive.TryGetValue(property.Name, out int value) ? value * factor :
                    negative[property.Name] * (2 - factor);
                int actual = (int)property.GetValue(draft)!;
                check(actual == Math.Clamp((int)Math.Round(scaled, MidpointRounding.AwayFromZero), 1, range.Max),
                    $"030 {mode} {property.Name} {actual}");
            }
            var game = World();
            game.Settings = preset;
            int turn = 0;
            foreach (int expected in new[] { loss, second, third })
            {
                game.Apply(new($"hit-{++turn}", turn, 5, 1, []));
                check(game.Hate(1, 5).Score == expected, $"030 {mode} 第 {turn} 败");
            }
            game = Campaign();
            game.Settings = preset;
            game.Apply(new("joint", 1, 1, 6, [2], false));
            check(game.Pair(1, 2).Bond == direct, "030 直接配合 " + mode);
            game.People[6].Force = 5;
            game.People[6].Status = 4;
            check(game.ApplyHomecoming("home", 3, 1, 5, 5, 6) && !game.ApplyHomecoming("home", 3, 1, 5, 5, 6) &&
                game.Hate(3, 5).Score == home && game.Hate(3, 6).Score == home, "030 归途双向目标去重 " + mode);
            check(game.ApplyHomecoming("same", 2, 1, 5, 5, 5) && game.Hate(2, 5).Score == home, "030 君主主将同人 " + mode);
            Console.WriteLine($"030 {mode} 52 项，连败 {loss}/{second}/{third}，配合 {direct}，归途 {home}");
        }
        var off = Campaign();
        off.Settings = new() { Homecoming = 0 };
        check(!off.ApplyHomecoming("off", 1, 1, 5, 5, 5) && !off.Hatreds.Any() && !off.History.Any(),
            "030 归途零值无分、无接触、无记录");
        off.Settings.Homecoming = 50;
        check(!off.ApplyHomecoming("off", 1, 1, 5, 5, 5) && off.ApplyHomecoming("on", 1, 1, 5, 5, 5) &&
            off.Hate(1, 5).Score == 50, "030 归途不补领旧事件");
        off.ReconcileHomecomings();
        check(off.People[1].Dislikes.Contains(5), "030 归途手调 50 按阈值登记");
    }

    private static KarmaSettings FallPace() => new()
    {
        KillRelief = 30, AidRelief = 10, FriendRelief = 5, DirectPeace = 10, SharedPeace = 3, Break = 15, BreakAid = 5
    };

    private static void Milder(Action<bool, string> check)
    {
        static KarmaEngine Start()
        {
            var game = World();
            game.Settings = new();
            return game;
        }
        var g = Start();
        check(g.Settings == (FallPace() with
        {
            KillRelief = 20, AidRelief = 7, FriendRelief = 3, DirectPeace = 7, SharedPeace = 2, Break = 10, BreakAid = 3
        }), "029 只变更七项事件扣分");
        g.Hate(1, 5).Score = 60;
        g.Hate(5, 1).Score = 45;
        g.Reconcile();
        g.Apply(new("win", 1, 1, 5, []));
        check(g.Hate(1, 5) is { Score: 40, Revenge: 1, AidRevenge: 0, Active: false } &&
            g.Hate(5, 1) is { Active: true, Revenge: 0 }, "029 击破 60→40 只解除个人厌恶并雪恨");
        g = Start();
        g.Hate(2, 5).Score = 51;
        g.People[1].Likes[0] = 2;
        g.Hate(2, 5).LastLoss = 1;
        g.Reconcile();
        g.Apply(new("aid", 1, 1, 5, [2]));
        check(g.Hate(2, 5) is { Score: 44, Revenge: 1, AidRevenge: 1, Active: false },
            "029 助攻 51→44 记协助雪恨，同场不再代偿");
        g = Start();
        g.People[1].Likes[0] = 2;
        g.Hate(2, 5).Score = 47;
        g.Hate(2, 5).LastLoss = 1;
        g.Reconcile();
        g.Apply(new("friend", 1, 1, 5, []));
        check(g.Hate(2, 5) is { Score: 44, Revenge: 0, Active: false }, "029 好友代偿 47→44 不记个人雪恨");
        g = Start();
        g.Hate(1, 2).Score = g.Hate(2, 1).Score = 51;
        g.Hate(2, 3).Score = g.Hate(3, 2).Score = 46;
        g.Reconcile();
        g.Apply(new("together", 1, 1, 5, [2, 3]));
        foreach (var (a, b) in new[] { (1, 2), (2, 1), (2, 3), (3, 2) })
            check(g.Hate(a, b) is { Score: 44, Revenge: 0, Active: false } && g.Pair(a, b).Bond == 0,
                $"029 直接与共同助攻双向化解，不冒充个人雪恨 {a}→{b}");
        foreach (bool assist in new[] { false, true })
        foreach (string mode in new[] { "保留", "解除", "原生", "锁定", "关闭", "归零" })
        {
            g = Start();
            int delta = assist ? 3 : 10;
            int initial = mode switch { "归零" => 1, "保留" => 40 + delta, _ => 39 + delta };
            var pair = g.Pair(1, 2);
            pair.Bond = initial;
            if (mode == "原生") g.People[1].Likes[0] = 2;
            if (mode == "关闭") g.Settings.Reverse = false;
            g.Reconcile();
            if (mode == "锁定") pair.Locked = true;
            g.People[2].Force = 6;
            g.Apply(new("split", 1, assist ? 3 : 1, 2, assist ? [1] : []));
            int expected = mode switch { "保留" => 40, "解除" => 39, "归零" => 0, _ => initial };
            check(pair.Bond == expected && (mode switch
            {
                "原生" => g.People[1].Likes[0] == 2 && !g.People[2].Likes.Contains(1),
                "解除" or "归零" => Neither(g, 1, 2),
                _ => Friends(g, 1, 2)
            }), $"029 击破旧友情义变化 助攻={assist} {mode}");
        }
        g = Start();
        g.People[1].Likes[0] = 4;
        g.Hate(4, 5).LastLoss = 1;
        foreach (var (a, b) in new[] { (1, 5), (2, 5), (4, 5), (1, 2), (2, 3) }) g.Hate(a, b).Score = 1;
        g.Apply(new("floor", 1, 1, 5, [2, 3]));
        foreach (var (a, b) in new[] { (1, 5), (2, 5), (4, 5), (1, 2), (2, 3) })
            check(g.Hate(a, b) is { Score: 0, Revenge: 0 }, $"029 仇恨最低归零 {a}→{b}");
        Console.WriteLine("029 实际击破 60→40，助攻 51→44，代偿 47→44，合作双方 −7/−2，旧友 −10/−3，40 保留、39 解除和零下限");
    }

    private static KarmaSettings PreviousPace() => FallPace() with
    {
        Loss = 12, Assisted = 4, DuelLoss = 8, Captured = 10, CityLost = 15, Destroyed = 35,
        Direct = 8, Shared = 3, Mutual = 8, CityMerit = 5, DestroyMerit = 10
    };

    private static void NewPace(Action<bool, string> check)
    {
        var game = World();
        game.Settings = new();
        check(FallPace() == (PreviousPace() with
        {
            Loss = 14, Assisted = 5, DuelLoss = 10, Captured = 12, CityLost = 18, Destroyed = 50,
            Direct = 9, Shared = 4, Mutual = 10, CityMerit = 6, DestroyMerit = 12
        }), "027 只改 11 项，保留亲爱 40/39、厌恶 45/44 与消退");
        game.Apply(new("a", 1, 1, 5, [2, 3]));
        check(game.Hate(5, 1).Score == 19 && game.Hate(5, 2).Score == 5 && game.Hate(5, 3).Score == 5 &&
            game.Pair(1, 2).Bond == 9 && game.Pair(2, 3).Bond == 4, "027 围攻、助攻及双向情义");
        game.Apply(new("b", 2, 2, 5, [1]));
        check(game.Pair(1, 2).Bond == 28, "027 首次互助 9+9+10");
        game = World();
        game.Settings = new();
        foreach ((int turn, int score) in new[] { (1, 14), (2, 32), (3, 52) })
        {
            game.Apply(new($"loss{turn}", turn, 5, 1, []));
            check(game.Hate(1, 5).Score == score && game.People[1].Dislikes.Contains(5) == (turn == 3),
                $"027 连败 {turn} 的仇恨为 {score}");
        }
        foreach (string reason in new[] { "在野", "被俘", "原属", "旧主冲突", "亲爱", "转仕", "关闭", "自定", "满员" })
        {
            game = Campaign();
            game.Settings = new();
            var person = game.People[5];
            person.Status = reason == "在野" ? 5 : 6;
            person.Force = reason switch { "转仕" => 6, "原属" => 5, _ => 0 };
            if (reason == "亲爱") person.Likes[0] = 1;
            if (reason == "关闭") game.Settings.Destroyed = 0;
            if (reason == "自定") game.Settings.Destroyed = 26;
            if (reason == "满员") person.Dislikes = [2, 3, 4, 6, 7, 8, 9, 10];
            var present = game.People.ToDictionary(x => x.Key, x => x.Value with
                { Likes = [..x.Value.Likes], Dislikes = [..x.Value.Dislikes] });
            var frame = new Frame(new(100, 500, 200, 201, 10, 20, 200), 120, "A", 2, present,
                present.Keys.ToDictionary(x => x, _ => new byte[0x200]));
            game.ApplyHostility("end", "destroyed", 1, 5, 1, 5, 1, "a", rulerId: 4, allowHatred: reason != "旧主冲突");
            int score = reason switch { "旧主冲突" or "亲爱" or "转仕" or "关闭" => 0, "自定" => 26, _ => 50 };
            bool active = score == 50 && reason != "满员";
            check(game.Hate(5, 1).Score == score && game.Hate(5, 1).Active == active &&
                person.Dislikes.Contains(1) == active && !game.People[1].Dislikes.Contains(5) &&
                game.Pair(1, 4).Bond == 12, "027 厌恶和论功独立 " + reason);
            if (!active) continue;
            var plan = NativeGameReader.PlanKarma(frame, game, id => id * 0x200L);
            check(plan.Edits.Count == 1 && plan.Edits.Single().Id == 5 && plan.Edits.Single().After[16] == 1 &&
                plan.Targets.SetEquals([1]), "027 仅提议原君主厌恶破城主将 " + reason);
        }
        Console.WriteLine("027 11 项推荐、连败 14/32/52、互助 28、原君主零分灭国单向厌恶和保留名单保护");
    }

    private static void Merit(Action<bool, string> check)
    {
        foreach (var reversed in new[] { false, true })
        {
            var game = Campaign();
            game.Settings = new();
            void Siege(string key, string kind, string scene)
                => game.ApplyHostility(key, kind, 1, 5, 1, 5, 12, scene, rulerId: 4);
            Siege("first", reversed ? "destroyed" : "city", "a");
            check(game.Pair(1, 4).Bond == (reversed ? 12 : 6) && game.Hate(5, 1).Score == (reversed ? 50 : 18),
                "025 失城、亡国先后任意，胜方论功和败方加仇分别核对");
            game = Reload(game);
            Siege("second", reversed ? "city" : "destroyed", "a");
            Siege("second", reversed ? "city" : "destroyed", "a");
            check(game.Pair(1, 4) is { Bond: 12, Direct: 0, Reverse: 0, Shared: 0 } &&
                game.Hate(5, 1) is { Score: 50, Active: true }, "025 末城同场补差、跨重启、重读均不叠加");
            Siege("third", "city", "b");
            check(game.Pair(1, 4).Bond == 18 && game.Hate(5, 1).Score == 68,
                "025 另一城可另计");
        }
        foreach (string reason in new[] { "停用", "零值", "君主自己", "不明", "君主失位", "君主换队", "主将换队",
            "死者", "厌恶", "外改", "旧主已死", "旧主转仕", "旧主亲爱", "仅关闭仇恨" })
        {
            var g = Campaign();
            switch (reason)
            {
                case "停用": g.Settings.Cooperate = false; break;
                case "零值": g.Settings.CityMerit = 0; break;
                case "君主失位": g.People[4].Status = 4; break;
                case "君主换队": g.People[4].Force = 6; break;
                case "主将换队": g.People[1].Force = 6; break;
                case "死者": g.People[4].Dead = true; break;
                case "厌恶": g.People[4].Dislikes[0] = 1; break;
                case "外改": g.Pair(4, 1).Conflict = true; break;
                case "旧主已死": g.People[5].Dead = true; break;
                case "旧主转仕": g.People[5].Force = 6; break;
                case "旧主亲爱": g.People[5].Likes[0] = 1; break;
                case "仅关闭仇恨": g.Settings.CityLost = 0; break;
            }
            g.ApplyHostility("city", "city", reason == "君主自己" ? 4 : 1, 5, 1, 5, 1, "first",
                rulerId: reason == "不明" ? 0 : 4);
            int expected = reason is "旧主已死" or "旧主转仕" or "旧主亲爱" or "仅关闭仇恨" ? 5 : 0;
            check(g.Pair(1, 4).Bond == expected && g.Pairs.Values.All(p => p.A != p.B), "025 胜方资格独立核对 " + reason);
            if (reason is "停用" or "零值" or "不明")
                check(g.Hate(5, 1).Score == 15, "025 胜方不论功仍计旧仇 " + reason);
        }
        var succession = Campaign();
        succession.ApplyHostility("first", "city", 1, 5, 1, 5, 1, "last", rulerId: 4);
        succession.People[4].Status = 4;
        succession.People[3].Status = 1;
        foreach (var p in succession.People.Values.Where(p => p.Force == 1)) p.RulerId = 3;
        succession.ApplyHostility("fall", "destroyed", 1, 5, 1, 5, 2, "last", rulerId: 4);
        check(succession.Pair(1, 4).Bond == 5 && succession.Pair(1, 3).Bond == 0 &&
            succession.Hate(5, 1).Score == 35, "025 延迟灭国确认不把功劳给继任者，旧仇可正常补差");
        Console.WriteLine("025/027 胜方攻城+6、灭国总额+12，末城差额、原主、换主与旧仇独立");
    }

    private static KarmaEngine Campaign()
    {
        var game = Fresh();
        game.Settings = PreviousPace();
        foreach (var p in game.People.Values)
        {
            p.RulerId = p.Force == 1 ? 4 : p.Force;
            p.Status = p.RulerId == p.Id ? 1 : 4;
        }
        return game;
    }

    private static void JointCampaigns(Action<bool, string> check)
    {
        var game = Campaign();
        for (int i = 1; i <= 6; ++i)
        {
            int turn = i < 4 ? 1 : i;
            var battle = new KarmaBattle("round" + i, turn, 1, 5, [2, 2]);
            game.Settings.DefeatRuler = 0;
            check(game.Apply(battle) && !game.Apply(battle), "024 同战重放 " + i);
            int expected = i * 8 + (i >= 2 ? 4 : 0) + (i >= 5 ? 5 : 0);
            check(game.Pair(1, 2).Bond == expected, "024 同旬仅第二次额外4，第五次完整配合额外5 " + i);
            game = Reload(game);
        }
        game = Campaign();
        game.Settings.DefeatRuler = 0;
        game.Apply(new("first", 1, 1, 5, [2]));
        game.Apply(new("second", 1, 2, 5, [1]));
        check(game.Pair(1, 2) is { Bond: 28, Rewarded: true }, "024 首次互助与同旬再战同时生效");
        game = Campaign();
        game.Settings.DefeatRuler = 0;
        game.Pair(1, 2).Direct = 4;
        game.Apply(new("partial", 1, 1, 5, [2], false));
        game.Apply(new("co", 1, 3, 5, [2, 1]));
        game.Settings.Cooperate = false;
        game.Apply(new("off", 1, 1, 5, [2]));
        game.Settings.Cooperate = true;
        for (int i = 0; i < 5; i++)
        {
            int before = game.Pair(1, 2).Bond;
            game.Apply(new("valid" + i, 1 + i, 1, 5, [2]));
            check(game.Pair(1, 2).Bond - before == (i == 4 ? 13 : 8),
                "024 旧次数、共同助攻、关闭及无完整证据不能补第五次 " + i);
        }
        foreach (string mode in new[] { "现任", "被俘", "冲突", "冒名", "停用", "零分", "助攻缺失", "无证据" })
        {
            game = Campaign();
            if (mode == "被俘") { game.People[5].Status = 6; game.People[5].Force = 0; }
            if (mode == "冒名") game.People[5].RulerId = 6;
            if (mode == "停用") game.Settings.Cooperate = false;
            if (mode == "零分") game.Settings.DefeatRuler = 0;
            if (mode == "无证据") game.People[5].Status = 4;
            game.Apply(new("ruler", 2, 1, 5, [2], mode != "助攻缺失",
                Forces: new Dictionary<int,int> { [1] = 1, [2] = 1, [5] = 5 },
                LoserRulerId: mode == "被俘" ? 5 : mode == "冲突" ? 6 : 0));
            check(game.Pair(1, 2).Bond == (mode is "现任" or "被俘" ? 14 : mode == "停用" ? 0 : 8),
                "024 击破敌主 " + mode);
        }
        foreach (string mode in new[] { "双仇", "单仇", "复仇较高", "协力较高", "无助攻" })
        {
            game = Campaign();
            game.Settings.DefeatRuler = 0;
            game.Hate(1, 5).Score = 45;
            game.Hate(1, 5).Feud = true;
            if (mode != "单仇") { game.Hate(2, 5).Score = 45; game.Hate(2, 5).Feud = true; }
            if (mode == "复仇较高") game.Settings.Bonus = 9;
            if (mode == "协力较高") game.Settings.DefeatRuler = 10;
            game.Apply(new("foe", 3, 1, 5, [2], mode != "无助攻"));
            int extra = mode switch { "复仇较高" => 9, "协力较高" => 10, "双仇" => 6, _ => 3 };
            check(game.Pair(1, 2).Bond == 8 + extra && !game.Hate(1, 5).Feud && !game.Hate(2, 5).Feud,
                "024 按战前仇敌、额外只取最高 " + mode);
        }
        foreach (string mode in new[] { "交锋", "反向", "单挑", "仅助攻", "零分" })
        {
            game = Campaign();
            game.Settings.DefeatRuler = 0;
            game.People[2].Force = 6;
            if (mode == "单挑") game.ApplyHostility("duel", "duel", 1, 2, 1, 6, 1);
            else if (mode == "仅助攻") game.Apply(new("assisted", 1, 3, 2, [1]));
            else if (mode == "反向") game.Apply(new("reverse", 1, 2, 1, []));
            else game.Apply(new("direct", 1, 1, 2, []));
            if (mode == "零分") game.Settings.FormerRival = 0;
            game.People[2].Force = 1;
            game.People[2].RulerId = 4;
            game.Apply(new("unite", 2, 1, 5, [2]));
            int first = mode is "交锋" or "反向" ? 13 : 8;
            check(game.Pair(1, 2).Bond == first, "024 昔日敌手需亲身交锋 " + mode);
            game = Reload(game);
            game.Apply(new("twice", 3, 1, 5, [2]));
            check(game.Pair(1, 2).Bond == first + 8, "024 昔日敌手同对只一次 " + mode);
        }
        Console.WriteLine("024 同旬第二次+4、第五次有效+5、击破君主+6、同仇敌忾+6、昔日敌手+5，额外取高");
    }

    private static void BondChannels(Action<bool, string> check)
    {
        var game = Fresh();
        void Duo(string key, int month, int actor = 1, int helper = 2)
        {
            game.Advance(month);
            game.Apply(new(key, 3 * month, actor, 5, [helper]));
        }

        Duo("m0", 0);
        check(game.Pair(1, 2).Bond == 8, "021 首次配合无额外");
        game = Reload(game);
        Duo("m1", 1);
        Console.WriteLine($"021 连续两月同一搭档，情义合计 {game.Pair(1, 2).Bond}，预期18");
        check(game.Pair(1, 2).Bond == 18 && game.History.Any(e => e.Key == "m1" && e.Reason.Contains("连续配合")),
            "021 连续两月 +2，跨重载");
        Duo("m1", 1);
        Duo("m1-again", 1);
        check(game.Pair(1, 2) is { Direct: 3, Bond: 26 }, "021 重读不结算、本月第二场无额外");
        Duo("m6", 6);
        check(game.Pair(1, 2).Bond == 34, "021 间隔五月无额外");
        Duo("m12", 12);
        check(game.Pair(1, 2).Bond == 45 && Friends(game, 1, 2) &&
            game.History.Any(e => e.Reason.Contains("久别再战")), "021 恰好六月 +3 并建立亲爱");
        Duo("m13", 13, 2, 1);
        check(game.Pair(1, 2) is { Bond: 63, Reverse: 1, Rewarded: true }, "021 换主将连续配合与首次互助并存");

        game = Fresh();
        Duo("m0", 0);
        game.Advance(5);
        game.Apply(new("co", 15, 3, 5, [1, 2]));
        Duo("m6", 6);
        check(game.Pair(1, 2) is { Bond: 22, Direct: 2, Shared: 1 }, "021 共同助攻不冒充直接配合月份");
        game = Fresh();
        Duo("m0", 0);
        game.Advance(1);
        game.Apply(new("missing", 3, 1, 5, [2], false));
        check(game.Pair(1, 2).Bond == 16, "021 不完整助攻不结算额外");
        Duo("complete", 1);
        check(game.Pair(1, 2).Bond == 26, "021 不完整场次不消耗本月首次");
        foreach (string reason in new[] { "停用", "零值", "外改", "厌恶", "死亡", "同势力外", "无效", "缺员" })
        {
            game = Fresh();
            Duo("m0", 0);
            switch (reason)
            {
                case "停用": game.Settings.Cooperate = false; break;
                case "零值": game.Settings.Consecutive = 0; break;
                case "外改": game.Pair(1, 2).Conflict = true; break;
                case "厌恶": game.People[2].Dislikes[0] = 1; break;
                case "死亡": game.People[2].Dead = true; break;
                case "同势力外": game.People[2].Force = 6; break;
                case "无效": game.People[2].Available = false; break;
                case "缺员": game.People[2].Missing = true; break;
            }
            Duo("m1", 1);
            check(game.Pair(1, 2).Bond <= 16 && !game.History.Any(e => e.Reason.Contains("连续配合")),
                "021 连续配合拒绝 " + reason);
        }

        game = Fresh();
        game.Apply(new("loss", 1, 5, 1, []));
        game.Apply(new("support", 2, 1, 5, [3, 2, 3]));
        check(game.Pair(1, 2).Bond == 12 && game.Pair(1, 3).Bond == 8 && game.Pair(2, 3).Bond == 3 &&
            game.History.Count(e => e.Reason.Contains("助友雪耻")) == 1, "021 多名合格助攻仅最小编号雪耻");
        foreach (string reason in new[] { "重叠", "复仇高", "连续高", "同月第二场", "已偿", "停用", "零值", "无证据" })
        {
            game = Fresh();
            game.Settings.KillRelief = 0;
            if (reason is "重叠" or "复仇高" or "连续高" or "同月第二场") Duo("before", 0);
            if (reason != "同月第二场") game.Advance(1);
            int count = reason is "重叠" or "复仇高" or "连续高" ? 3 : 1;
            for (int i = 0; i < count; ++i) game.Apply(new("loss" + i, i + 1, 5, 1, []));
            if (reason == "已偿") game.Apply(new("friend", 4, 3, 5, []));
            if (reason == "停用") game.Settings.Friends = false;
            if (reason == "零值") game.Settings.HelpRevenge = 0;
            if (reason == "复仇高") game.Settings.Bonus = 7;
            if (reason == "连续高") game.Settings.Consecutive = 8;
            int before = game.Pair(1, 2).Bond;
            game.Apply(new("help", 5, 1, 5, [2], reason != "无证据"));
            int extra = reason switch { "重叠" => 4, "复仇高" => 7, "连续高" => 8, _ => 0 };
            check(game.Pair(1, 2).Bond == before + 8 + extra, $"021 助友雪耻只取最高 {reason}");
            if (extra == 0) continue;
            game = Reload(game);
            game.Apply(new("other", 6, 4, 5, []));
            check(game.Pair(1, 4).Bond == 0, "021 已偿旧败不能被其他战友重复代偿 " + reason);
        }
        Console.WriteLine("021 连续+2、久别+3、助友雪耻+4，首场限制与重复、复仇取高、旧败消费通过");
        SharedDefeats(check);
        FriendVictories(check);
        TimedVictories(check);
    }

    private static void TimedVictories(Action<bool, string> check)
    {
        var at = new DateTimeOffset(2026, 12, 21, 15, 0, 0, TimeSpan.Zero);
        foreach (int delta in new[] { -1, 0, 1 })
        {
            var game = Fresh();
            game.Apply(new("loss", 5, 5, 2, [], ObservedAt: at));
            game = Reload(game);
            game.People[5].Force = 0;
            check(game.ApplyHostility("delayed", "capture", 1, 5, 1, 5, 5, observedAt: at.AddSeconds(delta)) &&
                game.Pair(1, 2).Bond == (delta > 0 ? 6 : 0) && game.Hate(5, 1).Score == 10,
                "023 抓捕已脱原势力，只能代偿事发前的真实旧败 " + delta);
            if (delta > 0) continue;
            game.ApplyHostility("later", "capture", 1, 5, 1, 5, 6, observedAt: at.AddSeconds(3));
            check(game.Pair(1, 2).Bond == 6, "023 迟到事件未占用未来旧败");
        }
        var history = Fresh();
        history.Apply(new("loss", 5, 5, 2, []));
        history.Apply(new("own", 6, 2, 5, []));
        history.ApplyHostility("lost-duel", "duel", 5, 2, 5, 1, 7);
        history.ApplyHostility("fight", "duel", 1, 5, 1, 5, 8);
        check(history.Hate(2, 5).Score == 8 && history.Pair(1, 2).Bond == 0,
            "023 亲手雪恨归零后新单挑失利不复活旧败");
        history = Fresh();
        history.People[1].Dislikes[0] = 2;
        history.Apply(new("newer", 8, 5, 1, [], ObservedAt: at.AddSeconds(2)));
        history.Apply(new("older", 8, 5, 2, [], ObservedAt: at.AddSeconds(1)));
        history = Reload(history);
        history.Apply(new("last", 8, 5, 3, [], ObservedAt: at.AddSeconds(3)));
        check(history.Pair(1, 3).Bond == 3 && history.Pair(2, 3).Bond == 0,
            "022 最近败将按观察时间选取，不按迟到顺序");
        Console.WriteLine("022–023 观察时间、迟到抓捕、势力归零、旧败失效和最近败将通过");
    }

    private static KarmaEngine Reload(KarmaEngine game) =>
        JsonSerializer.Deserialize<KarmaEngine>(JsonSerializer.Serialize(game))!;

    private static void SharedDefeats(Action<bool, string> check)
    {
        var game = Fresh();
        game.People[1].Dislikes[0] = 2;
        game.Apply(new("first", 2, 5, 1, []));
        game.Apply(new("recent", 2, 5, 2, []));
        game = Reload(game);
        game.Apply(new("third", 2, 5, 3, [], false));
        check(game.Pair(2, 3) is { Bond: 3, Direct: 0, Reverse: 0, Shared: 0, Rewarded: false } &&
            game.Pair(1, 3).Bond == 0 && game.Pair(1, 2).Bond == 0 &&
            game.History.Count(e => e.Reason.Contains("同袍共患难")) == 1,
            "022 取同旬最近合格败将，助攻缺失仍可确认，跨重载");
        game = Reload(game);
        game.Apply(new("fourth", 2, 5, 4, []));
        game.Apply(new("fifth", 2, 5, 7, []));
        check(game.Pair(1, 4).Bond == 3 && game.History.Count(e => e.Reason.Contains("同袍共患难")) == 2,
            "022 剔除同旬已获奖两人，无人合格时不发");
        game.Apply(new("again-a", 3, 5, 2, []));
        game.Apply(new("again-b", 3, 5, 3, []));
        check(game.Pair(2, 3).Bond == 6 && !game.Apply(new("again-b", 3, 5, 3, [])),
            "022 跨旬重新生效且不重放");
        foreach (string mode in new[] { "正常", "关闭结怨", "关闭为友", "不开配合", "零分", "助攻败绩", "非同旬",
            "非同敌", "同人", "临时", "转仕", "战时异势力", "现已转仕", "缺员", "死亡", "无效", "外改",
            "厌恶", "亲敌", "本场参战", "与敌冲突" })
        {
            game = Fresh();
            if (mode == "关闭结怨") game.Settings.Defeat = false;
            if (mode == "关闭为友") game.Settings.Friends = false;
            if (mode == "不开配合") game.Settings.Cooperate = false;
            if (mode == "零分") game.Settings.SharedDefeat = 0;
            if (mode == "助攻败绩") game.People[6].Force = 5;
            if (mode == "转仕") game.People[1].Force = 6;
            int first = mode == "临时" ? 4032 : 1;
            if (mode == "临时") game.People[first] = new(first, "贼将", 1);
            var forces = mode == "战时异势力" ? new Dictionary<int, int> { [1] = 6 } : null;
            game.Apply(new("one", 10, mode == "助攻败绩" ? 6 : 5, first, mode == "助攻败绩" ? [5] : [], Forces: forces));
            switch (mode)
            {
                case "转仕": game.People[1].Force = 1; break;
                case "现已转仕": game.People[1].Force = 6; break;
                case "外改": game.Pair(1, 2).Conflict = true; break;
                case "与敌冲突": game.Hate(1, 5).Conflict = true; break;
                case "亲敌": game.People[5].Likes[0] = 1; break;
                case "厌恶": game.People[2].Dislikes[0] = 1; break;
                case "无效": game.People[1].Available = false; break;
                case "死亡": game.People[1].Dead = true; break;
                case "缺员": game.People[1].Missing = true; break;
            }
            game.Apply(new("two", mode == "非同旬" ? 11 : 10, mode == "非同敌" ? 6 : 5, mode == "同人" ? 1 : 2,
                [], Witnesses: mode == "本场参战" ? [1] : null));
            int expected = mode is "正常" or "关闭结怨" or "关闭为友" ? 3 : 0;
            check(game.Pair(first, 2).Bond == expected && game.History.Count(e => e.Reason.Contains("同袍共患难")) == expected / 3,
                "022 同袍共患难 " + mode);
        }
        Console.WriteLine("022 同旬同敌、最近一人+3、两人限一次，阵营、冲突、参战与跨旬保护通过");
    }

    private static void FriendVictories(Action<bool, string> check)
    {
        foreach (string kind in new[] { "duel", "capture" })
        {
            int points = kind == "duel" ? 4 : 6;
            string label = kind == "duel" ? "单挑代友" : "抓捕代友";
            var game = Fresh();
            game.Apply(new("loss1", 1, 5, 2, []));
            game.Apply(new("loss2", 2, 5, 2, []));
            game.Apply(new("loss3", 3, 5, 3, []));
            game.Apply(new("other", 4, 6, 2, []));
            game = Reload(game);
            check(game.ApplyHostility("revenge", kind, 1, 5, 1, 5, 5) &&
                !game.ApplyHostility("revenge", kind, 1, 5, 1, 5, 5) &&
                game.Pair(1, 2).Bond == points && game.Pair(1, 3).Bond == 0 &&
                game.Pair(1, 2) is { Direct: 0, Reverse: 0, Shared: 0, Rewarded: false } &&
                game.Hate(2, 5) is { Score: 28, Streak: 2, Revenge: 0 } &&
                game.History.Any(e => e.Reason.Contains(label) && e.After - e.Before == points),
                "023 优先最高仇恨，不虚增协作或连败 " + kind);
            game = Reload(game);
            game.ApplyHostility("new-event", kind == "duel" ? "capture" : "duel", 1, 6, 1, 6, 5);
            game.Apply(new("same-turn", 5, 1, 6, []));
            check(game.Pair(1, 2).Bond == points, "023 三类代友同对同旬仅一次 " + kind);
            game.Apply(new("next-turn", 6, 1, 6, []));
            check(game.Pair(1, 2).Bond == points + 5, "023 下一旬可代偿另一笔未用旧败 " + kind);
            game.Apply(new("another", 7, 4, 5, []));
            check(game.Pair(2, 4).Bond == 0 && game.Pair(3, 4).Bond == 5, "023 已偿旧败不再触发且可选下一人 " + kind);
            foreach (string mode in new[] { "零值", "停配合", "停为友", "无败绩", "已偿", "无仇", "缺员", "反目",
                "转仕", "外改", "无效", "敌友", "旧败者亲敌", "不依赖击破分值" })
            {
                game = Fresh();
                if (mode == "无败绩") game.Hate(2, 5).Score = 28;
                else game.Apply(new("loss", 1, 5, 2, []));
                switch (mode)
                {
                    case "零值":
                        if (kind == "duel") game.Settings.DuelAvenge = 0;
                        else game.Settings.CaptureAvenge = 0;
                        break;
                    case "停配合": game.Settings.Cooperate = false; break;
                    case "停为友": game.Settings.Friends = false; break;
                    case "无仇": game.Hate(2, 5).Score = 0; break;
                    case "已偿": game.Apply(new("repaid", 2, 3, 5, [])); break;
                    case "缺员": game.People[2].Missing = true; break;
                    case "反目": game.People[2].Dislikes[0] = 1; break;
                    case "转仕": game.People[2].Force = 6; break;
                    case "外改": game.Pair(1, 2).Conflict = true; break;
                    case "无效": game.People[2].Available = false; break;
                    case "敌友": game.People[1].Likes[0] = 5; break;
                    case "旧败者亲敌": game.People[2].Likes[0] = 5; break;
                    case "不依赖击破分值": game.Settings.AvengeBond = 0; break;
                }
                game.ApplyHostility("win", kind, 1, 5, 1, 5, 3);
                check(game.Pair(1, 2).Bond == (mode == "不依赖击破分值" ? points : 0),
                    $"023 {kind} 保护 {mode}");
            }
        }
        Console.WriteLine("023 单挑代友+4、抓捕代友+6，三类共用同一旧败和同对同旬限额");
    }


    private static void Hostility(Action<bool, string> check)
    {
        var game = World();
        game.Settings = PreviousPace();
        game.Apply(new("surrounded", 1, 1, 5, [2, 3]));
        Console.WriteLine($"017 围攻击破，首败仇恨 {game.Hate(5, 1).Score}，建立 {game.Settings.HateAt}，解除 {game.Settings.UnhateAt}");
        check(game.Settings.HateAt == 45 && game.Settings.UnhateAt == 44, "017 保留原厌恶门槛");
        check(game.Hate(5, 1).Score == 17, "017 明确三支围攻首败时对主将仇恨 12+5");
        check(!game.Apply(new("surrounded", 1, 1, 5, [2, 3])), "017 围攻重读");
        game.Apply(new("second", 2, 1, 5, [2, 2, 6]));
        check(game.Hate(5, 1).Score == 33 && game.Hate(5, 2).Score == 12 &&
            game.Hate(5, 2).Against == 2, "017 助攻重复额外4，不重复计算或跨势力围攻");
        game = Fresh();
        game.Apply(new("incomplete", 1, 1, 5, [2, 3], false));
        check(game.Hate(5, 1).Score == 12, "017 缺失完整证据不判围攻");
        game = Fresh();
        for (int turn = 1; turn <= 4; turn++)
        {
            game.Apply(new($"loss-{turn}", turn, 5, 1, []));
            int expected = new[] { 12, 28, 46, 72 }[turn - 1];
            check(game.Hate(1, 5).Score == expected && game.People[1].Dislikes.Contains(5) == (turn >= 3),
                $"017 仇敌额外8仅在开战前已成仇时，连败{turn}为{expected}");
        }
        game = Fresh();
        for (int turn = 1; turn <= 5; turn++)
            game.Apply(new($"both-{turn}", turn, turn % 2 == 1 ? 1 : 5, turn % 2 == 1 ? 5 : 1, []));
        check(game.History.Count(e => e.Reason.Contains("首次互败")) == 2 &&
            game.History.Where(e => e.Reason.Contains("首次互败")).All(e => e.After - e.Before == 5),
            "017 互败同对每方向仅一次");
        foreach (string mode in new[] { "旧搭档", "无配合", "外改", "原生", "动态", "锁定", "关闭反转", "关闭击破" })
        {
            game = Fresh();
            var pair = game.Pair(1, 2);
            pair.Direct = mode == "无配合" ? 0 : 1;
            pair.Bond = mode is "动态" or "锁定" ? 40 : 15;
            if (mode == "原生") game.People[1].Likes[1] = 2;
            if (mode == "外改") pair.Conflict = true;
            if (mode == "关闭反转") game.Settings.Reverse = false;
            if (mode == "关闭击破") game.Settings.Defeat = false;
            game.Reconcile();
            pair.Locked = mode == "锁定";
            game.People[2].Force = 2;
            game.Apply(new("fallout", 1, 1, 2, []));
            int expected = mode switch { "旧搭档" => 22, "动态" => 10, "锁定" or "原生" or "关闭击破" => 0, _ => 12 };
            check(game.Hate(2, 1).Score == expected && (mode != "锁定" || Friends(game, 1, 2)) &&
                (mode != "原生" || game.People[1].Likes[1] == 2), "017 反目旧关系保护 " + mode);
        }
        Console.WriteLine("017 围攻+5、重复助攻+4、互败+5、复仇失败+8、搭档反目+10，普通连败12/28/46/72");
        game = Fresh();
        game.Pair(1, 2).Bond = game.Hate(3, 5).Score = 60;
        game.Reconcile();
        for (int month = 1; month <= 26; ++month)
        {
            game.Advance(month);
            int points = 60 - Math.Clamp(month - 12, 0, 12) - Math.Max(0, month - 24) * 2;
            check(game.Pair(1, 2).Bond == points && game.Hate(3, 5).Score == points &&
                game.People[3].Dislikes.Contains(5) == (points >= 45), $"020 第{month}月仇恨情义 {points}");
        }
        check(game.History.Count(e => e.Reason == "自然消退") == 28, "020 不产生首年空消退记录");
        game = Fresh();
        game.Pair(1, 2).Bond = game.Hate(3, 5).Score = 40;
        game.Advance(24, false);
        game.Advance(36);
        check(game.Pair(1, 2).Bond == 40 && game.Hate(3, 5).Score == 40 && game.Clock == 12,
            "020 空档月份不追扣");
        Console.WriteLine("020 亲爱和仇恨初始60，第12/13/24/25/26月为60/59/48/46/44，暂停不追扣");
        HostilityEvents(check);
    }

    private static KarmaEngine Fresh()
    {
        var game = World();
        game.Settings = PreviousPace() with { RepeatDirect = 0, FifthDirect = 0, DefeatRuler = 0, CommonFoe = 0,
            FormerRival = 0, CityMerit = 0, DestroyMerit = 0, Recruit = 0, Promote = 0 };
        return game;
    }

    private static KarmaSettings BeforeHostility() => PreviousPace() with
    {
        RepeatDirect = 0, FifthDirect = 0, DefeatRuler = 0, CommonFoe = 0, FormerRival = 0,
        CityMerit = 0, DestroyMerit = 0, Recruit = 0, Promote = 0,
        Consecutive = 0, Reunion = 0, HelpRevenge = 0, SharedDefeat = 0, DuelAvenge = 0, CaptureAvenge = 0,
        DuelLoss = 0, Captured = 0, DuelRepeat = 0, CaptureRepeat = 0, AssistRepeat = 0,
        Surrounded = 0, MutualLoss = 0, FailedRevenge = 0, Betrayal = 0, FriendDuel = 0,
        FriendCapture = 0, FriendKilled = 0, PartnerKilled = 0, CityLost = 0, Destroyed = 0,
        Independence = 0, Emperor = 0, Early = 1, Middle = 2, Late = 3
    };

    private static void HostilityEvents(Action<bool, string> check)
    {
        var game = Fresh();
        game.People[2].Likes[0] = 1;
        game.People[3].Likes[0] = 1;
        foreach (var (key, kind, expected, related) in new[]
        {
            ("d1", "duel", 8, 3), ("d2", "duel", 22, 6),
            ("c1", "capture", 32, 12), ("c2", "capture", 52, 18)
        })
        {
            check(game.ApplyHostility(key, kind, 5, 1, 5, 1) && !game.ApplyHostility(key, kind, 5, 1, 5, 1) &&
                game.Hate(1, 5).Score == expected && game.Hate(2, 5).Score == related &&
                game.Hate(3, 5).Score == 0 && game.Hate(5, 1).Score == 0 &&
                game.People[1].Dislikes.Contains(5) == (expected >= 45), "018 真实交锋、重复交锋及单人连带 " + key);
            game = JsonSerializer.Deserialize<KarmaEngine>(JsonSerializer.Serialize(game))!;
        }
        check(game.Hate(1, 5) is { LastLoss: -1, Streak: 0, Losses: 0, Wins: 0, Revenge: 0 } &&
            game.Hate(5, 1).Wins == 0 && !game.Pairs.Any(), "018 不污染连败、击破、代友凭据与配合");
        var history = KarmaQuery.Rows(game, "关系动态");
        foreach (var (label, delta) in new[] { ("单挑落败", 8), ("被俘", 10), ("再输单挑", 6), ("再遭抓捕", 10),
            ("亲友单挑落败", 3), ("亲友被俘", 6) })
            check(history.Any(r => r.详情 == label && r.状态.Contains($"仇恨值 +{delta}")), "018 动态实分 " + label);
        game = Fresh();
        game.People[1].Force = 0;
        check(game.ApplyHostility("c", "capture", 5, 1, 5, 1) && game.Hate(1, 5).Score == 10 &&
            !game.ApplyHostility("d", "duel", 5, 1, 5, 1), "018 已俘脱离势力只认原势力证据");
        foreach (string reason in new[] { "好友", "失踪", "同势力", "缺势力", "换队", "死亡", "外改", "隔离", "未知" })
        {
            game = Fresh();
            int target = 1;
            switch (reason)
            {
                case "好友": game.People[5].Likes[0] = 1; break;
                case "失踪": game.People[1].Missing = true; break;
                case "同势力": game.People[1].Force = 5; break;
                case "换队": game.People[1].Force = 2; break;
                case "死亡": game.People[1].Dead = true; break;
                case "外改": game.Hate(5, 1).Conflict = true; break;
                case "隔离": target = 4038; game.People[target] = new(target, "贼将", 1); break;
            }
            foreach (string kind in new[] { "duel", "capture", "independence" })
                check(!game.ApplyHostility(kind, reason == "未知" ? "draw" : kind, 5, target, 5,
                    reason == "同势力" ? 5 : reason == "缺势力" ? 0 : 1) && game.History.Count == 0, $"018/019 {kind} 拒绝{reason}");
        }
        foreach (bool same in new[] { false, true })
        {
            game = Fresh();
            game.People[2].Likes[0] = 1;
            game.Pair(1, same ? 2 : 3).Shared = 1;
            game.Pair(1, same ? 2 : 3).Bond = 15;
            game.People[1].Dead = true;
            check(game.ApplyHostility("death", "death", 5, 1, 5, 1) && game.Hate(2, 5).Score == 30 &&
                game.Hate(3, 5).Score == (same ? 0 : 16) && game.Hate(1, 5).Score == 0, "018 亲友战友被杀仅取高 " + same);
        }
        game = Fresh();
        game.Pair(1, 2).Bond = 40;
        game.Pair(1, 2).Direct = 1;
        game.Reconcile();
        game.People[1].Dead = true;
        game.Reconcile();
        check(Neither(game, 1, 2) && game.ApplyHostility("dead", "death", 5, 1, 5, 1) &&
            game.Hate(2, 5).Score == 30, "018 死亡先解除亲爱后仍能按原关系取高");
        foreach (bool reversed in new[] { false, true })
        {
            game = Fresh();
            game.ApplyHostility("fall1", reversed ? "destroyed" : "city", 5, 1, 5, 1, 1, "last");
            check(game.Hate(1, 5).Score == (reversed ? 35 : 15), "018 失城或灭国首次记分");
            game = JsonSerializer.Deserialize<KarmaEngine>(JsonSerializer.Serialize(game))!;
            game.ApplyHostility("fall2", reversed ? "city" : "destroyed", 5, 1, 5, 1, 2, "last");
            check(game.Hate(1, 5).Score == 35, "018 同场末城与灭国不论顺序取高、跨重启");
            game.ApplyHostility("next", "city", 5, 1, 5, 1, 3, "another");
            check(game.Hate(1, 5).Score == 50, "018 另一场失城仍可单计");
        }
        game = Fresh();
        check(game.ApplyHostility("found", "independence", 5, 1, 5, 1) && game.Hate(1, 5).Score == 30 &&
            !game.ApplyHostility("found", "independence", 5, 1, 5, 1), "019 自立旧主单向记仇并去重");
        check(!game.ApplyHostility("emp", "emperor", 5, 1, 5, 1), "019 仇恨未达仇敌不能普遍记仇");
        game.People[1].Dislikes[3] = 5;
        check(game.ApplyHostility("emp2", "emperor", 5, 1, 5, 1) && game.Hate(1, 5).Score == 45 &&
            game.People[1].Dislikes[3] == 5 && !game.Hate(1, 5).Active, "019 敌主记仇，原厌恶不接管");
        game = Fresh();
        game.Settings = BeforeHostility();
        foreach (string kind in new[] { "duel", "capture", "city", "destroyed", "independence" })
            game.ApplyHostility(kind, kind, 5, 1, 5, 1);
        game.Settings = new();
        check(!game.ApplyHostility("duel", "duel", 5, 1, 5, 1) && game.Hate(1, 5).Score == 0,
            "018/019 关闭后不补算");
        Console.WriteLine("018 旧版自定义单挑 8/22、接续被俘32/52，亲友战友重叠取30，末城与灭国同场取35；019 自立30、敌主称帝15");
    }

    private static void Balance(Action<bool, string> check)
    {
        var g = World();
        g.Settings = BeforeHostility();
        check(g.Settings == (CompactDefaults() with { Loss = 12, Assisted = 4, Second = 4, Third = 6, Direct = 8,
            Mutual = 8, Shared = 3, PartnerHate = 3, AvengeBond = 5, UnhateAt = 44, UnlikeAt = 39 }), "014 推荐参数");
        foreach ((int turn, int score) in new[] { (1, 12), (2, 28), (3, 46) })
        {
            g.Apply(new($"loss{turn}", turn, 5, 1, []));
            check(g.Hate(1, 5).Score == score && g.People[1].Dislikes.Contains(5) == (turn == 3), $"014 连败 {turn}");
        }
        Console.WriteLine($"014 连败三次，仇恨 {g.Hate(1, 5).Score}，厌恶 {g.People[1].Dislikes.Contains(5)}");
        g.Pair(2, 3).Bond = 40;
        g.Reconcile();
        check(Friends(g, 2, 3), "016 等于 40 建立亲爱");
        g.Advance(7);
        Console.WriteLine($"016 亲爱 40→{g.Pair(2, 3).Bond}，双向保留 {Friends(g, 2, 3)}");
        check(g.Hate(1, 5).Score == 45 && g.People[1].Dislikes.Contains(5) &&
            g.Pair(2, 3).Bond == 39 && Neither(g, 2, 3), "016 第七月 45 保留、39 解除");
        g.Advance(8);
        check(g.Hate(1, 5).Score == 44 && !g.People[1].Dislikes.Contains(5) &&
            !g.Hate(1, 5).Feud && g.Hate(1, 5).Revenge == 0, "016 自然消退到44解除且不算雪恨");
        foreach (bool mutual in new[] { false, true })
        {
            g = World();
            g.Settings = BeforeHostility();
            for (int turn = 1; turn <= 5; ++turn)
            {
                int winner = mutual && turn % 2 == 0 ? 2 : 1;
                g.Apply(new($"team{turn}", turn, winner, 5, [3 - winner, 3]));
                int bond = turn * 8 + (mutual && turn > 1 ? 8 : 0);
                check(g.Pair(1, 2).Bond == bond && Friends(g, 1, 2) == (bond >= 40) &&
                    g.Hate(5, 3).Score == turn * 4 && (turn != 1 || g.Pair(2, 3).Bond == 3),
                    $"014 互助={mutual} 第{turn}战情义 {bond}");
            }
        }
        Console.WriteLine("014 推荐 12/28/46，单向五战、交替四战达亲爱，助攻4、共同3");
    }

    private static void NewChannels(Action<bool, string> check)
    {
        static KarmaEngine Fresh()
        {
            var game = World();
            game.Settings = BeforeHostility();
            return game;
        }
        static void Partner(KarmaEngine game, int id, int score)
        {
            game.Pair(1, id).Direct = 1;
            game.Pair(1, id).Bond = score;
        }
        var g = Fresh();
        g.Apply(new("team", 1, 1, 6, [2]));
        var lost = new KarmaBattle("lost", 2, 5, 1, []);
        check(g.Apply(lost) && !g.Apply(lost) && g.Hate(2, 5).Score == 3 && g.Hate(2, 5).LastLoss < 0 &&
            g.Hate(2, 5).Losses == 0 && g.Pair(1, 2).Bond == 8, "015 战友连带不伪造本人战败或重复入账");
        check(KarmaQuery.Rows(g, "关系动态").Any(r => r.A == 2 && r.B == 5 &&
            r.详情.Contains("战友连带") && r.状态.Contains("仇恨值 +3")), "015 战友连带正分可信");
        g.People[2].Likes[0] = 1;
        g.Settings.Witness = 7;
        g.Apply(lost with { Key = "friend" });
        check(g.Hate(2, 5).Score == 3, "015 同旬较小好友连带不叠加");
        g.Apply(lost with { Key = "witness", Witnesses = [2] });
        check(g.Hate(2, 5).Score == 7, "015 参战连带仅补差至 7");
        g.Apply(lost with { Key = "later", Turn = 3 });
        check(g.Hate(2, 5).Score == 10, "015 次旬重新取高");
        g = Fresh();
        Partner(g, 4, 25);
        Partner(g, 3, 25);
        Partner(g, 2, 21);
        g.Apply(lost);
        check(g.Hate(3, 5).Score == 3 && g.Hate(2, 5).Score == 0 && g.Hate(4, 5).Score == 0,
            "015 情义最高的唯一一人，同分选小编号");
        foreach (string reason in new[] { "无合作", "零分", "死亡", "缺席", "换队", "亲爱胜者", "仇敌", "外改", "临时兵" })
        {
            g = Fresh();
            int id = reason == "临时兵" ? 4038 : 2;
            if (id != 2) g.People[id] = new(id, "乌桓贼徒", 1);
            Partner(g, id, 25);
            Partner(g, 3, 9);
            switch (reason)
            {
                case "无合作": g.Pair(1, id).Direct = 0; break;
                case "零分": g.Pair(1, id).Bond = 0; break;
                case "死亡": g.People[id].Dead = true; break;
                case "缺席": g.People[id].Missing = true; break;
                case "换队": g.People[id].Force = 6; break;
                case "亲爱胜者": g.People[5].Likes[1] = id; break;
                case "仇敌": g.People[id].Dislikes[2] = 1; break;
                case "外改": g.Pair(1, id).Conflict = true; break;
            }
            g.Apply(lost);
            check(g.Hate(3, 5).Score == 3 && !g.Hatreds.Values.Any(h => h.A == id && h.B == 5 && h.Score > 0),
                $"015 战友候补 {reason}");
        }
        // 一个真实败绩只奖一次，新增败绩不突破同旬同一对的限制。
        g = Fresh();
        g.Apply(new("loss2", 1, 5, 2, []));
        var win = new KarmaBattle("avenge", 2, 1, 5, []);
        check(g.Apply(win) && !g.Apply(win) && g.Pair(1, 2) is { Bond: 5, Direct: 0, Reverse: 0, Shared: 0, Rewarded: false } &&
            g.Hate(2, 5).Score == 12 && g.Hate(2, 5).Revenge == 0, "015 代友复仇仅加情义不伪造合作和雪恨");
        check(KarmaQuery.Rows(g, "关系动态").Any(r => r.A == 1 && r.B == 2 &&
            r.详情.Contains("代友复仇") && r.状态.Contains("亲爱值 +5")), "015 代友复仇可追溯");
        g = JsonSerializer.Deserialize<KarmaEngine>(JsonSerializer.Serialize(g))!;
        g.Apply(win with { Key = "again", Turn = 3 });
        check(g.Pair(1, 2).Bond == 5, "015 跨旬重载同一败绩不重复领奖");
        g.Apply(new("another", 4, 5, 2, []));
        g.Apply(win with { Key = "next", Turn = 4 });
        g.Apply(new("twice", 4, 5, 2, []));
        g.Apply(win with { Key = "limit", Turn = 4 });
        check(g.Pair(1, 2).Bond == 10, "015 新败绩可再获奖，同对同旬仅一次");
        g = Fresh();
        g.Apply(new("old", 1, 5, 2, []));
        g.Apply(new("recent", 1, 5, 3, []));
        g.Apply(win);
        check(g.Pair(1, 3).Bond == 5 && g.Pair(1, 2).Bond == 0, "015 同分按最近一次战败优先");
        foreach (string reason in new[] { "资料不足", "缺席助攻", "胜者死亡", "败者缺席", "候选不可用", "临时兵", "已隔离" })
        {
            g = Fresh();
            int id = reason is "临时兵" or "已隔离" ? 4038 : 2;
            if (id != 2) g.People[id] = new(id, "战友", 1);
            g.Apply(new("seed", 1, 5, id, []));
            switch (reason)
            {
                case "胜者死亡": g.People[1].Dead = true; break;
                case "败者缺席": g.People[5].Missing = true; break;
                case "候选不可用": g.People[2].Available = false; break;
                case "临时兵": g.People[id] = new(id, "贼将", 1); break;
                case "已隔离": g.People[id].Quarantined = true; break;
            }
            g.Apply(win with { Complete = reason != "资料不足", Assists = reason == "缺席助攻" ? [18] : [] });
            check(!g.Pairs.Values.Any(p => p.A == 1 && p.B == id && p.Bond > 0), $"015 拒绝错误代友复仇 {reason}");
        }
        foreach (string reason in new[] { "高分", "助攻", "目击", "死亡", "缺席", "换队", "亲爱对手", "敌对", "连带", "清零", "外改" })
        {
            g = Fresh();
            g.Apply(new("loss2", 1, 5, 2, []));
            g.Apply(new("loss3", 1, 5, 3, []));
            g.Hate(2, 5).Score = 26;
            switch (reason)
            {
                case "死亡": g.People[2].Dead = true; break;
                case "缺席": g.People[2].Missing = true; break;
                case "换队": g.People[2].Force = 6; break;
                case "亲爱对手": g.People[5].Likes[1] = 2; break;
                case "敌对": g.People[1].Dislikes[1] = 2; break;
                case "连带": g.Hate(2, 5).LastLoss = -1; break;
                case "清零": g.Hate(2, 5).Score = 0; break;
                case "外改": g.Pair(1, 2).Conflict = true; break;
            }
            g.Apply(win with { Assists = reason == "助攻" ? [2] : [], Witnesses = reason == "目击" ? [2] : [] });
            check(g.Pair(1, 2).Bond == (reason == "高分" ? 5 : reason == "助攻" ? 8 : 0) &&
                g.Pair(1, 3).Bond == (reason == "高分" ? 0 : 5), $"015 代友复仇匹配 {reason}");
        }
        foreach (string mode in new[] { "关复仇", "关结仇", "关配合", "连带零", "情义零", "自定" })
        {
            g = Fresh();
            Partner(g, 2, 8);
            g.Apply(new("prior", 1, 5, 3, []));
            g.Settings.Friends = mode != "关复仇";
            g.Settings.Defeat = mode != "关结仇";
            g.Settings.Cooperate = mode != "关配合";
            g.Settings.PartnerHate = mode == "连带零" ? 0 : 11;
            g.Settings.AvengeBond = mode == "情义零" ? 0 : 15;
            g.Apply(lost);
            g.Apply(win);
            check(g.Hate(2, 5).Score == (mode is "关复仇" or "关结仇" or "连带零" ? 0 : 11) &&
                g.Pair(1, 3).Bond == (mode is "关复仇" or "关配合" or "情义零" ? 0 : 15), $"015 单独开关 {mode}");
        }
        Console.WriteLine("015 战友连带 +3，与原连带同旬取高；代友复仇 +5，扣除不合格者、去重、零值与开关");
    }

    private static void Removal(Action<bool, string> check)
    {
        static KarmaEngine Active()
        {
            var game = World();
            game.Settings = BeforeHostility();
            game.Pair(1, 2).Bond = 40;
            game.Hate(3, 5).Score = game.Hate(5, 3).Score = 45;
            game.Reconcile();
            return game;
        }
        var g = Active();
        g.Pair(1, 2).Bond = 39;
        g.Hate(3, 5).Score = 44;
        g.Pair(7, 8).Bond = 80;
        var rows = g.People.Keys.ToDictionary(id => id, _ => new byte[0x200]);
        rows[1][0xF8] = 2;
        rows[2][0xF8] = 1;
        rows[3][0x108] = 5;
        rows[5][0x108] = 3;
        var frame = new Frame(new(100, 500, 200, 201, 10, 20, 200), 120, "A", 2, g.People, rows);
        g.Cleanup();
        check(Neither(g, 1, 2) && !Friends(g, 7, 8) && !g.People[3].Dislikes.Contains(5) &&
            g.People[5].Dislikes.Contains(3), "016 不新建关系，只清双向亲爱与指定方向厌恶");
        var plan = NativeGameReader.PlanKarma(frame, g, id => id * 512L);
        check(plan.Edits.Select(e => (int)e.Id).Order().SequenceEqual(new[] { 1, 2, 3 }) &&
            plan.Edits.All(e => e.After.All(b => b == 0)), "016 低分解除提案仅涉及三方");
        var memory = plan.Edits.ToDictionary(e => e.Id, e => e.Before.ToArray());
        bool failed = false;
        try
        {
            NativeGameReader.ApplyRelationshipEdits(plan.Edits, () => { }, e => memory[e.Id],
                (e, bytes) => memory[e.Id] = bytes.ToArray(), () => throw new IOException("模拟保存失败"));
        }
        catch (IOException) { failed = true; }
        check(failed && plan.Edits.All(e => memory[e.Id].SequenceEqual(e.Before)),
            "016 落盘失败，亲爱两侧与单向厌恶同时恢复");
        g = Active();
        g.Settings.LikeAt = 52;
        g.Settings.HateAt = 56;
        check(g.Settings.UnlikeAt == 51 && g.Settings.UnhateAt == 55, "016 默认解除值随建立值变化");
        g.Settings.UnlikeAt = 12;
        g.Settings.UnhateAt = 10;
        g.Settings.LikeAt = 41;
        g.Settings.HateAt = 48;
        g.Pair(1, 2).Bond = 13;
        g.Hate(3, 5).Score = 11;
        g.Reconcile();
        check(g.Settings.UnlikeAt == 12 && g.Settings.UnhateAt == 10 && Friends(g, 1, 2) &&
            g.People[3].Dislikes.Contains(5), "016 主动自定义低解除值保留");
        g.Pair(1, 2).Bond--;
        g.Hate(3, 5).Score--;
        g.Reconcile();
        check(Neither(g, 1, 2) && !g.People[3].Dislikes.Contains(5), "016 到自定义解除值立即释放");
        g = Active();
        g.People[2].Force = 6;
        g.Apply(new("break", 1, 1, 2, []));
        check(g.Pair(1, 2).Bond == 25 && Neither(g, 1, 2), "016 旧友反目降到 25 解除");
        g.Apply(new("revenge", 2, 3, 5, []));
        check(!g.People[3].Dislikes.Contains(5) && g.People[5].Dislikes.Contains(3) &&
            g.Hate(3, 5).Revenge == 1, "016 亲手击破仅解除己方厌恶");
        g = Active();
        g.People[5].Force = 1;
        g.Apply(new("peace", 1, 3, 6, [5]));
        check(!g.People[3].Dislikes.Contains(5) && !g.People[5].Dislikes.Contains(3) &&
            g.Hate(3, 5).Revenge == 0 && g.Hate(5, 3).Revenge == 0, "016 仇敌合作双方减仇解除，不计雪恨");
        g = Active();
        g.Pair(1, 2).Bond = g.Hate(3, 5).Score = 1;
        g.Pair(1, 2).Locked = g.Hate(3, 5).Locked = true;
        g.People[1].Likes[7] = 8;
        g.People[3].Dislikes[7] = 9;
        g.Cleanup();
        check(Friends(g, 1, 2) && g.People[3].Dislikes.Contains(5), "016 锁定保护");
        g.Pair(1, 2).Locked = g.Hate(3, 5).Locked = false;
        g.Cleanup();
        check(Neither(g, 1, 2) && !g.People[3].Dislikes.Contains(5) && g.People[1].Likes[7] == 8 &&
            g.People[3].Dislikes[7] == 9, "016 解锁清理不影响原生名单");
        g = Active();
        g.Pair(1, 2).Bond = g.Hate(3, 5).Score = 1;
        var changed = g.People.ToDictionary(item => item.Key, item => item.Value with
            { Likes = [.. item.Value.Likes], Dislikes = [.. item.Value.Dislikes] });
        changed[1].Likes[g.Pair(1, 2).Slot] = 10;
        changed[3].Dislikes[g.Hate(3, 5).Slot] = 9;
        g.Refresh(changed);
        g.Cleanup();
        check(g.Pair(1, 2).Conflict && g.Hate(3, 5).Conflict && g.People[2].Likes.Contains(1) &&
            g.People[1].Likes.Contains(10) && g.People[3].Dislikes.Contains(9), "016 冲突保留外改与另一侧");
        Console.WriteLine("016 低于建立值解除，等于保留；双向、单向、反转、低阈值、保护和解锁");
    }

    // 人物 1、2 同名。1–4 和 7–16 同势力，5、6 各属其他势力。
    private static KarmaSettings PriorDefaults() => BeforeHostility() with
    {
        Loss = 15, Assisted = 5, Second = 5, Third = 10, Indirect = 3, Witness = 5,
        Direct = 10, Shared = 3, Mutual = 10, Bonus = 5, UnhateAt = 15, UnlikeAt = 20, PartnerHate = 0, AvengeBond = 0
    };

    private static KarmaSettings CompactDefaults() => PriorDefaults() with
    {
        Loss = 8, Assisted = 3, Second = 2, Third = 4, Indirect = 1, Witness = 3,
        Direct = 6, Shared = 2, Mutual = 5, Bonus = 3
    };

    private static KarmaEngine World()
    {
        var game = new KarmaEngine { Settings = PriorDefaults() };
        for (int i = 1; i <= 16; i++)
            game.People.Add(i, new KarmaOfficer(i, i <= 2 ? "同名" : $"将{i}", i is 5 or 6 ? i : 1));
        return game;
    }

    private static bool Friends(KarmaEngine g, int a, int b) =>
        g.People[a].Likes.Count(i => i == b) == 1 && g.People[b].Likes.Count(i => i == a) == 1;

    private static bool Neither(KarmaEngine g, int a, int b) =>
        !g.People[a].Likes.Contains(b) && !g.People[b].Likes.Contains(a);

    private static void Compact(Action<bool, string> check)
    {
        var g = World();
        g.Settings = CompactDefaults();
        g.People[1].ForceName = "蜀";
        g.People[5].ForceName = "魏";
        g.Month = 2400;
        g.Apply(new("raw-key-1", 1, 1, 5, [2, 3]));
        check(g.Pair(1, 2).Bond == 6 && g.Pair(2, 3).Bond == 2 && g.Hate(5, 1).Score == 8 &&
            g.Hate(5, 2).Score == 3, "010 减速后的首战、助攻、共同助攻");
        foreach (string page in new[] { "关系动态", "人物恩怨", "宿敌榜", "搭档榜" })
        {
            var rows = KarmaQuery.Rows(g, page);
            check(rows.Count > 0 && rows.All(x => !x.详情.Contains('0') && !x.详情.Contains("raw-key") &&
                x.主将 == g.People[x.A].Name && x.对方 == g.People[x.B].Name && !x.状态.Contains("raw-key") &&
                !x.状态.Contains("+0") && !x.状态.Contains("−0")), "009 不显示零项或内部编号 " + page);
        }
        var positive = KarmaQuery.Rows(g, "关系动态");
        check(positive.Any(x => x.A == 5 && x.B == 1 && x.主将 == "将5" && x.对方 == "同名" &&
            x.主将势力 == "魏" && x.对方势力 == "蜀" && x.状态.Contains("仇恨值 +8") &&
            x.时间.Contains("200年1月")) && positive.Any(x => x.状态.Contains("亲爱值 +6")), "009 七列势力和正分");
        g.Apply(new("reverse", 2, 5, 1, []));
        check(KarmaQuery.Rows(g, "关系动态").Any(x => x.A == 5 && x.B == 1 &&
            x.状态.Contains("仇恨值 −8") && !x.状态.Contains("30")), "009 实际清零只减 8");
        g.People[2].Force = 2;
        g.Apply(new("break", 3, 1, 2, []));
        check(KarmaQuery.Rows(g, "关系动态").Any(x => x.A == 1 && x.B == 2 &&
            x.状态.Contains("亲爱值 −6")), "009 实际反目只减 6");
        g.Pair(1, 2).Bond = 19;
        g.Hate(1, 2).Score = 12;
        g.Advance(g.Month + 7);
        var decay = KarmaQuery.Rows(g, "人物恩怨");
        check(decay.Any(x => x.A == 1 && x.B == 2 && x.状态 == "亲爱值 −1 · 当前 18") &&
            decay.Any(x => x.A == 1 && x.B == 2 && x.状态 == "仇恨值 −1 · 当前 11") &&
            decay.Any(x => x.A == 2 && x.B == 1 && x.状态 == "仇恨值 −1 · 当前 7"),
            "009 同两人亲爱、双向仇恨不串位");
        g = World();
        g.Settings = CompactDefaults();
        foreach ((int n, int score) in new[] { (1, 8), (2, 18), (3, 30), (4, 42), (5, 54) })
        {
            g.Apply(new($"loss{n}", n, 5, 1, []));
            check(g.Hate(1, 5).Score == score && g.People[1].Dislikes.Contains(5) == (n == 5),
                $"010 连败 {n} 仇恨 {score}");
        }
        g.Apply(new("bonus", 6, 1, 5, [2]));
        check(g.Pair(1, 2).Bond == 9, "010 复仇配合 6+3");
        g = World();
        g.Settings = CompactDefaults();
        foreach ((int n, int score) in new[] { (1, 6), (2, 17), (3, 23), (4, 29), (5, 35), (6, 41) })
        {
            g.Apply(new($"team{n}", n, n % 2 + 1, 5, [2 - n % 2]));
            check(g.Pair(1, 2).Bond == score && Friends(g, 1, 2) == (n == 6),
                $"010 交替配合 {n} 亲爱 {score}");
        }
        g.People[3].Likes[0] = 1;
        g.Apply(new("friend", 7, 5, 1, []));
        check(g.Hate(3, 5).Score == 1, "010 好友连带 1");
        g.Apply(new("witness", 7, 5, 1, [], true, [3]));
        check(g.Hate(3, 5).Score == 3, "010 参战连带 3");
        Console.WriteLine("010 连败 8/18/30/42/54，交替配合 6/17/23/29/35/41，009 +8/−8、+6/−6");
    }

    private static void Roster(Action<bool, string> check)
    {
        var g = World();
        g.Settings = CompactDefaults();
        for (int i = 17; i <= 100; i++) g.People[i] = new(i, $"将{i}", 2);
        g.Pair(3, 4).Bond = 60;
        g.People[8].Likes[0] = 3;
        g.Reconcile();
        Dictionary<int, KarmaOfficer> Present() => g.People.Where(p => !p.Value.Missing)
            .ToDictionary(p => p.Key, p => p.Value with { Likes = [.. p.Value.Likes], Dislikes = [.. p.Value.Dislikes] });
        var next = Present();
        var absent = next[3];
        next.Remove(3);
        g.Refresh(next);
        check(g.People[3].Missing && g.Apply(new("unaffected", 1, 1, 5, [2, 3])) &&
            g.Pair(1, 2).Bond == 6 && g.Pair(1, 3).Bond == 0 && g.Hate(5, 3).Score == 0,
            "008 缺席助攻不计分，其余照常结算");
        check(!g.Apply(new("absentW", 1, 3, 5, [])) && !g.Apply(new("absentL", 1, 5, 3, [])),
            "008 缺员主将或败将不结算");
        g.Reconcile();
        bool blocked = false;
        try { g.Restore(); } catch (InvalidOperationException) { blocked = true; }
        check(blocked && Friends(g, 3, 4) && !g.Restored && g.People[8].Likes[0] == 3,
            "008 缺员不还原半边，不改变原生关系");
        next = Present();
        next[3] = absent with { Name = "换人" };
        blocked = false;
        try { g.Refresh(next); } catch (InvalidOperationException) { blocked = true; }
        check(blocked && g.People[3].Missing && g.People[3].Name == absent.Name,
            "008 缺员同号换人拒绝覆盖");
        next = Present();
        next[101] = new(101, "新登场", 1);
        next[101].Likes[3] = 2;
        g.Refresh(next);
        check(g.People[101].Likes[3] == 2 && g.People[3].Missing, "008 新登场自带名单受保护");
        next = Present();
        next[3] = absent;
        g.Refresh(next);
        check(!g.People[3].Missing && Friends(g, 3, 4) && g.Pair(3, 4).Active &&
            g.Apply(new("back", 2, 1, 5, [3])) && g.Pair(1, 3).Bond == 6, "008 同人重现继续结算");
        foreach (string change in new[] { "改名", "大幅减员", "全空" })
        {
            next = Present();
            if (change == "改名") next[1] = next[1] with { Name = "他人" };
            else if (change == "全空") next.Clear();
            else for (int i = 30; i <= 69; i++) next.Remove(i);
            blocked = false;
            try { g.Refresh(next); } catch (InvalidOperationException) { blocked = true; }
            check(blocked && g.People[1].Name == "同名" && g.People.Count == 101, $"008 拒绝 {change}");
        }
        next = Present();
        absent = next[3];
        next.Remove(3);
        g.Refresh(next);
        next = Present();
        absent.Likes[Array.IndexOf(absent.Likes, 4)] = -1;
        next[3] = absent;
        g.Refresh(next);
        g.Reconcile();
        check(g.Pair(3, 4).Conflict && !g.Pair(3, 4).Active && !g.People[3].Likes.Contains(4) &&
            g.People[4].Likes.Contains(3), "008 重现时外删不补写任何一侧");
        g = World();
        g.Settings.HateLimit = 1;
        g.Hate(1, 5).Score = 50;
        g.Reconcile();
        next = Present();
        next.Remove(5);
        g.Refresh(next);
        g.Hate(1, 6).Score = 99;
        g.Advance(6);
        blocked = false;
        try { g.Restore(); } catch (InvalidOperationException) { blocked = true; }
        check(blocked && !g.Restored && g.People[1].Dislikes.Contains(5) && !g.People[1].Dislikes.Contains(6),
            "008 厌恶目标缺席时不竞替、不还原");
        g = World();
        g.Settings = CompactDefaults();
        for (int month = 1; month <= 120; month++)
        {
            next = Present();
            if (month % 2 == 1) next.Remove(16);
            else next[16] = new(16, "将16", 1);
            g.Refresh(next);
            g.Advance(month);
            var hit = new KarmaBattle($"long/{month}", month * 3, 1, 5, [2]);
            check(g.Apply(hit) && !g.Apply(hit) && g.Seen.Count == month && g.People[16].Missing == (month % 2 == 1) &&
                g.Hate(5, 1).Losses == month && g.Pair(1, 2).Direct == month &&
                g.People[1].Likes.Count(x => x == 2) == (month < 7 ? 0 : 1), $"008 每月掉员/重现 {month}");
        }
        Console.WriteLine("008 120 个月反复缺员、重现，击破与重放各 120 次，实计 120");
        Console.WriteLine("008 减员、缺席助攻、增员和重现通过，同号换人、大幅缺失或空表拒绝");
    }

    private static void Settlement(Action<bool, string> check)
    {
        var g = World();
        var hit = new KarmaBattle("A", 1, 1, 5, [2, 3, 2, 1, 5, 6, 4444]);
        check(g.Apply(hit), "A01 接收完整击破");
        check(g.Pair(1, 2).Bond == 10 && g.Pair(3, 1).Bond == 10 && g.Pair(2, 3).Bond == 3, "A01 每对一次");
        check(g.Hate(5, 1).Score == 15 && g.Hate(5, 2).Score == 5 && g.Hate(5, 3).Score == 5, "A01 三笔单向仇恨");
        check(g.Pair(1, 2).Direct == 1 && g.Pair(1, 2).Reverse == 0 && g.Pair(2, 3).Shared == 1, "A08 同名分离");
        check(g.Pair(1, 6).Bond == 0 && g.Hate(5, 6).Score == 0, "A08 盟友不冒充同势力助攻");
        int history = g.History.Count;
        check(!g.Apply(hit) && !g.Apply(hit) && g.History.Count == history && g.Pair(1, 2).Bond == 10, "A02 重读不重复");
        check(g.Apply(new("B", 1, 1, 5, [2])) && g.Pair(1, 2).Bond == 20, "A06 同旬独立事件");
        g = World();
        foreach ((int win, int loss) in new[] { (0, 5), (22, 5), (1, 1), (1, 2), (1, 22) })
            check(!g.Apply(new($"bad-{win}-{loss}", 1, win, loss, [3])), "A03 不明、自击、友军不计分");
        check(g.History.Count == 0, "A03 不伪造历史");
        g.Apply(new("incomplete", 1, 1, 5, [], false));
        check(g.Hate(5, 1).Score == 15 && g.Pair(1, 2).Bond == 0 &&
            g.History.Any(e => e.Reason.Contains("助攻资料不全")), "A04 仅确认击破");
        g = World();
        foreach ((int turn, int winner, int helper, int total) in new[]
            { (1, 1, 2, 10), (2, 2, 1, 30), (3, 1, 2, 40), (4, 2, 1, 50) })
        {
            g.Apply(new($"mutual-{turn}", turn, winner, 5, [helper]));
            check(g.Pair(1, 2).Bond == total && Friends(g, 1, 2) == (turn >= 3), $"A05 第 {turn} 次情义和亲爱");
            Console.WriteLine($"A05 {turn} 主将{winner} ← 助攻{helper} 情义{g.Pair(1, 2).Bond} 亲爱{Friends(g, 1, 2)}");
        }
        check(g.Pair(1, 2).Rewarded && g.Pair(1, 2).Direct == 2 && g.Pair(1, 2).Reverse == 2, "A05 双向互助仅奖励一次");
        foreach (int i in new[] { 1, 2 })
        {
            g.Hate(i, 5).Feud = true;
            g.Hate(i, 5).Score = 60;
        }
        g.Apply(new("both", 5, 1, 5, [2]));
        check(g.Pair(1, 2).Bond == 65 && g.Hate(1, 5).Score == 30 && g.Hate(2, 5).Score == 50, "A07 复仇奖励封顶且分开雪恨");
    }

    private static void Revenge(Action<bool, string> check)
    {
        var g = World();
        foreach ((int turn, int total) in new[] { (1, 15), (2, 35), (3, 60) })
        {
            g.Apply(new($"loss-{turn}", turn, 5, 1, []));
            check(g.Hate(1, 5).Score == total && g.Hate(5, 1).Score == 0 &&
                g.People[1].Dislikes.Contains(5) == (turn == 3), $"B01 连败 {turn}");
            Console.WriteLine($"B01 {turn} 将5 击破 将1 仇恨1→5 {g.Hate(1, 5).Score}");
        }
        foreach ((int turn, int total) in new[] { (4, 50), (5, 20), (6, 10) })
        {
            g.Apply(new($"win-{turn}", turn, turn == 5 ? 1 : 2, 5, turn == 5 ? [] : [1]));
            check(g.Hate(1, 5).Score == total && g.Hate(1, 5).Revenge == (turn == 6 ? 1 : 0) &&
                g.People[1].Dislikes.Contains(5) == (turn < 6), $"B02 复仇 {turn}");
            Console.WriteLine($"B02 {turn} 仇恨1→5 {g.Hate(1, 5).Score} 复仇{g.Hate(1, 5).Revenge}");
        }
        g.Apply(new("after", 7, 1, 5, []));
        check(g.Hate(1, 5).Revenge == 1 && g.Hate(1, 5).Score == 0, "B02 雪恨后不刷次数");
        g = World();
        g.Hate(1, 5).Score = 20;
        g.Apply(new("low", 1, 1, 5, []));
        check(g.Hate(1, 5).Score == 0 && g.Hate(1, 5).Revenge == 0, "B03 曾未结仇");
        g = World();
        g.People[3].Likes[0] = 1;
        g.People[4].Likes[0] = 3;
        g.Apply(new("a", 1, 5, 1, []));
        check(g.Hate(3, 5).Score == 3 && g.Hate(4, 5).Score == 0, "B04 单层连带");
        g.Apply(new("b", 1, 5, 1, []));
        g.Apply(new("c", 1, 5, 1, [], true, [3]));
        check(g.Hate(3, 5).Score == 5 && g.Hate(1, 5).Score == 60, "B04 同旬最高只补差");
        g.Apply(new("d", 2, 3, 5, [1]));
        check(g.Hate(1, 5).Score == 50, "B05 助攻优先");
        g.Apply(new("e", 3, 3, 5, []));
        check(g.Hate(1, 5).Score == 45, "B05 好友代偿一次");
        g = World();
        g.Hate(1, 2).Score = 45;
        g.Hate(1, 2).Feud = true;
        g.People[2] = g.People[2] with { Force = 2 };
        g.Reconcile();
        g.People[2] = g.People[2] with { Force = 1 };
        for (int i = 1; i <= 3; i++)
        {
            g.Apply(new($"peace-{i}", i, 1, 5, [2]));
            check(g.Hate(1, 2).Score == 45 - i * 10 && g.Pair(1, 2).Bond == 0 &&
                g.People[1].Dislikes.Contains(2) == (i < 3), $"B06 化解 {i}");
        }
        g.Apply(new("peace-4", 4, 1, 5, [2]));
        check(g.Pair(1, 2).Bond == 10 && g.Hate(1, 2).Revenge == 0, "B06 化解后下次起算");
        g = World();
        g.Pair(1, 2).Bond = 40;
        g.Reconcile();
        g.People[2] = g.People[2] with { Force = 2 };
        for (int i = 1; i <= 3; i++)
        {
            g.Apply(new($"split-{i}", i, 1, 2, []));
            check(Friends(g, 1, 2) == (i == 1) && g.Hate(2, 1).Score == (i == 3 ? 15 : 0) &&
                (i == 3 || g.Pair(1, 2).Bond == 40 - i * 15), $"B07 反目 {i}");
        }
        g = World();
        g.People[1].Likes[2] = 5;
        g.People[1].Dislikes[3] = 2;
        for (int i = 0; i < 6; i++) g.Apply(new($"protected-{i}", i + 1, 1, 5, [2]));
        check(g.People[1].Likes[2] == 5 && g.People[1].Dislikes[3] == 2 && Neither(g, 1, 2) &&
            g.Hate(5, 1).Score == 0 && !g.People[5].Dislikes.Contains(1), "B08 原始单向关系不可覆盖");
    }

    private static void Competition(Action<bool, string> check)
    {
        var g = World();
        int[] old = [7, 8, 9, 10, 11, 12, 13, 14];
        g.People[1].Likes = [.. old];
        g.Pair(1, 2).Bond = 100;
        g.Reconcile();
        check(g.People[1].Likes.SequenceEqual(old) && Neither(g, 1, 2) &&
            g.Pair(1, 2).Reason.Contains("满"), "C01 满八位只记录");
        foreach ((int second, int candidate, bool expected) in new[]
            { (0, 56, false), (0, 57, true), (50, 60, false), (45, 60, true) })
        {
            g = World();
            g.Settings.LikeLimit = 1;
            g.Pair(1, 3).Bond = 42;
            if (second > 0) g.Pair(2, 4).Bond = second;
            g.Reconcile();
            check(Friends(g, 1, 3) && (second == 0 || Friends(g, 2, 4)), "C02–04 设置原有动态亲爱");
            g.Pair(1, 2).Bond = candidate;
            g.Reconcile();
            g.Advance(5);
            check(Neither(g, 1, 2) && Friends(g, 1, 3), "C02 建立保护期");
            g.Advance(6);
            check((expected ? Friends(g, 1, 2) && Neither(g, 1, 3) : Neither(g, 1, 2) && Friends(g, 1, 3)) &&
                (second == 0 || (expected ? Neither(g, 2, 4) : Friends(g, 2, 4))) &&
                g.Pair(1, 3).Bond == 42, $"C02–04 成对轮换 {second} {candidate}");
        }
        g = World();
        g.Settings.HateLimit = 1;
        g.Hate(1, 5).Score = 48;
        g.Hate(1, 5).Feud = true;
        g.Reconcile();
        g.Hate(1, 6).Score = 58;
        g.Hate(1, 6).Feud = true;
        g.Advance(3);
        check(g.People[1].Dislikes.Contains(6) && !g.People[1].Dislikes.Contains(5) &&
            !g.People[5].Dislikes.Contains(1) && !g.People[6].Dislikes.Contains(1), "C05 单向轮换");
        g = World();
        g.Settings.LikeLimit = 1;
        g.Pair(1, 2).Bond = 100;
        g.Reconcile();
        g.Pair(1, 3).Bond = 100;
        g.Advance(3);
        g.Apply(new("recent", 12, 1, 5, [3]));
        g.Advance(5);
        check(Friends(g, 1, 2), "C06 满值仍需保护");
        g.Advance(6);
        check(Friends(g, 1, 3) && Neither(g, 1, 2), "C06 满值近期占优");
        g = World();
        g.Settings.LikeLimit = 1;
        g.Pair(1, 2).Bond = 40;
        g.Reconcile();
        g.Pair(1, 3).Bond = 60;
        g.Pair(1, 4).Bond = 90;
        g.Pair(1, 7).Bond = 90;
        g.Advance(6);
        int count = g.History.Count;
        g.Advance(6);
        check(Friends(g, 1, 4) && Neither(g, 1, 2) && Neither(g, 1, 7) && count == g.History.Count, "C07 月结优先级与幂等");
        g.Pair(1, 4).Bond = 20;
        g.Pair(1, 3).Bond = 20;
        g.Pair(1, 7).Bond = 20;
        g.Reconcile();
        check(Neither(g, 1, 2) && Neither(g, 1, 4), "C07 月内挤出者不能立刻补回");
        g.Pair(1, 2).Bond = 41;
        g.Advance(7);
        check(Friends(g, 1, 2), "C07 次月重试");
        g = World();
        g.People[1].Dislikes = [.. old];
        g.Hate(1, 5).Score = 85;
        g.Hate(1, 5).Feud = true;
        g.Reconcile();
        check(!g.Hate(1, 5).Active && g.Hate(1, 5).Feud && g.People[1].Dislikes.SequenceEqual(old) &&
            KarmaSettings.Combat(g.Hate(1, 5).Score) == (5, -2), "C11 候补不改名单，分档独立");
    }

    private static void Timeline(Action<bool, string> check)
    {
        var g = World();
        g.Pair(1, 2).Bond = 100;
        g.Reconcile();
        foreach ((int month, int bond) in new[] { (6, 100), (12, 94), (24, 70), (36, 34), (41, 19) })
        {
            g.Advance(month);
            check(g.Pair(1, 2).Bond == bond && Friends(g, 1, 2) == (month < 41), $"C08 {month} 月 {bond} 分");
        }
        g = World();
        g.Pair(1, 2).Bond = 100;
        g.Reconcile();
        g.Advance(41, false);
        check(g.Pair(1, 2).Bond == 100 && Friends(g, 1, 2), "C09 漏采期不可当作无互动");
        g.People[1] = g.People[1] with { Force = -1 };
        g.Reconcile();
        check(Friends(g, 1, 2), "C10 离开势力保留亲爱");
        g.People[1].Dead = true;
        g.Reconcile();
        check(Neither(g, 1, 2) && g.Pair(1, 2).Bond == 100, "C10 死亡释放，分数保留");
        g = World();
        g.Pair(1, 2).Bond = 50;
        g.Pair(3, 4).Bond = 60;
        g.People[3].Likes[3] = 7;
        g.Reconcile();
        g.People[1].Likes[Array.IndexOf(g.People[1].Likes, 2)] = 8;
        g.Restore();
        check(!g.People[1].Likes.Contains(2) && g.People[1].Likes.Contains(8) && g.People[2].Likes.Contains(1) &&
            Neither(g, 3, 4) && g.People[3].Likes[3] == 7, "D06 保留冲突双侧与原生，恢复其余");
        g = World();
        var first = new KarmaBattle("first", 1, 1, 5, [2]);
        g.Apply(first);
        string earlier = JsonSerializer.Serialize(g);
        g.Apply(new("second", 2, 2, 5, [1]));
        g.Apply(new("third", 3, 1, 5, [2]));
        var old = JsonSerializer.Deserialize<KarmaEngine>(earlier)!;
        check(Friends(g, 1, 2) && Neither(old, 1, 2) && old.Pair(1, 2).Bond == 10 &&
            !old.Pair(1, 2).Rewarded && !old.Apply(first), "D04–05 快照回读不复算，不带未来互助");
        var changed = JsonSerializer.Deserialize<Dictionary<int, KarmaOfficer>>(JsonSerializer.Serialize(g.People))!;
        changed[1].Likes[0] = -1;
        g.Refresh(changed);
        g.Reconcile();
        g.Advance(2);
        check(g.Pair(1, 2).Conflict && !g.Pair(1, 2).Active && !g.People[1].Likes.Contains(2), "D06 手删跨月不补回");
        bool rejected = false;
        try { g.Advance(1); }
        catch (InvalidOperationException) { rejected = true; }
        check(rejected && g.Month == 2, "D04 未匹配回读不能直接改期");
    }

    private static void Session(Action<bool, string> check)
    {
        var g = World();
        var epoch = Guid.NewGuid();
        var feed = new RecordCaptureHost.LiveFeed(100, "x.exe", 201, "record.sqlite3", 1, 1, "同名局", epoch, default);
        string scope = KarmaSession.Scope(feed);
        check(scope == KarmaSession.Scope(feed with { Exe = "X.EXE", Session = 2 }) &&
            scope != KarmaSession.Scope(feed with { Database = "other.sqlite3" }) &&
            scope != KarmaSession.Scope(feed with { Campaign = 2 }) &&
            scope != KarmaSession.Scope(feed with { Exe = "other.exe" }), "D05 同名跨局、跨库、跨版本隔离");
        var save = new KarmaSave(1, scope, epoch, 500, 20, 120, "logs-A", 2, g);
        var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 200);
        var frame = new NativeGameReader.KarmaFrame(battle, 120, "logs-A", 2, World().People, []);
        var reconnect = Guid.NewGuid();
        var previous = World();
        previous.People[4035] = new(4035, "贼将", 51) { Missing = true, Available = false };
        var current = World().People;
        current[4035] = new(4035, "贼徒", 51);
        var last = save with { Turn = 9059, LogCount = 77, Game = previous };
        var now = frame with { Turn = 9059, LogCount = 77, People = current };
        bool same = KarmaSession.CanResume(last, epoch, now);
        Console.WriteLine($"011 同局 9059 暂缺 4035 贼将→贼徒，势力 51，日志同锚，CanResume={same}");
        check(same, "011 同局 4035 临时兵复用不应因换名导致暂停");
        var slot = World();
        slot.People[4038] = new(4038, "贼将", 51) { Missing = true, Available = false };
        var replacement = World().People;
        replacement[4038] = new(4038, "贼将", 47);
        string issue = KarmaSession.ResumeIssue(last with { Game = slot }, epoch, now with { People = replacement });
        Console.WriteLine($"012 同局同锚，4038 暂缺贼将势力 51→47，进度检查：{(issue.Length == 0 ? "通过" : issue)}");
        check(issue.Length == 0, "012 编号 4038 势力变化不应导致整局暂停");
        ulong[] trail = Enumerable.Range(1, 77).Select(i => (ulong)i).ToArray();
        last = last with { LogTrail = trail };
        now = now with { LogTrail = trail };
        var nextTurn = now with { Turn = 9060, LogCount = 83, LogAnchor = "more",
            LogTrail = [.. trail, 78, 79, 80, 81, 82, 83] };
        check(KarmaSession.CanResume(last, epoch, nextTurn), "011 同局跨旬追加日志，临时贼兵换人");
        foreach ((Frame candidate, string reason) in new[] {
            (now with { Turn = 9058 }, "日期"),
            (now with { LogCount = 76, LogTrail = trail[..76], LogAnchor = "short" }, "日志"),
            (now with { LogAnchor = "fork", LogTrail = [.. trail[..76], 100] }, "日志"),
            (nextTurn with { LogTrail = [101, .. trail[1..], 78, 79, 80, 81, 82, 83] }, "日志"),
            (now with { Battle = battle with { ProcessStarted = 501 } }, "进程"),
            (now with { People = [] }, "名册")
        })
            check(!KarmaSession.CanResume(last, epoch, candidate) &&
                KarmaSession.ResumeIssue(last, epoch, candidate).Contains(reason), $"011 临时人复用仍拒绝 {reason}");
        check(!KarmaSession.CanResume(last, reconnect, nextTurn), "011 跨连接同号临时人不得放宽跨旬恢复");
        // 012 取代 011 对区间内普通换名及贼兵换势力的拒绝预期。两端均包含。
        foreach ((int id, int force, string name, string after, int newForce) in new[] {
            (3999, 1, "甲", "乙", 2), (4101, 51, "甲", "乙", 47),
            (4000, 2, "原人", "新人", 3), (4100, 3, "原人", "新人", 1),
            (4030, 51, "贼将", "贼徒", 51), (4101, 51, "贼将", "贼徒", 51),
            (4035, 1, "贼将", "贼徒", 1), (4035, 51, "贼将甲", "贼徒", 51),
            (4035, 51, "贼将", "贼将", 1), (4035, 1, "贼将", "贼将", 51),
            (4035, 51, "贼将", "他人", 51), (4037, 51, "他人", "贼将", 51)
        })
        {
            var oldOfficer = World();
            oldOfficer.People[id] = new(id, name, force);
            var updated = World().People;
            updated[id] = new(id, after, newForce);
            var oldSave = last with { Game = oldOfficer };
            var updatedFrame = now with { People = updated };
            bool inside = id is >= 4000 and <= 4100;
            foreach (Guid channel in new[] { epoch, reconnect })
                check(KarmaSession.CanResume(oldSave, channel, updatedFrame) == inside &&
                    (inside || KarmaSession.ResumeIssue(oldSave, channel, updatedFrame).Contains("身份")),
                    $"012 编号范围 {id} {force} {name}→{newForce} {after} 重连={channel == reconnect}");
        }
        foreach (int id in new[] { 4031, 4033, 4034, 4035, 4036, 4037, 4038, 4100 })
        {
            var oldOfficer = World();
            oldOfficer.People[id] = new(id, "贼徒", 51);
            var updated = World().People;
            updated[id] = new(id, "贼将", 51);
            check(KarmaSession.CanResume(last with { Game = oldOfficer }, epoch, now with { People = updated }),
                $"011 在册同号临时人直接换人 {id}");
        }
        RangeReuse(check, last, now, reconnect);
        check(KarmaSession.CanResume(save, epoch, frame) && KarmaSession.CanResume(save, reconnect, frame),
            "D05 同一进度重连");
        check(!KarmaSession.CanResume(save, epoch, frame with { Turn = 119 }) &&
            !KarmaSession.CanResume(save, epoch, frame with { LogCount = 1 }) &&
            !KarmaSession.CanResume(save, epoch, frame with { Battle = battle with { ProcessStarted = 600 } }) &&
            !KarmaSession.CanResume(save, epoch, frame with { Battle = battle with { Calendar = 30 } }),
            "D04 进度倒退或目标替换拒绝");
        check(!KarmaSession.CanResume(save, reconnect, frame with { LogAnchor = "logs-B" }) &&
            !KarmaSession.CanResume(save, reconnect, frame with { Turn = 121 }), "D05 同月同旬不同分支拒绝");
        check(KarmaSession.Continuous([1, 2], [1, 2, 3]) && KarmaSession.Continuous([1, 2], [3, 1, 2]) &&
            !KarmaSession.Continuous([1, 2], [1, 3, 2]) && !KarmaSession.Continuous([1, 2], [1, 3]) &&
            !KarmaSession.Continuous([1, 2], [2]), "D05 日志数量增长但内容断裂不能认作同一进度");
        ulong[] full = Enumerable.Range(1, 2000).Select(i => (ulong)i).ToArray();
        ulong[] rolled = [.. full[16..], .. full[..16]];
        ulong[] replaced = [.. full];
        replaced[0] = replaced[^1] = 8000;
        check(KarmaSession.Continuous(full, rolled) && KarmaSession.Continuous(full, replaced), "D05 满环连续滚动及跨零点覆盖");
        replaced[500] = 8001;
        check(!KarmaSession.Continuous(full, replaced) &&
            !KarmaSession.Continuous(full, [.. full[17..], .. full[..17]]), "D05 拒绝满环散点及跨步过大");
        frame.People[1].Dislikes[1] = 3;
        check(!KarmaSession.CanResume(save, reconnect, frame), "D05 同战史不同关系拒绝");
        check(!new KarmaSession().State.Running && RecordCaptureHost.CurrentFeed == null, "D08 首次未授权");
        bool missing = false;
        try { KarmaSession.Target(feed.Exe); }
        catch (InvalidOperationException) { missing = true; }
        check(missing, "D08 缺失监控时拒绝启用");
        g.Pair(1, 2).Bond = 40;
        g.Reconcile();
        g.Advance(42, false);
        check(Friends(g, 1, 2) && g.Pair(1, 2).Bond == 40 && g.Clock == 0, "D08 跳过停用时段");
        g.Advance(48);
        check(g.Pair(1, 2).Bond == 40 && g.Clock == 6, "D08 不追溯停用期间");
    }

    private static void RangeReuse(Action<bool, string> check, KarmaSave save, Frame frame, Guid reconnect)
    {
        foreach (string prefix in new[] { "", "乌桓", "鲜卑", "羌", "山越", "南蛮" })
        foreach (string kind in new[] { "贼将", "贼徒" })
        {
            var g = World();
            g.Settings = CompactDefaults();
            g.People[4000] = new(4000, prefix + kind, 47);
            g.People[4100] = new(4100, prefix + kind, 1);
            check(!g.Apply(new("attacker", 1, 4000, 5, [])) && !g.Apply(new("loser", 1, 5, 4100, [])) &&
                g.Apply(new("assist", 1, 1, 5, [4100, 2])) && g.Pair(1, 2).Bond == 6 &&
                !g.History.Any(e => e.A >= 4000 || e.B >= 4000), $"012 临时兵不计主败或助攻 {prefix}{kind}");
        }
        foreach ((int id, string name) in new[] { (4000, "贼将甲"), (4100, "羌贼徒乙"), (4050, "李贼将"),
            (3999, "鲜卑贼徒"), (4101, "贼将") })
        {
            var g = World();
            g.People[id] = new(id, name, 47);
            check(g.Apply(new("real", 1, id, 5, [])) && g.Hate(5, id).Score > 0, $"012 正常武将独立计分 {id} {name}");
        }
        var stable = World();
        var all = World();
        for (int id = 4000; id <= 4100; ++id) all.People[id] = new(id, $"将{id}", 1);
        foreach (bool removing in new[] { false, true })
        {
            var before = save with { Game = removing ? all : stable };
            var after = frame with { People = removing ? stable.People : all.People };
            check(KarmaSession.CanResume(before, save.Epoch, after) && KarmaSession.CanResume(before, reconnect, after),
                $"012 区间 101 人出入不影响同局核对 {removing}");
            check(!KarmaSession.CanResume(before, reconnect, after with { LogAnchor = "fork" }) &&
                !KarmaSession.CanResume(before, save.Epoch, after with { Turn = after.Turn - 1 }),
                "012 区间人员变化仍核对日志和日期");
        }
        foreach (int id in new[] { 4000, 4050, 4100 })
        {
            var g = World();
            g.Settings = CompactDefaults();
            g.People[id] = new(id, "稳定本人", 1);
            g.Apply(new("first", 1, id, 5, [2]));
            g.Apply(new("second", 2, 2, 5, [id]));
            Dictionary<int, KarmaOfficer> Snap() => g.People.Where(p => !p.Value.Missing)
                .ToDictionary(x => x.Key, x => x.Value with { Quarantined = false, Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] });
            var transfer = Snap();
            transfer[id].Force = 3;
            g.Refresh(transfer);
            check(g.Present(id) && g.People[id].Force == 3 && g.Hate(5, id).Score == 11, "012 在册同人转势力保分");
            transfer = Snap();
            transfer[id].Force = 1;
            g.Refresh(transfer);
            check(g.Pair(2, id).Bond == 17 && g.Pair(2, id).Rewarded && g.Hate(5, id).Score == 11,
                "012 稳定区间普通人保留双向奖励和分数");
            g.Pair(2, id).Bond = 65;
            g.Hate(5, id).Score = 60;
            g.Reconcile();
            check(Friends(g, 2, id) && g.People[5].Dislikes.Contains(id), "012 稳定普通人可建立关系");
            var fresh = Snap();
            fresh[id] = new(id, "另一个人", 1);
            fresh[id].Likes[3] = 3;
            check(KarmaSession.CanResume(save with { Game = g }, reconnect, frame with { People = fresh }),
                "012 区间换名或名单变化不触发整局暂停");
            g.Refresh(fresh);
            g.Reconcile();
            var history = KarmaQuery.Rows(g, "关系动态").Where(r => r.A == id || r.B == id).ToArray();
            check(history.Length > 0 && history.All(row => row.Matches("稳定本人") && !row.Matches("另一个人") &&
                (row.A == id ? row.主将势力 : row.对方势力) == "—"), "012 旧动态保留原姓名，不挂接新人的势力");
            check(!g.Present(id) && g.Rewards.Count == 0 && !g.Pairs.Values.Cast<KarmaLink>()
                .Concat(g.Hatreds.Values).Any(l => l.A == id || l.B == id) && g.People[id].Likes[3] == 3 &&
                g.People[2].Likes.Contains(id) && g.People[5].Dislikes.Contains(id), "012 换名撤销管理，不写旧槽与新人的现有名单");
            check(g.Apply(new("regular", 3, 1, 5, [id, 2])) && g.Pair(1, 2).Bond == 6 &&
                !g.Apply(new("replaced", 3, id, 5, [])) &&
                !g.Pairs.Values.Any(l => l.A == id || l.B == id), "012 隔离对象不作主将或助攻，正规同场仍结算");
            var absent = Snap();
            absent.Remove(id);
            g.Refresh(absent);
            var back = Snap();
            back[id] = new(id, "另一个人", 1);
            g.Refresh(back);
            check(!g.Present(id), "012 隔离换人重新出现仍不接管");
        }
        Console.WriteLine("012 区间 101 人出入、4000/4100 与 3999/4101、稳定本人计分与换名隔离通过");
    }

    private static async Task ReusedSlots(Action<bool, string> check, Feed feed, string folder, HashSet<string> owned)
    {
        // Same format as the previous release. Deliberately include previously managed slots.
        var old = World();
        old.Month = 3019;
        old.Settings = new();
        old.UpdatedDefaults = true;
        old.People[1].Force = old.People[2].Force = old.People[3].Force = 51;
        for (int i = 17; i <= 160; ++i) old.People[i] = new(i, $"将{i}", 1);
        for (int i = 4033; i <= 4038; ++i) old.People[i] = new(i, "贼将", 51);
        var pair = old.Pair(3, 4035);
        pair.Bond = 80;
        pair.Rewarded = pair.Active = true;
        pair.Slot = pair.OtherSlot = 0;
        old.People[3].Likes[0] = 4035;
        old.People[4035].Likes[0] = 3;
        var hate = old.Hate(4, 4035);
        hate.Active = hate.Feud = true;
        hate.Score = 60;
        hate.Slot = 0;
        old.People[4].Dislikes[0] = 4035;
        old.Rewards.Add((3L << 32) | 4035);
        old.Rewards.Add((7L << 32) | 8);
        old.People[4035].Missing = true;
        old.People[4035].Available = false;
        old.People[4036].Likes[0] = 1;
        old.Pair(7, 8).Bond = 23;
        var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 251);
        ulong[] trail = Enumerable.Range(1, 77).Select(i => (ulong)i).ToArray();
        int turn = 9059, commits = 0;
        string anchor = "a77";
        var prior = new KarmaSave(1, KarmaSession.Scope(feed), feed.Epoch, battle.ProcessStarted,
            battle.Calendar, turn, anchor, trail.Length, old, trail);
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(prior, new JsonSerializerOptions { IgnoreReadOnlyProperties = true });
        string file = prior.Scope + ".json";
        owned.Add(file);
        string save = Path.Combine(folder, file);
        File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
        {
            Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
        }));
        static Dictionary<int, KarmaOfficer> Copy(KarmaEngine game) => game.People.Where(x => !x.Value.Missing)
            .ToDictionary(x => x.Key, x => x.Value with { Quarantined = false, Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] });
        var roster = Copy(old);
        void Check(Feed source)
        {
            if (!ReferenceEquals(source, feed)) throw new IOException("读取目标改变");
        }
        Frame Read(Feed source) => new(battle, turn, anchor, trail.Length,
            roster.ToDictionary(x => x.Key, x => x.Value with { Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] }),
            [], [.. trail]);
        void Commit(Feed source, Frame frame, KarmaEngine next, Action persist)
        {
            Check(source);
            foreach (var (id, person) in roster.Where(x => x.Key is >= 4033 and <= 4038))
                if (!next.People.TryGetValue(id, out var updated) || !updated.Likes.SequenceEqual(person.Likes) ||
                    !updated.Dislikes.SequenceEqual(person.Dislikes)) throw new IOException("临时人名单不可写");
            persist();
            commits++;
            roster = Copy(next);
        }
        var session = new KarmaSession(folder, Check, Read, Commit);
        await session.StartAsync(feed, null, false);
        var game = session.State.View!;
        check(session.State.Running && game.Pairs.Count == 1 && game.Pair(7, 8).Bond == 23 && game.Hatreds.Count == 0 &&
            game.Rewards.SetEquals([(7L << 32) | 8]) && roster[3].Likes[0] == 4035 && roster[4].Dislikes[0] == 4035,
            "011 旧临时关系退出管理，保留名单物理值与普通人旧分");
        var empty = new GameSnapshot(new Dictionary<int, int>(), new Dictionary<int, PersonSnapshot>());
        roster[4035] = new(4035, "贼徒", 51);
        roster[4038] = new(4038, "贼将", 47);
        trail = [.. trail, 78, 79, 80, 81, 82, 83];
        anchor = "a83";
        feed.Subscriber!.Invoke(feed, [], empty);
        check(session.State.Running && feed.Subscriber != null && session.State.View!.Seen.Count == 0 &&
            session.State.View.Pair(7, 8).Bond == 23 && roster[3].Likes[0] == 4035,
            $"011 无击破脉冲临时贼兵换名后不解绑 {session.State.Status}");
        Console.WriteLine("011 9059 旬空脉冲，日志 77→83，4035 暂缺贼将→贼徒，仍运行并订阅，未结算事件");
        for (int i = 0; i < 18; ++i)
        {
            turn = 9059 + i;
            if (i > 0)
            {
                trail = [.. trail, (ulong)(83 + i)];
                anchor = $"a{trail.Length}";
            }
            for (int id = 4033; id <= 4038; ++id)
            {
                if (id == 4036 && i % 3 == 1) roster.Remove(id);
                else roster[id] = new(id, i % 2 == 0 ? "贼徒" : "贼将", id == 4038 && i % 2 == 0 ? 47 : 51);
            }
            roster[4033].Likes[0] = 1;
            var now = DateTimeOffset.UtcNow;
            SettledDefeat[] batch = [new(10 * i + 1, 4035, 5, [], true, 51, 5, now),
                new(10 * i + 2, 5, 4037, [], true, 5, 51, now),
                new(10 * i + 3, 1, 5, [4038, 2], true, 51, 5, now),
                new(10 * i + 4, 5, 1, [], true, 5, 51, now)];
            var snapshot = new GameSnapshot(new Dictionary<int, int>(), roster.ToDictionary(x => x.Key, x => new PersonSnapshot(x.Value.Force, 4)));
            feed.Subscriber!.Invoke(feed, batch, snapshot);
            check(session.State.Running && feed.Subscriber != null, $"011 第 {i} 旬混合结算持续订阅 {session.State.Status}");
            var history = session.State.View!.History.Count;
            feed.Subscriber!.Invoke(feed, batch, snapshot);
            game = session.State.View!;
            check(game.Pair(1, 2).Direct == i + 1 && game.Hate(1, 5).Wins == i + 1 &&
                game.Hate(1, 5).Losses == i + 1 && game.History.Count == history,
                $"011 第 {i} 旬正规击破与重放各一次");
            check(!game.Pairs.Values.Cast<KarmaLink>().Concat(game.Hatreds.Values).Any(l => l.A >= 4033 || l.B >= 4033) &&
                roster[3].Likes[0] == 4035 && roster[4].Dislikes[0] == 4035,
                $"011 第 {i} 旬无临时主败、助攻、好友连带及旧分继承");
        }
        await session.PauseAsync();
        session = new KarmaSession(folder, Check, Read, Commit);
        await session.StartAsync(feed, null, false);
        check(session.State.Running && session.State.View!.Pair(1, 2).Direct == 18 &&
            session.State.View.Hate(1, 5).Losses == 18, "011 重启后延续正规人的战绩");
        int before = commits;
        byte[] unchanged = File.ReadAllBytes(save);
        roster[7] = roster[7] with { Name = "同号换人" };
        feed.Subscriber!.Invoke(feed, [], empty);
        check(!session.State.Running && session.State.Status.Contains("身份") && commits == before &&
            unchanged.SequenceEqual(File.ReadAllBytes(save)) && feed.Subscriber == null, "011 普通换名暂停、不写盘");
        Console.WriteLine("011 18 旬 4033–4038 复用，36 场正规击破、36 场临时主败，各重读一次，普通换人仍拒绝");
    }

    private static async Task ConfirmedReconnect(Action<bool, string> check, Feed feed, string folder, HashSet<string> owned)
    {
        string file = KarmaSession.Scope(feed) + ".json";
        owned.Add(file);
        string save = Path.Combine(folder, file);
        async Task Exercise(string scenario, bool allowed)
        {
            var game = World();
            game.Month = 9065 / 3;
            game.Settings = CompactDefaults();
            game.UpdatedDefaults = true;
            for (int id = 17; id <= 40; ++id) game.People[id] = new(id, $"将{id}", 1);
            game.People[4038] = new(4038, "贼将", 51) { Missing = true, Available = false };
            foreach (int id in new[] { 596, 3051 }) game.People[id] = new(id, $"将{id}", 5);
            foreach ((int id, int winner) in new[] { (3020, 596), (3073, 596), (3016, 3051) })
            {
                game.People[id] = new(id, $"将{id}", 1);
                game.Apply(new($"saved{id}", 9065, winner, id, []));
            }
            if (scenario == "已还原") game.Restored = true;
            if (scenario == "生效关系") { game.Pair(1, 2).Bond = 60; game.Reconcile(); }
            if (scenario == "奖励") game.Rewards.Add((1L << 32) | 2);
            if (scenario == "轮换") game.LikeRotation[1] = game.Month;
            if (scenario == "历史关联") game.History.Add(new(game.Month, "old", 1, 2, "直接配合", 0, 6, true));
            int count = scenario switch { "空日志" => 0, "满环" => 1998, _ => 111 };
            ulong[] trail = Enumerable.Range(1, count).Select(i => (ulong)i).ToArray();
            var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 251);
            var prior = new KarmaSave(1, KarmaSession.Scope(feed), Guid.NewGuid(), 500, 20, 9065, $"a{count}", count, game, trail);
            var json = JsonSerializer.SerializeToNode(prior, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
            var old = json["Game"]!.AsObject();
            StripBalance(old);
            if (scenario == "新版进度") old["RangeAware"] = true;
            else old.Remove("RangeAware");
            foreach (var person in old["People"]!.AsObject()) person.Value!.AsObject().Remove("Quarantined");
            foreach (var entry in old["History"]!.AsArray())
            {
                entry!.AsObject().Remove("PreviousA");
                entry.AsObject().Remove("PreviousB");
            }
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(json);
            var before = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
            });
            File.WriteAllBytes(save, before);
            var roster = game.People.Where(x => !x.Value.Missing).ToDictionary(x => x.Key,
                x => x.Value with { Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] });
            if (scenario != "没有复用") roster[4038] = new(4038, "贼将", 47);
            switch (scenario)
            {
                case "改名": roster[3] = roster[3] with { Name = "换人" }; break;
                case "生死": roster[3].Dead = true; break;
                case "亲爱": roster[3].Likes[2] = 4; break;
                case "厌恶": roster[4].Dislikes[2] = 5; break;
                case "减员": roster.Remove(4); break;
                case "增员": roster.Add(41, new(41, "新增", 2)); break;
                case "有分转势力": roster[3020].Force = 7; break;
                case "奖励": case "轮换": case "历史关联": roster[1].Force = 7; break;
                case "无关16": case "无关17":
                    for (int id = 17; id < (scenario == "无关16" ? 33 : 34); id++) roster[id].Force = 7;
                    break;
                case "进程": battle = battle with { ProcessStarted = 501 }; break;
                case "日历": battle = battle with { Calendar = 21 }; break;
            }
            int turn = scenario switch { "同旬" or "同旬分支" => 9065, "日期回退" => 9064, "跨两旬" => 9067, _ => 9066 };
            int append = scenario switch { "同旬" => 1, "同旬分支" => 0, "追加16" => 16, "追加17" => 17, _ => 2 };
            ulong[] after = [.. trail, .. Enumerable.Range(1, append).Select(i => (ulong)(count + i))];
            if (scenario == "假增长") after = [501, 502, .. trail];
            if (scenario is "异支" or "同旬分支") after[22] = 9999;
            var source = roster.Keys.ToDictionary(k => k, k => new byte[0x200]);
            var frame = new Frame(battle, turn, "step", after.Length, roster, source, after);
            check(!KarmaSession.CanResume(prior, feed.Epoch, frame), $"013 普通自动重连不得放宽 {scenario}");
            int reads = 0, writes = 0;
            Frame Read(Feed _)
            {
                if (++reads == 1) return frame;
                if (scenario == "确认后日志切换")
                    return frame with { LogAnchor = "next", LogCount = after.Length + 1, LogTrail = [.. after, 10000] };
                if (scenario == "确认后名册切换")
                {
                    var changed = new Dictionary<int, KarmaOfficer>(roster) { [12] = roster[12] with { Force = 3 } };
                    return frame with { People = changed };
                }
                return frame;
            }
            void Commit(Feed _, Frame verified, KarmaEngine next, Action commit)
            {
                writes++;
                var edits = NativeGameReader.PlanKarma(verified, next, id => id * 512L);
                check(verified.ReadOnlyResume && edits.Edits.Count == 0 && edits.Targets.Count == 0,
                    $"013 受控恢复纯进度不写名单 {scenario}");
                commit();
            }
            var session = new KarmaSession(folder, _ => {}, Read, Commit);
            Exception? error = null;
            try { await session.StartAsync(feed, null, false); }
            catch (Exception e) when (e is InvalidOperationException or IOException) { error = e; }
            if (!allowed)
            {
                check(error != null && !session.State.Running && feed.Subscriber == null && writes == 0 &&
                    before.SequenceEqual(File.ReadAllBytes(save)), $"013 拒绝且保留原件 {scenario}");
                return;
            }
            check(error == null && reads >= 2 && writes == 1 && session.State.Running &&
                feed.Subscriber != null, $"013 手动确认同局 {scenario} {error?.Message}");
            var restored = session.State.View!;
            check(restored.History.Count == 3 && restored.Seen.SetEquals(game.Seen) &&
                restored.Hate(3020, 596).Score == 8 && restored.Hate(3073, 596).Score == 8 &&
                restored.Hate(3016, 3051).Score == 8 && restored.Month == turn / 3 && restored.Clock == game.Clock,
                "013 三组各 8 分原样保留，不补算空档");
            Console.WriteLine($"013 {scenario} 9065→{turn} 日志 {count}→{after.Length}，三条各8，零名单提案");
            await session.PauseAsync();
        }
        foreach (string name in new[] { "现场形状", "同旬", "追加16", "无关16" }) await Exercise(name, true);
        foreach (string name in new[] { "进程", "日历", "日期回退", "跨两旬", "空日志", "满环", "假增长", "异支",
            "同旬分支", "追加17", "没有复用", "已还原", "生效关系", "改名", "生死", "亲爱", "厌恶", "增员",
            "减员", "有分转势力", "无关17", "奖励", "轮换", "历史关联", "确认后日志切换", "确认后名册切换", "新版进度" })
            await Exercise(name, false);
        Console.WriteLine("013 27 组异常保护，原件保留，未订阅");
    }

    private static void StripBalance(System.Text.Json.Nodes.JsonObject old)
    {
        StripHostility(old);
        old.Remove("BalancedDefaults");
        old["Settings"]!.AsObject().Remove("PartnerHate");
        old["Settings"]!.AsObject().Remove("AvengeBond");
        foreach (var pair in old["Pairs"]!.AsObject()) pair.Value!.AsObject().Remove("AvengeTurn");
        foreach (var hate in old["Hatreds"]!.AsObject()) hate.Value!.AsObject().Remove("AvengeLoss");
    }

    private static void StripBond(System.Text.Json.Nodes.JsonObject old)
    {
        old.Remove("MilderDefaults");
        old["Settings"]!.AsObject().Remove("Homecoming");
        old.Remove("FallDefaults");
        old.Remove("SharedTurns");
        old.Remove("MeritAwards");
        foreach (var (property, range) in KarmaSettings.Fields)
            if (range.Group is "同袍" or "协力" or "君臣") old["Settings"]!.AsObject().Remove(property.Name);
        foreach (var person in old["People"]!.AsObject())
            foreach (string name in new[] { "Status", "RulerId" }) person.Value!.AsObject().Remove(name);
        foreach (var pair in old["Pairs"]!.AsObject())
            foreach (string name in new[] { "LastDirectMonth", "ValidDirect", "DirectTurn", "InTurn", "Recruited", "Promoted" })
                pair.Value!.AsObject().Remove(name);
        foreach (var hate in old["Hatreds"]!.AsObject())
            foreach (string name in new[] { "DefeatTurn", "DefeatOrder", "DefeatForce", "LastLossAt", "DefeatAt" })
                hate.Value!.AsObject().Remove(name);
    }

    private static void StripHostility(System.Text.Json.Nodes.JsonObject old)
    {
        StripBond(old);
        old.Remove("HostilityDefaults");
        old.Remove("SiegeAwards");
        foreach (var (property, range) in KarmaSettings.Fields)
            if (range.Group is "交锋" or "牵连") old["Settings"]!.AsObject().Remove(property.Name);
        foreach (var pair in old["Pairs"]!.AsObject()) pair.Value!.AsObject().Remove("ReleasedOnDeath");
        foreach (var hate in old["Hatreds"]!.AsObject())
            foreach (string name in new[] { "DuelLosses", "Captures", "MutualLossAwarded" })
                hate.Value!.AsObject().Remove(name);
    }

    private static async Task RulerAuthority(Action<bool, string> check, Feed origin, string folder, HashSet<string> owned)
    {
        var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 251);
        long n = 30;
        foreach (string mode in new[] { "战时在位", "战后继位", "战后被俘", "快照缺失", "快照不符", "跳旬" })
        {
            var feed = origin with { Campaign = origin.Campaign + ++n };
            var world = Campaign().People;
            if (mode == "战后继位") { world[5].Status = 4; world[5].RulerId = 0; }
            var people = world.ToDictionary(x => x.Key, x => new PersonSnapshot(x.Value.Force, x.Value.Status));
            if (mode == "快照缺失") people.Remove(5);
            if (mode == "快照不符") people[5] = new(5, 4);
            int turn = 9000;
            owned.Add(KarmaSession.Scope(feed) + ".json");
            Frame Read(Feed _) => new(battle, turn, "same", 2, world.ToDictionary(x => x.Key,
                x => x.Value with { Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] }), []);
            var state = new KarmaSession(folder, _ => { }, Read, (_, _, _, save) => save());
            await state.StartAsync(feed, null, false);
            if (mode == "战后继位") { world[5].Status = 1; world[5].RulerId = 5; }
            if (mode == "战后被俘") { world[5].Status = 6; world[5].Force = 0; world[5].RulerId = 0; }
            if (mode == "跳旬") turn += 2;
            feed.Subscriber!.Invoke(feed, [new(501, 1, 5, [2], true, 1, 5, DateTimeOffset.UtcNow)],
                new GameSnapshot(new Dictionary<int,int>(), people));
            int expected = mode is "战时在位" or "战后被俘" ? 15 : 9;
            check(state.State.Running && state.State.View!.Pair(1, 2).Bond == expected,
                "024 会话战前君主证据 " + mode);
            await state.PauseAsync();
        }
        Console.WriteLine("024 会话核实战前在位，战后被俘保留，继位、证据不足和跳旬不追授");
    }

    private static async Task Appointments(Action<bool, string> check, Feed feed, string folder, HashSet<string> owned)
    {
        var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 251);
        int turn = 9000, commits = 0;
        var world = Campaign().People;
        var snapshot = new GameSnapshot(new Dictionary<int, int>(),
            world.ToDictionary(x => x.Key, x => new PersonSnapshot(x.Value.Force, x.Value.Status)));
        void Status(int id, int status, int force = 1, int ruler = 4)
        {
            world[id].Status = status;
            world[id].Force = force;
            world[id].RulerId = ruler;
        }
        Status(1, 5, 0, 0);
        Status(3, 3);
        Status(7, 5, 0, 0);
        Status(11, 5, 0, 0);
        Status(12, 5, 0, 0);
        Status(15, 5, 0, 0);
        world[9].Dislikes[0] = 4;
        owned.Add(KarmaSession.Scope(feed) + ".json");
        Frame Read(Feed _) => new(battle, turn, "same", 2, world.ToDictionary(x => x.Key, x => x.Value with
            { Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] }), []);
        KarmaSession Open() => new(folder, _ => { }, Read, (_, _, next, save) =>
        {
            save();
            commits++;
            foreach (var (id, person) in world)
            {
                person.Likes = [.. next.People[id].Likes];
                person.Dislikes = [.. next.People[id].Dislikes];
            }
        });
        var state = Open();
        await state.StartAsync(feed, null, false);
        int Bond(int id, int ruler = 4) => state.State.View!.Pairs.Values.FirstOrDefault(
            p => p.A == Math.Min(id, ruler) && p.B == Math.Max(id, ruler))?.Bond ?? 0;
        void Pulse()
        {
            feed.Subscriber!.Invoke(feed, [], snapshot);
            check(state.State.Running, "026 空脉冲未暂停 " + state.State.Status);
        }
        Pulse();
        check(Bond(3) == 0 && state.State.View!.History.Count == 0, "026 启动已在任者不追计");
        int before = commits;
        Status(2, 3);
        Pulse();
        check(Bond(2) == 0 && commits == before, "026 同旬无战绩脉冲先不奖励、不落盘");
        Status(13, 3);
        Pulse();
        Status(13, 4);
        Pulse();
        check(commits == before, "026 同旬纯身份闪变无磁盘写入");
        turn++;
        Pulse();
        check(Bond(2) == 5 && state.State.View!.History.Single().Reason.Contains("升任太守"),
            "026 空战绩下一旬确认升任");
        check(Bond(13) == 0, "026 同旬4→3→4闪变不授奖");
        Status(1, 4);
        Pulse();
        check(Bond(1) == 6 && state.State.View!.History.Any(e => e.Reason.Contains("在野入仕")),
            "026 无势力在野者5→4");
        Status(1, 3);
        Pulse();
        check(Bond(1) == 6, "026 入仕后同旬升任先不发");
        turn++;
        Pulse();
        check(Bond(1) == 11 && state.State.View!.Pair(1, 4) is { Direct: 0, Shared: 0, Reverse: 0 },
            "026 入仕后升任两项独立，跨一旬有效");
        Status(3, 4);
        Pulse();
        Status(3, 3);
        Pulse();
        await state.PauseAsync();
        Status(7, 4);
        state = Open();
        await state.StartAsync(feed, null, false);
        Pulse();
        turn++;
        Pulse();
        check(Bond(7) == 0 && Bond(3) == 0 && Bond(1) == 11, "026 重新接续不补入仕或未确认升任，已有得分保留");
        Status(1, 5, 0, 0);
        Pulse();
        Status(1, 4);
        Pulse();
        Status(1, 3);
        Pulse();
        turn++;
        Pulse();
        check(Bond(1) == 11, "026 每对每类仅第一次，重启后仍有效");
        Status(8, 3);
        Pulse();
        var absent = world[8];
        world.Remove(8);
        Pulse();
        world[8] = absent with { Status = 3 };
        Status(9, 3);
        Status(10, 3, 5, 5);
        Status(11, 4, 1, 0);
        Pulse();
        turn++;
        Pulse();
        check(Bond(8) == 0 && Bond(9) == 0 && Bond(10, 5) == 0 && Bond(11) == 0,
            "026 缺员重现、敌对、换势力与不明君主不计");
        Status(3, 4);
        Pulse();
        Status(3, 3);
        Pulse();
        Status(12, 4);
        turn += 2;
        Pulse();
        check(Bond(12) == 0 && Bond(3) == 0, "026 跳旬不补入仕或待确认升任");
        await state.ChangeAsync(feed, engine => { engine.Settings.Promote = 0; engine.Settings.Recruit = 0; });
        Status(12, 3);
        Status(15, 4);
        Pulse();
        turn++;
        Pulse();
        check(Bond(12) == 0 && Bond(15) == 0, "026 两项归零");
        await state.ChangeAsync(feed, engine =>
            { engine.Settings.Promote = 5; engine.Settings.Recruit = 6; engine.Settings.Cooperate = false; });
        Status(13, 3);
        Pulse();
        turn++;
        Pulse();
        check(Bond(13) == 0, "026 并肩作战关闭不结算");
        await state.ChangeAsync(feed, engine => { engine.Settings.Cooperate = true; engine.Pair(4, 14).Bond = 35; });
        Status(14, 3);
        await state.ChangeAsync(feed, engine => engine.Settings.Direct = 9);
        check(Bond(14) == 35, "026 运行中改设置不提前发放");
        turn++;
        Pulse();
        check(Bond(14) == 40 && Friends(state.State.View!, 4, 14) && world[4].Likes.Contains(14) && world[14].Likes.Contains(4),
            "026 设置路径登记后在下一旬无事件时即时写入亲爱");
        Status(13, 4);
        Pulse();
        await state.ChangeAsync(feed, engine => { engine.Pair(4, 13).Bond = 35; engine.Pair(2, 3).Bond = 43; });
        Status(13, 3);
        Pulse();
        check(Bond(13) == 35 && !Friends(state.State.View!, 2, 3), "026 新升任尚未确认，旧候补不补入");
        turn++;
        await state.ChangeAsync(feed, engine => engine.Settings.Direct = 8);
        check(Bond(13) == 40 && Friends(state.State.View!, 4, 13) && world[4].Likes.Contains(13) &&
            world[13].Likes.Contains(4) && !Friends(state.State.View!, 2, 3),
            "026 下一旬首帧为设置应用，只为刚达标的任命双向写入");
        Status(16, 3);
        Pulse();
        Status(4, 4, 1, 3);
        Status(3, 1, 1, 3);
        Status(16, 3, 1, 3);
        turn++;
        Pulse();
        check(Bond(16, 3) == 0 && Bond(16) == 0, "026 同势力换主不追授");
        await state.PauseAsync();
        Console.WriteLine("026 入仕+6、升任下一旬+5，35→40即时建立；同旬回转、重启、跳旬、重复、缺员和换主保护");
    }

    private static async Task Surrender(Action<bool, string> check, Feed origin, string folder, HashSet<string> owned)
    {
        int index = 0;
        foreach (string mode in new[] { "6ms", "22ms", "79ms", "同批", "证据缺失", "换战局", "换会话", "换场", "换主将",
            "换旧主", "换胜方", "换败方", "转仕他国", "死亡", "亲爱", "身份不明" })
        {
            var feed = origin with { Campaign = origin.Campaign + 100 + ++index };
            owned.Add(KarmaSession.Scope(feed) + ".json");
            var world = Campaign().People;
            var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 251);
            Frame Read(Feed _) => new(battle, 9000, "same", 2, world.ToDictionary(x => x.Key,
                x => x.Value with { Likes = [..x.Value.Likes], Dislikes = [..x.Value.Dislikes] }), []);
            var state = new KarmaSession(folder, _ => { }, Read, (_, _, next, save) => { save(); world = next.People; });
            await state.StartAsync(feed, null, false);
            var t = DateTimeOffset.UtcNow;
            var previous = new GameSnapshot(new Dictionary<int, int> { [2] = 5 },
                world.ToDictionary(p => p.Key, p => new PersonSnapshot(p.Value.Force, p.Value.Status)));
            var current = new GameSnapshot(new Dictionary<int, int> { [2] = 1 }, previous.People);
            ForceRosterRecord[] lords = [new(5, "刘备", 2, 5), new(1, "曹操", 1, 4)];
            var ledger = new SettledHostilities(feed.Database, feed.Campaign, feed.Session, feed.Pid);
            var fall = new BattleEventRecord(942, feed.Session, "city_fall", 2, 4, null, 5, 1, t,
                "city_state_plus_named_suppression_log");
            var at = t.AddMilliseconds(1300);
            var end = fall with { Id = 943, ObservedAt = at, Kind = "force_fall", Evidence = "force_destroyed:401" };
            var log = new GameLogEvidence(401, feed.Session, at, 1, "刘备军灭亡了。", "", "");
            ledger.Derived(t, previous, current, lords, [lords[1]], mode == "同批" ? [] : [fall], []);
            world[5].Force = 0;
            world[5].Status = 6;
            if (mode != "同批")
            {
                feed.Subscriber!.Invoke(feed, ledger.Drain(t, t), previous);
                check(state.State.View!.Hate(5, 4).Score == 18, "027 末城先记18 " + mode);
            }
            world[5].Force = mode == "转仕他国" ? 6 : 1;
            world[5].Status = mode == "身份不明" ? 0 : 4;
            if (mode == "死亡") { world[5].Dead = true; world[5].Status = 9; }
            if (mode == "亲爱") world[5].Likes[0] = 4;
            int delay = mode switch { "22ms" => 22, "79ms" => 79, _ => 6 };
            if (mode != "同批") ledger.Derived(at.AddMilliseconds(-delay), current, current, [lords[1]], [lords[1]], [fall], []);
            ledger.Derived(at, current, current, [lords[1]], [lords[1]], [fall, end], [log]);
            var ready = ledger.Drain(at, t).ToArray();
            var e = ready.Single(x => x.Kind == "destroyed");
            var source = e.Siege!;
            ready[Array.IndexOf(ready, e)] = e with { Siege = mode switch
            {
                "证据缺失" => null, "换战局" => source with { Campaign = 999 }, "换会话" => source with { Session = 999 },
                "换场" => source with { CityEvent = 945 }, "换主将" => source with { Actor = 2 },
                "换旧主" => source with { Lord = 1 }, "换胜方" => source with { Attacker = 6 },
                "换败方" => source with { Owner = 6 }, _ => source
            }};
            feed.Subscriber!.Invoke(feed, ready, current);
            feed.Subscriber!.Invoke(feed, ready, current);
            var result = state.State.View!;
            bool verified = mode is "6ms" or "22ms" or "79ms" or "同批";
            check(state.State.Running && result.Hate(5, 4).Score == (verified ? 50 : 18) &&
                world[5].Dislikes.Contains(4) == verified && !world[4].Dislikes.Contains(5) &&
                result.Pairs.Values.All(p => p.A != p.B), "027 先归降后报灭国 " + mode);
            await state.PauseAsync();
        }
        Console.WriteLine("027 从采集到会话，君主破城、原主先归降，分批18+32或同批50，同势力仅凭完整同场证据记仇");
    }

    private static async Task HostilityLedger(Action<bool, string> check, Feed feed, string folder, HashSet<string> owned)
    {
        long campaign = feed.Campaign, session = feed.Session;
        var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 251);
        var world = World().People;
        var previous = new GameSnapshot(new Dictionary<int, int> { [2] = 1 },
            world.ToDictionary(p => p.Key, p => new PersonSnapshot(p.Value.Force, p.Key is 1 or 5 ? 1 : 4)));
        var current = new GameSnapshot(new Dictionary<int, int> { [2] = 5 }, previous.People);
        ForceRosterRecord[] lords = [new(1, "刘备", 1, 1), new(5, "曹操", 2, 5)];
        owned.Add(KarmaSession.Scope(feed) + ".json");
        Frame Read(Feed _) => new(battle, 9000, "same", 2, world.ToDictionary(item => item.Key,
            item => item.Value with { Likes = [.. item.Value.Likes], Dislikes = [.. item.Value.Dislikes] }), []);
        KarmaSession Open() => new(folder, _ => { }, Read, (_, _, next, save) => { save(); world = next.People; });
        var state = Open();
        var probes = new ProbeEventWriter(campaign, session, feed.Database);
        var ledger = new SettledHostilities(feed.Database, campaign, session, 100);
        var before = DateTimeOffset.UtcNow.AddSeconds(-20);
        DuelResolvedProbeEvent Duel(string key, DateTimeOffset when) =>
            new(when, when.ToString("O"), 100, "{}", key, 5, 2, 0, 1, 68, 3, 5, 2);
        var early = Duel("early", before);
        probes.Append([early]);
        ledger.Observe([early], previous);
        var old = ledger.Drain(before, before.AddMinutes(-1));
        check(old.Count == 1, "018 旧单挑样本有效");
        await state.StartAsync(feed, null, false);
        var time = DateTimeOffset.UtcNow;
        feed.Subscriber!.Invoke(feed, old, previous);
        check(state.State.View!.Seen.Count == 0, "018 启用前已提交单挑不追算");
        var duel = Duel("duel", time);
        var start = new DuelStartedProbeEvent(time, time.ToString("O"), 100, "{}", "start", 5, 2, 100, 200);
        var draw = duel with { WinnerId = null, LoserId = null, FirstHp = 10, SecondHp = 10, SourceKey = "draw" };
        var wrong = duel with { SourceKey = "invalid", FirstHp = 1, SecondHp = 10 };
        var pid = duel with { GamePid = 200, SourceKey = "pid" };
        probes.Append([start, draw, wrong, pid]);
        ledger.Observe([start, draw, wrong, pid, duel], previous);
        check(ledger.Drain(time, before).Count == 0, "018 排除单挑开始、平局、矛盾HP、进程不符和未提交记录");
        probes.Append([duel, duel]);
        ledger.Observe([duel, duel], previous);
        var first = ledger.Drain(time, before);
        check(first is [{ Kind: "duel", Winner: 5, Loser: 2, WinnerForce: 5, LoserForce: 1 }],
            "018 单挑回链原胜负与双方势力");
        feed.Subscriber!.Invoke(feed, first, previous);
        feed.Subscriber!.Invoke(feed, first, previous);
        ledger.Observe([duel], previous);
        check(ledger.Drain(time, before).Count == 0 && state.State.View!.Hate(2, 5).Score == 10,
            "018 原探针与重投回调均去重");
        var other = new SettledHostilities(feed.Database, campaign, session + 100, 100);
        other.Observe([duel], previous);
        check(other.Drain(time, before).Count == 0, "018 不跨监控取单挑记录");
        var hook = new CaptureProbeEvent(time, time.ToString("O"), 100, "{}", "cap", 2, 5, 100, 1000, 1);
        probes.Append([hook]);
        ledger.Observe([hook], previous);
        check(ledger.Drain(time.AddSeconds(6), before).Count == 0, "018 只有抓捕探针，未获状态证据不记");
        using var db = new SqliteConnection(feed.Database);
        db.Exec($"INSERT INTO events(campaign_id,session_id,observed_at,kind,certainty,person_id,old_force_id,new_force_id,old_status,new_status) " +
            $"VALUES({campaign},{session},'{time:O}','person_status_changed','state_only',2,1,0,4,6)");
        long changed = db.ScalarLong("SELECT last_insert_rowid()");
        db.Exec($"INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,target_id,old_force_id,evidence,source_state_event_id) " +
            $"VALUES({campaign},{session},'{time:O}','capture',2,1,'person_entered_prisoner_status_captor_unknown',{changed})");
        long captured = db.ScalarLong("SELECT last_insert_rowid()");
        check(probes.ReconcileCaptures() == 1, "018 迟到状态与抓捕探针唯一回链");
        var second = ledger.Drain(time.AddSeconds(8), before);
        check(second is [{ Kind: "capture", Winner: 5, Loser: 2, LoserForce: 1 }] && second[0].Id == captured,
            "018 延后确认被俘，按旧势力归属");
        feed.Subscriber!.Invoke(feed, second, previous);
        check(state.State.View!.Hate(2, 5) is { Score: 22, Losses: 0, Streak: 0, LastLoss: -1 },
            "018 单挑和被俘共22，原击破统计不动");
        foreach (string mode in new[] { "无转变", "城陷改判", "跨界", "延时", "清空" })
        {
            var invalid = new SettledHostilities(feed.Database, campaign, session, 100);
            invalid.Observe([hook], previous);
            if (mode == "无转变") db.Exec($"UPDATE events SET new_status=4 WHERE id={changed}");
            if (mode == "城陷改判") db.Exec($"UPDATE battle_events SET kind='city_fall' WHERE id={captured}");
            if (mode == "清空") invalid.Clear();
            check(invalid.Drain(time.AddSeconds(mode == "延时" ? 3 : 8), mode == "跨界" ? time.AddSeconds(1) : before).Count == 0,
                $"018 抓捕拒绝 {mode}");
            if (mode == "无转变") db.Exec($"UPDATE events SET new_status=6 WHERE id={changed}");
            if (mode == "城陷改判") db.Exec($"UPDATE battle_events SET kind='capture' WHERE id={captured}");
        }
        await state.PauseAsync();
        state = Open();
        await state.StartAsync(feed, null, false);
        feed.Subscriber!.Invoke(feed, [.. first, .. second], previous);
        check(state.State.Running && state.State.View!.Hate(2, 5).Score == 22 &&
            state.State.View.Seen.Count == 2, "018 重启保留、历史重投无增量");
        var clock = DateTimeOffset.UtcNow;
        feed.Subscriber!.Invoke(feed, [new(801, 5, 3, [], true, 5, 1, clock.AddSeconds(1))], previous);
        feed.Subscriber!.Invoke(feed, [new(802, 4, 5, [], true, 1, 5, clock, "capture")], previous);
        check(state.State.Running && state.State.View!.Pair(3, 4).Bond == 0 &&
            state.State.View.Hate(5, 4).Score == 12, "023 会话传递抓捕原时间，拒绝代偿后来的旧败");
        feed.Subscriber!.Invoke(feed, [new(803, 4, 5, [], true, 1, 5, clock.AddSeconds(2), "duel")], previous);
        check(state.State.Running && state.State.View!.Pair(3, 4).Bond == 4, "023 晚到抓捕不妨碍后续代友");
        await state.PauseAsync();
        Console.WriteLine("018 合成 SQLite 真实探针写入、迟到抓捕补链、单挑+10 被俘+12、回调去重和重启保留");
        HostilityDerived(check, feed, previous, current, lords, time, db, first[0].Id);
    }

    private static void HostilityDerived(Action<bool, string> check, Feed feed, GameSnapshot previous,
        GameSnapshot current, ForceRosterRecord[] lords, DateTimeOffset time, SqliteConnection db, long duelId)
    {
        long session = feed.Session;
        SettledHostilities NewLedger() => new(feed.Database, feed.Campaign, session, 100);
        var boundary = time.AddSeconds(-1);
        var fall = new BattleEventRecord(201, session, "city_fall", 2, 5, null, 1, 5, time,
            "city_state_plus_named_suppression_log");
        var end = fall with { Id = 202, Kind = "force_fall", Evidence = "force_destroyed:401" };
        var log = new GameLogEvidence(401, session, time, 1, "刘备军灭亡了。", "", "");
        var ledger = NewLedger();
        ledger.Derived(time, previous, current, lords, [lords[1]], [fall, end], [log]);
        var siege = ledger.Drain(time, boundary);
        check(siege.Count == 2 && siege.All(x => x.Winner == 5 && x.Loser == 1 && x.Id == fall.Id) &&
            siege.Select(x => x.Kind).Order().SequenceEqual(new[] { "city", "destroyed" }), "018 失城与亡国按同一末城交付");
        check(siege.All(e=>e.Siege is {CityId:2} proof && proof.Campaign==feed.Campaign && proof.Session==session &&
            proof.CityEvent==201 && proof.Actor==5 && proof.Lord==1 && proof.Attacker==5 && proof.Owner==1),
            "033 原始署名城陷与灭亡均须交付同一战役、会话、城号及双方归属");
        ledger.Derived(time, previous, current, lords, [lords[1]], [fall, end], [log]);
        check(ledger.Drain(time, boundary).Count == 0, "018 重读城陷不发重复事件");
        foreach (string issue in new[] { "缺主", "伪证", "无署名", "会话错", "非城市", "无变化" })
        {
            var row = issue switch
            {
                "伪证" => fall with { Evidence = "unknown" }, "无署名" => fall with { ActorId = null },
                "会话错" => fall with { SessionId = session + 1 }, "非城市" => fall with { CityId = 57 }, _ => fall
            };
            ledger = NewLedger();
            ledger.Derived(time, previous, issue == "无变化" ? previous : current,
                issue == "缺主" ? [] : lords, [lords[1]], [row, end], [log]);
            check(ledger.Drain(time, boundary).Count == 0, $"018 守住旧主与破城主将证据 {issue}");
        }
        ledger = NewLedger();
        ledger.Derived(time, previous, current, lords, [lords[1]], [fall, end], []);
        check(ledger.Drain(time, boundary) is [{ Kind: "city" }], "018 没有灭国日志只算失城");
        var rebel = new ForceRosterRecord(7, "赵云", 3, 3);
        var change = new PrisonerStatusEvidence(901, session, 3, 1, 7, time, 4, 1);
        var revolt = new GameSnapshot(previous.Cities, new Dictionary<int, PersonSnapshot>(previous.People) { [3] = new(7, 1) });
        ledger = NewLedger();
        ledger.Derived(time, previous, revolt, lords, lords, [], [], [change]);
        check(ledger.Drain(time, boundary).Count == 0, "019 名册未刷新不猜测自立");
        ledger.Derived(time.AddSeconds(1), revolt, revolt, lords, [.. lords, rebel], [], []);
        var late = ledger.Drain(time.AddSeconds(1), boundary);
        Console.WriteLine($"019 赵云4→1，势力名册滞后1秒，确认自立 {late.Count} 条，预期1");
        check(late is [{ Kind: "independence", Id: 901, Winner: 3, Loser: 1 }] && late[0].ObservedAt == time,
            "019 晚到名册确认原始自立事件");
        ledger.Derived(time.AddSeconds(2), revolt, revolt, lords, [.. lords, rebel], [], []);
        check(ledger.Drain(time.AddSeconds(2), boundary).Count == 0, "019 晚到自立只发一次");
        foreach (string issue in new[] { "军团滞后", "清空", "过期", "换主", "继位", "转仕", "读档", "无效编号",
            "原册不明", "跨会话", "势力变更" })
        {
            ledger = NewLedger();
            var early = issue == "军团滞后" ? new GameSnapshot(previous.Cities,
                new Dictionary<int, PersonSnapshot>(previous.People) { [3] = new(1, 1) }) : revolt;
            var status = issue switch
            {
                "军团滞后" => change with { NewForceId = 1 }, "无效编号" => change with { StateEventId = 0 },
                "跨会话" => change with { SessionId = session + 1 }, _ => change
            };
            ledger.Derived(time, previous, early, issue == "原册不明" ? [] : lords, lords, [], [], [status]);
            if (issue == "清空") ledger.Clear();
            if (issue == "转仕") ledger.Derived(time.AddMilliseconds(500), early, previous, lords, lords, [], []);
            var confirmAt = time.AddSeconds(issue == "过期" ? 4 : 1);
            ForceRosterRecord[] after = issue switch
            {
                "换主" => [lords[0] with { RulerId = 4 }, lords[1], rebel],
                "继位" => [lords[1], rebel with { ForceId = 1 }], _ => [.. lords, rebel]
            };
            var latest = issue == "势力变更" ? new GameSnapshot(previous.Cities,
                new Dictionary<int, PersonSnapshot>(previous.People) { [3] = new(6, 1) }) : early;
            ledger.Derived(confirmAt, early, latest, lords, after, [], []);
            var delivered = ledger.Drain(confirmAt, issue == "读档" ? time.AddMilliseconds(500) : boundary);
            check(issue == "军团滞后" ? delivered is [{ Kind: "independence", Id: 901, WinnerForce: 7 }] :
                delivered.Count == 0, "019 延后保护 " + issue);
        }
        ledger = NewLedger();
        ledger.Derived(time, previous, revolt, lords, [.. lords, rebel], [], [], [change]);
        check(ledger.Drain(time, boundary) is [{ Id: 901, Kind: "independence", Winner: 3, Loser: 1, WinnerForce: 7, LoserForce: 1 }],
            "019 部下自立新势力，明确旧主");
        ledger.Derived(time.AddSeconds(1), previous, revolt, lords, [.. lords, rebel], [], [], [change]);
        check(ledger.Drain(time.AddSeconds(1), boundary).Count == 0, "019 重复观察同一次自立");
        foreach (string issue in new[] { "旧主换人", "继位", "转仕", "缺旧主", "旧势力", "势力不符",
            "缺变更", "无记录", "跨会话", "旧身份错", "新身份错", "原势力错", "旧事件", "他人变更" })
        {
            ledger = NewLedger();
            ForceRosterRecord[] after = issue switch
            {
                "旧主换人" => [lords[0] with { RulerId = 4 }, lords[1], rebel],
                "继位" => [lords[1], rebel with { ForceId = 1 }], _ => [.. lords, rebel]
            };
            var now = issue == "转仕" ? previous : issue == "势力不符" ? new GameSnapshot(previous.Cities,
                new Dictionary<int, PersonSnapshot>(previous.People) { [3] = new(6, 1) }) : revolt;
            var row = issue switch
            {
                "跨会话" => change with { SessionId = session + 1 }, "旧身份错" => change with { OldStatus = 1 },
                "新身份错" => change with { NewStatus = 5 }, "原势力错" => change with { OldForceId = 5 },
                "旧事件" => change with { ObservedAt = time.AddMinutes(-1) }, "他人变更" => change with { PersonId = 4 },
                _ => change
            };
            ledger.Derived(time, previous, now, issue == "缺旧主" ? [] : issue == "旧势力" ?
                [.. lords, rebel with { RulerId = 4 }] : lords, after, [], [],
                issue == "缺变更" ? null : issue == "无记录" ? [] : [row]);
            check(ledger.Drain(time, boundary).Count == 0, "019 自立保护 " + issue);
        }
        var emperor = log with { Id = 402, FirstText = "曹操自立为帝，定国号为魏。" };
        ledger = NewLedger();
        ledger.Derived(time, previous, previous, lords, lords, [], [emperor]);
        check(ledger.Drain(time, boundary) is [{ Kind: "emperor", Winner: 5, Loser: 1 }], "019 首次公告固定当时君主");
        var successor = new GameSnapshot(previous.Cities,
            new Dictionary<int, PersonSnapshot>(previous.People) { [1] = new(0, 9), [2] = new(1, 1) });
        ForceRosterRecord[] nextLords = [lords[0] with { RulerId = 2, RulerName = "刘禅" }, lords[1]];
        ledger.Derived(time.AddSeconds(1), previous, successor, lords, nextLords, [], [emperor]);
        check(ledger.Drain(time.AddSeconds(1), boundary).Count == 0, "019 同一称帝公告不能再投给继任君主");
        ledger.Derived(time.AddSeconds(2), successor, successor, nextLords, nextLords, [],
            [emperor with { Id = 403, ObservedAt = time.AddSeconds(2) }]);
        check(ledger.Drain(time.AddSeconds(2), boundary) is [{ Kind: "emperor", Winner: 5, Loser: 2 }],
            "019 新公告按新的君主集确认");
        foreach (string issue in new[] { "正常", "刺史", "旧日志", "同名", "跨局" })
        {
            ledger = NewLedger();
            var record = issue switch
            {
                "刺史" => emperor with { FirstText = "曹操自称为刺史。" }, "旧日志" => emperor with { ObservedAt = boundary.AddSeconds(-1) },
                "跨局" => emperor with { SessionId = session + 1 }, _ => emperor
            };
            ledger.Derived(time, previous, previous, lords, issue == "同名" ?
                [lords[0] with { RulerName = "曹操" }, lords[1]] : lords, [], [record]);
            var result = ledger.Drain(time, boundary);
            check(issue == "正常" ? result is [{ Kind: "emperor", Winner: 5, Loser: 1 }] : result.Count == 0,
                "019 称帝唯一君主 " + issue);
        }
        var dead = new GameSnapshot(previous.Cities, new Dictionary<int, PersonSnapshot>(previous.People) { [2] = new(0, 9) });
        var duel = new BattleEventRecord(duelId, session, "duel", null, 5, 2, null, null, time, "duel_result_flags_and_hp_hook");
        string evidence = "status_9_changed_to_dead:4;duel_slain;killer_officer=5";
        db.Exec($"INSERT INTO battle_events(campaign_id,session_id,observed_at,kind,actor_id,target_id,old_force_id,new_force_id,evidence) " +
            $"VALUES({feed.Campaign},{session},'{time.AddSeconds(1):O}','death',5,2,1,5,'{evidence}')");
        var death = new BattleEventRecord(db.ScalarLong("SELECT last_insert_rowid()"), session, "death", null, 5, 2,
            1, 5, time.AddSeconds(1), evidence);
        foreach (string issue in new[] { "正常", "多单挑", "不明凶手", "未死亡", "边界", "改判处决" })
        {
            ledger = NewLedger();
            BattleEventRecord[] rows = issue switch
            {
                "多单挑" => [duel, duel with { Id = 888 }, death], "不明凶手" => [duel, death with { ActorId = null }],
                _ => [duel, death]
            };
            ledger.Derived(time.AddSeconds(2), previous, issue == "未死亡" ? previous : dead, lords, lords, rows, []);
            check(ledger.Drain(time.AddSeconds(8), boundary).Count == 0, "018 留待战死改判 " + issue);
            if (issue == "改判处决") db.Exec($"UPDATE battle_events SET evidence='executed' WHERE id={death.Id}");
            var result = ledger.Drain(time.AddSeconds(20), issue == "边界" ? time.AddMilliseconds(100) : boundary);
            check(issue == "正常" ? result is [{ Kind: "death", Winner: 5, Loser: 2 }] : result.Count == 0, "018 战死归因 " + issue);
        }
        Console.WriteLine("018 战死延迟回查、失城与灭国同场；019 旧部自立、称帝、继位/刺史/重读/同名保护");
    }

    internal static async Task CaptureAsync(Action<bool, string> check)
    {
        var checks = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Parent?.Parent;
        if (checks?.Name != "checks" || checks.Parent?.Name != "2.0.1" ||
            checks.Parent.Parent?.Name != "栗子看海工具" || checks.Parent.Parent.Parent?.Name != "dev" ||
            checks.Parent.Parent.Parent.Parent?.Name != "outputs")
            throw new InvalidOperationException("仅使用本版固定 checks");
        var directory = new DirectoryInfo(Path.Combine(checks.FullName, "fixtures", "karma-session"));
        void Guard()
        {
            for (DirectoryInfo? p = new(directory.FullName); p != null; p = p.Parent)
                if (p.Exists && p.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("拒绝目录联接 " + p.FullName);
        }
        Guard();
        if (directory.Exists) throw new IOException("需先核实遗留目录 " + directory.FullName);
        directory.Create();
        var owned = new HashSet<string> { "war.sqlite3", "war.sqlite3-shm", "war.sqlite3-wal", "war.sqlite3-journal" };
        try
        {
            string database = Path.Combine(directory.FullName, "war.sqlite3");
            using var store = new RecordDatabase(database);
            long campaign = store.EnsureCampaign("合成局");
            long session = store.StartSession(campaign, 100, new string('c', 64));
            var feed = new Feed(100, "synthetic.exe", 201, database, campaign, session, "合成局", Guid.NewGuid(), default);
            await Appointments(check, feed with { Campaign = campaign + 19 }, directory.FullName, owned);
            await RulerAuthority(check, feed, directory.FullName, owned);
            await Surrender(check, feed, directory.FullName, owned);
            long side = store.EnsureCampaign("合成交锋");
            await HostilityLedger(check, feed with { Campaign = side, Session = store.StartSession(side, 100, new string('d', 64)) },
                directory.FullName, owned);
            await ConfirmedReconnect(check, feed with { Campaign = campaign + 13 }, directory.FullName, owned);
            await ReusedSlots(check, feed with { Campaign = campaign + 11 }, directory.FullName, owned);
            string name = KarmaSession.Scope(feed) + ".json";
            owned.Add(name);
            string save = Path.Combine(directory.FullName, name);
            var world = World().People;
            var battle = new NativeGameReader.LiveBattle(100, 500, 200, 201, 10, 20, 200);
            var snapshot = new GameSnapshot(new Dictionary<int, int>(), world.ToDictionary(x => x.Key,
                x => new PersonSnapshot(x.Value.Force, 4)));
            var forces = world.ToDictionary(x => x.Key, x => x.Value.Force);
            int turn = 120, writes = 0;
            string anchor = "original";
            Dictionary<int, KarmaOfficer> Copy(Dictionary<int, KarmaOfficer> people) => people.ToDictionary(x => x.Key,
                x => x.Value with { Likes = [.. x.Value.Likes], Dislikes = [.. x.Value.Dislikes] });
            void Verify(Feed current)
            {
                if (!ReferenceEquals(current, feed)) throw new IOException("合成进程切换");
            }
            Frame Read(Feed current)
            {
                Verify(current);
                return new(battle, turn, anchor, 2, Copy(world), []);
            }
            void Commit(Feed current, Frame frame, KarmaEngine next, Action done)
            {
                Verify(current);
                if (frame.Turn != turn || frame.LogAnchor != anchor) throw new IOException("进度变化");
                done();
                world = Copy(next.People.Where(x => !x.Value.Missing).ToDictionary(x => x.Key, x => x.Value));
                writes++;
            }
            KarmaSession Open() => new(directory.FullName, Verify, Read, Commit);
            var writer = new CaptureObservationWriter(campaign, session, database);
            var start = DateTimeOffset.UtcNow;
            var baseline = CaptureEvidenceFrame.Empty(start) with
            {
                UnitsValid = true, DamageValid = true, DefeatEnabled = true, PersonForces = forces
            };
            writer.WriteFrame(baseline);
            void Send(int n, int winner, int assist)
            {
                var time = DateTimeOffset.UtcNow;
                writer.WriteFrame(baseline with
                {
                    ObservedAt = time, Defeats = [new($"round{n}", time, 43, 5, winner, 5, 1)],
                    RawDamageEvents = [new((ulong)n, "unit", 0, 5, 10, assist, null, 0)]
                });
                check(writer.LastDefeats.Count == 1 && writer.LastDefeats[0].Assists.SequenceEqual(new[] { assist }),
                    $"合成局 {n} 真实战绩写入器已确认助攻");
                if (n == 2)
                    feed.Subscriber!.Invoke(feed, [new SettledDefeat(9000, 16, 5, [], true, 1, 5, time),
                        .. writer.LastDefeats], snapshot);
                else feed.Subscriber?.Invoke(feed, writer.LastDefeats, snapshot);
            }
            Send(1, 1, 2);
            var engine = Open();
            await engine.StartAsync(feed, PriorDefaults(), false);
            check(engine.State.Running && engine.State.View!.Seen.Count == 0, "D08 启用前历史不倒灌");
            var returning = world[16];
            world.Remove(16);
            Send(2, 1, 2);
            check(engine.State.Running && engine.State.View!.Pair(1, 2).Bond == 10 &&
                engine.State.View.People[16].Missing && !world.ContainsKey(16), "F03→F10 同帧减员仍结算");
            check(engine.State.Status.Contains("跳过 1") && engine.State.View!.Seen.Count == 2 &&
                engine.State.View.History.Count(e => e.Key.EndsWith("/9000")) == 1, "008 同批缺员仅跳过该场");
            int unchanged = writes;
            feed.Subscriber!.Invoke(feed, [], snapshot);
            check(engine.State.Running && writes == unchanged, "缺员稳定期相同空帧不反复写盘");
            await engine.PauseAsync();
            int paused = writes;
            turn += 3 * 42;
            Send(3, 1, 2);
            check(!engine.State.Running && writes == paused && feed.Subscriber == null, "D08 停用期间无落盘");
            await engine.StartAsync(feed, null, false);
            world[17] = new(17, "新登场", 1);
            Send(4, 2, 1);
            check(engine.State.Running && engine.State.View!.People.ContainsKey(17) &&
                engine.State.View.Pair(1, 2).Bond == 30 && engine.State.View.People[16].Missing, "F03→F10 增员未漏算");
            world[16] = returning;
            Send(5, 1, 2);
            feed.Subscriber!.Invoke(feed, [new SettledDefeat(9000, 16, 5, [], true, 1, 5, DateTimeOffset.UtcNow)], snapshot);
            check(engine.State.View!.History.Count(e => e.Key.EndsWith("/9000")) == 1 &&
                !engine.State.View.Hatreds.Values.Any(h => h.B == 16), "008 缺员重现不补算已跳过的击破");
            check(engine.State.Running && !engine.State.View!.People[16].Missing && engine.State.View.Pair(1, 2).Bond == 40 &&
                world[1].Likes.Contains(2) && world[2].Likes.Contains(1), "D08 恢复后首次互助及名单，不追溯停用时段");
            var game = engine.State.View!;
            var partners = KarmaQuery.Rows(game, "搭档榜");
            check(partners.Count == 1 && partners[0].主将 == "同名" && partners[0].对方 == "同名" &&
                partners[0].Matches("0001") && partners[0].Matches("0002") &&
                partners[0].状态.Contains("40") && partners[0].CanLock, "搭档榜同名编号搜索、分数和锁定资格");
            check(KarmaQuery.Rows(game, "宿敌榜").Any(x => x.A == 5 && x.B == 1 && x.状态.Contains("40")) &&
                KarmaQuery.Rows(game, "关系动态").Any(x => x.状态.Contains("40") && x.详情.Contains("直接配合")) &&
                game.History.Any(x => x.Key.StartsWith($"{session}/") && x.After == 40) &&
                KarmaQuery.Summary(game).Contains("亲爱 1"), "宿敌、动态来源和亲爱计数");
            await engine.PauseAsync();
            feed = feed with { Epoch = Guid.NewGuid() };
            engine = Open();
            await engine.StartAsync(feed, null, false);
            check(engine.State.View!.Pair(1, 2).Bond == 40 && engine.State.View.Seen.Count == 4, "D05 重启匹配历史含已跳过事件");
            var plan = await engine.PreviewAsync(feed);
            check(!engine.State.Running && plan.Count == 1 && plan.Conflicts == 0 && world[1].Likes.Contains(2),
                "还原预览暂停且不提交");
            await engine.RestoreAsync(plan);
            check(!world[1].Likes.Contains(2) && !world[2].Likes.Contains(1) && engine.State.View!.Restored,
                "还原双向关系");
            await engine.StartAsync(feed, null, false);
            Send(6, 1, 2);
            Send(7, 2, 1);
            check(engine.State.View!.Pair(1, 2).Bond == 20 && engine.State.View.History.Any(e => e.Reason.Contains("还原")),
                "还原后保留历史且不得重复发首次奖励");
            await engine.PauseAsync();
            feed = feed with { Epoch = Guid.NewGuid() };
            anchor = "fork";
            var before = File.ReadAllBytes(save);
            bool refused = false;
            try { await engine.StartAsync(feed, null, false); }
            catch (InvalidOperationException e) when (e.Message.Contains("待确认")) { refused = true; }
            check(refused && !engine.State.Running && before.SequenceEqual(File.ReadAllBytes(save)), "D05 同旬异支拒绝覆盖");
            string previous = name + "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(before)) + ".previous";
            owned.Add(previous);
            await engine.StartAsync(feed, null, true);
            check(engine.State.Running && engine.State.View!.Pair(1, 2).Bond == 0, "D04 明确另立起点");
            check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(directory.FullName, previous))), "D04 分支原件保留");
            File.WriteAllText(save, "external");
            int committed = writes;
            Send(8, 1, 2);
            check(!engine.State.Running && committed == writes && File.ReadAllText(save) == "external",
                "外部修改导致暂停，不丢失原件");
            check(store.ScalarLong("SELECT COUNT(*) FROM battle_events WHERE kind='unit_defeat'") == 8,
                "暂停、还原、另立起点不影响战绩库");
            foreach (var prior in new[] { PriorDefaults(), PriorDefaults() with { Loss = 12 },
                PriorDefaults() with { Decay = false }, CompactDefaults(), CompactDefaults() with { LikeLimit = 2 },
                CompactDefaults() with { UnhateAt = 11, UnlikeAt = 18 }, CompactDefaults() with { Friends = false } })
            {
                var legacy = new KarmaEngine { People = Copy(world), Settings = prior, Month = turn / 3 };
                legacy.Pair(1, 2).Bond = 21;
                legacy.Seen.Add("existing");
                legacy.History.Add(new(legacy.Month, "existing", 1, 2, "直接配合", 11, 21));
                var data = new KarmaSave(1, KarmaSession.Scope(feed), feed.Epoch, battle.ProcessStarted,
                    battle.Calendar, turn, anchor, 2, legacy);
                var json = JsonSerializer.SerializeToNode(data, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
                var old = json["Game"]!.AsObject();
                StripBalance(old);
                if (prior.Direct == 6)
                {
                    old["UpdatedDefaults"] = true;
                    old["RangeAware"] = true;
                }
                else
                {
                    old.Remove("UpdatedDefaults");
                    old.Remove("RangeAware");
                }
                foreach (var entry in old["History"]!.AsArray())
                {
                    entry!.AsObject().Remove("Like");
                    entry.AsObject().Remove("PreviousA");
                    entry.AsObject().Remove("PreviousB");
                }
                foreach (var person in old["People"]!.AsObject().Select(p => p.Value!.AsObject()))
                {
                    person.Remove("Missing");
                    person.Remove("ForceName");
                    person.Remove("Quarantined");
                }
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
                }));
                var expected = prior == PriorDefaults() || prior == CompactDefaults()
                    ? new KarmaSettings() : prior with { PartnerHate = 3, AvengeBond = 5 };
                foreach (var (property, range) in KarmaSettings.Fields)
                    if (range.Group is "交锋" or "牵连" or "同袍" or "协力" or "君臣")
                        property.SetValue(expected, property.GetValue(new KarmaSettings()));
                for (int restart = 0; restart < 2; restart++)
                {
                    engine = Open();
                    await engine.StartAsync(feed, null, false);
                    var restored = engine.State.View!;
                    check(engine.State.Running && restored.BalancedDefaults && restored.Settings == expected &&
                        restored.Pair(1, 2).Bond == 21 &&
                        restored.History.Single().After == 21 && restored.Seen.SetEquals(["existing"]) &&
                        KarmaQuery.Rows(restored, "关系动态").Single().状态.Contains("亲爱值 +10"),
                        $"旧完整默认仅升级一次，保留自定义、得分和历史 {prior.Loss} {prior.Decay} {restart}");
                    await engine.PauseAsync();
                }
                if (prior == CompactDefaults())
                {
                    var custom = prior with { PartnerHate = 3, AvengeBond = 5 };
                    await engine.StartAsync(feed, custom, false);
                    await engine.PauseAsync();
                    engine = Open();
                    await engine.StartAsync(feed, null, false);
                    check(engine.State.View!.Settings == custom, "014 升级后主动恢复旧慢速参数，重启不再覆盖");
                    await engine.PauseAsync();
                }
            }
            Console.WriteLine("014 旧两套完整推荐及五套自定义，保留既有分数、去重键与历史，重复启动不覆盖");
            foreach (string mode in new[] { "升级", "自定", "已升级" })
            {
                var settings = PreviousPace() with { Early = 1, Middle = 2, Late = 3 };
                if (mode == "自定") settings.HateAt = 53;
                var oldGame = new KarmaEngine
                {
                    Settings = settings, UpdatedDefaults = true, BalancedDefaults = true,
                    RangeAware = true, People = Copy(world), Month = turn / 3, Clock = 23
                };
                oldGame.Hate(1, 5).Score = 28;
                oldGame.Hate(1, 5).Idle = 12;
                oldGame.History.Add(new(oldGame.Month, "prev", 1, 5, "被击破", 12, 28, false));
                oldGame.Seen.Add("prev");
                var oldSave = new KarmaSave(1, KarmaSession.Scope(feed), feed.Epoch, battle.ProcessStarted,
                    battle.Calendar, turn, anchor, 2, oldGame);
                var json = JsonSerializer.SerializeToNode(oldSave, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
                var old = json["Game"]!.AsObject();
                if (mode != "已升级")
                {
                    StripHostility(old);
                    foreach (var (property, range) in KarmaSettings.Fields)
                        if (range.Group is "交锋" or "牵连" or "同袍" or "协力" or "君臣")
                            property.SetValue(settings, property.GetValue(new KarmaSettings()));
                }
                else old["HostilityDefaults"] = true;
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
                }));
                for (int startNo = 0; startNo < 2; ++startNo)
                {
                    engine = Open();
                    await engine.StartAsync(feed, null, false);
                    var loaded = engine.State.View!;
                    check(loaded.Settings == (mode == "升级" ? new KarmaSettings() : settings) &&
                        loaded.HostilityDefaults && loaded.Hate(1, 5) is { Score: 28, Idle: 12 } &&
                        loaded.History.Count == 1 && loaded.Clock == 23 && loaded.Seen.SetEquals(["prev"]) &&
                        !world[1].Dislikes.Contains(5), $"020 旧平衡版 {mode} 第{startNo + 1}次启用不补扣、28不触发");
                    await engine.PauseAsync();
                }
            }
            Console.WriteLine("020 平衡版旧默认升级，自定义与已升级不动，保留历史、28分、时钟和闲置期");
            {
                var prior = new KarmaEngine
                {
                    Settings = PreviousPace() with { Direct = 9, CityMerit = 6, DestroyMerit = 12 }, HostilityDefaults = true, BalancedDefaults = true,
                    UpdatedDefaults = true, RangeAware = true, People = Copy(world), Month = turn / 3
                };
                var oldPair = prior.Pair(1, 2);
                oldPair.Bond = 21;
                oldPair.Direct = 4;
                oldPair.LastMonth = prior.Month - 1;
                prior.Seen.Add("old-bond");
                prior.History.Add(new(prior.Month - 1, "old-bond", 1, 2, "直接配合", 12, 21, true));
                var envelope = new KarmaSave(1, KarmaSession.Scope(feed), feed.Epoch, battle.ProcessStarted,
                    battle.Calendar, turn, anchor, 2, prior);
                var json = JsonSerializer.SerializeToNode(envelope, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
                StripBond(json["Game"]!.AsObject());
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
                }));
                engine = Open();
                await engine.StartAsync(feed, null, false);
                var active = engine.State.View!;
                check(engine.State.Running && active.Settings == prior.Settings && active.Seen.SetEquals(["old-bond"]) &&
                    active.History.Single().After == 21 && active.Pair(1, 2) is { Direct: 4, ValidDirect: 0, LastDirectMonth: -1 },
                    "021–026 前版存量保留旧设置和历史，仅新项取默认");
                feed.Subscriber!.Invoke(feed, [new(9701, 1, 5, [2], true, 1, 5, DateTimeOffset.UtcNow)], snapshot);
                check(engine.State.View!.Pair(1, 2) is { Bond: 30, Direct: 5, ValidDirect: 1 },
                    "021/024 旧次数和互动月份不视为第五次或连续额外");
                await engine.PauseAsync();
                Console.WriteLine("021–026 前版旧档 21→30，仅加原自定义 9，不重算旧月份和次数");
            }
            foreach (string mode in new[] { "前版", "缺君臣", "手调论功", "手调灭国", "改开关", "缺单项", "慢速", "启动草稿",
                "末城版", "改扣分", "旧版草稿", "改回早期", "末城版改开关", "缺扣分" })
            {
                var prior = new KarmaEngine
                {
                    Settings = PreviousPace(), HostilityDefaults = true, BalancedDefaults = true,
                    UpdatedDefaults = true, RangeAware = true, People = Copy(world), Month = turn / 3
                };
                if (mode is "末城版" or "改扣分" or "旧版草稿" or "改回早期" or "末城版改开关" or "缺扣分")
                {
                    prior.FallDefaults = true;
                    if (mode != "改回早期") prior.Settings = FallPace();
                    if (mode == "改扣分") prior.Settings.KillRelief = 20;
                    if (mode == "末城版改开关") prior.Settings.Reverse = false;
                }
                if (mode == "手调论功") { prior.Settings.CityMerit = 6; prior.Settings.DestroyMerit = 12; }
                if (mode == "手调灭国") prior.Settings.Destroyed = 50;
                if (mode == "改开关") prior.Settings.Decay = false;
                if (mode == "慢速") prior.Settings = CompactDefaults();
                prior.Hate(1, 5).Score = 35;
                prior.Hate(1, 5).Idle = 7;
                prior.SiegeAwards.Add("prev/1", 35);
                prior.Seen.Add("prev/destroyed/1/1");
                prior.History.Add(new(prior.Month, "prev/destroyed/1/1", 1, 5, "灭国", 15, 35, false));
                var data = new KarmaSave(1, KarmaSession.Scope(feed), feed.Epoch, battle.ProcessStarted,
                    battle.Calendar, turn, anchor, 2, prior);
                var json = JsonSerializer.SerializeToNode(data, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
                var old = json["Game"]!.AsObject();
                old.Remove("MilderDefaults");
                old["Settings"]!.AsObject().Remove("Homecoming");
                if (!prior.FallDefaults) old.Remove("FallDefaults");
                if (mode == "缺扣分") old["Settings"]!.AsObject().Remove("KillRelief");
                if (mode == "缺君臣") StripBond(old);
                if (mode == "缺单项") old["Settings"]!.AsObject().Remove("Destroyed");
                var payload = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
                }));
                var draft = mode switch
                {
                    "启动草稿" => new KarmaSettings { CityLost = 13 },
                    "旧版草稿" => FallPace(),
                    _ => null
                };
                var expected = mode switch
                {
                    "前版" or "缺君臣" or "末城版" => new KarmaSettings(),
                    "缺扣分" => prior.Settings with { KillRelief = 20 },
                    "缺单项" => prior.Settings with { Destroyed = 50 },
                    _ => draft ?? prior.Settings
                };
                for (int n = 0; n < 2; n++)
                {
                    engine = Open();
                    await engine.StartAsync(feed, n == 0 ? draft : null, false);
                    var restored = engine.State.View!;
                    check(restored.MilderDefaults && restored.FallDefaults && restored.Settings == expected &&
                        restored.Hate(1, 5) is { Score: 35, Idle: 7, Active: false } && restored.SiegeAwards["prev/1"] == 35 &&
                        restored.Seen.SetEquals(prior.Seen) && restored.History.Single().After == 35,
                        $"028 {mode} 第{n + 1}次启用，旧灭国仍为35，不重算");
                    await engine.PauseAsync();
                }
                if (mode is not ("前版" or "末城版")) continue;
                await engine.StartAsync(feed, prior.Settings, false);
                await engine.PauseAsync();
                engine = Open();
                await engine.StartAsync(feed, null, false);
                check(engine.State.View!.Settings == prior.Settings, "028/029 主动改回旧推荐，重启保留 " + mode);
                await engine.PauseAsync();
            }
            Console.WriteLine("028/029 末城版、已升级前版、缺君臣旧版、个人设置和启动草稿，旧灭国35不重算，主动调回旧值重启保留");
            {
                var custom = new KarmaSettings { Homecoming = 11, Direct = 19, LikeLimit = 4, Decay = false,
                    HateAt = 51, UnhateAt = 40, Early = 2, Late = 9 };
                await engine.StartAsync(feed, custom, false);
                await engine.PauseAsync();
                var envelope = JsonSerializer.Deserialize<JsonElement>(File.ReadAllBytes(save));
                var json = System.Text.Json.Nodes.JsonNode.Parse(envelope.GetProperty("Payload").GetBytesFromBase64())!;
                json["Game"]!["Settings"]!.AsObject().Remove("Homecoming");
                var payload = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
                }));
                engine = Open();
                await engine.StartAsync(feed, null, false);
                check(engine.State.View!.Settings == (custom with { Homecoming = 20 }), "030 旧手调仅补缺失归途20");
                await engine.PauseAsync();
                await engine.StartAsync(feed, new() { Homecoming = 0 }, false, new HashSet<string> { "Homecoming" });
                check(engine.State.View!.Settings == (custom with { Homecoming = 0 }), "030 先手调一项不覆盖其他设置");
                await engine.PauseAsync();
                await engine.StartAsync(feed, KarmaSettings.Preset(KarmaPreset.Hard), false,
                    KarmaSettings.Events.Select(f => f.Property.Name).ToHashSet());
                await engine.PauseAsync();
                engine = Open();
                await engine.StartAsync(feed, null, false);
                var restored = engine.State.View!;
                check(restored.Settings is { LikeLimit: 4, Decay: false, Early: 2, Late: 9, HateAt: 51, UnhateAt: 40,
                    Homecoming: 14 } && restored.Settings.IdentifyPreset() == KarmaPreset.Hard &&
                    restored.Hate(1, 5).Score == 35 && restored.History.Single().After == 35, "030 先选预设后启用、重读和旧分保护");
                await engine.ChangeAsync(feed, g => g.Settings.Homecoming = 27);
                await engine.PauseAsync();
                engine = Open();
                await engine.StartAsync(feed, null, false);
                check(engine.State.View!.Settings.Homecoming == 27 && engine.State.View.Settings.IdentifyPreset() == KarmaPreset.Custom,
                    "030 手调应用后重启识别自定义");
                await engine.PauseAsync();
            }
            foreach (string op in new[] { "启动", "应用", "解锁", "暂停应用", "暂停解锁" })
            {
                bool unlock = op.EndsWith("解锁", StringComparison.Ordinal);
                bool pausedChange = op.StartsWith("暂停", StringComparison.Ordinal);
                var legacy = World();
                legacy.Settings = CompactDefaults();
                legacy.UpdatedDefaults = true;
                legacy.RangeAware = true;
                legacy.Month = turn / 3;
                legacy.Pair(3, 4).Bond = 40;
                legacy.Hate(3, 5).Score = 45;
                legacy.Reconcile();
                legacy.Pair(3, 4).Locked = legacy.Hate(3, 5).Locked = unlock;
                legacy.Pair(3, 4).Bond = 35;
                legacy.Hate(3, 5).Score = 41;
                legacy.Pair(7, 8).Bond = 60;
                legacy.People[3].Likes[7] = 9;
                world = Copy(legacy.People);
                var data = new KarmaSave(1, KarmaSession.Scope(feed), feed.Epoch, battle.ProcessStarted,
                    battle.Calendar, turn, anchor, 2, legacy);
                var json = JsonSerializer.SerializeToNode(data, new JsonSerializerOptions { IgnoreReadOnlyProperties = true })!;
                StripBalance(json["Game"]!.AsObject());
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(json);
                File.WriteAllBytes(save, JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Checksum = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), Payload = payload
                }));
                bool StillActive() => world[3].Likes.Contains(4) && world[4].Likes.Contains(3) && world[3].Dislikes.Contains(5);
                engine = Open();
                await engine.StartAsync(feed, op.EndsWith("应用", StringComparison.Ordinal) ? CompactDefaults() : null, false);
                if (op != "启动")
                {
                    check(StillActive(), $"016 {op} 前保留锁定或低档关系");
                    if (pausedChange) await engine.PauseAsync();
                    await engine.ChangeAsync(feed, draft =>
                    {
                        if (unlock) draft.Pair(3, 4).Locked = draft.Hate(3, 5).Locked = false;
                        else draft.Settings = new();
                    });
                    if (pausedChange)
                    {
                        check(StillActive() && !engine.State.Running, $"016 {op} 仅存配置不写关系");
                        engine = Open();
                        await engine.StartAsync(feed, null, false);
                    }
                }
                check(engine.State.Running && !world[3].Likes.Contains(4) && !world[4].Likes.Contains(3) &&
                    !world[3].Dislikes.Contains(5) && world[3].Likes[7] == 9 && !world[7].Likes.Contains(8) &&
                    engine.State.View!.Pair(3, 4) is { Bond: 35, Active: false } &&
                    engine.State.View.Hate(3, 5) is { Score: 41, Active: false }, $"016 {op} 只解除低分动态关系");
                await engine.PauseAsync();
            }
            Console.WriteLine("016 合成会话启动、应用、解锁、暂停应用与暂停解锁五条清理路径");
        }
        finally
        {
            Guard();
            var files = directory.GetFiles();
            foreach (var file in files)
            {
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || !owned.Contains(file.Name))
                    throw new IOException("未知测试文件 " + file.FullName);
                using (file.Open(FileMode.Open, FileAccess.Read, FileShare.None)) { }
            }
            foreach (var file in files) file.Delete();
            directory.Delete(false);
        }
    }

    private static void Transaction(Action<bool, string> check)
    {
        var engine = World();
        var present = World().People;
        present.Remove(4);
        engine.Refresh(present);
        var frame = new Frame(new(100, 500, 200, 201, 10, 20, 200), 120, "A", 2, present,
            present.Keys.ToDictionary(x => x, _ => new byte[0x200]));
        engine.People[4].Likes[0] = 1;
        engine.People[4035] = new(4035, "贼将", 51);
        engine.People[4035].Likes[0] = 2;
        frame.Source[4035] = new byte[0x200];
        engine.People[4000] = new(4000, "山越贼徒", 47);
        engine.People[4100] = new(4100, "另一个人", 1) { Quarantined = true };
        foreach (int id in new[] { 4000, 4100 })
        {
            engine.People[id].Likes[0] = 2;
            frame.Source[id] = new byte[0x200];
        }
        engine.People[1].Likes[0] = 2;
        engine.People[2].Likes[0] = 1;
        engine.People[1].Dislikes[1] = 5;
        frame.Source[1][0xF8 + 18] = 6;
        var proposed = NativeGameReader.PlanKarma(frame, engine, id => id * 0x200L);
        check(proposed.Edits.Select(x => (int)x.Id).Order().SequenceEqual(new[] { 1, 2 }) &&
            proposed.Targets.SetEquals([1, 2, 5, 6]) &&
            proposed.Edits.Single(x => x.Id == 1).After[18] == 5, "008 原生提案跳过暂缺所有者、同时核实新旧目标");
        bool rejected = false;
        try { NativeGameReader.PlanKarma(frame with { ReadOnlyResume = true }, engine, id => id * 0x200L); }
        catch (IOException) { rejected = true; }
        check(rejected, "013 确认接续时阻止非空原生名单提案");
        foreach (int target in new[] { 4, 777, 4035, 4000, 4100 })
        {
            foreach (bool removing in new[] { false, true })
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(frame.Source[1].AsSpan(0xF8 + 18),
                    (ushort)(removing ? target : 6));
                engine.People[1].Dislikes[1] = removing ? -1 : target;
                bool refused = false;
                try { NativeGameReader.PlanKarma(frame, engine, id => id * 0x200L); }
                catch (IOException) { refused = true; }
                check(refused, $"008 原生提案拒绝变化涉及缺席或未知目标 {target} 移除={removing}");
            }
        }
        static NativeGameReader.RelationshipEdit Plan(ushort id, byte target)
        {
            byte[] before = Enumerable.Repeat((byte)255, 32).ToArray();
            byte[] after = [.. before];
            after[0] = target;
            after[1] = 0;
            return new(id, id * 100L, before, after);
        }
        NativeGameReader.RelationshipEdit[] edits = [Plan(1, 2), Plan(2, 1)];
        foreach (string fault in new[] { "none", "target", "short", "late", "external", "commit" })
        {
            var memory = edits.ToDictionary(e => e.Id, e => e.Before.ToArray());
            bool committed = false;
            int writes = 0;
            void VerifyBattle()
            {
                if (fault == "target") throw new IOException("目标已切换");
            }
            void Write(NativeGameReader.RelationshipEdit edit, byte[] bytes)
            {
                writes++;
                if (writes == 2 && fault == "short") memory[edit.Id][0] = bytes[0];
                else memory[edit.Id] = bytes.ToArray();
                if (writes == 2 && fault == "late") memory[1] = edits[0].Before.ToArray();
                if (writes == 2 && fault == "external") memory[1][0] = 8;
            }
            void Commit()
            {
                if (fault == "commit") throw new IOException("记录写入失败");
                committed = true;
            }
            IOException? error = null;
            try { NativeGameReader.ApplyRelationshipEdits(edits, VerifyBattle, e => memory[e.Id], Write, Commit); }
            catch (IOException e) { error = e; }
            if (fault == "none")
                check(error == null && committed && edits.All(e => e.After.SequenceEqual(memory[e.Id])), "D07 两侧确认后提交");
            else
            {
                check(error != null && !committed && (fault != "target" || writes == 0), $"D07 {fault} 未提交");
                if (fault == "external")
                    check(memory[1][0] == 8 && memory[2].SequenceEqual(edits[1].Before), "D07 保留外改，恢复另一侧");
                else
                    check(edits.All(e => e.Before.SequenceEqual(memory[e.Id])), $"D07 {fault} 恢复完整两侧");
            }
        }
    }

    private static void Options(Action<bool, string> check)
    {
        foreach ((int score, int attack, int defense) in new[] {
            (0,0,0), (14,0,0), (15,1,0), (29,1,0), (30,2,0), (44,2,0), (45,3,0),
            (59,3,0), (60,4,-1), (79,4,-1), (80,5,-2), (99,5,-2), (100,6,-3) })
            check(KarmaSettings.Combat(score) == (attack, defense), $"D02 档界 {score}");
        check(KarmaSettings.Combat(85) == (5, -2) && KarmaSettings.Combat(20) == (1, 0) &&
            KarmaSettings.Combat(0) == (0, 0), "D01 三人仅核对理论分档");
        foreach (var invalid in new KarmaSettings[] { new() { LikeAt = 20, UnlikeAt = 20 }, new() { HateAt = 14, UnhateAt = 15 },
            new() { Homecoming = -1 }, new() { Homecoming = 51 }, new() { PartnerHate = -1 }, new() { AvengeBond = -1 }, new() { PartnerHate = 16 }, new() { AvengeBond = 16 },
            new() { LikeLimit = 9 }, new() { HateLimit = -1 }, new() { Witness = 2, Indirect = 3 } })
        {
            bool rejected = false;
            try { invalid.Validate(); }
            catch (ArgumentException) { rejected = true; }
            check(rejected, "D09 阈值或名额不合法");
        }
        new KarmaSettings { LikeLimit = 0, HateLimit = 8, LikeAt = 100, UnlikeAt = 99 }.Validate();
        var g = World();
        g.Settings = new() { Cooperate = false, Defeat = false, Assist = false, Decay = false };
        g.Hate(1, 5).Score = 60;
        g.Hate(2, 5).Score = 60;
        g.Apply(new("off", 1, 1, 5, [2]));
        g.Advance(20);
        check(g.Pair(1, 2).Bond == 0 && g.Hate(5, 1).Score == 0 && g.Hate(5, 2).Score == 0 &&
            g.Hate(1, 5).Score == 40 && g.Hate(2, 5).Score == 53, "关闭新增不阻止复仇");
        g.Settings.Decay = true;
        g.Advance(26);
        check(g.Hate(2, 5).Score == 53, "不补算消退关闭月份");
    }
}
