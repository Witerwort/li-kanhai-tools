using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Apply;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Capture.Probes;
using LiKanhaiTools.Native.Records.Engine;

// 离线端到端验证：假内存源（可注入多帧字节）→ 真实 RecordCaptureHost 主循环 →
// SnapshotDiffEngine → OfflineEventWriter → 工作区内临时 SQLite。
// 仅在本版 checks/fixtures 内使用由测试独占的临时库。
int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    checks++;
}

if (args is ["--record-files"])
{
    using var filesFixture = new RecordFixtureDirectory("record-files");
    ProbeFileContracts.Run(filesFixture.Root, Check);
    Console.WriteLine($"PASS probe file lifecycle {checks}");
    return;
}

if (args is ["--record-file-link"])
{
    ProbeFileContracts.CheckJunctions(Check);
    Console.WriteLine($"PASS isolated junction rejection {checks}");
    return;
}

if (args is ["--remember-names"])
{
    try { VerifyNames(); }
    catch (Exception e) { Console.Error.WriteLine(e); Environment.ExitCode = 1; }
    return;
}

void VerifyNames()
{
    using var namesFixture = new RecordFixtureDirectory("record-capture-e2e");
    string file = Path.Combine(namesFixture.Root, "war_records.sqlite3");
    using var db = new RecordDatabase(file);
    long id = db.EnsureCampaign("名称测试");
    var cities = Enumerable.Range(1, 67).ToDictionary(i => i, i => $"城{i}");
    var people = Enumerable.Range(1, 1500).ToDictionary(i => i, i => $"将{i}");
    var timer = System.Diagnostics.Stopwatch.StartNew();
    db.RememberNames(id, people, cities);
    timer.Stop();
    Console.WriteLine($"RememberNames 67 cities + 1500 people elapsed_ms={timer.Elapsed.TotalMilliseconds:F2}");
    long Rows() => db.ScalarLong($"SELECT count(*) FROM entities WHERE campaign_id={id}");
    string? Name(string kind, int row) => db.ScalarText(
        $"SELECT name FROM entities WHERE campaign_id={id} AND kind='{kind}' AND entity_id={row}");
    Check(Rows() == 1567 && Name("city", 1) == "城1" && Name("person", 1500) == "将1500", "initial names");
    using var control = new SqliteConnection(file);
    control.Exec("""
        CREATE TRIGGER fault BEFORE INSERT ON entities WHEN NEW.kind='person' AND NEW.entity_id=1501
        BEGIN SELECT RAISE(ABORT,'name-fixture'); END;
        """);
    var changedCities = new Dictionary<int, string> { [1] = "改城", [68] = "新城" };
    var changedPeople = new Dictionary<int, string> { [1] = "改将", [2] = " ", [1501] = "新将" };
    bool failed = false;
    try { db.RememberNames(id, changedPeople, changedCities); }
    catch (InvalidOperationException error) when (error.Message.Contains("name-fixture")) { failed = true; }
    Check(failed, "injected error was swallowed");
    Console.WriteLine($"after failure rows={Rows()} city1={Name("city", 1)} person1={Name("person", 1)}");
    Check(Rows() == 1567 && Name("city", 1) == "城1" && Name("person", 1) == "将1", "name batch rollback");
    control.Exec("DROP TRIGGER fault;");
    db.RememberNames(id, changedPeople, changedCities);
    Check(Rows() == 1569 && Name("city", 1) == "改城" && Name("person", 1) == "改将" &&
        Name("person", 2) == "将2" && Name("person", 1501) == "新将", "retry and skip empty names");
    db.RememberNames(db.EnsureCampaign("另局"), new Dictionary<int, string> { [1] = "另将" });
    Check(Rows() == 1569 && Name("person", 1) == "改将", "campaign isolation");
    Console.WriteLine($"PASS remember-names {checks}");
    return;
}

if (args.Length > 0)
{
    if (args is not ["--lifecycle"])
    {
        Console.Error.WriteLine("Expected --lifecycle without additional arguments.");
        Environment.ExitCode = 2;
        return;
    }
    await LifecycleCases.Run(Check);
    Console.WriteLine($"PASS: lifecycle {checks}");
    return;
}

using var workspace = new RecordFixtureDirectory("record-capture-e2e");
string projectDirectory = workspace.Root;
string tempRoot = workspace.Root;

await TestCapturePipelineAsync();
await TestDerivationRetryAsync();
await TestConnectionOutcomesAsync();
foreach (bool full in new[] { false, true })
{
    await TestDerivationIntegrationAsync(full);
    await TestImmediateExecutionAsync(full);
    TestRawObservationsAndProbeEvents(full);
    TestReturnSiege(full);
}
TestDelayedSiegeCaptureConversion();
TestVersionProbeRejectsUnknownBuild();
TestProcessPreference();
TestLegacyBattleMigration();
UnitBattleContracts.Verify(tempRoot, Check);
LeanCaptureContracts.Verify(tempRoot, Check);
Console.WriteLine($"PASS: NativeCaptureE2E 全部 {checks} 项通过");

async Task TestImmediateExecutionAsync(bool full)
{
    var path = Path.Combine(tempRoot, full ? "execution-debug.sqlite3" : "execution.sqlite3");
    var memory = FakeGameMemory.CreateBaseline();
    memory.SetPersonStatus(1, 1);
    memory.SetPersonCorps(2, 2);
    var source = new FakeCaptureGameSession(memory)
    {
        ForceRoster = [new(7, "张辽", 0, 100), new(9, "袁绍", 0, 101)]
    };
    await using var host = RecordCaptureHostFactory.CreateWithConnector(
        new RecordCaptureOptions(path, "擒王", false, null, 50, full), projectDirectory,
        new FakeCaptureConnector(source) { Available = true });
    await host.StartAsync();
    await WaitForAsync(() => host.Status.State == RecordCaptureState.Running, "合成君主场景启动");
    long campaign = host.Status.CampaignId!.Value, session = host.Status.SessionId!.Value;
    memory.SetPersonStatus(1, 9);
    await WaitForDbAsync(path, "SELECT COUNT(*) FROM battle_events WHERE kind='death' AND target_id=100", 1, "先采到死亡");
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='capture'") == 0, "死因未明不推定抓捕");
    var at = DateTimeOffset.UtcNow;
    var probes = new ProbeEventWriter(campaign, session, path);
    probes.Append([new CaptureProbeEvent(at, at.ToString("O"), FakeCaptureGameSession.FakeProcessId, "{}",
        "execution:1", 100, 101, 0x20000000, 0x10000200, 1)]);
    source.CaptureHooks = probes.LoadRecentCaptureHooks(at);
    memory.SetLogText(2, "张辽在洛阳遭到处决而死亡。", "张辽被^05袁绍军^00处决。", 0x12);
    await WaitForDbAsync(path, "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND actor_id=101 " +
        "AND target_id=100 AND evidence LIKE '%;ruler%'", 1, "迟到日志和探针补齐擒王");
    await WaitForDbAsync(path, "SELECT COUNT(*) FROM battle_events WHERE kind='death' AND target_id=100 " +
        "AND actor_id IS NULL AND new_force_id=9", 1, "处决势力更新且抓捕人不计击杀");
    memory.SetLogText(3, "张辽在洛阳遭到处决而死亡。", "张辽被^05袁绍军^00处决。", 0x12);
    await WaitForDbAsync(path, "SELECT COUNT(*) FROM game_logs WHERE first_text LIKE '%处决%'", 2, "采到重复日志");
    await host.StopAsync();
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE target_id=100 AND kind IN ('capture','death')") == 2,
        "重复日志仍只有一条抓捕和一条死亡");
    Check(QueryLong(path, "SELECT COUNT(*) FROM capture_hook_observations h JOIN battle_events b " +
        "ON b.id=h.linked_battle_event_id JOIN battle_participants p ON p.battle_event_id=b.id " +
        "WHERE b.kind='capture' AND p.role='captor' AND p.person_id=101") == 1, "探针回链抓捕及参与者");
}

