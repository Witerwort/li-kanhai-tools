using LiKanhaiTools.Native.Records.Capture.Correlators;

internal static class ExecutionContracts
{
    public static void Verify(DateTimeOffset at, Action<bool, string> check)
    {
        var instant = new DerivationContext
        {
            CampaignId = 9, SessionId = 5, Now = at,
            Entities = [new("person", 100, "刘备"), new("person", 101, "张辽")],
            Forces = [new(2, "刘备势力", 1, 100, "刘备"), new(3, "曹操势力", 2, 102, "曹操")],
            PersonForces = [new(100, 2), new(101, 3)],
            StatusEvents = [new(12, 5, 100, 2, null, at, 1, 9)],
            GameLogs = [new(77, 5, at, 1, "刘备在洛阳遭到处决而死亡。", "刘备被^05曹操军^00处决。", "")],
            CaptureHooks = [new(7, 5, 100, 101, 3, at)],
        };
        var result = CaptureDerivationPipeline.Default.Run(instant);
        check(result.Events.Count(x => x.Kind == DerivedEventKind.Death && x.PersonId == 100) == 1,
            "君主当场处决只产生一次死亡");
        check(result.Events.Count(x => x.Kind == DerivedEventKind.Capture && x.ActorId == 101 && x.TargetId == 100) == 1,
            "同帧处决跳过俘虏状态时，独立的唯一抓捕证据仍应记张辽抓获刘备一次");
        var capture = result.Events.Single(x => x.Kind == DerivedEventKind.Capture);
        var death = result.Events.Single(x => x.Kind == DerivedEventKind.Death);
        check(capture.Evidence?.Contains(";ruler") == true && capture.Evidence.Contains(";executed"),
            "保留抓获时的君主身份和处决结局");
        check(death.ActorId is null && death.NewForceId == 3, "处决势力独立记录，抓捕主将不计击杀");
        check(result.Events.Count(x => x.Kind == DerivedEventKind.CaptureHookLink && x.CaptureHookObservationId == 7) == 1,
            "同帧抓捕必须回链探针");

        var hook = instant.CaptureHooks.Single();
        var log = instant.GameLogs.Single();
        var status = instant.StatusEvents.Single();
        static DerivedEvent[] Captures(DerivationContext input) =>
            new CaptureCorrelationDeriver().Derive(input).Events.Where(x => x.Kind == DerivedEventKind.Capture).ToArray();
        void Reject(DerivationContext input, string reason) =>
            check(!Captures(input).Any(x => x.ActorId is not null), reason);
        Reject(instant with { CaptureHooks = [] }, "仅处决日志不生成抓捕者");
        Reject(instant with { CaptureHooks = [hook with { SessionId = 6 }] }, "相邻会话不能归因");
        Reject(instant with { GameLogs = [log with { SessionId = 6 }] }, "不能借相邻会话处决日志认定抓捕");
        Reject(instant with { CaptureHooks = [hook with { VictimId = 110 }] }, "不同被俘者不能归因");
        Reject(instant with { CaptureHooks = [hook with { LinkedBattleEventId = 40 }] }, "已回链探针不能再次使用");
        Reject(instant with { CaptureHooks = [hook with { ObservedAt = at.AddMinutes(-5) }] }, "窗口外探针不能归因");
        Reject(instant with { CaptureHooks = [hook, hook with { Id = 9, UnitLeaderId = 120 }] }, "多人候选不按行序猜测");
        Reject(instant with { GameLogs = [] }, "死亡和探针缺少处决证据");
        var illness = instant with { GameLogs = [log with { FirstText = "刘备病死。", SecondText = "" }] };
        Reject(illness, "病死不能补记抓捕");
        var plain = new GameLogDeriver().Derive(illness with { StatusEvents = [] });
        check(plain.Events.Single(x => x.Kind == DerivedEventKind.Death).Evidence?.Contains("executed") == false,
            "纯日志病死不得标作处决");
        var delayed = instant with
        {
            Now = at.AddSeconds(2),
            CaptureHooks = [hook with { ObservedAt = at.AddSeconds(1) }],
            BattleEvents = [new(501, 5, "death", null, null, 100, 2, 3, at, "executed", 12)]
        };
        check(Captures(delayed) is [{ ActorId: 101, TargetId: 100 }], "处决后迟到的唯一抓捕观测可补链");
        var known = new BattleEventRecord(502, 5, "capture", null, 101, 100, 2, 3, at, "capture_hook", 14);
        check(Captures(instant with { BattleEvents = [known] }).Length == 0, "已有抓捕不再补记");
        var city = instant with { CityOwnerEvents = [new(82, 5, 20, 2, 3, at)] };
        Reject(city, "城陷同势力俘虏不得算作个人抓捕");
        var natural = instant with { StatusEvents = [new(14, 5, 100, 2, 3, at, 1, 6), status] };
        check(Captures(natural) is [{ ActorId: 101 }], "采到中间俘虏状态时仍只记一次");
        var ordinary = instant with
        {
            StatusEvents = [new(14, 5, 100, 2, 3, at, 4, 6)],
            Forces = [new(2, "刘备势力", 1, 125, "刘禅")],
            GameLogs = []
        };
        check(Captures(ordinary).Single().Evidence?.Contains(";ruler") == false, "普通武将被俘不得算擒王");
        check(Captures(ordinary with { CaptureHooks = [] }) is [{ ActorId: null, TargetId: 100 }],
            "无探针时保留未知抓手的被俘记录");
        var firstUnknown = new BattleEventRecord(600, 5, "capture", null, null, 100, 2, 3,
            at.AddSeconds(-65), "person_entered_prisoner_status_captor_unknown", 711);
        var secondUnknown = firstUnknown with { Id = 601, ObservedAt = at.AddSeconds(65), SourceStateEventId = 712 };
        var ambiguous = new CaptureCorrelationDeriver().Derive(instant with
        {
            StatusEvents = [], GameLogs = [], BattleEvents = [firstUnknown, secondUnknown],
            Now = at.AddSeconds(66)
        });
        check(!ambiguous.Events.Any(x => x.Kind is DerivedEventKind.Capture or DerivedEventKind.CaptureHookLink),
            "同一探针能解释两条未知抓捕时均不补人、不回链");
        VerifyLastCity(instant, check);
    }

