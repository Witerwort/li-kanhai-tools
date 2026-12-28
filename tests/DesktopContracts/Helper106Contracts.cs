using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using LiKanhaiTools;
using LiKanhaiTools.Native.Game;
using static LiKanhaiTools.Native.Game.NativeGameReader;

internal static class Helper106Contracts
{
    internal static void Run(Action<bool, string> check)
    {
        Deaths(check);
        ForceRanking(check);
        HeartSelection(check);
        Succession(check);
        RandomSelection(check);
        Rollback(check);
    }

    internal static void RunNative(Action<bool, string> check)
    {
        string[] versions =
        [
            @"D:\Entertainment\314曲海V2.7\SAN14PK_SC曲海金戈简中版.exe",
            @"D:\Entertainment\三国志14PK曲海金戈V2.8\SAN14PK_SC曲海金戈简中版.exe",
        ];
        for (int version = 0; version < versions.Length; version++)
        {
            string versionMetadata = versions[version];
            using var memory = new HelperMemory(versionMetadata);
            TrackingIdentity(memory.Battle, check);
            RosterRead(memory, check);
            Model(memory, check);
            NativeHeart(memory, check);
            SpectatorSettings(memory, check);
            Scenario(memory, check);
            GameSettings(memory, startsMixed: version == 1, check);
            NativeSuccession(memory, check);
            NativeRandomSuccession(memory, check);
        }
    }

    private static void TrackingIdentity(LiveBattle battle, Action<bool, string> check)
    {
        check(SameHelperTrackingBattle(battle, battle), "统计同年保持活跃");
        const ushort december30 = (30 << 8) | 12;
        const ushort january1 = (1 << 8) | 1;
        check(SameHelperTrackingBattle(battle, battle with { Year = 201 }, december30, january1),
            "统计同一战局十二月至来年一月继续");
        check(!SameHelperTrackingBattle(battle, battle, december30, january1),
            "统计同年日期倒退即结束旧任务");
        check(!SameHelperTrackingBattle(battle, battle with { Year = 199 }), "统计年份倒退即结束旧任务");
        check(!SameHelperTrackingBattle(battle, battle with { Calendar = battle.Calendar + 8 }) &&
            !SameHelperTrackingBattle(battle, battle with { ProcessStarted = battle.ProcessStarted + 1 }),
            "同 PID 日历重新载入或进程重启时不会继承统计");
    }

    private static void RosterRead(HelperMemory memory, Action<bool, string> check)
    {
        memory.OfficerRecord(1, 1, 1);
        memory.OfficerRecord(1000, 1000, 9);
        memory.OfficerRecord(1001, 2001, 4);
        memory.Set(memory.Forces + 0x1D0 + 0x10, [1, 0]);
        memory.Set(memory.Cities + 0x168 + 0x30, [1]);
        var snapshot = memory.Reader.LoadHelper106();
        check(snapshot.People.Select(person => (person.Officer.Slot, person.Officer.Id))
            .SequenceEqual([(1, 1), (1000, 1000), (1001, 2001)]), "读取助手名册保留 VAN 槽号与实际 ID");
        check(snapshot.Forces is [{ Id: 1, Ruler: 1, Cities: 1 }],
            "读取势力情报关联在位君主及该军团的有效城池");
        check(snapshot.People[2].Hearts.Length == 12 && snapshot.People[2].Hearts.All(level => level == "3"),
            "读取助手武将时显示十二项内心档次");
    }

    private static void NativeHeart(HelperMemory memory, Action<bool, string> check)
    {
        var historical = memory.OfficerRecord(1000, 1000, 4);
        var ancient = memory.OfficerRecord(1001, 2001, 4);
        var batch = new HelperSnapshot(memory.Battle, [historical, ancient], []);
        int[] levels = [5, 0, 1, 0, 0, 0, 0, 0, 4];
        check(memory.Reader.ApplyHelperHeart(batch, [1001], levels, 2) == 1,
            "一键内心原生事务准确写入指定 VAN 槽号");
        byte[] expected = ancient.Record.ToArray();
        BitConverter.GetBytes((short)20).CopyTo(expected, 0x1A2);
        BitConverter.GetBytes((short)-20).CopyTo(expected, 0x1A6);
        BitConverter.GetBytes((short)20).CopyTo(expected, 0x1AA);
        BitConverter.GetBytes((short)10).CopyTo(expected, 0x1B8);
        check(memory.Read(memory.People + 1001 * 0x200, 0x200).SequenceEqual(expected) &&
            memory.Read(memory.People + 1000 * 0x200, 0x200).SequenceEqual(historical.Record),
            "内心写有符号双字节档位、选择军粮且不改相邻历史武将与政策");
        check(Rejected(() => memory.Reader.ApplyHelperHeart(batch, [2001], levels, 2)),
            "把真实 ID 填入 VAN 槽选集会被拒绝");
    }

