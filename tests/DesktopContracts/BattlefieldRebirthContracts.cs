using System.Text.Json;
using System.Text.Json.Nodes;
using LiKanhaiTools;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;
using static LiKanhaiTools.Native.Game.NativeGameReader;

internal static class BattlefieldRebirthContracts
{
    internal static void Run(Action<bool, string> check)
    {
        Delay(check);
        DeathEvidence(check);
        Scheduling(check);
        Capture(check);
        OfficerPlan(check);
        Transaction(check);
    }

    internal static async Task RunStoreAsync(Action<bool, string> check)
    {
        string expected = Path.GetFullPath(@"D:\Entertainment\314 code\outputs\dev\栗子看海工具\2.0.5\checks\fixtures");
        var root = new DirectoryInfo(Path.GetTempPath());
        if (!string.Equals(Path.TrimEndingDirectorySeparator(root.FullName), expected, StringComparison.OrdinalIgnoreCase) ||
            !root.Exists)
            throw new InvalidOperationException("TEMP 必须指向本版固定 checks/fixtures");
        for (DirectoryInfo? directory = root; directory != null; directory = directory.Parent)
            if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidOperationException("测试目录不能通过联接访问");
        var folder = Directory.CreateTempSubdirectory("kanhai-rebirth-");
        try
        {
            StoreRoundTrip(folder.FullName, check);
            await SessionRoundTripAsync(folder.FullName, check);
        }
        finally
        {
            foreach (var file in folder.EnumerateFiles())
            {
                if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.DirectoryName != folder.FullName)
                    throw new IOException("不可清理来源不明的测试文件");
                file.Delete();
            }
            folder.Delete();
        }
    }

    private static async Task SessionRoundTripAsync(string folder, Action<bool, string> check)
    {
        var store = new BattlefieldRebirthStore(folder);
        const string fakeExe = @"Z:\Synthetic\NoGame.exe";
        var feed = new RecordCaptureHost.LiveFeed(55, fakeExe, 0x100000, "合成日志", 12, 44, "第一合成战局",
            Guid.Parse("d50d2433-7229-4928-a451-3864932624a4"), CancellationToken.None)
        { LastTick = Environment.TickCount64 };
        LiveBattle battle = new(55, 1234, 0x100004, 0x100000, 0x200000, 0x300000, 200);
        var people = new Dictionary<int, RebirthPerson>
        {
            [1] = new(1, "样本甲", "fingerprint-1", 9, new byte[0x200]),
            [2] = new(2, "样本乙", "fingerprint-2", 9, new byte[0x200]),
        };
        var frame = new RebirthFrame(battle, new(200, 12), 7233, people, [3]);
        var originalOptions = new RebirthSettings(new(1, 1), new());
        int commits = 0;
        bool uncertain = false;
        BattlefieldRebirthSession Session() => new(store, () =>
        {
            feed.LastTick = Environment.TickCount64;
            return feed;
        }, _ => frame, (_, observed, entry, verify) =>
        {
            verify();
            commits++;
            check(entry.State == RebirthState.Applying && entry.City == 3, "仅对内存中正在应用的合法城市提交");
            if (uncertain) throw new LiveRosterRegistrationUncertainException(new IOException("合成登记未确认"));
            var old = observed.People[entry.Death.OfficerId];
            frame = observed with
            {
                People = new(observed.People) { [entry.Death.OfficerId] = old with { Status = 5 } },
            };
            return entry.City!.Value;
        });
        void Publish(int id, long sequence, DateTimeOffset at)
        {
            var person = frame.People[id];
            var evidence = new RebirthDeathEvidence(sequence, id, frame.Month, person.Fingerprint,
                BattleDeath: true, DuelSlain: false, Execution: false, UniqueIdentity: true);
            feed.RebirthSubscriber!(feed, [new(evidence, person.Name, person.Record, at)]);
        }

        var session = Session();
        await session.ObserveAsync(fakeExe);
        check(!session.View.Running && feed.RebirthSubscriber is null && commits == 0, "默认关闭不订阅也不写入");
        await session.StartAsync(fakeExe, originalOptions);
        await session.PauseAsync();
        feed = feed with { Epoch = Guid.NewGuid(), Session = 45 };
        frame = frame with { Turn = 7234 };
        var emptyOptions = await session.ReadOptionsAsync(fakeExe);
        await session.StartAsync(fakeExe, emptyOptions);
        check(session.View.Running && session.View.Entries.Length == 0 && emptyOptions.Delay == originalOptions.Delay,
            "空队列同局重连且日期推进后直接启用，并保留设置");
        Publish(1, 1, DateTimeOffset.UtcNow.AddDays(-1));
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries.Length == 0, "启用前已经阵亡的事件不会补入队列");
        Publish(1, 2, DateTimeOffset.UtcNow);
        Publish(1, 2, DateTimeOffset.UtcNow);
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries is [{ State: RebirthState.Pending, Due: { Year: 201, Month: 1 } }] && commits == 0,
            "新阵亡重复事件只排一期，未到期不得提交");
        var queued = session.View.Entries.Single();
        await session.SaveOptionsAsync(fakeExe, new(new(3, 3), new() { Policy = true }));
        Publish(2, 4, DateTimeOffset.UtcNow);
        await session.PauseAsync();
        check(session.View.Entries is [_, { Due: { Year: 201, Month: 3 }, Options.Policy: true }] &&
            session.View.Entries[0].Due == queued.Due && !session.View.Entries[0].Options.HasChanges,
            "设置改变只影响后续阵亡，暂停前已捕获证据仍入队但不触发写入");
        check(feed.RebirthSubscriber is null && !session.View.Running && session.View.Entries[0].Seed == queued.Seed,
            "暂停解除订阅，保持队列和种子");
        feed = feed with { Epoch = Guid.NewGuid(), Session = 46 };
        frame = frame with { Turn = 7235 };
        var restoredOptions = await session.ReadOptionsAsync(fakeExe);
        check(restoredOptions.Delay == new RebirthDelay(3, 3) && restoredOptions.Options.Policy,
            "恢复会话前能读取本局保存的非默认设置");
        await session.StartAsync(fakeExe, restoredOptions);
        check(session.View.Entries[0].Due == queued.Due && !session.View.Entries[0].Options.HasChanges,
            "暂停、日期推进及同局重新连接后保留内存排期及原选项");
        frame = frame with { Battle = battle with { Year = 201 }, Month = new(201, 1), Turn = 7236, Cities = [] };
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries is [{ State: RebirthState.Pending }, { State: RebirthState.Pending }] && commits == 0,
            "到期时没有普通城市会挂起，不清除待办");
        frame = frame with { Cities = [3], Turn = 7237 };
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries is [{ State: RebirthState.Completed, City: 3 }, { State: RebirthState.Pending }] && commits == 1 &&
            frame.People[1].Status == 5, "下一旬有合法城市后只提交一次并确认在野状态");
        frame = frame with { People = new(frame.People) { [1] = frame.People[1] with { Status = 9 } } };
        Publish(1, 3, DateTimeOffset.UtcNow);
        Publish(2, 4, DateTimeOffset.UtcNow);
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries.Length == 2 && session.View.Entries[0].State == RebirthState.Completed &&
            session.View.Entries[1].State == RebirthState.Pending && commits == 1,
            "同一局第二次阵亡不登记，另一武将独立排期");
        frame = frame with { People = new(frame.People) { [2] = frame.People[2] with { Status = 5 } } };
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries[1].State == RebirthState.Cancelled && commits == 1,
            "等待中手动复活取消该项，不再次写入");
        await session.PauseAsync();

        feed = feed with { Campaign = 13, Name = "第二合成战局", Epoch = Guid.NewGuid() };
        frame = frame with { People = people, Month = new(201, 1) };
        await session.StartAsync(fakeExe, originalOptions);
        check(session.View.Entries.Length == 0, "第二局同武将编号使用独立队列");
        Publish(1, 2, DateTimeOffset.UtcNow);
        await session.ObserveAsync(fakeExe);
        frame = frame with { Month = new(201, 2), Turn = 7240 };
        uncertain = true;
        await session.ObserveAsync(fakeExe);
        check(session.View.Entries is [{ State: RebirthState.Uncertain }] && !session.View.Running &&
            feed.RebirthSubscriber is null && commits == 2, "同局内存标记登记未确定、停写并解除订阅");
        await session.ObserveAsync(fakeExe);
        check(commits == 2, "停写后不能再次结算");
        try
        {
            await session.StartAsync(fakeExe, originalOptions);
            check(false, "同一内存上下文不能重试未确认登记");
        }
        catch (InvalidOperationException error)
        {
            check(!session.View.Running && session.View.Entries is [{ State: RebirthState.Uncertain }] &&
                session.View.Status == error.Message, "同一工具内保持未确认状态，并只显示一个一致原因");
        }
        var previousFeed = feed;
        var previousFrame = frame;
        frame = frame with { Battle = frame.Battle with { Root = frame.Battle.Root + 0x1000 } };
        feed = feed with { Root = (ulong)frame.Battle.Root };
        await session.StartAsync(fakeExe, originalOptions);
        await session.ObserveAsync(fakeExe);
        check(session.View.Running && session.View.Entries.Length == 0 && commits == 2,
            "同一进程和战绩名称下新根对象使用独立内存排期，可直接启用");
        await session.PauseAsync();
        feed = previousFeed;
        frame = previousFrame;
        try
        {
            await session.StartAsync(fakeExe, originalOptions);
            check(false, "切回原战局时不能重试原未确认登记");
        }
        catch (InvalidOperationException error)
        {
            check(!session.View.Running && session.View.Entries is [{ State: RebirthState.Uncertain }] &&
                session.View.Status == error.Message, "切回原战局启用时仍尊重原局的未确认状态");
        }
        var restarted = Session();
        var loaded = await restarted.ReadOptionsAsync(fakeExe);
        await restarted.StartAsync(fakeExe, loaded);
        await restarted.ObserveAsync(fakeExe);
        check(restarted.View.Running && restarted.View.Entries.Length == 0 && loaded.Delay == originalOptions.Delay &&
            commits == 2, "新工具实例只恢复设置，既无旧队列也无历史写入重放");
        await restarted.PauseAsync();
    }

    private static void StoreRoundTrip(string folder, Action<bool, string> check)
    {
        string scope = new('A', 64), otherScope = new('B', 64);
        var store = new BattlefieldRebirthStore(folder);
        var options = new OfficerRandomOptions { Tactics = true, TacticCount = new(2, 4) };
        store.WriteSettings(scope, new(new(12, 84), options));
        string settingsFile = Path.Combine(folder, $"{scope}.settings.json");
        var root = JsonNode.Parse(File.ReadAllText(settingsFile))!.AsObject();
        root["unrelated"] = "保留";
        root["options"]!.AsObject()["unknownOption"] = 22;
        File.WriteAllText(settingsFile, root.ToJsonString());

        store.WriteSettings(scope, new(new(1, 1), new()));
        var savedSettings = JsonNode.Parse(File.ReadAllText(settingsFile))!.AsObject();
        check(savedSettings["unrelated"]!.GetValue<string>() == "保留" &&
            savedSettings["options"]!["unknownOption"]!.GetValue<int>() == 22 &&
            store.ReadSettings(scope).Delay == new RebirthDelay(1, 1) &&
            store.ReadSettings(otherScope).Delay == RebirthSettings.Default.Delay,
            "设置更改保留未知根字段和下层字段，与另一战局的设置隔离");

        var reopened = new BattlefieldRebirthStore(folder);
        File.WriteAllText(settingsFile, JsonSerializer.Serialize(new { options = new[] { 1, 2 } }));
        byte[] malformed = File.ReadAllBytes(settingsFile);
        check(Rejected(() => reopened.WriteSettings(scope, new(new(1, 1), new()))) &&
            File.ReadAllBytes(settingsFile).SequenceEqual(malformed), "损坏设置拒绝覆写");

    }

    private static void Delay(Action<bool, string> check)
    {
        RebirthMonth death = new(200, 3);
        int thirty = RebirthRules.Months(2, 6);
        check(thirty == 30 &&
            RebirthRules.Due(death, new(thirty, thirty), new Random(1)) == new RebirthMonth(202, 9),
            "200 年 3 月战死，固定等 2 年 6 月，于 202 年 9 月到期");

        RebirthDelay random = new(12, 84);
        var dates = Enumerable.Range(0, 4096)
            .Select(seed => RebirthRules.Due(death, random, new Random(seed))).Distinct().ToArray();
        check(dates.Length == 73 && dates.Contains(new(201, 3)) && dates.Contains(new(207, 3)),
            "12 至 84 月含两个端点，并允许超过五年");
        check(RebirthRules.Due(new(200, 12), new(1, 1), new Random(1)) == new RebirthMonth(201, 1),
            "12 月后一个月为次年 1 月");
        check(Rejected(() => RebirthRules.Due(death, new(0, 0), new Random(1))), "零月延迟被拒绝");
        check(Rejected(() => RebirthRules.Due(death, new(-1, 1), new Random(1))), "负延迟被拒绝");
        check(Rejected(() => RebirthRules.Due(death, new(2, 1), new Random(1))), "倒置区间被拒绝");
        check(Rejected(() => RebirthRules.Due(new(349, 12), new(1, 1), new Random(1))), "不得越过游戏日历边界");
        check(Rejected(() => RebirthRules.Months(int.MaxValue, 0)), "月份换算不会绕回小正数");
    }

    private static void DeathEvidence(Action<bool, string> check)
    {
        RebirthDeathEvidence battle = new(100, 17, new(200, 3), "person-17-a",
            BattleDeath: true, DuelSlain: false, Execution: false, UniqueIdentity: true);
        check(RebirthRules.Eligible(battle), "明确战死且身份唯一可登记");
        check(RebirthRules.Eligible(battle with { BattleDeath = false, DuelSlain = true }),
            "明确阵斩且身份唯一可登记");
        check(!RebirthRules.Eligible(battle with { BattleDeath = false }), "纯死亡状态不是战死证据");
        check(!RebirthRules.Eligible(battle with { Execution = true }), "明确处决冲突拒绝战死登记");
        check(!RebirthRules.Eligible(battle with { UniqueIdentity = false }), "同名不能区分时拒绝登记");
    }

    private static void Scheduling(Action<bool, string> check)
    {
        RebirthDeathEvidence death = new(50, 17, new(200, 3), "person-17-a",
            BattleDeath: true, DuelSlain: true, Execution: false, UniqueIdentity: true);
        ushort[] excluded = [19];
        var options = new OfficerRandomOptions
        {
            AbilityRanges = new(Strength: new(0, 5, Relative: true)),
            ExcludedIds = excluded,
        };
        byte[] original = new byte[0x200];
        original[0x125] = 85;
        var queued = RebirthRules.Schedule([], death, "同名样本", new(30, 30), options, original, new Random(25))
            ?? throw new InvalidOperationException("确认的阵亡应进入等待队列");
        check(queued.State == RebirthState.Pending && queued.Due == new RebirthMonth(202, 9),
            "登记固定到期月，初始处于等待");
        original[0x125] = 99;
        excluded[0] = 22;
        check(queued.Origin[0x125] == 85 && queued.Options.ExcludedIds is [19],
            "等待队列保存阵亡前原值和重抽选项快照");
        check(RebirthRules.Schedule([queued], death with { DuelSlain = false }, "同名样本", new(1, 2),
            new(), original, new Random(61)) is null, "重复战死或阵斩采集不重设队列与种子");
        check(RebirthRules.Schedule([queued with { State = RebirthState.Completed }],
            death with { StateEventId = 51 }, "同名样本", new(1, 2), new(), original, new Random(61)) is null,
            "已重生武将的第二次阵亡不再登记");
        check(RebirthRules.Schedule([queued], death with { StateEventId = 51, OfficerId = 18, Fingerprint = "person-18-a" },
            "同名样本", new(1, 1), new(), original, new Random(61)) is not null,
            "已唯一核实的不同编号不因显示同名而互相阻塞");
    }

    private static void Capture(Action<bool, string> check)
    {
        check(BattlefieldRebirthCapture.ReadMonth(new CalendarMemory(200, 12, 30), CalendarMemory.Root)
            == new RebirthMonth(200, 12), "从游戏历取阵亡月份，与系统时间无关");
        check(BattlefieldRebirthCapture.ReadMonth(new CalendarMemory(200, 0, 1), CalendarMemory.Root) is null,
            "无效游戏历月份不会排期");
        var at = new DateTimeOffset(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        PrisonerStatusEvidence status = new(80, 40, 1, 2, 0, at, 4, 9);
        RecorderRootPointers pointers = new(0x100000, 0x200000, 0x300000);
        DecodedSnapshot Snapshot(byte state, bool sharedName = false)
        {
            var people = new Dictionary<int, PersonSnapshot> { [1] = new(2, state) };
            var names = new Dictionary<int, string> { [1] = "样本甲" };
            if (sharedName) names[2] = "样本甲";
            var bytes = new byte[0x400];
            bytes[0x210] = 1;
            bytes[0x31E] = state;
            bytes[0x325] = state == 9 ? (byte)35 : (byte)85;
            return new(new GameSnapshot(new Dictionary<int, int>(), people), names, pointers,
                new Dictionary<int, int>()) { RawPeople = bytes };
        }

        DecodedSnapshot alive = Snapshot(4);
        DecodedSnapshot dead = Snapshot(9);
        var events = new DerivationContext
        {
            SessionId = 40,
            GameLogs = [new(1, 40, at.AddSeconds(10), 0,
                "^05某军^00的^02样本甲队^00战死^00", "^05某军^00的^02样本甲队^00战死^00", "")],
        };
        BattlefieldRebirthCapture Begin(DecodedSnapshot before, DecodedSnapshot after)
        {
            var capture = new BattlefieldRebirthCapture();
            capture.Observe(before, after, new(200, 12), [status, status]);
            return capture;
        }

        var positive = Begin(alive, dead);
        check(positive.HasPending && positive.Settle(at.AddSeconds(12), dead.Snapshot, events).Length == 0,
            "死亡证据留出延迟判因窗口");
        var settled = positive.Settle(at.AddSeconds(16), dead.Snapshot, events);
        check(settled is [{ Evidence: { BattleDeath: true, StateEventId: 80, OfficerId: 1 }, Origin: { Length: 0x200 } }] &&
            settled[0].Evidence.Month == new RebirthMonth(200, 12) && settled[0].Origin[0x125] == 85 &&
            settled[0].AfterDeath?[0x125] == 35 &&
            positive.Settle(at.AddSeconds(17), dead.Snapshot, events).Length == 0,
            "双条战死日志和重复采集只结算一次，按死亡月区分死亡前和死亡瞬间记录");
        var conflict = events with { GameLogs = [.. events.GameLogs, new(2, 40, at.AddSeconds(13), 1, "样本甲在洛阳遭到处决而死亡", "", "")] };
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot, conflict).Length == 0,
            "迟到的处决证据阻止重生登记");
        var unrelated = events with { GameLogs = [new(1, 41, at, 0, "样本甲战死", "", "")] };
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot, unrelated).Length == 0,
            "另一场战局的同名战死日志不能为本局登记");
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot,
            events with { GameLogs = [new(1, 40, at, 0, "样本甲战死", "", "")] }) is [{ Evidence.BattleDeath: true }],
            "脱离军队前缀的明确战死格式仍可用于登记");
        check(!Begin(Snapshot(4, sharedName: true), dead).HasPending &&
            !Begin(dead, dead).HasPending &&
            !Begin(alive, dead with { Pointers = pointers with { Persons = 0x400000 } }).HasPending,
            "同名歧义、旧死者和跨名册观察均不能排期");
        check(Begin(alive, dead).Settle(at.AddSeconds(16), alive.Snapshot, events).Length == 0,
            "等候判因期间已手动复活的武将不排期");
        BattleEventRecord duel = new(2, 40, "duel", null, 3, 1, null, null, at.AddSeconds(-1),
            "duel_result_flags_and_hp_hook");
        // ApplyDeath stores the state-event id in evidence, with a NULL source_state_event_id.
        BattleEventRecord death = new(3, 40, "death", null, 3, 1, null, null, at,
            "status_9_changed_to_dead:80;duel_slain;killer_officer=3");
        var duelOnly = events with
        {
            GameLogs = [new(1, 40, at, 0, "样本乙阵斩了样本甲", "", "")],
            BattleEvents = [duel, death],
            Entities = [new("person", 1, "样本甲"), new("person", 3, "样本乙")],
        };
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot, duelOnly) is
            [{ Evidence: { DuelSlain: true, Execution: false } }], "以生产数据库的真实证据格式关联同次阵斩");
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot,
            duelOnly with { BattleEvents = [] }) is [{ Evidence: { DuelSlain: true } }],
            "可靠明确阵斩日志与状态变化可在没有单挑探针时配对");
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot,
            duelOnly with { BattleEvents = [duel, death with { Evidence = "status_9_changed_to_dead:801;duel_slain;killer_officer=3" }] }).Length == 0,
            "阵斩必须能关联同一死亡状态变更");
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot,
            duelOnly with { GameLogs = [], BattleEvents = [duel, death] }).Length == 0,
            "单挑失败和同时死亡本身不能认定阵斩");
        check(Begin(alive, dead).Settle(at.AddSeconds(16), dead.Snapshot,
            duelOnly with { BattleEvents = [duel with { ActorId = 4 }, death] }).Length == 0,
            "单挑记录与明确阵斩的胜者冲突时拒绝");
    }

    private sealed class CalendarMemory(ushort year, byte month, byte day) : IGameMemorySource
    {
        internal const ulong Root = 0x150000;
        private const ulong Calendar = 0x250000;
        private const ulong CalendarPointer = Root + 0x85130;
        private const ulong Date = Calendar + 0x34;

        public byte[] Read(ulong address, int length) => (address, length) switch
        {
            (CalendarPointer, 8) => BitConverter.GetBytes(Calendar),
            (Date, 4) => [(byte)year, (byte)(year >> 8), month, day],
            _ => throw new IOException("测试日历未登记读取"),
        };
    }

    private static void OfficerPlan(Action<bool, string> check)
    {
        const ushort year = 202;
        var origin = new byte[0x200];
        BitConverter.GetBytes((ushort)17).CopyTo(origin, 0x10);
        BitConverter.GetBytes((ushort)180).CopyTo(origin, 0xE2);
        BitConverter.GetBytes((ushort)163).CopyTo(origin, 0xE4);
        BitConverter.GetBytes((ushort)241).CopyTo(origin, 0xE6);
        new byte[] { 60, 85, 74, 92, 99 }.CopyTo(origin, 0x124);
        origin[0x118] = 7;
        origin[0x11A] = origin[0x11C] = 8;
        origin[0x11E] = 4;
        origin[0x11F] = 37;
        origin[0x120] = 99;
        origin[0x184] = origin[0x185] = origin[0x1BA] = 1;
        origin[0x1BB] = 0x42;
        origin[0x168] = 10;
        origin[0x169] = 11;
        BitConverter.GetBytes(0x80000004u).CopyTo(origin, 0x164);
        var dead = origin.ToArray();
        dead[0x11E] = 9;
        check(RebirthFingerprint(dead) == RebirthFingerprint(origin), "身份指纹在同一武将死亡后保持");
        byte[] replaced = dead.ToArray();
        replaced[0xE4]++;
        check(RebirthFingerprint(replaced) != RebirthFingerprint(dead), "同编号同名但出生年不同拒用旧身份");
        var pool = new OfficerRandomPool(new Dictionary<int, byte>
        {
            [1] = 3, [2] = 2, [3] = 1, [256] = 5,
        }, [0, 10, 11, 11, 12, 13, 14], [0, 15, 120]);

        byte[] withoutDraw = Apply(dead, PlanRebirthOfficer(dead, origin, year, 2, new(), pool, new Random(42)));
        check(withoutDraw[0x11E] == 5 && withoutDraw[0x118] == 0 &&
            BitConverter.ToUInt16(withoutDraw, 0x11A) == 2 && BitConverter.ToUInt16(withoutDraw, 0x11C) == 2 &&
            BitConverter.ToUInt16(withoutDraw, 0x10) == 17 && withoutDraw[0x11F] == 0,
            "全部不选时仍以原编号在普通城市在野重生，清理原军团及官职");
        check(withoutDraw.AsSpan(0xE2, 6).SequenceEqual(dead.AsSpan(0xE2, 6)),
            "重生保持登场年、出生年和卒年");
        check(withoutDraw.AsSpan(0x124, 5).SequenceEqual(dead.AsSpan(0x124, 5)),
            "不勾选随机时不把旧能力覆盖到死亡现值");

        var strengthAndTactics = new OfficerRandomOptions
        {
            AbilityRanges = new(Strength: new(0, 5, Relative: true)),
            Tactics = true,
            TacticCount = new(2, 4),
        };
        var complete = new OfficerRandomOptions
        {
            AbilityRanges = new(Leadership: new(120, 120), Charisma: new(0, 0)),
            Policy = true,
            Doctrine = true,
            PolicyLevel = new(6, 6),
            Traits = TraitDraw.SameCount,
            Formations = true,
            FormationCount = new(10, 10),
            Heart = new(5, 5),
            Supplies = true,
        };
        byte[] first = Apply(dead, PlanRebirthOfficer(dead, origin, year, 2, strengthAndTactics, pool, new Random(42)));
        byte[] ordinary = Apply(origin, PlanOfficerRandom(origin, strengthAndTactics, pool, new Random(42), year));
        var expected = withoutDraw.ToArray();
        expected[0x125] = ordinary[0x125];
        Array.Copy(ordinary, 0x168, expected, 0x168, 10);
        check(first.SequenceEqual(expected) && first[0x125] is >= 80 and <= 90,
            "武力按阵亡前原值浮动并与人物全随机同种子一致，只额外填写有效战法");
        var tactics = first.Skip(0x168).Take(10).Where(value => value != 0).ToArray();
        check(tactics.Length is >= 2 and <= 4 && tactics.Distinct().Count() == tactics.Length,
            "自定战法数量范围生效且排除重复和无效项");
        byte[] all = Apply(dead, PlanRebirthOfficer(dead, origin, year, 2, complete, pool, new Random(25)));
        check(all[0x124] == 120 && all[0x128] == 0 && all[0x125] == withoutDraw[0x125],
            "各能力独立勾选并可抽到边界，不改未选能力");
        check(all[0x185] is 15 or 120 && all[0x184] is >= 1 and <= 6 && all[0x1BA] == 6 && all[0x1BB] == 0x42,
            "政策、主义和施政分别有效且不写相邻字段");
        check(all.AsSpan(0x150, 10).SequenceEqual(new byte[10]), "个性保持数量时原有零项仍为零");
        check((BitConverter.ToUInt32(all, 0x164) & 0x800007FEu) == 0x800007FEu,
            "10 阵型无重复并保留无关位");
        check(Enumerable.Range(0, 12).Where(index => index is < 3 or > 5)
                .All(index => BitConverter.ToInt16(all, 0x1A2 + 2 * index) == 20) &&
            Enumerable.Range(3, 3).Count(index => BitConverter.ToInt16(all, 0x1A2 + 2 * index) == 20) == 1,
            "九项内心与单选物资偏好使用各自规则");
        check(Rejected(() => PlanRebirthOfficer(dead, origin, year, 2, strengthAndTactics,
            pool with { Tactics = [10] }, new Random(42))), "战法候选不足时拒绝整笔重生");
        check(Rejected(() => PlanRebirthOfficer(dead, origin, 241, 2, new(), pool, new Random(42))),
            "已到卒年拒绝改写出生年或卒年来强行复活");
        byte[] tampered = dead.ToArray();
        tampered[0x125] = 31;
        check(Rejected(() => PlanRebirthOfficer(tampered, origin, year, 2, strengthAndTactics, pool, new Random(42))),
            "阵亡后的武力被外部改动时拒绝覆盖该字段");
        check(Apply(tampered, PlanRebirthOfficer(tampered, origin, year, 2, new(), pool, new Random(42)))[0x125] == 31,
            "不勾选能力时仍可重生并保留其他工具对武力的修改");
        var atDeath = dead.ToArray();
        atDeath[0x125] = 35;
        byte[] afterRebirth = Apply(atDeath, PlanRebirthOfficer(atDeath, origin, year, 2, strengthAndTactics, pool,
            new Random(42), afterDeath: atDeath));
        check(afterRebirth[0x125] == first[0x125] && afterRebirth[0x125] is >= 80 and <= 90,
            "死亡瞬间改变武力时仍用死亡前 85 浮动，而写前复核死亡瞬间的 35");
        check(Rejected(() => PlanRebirthOfficer(tampered, origin, year, 2, strengthAndTactics,
            pool, new Random(42), afterDeath: atDeath)), "死亡后 35 变成 31 时拒绝覆写");
        check(dead[0x11E] == 9 && dead[0x125] == 85 && origin[0x125] == 85,
            "规划及异常不改动原始记录或阵亡前取值");
    }

    private static byte[] Apply(byte[] record, IEnumerable<LiveOfficerWrite> fields)
    {
        byte[] result = record.ToArray();
        foreach (var field in fields)
        {
            if (!result.AsSpan(field.Offset, field.Before.Length).SequenceEqual(field.Before))
                throw new InvalidOperationException($"原始字段不匹配 0x{field.Offset:X}");
            field.After.CopyTo(result, field.Offset);
        }
        return result;
    }

    private static void Transaction(Action<bool, string> check)
    {
        LiveOfficerWrite[] edits = [new(0, [2], [15]), new(1, [9], [5]), new(2, [44], [90])];
        byte[] record = [2, 9, 44];
        List<int> writes = [];
        byte[] Read(LiveOfficerWrite edit) => [record[edit.Offset]];
        void Write(LiveOfficerWrite edit, byte[] content)
        {
            writes.Add(edit.Offset);
            record[edit.Offset] = content[0];
        }
        bool registrationVerified = false;
        ApplyRebirthWrites(edits, () => { }, Read, Write, () => { }, () =>
        {
            registrationVerified = record is [15, 5, 90];
        });
        check(registrationVerified && writes.SequenceEqual([0, 1, 2]), "重生的全部字段读回成功后只登记一次");
        record = [2, 9, 44];
        writes.Clear();
        check(Rejected(() => ApplyRebirthWrites(edits, () => { }, Read, Write, () => { },
            () => throw new IOException("模拟登记确认失败"))), "明确登记失败回报异常");
        check(record is [2, 9, 44] && writes.SequenceEqual([0, 1, 2, 2, 1, 0]),
            "明确登记失败时登场与重抽均逆序回退");
        writes.Clear();
        int cityChecks = 0;
        check(Rejected(() => ApplyRebirthWrites(edits, () => { }, Read, Write, () =>
        {
            if (++cityChecks == 2) throw new IOException("模拟目标城市失效");
        }, null)), "第二次写入前城市失效导致事务失败");
        check(record is [2, 9, 44] && writes.SequenceEqual([0, 0]), "城市变化时恢复已写字段且没有后续写入");
        writes.Clear();
        try
        {
            ApplyRebirthWrites(edits, () => { }, Read, Write, () => { },
                () => throw new LiveRosterRegistrationUncertainException(new IOException("模拟登记回执丢失")));
            check(false, "登记不确定不可报告成功");
        }
        catch (LiveRosterRegistrationUncertainException)
        {
            check(record is [15, 5, 90] && writes.SequenceEqual([0, 1, 2]),
                "登记回执不确定时保留停写所需的现场，不盲回滚或二次登记");
        }
    }

    private static bool Rejected(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (Exception error) when (error is ArgumentException || error is IOException ||
            error is InvalidOperationException || error is InvalidDataException || error is OverflowException ||
            error is JsonException)
        {
            return true;
        }
    }
}
