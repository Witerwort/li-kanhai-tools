using System.Buffers.Binary;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Capture.Probes;
using LiKanhaiTools.Native.Records.Engine;

internal static class LeanCaptureContracts
{
    private sealed record Run(long Units, long Cities, long Bytes, long Payload, string Facts);

    public static void Verify(string root, Action<bool, string> check)
    {
        var path = Path.Combine(root, "lean.sqlite3");
        check(!new RecordCaptureOptions(path, "密集", false).FullSnapshots, "未设置模式时默认精简");
        var lean = Replay(path, false, check);
        var debug = Replay(Path.Combine(root, "debug.sqlite3"), true, check);
        check(lean.Facts == debug.Facts, "两种模式的目标、出征、战果、助攻、伤害逐条一致");
        check(lean.Units * 4 < debug.Units && lean.Cities * 4 < debug.Cities &&
              lean.Payload * 4 < debug.Payload && lean.Bytes < debug.Bytes, "精简模式减少快照行数、载荷和总库大小");
        Console.WriteLine($"lean/debug units={lean.Units}/{debug.Units} cities={lean.Cities}/{debug.Cities} " +
            $"blobs={lean.Payload}/{debug.Payload} db={lean.Bytes}/{debug.Bytes} " +
            "damage=481 defeats=12 assists=12 sorties=12");
    }

