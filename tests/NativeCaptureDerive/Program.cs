using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using LiKanhaiTools.Native.Records.Capture.Correlators;
using LiKanhaiTools.Native.Records.Engine;

bool synthetic = args is ["--synthetic-only"];
if (args.Length > 0 && !synthetic)
{
    Console.Error.WriteLine("Usage: NativeCaptureDerive [--synthetic-only]");
    return 2;
}

int checks = 0;
void Check(bool okay, string name)
{
    checks++;
    if (!okay) throw new Exception("断言失败：" + name);
}

var at = new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);
var tolerances = new DerivationTolerances();
try
{
    ExecutionContracts.Verify(at, Check);
    // ===== 1. 日志解析（correlate.py LOG_PATTERNS）=====
    var siegeLog = GameLogDeriver.Parse("^05曹操势力军的^02张辽队^00压制了^05洛阳^00");
    Check(siegeLog is { Kind: "siege" } && siegeLog.Groups["city"] == "洛阳" &&
          siegeLog.Groups["leader"] == "张辽" && siegeLog.Groups["force"] == "曹操势力",
        "siege 日志解析（去样式码、城/将/势力分组）");
    Check(GameLogDeriver.Parse("^05A军^00的^02B队^00战死^00") is { Kind: "death_in_battle" },
        "战死日志识别");
    Check(GameLogDeriver.Parse("^02熊旅^00自立为帝，定国号为^05蔡^00。") is
          { Kind: "force_founded" } founding && founding.Groups["country"] == "蔡",
        "定国号日志识别");
    Check(GameLogDeriver.Parse("^05蔡^00的^02逍遥队^00压制了^05洛阳^00") is
          { Kind: "siege" } countrySiege && countrySiege.Groups["force"] == "蔡",
        "国号格式攻城日志识别");
    Check(GameLogDeriver.Parse("^05蔡^00获得了徐州的地利。") is { Kind: "territory" },
        "国号格式地利日志识别");
    Check(GameLogDeriver.Parse("张辽占领洛阳") is null, "未识别文本不派生成事件");
    var countryContext = new DerivationContext
    {
        CampaignId = 9, SessionId = 2, Now = at,
        Entities = [new("city", 1, "洛阳"), new("person", 300, "熊旅"), new("person", 301, "逍遥")],
        Forces = [new(16, "熊旅势力", 0, RulerId: 300, RulerName: "熊旅")],
        GameLogs =
        [
            new(554, 2, at.AddSeconds(-1), 0, "熊旅自称为王。", "", ""),
            new(555, 2, at, 1, "熊旅自立为帝，定国号为蔡。", "", ""),
            new(556, 2, at.AddSeconds(1), 2, "蔡的逍遥队压制了洛阳。", "", "001210"),
        ],
    };
    var countryResult = new GameLogDeriver().Derive(countryContext);
    Check(countryResult.Events.Any(x => x.Kind == DerivedEventKind.ForceTitle &&
          x.ForceId == 16 && x.CountryName == "蔡" && x.TitleName == "皇帝"),
        "国号和皇帝称号写入正确势力");
    Check(countryResult.Events.Any(x => x.Kind == DerivedEventKind.CityOwnerChanged &&
          x.CityId == 1 && x.NewForceId == 16), "本批国号攻城归属正确势力");
    var persistedCountry = countryContext with
    {
        Forces = [new(16, "熊旅势力", 0, RulerId: 300, RulerName: "熊旅",
            CountryName: "蔡")],
    };
    var countryFall = SiegeLogAttribution.Match(
        new CityOwnerEvidence(1, 2, 1, 0, 16, at.AddSeconds(1)), "洛阳",
        [new(556, 2, at.AddSeconds(1), "蔡的逍遥队压制了洛阳。", "001210")],
        EvidenceLookup.ForceIdsByName(persistedCountry),
        EvidenceLookup.PersonIdsByName(persistedCountry));
    Check(countryFall?.ActorId == 301, "超过日志回看窗口仍按持久国号匹配攻城者");
    Check(!new GameLogDeriver().Derive(persistedCountry).Events.Any(x =>
          x.Kind == DerivedEventKind.ForceTitle && x.TitleName == "王"),
        "称帝后旧自称日志不回退称号");
    var entities = new List<EntityNameRecord>
    {
        new("city", 1, "洛阳"), new("city", 52, "壶关"),
        new("person", 100, "张辽"), new("person", 101, "张飞"),
        new("person", 102, "高顺"), new("person", 103, "陈宫"),
        new("person", 200, "管亥"),
    };
    var forces = new List<ForceRecord>
    {
        new(26, "曹操势力", 0), new(29, "袁绍势力", 0), new(30, "吕布势力", 0),
    };

    // ===== 2. 城陷 + 同场关联 + 10 秒去重更新 =====
    var owner = new CityOwnerEvidence(45, 5, 1, 2, 26, at);
    var fallContext = new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Now = at.AddMinutes(1), Tolerances = tolerances,
        Entities = entities, Forces = forces,
        CityOwnerEvents = [owner],
        GameLogs =
        [
            new(70, 5, at.AddSeconds(1), 1, "曹操军的张辽队压制了洛阳。", "", "00121a"),
            new(71, 5, at.AddSeconds(2), 2, "曹操军的张飞队压制了洛阳。", "", "00121a"),
        ],
        PersonForces = [new(100, 26), new(101, 26)],
        UnitObservations =
        [
            new(900, 5, 3, 100, 5, 1, at.AddSeconds(-2)),
            new(901, 5, 4, 101, 5, 1, at.AddSeconds(-1)),
        ],
    };
    var siege = new SiegeCorrelationDeriver().Derive(fallContext);
    var cityFall = siege.Events.Single(x => x.Kind == DerivedEventKind.CityFall);
    Check(cityFall.Action == DerivedAction.Insert && cityFall.ActorId is null &&
          siege.Events.Count(x => x.Kind == DerivedEventKind.BattleParticipant) == 2 &&
          cityFall.Evidence == "city_state_plus_named_suppression_log",
        "多压制日志时 actor 留空、写状态+日志城陷");
    Check(siege.Events.Count(x => x.Kind == DerivedEventKind.BattleParticipant &&
                                  x.Role == "logged_suppressor") == 2, "两名具名压制者入参战表");
    Check(siege.Events.Any(x => x.Kind == DerivedEventKind.BattleUnit && x.PersonId == 100 &&
                                x.Role == "logged_suppressor_unit" && x.UnitSlot == 3 &&
                                x.SourceObservationId == 900), "5 秒内部队观测关联 battle_units");

    var singleOwner = new CityOwnerEvidence(46, 5, 1, 2, 26, at);
    var single = new SiegeCorrelationDeriver().Derive(fallContext with
    {
        CityOwnerEvents = [singleOwner],
        GameLogs = [new(72, 5, at.AddSeconds(1), 1, "曹操军的张辽队压制了洛阳。", "", "00121a")],
    });
    Check(single.Events.Single(x => x.Kind == DerivedEventKind.CityFall).ActorId == 100,
        "唯一具名压制者写 actor");

    var dedupe = new SiegeCorrelationDeriver().Derive(fallContext with
    {
        BattleEvents =
        [
            new(99, 5, "city_fall", 1, 100, null, 2, 26, at.AddSeconds(4),
                "city_state_plus_named_suppression_log", 45),
        ],
    });
    var updated = dedupe.Events.Single(x => x.Kind == DerivedEventKind.CityFall);
    Check(updated.Action == DerivedAction.Update && updated.TargetRowId == 99,
        "10 秒内同城同势力既有 city_fall ���新既有行而不是重复插入");
    var outside = new SiegeCorrelationDeriver().Derive(fallContext with
    {
        BattleEvents =
        [
            new(99, 5, "city_fall", 1, 100, null, 2, 26, at.AddSeconds(-11),
                "city_state_plus_named_suppression_log", 45),
        ],
    });
    Check(outside.Events.Single(x => x.Kind == DerivedEventKind.CityFall).Action == DerivedAction.Insert,
        "超过 10 秒的同类城陷不合并");

    // ===== 3. 90 秒伤害/辅佐窗口 =====
    var damageOwner = new CityOwnerEvidence(47, 5, 1, 2, 26, at);
    var damageContext = fallContext with
    {
        CityOwnerEvents = [damageOwner],
        GameLogs =
        [
            new(73, 5, at.AddSeconds(1), 1, "曹操军的张辽队压制了洛阳。", "", "00121a"),
            new(74, 5, at.AddSeconds(2), 2, "曹操军的张飞队压制了洛阳。", "", "00121a"),
        ],
        DamageObservations =
        [
            new(600, 5, at.AddSeconds(-95), "soldier", 1, 0, 10, "103"),
            new(601, 5, at.AddSeconds(-80), "soldier", 1, 0, 10, "102,200"),
            new(602, 5, at.AddSeconds(1), "durability", 1, 0, 5, "100"),
        ],
        PersonForces = [new(100, 26), new(101, 26), new(102, 26), new(103, 30), new(200, 26)],
    };
    var damaged = new SiegeCorrelationDeriver().Derive(damageContext);
    var assisted = damaged.Events.Where(x => x.Kind == DerivedEventKind.BattleParticipant &&
                                             x.Role == "assisted_siege").Select(x => x.PersonId).ToHashSet();
    Check(assisted.SetEquals([102, 200]),
        "90 秒伤害窗口内同势力攻击部队成为辅佐（-95 秒与异势力被排除）");

    // ===== 4. 抓捕三分类 / 120 秒窗口 / 城陷俘虏 =====
    var prisoner = new PrisonerStatusEvidence(12, 5, 100, 2, 3, at, 4, 6);
    var unknown = new CaptureCorrelationDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Tolerances = tolerances,
        StatusEvents = [prisoner],
        Entities = entities,
    });
    var capture = unknown.Events.Single(x => x.Kind == DerivedEventKind.Capture);
    Check(capture.ActorId is null &&
          capture.Evidence == "person_entered_prisoner_status_captor_unknown",
        "无探针数据时保留未知抓捕者，不猜测");
    Check(unknown.Notes.Any(x => x.Contains("降级：无 capture_hook_observations")),
        "缺探针数据时显式降级说明");

    var hooked = new CaptureCorrelationDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Tolerances = tolerances,
        StatusEvents = [prisoner],
        Entities = entities,
        CaptureHooks = [new(7, 5, 100, 101, 3, at.AddSeconds(1))],
        PersonForces = [new(101, 3)],
    });
    var hookCapture = hooked.Events.Single(x => x.Kind == DerivedEventKind.Capture);
    Check(hookCapture.ActorId == 101 && hookCapture.Evidence == "capture_hook",
        "120 秒内探针记录确定抓捕者");
    Check(hooked.Events.Any(x => x.Kind == DerivedEventKind.CaptureHookLink &&
                                 x.CaptureHookObservationId == 7), "新抓捕写 hook 回链");

    var captive = new CaptureCorrelationDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Tolerances = tolerances,
        StatusEvents = [prisoner],
        Entities = entities,
        CityOwnerEvents = [new(44, 5, 1, 2, 3, at.AddSeconds(2))],
    });
    var siegeCaptive = captive.Events.Single(x => x.Kind == DerivedEventKind.SiegeCapture);
    Check(siegeCaptive.OwnerEventId == 44 && siegeCaptive.CityId == 1 &&
          siegeCaptive.PersonId == 100 && siegeCaptive.FallTime == at.AddSeconds(2) &&
          !captive.Events.Any(x => x.Kind == DerivedEventKind.Capture),
        "城陷 3 秒内同旧势力俘虏写 siege_captures 而不是抓捕战绩");

    var delayedFall = new CaptureCorrelationDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Tolerances = tolerances,
        CityOwnerEvents = [new(44, 5, 1, 2, 3, at.AddSeconds(0.06))],
        BattleEvents =
        [
            new(80, 5, "city_fall", 1, 101, null, 2, 3, at.AddSeconds(0.06),
                "city_state_plus_named_suppression_log", 44),
            new(81, 5, "capture", null, 101, 100, 2, 2, at,
                "capture_resolution_hook_plus_prisoner_state", 12),
        ],
        PersonForces = [new(101, 3)],
    });
    Check(delayedFall.Events.Single(x => x.Kind == DerivedEventKind.SiegeCapture).TargetRowId == 81 &&
          !delayedFall.Events.Any(x => x.Kind == DerivedEventKind.Capture),
        "城陷晚于抓捕入库时将同场抓捕改归攻城");

    var duplicate = new CaptureCorrelationDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Tolerances = tolerances,
        StatusEvents = [prisoner],
        Entities = entities,
        BattleEvents =
        [
            new(50, 5, "capture", null, null, 100, 2, 3, at.AddSeconds(10),
                "person_entered_prisoner_status_captor_unknown", 11),
        ],
    });
    Check(!duplicate.Events.Any(x => x.Kind == DerivedEventKind.Capture) &&
          duplicate.Notes.Any(x => x.Contains("120 秒重复抑制 1")),
        "120 秒内同一武将重复进入俘虏状态被抑制");

    var backlink = new CaptureCorrelationDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Tolerances = tolerances,
        StatusEvents = [],
        Entities = entities,
        CaptureHooks = [new(8, 5, 100, 200, 26, at.AddSeconds(30))],
        BattleEvents =
        [
            new(51, 5, "capture", null, null, 100, 2, 3, at.AddSeconds(29),
                "person_entered_prisoner_status_captor_unknown"),
        ],
    });
    Check(backlink.Events.Any(x => x.Kind == DerivedEventKind.Capture &&
                                   x.Action == DerivedAction.Update && x.TargetRowId == 51 && x.ActorId == 200),
        "历史未识别抓捕按 120 秒窗口补链");

    // ===== 5. 关隘归属/耐久/势力补充 =====
    var gateContext = new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Now = at, Tolerances = tolerances,
        Entities = entities, Forces = [new(26, "曹操势力", 0), new(30, "吕布势力", 0), new(31, "袁术势力", 0)],
        PersonRoster = [new(200, 26, 4, 1), new(100, 26, 4, 0), new(102, 30, 4, 0)],
        PersonForces = [new(200, 26), new(100, 26), new(102, 31)],
        PreviousCitySnapshots = [new(52, 30, 102, 1000, 500)],
        CitySnapshots = [new(52, 30, 102, 950, 480)],
        DamageObservations =
        [
            new(800, 5, at.AddSeconds(-2), "unit", 0, 200, 12, null, null, 52),
            new(801, 5, at.AddSeconds(-2), "unit", 0, 102, 12, null, null, 52),
            new(802, 5, at.AddSeconds(-20), "unit", 0, 100, 12, null, null, 52),
            new(900, 5, at.AddSeconds(-1), "unit", 0, 200, 7, null, null, null),
        ],
        GateHits = [new(200, 7, 53, at)],
        ForceRoster =
        [
            new(26, "曹操", 0, 100), new(30, "吕布", 0, 102),
        ],
    };
    var gate = new GateRosterDeriver().Derive(gateContext);
    var durability = gate.Events.Where(x => x.Kind == DerivedEventKind.SiegeDamageObservation &&
                                            x.DamageKind == "durability").ToList();
    Check(durability.Count == 1 && durability[0].CityId == 52 && durability[0].Damage == 50 &&
          durability[0].AttackerIds == "200",
        "耐久伤害按关隘归属势力过滤攻击部队（同势力 102 与 20 秒前 100 被排除）");
    Check(gate.Events.Any(x => x.Kind == DerivedEventKind.SiegeDamageObservation &&
                               x.DamageKind == "soldier" && x.Damage == 20),
        "关隘兵力下降 1..3000 记为关隘伤害");
    var sourceFill = gate.Events.Single(x => x.Kind == DerivedEventKind.SiegeDamageObservation &&
                                             x.Action == DerivedAction.Update);
    Check(sourceFill.TargetRowId == 900 && sourceFill.CityId == 53,
        "环形缓冲关隘命中补写部队伤害来源 attacker_city_id");
    Check(gate.Events.Any(x => x.Kind == DerivedEventKind.CityCurrentForce && x.CityId == 52),
        "城市/关隘当前归属写 city_current_force");
    var cityChange = new GateRosterDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Now = at,
        PreviousCitySnapshots = [new(1, 26), new(2, 26)],
        CitySnapshots = [new(1, 30), new(2, 0)],
    });
    Check(cityChange.Events.Count(x => x.Kind == DerivedEventKind.CityOwnerChanged) == 2 &&
          cityChange.Events.Any(x => x.Kind == DerivedEventKind.CityOwnerChanged &&
                                     x.CityId == 1 && x.OldForceId == 26 &&
                                     x.NewForceId == 30 && x.Certainty == "state_only") &&
          cityChange.Events.Any(x => x.Kind == DerivedEventKind.CityCurrentForce &&
                                     x.CityId == 2 && x.NewForceId == 0),
        "无日志的城池易主仍记录历史，归属清零不会保留旧势力");
    var loggedCityChange = new GateRosterDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Now = at,
        PreviousCitySnapshots = [new(1, 26)], CitySnapshots = [new(1, 30)],
        CityOwnerEvents = [new(123, 5, 1, 26, 30, at)],
    });
    Check(!loggedCityChange.Events.Any(x => x.Kind == DerivedEventKind.CityOwnerChanged),
        "同一次城池易主已有日志事件时不重复记快照事件");
    var rulerPeople = RosterSnapshotBuilder.BuildPeople(
        new Dictionary<int, PersonSnapshot> { [100] = new(26, 4), [101] = new(26, 4) },
        new Dictionary<int, int>(), [new(30, "新君主", 0, 100)]);
    Check(rulerPeople.Single(x => x.PersonId == 100).ForceId == 30 &&
          rulerPeople.Single(x => x.PersonId == 101).ForceId == 26,
        "君主所属势力优先使用当前势力数组，其他武将仍使用军团势力");
    Check(gate.Events.Any(x => x.Kind == DerivedEventKind.ForceRoster && x.ForceId == 26 &&
                               x.ForceName == "曹操势力" && x.Destroyed == false),
        "势力名/君主写入 forces");
    Check(gate.Events.Any(x => x.Kind == DerivedEventKind.ForceRoster && x.ForceId == 31 &&
                               x.Destroyed == true), "势力数组缺失的势力标记灭亡");
    Check(gate.Events.Any(x => x.Kind == DerivedEventKind.PersonForceChanged &&
                               x.PersonId == 102 && x.OldForceId == 31 && x.NewForceId == 30),
        "武将势力变化写 person_force_changed");
    Check(gate.Events.Any(x => x.Kind == DerivedEventKind.PersonStatus && x.PersonId == 200 &&
                               x.TitleName == "丞相"), "官职名按 TITLE_NAMES 落库");
    Check(GateRosterDeriver.TitleNames.Count == 256 && GateRosterDeriver.GateName(61) == "绵竹关",
        "TITLE_NAMES 与关隘名表长度/内容对齐");

    var degraded = new GateRosterDeriver().Derive(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Now = at, Tolerances = tolerances,
    });
    Check(degraded.Warnings.Count == 0 && degraded.Notes.Count >= 3 &&
          degraded.Notes.Any(x => x.Contains("降级")), "无快照/名册/势力数据时降级说明而不抛异常");

    var pipeline = CaptureDerivationPipeline.Default.Run(new DerivationContext
    {
        CampaignId = 2, SessionId = 5, Now = at, Tolerances = tolerances,
        CityOwnerEvents = [owner],
        GameLogs = [new(70, 5, at.AddSeconds(1), 1, "曹操军的张辽队压制了洛阳。", "", "00121a")],
        Entities = entities,
        Forces = forces,
    });
    Check(pipeline.Warnings.Count == 0 && pipeline.Events.Any(x => x.Kind == DerivedEventKind.CityFall),
        "ICaptureDerivationPipeline 串联四个派生器");

    // ===== 6. 旧库只读样本回放（显式指定离线副本）=====
    if (!synthetic) CheckHistoricalReplay();

    void CheckHistoricalReplay()
    {
        string oldDb = Environment.GetEnvironmentVariable("KANHAI_OLD_DB")
            ?? throw new InvalidOperationException("请用 KANHAI_OLD_DB 指定旧库离线测试副本。");
        Check(File.Exists(oldDb), "旧库只读样本存在：" + oldDb);
        var oldEntities = Query(oldDb,
                "SELECT kind,entity_id,name FROM entities WHERE campaign_id=1")
            .Select(r => new EntityNameRecord(Text(r[0])!, Int(r[1]), Text(r[2]) ?? "")).ToList();
        var oldForces = Query(oldDb,
                "SELECT force_id,name,color FROM forces WHERE campaign_id=1")
            .Select(r => new ForceRecord(Int(r[0]), Text(r[1]) ?? "", Int(r[2]))).ToList();
        var oldLogs = Query(oldDb,
                "SELECT id,session_id,observed_at,slot,first_text,second_text,codes_hex FROM game_logs " +
                "WHERE campaign_id=1 ORDER BY id")
            .Select(r => new GameLogEvidence(Long(r[0]), Long(r[1]), Moment(r[2]), Int(r[3]),
                Text(r[4]) ?? "", Text(r[5]) ?? "", Text(r[6]) ?? "")).ToList();
        var oldOwners = Query(oldDb,
                "SELECT id,session_id,observed_at,city_id,old_force_id,new_force_id FROM events " +
                "WHERE campaign_id=1 AND kind='city_owner_changed' ORDER BY id")
            .Select(r => new CityOwnerEvidence(Long(r[0]), Long(r[1]), Int(r[3]), NullInt(r[4]),
                NullInt(r[5]), Moment(r[2]))).ToList();
        var oldBattles = Query(oldDb,
                "SELECT id,session_id,observed_at,kind,city_id,actor_id,target_id,old_force_id,new_force_id," +
                "evidence,source_state_event_id FROM battle_events ORDER BY id")
            .Select(r => new BattleEventRecord(Long(r[0]), Long(r[1]), Text(r[3])!, NullInt(r[4]),
                NullInt(r[5]), NullInt(r[6]), NullInt(r[7]), NullInt(r[8]), Moment(r[2]),
                Text(r[9]) ?? "", LongNullable(r[10]))).ToList();
        var oldStatuses = Query(oldDb,
                "SELECT id,session_id,observed_at,person_id,old_force_id,new_force_id,old_status,new_status " +
                "FROM events WHERE campaign_id=1 AND kind='person_status_changed' " +
                "AND old_status<>6 AND new_status=6 ORDER BY id")
            .Select(r => new PrisonerStatusEvidence(Long(r[0]), Long(r[1]), Int(r[3]), NullInt(r[4]),
                NullInt(r[5]), Moment(r[2]), Int(r[6]), Int(r[7]))).ToList();
        var oldDamage = Query(oldDb,
                "SELECT id,session_id,observed_at,kind,city_id,leader_id,damage,attacker_ids,attacker_id," +
                "attacker_city_id FROM siege_damage_observations WHERE campaign_id=1")
            .Select(r => new SiegeDamageRecord(Long(r[0]), Long(r[1]), Moment(r[2]), Text(r[3]) ?? "",
                Int(r[4]), Int(r[5]), Int(r[6]), Text(r[7]), NullInt(r[8]), NullInt(r[9]))).ToList();
        Check(oldOwners.Count == 5 && oldLogs.Count > 100 && oldBattles.Count(x => x.Kind == "city_fall") == 5,
            "旧库样本规模（5 次城陷 / 126 条日志）");

        var oldContext = new DerivationContext
        {
            CampaignId = 1, SessionId = 1, Now = at, Tolerances = tolerances,
            Entities = oldEntities, Forces = oldForces, GameLogs = oldLogs,
            CityOwnerEvents = oldOwners, BattleEvents = oldBattles,
            StatusEvents = oldStatuses, DamageObservations = oldDamage,
        };
        // 旧库伤害记录回放：城市 35 城陷时 actor=161（旧库既有 city_fall 行 3），
        // 辅佐应取“最近 5 条攻城伤害记录中与 actor 同记录”的其它攻击部队。
        var fallOwner35 = oldOwners.Single(x => x.EventId == 780);
        var assistDecision = new SiegeFallDecision(780, 35, 161, new Dictionary<int, long> { [161] = 30 });
        var assistPlan = SiegeCorrelationDeriver.PlanAssist(oldContext, fallOwner35, assistDecision,
            new HashSet<int> { 161 });
        Check(assistPlan.Leaders.ToHashSet().SetEquals([526, 771, 3018, 3049]),
            "旧库回放：城市 35 辅佐取最近 5 条伤害记录中与 actor 同记录的攻击部队");
        Check(oldContext.DamageObservations.Count(x => x.CityId == 35) > 50,
            "旧库回放：城市 35 伤害记录规模可用于窗口验证");
        var oldCapture = new CaptureCorrelationDeriver().Derive(oldContext);
        var siegeCaptures = oldCapture.Events.Where(x => x.Kind == DerivedEventKind.SiegeCapture).ToList();
        Check(siegeCaptures.Count == 5 && siegeCaptures.All(x => x.OwnerEventId == 2145 && x.CityId == 23),
            "旧库回放：城市 23 城陷的 5 名同旧势力俘虏写 siege_captures");
        Check(!oldCapture.Events.Any(x => x.Kind == DerivedEventKind.Capture) &&
              oldCapture.Notes.Any(x => x.Contains("120 秒重复抑制 17")),
            "旧库回放：既有 17 条抓捕在 120 秒窗口内被抑制，不重复插入");
        var oldGate = new GateRosterDeriver().Derive(oldContext);
        Check(oldGate.Warnings.Count == 0 && oldGate.Notes.Any(x => x.Contains("降级")),
            "旧库缺少 person_forces/person_status 等表时降级而不抛异常");
    }

    // ===== 7. 工作区 obj 下的临时库：把派生出的城陷写成 records.py schema =====
    using var workspace = synthetic ? new RecordFixtureDirectory("record-derivation") : null;
    string tempDir = workspace?.Root ?? Environment.GetEnvironmentVariable("KANHAI_DERIVE_TMP")
        ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "obj"));
    Directory.CreateDirectory(tempDir);
    string dbFile = Path.Combine(tempDir, synthetic
        ? "synthetic.sqlite3" : "native-capture-derive-test.sqlite3");
    if (!synthetic && File.Exists(dbFile)) File.Delete(dbFile);
    Check(SqlExec(dbFile, "CREATE TABLE battle_events(id INTEGER PRIMARY KEY,campaign_id INTEGER,"
        + "session_id INTEGER,observed_at TEXT,kind TEXT,city_id INTEGER,target_id INTEGER,actor_id INTEGER,"
        + "old_force_id INTEGER,new_force_id INTEGER,evidence TEXT,source_state_event_id INTEGER UNIQUE);"
        + "CREATE TABLE battle_participants(battle_event_id INTEGER,person_id INTEGER,role TEXT,"
        + "source_log_id INTEGER,PRIMARY KEY(battle_event_id,person_id,role));"), "创建 obj 临时库 schema");
    var tmpOwner = new CityOwnerEvidence(45, 5, 1, 2, 26, at);
    var tmpLogs = new List<SiegeLogEvidence>
    {
        new(70, 5, at.AddSeconds(1), "曹操军的张辽队压制了洛阳。", "00121a"),
    };
    var tmpDecision = SiegeCorrelationDeriver.MatchFall(tmpOwner, "洛阳", tmpLogs,
        EvidenceLookup.ForceIdsByName(new DerivationContext { Forces = forces }),
        EvidenceLookup.PersonIdsByName(new DerivationContext { Entities = entities }),
        TimeSpan.FromSeconds(3));
    Check(tmpDecision is not null && tmpDecision.ActorId == 100, "城陷决策可由 OfflineEventWriter 承接");
    var writer = new OfflineEventWriter(dbFile);
    Check(writer.WriteCityFall(2, tmpOwner, tmpDecision!), "落库新派生城陷");
    Check(Query(dbFile, "SELECT COUNT(*) FROM battle_events WHERE kind='city_fall' AND actor_id=100")[0][0] is long n1 && n1 == 1,
        "临时库中城陷 actor 落库正确");
    Check(Query(dbFile, "SELECT COUNT(*) FROM battle_participants WHERE role='logged_suppressor'")[0][0] is long n2 && n2 >= 1,
        "临时库中具名压制者落库正确");
    if (synthetic)
    {
        Console.WriteLine($"PASS synthetic-only {checks} assertions; historical replay pending");
        return 0;
    }
    Console.WriteLine("PASS: 日志派生/城陷 10 秒去重/90 秒辅佐/120 秒抓捕/关隘补充/旧库回放/临时库落库 全部通过");
    return 0;
}
catch (Exception error)
{
    Console.WriteLine("FAIL: " + error.Message);
    Console.WriteLine(error.StackTrace);
    return 1;
}