    private static void SpectatorSettings(HelperMemory memory, Action<bool, string> check)
    {
        memory.Hex(0xD016, "4883F8047EC4");
        memory.Hex(0xD024, "C70204000000");
        memory.Hex(0x28C8AC, "B96400000085C00F450D");
        memory.Set(0x123EA38, BitConverter.GetBytes(4f));
        var snapshot = memory.Reader.LoadHelperSettings("看海设置");
        check(snapshot.Items.Single(item => item.Name == "视角上限").Value == "4",
            "看海设置识别两处镜头和关联滤镜的原值");
        var input = new Dictionary<string, string> { ["视角上限"] = "5", ["征兵系数"] = "200" };
        check(memory.Reader.ApplyHelperSettings(snapshot, input) == 4, "镜头联动写三处，征兵只写系数");
        check(memory.Read(0xD016, 6).SequenceEqual(Convert.FromHexString("4883F8057EC4")) &&
            memory.Read(0xD024, 6).SequenceEqual(Convert.FromHexString("C70205000000")) &&
            BitConverter.ToSingle(memory.Read(0x123EA38, 4)) == 5f &&
            memory.Read(0x28C8AC, 10).SequenceEqual(Convert.FromHexString("B9C800000085C00F450D")),
            "看海事务回读正确并保持指令的其余字节");
        check(Rejected(() => memory.Reader.ApplyHelperSettings(snapshot, input)),
            "旧看海设置快照无法再次应用");
    }

    private static void Model(HelperMemory memory, Action<bool, string> check)
    {
        var person = memory.OfficerRecord(1001, 2001, 4);
        int slot = memory.People + 1001 * 0x200;
        byte[] before = memory.Read(slot, 0x200);
        memory.Reader.ApplyHelperModel(memory.Battle, person, 24);
        byte[] expected = before.ToArray();
        expected[0xDC] = 24;
        check(memory.Read(slot, 0x200).SequenceEqual(expected),
            "模型仅改变 VAN 1001 槽的一个字节并回读 24");
        check(Rejected(() => memory.Reader.ApplyHelperModel(memory.Battle, person, 0)),
            "模型旧快照不得覆盖槽内新值");
        person = person with { Record = expected };
        check(Rejected(() => memory.Reader.ApplyHelperModel(memory.Battle, person, 25)),
            "模型上限外被拒绝");
        memory.Reader.ApplyHelperModel(memory.Battle, person, 0);
        check(memory.Read(slot, 0x200).SequenceEqual(before), "模型可改回 0，周边字段保持");
    }

    private static void Scenario(HelperMemory memory, Action<bool, string> check)
    {
        const int scenario = 0x18EA648;
        var settings = memory.Reader.LoadHelperSettings("剧本设定");
        check(settings.Items.Select(item => item.Name).SequenceEqual(
            ["战死", "单挑", "包围占领", "显示敌部队情报", "合并势力", "敌势力的计略执行", "敌势力的摒弃执行"]),
            "剧本仅加载原版七个可见字段");
        byte[] before = memory.Read(scenario, 0xF0);
        check(memory.Reader.ApplyHelperSettings(settings, new Dictionary<string, string> {
            ["敌势力的计略执行"] = "无" }) == 1, "剧本只写选定的敌方计略");
        byte[] expected = before.ToArray();
        expected[0xE4] = 1;
        check(memory.Read(scenario, 0xF0).SequenceEqual(expected), "敌方计略独立于相邻摒弃字段");
        settings = memory.Reader.LoadHelperSettings("剧本设定");
        check(memory.Reader.ApplyHelperSettings(settings, new Dictionary<string, string> {
            ["敌势力的摒弃执行"] = "多" }) == 1, "剧本只写选定的敌方摒弃");
        expected[0xE8] = 1;
        check(memory.Read(scenario, 0xF0).SequenceEqual(expected), "敌方摒弃独立于相邻计略字段");
        settings = memory.Reader.LoadHelperSettings("剧本设定");
        var changes = new Dictionary<string, string>
        {
            ["战死"] = "无",
            ["单挑"] = "无",
            ["包围占领"] = "无",
            ["显示敌部队情报"] = "部分",
            ["合并势力"] = "无",
        };
        memory.Set(scenario + 0xD0, [1]);
        expected[0xD0] = 1;
        check(Rejected(() => memory.Reader.ApplyHelperSettings(settings, changes)),
            "剧本批末字段冲突使整批拒绝");
        check(memory.Read(scenario, 0xF0).SequenceEqual(expected), "剧本冲突不写前面合法字段");
        settings = memory.Reader.LoadHelperSettings("剧本设定");
        check(memory.Reader.ApplyHelperSettings(settings, changes) == 4, "剧本批量只写四个确有变化的字段");
        expected[0x08] = 3;
        expected[0x94] = expected[0x98] = expected[0xAC] = 1;
        check(memory.Read(scenario, 0xF0).SequenceEqual(expected), "剧本七项枚举回读及保留间隔和尾部");
        settings = memory.Reader.LoadHelperSettings("剧本设定");
        memory.SetTurn(1);
        check(Rejected(() => memory.Reader.ApplyHelperSettings(settings,
            new Dictionary<string, string> { ["战死"] = "标准" })), "同一战局推进后需重新读取剧本设定");
        check(memory.Read(scenario, 0xF0).SequenceEqual(expected), "旬变化后旧剧本请求保持全部七项");
        memory.SetTurn(0);
    }