    private static Run Replay(string path, bool full, Action<bool, string> check)
    {
        var time = new DateTimeOffset(2026, 12, 21, 1, 0, 0, TimeSpan.Zero);
        var random = new Random(135);
        byte[] Block(int size)
        {
            var bytes = new byte[size];
            random.NextBytes(bytes.AsSpan(0x40, 32));
            return bytes;
        }
        RawUnitRecord Unit(int slot, int leader, int? target = null)
        {
            byte[] bytes = Block(0x200);
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0x12), (ushort)leader);
            return target is null ? new(slot, leader, 5, 5, "city", null, bytes) :
                new(slot, leader, 27, 43, "unit", target, bytes);
        }
        long units, cities, payload;
        string facts;
        using (var store = new RecordDatabase(path))
        {
            long campaign = store.EnsureCampaign("密集");
            long session = store.StartSession(campaign, 1234, new string('c', 64));
            var writer = full ? new CaptureObservationWriter(campaign, session, path, fullSnapshots: true)
                : new CaptureObservationWriter(campaign, session, path);
            var baseline = CaptureEvidenceFrame.Empty(time) with
            {
                UnitsValid = true, DamageValid = true, FootholdsValid = true, DefeatEnabled = true,
                RawUnits = [Unit(1, 100), Unit(2, 101)],
                PersonForces = new Dictionary<int, int> { [100] = 2, [101] = 2, [200] = 3, [201] = 3, [300] = 3, [301] = 3 }
            };
            writer.WriteFrame(baseline);
            var published = new HashSet<long>();
            check(writer.LastDefeats.Count == 0, "F10 不回放首帧");
            using (var trigger = new SqliteConnection(path))
            {
                trigger.Exec("CREATE TRIGGER karma_rollback BEFORE INSERT ON battle_events WHEN NEW.target_id=300 " +
                    "BEGIN SELECT RAISE(ABORT,'karma rollback'); END");
                bool failed = false;
                try
                {
                    writer.WriteFrame(baseline with
                    {
                        Defeats = [new("first", time, 43, 200, 100, 3, 2), new("second", time, 44, 300, 100, 3, 2)]
                    });
                }
                catch (InvalidOperationException e) when (e.Message.Contains("karma rollback")) { failed = true; }
                finally { trigger.Exec("DROP TRIGGER karma_rollback"); }
                check(failed && writer.LastDefeats.Count == 0 &&
                    store.ScalarLong("SELECT COUNT(*) FROM battle_events WHERE kind='unit_defeat'") == 0,
                    "F10 同帧第二条失败，数据库及待结算事件均为空");
            }
            ulong counter = 0;
            for (int i = 0; i < 120; i++)
            {
                time = time.AddMilliseconds(50);
                if (i == 60) counter = 0;
                int wave = i / 20;
                int a = 200 + wave % 2, b = 300 + wave % 2;
                if (i == 49)
                {
                    for (int idle = 0; idle < 240; idle++)
                    {
                        time = time.AddSeconds(1);
                        var stable = writer.WriteFrame(baseline with
                        {
                            ObservedAt = time, RawUnits = [Unit(1, 100, a), Unit(2, 101), Unit(43, a), Unit(44, b)]
                        });
                        if (idle == 239)
                            check(stable.UnitObservations.Any(x => x.Slot == 1 && x.TargetId == 43 &&
                                x.ObservedAt == time && x.EndedAt == null), "目标持续四分钟仍有当前证据");
                    }
                }
                bool end = i % 20 == 19;
                var frame = baseline with
                {
                    ObservedAt = time, DamageGeneration = i >= 60 ? 1 : 0,
                    RawUnits = end ? [Unit(1, 100, a), Unit(2, 101)] :
                        [Unit(1, 100, a), Unit(2, 101), Unit(43, a), Unit(44, b)],
                    RawFootholds = [new(5, false, i < 50 ? 3 : 2, i < 70 ? 300 : 100, 2000 - i, 500 - i, Block(0x168))],
                    RawDamageEvents = [
                        new(++counter, "unit", 0, a, 11, 101, null, 0), new(++counter, "unit", 0, b, 12, 101, null, 0),
                        new(++counter, "unit", 0, a, 13, 100, null, 0), new(++counter, "unit", 0, b, 14, 100, null, 0)],
                    Defeats = end ? [new($"a{wave}", time, 43, a, 100, 3, 2), new($"b{wave}", time, 44, b, 100, 3, 2)] : []
                };
                writer.WriteFrame(frame);
                if (end)
                {
                    var events = writer.LastDefeats;
                    check(events.Count == 2 && events.Select(e => e.Loser).Order().SequenceEqual(new[] { a, b }) &&
                        events.All(e => e.Id > 0 && published.Add(e.Id) && e.Winner == 100 &&
                            e.WinnerForce == 2 && e.LoserForce == 3 && e.Complete && e.Assists is [101]),
                        "F10 同帧两场击破使用已提交事件、主将、势力和去重助攻");
                }
                writer.WriteFrame(frame);
                check(writer.LastDefeats.Count == 0, "F10 非击破或重播不再发布");
            }
            var boundary = baseline with
            {
                ObservedAt = time.AddSeconds(1), DamageGeneration = 1,
                RawDamageEvents = [new(12, "unit", 0, 200, 99, 101, null, 0)],
                Defeats = [new("rollback", time, 43, 200, 100, 3, 2)]
            };
            writer.WriteFrame(boundary, saveBoundary: true);
            check(writer.LastDefeats.Count == 0 && published.Count == 12, "F10 读档边界不发布旧事件");
            writer.WriteFrame(boundary with
            {
                ObservedAt = time.AddSeconds(2), Defeats = [],
                RawDamageEvents = [..boundary.RawDamageEvents, new(13, "unit", 0, 200, 15, 100, null, 0)]
            });
            long Count(string table) => store.ScalarLong("SELECT COUNT(*) FROM " + table);
            string Rows(string expression, string from) =>
                store.ScalarText($"SELECT group_concat(x,'|') FROM (SELECT {expression} AS x FROM {from} ORDER BY 1)") ?? "";
            check(Count("siege_damage_observations") == 481 &&
                store.ScalarLong("SELECT sum(damage) FROM siege_damage_observations") == 6015,
                "密集伤害、计数回卷和读档后新伤害不重不漏");
            check(Count("battle_events WHERE kind='unit_defeat' AND actor_id=100 AND target_id IN (200,201,300,301)") == 12 &&
                Count("battle_events WHERE kind='sortie'") == 12 && Count("battle_events WHERE kind='sortie_end'") == 12,
                "每波两队连续击破，复用槽位只计实际出征和覆灭");
            check(Count("battle_participants WHERE person_id=101 AND role='unit_assist'") == 12,
                "多目标多次命中每队一次助攻");
            check(Count("unit_target_observations WHERE unit_slot=1 AND target_id=43 AND target_leader_id IN (200,201)") == 6 &&
                Count("unit_target_observations t LEFT JOIN unit_observations u ON t.source_observation_id=u.id " +
                    "WHERE u.record_data IS NULL OR u.slot<>t.unit_slot") == 0, "同一槽位切换目标主将，引用保持有效");
            units = Count("unit_observations");
            cities = Count("city_observations");
            check(cities == (full ? 120 : 3), "精简保留城市势力与太守变动，调试保留兵力耐久变动");
            payload = store.ScalarLong("SELECT (SELECT sum(length(record_data)) FROM unit_observations) + " +
                "(SELECT sum(length(record_data)) FROM city_observations)");
            VerifyHostilities(path, campaign, session, time.AddSeconds(5), check);
            facts = Rows("printf('%s/%s/%d/%d',observed_at,kind,actor_id,target_id)", "battle_events") +
                Rows("printf('%d/%d/%s',battle_event_id,person_id,role)", "battle_participants") +
                Rows("printf('%s/%d/%d/%d',observed_at,attacker_id,leader_id,damage)", "siege_damage_observations") +
                Rows("printf('%s/%d/%s/%d/%d',observed_at,leader_id,target_kind,target_id,target_leader_id)",
                    "unit_target_observations");
        }
        return new(units, cities, new FileInfo(path).Length, payload, facts);
    }

    private static void VerifyHostilities(string path, long campaign, long session, DateTimeOffset now, Action<bool, string> check)
    {
        var feed = new SettledHostilities(path, campaign, session, 1234);
        var world = new GameSnapshot(new Dictionary<int, int>(), new Dictionary<int, PersonSnapshot>
            { [100] = new(2, 1), [200] = new(3, 1) });
        ForceRosterRecord[] rulers = [new(2, "曹操", 2, 100), new(3, "刘备", 3, 200)];
        GameLogEvidence Log(int id, DateTimeOffset at) =>
            new(id, session, at, 1, "曹操自立为帝，定国号为魏。", "", "");
        var startup = Enumerable.Range(1, 500).Select(i => Log(i, now.AddSeconds(-2))).ToArray();
        feed.Derived(now, world, world, rulers, rulers, [], startup);
        check(feed.Drain(now, now).Count == 0, "F10 启用前的五百条日志不重放");
        var duel = new DuelResolvedProbeEvent(now, now.ToString("O"), 1234, "{}", "F10.duel",
            100, 200, 0, 1, 70, 0, 100, 200);
        var probes = new ProbeEventWriter(campaign, session, path);
        probes.Append([duel]);
        feed.Observe([duel], world);
        feed.Derived(now, world, world, rulers, rulers, [], [.. startup, Log(501, now)]);
        var fresh = feed.Drain(now, now);
        check(fresh.Count == 2 && fresh.All(x => x.Winner == 100 && x.Loser == 200 &&
            x.WinnerForce == 2 && x.LoserForce == 3 && x.ObservedAt == now) &&
            fresh.Select(x => x.Kind).Order().SequenceEqual(new[] { "duel", "emperor" }),
            "F10 首次新日志与已提交的单挑各一次");
        feed.Observe([duel], world);
        feed.Derived(now, world, world, rulers, rulers, [], [Log(501, now)]);
        check(feed.Drain(now, now).Count == 0, "F10 同一批证据重读不发第二次");
        feed.Clear();
        feed.Observe([duel], world);
        feed.Derived(now, world, world, rulers, rulers, [], [Log(501, now)]);
        check(feed.Drain(now.AddSeconds(1), now.AddSeconds(1)).Count == 0,
            "F10 读档边界隔离单挑和政治事件");
        var city = new BattleEventRecord(800, session, "city_fall", 2, 101, null, 3, 2, now,
            "city_state_plus_named_suppression_log");
        var end = city with { Id = 801, Kind = "force_fall", Evidence = "force_destroyed:802" };
        var log = Log(802, now) with { FirstText = "刘备军灭亡了。" };
        foreach (string mode in new[] { "在位", "未知", "城变时换主", "补报时换主", "重复君主", "原身份不明",
            "在位势力冲突", "原势力君主不明", "未署名" })
        {
            feed.Clear();
            GameSnapshot Snapshot(int owner, int status = 1, int force = 2) =>
                new(new Dictionary<int, int> { [2] = owner }, new Dictionary<int, PersonSnapshot>(world.People)
                    { [100] = new(force, status), [101] = new(2, 4), [102] = new(2, status == 1 ? 4 : 1) });
            var before = Snapshot(3, mode == "原身份不明" ? 4 : 1);
            var change = Snapshot(2, mode == "城变时换主" ? 4 : 1, mode == "在位势力冲突" ? 3 : 2);
            var confirmed = mode == "补报时换主" ? Snapshot(2, 4) : change;
            ForceRosterRecord successor = new(2, "曹丕", 2, 102);
            ForceRosterRecord[] prior = mode switch
            {
                "未知" => [rulers[1]], "原势力君主不明" => [rulers[0]],
                "重复君主" => [.. rulers, successor], _ => rulers
            };
            ForceRosterRecord[] atFall = mode == "城变时换主" ? [successor] : [rulers[0]];
            feed.Derived(now, before, change, prior, atFall, [], []);
            var delayed = now.AddSeconds(2);
            feed.Derived(delayed, change, confirmed, atFall, mode == "补报时换主" ? [successor] : atFall,
                [mode == "未署名" ? city with { ActorId = null } : city, end], [log]);
            var bonus = feed.Drain(delayed, now);
            check(mode is "原势力君主不明" or "未署名" ? bonus.Count == 0 :
                bonus.Count == 2 && bonus.All(x => x.Id == 800 && x.Winner == 101 && x.Loser == 200 &&
                x.WinnerRulerId == (mode == "在位" ? 100 : 0)), "025 末城两秒后补报 " + mode);
        }

        // The force table can lag behind the person snapshot. Keep the original attacker's
        // merit, but never transfer hatred to a stale or unidentified defender.
        foreach (string mode in new[] { "失城被俘", "失城在野", "已被俘", "已在野", "已降职", "已转仕", "换君",
            "另有君主", "旧主缺席", "旧主死亡", "俘虏残留势力", "早于启用", "断开重连", "缺灭国日志", "异局日志", "超时灭国" })
        {
            feed.Clear();
            var people = new Dictionary<int, PersonSnapshot>(world.People) { [101] = new(2, 4) };
            people[200] = mode switch
            {
                "已被俘" or "换君" => new(0, 6), "已在野" => new(0, 5),
                "已降职" => new(3, 4), "已转仕" => new(4, 4),
                "旧主死亡" => new(0, 9), "俘虏残留势力" => new(4, 6), _ => new(3, 1)
            };
            if (mode == "旧主缺席") people.Remove(200);
            if (mode is "换君" or "另有君主") people[201] = new(3, 1);
            var before = new GameSnapshot(new Dictionary<int, int> { [2] = 3 }, people);
            people[200] = new(0, mode == "失城在野" ? 5 : 6);
            var after = new GameSnapshot(new Dictionary<int, int> { [2] = 2 }, people);
            ForceRosterRecord[] surviving = [rulers[0]];
            bool allow = mode is not ("已降职" or "已转仕" or "换君" or "另有君主" or "旧主缺席" or "旧主死亡" or "俘虏残留势力");
            var boundary = mode == "早于启用" ? now.AddMilliseconds(1) : now;
            bool Valid(SettledDefeat e, string kind) => e.Kind == kind && e.Id == city.Id && e.Winner == 101 &&
                e.Loser == 200 && e.WinnerForce == 2 && e.LoserForce == 3 && e.WinnerRulerId == 100 &&
                e.AllowHatred == allow && e.ObservedAt == now;
            feed.Derived(now, before, after, rulers, surviving, [city], []);
            var first = feed.Drain(now.AddSeconds(1), boundary);
            check(mode == "早于启用" ? first.Count == 0 : first.Count == 1 && Valid(first[0], "city"),
                "027 失城当帧原主证据与胜方论功独立 " + mode);
            if (mode == "断开重连") feed.Clear();
            var later = now.AddSeconds(mode == "超时灭国" ? 16 : 2);
            GameLogEvidence[] logs = mode == "缺灭国日志" ? [] :
                [log with { ObservedAt = later, SessionId = mode == "异局日志" ? session + 1 : session }];
            BattleEventRecord[] events = [city, end with { ObservedAt = later }];
            feed.Derived(later, after, after, surviving, surviving, events, logs);
            var second = feed.Drain(later, boundary);
            check(mode switch
            {
                "早于启用" or "断开重连" or "缺灭国日志" or "异局日志" or "超时灭国" => second.Count == 0,
                _ => second.Count == 1 && Valid(second[0], "destroyed")
            }, "027 延迟灭国与失城共用原场景 " + mode);
            feed.Derived(later, after, after, surviving, surviving, events, logs);
            check(feed.Drain(later, boundary).Count == 0, "027 延迟批次重读不再发布 " + mode);
        }
        foreach (int prisonerForce in new[] { 0, 3 })
        {
            feed.Clear();
            GameSnapshot Scene(int owner, int status, int force) => new(
                new Dictionary<int, int> { [2] = owner },
                new Dictionary<int, PersonSnapshot> { [100] = new(2, 1), [101] = new(2, 4), [200] = new(force, status) });
            var before = Scene(3, 1, 3);
            var captive = Scene(3, 6, prisonerForce);
            var conquered = Scene(2, 6, prisonerForce);
            var delayed = now.AddMilliseconds(1300);
            ForceRosterRecord[] surviving = [rulers[0]];
            var boundary = now.AddSeconds(-1);
            feed.Derived(now.AddMilliseconds(-25), before, captive, rulers, rulers, [], []);
            check(feed.Drain(now, boundary).Count == 0, "027 原君主先被俘不构成失城");
            feed.Derived(now, captive, conquered, rulers, surviving, [city], []);
            check(feed.Drain(now, boundary) is [{ Kind: "city", Id: 800, Loser: 200, LoserForce: 3, AllowHatred: true }],
                "027 身份6早于失城25毫秒，当前势力" + prisonerForce);
            feed.Derived(delayed, conquered, conquered, surviving, surviving,
                [city, end with { ObservedAt = delayed }], [log with { ObservedAt = delayed }]);
            check(feed.Drain(delayed, boundary) is [{ Kind: "destroyed", Id: 800, Winner: 101, Loser: 200,
                WinnerRulerId: 100, LoserForce: 3, AllowHatred: true }],
                "027 同场灭国通报迟到1300毫秒，当前势力" + prisonerForce);
        }
        foreach (int early in new[] { 6, 22, 79 })
        {
            feed.Clear();
            // The defending lord is recruited by the attacker after the city falls but before
            // the destruction announcement. The attacking ruler personally took the city.
            GameSnapshot Scene(int owner, int status, int force) => new(
                new Dictionary<int, int> { [2] = owner },
                new Dictionary<int, PersonSnapshot> { [100] = new(2, 1), [200] = new(force, status) });
            var before = Scene(3, 1, 3);
            var prisoner = Scene(3, 6, 0);
            var captured = Scene(2, 6, 0);
            var recruited = Scene(2, 4, 2);
            ForceRosterRecord[] remaining = [rulers[0]];
            var delayed = now.AddMilliseconds(1300);
            var joined = delayed.AddMilliseconds(-early);
            var conquest = city with { ActorId = 100 };
            var fall = end with { ActorId = 100, ObservedAt = delayed };
            var announcement = log with { ObservedAt = delayed };
            var boundary = now.AddSeconds(-1);
            feed.Derived(now.AddMilliseconds(-25), before, prisoner, rulers, rulers, [], []);
            feed.Derived(now, prisoner, captured, rulers, remaining, [conquest], []);
            check(feed.Drain(now, boundary) is [{ Kind: "city", Id: 800, Winner: 100, Loser: 200,
                WinnerForce: 2, LoserForce: 3, WinnerRulerId: 100, AllowHatred: true }],
                "027 胜方君主亲破末城 " + early);
            feed.Derived(joined, captured, recruited, remaining, remaining, [conquest], []);
            check(feed.Drain(joined, boundary).Count == 0, "027 转仕时不重记失城 " + early);
            feed.Derived(delayed, recruited, recruited, remaining, remaining, [conquest, fall], [announcement]);
            var settled = feed.Drain(delayed, boundary);
            check(settled is [{ Kind: "destroyed", Id: 800, Winner: 100, Loser: 200, WinnerForce: 2,
                LoserForce: 3, WinnerRulerId: 100, AllowHatred: true }] && settled[0].ObservedAt == now,
                "027 原主6→4投奔敌军后仍保留战时双方，先于灭国公告毫秒 " + early);
            feed.Derived(delayed, recruited, recruited, remaining, remaining, [conquest, fall], [announcement]);
            check(feed.Drain(delayed, boundary).Count == 0, "027 重放转仕后的灭国不重复 " + early);
        }
        Console.WriteLine("027 末城原主、胜方论功、延报与重放16组。1→6早25ms，势力0/3。君主破城，6→4早于灭国6/22/79ms。");
    }
}