async Task TestConnectionOutcomesAsync()
{
    Exception[] outcomes =
    [
        new GameNotReadyException("未进入剧本"),
        new IOException("读取失败"),
        new InvalidOperationException("资源忙"),
        new RecordCaptureException("连接中断", retryable: true),
        new GameProcessMismatchException("路径不匹配")
    ];
    var connector = new ScriptedConnector(outcomes);
    var path = Path.Combine(tempRoot, "connection.sqlite3");
    var states = new ConcurrentQueue<RecordCaptureStatus>();
    await using (var host = RecordCaptureHostFactory.CreateWithConnector(
        new RecordCaptureOptions(path, "模拟重连", false, null, 50), projectDirectory, connector))
    {
        host.StatusChanged += (_, status) => states.Enqueue(status);
        await host.StartAsync();
        await WaitForAsync(() => states.Any(s => s.State == RecordCaptureState.Faulted), "重试后路径错误终止");
        var observed = states.Where(s => outcomes.Any(e => s.Message.Contains(e.Message))).ToArray();
        Check(observed.Length == outcomes.Length, "每次连接异常均报告一次");
        Check(observed.Take(4).All(s => s.State == RecordCaptureState.WaitingForGame), "暂态异常等待重试");
        Check(observed[0].Message == outcomes[0].Message, "未就绪保留原提示");
        for (int i = 1; i <= 3; i++)
            Check(observed[i].Message == $"连接游戏失败，稍后重试：{outcomes[i].Message}", $"第 {i} 次重试原因");
        Check(observed[^1].State == RecordCaptureState.Faulted && observed[^1].Message == "路径不匹配",
            "进程不匹配终止");
        await WaitForAsync(() => !host.IsRunning, "致命连接错误结束循环");
        Check(connector.Attempts == outcomes.Length, "致命错误后未再重连");
    }
    Check(connector.Disposals == 1, "异常后连接器只释放一次");
}

void TestReturnSiege(bool full)
{
    string path=Path.Combine(tempRoot,full?"return-full.sqlite3":"return-lean.sqlite3");
    using var database=new RecordDatabase(path);
    long campaign=database.EnsureCampaign("036 城陷来源");
    long session=database.StartSession(campaign,1234,new string('d',64));
    var at=new DateTimeOffset(2026,12,25,1,0,0,TimeSpan.Zero);
    var writer=new CaptureObservationWriter(campaign,session,path,fullSnapshots:full);
    RawUnitRecord Unit(int slot,int person)
    {
        byte[] raw=new byte[512];
        raw[0x10]=1; raw[0x38]=5; raw[0x3A]=1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(0x12),checked((ushort)person));
        return new(slot,person,5,1,"city",null,raw);
    }
    var frame=CaptureEvidenceFrame.Empty(at) with
    {
        UnitsValid=true, DamageValid=true, RawUnits=[Unit(1,100),Unit(2,101),Unit(3,102)],
        PersonForces=new Dictionary<int,int>{{100,7},{101,7},{102,9},{200,9}}
    };
    writer.WriteFrame(frame with {ObservedAt=at.AddSeconds(-42)});
    var units=writer.WriteFrame(frame).UnitObservations;
    var participant=units.Single(u=>u.LeaderId==101);
    var context=new DerivationContext
    {
        CampaignId=campaign,SessionId=session,Now=at,
        CityOwnerEvents=[new(501,session,1,9,7,at)],
        GameLogs=[new(410,session,at,1,"曹操军的张辽队压制了洛阳。","","001207")],
        Forces=[new(7,"曹操",1,100),new(9,"刘备",2,200)],
        Entities=[new("city",1,"洛阳"),new("person",100,"张辽"),new("person",101,"郭嘉")],
        PersonForces=[new(100,7),new(101,7),new(102,9),new(200,9)],
        UnitObservations=units,DamageObservations=[]
    };
    var result=new SiegeCorrelationDeriver().Derive(context);
    var repo=new DerivedEventApplier(path);
    repo.Apply(campaign,session,result.Events);
    var row=repo.LoadRecentBattleEvents(campaign).Single(e=>e.Kind=="city_fall");
    Check(row.ActorId==100 && row.CityId==1 && row.SourceStateEventId==501 &&
        QueryLong(path,"SELECT COUNT(*) FROM battle_participants WHERE role='assisted_siege' AND person_id=101")==1 &&
        QueryLong(path,"SELECT COUNT(*) FROM battle_units WHERE role='assist_siege' AND leader_id=101")==1,
        "036 无伪造攻击人，按署名城陷和连续部队观测派生攻城助攻");
    int[] Read(BattleEventRecord e)=>repo.LoadSiegeAssists(campaign,e,units);
    Check(Read(row).SequenceEqual(new[]{101}),"036 同场真实派生主将排除、他势力排除、本人入选，连续42秒");
    Check(repo.LoadSiegeAssists(campaign+1,row,units).Length==0,"036 不跨战役");
    foreach(var changed in new[]{row with{Id=row.Id+1},row with{SessionId=session+1},row with{ActorId=101},
        row with{OldForceId=8},row with{NewForceId=6},row with{CityId=2},row with{Kind="force_fall"},
        row with{ObservedAt=at.AddMinutes(-1)},row with{Evidence="unknown"},row with{SourceStateEventId=null}})
        Check(Read(changed).Length==0,"036 不读取错场、错城或缺原始证据 "+changed);
    foreach(var changed in new[]{participant with{Id=participant.Id+35},participant with{SessionId=session+1},
        participant with{Slot=1},participant with{LeaderId=100},participant with{TargetType=27},participant with{TargetId=2},
        participant with{ObservedAt=at.AddSeconds(-6)},participant with{EndedAt=at},participant with{FirstSeen=at.AddSeconds(1)}})
        Check(repo.LoadSiegeAssists(campaign,row,[changed]).Length==0,"036 不读取已撤队或观测错配 "+changed);
    var stream=new SettledHostilities(path,campaign,session,1234);
    var prior=new GameSnapshot(new Dictionary<int,int>{{1,9}},
        new Dictionary<int,PersonSnapshot>{{100,new(7,1)},{101,new(7,4)},{102,new(9,4)},{200,new(9,1)}});
    var next=new GameSnapshot(new Dictionary<int,int>{{1,7}},prior.People);
    ForceRosterRecord[] kings=[new(7,"曹操",1,100),new(9,"刘备",2,200)];
    var end=row with{Id=row.Id+1,Kind="force_fall",Evidence="force_destroyed:415"};
    stream.DerivedWithAssists(at,prior,next,kings,[kings[0]],[row,end],
        [new(415,session,at,1,"刘备军灭亡了。","","")],null,Read);
    var both=stream.Drain(at,at.AddSeconds(-1));
    Check(both.Count==2 && both.All(e=>e.Winner==100 && e.Siege?.CityId==1 &&
        e.Assists.SequenceEqual(new[]{101}) && e.Siege.Helpers?.SequenceEqual(new[]{101})==true),
        "036 收复和灭国使用同一城陷的经核实名单");
    using var db=new SqliteConnection(path);
    db.Exec("UPDATE battle_units SET role='logged_suppressor_unit' WHERE leader_id=101");
    Check(Read(row).Length==0,"036 单有参与人表不算助攻");
    db.Exec("UPDATE battle_units SET role='assist_siege' WHERE leader_id=101");
    db.Exec("UPDATE battle_participants SET role='logged_suppressor' WHERE person_id=101");
    Check(Read(row).Length==0,"036 仅瞄准或压制署名不算助攻");
    Console.WriteLine($"036 完整城陷链 full={full} source={participant.Id} 主将100 助攻101 排除敌方102");
}