// —— 测试辅助 ——

static long Long(object? value) => Convert.ToInt64(value, CultureInfo.InvariantCulture);
static long? LongNullable(object? value) => value is null or DBNull ? null : Long(value);
static int Int(object? value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);
static int? NullInt(object? value) => value is null or DBNull ? null : Int(value);
static string? Text(object? value) => value as string ?? value?.ToString();
static DateTimeOffset Moment(object? value) =>
    DateTimeOffset.Parse(Text(value) ?? throw new Exception("时间列为空"), CultureInfo.InvariantCulture,
        DateTimeStyles.RoundtripKind);

List<object?[]> Query(string path, string sql)
{
    var rows = new List<object?[]>();
    int flags = 0x00000001; // SQLITE_OPEN_READONLY
    Check(sqlite3_open_v2(Utf8(path), out IntPtr db, flags, IntPtr.Zero) == 0, "打开只读库 " + path);
    try
    {
        Check(sqlite3_prepare_v2(db, Utf8(sql), -1, out IntPtr statement, IntPtr.Zero) == 0, "prepare: " + sql);
        try
        {
            while (true)
            {
                int code = sqlite3_step(statement);
                if (code == 101) break;
                Check(code == 100, "step: " + sql);
                int count = sqlite3_column_count(statement);
                var row = new object?[count];
                for (int index = 0; index < count; index++)
                {
                    row[index] = sqlite3_column_type(statement, index) switch
                    {
                        1 => sqlite3_column_int64(statement, index),
                        2 => sqlite3_column_double(statement, index),
                        3 => ColumnText(statement, index),
                        _ => null,
                    };
                }
                rows.Add(row);
            }
        }
        finally { sqlite3_finalize(statement); }
    }
    finally { sqlite3_close(db); }
    return rows;
}