    private static void GameSettings(HelperMemory memory, bool startsMixed, Action<bool, string> check)
    {
        // Checked against the six individual instruction spans in the two reference EXEs.
        (int Rva, string Initial)[] traits =
        [
            (0x1EAB59, "9090"), (0x1F7375, startsMixed ? "740C" : "9090"), (0x1F7509, startsMixed ? "7413" : "6690"),
            (0x204601, startsMixed ? "66418936" : "90909090"), (0x20D986, "EB"), (0x20D99C, "09"),
        ];
        foreach (var (rva, initial) in traits)
            memory.Hex(rva, initial);
        memory.Hex(0x204802, "0F47");
        memory.Hex(0x20D194, "0F4F");
        memory.Hex(0x5B5A4E, "0F47");
        memory.Hex(0x1EAABE, "0F47");
        memory.Hex(0x6236BF, "72");
        memory.Hex(0x7EC6C0, "72");
        memory.Hex(0x4A4248, "7305");
        memory.Hex(0x78B39F, "0F829A000000");
        memory.Set(0x1E5CBD, [2]);
        memory.Set(0x1F8B9B, [2]);

        const string name = "武将个性上限（9 个）";
        memory.SetTitleScreen(true);
        var settings = memory.Reader.LoadHelperSettings("游戏设置");
        check(settings.Battle is null && settings.ProcessId == Environment.ProcessId,
            "游戏标题界面无武将表或日历时，游戏设置仍绑定正确目标进程");
        check(Rejected(() => memory.Reader.ApplyHelperSettings(settings with { ProcessStarted = settings.ProcessStarted + 1 },
            new Dictionary<string, string> { [name] = "关闭" })),
            "游戏设置会拒绝原 PID 已复用或进程启动标识变化的请求");
        check(Rejected(() => memory.Reader.LoadHelperSettings("剧本设定")),
            "游戏标题界面拒绝需要战局的剧本设定");
        check(settings.Items.Single(item => item.Name == name).Value == (startsMixed ? "混合" : "开启"),
            "个性上限识别曲海 2.7 全开与 2.8 混合的实际指令组合");
        check(memory.Reader.ApplyHelperSettings(settings, new Dictionary<string, string> {
            ["新个性颜色"] = "5 · 蓝色" }) == 2, "修改颜色同步写两处且无需动个性组合");
        check(traits.All(item => memory.Read(item.Rva, item.Initial.Length / 2)
            .SequenceEqual(Convert.FromHexString(item.Initial))), "个性上限状态未被颜色保存隐式改写");
        settings = memory.Reader.LoadHelperSettings("游戏设置");
        var undo = memory.Reader.ApplyHelperSettingsWithUndo(settings, new Dictionary<string, string> { [name] = "开启" });
        check(undo.Reverse.Length == (startsMixed ? 3 : 0), "明确启用仅写未开启位置，全部开启时为无改动");
        check(memory.Reader.LoadHelperSettings("游戏设置").Items.Single(item => item.Name == name).Value == "开启",
            "未进战局即可修改并回读已统一启用的九个性");
        if (startsMixed)
        {
            var last = undo.Reverse[^1];
            memory.Set(last.Offset, last.After);
            check(Rejected(() => memory.Reader.UndoHelperSettings(undo)), "撤销中有外部改动时整批拒绝");
            check(memory.Read(undo.Reverse[0].Offset, undo.Reverse[0].Before.Length).SequenceEqual(undo.Reverse[0].Before),
                "撤销冲突不先恢复之前的无冲突项");
            memory.Set(last.Offset, last.Before);
            check(memory.Reader.UndoHelperSettings(undo) == 3 &&
                traits.All(item => memory.Read(item.Rva, item.Initial.Length / 2)
                    .SequenceEqual(Convert.FromHexString(item.Initial))),
                "撤销恢复曲海 2.8 的原始混合指令组合");
            check(memory.Reader.LoadHelperSettings("游戏设置").Items.Single(item => item.Name == "新个性颜色").Value
                == "5 · 蓝色", "撤销上次个性设置不覆盖更早应用的颜色");
        }
        memory.SetTitleScreen(false);
    }