void TestDelayedSiegeCaptureConversion()
{
    string path = Path.Combine(tempRoot, "delayed-siege-capture.sqlite3");
    using var database = new RecordDatabase(path);
    long campaign = database.EnsureCampaign("晚到城陷");
    long session = database.StartSession(campaign, 1234, new string('b', 64));
    DateTimeOffset at = new(2026, 11, 7, 14, 13, 45, TimeSpan.Zero);
    using (var db = new SqliteConnection(path))
    {
        db.Exec($"INSERT INTO battle_events(id,campaign_id,session_id,observed_at,kind,city_id," +
            $"actor_id,old_force_id,new_force_id,evidence,source_state_event_id) VALUES " +
            $"(10,{campaign},{session},'2026-11-07T14:13:45.866+00:00','city_fall',33," +
            $"266,7,35,'city_state_plus_named_suppression_log',1004)");
        db.Exec($"INSERT INTO battle_events(id,campaign_id,session_id,observed_at,kind," +
            $"actor_id,target_id,old_force_id,new_force_id,evidence,source_state_event_id) VALUES " +
            $"(11,{campaign},{session},'2026-11-07T14:13:45.817+00:00','capture'," +
            $"266,155,7,7,'capture_resolution_hook_plus_prisoner_state',994)");
        db.Exec("INSERT INTO battle_participants(battle_event_id,person_id,role) " +
            "VALUES (11,266,'captor')");
    }
    var owner = new CityOwnerEvidence(1004, session, 33, 7, 35, at.AddMilliseconds(866));
    var applier = new DerivedEventApplier(path);
    var context = new DerivationContext
    {
        CampaignId = campaign, SessionId = session, Now = at.AddSeconds(1),
        CityOwnerEvents = [owner],
        BattleEvents = applier.LoadRecentBattleEvents(campaign),
        PersonForces = [new(266, 35)],
    };
    var merge = new CaptureCorrelationDeriver().Derive(context);
    Check(merge.Events.Single(x => x.Kind == DerivedEventKind.SiegeCapture).TargetRowId == 11,
        "晚到城陷识别已入库抓捕");
    applier.Apply(campaign, session, merge.Events);
    applier.Apply(campaign, session, merge.Events);
    Check(QueryLong(path, "SELECT COUNT(*) FROM siege_captures WHERE city_id=33 " +
          "AND owner_event_id=1004 AND person_id=155") == 1,
        "下城被俘合并到攻城记录且重复应用幂等");
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE id=11") == 0 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_participants WHERE battle_event_id=11") == 0,
        "合并后独立抓捕及其子记录移除");
}

async Task TestCapturePipelineAsync()
{
    string databasePath = Path.Combine(tempRoot, "war_records.sqlite3");
    string campaignName = "E2E-档案-" + Guid.NewGuid().ToString("N")[..8];
    var fixture = FakeGameMemory.CreateBaseline();
    fixture.SetPersonTitle(1, 1); // 张辽：丞相，验证 0x11F 官职字节传到数据库。
    var session = new FakeCaptureGameSession(fixture);
    var connector = new FakeCaptureConnector(session);
    var options = new RecordCaptureOptions(databasePath, campaignName, CaptureHookEnabled: false,
        GameExePath: null, PollIntervalMilliseconds: 50);
    var host = RecordCaptureHostFactory.CreateWithConnector(options, projectDirectory, connector);
    var observed = new ConcurrentQueue<RecordCaptureStatus>();
    host.StatusChanged += (_, status) => observed.Enqueue(status);
    try
    {
        // 1. 没有游戏进程：WaitingForGame，且不因此进入 Faulted。
        await host.StartAsync();
        await WaitForAsync(() => host.Status.State == RecordCaptureState.WaitingForGame,
            "启动后进入 WaitingForGame");
        Check(host.Status.Message.Contains("等待"), "等待状态给出可读提示");
        Check(host.IsRunning, "后台主循环已启动");

        // 2. 重复 StartAsync 幂等：不产生第二个主循环/会话。
        await host.StartAsync();
        Check(host.IsRunning, "重复 StartAsync 不重复启动主循环");

        // 3. 注入游戏进程：WaitingForGame → Running，创建 campaign/session。
        connector.Available = true;
        await WaitForAsync(() => host.Status.State == RecordCaptureState.Running,
            "连接后进入 Running");
        Check(host.Status.ProcessId == FakeCaptureGameSession.FakeProcessId, "状态带游戏 PID");
        Check(host.Status.CampaignId is > 0, "状态带 campaign id");
        Check(host.Status.SessionId is > 0, "状态带 session id");
        var timing = host.Status.Message;
        Check(new[] { "启动耗时（毫秒）", "建库", "基线", "证据", "名称", "探针", "日志" }.All(timing.Contains),
            "first running status lacks startup breakdown");
        Console.WriteLine(timing[timing.IndexOf("启动耗时", StringComparison.Ordinal)..]);
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM sessions WHERE pid=" + FakeCaptureGameSession.FakeProcessId, 1,
            "写入 1 条 session");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM sessions") == 1,
            "重复 StartAsync 未产生第二个 session");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM campaigns WHERE name='" +
            campaignName.Replace("'", "''") + "'") == 1, "campaign 按存档名创建");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM entities WHERE kind='person'") >= 1,
            "已解码的人名写入 entities（空名不写，与旧版 remember_names 一致）");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM entities WHERE kind='person' AND entity_id=100 AND name='张辽'") == 1,
            "人名解码结果入库");
        Check(QueryLong(databasePath, "SELECT LENGTH(exe_sha256) FROM sessions LIMIT 1") == 64,
            "session 记录 EXE SHA-256");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM person_status WHERE person_id=100 AND title_id=1 AND title_name='丞相'",
            1, "武将官职 ID 与名称从原始内存写入数据库");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM forces WHERE force_id=9 AND destroyed=0", 1,
            "活跃势力先写入存档势力表");
        session.ForceRoster = [new(7, "曹操", 0, 100)];
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM forces WHERE force_id=9 AND destroyed=1", 1,
            "势力从完整名册消失后标记灭亡");
        session.ForceRoster = [new(7, "曹操", 0, 100), new(9, "袁绍", 0, 200)];
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM forces WHERE force_id=9 AND destroyed=0", 1,
            "势力再次出现时清除灭亡标记");

        // No game log: stable city/person force changes must trigger derivation directly.
        fixture.SetCityCorps(13, 13, 2);
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM events WHERE kind='city_owner_changed' " +
            "AND city_id=13 AND old_force_id=7 AND new_force_id=9 AND certainty='state_only'",
            1, "没有日志时城池势力变化仍落库");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM city_current_force WHERE city_id=13 AND force_id=9",
            1, "当前城池归属同步更新");
        fixture.SetPersonCorps(6, 2); // 槽位 6 = 武将 105，所属势力 7→9，身份未变
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM events WHERE kind='person_force_changed' " +
            "AND person_id=105 AND old_force_id=7 AND new_force_id=9",
            1, "武将仅换势力时立即记录");

        // 4. 两次快照产生状态变化：4→6（俘虏）与 4→5。
        fixture.SetPersonStatus(1, 6); // 槽位 1 = 武将 100（张辽），4→6 进入俘虏身份
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM events WHERE kind='person_status_changed'", 1,
            "第一条状态变化事件落库");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM events WHERE person_id=100 " +
            "AND old_status=4 AND new_status=6 AND certainty='state_only' AND old_force_id=7 AND new_force_id=7") == 1,
            "状态 4→6 事件字段正确");
        fixture.SetPersonStatus(2, 5); // 槽位 2 = 武将 101，4→5
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM events WHERE kind='person_status_changed'", 2,
            "第二条状态变化事件落库");

        // 5. 读档大跳变：城市>10 且武将>100 同时变化 → 只写 possible_save_boundaries 并重设基线。
        Interlocked.Exchange(ref fixture.NextSnapshot, () =>
        {
            // 让边界帧恰好越过日志轮询周期，同步切换身份、城市和存档日志。
            Thread.Sleep(225);
            fixture.SetCityCorps(1, 12, 2);
            fixture.SetPersonStatusRange(1, 102, 7);
            fixture.SetLogText(1, "读档前旧日志。", "", 0x12);
        });
        await WaitForDbAsync(databasePath, "SELECT COUNT(*) FROM possible_save_boundaries", 1,
            "读档边界写入 possible_save_boundaries");
        await Task.Delay(250);
        Check(QueryLong(databasePath,
            "SELECT COUNT(*) FROM events WHERE kind='person_status_changed'") == 2,
            "读档边界不产生状态变化战绩");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM possible_save_boundaries WHERE " +
            "changed_cities=12 AND changed_people=102") == 1, "读档边界计数正确");
        fixture.SetLogText(2, "读档后新日志。", "", 0x12);
        await WaitForDbAsync(databasePath, "SELECT COUNT(*) FROM game_logs WHERE first_text='读档后新日志。'",
            1, "读档后正常接收新日志");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM game_logs WHERE first_text='读档前旧日志。'") == 0,
            "边界帧遇到到期轮询也不能重放存档旧日志");

        // 6. StopAsync：2 秒内安全退出，状态 Stopped，可重复调用；库可再次打开。
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await host.StopAsync();
        stopwatch.Stop();
        Check(stopwatch.Elapsed < TimeSpan.FromSeconds(2), "StopAsync 在 2 秒内完成");
        Check(!host.IsRunning, "停止后主循环退出");
        Check(host.Status.State == RecordCaptureState.Stopped, "停止后状态 Stopped");
        await host.StopAsync();
        await host.StopAsync();
        Check(host.Status.State == RecordCaptureState.Stopped, "重复 StopAsync 幂等");

        using (var database = new RecordDatabase(databasePath))
        {
            Check(database.ScalarLong("SELECT COUNT(*) FROM sessions") == 1, "停止后库仍可打开并查询");
        }

        // 7. 再次 StartAsync：允许重新开始，产生新 session；Stop 再次干净退出。
        connector.Available = true;
        await host.StartAsync();
        await WaitForAsync(() => host.Status.State == RecordCaptureState.Running,
            "重新 StartAsync 回到 Running");
        await WaitForDbAsync(databasePath, "SELECT COUNT(*) FROM sessions", 2,
            "重新开始产生新 session");
        fixture.SetPersonStatus(3, 6); // 槽位 3 = 武将 102
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM events WHERE kind='person_status_changed'", 3,
            "重新开始后继续记录状态变化");
        await host.StopAsync();
        Check(host.Status.State == RecordCaptureState.Stopped, "第二次停止状态 Stopped");

        Check(observed.Any(s => s.State == RecordCaptureState.WaitingForGame) &&
              observed.Any(s => s.State == RecordCaptureState.Running) &&
              observed.Any(s => s.State == RecordCaptureState.Stopped),
            "StatusChanged 观察到 WaitingForGame/Running/Stopped");
    }
    finally
    {
        await host.DisposeAsync();
    }

    // 8. 未知版本：连接器抛出 UnsupportedGameVersionException → Faulted 可读原因，不静默继续。
    string faultDb = Path.Combine(tempRoot, "war_records-fault.sqlite3");
    var faultConnector = new FaultingCaptureConnector(
        new UnsupportedGameVersionException("模拟未知布局：状态偏移无法确认"));
    var faultHost = RecordCaptureHostFactory.CreateWithConnector(
        new RecordCaptureOptions(faultDb, "E2E-未知版本", false, null, 50), projectDirectory, faultConnector);
    try
    {
        await faultHost.StartAsync();
        await WaitForAsync(() => faultHost.Status.State == RecordCaptureState.Faulted,
            "未知版本进入 Faulted");
        Check(faultHost.Status.Message.Contains("状态偏移无法确认"), "Faulted 原因可读");
        await faultHost.StopAsync();
        Check(faultHost.Status.State == RecordCaptureState.Stopped, "Faulted 后 Stop 可回到 Stopped");
    }
    finally
    {
        await faultHost.DisposeAsync();
    }
}