static string? ColumnText(IntPtr statement, int index)
{
    int bytes = sqlite3_column_bytes(statement, index);
    IntPtr pointer = sqlite3_column_text(statement, index);
    if (pointer == IntPtr.Zero) return null;
    var buffer = new byte[bytes];
    Marshal.Copy(pointer, buffer, 0, bytes);
    return Encoding.UTF8.GetString(buffer);
}

bool SqlExec(string path, string sql)
{
    Check(sqlite3_open_v2(Utf8(path), out IntPtr db, 0x00000006, IntPtr.Zero) == 0, "创建临时库 " + path);
    try
    {
        return sqlite3_exec(db, Utf8(sql), IntPtr.Zero, IntPtr.Zero, out IntPtr error) == 0;
    }
    finally { sqlite3_close(db); }
}

static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_close(IntPtr db);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr arg, out IntPtr error);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_step(IntPtr statement);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_finalize(IntPtr statement);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_column_count(IntPtr statement);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_column_type(IntPtr statement, int index);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern long sqlite3_column_int64(IntPtr statement, int index);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern double sqlite3_column_double(IntPtr statement, int index);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern IntPtr sqlite3_column_text(IntPtr statement, int index);
[DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)]
static extern int sqlite3_column_bytes(IntPtr statement, int index);