    private static void NativeSuccession(HelperMemory memory, Action<bool, string> check)
    {
        var former = memory.OfficerRecord(1, 1, 1);
        var successor = memory.OfficerRecord(2, 2, 4);
        var advisor = memory.OfficerRecord(3, 3, 4);
        int force = memory.Forces + 0x1D0;
        int corps = memory.Corps + 0x28;
        memory.Set(force + 0x10, [1, 0]);
        memory.Set(force + 0x52, [3, 0]);
        memory.Set(corps + 0x12, [1, 0]);
        memory.Set(memory.Cities + 0x168 + 0x2E, [1, 0]);
        var snapshot = new HelperSnapshot(memory.Battle, [former, successor, advisor], [new(1, "甲国", 1, 3, 1)]);
        var choices = new Dictionary<int, int> { [1] = 2 };
        memory.Set(memory.People + 2 * 0x200 + 0x196, [1]);
        check(Rejected(() => memory.Reader.ApplyHelperSuccession(snapshot, choices, HelperFormerRulerPolicy.Succession)),
            "继任者忙碌时拒绝交接");
        check(memory.Read(force + 0x10, 2) is [1, 0], "继任拒绝不先行改势力君主");
        memory.Set(memory.People + 2 * 0x200 + 0x196, [0]);
        memory.Set(memory.People + 0x200 + 0x11A, [2, 0, 2, 0]);
        check(Rejected(() => memory.Reader.ApplyHelperSuccession(snapshot, choices, HelperFormerRulerPolicy.Succession)),
            "旧君读取后迁居，虽仍在新驻地也必须重新读取");
        check(memory.Read(force + 0x10, 2) is [1, 0] && memory.Read(corps + 0x12, 2) is [1, 0],
            "迁居拒绝保持势力和军团原君主");
        memory.Set(memory.People + 0x200 + 0x11A, [1, 0, 1, 0]);
        check(memory.Reader.ApplyHelperSuccession(snapshot, choices, HelperFormerRulerPolicy.Succession) == 1,
            "同军团交接实际提交一支势力");
        check(memory.Read(force + 0x10, 2) is [2, 0] && memory.Read(corps + 0x12, 2) is [2, 0],
            "君主链和关联都督均回读为新君");
        check(memory.Read(memory.People + 2 * 0x200 + 0x11E, 2) is [1, 73] &&
            memory.Read(memory.People + 1 * 0x200 + 0x11E, 2) is [3, 0],
            "新君身份与官职正确，原君在保有太守职务时改为太守");
        check(memory.Read(memory.Cities + 0x168 + 0x2E, 2) is [1, 0] &&
            memory.Read(force + 0x52, 2) is [3, 0], "变更君主保留城市太守和原军师");
    }