async Task TestDerivationRetryAsync()
{
    string path = Path.Combine(tempRoot, "derive-failure.sqlite3");
    var fixture = FakeGameMemory.CreateBaseline();
    var session = new FakeCaptureGameSession(fixture);
    await using var host = RecordCaptureHostFactory.CreateWithConnector(
        new RecordCaptureOptions(path, "派生失败", false), projectDirectory,
        new FakeCaptureConnector(session) { Available = true });
    await host.StartAsync();
    await WaitForDbAsync(path, "SELECT COUNT(*) FROM person_status WHERE person_id=100 AND status=4", 1,
        "派生失败例就绪");
    using (var db = new SqliteConnection(path))
        db.Exec("""
            CREATE TRIGGER stop_derivation BEFORE INSERT ON battle_events WHEN NEW.kind='death'
            BEGIN SELECT RAISE(ABORT,'synthetic death rollback'); END;
            """);
    fixture.SetPersonStatus(1, 9);
    await WaitForAsync(() => host.Status.State == RecordCaptureState.Faulted, "派生失败不可无声跳过");
    Check(host.Status.Message.Contains("派生") && host.Status.Message.Contains("3 次") &&
        host.Status.Message.Contains("synthetic death rollback"), "派生持续失败在同帧三次后报错停止");
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='death'") == 0 &&
        QueryLong(path, "SELECT COUNT(*) FROM events WHERE person_id=100 AND new_status=9") == 1,
        "派生失败无部分战果，原始状态事件只落一次");
    await host.StopAsync();
}