    private static void VerifyLastCity(DerivationContext seed, Action<bool, string> check)
    {
        var last = new BattleEventRecord(53, 5, "city_fall", 22, 101, null, 2, 3, seed.Now, "siege_log");
        var news = new GameLogEvidence(81, 5, seed.Now, 3, "刘备军灭亡了。", "", "");
        var complete = seed with
        {
            GameLogs = [news, news with { Id = 82 }],
            BattleEvents = [last],
            CitySnapshots = Enumerable.Range(1, 46).Select(id => new CitySnapshotRecord(id, 3)).ToArray()
        };
        static DerivedEvent[] Falls(DerivationContext context) => new SiegeCorrelationDeriver()
            .Derive(context).Events.Where(x => x.Kind == DerivedEventKind.ForceFall).ToArray();
        check(Falls(complete) is [{ ActorId: 101, OldForceId: 2, NewForceId: 3, CityId: 22 }],
            "确认最后一城和灭亡日志，重复消息只计一次");
        check(Falls(complete with { GameLogs = [] }).Length == 0, "无灭亡消息不授予灭国");
        check(Falls(complete with { GameLogs = [news with { SessionId = 6 }] }).Length == 0, "不同会话不得拼接灭国");
        check(Falls(complete with { CitySnapshots = complete.CitySnapshots.Skip(1).ToArray() }).Length == 0,
            "不完整城池快照不授予灭国");
        check(Falls(complete with { CitySnapshots = [new(1, 2), ..complete.CitySnapshots.Skip(1)] }).Length == 0,
            "敌方仍有城池不授予灭国");
        check(Falls(complete with { BattleEvents = [last with { CityId = 52 }] }).Length == 0, "仅失关隘不授予灭国");
        check(Falls(complete with { BattleEvents = [last, last with { Id = 54, ActorId = 120, CityId = 26 }] }).Length == 0,
            "末城归属不唯一时不推测灭国武将");
        check(Falls(complete with { BattleEvents = [last, last with { Id = 54, Kind = "force_fall", Evidence = "last_city:53" }] })
            .Length == 0, "已落库的灭国战绩不得重复补记");
        var earlier = last with { ObservedAt = seed.Now.AddSeconds(-2), SourceStateEventId = 91 };
        var final = last with { Id = 54, CityId = 26, ActorId = 120, SourceStateEventId = 92 };
        var pending = complete with
        {
            Entities = [..seed.Entities, new("city", 26, "洛阳"), new("person", 120, "徐晃")],
            BattleEvents = [earlier],
            CityOwnerEvents = [new(91, 5, 22, 2, 3, earlier.ObservedAt), new(92, 5, 26, 2, 3, seed.Now)],
            GameLogs = [news, new(83, 5, seed.Now, 1, "曹操军的徐晃队压制了洛阳。", "", "00121a")]
        };
        var first = new SiegeCorrelationDeriver().Derive(pending);
        check(first.Events.Any(x => x.Kind == DerivedEventKind.CityFall && x.ActorId == 120),
            "两城连失，末城确有具名压制且正待写入");
        var awards = first.Events.Where(x => x.Kind == DerivedEventKind.ForceFall).ToArray();
        check(awards.Length == 0 || awards is [{ ActorId: 120, CityId: 26 }],
            "末城待入库时不得提前把灭国给倒数第二城的张辽");
        var committed = pending with { BattleEvents = [earlier, final] };
        check(Falls(committed) is [{ ActorId: 120, CityId: 26 }], "两城连失只给最后一城的徐晃");
        var awarded = final with { Id = 55, Kind = "force_fall", Evidence = Falls(committed).Single().Evidence! };
        check(Falls(committed with { BattleEvents = [earlier, final, awarded] }).Length == 0, "重放两城连失不重复灭国");
        var unknown = pending with { GameLogs = [news] };
        check(Falls(unknown).Length == 0 && Falls(unknown with
            { BattleEvents = [earlier, final with { ActorId = null }] }).Length == 0,
            "末城没有记名压制者时不把灭国移给前一城武将");
    }
}