    private static void NativeRandomSuccession(HelperMemory memory, Action<bool, string> check)
    {
        int force = memory.Forces + 0x1D0;
        int corps = memory.Corps + 0x28;
        int original = memory.People + 0x200;
        int adviser = memory.People + 3 * 0x200;
        int drawn = memory.People + 4 * 0x200;
        int skippedForce = memory.Forces + 3 * 0x1D0;
        int skippedGovernor = memory.Cities + 4 * 0x168 + 0x2E;
        memory.Set(memory.Corps + 2 * 0x28 + 0x10, [2]);
        memory.Set(memory.Corps + 3 * 0x28 + 0x10, [3, 0, 5, 0]);
        memory.Set(skippedForce + 0x10, [5, 0]);
        memory.Set(memory.Cities + 3 * 0x168 + 0x30, [3]);
        memory.RegisterOfficer(4);
        foreach (var policy in new[] { HelperFormerRulerPolicy.Loyal, HelperFormerRulerPolicy.Independent })
        {
            var former = memory.OfficerRecord(1, 1, 1);
            var advisor = memory.OfficerRecord(3, 3, 4);
            var successor = memory.OfficerRecord(4, 4, 4, corps: 2, home: 2);
            var blocked = memory.OfficerRecord(5, 5, 1, corps: 3, home: 3);
            memory.Set(memory.Cities + 0x168 + 0x2E, [1, 0, 1]);
            memory.Set(skippedGovernor, policy == HelperFormerRulerPolicy.Independent ? [5, 0] : [0, 0]);
            memory.Set(memory.People + 5 * 0x200 + 0x196, policy == HelperFormerRulerPolicy.Loyal ? [1] : [0]);
            memory.Set(force + 0x10, [1, 0]);
            memory.Set(force + 0x52, [3, 0]);
            memory.Set(corps + 0x12, [1, 0]);
            var snapshot = new HelperSnapshot(memory.Battle, [former, successor, advisor, blocked],
                [new(1, "甲国", 1, 3, 1), new(3, "丙国", 5, 0, 1)]);
            var plan = memory.Reader.PrepareHelperRandom(snapshot, [1, 3], policy, new Random(1));
            check(plan.Selections.Count == 1 && plan.Selections[1] == 4 &&
                plan.Skipped.Any(row => row.ForceId == 3 && row.Reason.Length > 0),
                $"随机君主 {policy} 抽选前列出治理或任务冲突势力，保留其余势力");
            if (policy == HelperFormerRulerPolicy.Independent)
            {
                check(plan.GovernorTransfers is [1], "随机预览明确列出将交接驻城太守的势力");
                memory.Set(memory.Cities + 0x168 + 0x2E, [0, 0]);
                check(Rejected(() => memory.Reader.ApplyHelperSuccession(snapshot, plan.Selections, policy,
                    historicalPool: true, expectedTransfers: plan.GovernorTransfers)),
                    "预览后驻城太守变动时拒绝执行原计划");
                check(memory.Read(force + 0x10, 2) is [1, 0], "治理预览过期时保持原君主");
                memory.Set(memory.Cities + 0x168 + 0x2E, [1, 0]);
            }
            check(memory.Reader.ApplyHelperSuccession(snapshot, plan.Selections, policy, historicalPool: true,
                expectedTransfers: plan.GovernorTransfers) == 1,
                $"随机君主 {policy} 在合成战局允许跨势力继任");
            check(memory.Read(drawn + 0x118, 9) is [1, 0, 1, 0, 1, 0, 1, 73, 100],
                $"随机君主 {policy} 同步新君军团、驻地、位置、身份、官职和忠诚");
            check(memory.Read(force + 0x52, 2) is [0, 0], $"随机君主 {policy} 清除原军师任命");
            if (policy == HelperFormerRulerPolicy.Loyal)
            {
                check(memory.Read(original + 0x11E, 3) is [3, 0, 120] &&
                    memory.Read(adviser + 0x11E, 3) is [4, 0, 120] &&
                    memory.Read(original + 0x118, 1) is [1] && memory.Read(adviser + 0x118, 1) is [1],
                    "留任模式两人保留原势力且忠诚 120，原君继续任太守");
                check(memory.Read(memory.Cities + 0x168 + 0x2E, 3) is [1, 0, 1],
                    "留任模式不改城市太守和军团");
            }
            else
            {
                check(memory.Read(original + 0x11E, 3) is [5, 0, 0] &&
                    memory.Read(adviser + 0x11E, 3) is [5, 0, 100] &&
                    memory.Read(original + 0x118, 1) is [0] && memory.Read(adviser + 0x118, 1) is [0],
                    "在野模式解除两人军团，忠诚分别设为 0 和 100");
                check(memory.Read(memory.Cities + 0x168 + 0x2E, 3) is [4, 0, 1],
                    "原君仅担任驻城太守时仅把该太守字段交给新任君主");
            }
            byte expectedGovernor = policy == HelperFormerRulerPolicy.Independent ? (byte)5 : (byte)0;
            check(memory.Read(skippedForce + 0x10, 2) is [5, 0] &&
                memory.Read(skippedGovernor, 2) is [var actualGovernor, 0] && actualGovernor == expectedGovernor,
                "交接不会改变已跳过的势力或治理占位");
        }
    }