// 派生管线接入验证：假内存源（日志 + 城市归属变化 + 名册 + 补充证据）→ 真实宿主主循环 →
// CaptureDerivationPipeline.Default → DerivedEventApplier → 临时 SQLite。
// 断言城陷归因（actor/辅佐）、10 秒内更新而非重复插入、抓捕/siege_captures、关隘补充、重复帧幂等。
async Task TestDerivationIntegrationAsync(bool full)
{
    string databasePath = Path.Combine(tempRoot, full ? "derive-debug.sqlite3" : "war_records-derive.sqlite3");
    string campaignName = "E2E-派生-" + Guid.NewGuid().ToString("N")[..8];
    var fixture = FakeGameMemory.CreateBaseline();
    fixture.SetCityCorps(1, 1, 2); // 城市 1 初始势力 9（军团 2），随后被势力 7 攻下
    fixture.SetPersonCorps(3, 2);  // 被俘武将 102 原属守城势力 9
    fixture.SetGate(52, 1);        // 关隘 52 → 势力 7
    var session = new FakeCaptureGameSession(fixture);
    var connector = new FakeCaptureConnector(session) { Available = true };
    var host = RecordCaptureHostFactory.CreateWithConnector(
        new RecordCaptureOptions(databasePath, campaignName, false, null, 50, full), projectDirectory, connector);
    try
    {
        await host.StartAsync();
        await WaitForAsync(() => host.Status.State == RecordCaptureState.Running, "派生测试进入 Running");

        // 关隘补充 / 名册：城市与关隘当前归属、person_forces/person_status 落库。
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM city_current_force WHERE city_id=52", 1, "关隘 city_current_force 落库");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM person_forces WHERE person_id=100 AND force_id=7", 1, "person_forces 落库");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM person_status WHERE person_id=100 AND status=4", 1, "person_status 落库");

        // 城陷归因 + 辅佐：日志（曹操军的张辽队压制了洛阳）+ 城市 1 归属变化；伤害记录含 100/101。
        session.Damage.Add(new SiegeDamageRecord(1, 1, DateTimeOffset.UtcNow, "durability", 1, 0, 5, "100,101"));
        fixture.SetLogText(1, "曹操军的张辽队压制了洛阳。", "", 0x12);
        fixture.SetCityCorps(1, 1, 1);
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall' AND city_id=1 AND actor_id=100",
            1, "城陷 actor=100 落库");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM battle_participants WHERE role='assisted_siege' AND person_id=101",
            1, "辅佐 101 落库");
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM battle_participants WHERE role='logged_suppressor' AND person_id=100",
            1, "具名压制者落库");
        Check(QueryLong(databasePath,
                "SELECT COUNT(*) FROM events WHERE kind='city_owner_changed' AND city_id=1 AND new_force_id=7") == 1,
            "日志派生 city_owner_changed 落库");

        // 10 秒去重：另一条同城同势力压制日志只更新既有城陷行，不重复插入。
        fixture.SetLogText(2, "曹操军的张辽队压制了洛阳。", "", 0x12);
        await Task.Delay(900);
        Check(QueryLong(databasePath,
                "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall' AND city_id=1") == 1,
            "10 秒内同城同势力城陷更新既有行而非重复插入");
        Check(QueryLong(databasePath,
                "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall' AND city_id=1 AND actor_id=100") == 1,
            "10 秒去重更新保留 actor");

        // 抓捕 / 城陷俘虏：城陷 3 秒内同旧势力武将变俘虏 → siege_captures，不写抓捕战绩。
        fixture.SetPersonStatus(3, 6); // 槽位 3 = 武将 102
        await WaitForDbAsync(databasePath,
            "SELECT COUNT(*) FROM siege_captures WHERE person_id=102 AND city_id=1", 1,
            "城陷俘虏写 siege_captures");
        Check(QueryLong(databasePath,
                "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND target_id=102") == 0,
            "城陷俘虏不写抓捕战绩");

        // 除行数外也检查原地改写，名册持续不变时不应重写。
        using (var db = new SqliteConnection(databasePath))
            db.Exec("""
                CREATE TABLE idle_writes(kind TEXT);
                CREATE TRIGGER watch_people AFTER UPDATE ON person_forces BEGIN INSERT INTO idle_writes VALUES('forces'); END;
                CREATE TRIGGER watch_status AFTER UPDATE ON person_status BEGIN INSERT INTO idle_writes VALUES('status'); END;
                CREATE TRIGGER watch_names AFTER UPDATE ON entities BEGIN INSERT INTO idle_writes VALUES('names'); END;
                """);
        long falls = QueryLong(databasePath, "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall'");
        long captures = QueryLong(databasePath, "SELECT COUNT(*) FROM siege_captures");
        long ownerEvents = QueryLong(databasePath, "SELECT COUNT(*) FROM events WHERE kind='city_owner_changed'");
        long participants = QueryLong(databasePath, "SELECT COUNT(*) FROM battle_participants");
        long damage = QueryLong(databasePath, "SELECT COUNT(*) FROM siege_damage_observations");
        await Task.Delay(1600);
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall'") == falls,
            "重复帧不重复插入 city_fall");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM siege_captures") == captures,
            "重复帧不重复插入 siege_captures");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM events WHERE kind='city_owner_changed'") == ownerEvents,
            "重复帧不重复插入 city_owner_changed");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM battle_participants") == participants,
            "重复帧不重复插入 battle_participants");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM siege_damage_observations") == damage,
            "重复帧不重复插入 siege_damage_observations");
        Check(QueryLong(databasePath, "SELECT COUNT(*) FROM idle_writes") == 0, "连续空闲轮询不改写名册");
        fixture.SetPersonCorps(2, 2);
        await WaitForDbAsync(databasePath, "SELECT COUNT(*) FROM person_forces WHERE person_id=101 AND force_id=9",
            1, "空闲后武将归属变动被正常记录");

        await host.StopAsync();
        Check(host.Status.State == RecordCaptureState.Stopped, "派生测试安全停止");
    }
    finally
    {
        await host.DisposeAsync();
    }
}

void TestVersionProbeRejectsUnknownBuild(){
    // 非 PE：明确拒绝。
    try
    {
        GameVersionProbe.Inspect(Encoding.ASCII.GetBytes("not an executable"), "not-pe.exe");
        throw new Exception("FAIL: 非 PE 文件未被拒绝");
    }
    catch (UnsupportedGameVersionException error)
    {
        Check(error.Message.Contains("PE"), "非 PE 拒绝原因可读");
    }

    // 合法 PE 但没有状态设置器特征：明确拒绝而不是猜测。
    byte[] unknown = SyntheticPe.Build(null);
    try
    {
        GameVersionProbe.Inspect(unknown, "unknown-version.exe");
        throw new Exception("FAIL: 未知布局未被拒绝");
    }
    catch (UnsupportedGameVersionException error)
    {
        Check(error.Message.Contains("状态设置器"), "未知布局拒绝原因指出缺失特征");
    }

    // 正例：合成 PE 中的设置器特征应被识别为简中布局（证明探测不是空实现）。
    byte[] known = SyntheticPe.Build(0x11E);
    var probe = GameVersionProbe.Inspect(known, "synthetic-sc.exe");
    Check(probe.Profile.PersonStatusOffset == 0x11E && probe.Profile.PersonStride == 0x200,
        "设置器特征识别出简中 0x11E/0x200");
    Check(probe.Sha256.Length == 64 && probe.Sha256 == probe.Sha256.ToLowerInvariant(),
        "版本探测同时计算小写 SHA-256");
    Check(probe.DataSection?.Name == ".data", "PE 节表解析出 .data 节");
}

void TestProcessPreference()
{
    var launched = new GameProcessCandidate(123, "SAN14PK_SC曲海", @"D:\Game\launcher-output.exe");
    Check(GameProcessDiscovery.SelectSingle([launched], @"D:\Game\old-config.exe") == launched,
        "配置路径过期时唯一运行进程仍被选中");
    var second = new GameProcessCandidate(456, "SAN14PK_SC曲海二", @"D:\Game\other.exe");
    Check(GameProcessDiscovery.SelectSingle([launched, second], launched.ExePath) == launched,
        "多进程时配置路径仅用于优先选择");
    try { _ = GameProcessDiscovery.SelectSingle([launched, second], @"D:\Game\old-config.exe"); }
    catch (MultipleGameProcessesException) { Check(true, "无法区分多进程时保持明确提示"); return; }
    throw new Exception("FAIL: 多进程歧义未提示");
}

void TestLegacyBattleMigration()
{
    string path = Path.Combine(tempRoot, "synthetic-migration.sqlite3");
    using (var db = new SqliteConnection(path))
        db.Exec("""
            CREATE TABLE battle_events(id INTEGER PRIMARY KEY,campaign_id INTEGER,session_id INTEGER,
                observed_at TEXT,kind TEXT CHECK (kind IN ('city_fall')),city_id INTEGER,actor_id INTEGER,
                target_id INTEGER,old_force_id INTEGER,new_force_id INTEGER,evidence TEXT,source_state_event_id INTEGER UNIQUE);
            INSERT INTO battle_events VALUES(1,2,3,'2026-12-01','city_fall',4,5,NULL,6,7,'seed',8);
            """);
    using (var database = new RecordDatabase(path))
    using (var db = new SqliteConnection(path))
        db.Exec("INSERT INTO battle_events VALUES(2,2,3,'2026-12-02','capture',4,5,9,6,7,'next',10)");
    using var reopened = new RecordDatabase(path);
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE id=1 AND campaign_id=2 AND session_id=3 " +
        "AND observed_at='2026-12-01' AND kind='city_fall' AND city_id=4 AND actor_id=5 AND target_id IS NULL " +
        "AND old_force_id=6 AND new_force_id=7 AND evidence='seed' AND source_state_event_id=8") == 1,
        "旧格式迁移保留原始行");
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events") == 2 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND target_id=9") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM sqlite_master WHERE name='battle_events_old'") == 0,
        "新事件可写且重开不触发重复迁移");
}

void TestRawObservationsAndProbeEvents(bool full)
{
    string path = Path.Combine(tempRoot, full ? "evidence-debug.sqlite3" : "evidence.sqlite3");
    using var database = new RecordDatabase(path);
    long campaign = database.EnsureCampaign("证据回归");
    long session = database.StartSession(campaign, 1234, new string('a', 64));
    DateTimeOffset now = DateTimeOffset.UtcNow;
    byte[] unitRaw = new byte[0x200];
    BinaryPrimitives.WriteUInt16LittleEndian(unitRaw.AsSpan(0x12, 2), 100);
    var unit = new RawUnitRecord(1, 100, 5, 5, "city", null, unitRaw);
    var city = new RawFootholdEvidence(5, false, 7, 100, 3000, 1000, new byte[0x168]);
    var damage = new RawDamageEvent(1, "soldier", 5, 100, 50, null, null, 0x1234);
    var frame = new CaptureEvidenceFrame(now, new Dictionary<int, string> { [5] = "洛阳" },
        [unit], [city], [], [damage], [], [], [], true, true, true);
    var writer = new CaptureObservationWriter(campaign, session, path, fullSnapshots: full);
    using (var db = new SqliteConnection(path))
        db.Exec("CREATE TRIGGER stop_damage BEFORE INSERT ON siege_damage_observations " +
            "BEGIN SELECT RAISE(ABORT,'synthetic damage failure'); END");
    try
    {
        writer.WriteFrame(frame);
        throw new Exception("FAIL: 观测写入未触发预置错误");
    }
    catch (InvalidOperationException error) when (error.Message.Contains("synthetic damage failure"))
    {
        Check(QueryLong(path, "SELECT COUNT(*) FROM unit_observations") == 0 &&
              QueryLong(path, "SELECT COUNT(*) FROM city_observations") == 0 &&
              QueryLong(path, "SELECT COUNT(*) FROM unit_target_observations") == 0 &&
              QueryLong(path, "SELECT COUNT(*) FROM siege_damage_observations") == 0,
            "伤害写入失败时回滚整帧，后续使用同一实例重试");
    }
    using (var db = new SqliteConnection(path)) db.Exec("DROP TRIGGER stop_damage");
    CaptureObservationBatch first = writer.WriteFrame(frame);
    Check(first.UnitObservations.Count == 1 && first.UnitObservations[0].Id > 0,
        "原始部队获得真实数据库 ID");
    Check(first.DamageObservations.Count == 1 && first.DamageObservations[0].Id > 0,
        "伤害环获得真实数据库 ID");
    Check(QueryLong(path, "SELECT COUNT(*) FROM unit_observations") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM city_observations") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM unit_target_observations") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM siege_damage_observations") == 1,
        "部队、城市、目标与伤害四类观测均已落库");
    writer.WriteFrame(frame);
    Check(QueryLong(path, "SELECT COUNT(*) FROM unit_observations") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM siege_damage_observations") == 1,
        "重复帧不会重复记录");
    writer.WriteFrame(CaptureEvidenceFrame.Empty(now.AddSeconds(1)));
    Check(QueryLong(path, "SELECT COUNT(*) FROM unit_observations WHERE record_data IS NULL") == 0,
        "读取无效帧不会误判全部队消失");
    writer.WriteFrame(frame with { ObservedAt = now.AddSeconds(2), RawDamageEvents = [] },
        saveBoundary: true);
    Check(QueryLong(path, "SELECT COUNT(*) FROM unit_observations") == 2 &&
          QueryLong(path, "SELECT COUNT(*) FROM city_observations") == 2,
        "读档边界重建原始观测基线");
    writer.WriteFrame(frame with { ObservedAt = now.AddSeconds(2.5),
        RawDamageEvents = [damage with { Counter = 0 }], DamageGeneration = 1 });
    Check(QueryLong(path, "SELECT COUNT(*) FROM siege_damage_observations") == 2,
        "伤害环计数重置后使用新代际去重键，不丢新伤害");

    var probes = new ProbeEventWriter(campaign, session, path);
    string stamp = now.AddSeconds(3).ToString("O");
    var hook = new CaptureProbeEvent(now.AddSeconds(3), stamp, 1234, "{}",
        "1234:hook:1", 200, 100, 0x20000000, 0x10000200, 1);
    probes.Append([hook]);
    Check(probes.ReconcileCaptures() == 0, "没有俘虏状态时抓捕探针不猜测战绩");
    using (var db = new SqliteConnection(path))
    {
        using var battle = db.Prepare("INSERT INTO battle_events(campaign_id,session_id," +
            "observed_at,kind,target_id,evidence) VALUES (?1,?2,?3,'capture',200,'state_only')");
        battle.Bind(1, campaign);
        battle.Bind(2, session);
        battle.Bind(3, stamp);
        battle.Execute();
    }
    Check(probes.ReconcileCaptures() == 1, "唯一抓捕状态与探针补链");
    Check(QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='capture' AND actor_id=100") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_units WHERE leader_id=100") == 1,
        "抓捕人和已验证的部队原始观测落库");
    Check(probes.ReconcileCaptures() == 0, "抓捕补链幂等");
    string ambiguousStamp = now.AddSeconds(3.5).ToString("O");
    probes.Append([hook with { VictimId = 201, ObservedAtText = ambiguousStamp,
        ObservedAt = now.AddSeconds(3.5), SourceKey = "1234:hook:ambiguous" }]);
    using (var db = new SqliteConnection(path))
    {
        for (int index = 0; index < 2; index++)
        {
            using var candidate = db.Prepare("INSERT INTO battle_events(campaign_id,session_id," +
                "observed_at,kind,target_id,evidence) VALUES (?1,?2,?3,'capture',201,'state_only')");
            candidate.Bind(1, campaign);
            candidate.Bind(2, session);
            candidate.Bind(3, ambiguousStamp);
            candidate.Execute();
        }
    }
    Check(probes.ReconcileCaptures() == 0 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE target_id=201 AND actor_id IS NULL") == 2,
        "两个相近抓捕状态时保持未知归因");
    string recycledStamp = now.AddSeconds(3.7).ToString("O");
    probes.Append([hook with { VictimId = 202, UnitLeaderId = 999,
        ObservedAtText = recycledStamp, ObservedAt = now.AddSeconds(3.7),
        SourceKey = "1234:hook:recycled" }]);
    using (var db = new SqliteConnection(path))
    {
        using var candidate = db.Prepare("INSERT INTO battle_events(campaign_id,session_id," +
            "observed_at,kind,target_id,evidence) VALUES (?1,?2,?3,'capture',202,'state_only')");
        candidate.Bind(1, campaign);
        candidate.Bind(2, session);
        candidate.Bind(3, recycledStamp);
        candidate.Execute();
    }
    Check(probes.ReconcileCaptures() == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE target_id=202 AND actor_id=999") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_units WHERE leader_id=999") == 0,
        "槽位被复用时保留探针领队，但不绑定旧部队快照");

    var duelStart = new DuelStartedProbeEvent(now.AddSeconds(4), now.AddSeconds(4).ToString("O"),
        1234, "{}", "1234:duel:start", 100, 200, 0x20000100, 0x20000200);
    var duelResult = new DuelResolvedProbeEvent(now.AddSeconds(5), now.AddSeconds(5).ToString("O"),
        1234, "{}", "1234:duel:result", 100, 200, 0, 1, 80, 20, 100, 200);
    probes.Append([duelStart, duelResult]);
    probes.Append([duelStart, duelResult]);
    Check(QueryLong(path, "SELECT COUNT(*) FROM duel_hook_observations") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM duel_resolution_observations") == 1 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='duel' AND actor_id=100") == 1,
        "单挑开始、结算及胜负战绩一次性幂等落库");

    // Each new start/resolution pair can be a real rematch, even a few seconds later.
    var second = duelResult with { ObservedAt = now.AddSeconds(14),
        ObservedAtText = now.AddSeconds(14).ToString("O"), SourceKey = "1234:duel:result:2",
        FirstHp = 95, SecondHp = 0 };
    var secondStart = duelStart with { ObservedAt = now.AddSeconds(14),
        ObservedAtText = now.AddSeconds(14).ToString("O"), SourceKey = "1234:duel:start:2" };
    var third = duelResult with { ObservedAt = now.AddSeconds(24),
        ObservedAtText = now.AddSeconds(24).ToString("O"), SourceKey = "1234:duel:result:3",
        FirstId = 200, SecondId = 100, WinnerId = 200, LoserId = 100,
        FirstHp = 51, SecondHp = 2 };
    var thirdStart = duelStart with { ObservedAt = now.AddSeconds(24),
        ObservedAtText = now.AddSeconds(24).ToString("O"), SourceKey = "1234:duel:start:3",
        FirstId = 200, SecondId = 100 };
    probes.Append([secondStart, second, thirdStart, third]);
    Check(QueryLong(path, "SELECT COUNT(*) FROM duel_hook_observations") == 3 &&
          QueryLong(path, "SELECT COUNT(*) FROM duel_resolution_observations") == 3 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='duel'") == 3 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='duel' AND actor_id=200 AND target_id=100") == 1 &&
          QueryLong(path, "SELECT COUNT(DISTINCT linked_battle_event_id) FROM duel_resolution_observations") == 3,
        "同一对武将短时间内多次开始与结算分别计入战绩");
    var later = duelResult with { ObservedAt = now.AddSeconds(66),
        ObservedAtText = now.AddSeconds(66).ToString("O"), SourceKey = "1234:duel:result:later" };
    var laterStart = duelStart with { ObservedAt = now.AddSeconds(66),
        ObservedAtText = now.AddSeconds(66).ToString("O"), SourceKey = "1234:duel:start:later" };
    probes.Append([laterStart, later, laterStart, later]);
    Check(QueryLong(path, "SELECT COUNT(*) FROM duel_resolution_observations") == 4 &&
          QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='duel'") == 4,
        "新一场单挑单独计数，重复读取同一来源幂等");
    var tied = duelResult with { SourceKey = "1234:duel:tied", WinnerId = null, LoserId = null,
        FirstHp = 20, SecondHp = 20 };
    probes.Append([tied, tied]);
    Check(QueryLong(path, "SELECT COUNT(*) FROM duel_resolution_observations WHERE winner_id IS NULL " +
            "AND loser_id IS NULL AND linked_battle_event_id IS NULL AND source_key='1234:duel:tied'") == 1 &&
        QueryLong(path, "SELECT COUNT(*) FROM battle_events WHERE kind='duel'") == 4,
        "无胜负结算只保留一次观测，不新增战绩");
}