    private static void Deaths(Action<bool, string> check)
    {
        HelperOfficer[] officers =
        [
            Officer(1000, 9, leadership: 89, strength: 90),
            Officer(0, 9, leadership: 100),
            Officer(1001, 9, leadership: 100),
            Officer(700, 4, leadership: 100),
            Officer(500, 9, leadership: 89, strength: 89),
            Officer(1, 9, leadership: 90, strength: 20),
        ];

        check(Helper106Rules.Deaths(officers).Select(row => row.Slot).Order().SequenceEqual([1, 500, 1000]),
            "死亡统计按 VAN 槽位计入 1 和 1000，排除 0、1001 和仍存活武将");
        check(Helper106Rules.NotableDeaths(officers, 90).Select(row => row.Slot).Order().SequenceEqual([1, 1000]),
            "名将死亡子集允许统率或武力任一项等于阈值");
        check(Helper106Rules.NotableDeaths(officers, 91).Length == 0, "名将死亡阈值可上调");
        check(Helper106Rules.Deaths([]).Length == 0, "无名册时不会显示虚构死亡人数");
    }

    private static void ForceRanking(Action<bool, string> check)
    {
        List<HelperOfficer> officers = Enumerable.Range(1, 12)
            .Select(force => Officer(force, 1, force: force)).Reverse().ToList();
        officers.AddRange(
        [
            Officer(20, 2, force: 12),
            Officer(21, 3, force: 12),
            Officer(22, 4, force: 12),
            Officer(23, 5, force: 9),
            Officer(24, 6, force: 9),
            Officer(25, 7, force: 9),
            Officer(26, 8, force: 9),
            Officer(27, 9, force: 9),
            Officer(28, 4, force: 0),
            Officer(0, 4, force: 9),
            Officer(1651, 4, force: 9),
            Officer(29, 4, force: 9, corps: 0),
            Officer(30, 4, force: 88),
        ]);

        HashSet<int> activeForces = [.. Enumerable.Range(1, 12)];
        var ranked = Helper106Rules.TopForces(officers.Where(officer => activeForces.Contains(officer.ForceId)));
        check(ranked.Length == 10, "势力情报最多十项");
        check(ranked[0] == (9, 5) && ranked[1] == (12, 4),
            "势力情报纳入 1–8 且有军团归属的武将，排除死亡及超槽界");
        check(ranked.Skip(2).SequenceEqual(Enumerable.Range(1, 8).Select(force => (force, 1))),
            "势力情报人数降序、同人数按势力编号，排除没有在位君主的势力");
        check(Helper106Rules.TopForces([]).Length == 0, "势力情报没有在任武将时为空");
    }

    private static void HeartSelection(Action<bool, string> check)
    {
        HelperOfficer[] officers =
        [
            Officer(999, 4) with { Id = 1000 },
            Officer(1000, 4) with { Id = 999 },
            Officer(1001, 4) with { Id = 1002 },
            Officer(1002, 4) with { Id = 1001 },
        ];

        check(Helper106Rules.HeartTargets(officers, 1000, 1001).Select(row => row.Slot).Order()
                .SequenceEqual([1000, 1001]),
            "一键内心上下界均纳入，选择依据是 VAN 槽位");
        check(Helper106Rules.HeartTargets(officers, 1001, 1001).Single().Id == 1002,
            "一键内心支持单槽号范围，并保留所选记录的真实 ID");
        check(Helper106Rules.HeartTargets(officers, 1401, 1550).Length == 0, "空区间无可执行目标");
    }

    private static void Succession(Action<bool, string> check)
    {
        var former = Officer(1, 1, force: 3, corps: 2);
        var successor = Officer(2, 4, force: 3, corps: 2);
        check(!Rejected(() => Helper106Rules.RequireSuccession(former, successor)), "同势力同军团在任武将可继任");
        check(Rejected(() => Helper106Rules.RequireSuccession(former, successor with { CorpsId = 4 })),
            "同势力不同军团禁止继任");
        check(Rejected(() => Helper106Rules.RequireSuccession(former, successor with { ForceId = 4 })),
            "同军团编号的其他势力武将禁止继任");
        check(Rejected(() => Helper106Rules.RequireSuccession(former, successor with { Status = 9 })),
            "死亡槽位禁止继任");
        check(Rejected(() => Helper106Rules.RequireSuccession(former, former)), "原君主不能重复继任");
    }