static async Task WaitForAsync(Func<bool> condition, string name, int timeoutMilliseconds = 5000)
{
    var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
    while (DateTime.UtcNow < deadline)
    {
        if (condition()) return;
        await Task.Delay(20);
    }
    throw new Exception($"FAIL: 超时未满足条件：{name}");
}

static async Task WaitForDbAsync(string databasePath, string sql, long expected, string name,
    int timeoutMilliseconds = 5000)
{
    await WaitForAsync(() =>
    {
        try { return QueryLong(databasePath, sql) == expected; }
        catch (Exception) { return false; }
    }, name + $"（{sql} = {expected}）", timeoutMilliseconds);
}

static long QueryLong(string databasePath, string sql)
{
    using var connection = new SqliteConnection(databasePath);
    return connection.ScalarLong(sql);
}

// ---------------- 假内存源与假连接器 ----------------

internal sealed class FakeGameMemory : IGameMemorySource
{
    public const ulong Root = 0x100000;
    private const ulong PersonsAddress = 0x200000, CitiesAddress = 0x300000, CorpsAddress = 0x400000,
        LogsAddress = 0x700000;
    private const int LogCount = 2001, LogStride = 0x140;
    public static readonly RecorderMemoryLayout Layout = new();
    private readonly Dictionary<ulong, byte[]> _regions = new();

    public static FakeGameMemory CreateBaseline()
    {
        var memory = new FakeGameMemory();
        var layout = Layout;
        memory.PutU64(Root + 0x148, PersonsAddress);
        memory.PutU64(Root + 0xDAA8, CitiesAddress);
        memory.PutU64(Root + 0xDE40, CorpsAddress);

        // 游戏日志数组：CLogData 指针数组 + 连续行（旧版 monitor 读取口径）。
        var logPointers = new byte[LogCount * 8];
        for (int slot = 0; slot < LogCount; slot++)
            BinaryPrimitives.WriteUInt64LittleEndian(logPointers.AsSpan(slot * 8),
                LogsAddress + (ulong)(slot * LogStride));
        memory.Put(Root + 0x795B8, logPointers);
        memory.Put(LogsAddress, new byte[LogCount * LogStride]);

        var corps = new byte[layout.CorpsCount * layout.CorpsStride];
        corps[layout.CorpsStride + 0x10] = 7;   // 军团 1 → 势力 7
        corps[2 * layout.CorpsStride + 0x10] = 9; // 军团 2 → 势力 9（读档边界样本用）
        memory.Put(CorpsAddress, corps);

        var cities = new byte[(layout.CityCount + 1) * layout.CityStride];
        for (int slot = 1; slot <= layout.CityCount; slot++)
        {
            int offset = slot * layout.CityStride;
            BinaryPrimitives.WriteUInt16LittleEndian(cities.AsSpan(offset + 0x4E), (ushort)slot);
            BinaryPrimitives.WriteUInt16LittleEndian(cities.AsSpan(offset + 0x30), 1);
        }
        memory.Put(CitiesAddress, cities);

        var people = new byte[(layout.PersonCount + 1) * layout.PersonStride];
        for (int slot = 1; slot <= 120; slot++)
        {
            int offset = slot * layout.PersonStride;
            BinaryPrimitives.WriteUInt16LittleEndian(people.AsSpan(offset + 0x10), (ushort)(slot + 99));
            people[offset + layout.PersonStatusOffset - 6] = 1; // 军团 ID
            people[offset + layout.PersonStatusOffset] = 4;     // 身份 4
        }
        Encoding.Unicode.GetBytes("张").CopyTo(people.AsSpan(layout.PersonStride + 0x12));
        Encoding.Unicode.GetBytes("辽").CopyTo(people.AsSpan(layout.PersonStride + 0x24));
        memory.Put(PersonsAddress, people);
        return memory;
    }

    public void SetPersonStatus(int slot, int status)
    {
        var data = _regions[PersonsAddress];
        data[slot * Layout.PersonStride + Layout.PersonStatusOffset] = (byte)status;
    }

    public void SetPersonTitle(int slot, int titleId)
    {
        var data = _regions[PersonsAddress];
        data[slot * Layout.PersonStride + Layout.PersonStatusOffset + 1] = (byte)titleId;
    }

    public void SetPersonCorps(int slot, byte corpsId)
    {
        var data = _regions[PersonsAddress];
        data[slot * Layout.PersonStride + Layout.PersonStatusOffset - 6] = corpsId;
    }

    public void SetPersonStatusRange(int firstSlot, int lastSlot, int status)
    {
        for (int slot = firstSlot; slot <= lastSlot; slot++) SetPersonStatus(slot, status);
    }

    public void SetCityCorps(int firstCitySlot, int lastCitySlot, ushort corpsId)
    {
        var data = _regions[CitiesAddress];
        for (int slot = firstCitySlot; slot <= lastCitySlot; slot++)
            BinaryPrimitives.WriteUInt16LittleEndian(
                data.AsSpan(slot * Layout.CityStride + 0x30), corpsId);
    }

    /// <summary>写关隘数组（关隘 ID 52-61，太守/军团字段 +0x30，ID +0x4E）。</summary>
    public void SetGate(int gateId, ushort corpsId)
    {
        var data = new byte[10 * 0xC0];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x4E), (ushort)gateId);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x30), corpsId);
        _regions[CitiesAddress + 0xD410] = data;
    }

    /// <summary>写一条游戏日志行（文本 UTF-16；codes[2] 由 fallback 参数写入 0x12）。</summary>
    public void SetLogText(int slot, string firstText, string secondText, byte fallbackCode)
    {
        Put(LogsAddress, _regions[LogsAddress]);
        var data = _regions[LogsAddress];
        int offset = slot * LogStride;
        data.AsSpan(offset, LogStride).Clear();
        byte[] first = Encoding.Unicode.GetBytes(firstText);
        byte[] second = Encoding.Unicode.GetBytes(secondText);
        first.AsSpan(0, Math.Min(first.Length, 0x82 - 0x14))
            .CopyTo(data.AsSpan(offset + 0x14));
        second.AsSpan(0, Math.Min(second.Length, 0x134 - 0x8A))
            .CopyTo(data.AsSpan(offset + 0x8A));
        data[offset + 0x12] = fallbackCode;
    }

    public void PutU64(ulong address, ulong value)
    {
        var data = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(data, value);
        Put(address, data);
    }

    public void Put(ulong address, byte[] data) => _regions[address] = data;
    public Action? NextSnapshot;

    public byte[] Read(ulong address, int length)
    {
        if (address == Root + 0x148) Interlocked.Exchange(ref NextSnapshot, null)?.Invoke();
        foreach (var (start, data) in _regions)
        {
            if (address >= start && address + (ulong)length <= start + (ulong)data.Length)
                return data.AsSpan((int)(address - start), length).ToArray();
        }
        throw new IOException($"未映射的假内存 0x{address:X}+0x{length:X}");
    }
}

internal sealed class FakeCaptureGameSession(FakeGameMemory memory)
    : ICaptureGameSession, ICaptureDerivationEvidence
{
    public const int FakeProcessId = 4242;
    private static readonly Dictionary<int, string> FakeCityNames = new() { [1] = "洛阳", [52] = "壶关" };
    public IReadOnlyList<ForceRosterRecord> ForceRoster { get; set; } =
        [new(7, "曹操", 0, 100), new(9, "袁绍", 0, 200)];
    public List<SiegeDamageRecord> Damage { get; } = [];
    public IReadOnlyList<CaptureHookRecord> CaptureHooks { get; set; } = [];

    IReadOnlyDictionary<int, string> ICaptureDerivationEvidence.CityNames => FakeCityNames;
    IReadOnlyList<SiegeDamageRecord> ICaptureDerivationEvidence.DamageObservations => Damage;
    IReadOnlyList<ForceRosterRecord> ICaptureDerivationEvidence.ForceRoster => ForceRoster;

    public int ProcessId => FakeProcessId;
    public string ExePath => @"C:\fake\SAN14PK_SC曲海金戈简中版.exe";
    public string ExeSha256 => new('a', 64);
    public string VersionName => "简中曲海（E2E 假源）";
    public bool VersionVerified => true;
    public RecorderMemoryLayout Layout => FakeGameMemory.Layout;
    public ulong RootAddress => FakeGameMemory.Root;
    public IGameMemorySource Memory => memory;
    public bool IsAlive { get; set; } = true;
    public bool Disposed { get; private set; }
    public void Dispose() => Disposed = true;
}

internal sealed class FakeCaptureConnector(FakeCaptureGameSession session) : ICaptureSessionConnector
{
    public bool Available { get; set; }
    public bool Disposed { get; private set; }

    public ICaptureGameSession? TryConnect(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Available ? session : null;
    }

    public void Dispose() => Disposed = true;
}

internal sealed class ScriptedConnector(Exception[] outcomes) : ICaptureSessionConnector
{
    public int Attempts { get; private set; }
    public int Disposals { get; private set; }

    public ICaptureGameSession? TryConnect(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw outcomes[Attempts++];
    }

    public void Dispose() => Disposals++;
}

internal sealed class FaultingCaptureConnector(RecordCaptureException failure) : ICaptureSessionConnector
{
    public ICaptureGameSession? TryConnect(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        throw failure;
    }

    public void Dispose() { }
}

/// <summary>构造最小合法 PE（.text/.data 两节），用于验证 status setter 特征识别与未知版本拒绝。</summary>
internal static class SyntheticPe
{
    public static byte[] Build(int? statusOffset)
    {
        const int peOffset = 0x80, optionalSize = 0xF0;
        const int sectionStart = peOffset + 24 + optionalSize;
        const int textRaw = 0x400, textRva = 0x1000, textRawSize = 0x400;
        const int dataRaw = 0x800, dataRva = 0x3000, dataRawSize = 0x200;
        var data = new byte[0xA00];
        data[0] = (byte)'M';
        data[1] = (byte)'Z';
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x3C, 4), peOffset);
        data[peOffset] = (byte)'P';
        data[peOffset + 1] = (byte)'E';
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(peOffset + 6, 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(peOffset + 20, 2), optionalSize);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(peOffset + 24, 2), 0x20B);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(peOffset + 24 + 24, 8), 0x140000000UL);

        WriteSection(data, sectionStart, ".text", 0x1000, textRva, textRawSize, textRaw);
        WriteSection(data, sectionStart + 40, ".data", 0x1000, dataRva, dataRawSize, dataRaw);

        if (statusOffset is int offset)
        {
            // mov edx,6; mov rcx,rbp; call 状态设置器 特征。
            byte[] prefix = [0xBA, 0x06, 0x00, 0x00, 0x00, 0x48, 0x8B, 0xCD];
            prefix.CopyTo(data.AsSpan(textRaw));
            const int callRva = textRva + 8;
            const int calleeRva = textRva + 0x100;
            int displacement = calleeRva - (callRva + 5);
            data[textRaw + 8] = 0xE8;
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(textRaw + 9, 4), displacement);
            int calleeOffset = textRaw + (calleeRva - textRva);
            byte[] setter = [0x85, 0xD2, 0x79, 0x08, 0xC6, 0x81, 0, 0, 0, 0, 0x00, 0xC3];
            BinaryPrimitives.WriteUInt32LittleEndian(setter.AsSpan(6, 4), (uint)offset);
            setter.CopyTo(data.AsSpan(calleeOffset));
        }
        return data;
    }

    private static void WriteSection(byte[] data, int position, string name, uint virtualSize,
        uint rva, uint rawSize, uint rawPointer)
    {
        Encoding.ASCII.GetBytes(name).CopyTo(data.AsSpan(position));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(position + 8, 4), virtualSize);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(position + 12, 4), rva);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(position + 16, 4), rawSize);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(position + 20, 4), rawPointer);
    }
}