    private static void RandomSelection(Action<bool, string> check)
    {
        HelperOfficer[] officers =
        [
            Officer(1, 1, force: 1, corps: 1),
            Officer(2, 4, force: 1, corps: 1),
            Officer(3, 9, force: 1, corps: 1),
            Officer(4, 4, force: 1, corps: 2),
            Officer(5, 1, force: 2, corps: 3),
            Officer(6, 4, force: 2, corps: 3),
        ];
        var choices = Helper106Rules.DrawSuccessors(officers, [2, 1], new Random(1));
        check(choices.Count == 2 && choices[1] == officers[1].Id && choices[2] == officers[5].Id,
            "同军团随机候选先去除死亡及不同军团的人选，再为每个指定势力选举");
        check(Rejected(() => Helper106Rules.DrawSuccessors(officers, [1, 3], new Random(1))),
            "批中无合法君主的势力不能生成部分计划");
        var historical = Helper106Rules.DrawHistoricalSuccessors(officers, [2, 3, 1], new Random(1));
        check(historical.Values.Order().SequenceEqual(new[] { officers[1].Id, officers[3].Id, officers[5].Id }.Order()),
            "历史池跨三支势力分配全部合格武将，君主和死亡记录不能占位");
        check(Rejected(() => Helper106Rules.DrawHistoricalSuccessors(officers, [1, 2, 3, 4], new Random(1))),
            "历史池人数不足会整批拒绝");
    }

    private static void Rollback(Action<bool, string> check)
    {
        byte[] source = [1, 2, 3];
        List<int> writes = [];
        LiveOfficerWrite[] plans = [new(0, [1], [9]), new(1, [2], [8]), new(2, [3], [7])];
        byte[] Read(LiveOfficerWrite edit) => [source[edit.Offset]];
        void Write(LiveOfficerWrite edit, byte[] value)
        {
            writes.Add(edit.Offset);
            source[edit.Offset] = value[0];
            if (edit.Offset == 1 && value[0] == 8)
                throw new IOException("注入：第二项提交后抛错");
        }
        check(Rejected(() => ApplyLiveWrites(plans, () => { }, Read, Write)), "助手共用事务报告中途写入故障");
        check(source is [1, 2, 3] && writes.SequenceEqual([0, 1, 1, 0]),
            "助手共用事务逆序恢复已尝试两项，第三项不会被触及");
    }

    private static bool Rejected(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception error) when (error is ArgumentException || error is InvalidOperationException ||
            error is IOException || error is InvalidDataException || error is NotSupportedException)
        {
            return true;
        }
    }

    private static HelperOfficer Officer(int slot, int status, int force = 1, int corps = 1,
        int leadership = 40, int strength = 40) =>
        new(slot, slot + 2000, $"样本{slot}", status, force, corps, leadership, strength);

    private sealed class HelperMemory : IDisposable
    {
        private const int AllocationSize = 0x2400000;
        private const int Root = 0x2200000;
        private const int Calendar = 0x2290000;
        private const int Manager = 0x2291000;
        private const int RootPointer = 0x2292000;
        private const int RosterHandle = 0x2293000;
        private const int RosterPool = 0x2294000;
        private const int RosterNode = 0x2295000;
        internal int People => 0x2300000;
        internal int Corps => 0x22A0000;
        internal int Cities => 0x22B0000;
        internal int Forces => 0x22C0000;
        private readonly Process _process = Process.GetCurrentProcess();
        private readonly IntPtr _memory;
        internal NativeGameReader Reader { get; }
        internal LiveBattle Battle { get; }

        internal HelperMemory(string versionMetadata)
        {
            // The game path supplies version resource metadata only. Every read and write
            // through the native reader targets a private allocation in this test process.
            _memory = VirtualAlloc(IntPtr.Zero, AllocationSize, 0x3000, 0x04);
            if (_memory == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                Hex(0x21D6F0, "85D27908C6811E01000000C3B8090000003BD00F4FD088911E010000C3");
                Hex(0x544827, "66898B1A010000");
                Hex(0x54484B, "6689839E010000");
                Hex(0x214228, "488D5712");
                Hex(0x208A3A, "488B057F07DC01488BF1488B9028510800");
                RelationshipGuard(0x20B709, 0xF8);
                RelationshipGuard(0x2092E9, 0x108);
                Pointer(RootPointer, Root);
                Pointer(Root + 0x148, People);
                Pointer(Root + 0x85128, Manager);
                Pointer(Root + 0x85130, Calendar);
                Pointer(Root + 0xDE40, Corps);
                Pointer(Root + 0xDAA8, Cities);
                Pointer(Root + 0xDCA0, Forces);
                Set(Calendar + 0x34, BitConverter.GetBytes((ushort)200));
                Set(Corps + 0x28 + 0x10, [1]);
                for (ushort city = 1; city <= 61; city++)
                    Set(Cities + city * 0x168 + 0x4E, BitConverter.GetBytes(city));

                Reader = (NativeGameReader)RuntimeHelpers.GetUninitializedObject(typeof(NativeGameReader));
                Field("_handle", _process.SafeHandle);
                Field("_moduleBase", _memory.ToInt64());
                Field("_root", Address(Root));
                Field("_persons", Address(People));
                Field("_corps", Address(Corps));
                Field("_cities", Address(Cities));
                Field("_forces", Address(Forces));
                Field("_cityNames", Enumerable.Range(0, 62).Select(index => $"样本城{index}").ToArray());
                Field("_writable", true);
                Field("<ProcessId>k__BackingField", _process.Id);
                Field("<ProcessStart>k__BackingField", _process.StartTime.ToUniversalTime().Ticks);
                Field("<ExecutablePath>k__BackingField", versionMetadata);
                Battle = new(_process.Id, _process.StartTime.ToFileTimeUtc(), Address(RootPointer),
                    Address(Root), Address(People), Address(Calendar), 200);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal HelperPerson OfficerRecord(int slot, ushort id, byte status, byte corps = 1, byte home = 1)
        {
            var bytes = new byte[0x200];
            string name = $"样本{slot}";
            BitConverter.GetBytes(id).CopyTo(bytes, 0x10);
            Encoding.Unicode.GetBytes(name).CopyTo(bytes, 0x12);
            bytes[0xDB] = 0x42;
            bytes[0xDD] = 0x64;
            bytes[0x118] = corps;
            bytes[0x11A] = bytes[0x11C] = home;
            bytes[0x11E] = status;
            bytes[0x11F] = status == 1 ? (byte)73 : (byte)0;
            int address = People + slot * 0x200;
            Set(address, bytes);
            Pointer(Root + 0x148 + id * sizeof(long), address);
            return new(new(slot, id, name, status, corps, corps, 0, 0), "", bytes);
        }

        internal void RegisterOfficer(int slot)
        {
            Hex(0x2E58A0, "48895C2408574883EC20488BDA488BF94885D20F84E6000000");
            Pointer(Root + 0x100, RosterHandle);
            Pointer(0x201C348, RosterPool);
            Pointer(0x201C350, RosterPool);
            Set(0x201C380, [1, 0, 0, 0]);
            Pointer(RosterPool, RosterNode);
            Pointer(RosterNode, People + slot * 0x200);
        }

        internal void SetTitleScreen(bool atTitleScreen)
        {
            Field("_persons", atTitleScreen ? 0L : Address(People));
            if (atTitleScreen)
                Set(Root + 0x85130, new byte[sizeof(long)]);
            else
                Pointer(Root + 0x85130, Calendar);
        }

        internal void SetTurn(ushort turn) => Set(Calendar + 0x36, BitConverter.GetBytes(turn));

        private void RelationshipGuard(int rva, int field)
        {
            byte[] prefix = Convert.FromHexString("4881C700000000BE08000000BD00400100660F1F440000440FB707488B0D");
            BitConverter.GetBytes(field).CopyTo(prefix, 3);
            Set(rva, prefix);
            int next = rva + prefix.Length + sizeof(int);
            Set(next - sizeof(int), BitConverter.GetBytes(RootPointer - next));
            Hex(next, "4181F870170000770A4A8B9CC148010000");
        }

        private void Field(string name, object value) =>
            typeof(NativeGameReader).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Reader, value);
        private long Address(int offset) => _memory.ToInt64() + offset;
        private void Pointer(int at, int target) => Set(at, BitConverter.GetBytes(Address(target)));
        internal void Hex(int offset, string bytes) => Set(offset, Convert.FromHexString(bytes));
        internal void Set(int offset, byte[] bytes) => Marshal.Copy(bytes, 0, IntPtr.Add(_memory, offset), bytes.Length);
        internal byte[] Read(int offset, int length)
        {
            byte[] buffer = new byte[length];
            Marshal.Copy(IntPtr.Add(_memory, offset), buffer, 0, length);
            return buffer;
        }

        public void Dispose()
        {
            _process.Dispose();
            if (!VirtualFree(_memory, 0, 0x8000)) throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr address, nuint size, uint allocationType, uint protection);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool VirtualFree(IntPtr address, nuint size, uint freeType);
    }
}
