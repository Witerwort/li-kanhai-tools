using System.Buffers.Binary;
using LiKanhaiTools.Native.Records.Capture;
using LiKanhaiTools.Native.Records.Capture.Probes;

internal static class UnitBattleContracts
{
    public static void Verify(string root, Action<bool, string> check)
    {
        const string line = """
            {"event_type":"unit_defeat","pid":123,"observed_at":"2026-12-20T10:00:01Z","victim_id":200,"victim_slot":43,"actor_id":100}
            """;
        check(ProbeEventParser.Parse(line, 123, 0) is DefeatProbeEvent { VictimId: 200, VictimSlot: 43, ActorId: 100 },
            "成功的部队结算读取攻守双方");
        check(ProbeEventParser.Parse(line.Replace("unit_defeat", "unverified_defeat"), 123, 0) is null,
            "未确认的结算不生成记录");
        foreach (string invalid in new[] { line.Replace("43", "501"), line.Replace("100", "200"), line.Replace("123", "135") })
        {
            try { ProbeEventParser.Parse(invalid, 123, 0); }
            catch (InvalidDataException) { check(true, "拒绝越界、自己击破自己及跨进程记录"); continue; }
            throw new Exception("接受了无效击破事件 " + invalid);
        }
        check(UnitDefeatEvidence.IsUnit(27, 43, 1), "[27,43,40,27,56] 成功击破部队");
        check(!UnitDefeatEvidence.IsUnit(5, 38, 1), "[5,38,1,27,31] 城市目标成功也不计击破");
        check(!UnitDefeatEvidence.IsUnit(27, 43, 0) && !UnitDefeatEvidence.IsUnit(27, 43, 2) &&
            !UnitDefeatEvidence.IsUnit(27, -1, 1) && !UnitDefeatEvidence.IsUnit(27, 501, 1) &&
            !UnitDefeatEvidence.IsUnit(1, 43, 1), "失败、无效槽位及其他目标排除");

        var path = Path.Combine(root, "unit-battle.sqlite3");
        using var store = new RecordDatabase(path);
        var campaign = store.EnsureCampaign("围攻");
        var session = store.StartSession(campaign, 1234, new string('a', 64));
        using var db = new SqliteConnection(path);
        db.Exec($"""
            INSERT INTO person_forces(campaign_id,person_id,force_id,updated_at)
            VALUES({campaign},100,2,'t'),({campaign},101,2,'t'),({campaign},102,4,'t'),
                  ({campaign},200,3,'t'),({campaign},201,3,'t'),({campaign},103,2,'t');
            """);
        long Count(string predicate) => db.ScalarLong("SELECT COUNT(*) FROM battle_events WHERE " + predicate);
        var at = new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.Zero);
        var writer = new CaptureObservationWriter(campaign, session, path);
        var baseline = CaptureEvidenceFrame.Empty(at) with
        {
            UnitsValid = true, DamageValid = true, DefeatEnabled = true,
            RawUnits = [Unit(1, 100), Unit(2, 101), Unit(3, 102), Unit(4, 103)]
        };
        writer.WriteFrame(baseline);
        check(Count("kind='sortie'") == 0, "首帧已有部队不算刚刚出征");
        check(db.ScalarLong("SELECT COUNT(*) FROM events WHERE kind IN ('coverage_defeat','coverage_sortie')") == 2,
            "观测覆盖单独留痕");
        long AssistCoverage() => db.ScalarLong("SELECT COUNT(*) FROM events WHERE kind='coverage_assist'");
        check(AssistCoverage() == 0, "空伤害环可读不能证明助攻采集已生效");
        for (int generation = 0; generation <= 1; generation++)
        {
            var empty = baseline with { DamageGeneration = generation };
            writer.WriteFrame(empty);
            var first = empty with { RawDamageEvents = [new(0, "soldier", 5, 0, 31, 101, null, 0)] };
            writer.WriteFrame(first);
            writer.WriteFrame(empty);
            writer.WriteFrame(first);
            check(db.ScalarLong("SELECT COUNT(*) FROM siege_damage_observations WHERE damage=31") == generation + 1,
                "空环首次命中从零开始，代际变化后可再命中，重放仍只计一次");
        }
        baseline = baseline with { DamageGeneration = 1 };
        writer.WriteFrame(baseline with
        {
            ObservedAt = at.AddMilliseconds(250),
            RawDamageEvents = [new(1, "soldier", 5, 0, 25, 101, null, 0)]
        });
        check(AssistCoverage() == 0, "仅城市损兵不能证明助攻采集已生效");
        writer.WriteFrame(baseline with
        {
            ObservedAt = at.AddMilliseconds(500),
            RawDamageEvents = [new(2, "unit", 0, 100, 25, null, 5, 0)]
        });
        check(AssistCoverage() == 0, "城防伤害没有可识别出手武将，不能证明助攻采集");
        var join = baseline with { ObservedAt = at.AddSeconds(1), RawUnits = [..baseline.RawUnits, Unit(43, 200)] };
        writer.WriteFrame(join);
        writer.WriteFrame(join);
        check(Count("kind='sortie' AND actor_id=200") == 1, "重复观测出征只计一次");
        writer.WriteFrame(CaptureEvidenceFrame.Empty(at.AddSeconds(2)));
        check(Count("kind IN ('unit_defeat','sortie_end')") == 0, "无效帧不计结束");
        var hit = join with
        {
            ObservedAt = at.AddSeconds(3),
            RawDamageEvents = [Hit(3, 101), Hit(4, 101), Hit(5, 102), Hit(6, 100)]
        };
        writer.WriteFrame(hit);
        check(AssistCoverage() == 1, "可识别双方的部队伤害证明同会话助攻采集生效一次");
        check(Count("kind='unit_defeat'") == 0, "伤害记录不能单独认定击破");
        var end = baseline with
        {
            ObservedAt = at.AddSeconds(4),
            Defeats = [new("hit:1", at.AddSeconds(4), 43, 200, 100, 3, 2)]
        };
        db.Exec("CREATE TRIGGER reject_event BEFORE INSERT ON battle_events WHEN NEW.kind='unit_defeat' " +
            "BEGIN SELECT RAISE(ABORT,'unit test rollback'); END");
        try
        {
            writer.WriteFrame(end);
            throw new Exception("未触发预设的击破落库错误");
        }
        catch (InvalidOperationException error) when (error.Message.Contains("unit test rollback"))
        {
            check(Count("kind IN ('unit_defeat','sortie_end')") == 0, "整帧回滚且保留重试机会");
        }
        db.Exec("DROP TRIGGER reject_event");
        writer.WriteFrame(end);
        writer.WriteFrame(end);
        check(Count("kind='unit_defeat' AND actor_id=100 AND target_id=200 AND new_force_id=2 AND old_force_id=3") == 1,
            "围攻结算记录双方，重放不重计");
        check(db.ScalarLong("SELECT COUNT(*) FROM battle_participants WHERE role='unit_assist'") == 1 &&
            db.ScalarLong("SELECT COUNT(*) FROM battle_participants WHERE role='unit_assist' AND person_id=101") == 1,
            "两击同方只记一次助攻，排除击破者、他方和无伤害友军");
        writer.WriteFrame(join with { ObservedAt = at.AddSeconds(5) });
        writer.WriteFrame(baseline with { ObservedAt = at.AddSeconds(6) });
        check(Count("kind='unit_defeat'") == 1 && Count("kind='sortie' AND actor_id=200") == 2,
            "同人再次出征后回城不能算第二次覆灭");
        writer.WriteFrame(join with { ObservedAt = at.AddSeconds(7), RawUnits = [..baseline.RawUnits, Unit(43, 201)] });
        writer.WriteFrame(end with
        {
            ObservedAt = at.AddSeconds(8),
            Defeats = [new("hit:2", at.AddSeconds(8), 43, 201, null, 3, null)]
        });
        check(Count("kind='unit_defeat' AND target_id=201 AND actor_id IS NULL") == 1 &&
            db.ScalarLong("SELECT COUNT(*) FROM battle_participants WHERE role='unit_assist'") == 1,
            "槽位复用后无来源只算覆灭，不沿用历史参与者");
        writer.WriteFrame(join with
        {
            ObservedAt = at.AddSeconds(9),
            Defeats = [new("ignored", at.AddSeconds(9), 43, 200, 100, 3, 2)]
        }, saveBoundary: true);
        check(Count("kind='unit_defeat'") == 2 && Count("kind='sortie' AND actor_id=200") == 2,
            "读档重置只建立基线");
        writer.WriteFrame(end with
        {
            ObservedAt = at.AddSeconds(10),
            Defeats = [new("hit:3", at.AddSeconds(10), 43, 200, 100, 3, 2)]
        });
        check(Count("kind='unit_defeat'") == 3 &&
            db.ScalarLong("SELECT COUNT(*) FROM battle_participants WHERE role='unit_assist'") == 1,
            "读档前的伤害不能延续为读档后的助攻");
        writer.WriteFrame(join with { ObservedAt = at.AddSeconds(12) });
        writer.WriteFrame(hit with { ObservedAt = at.AddSeconds(13), RawDamageEvents = [Hit(7, 101)] });
        writer.WriteFrame(join with { ObservedAt = at.AddMinutes(4) });
        writer.WriteFrame(end with
        {
            ObservedAt = at.AddMinutes(5),
            Defeats = [new("hit:4", at.AddMinutes(5), 43, 200, 100, 3, 2)]
        });
        check(db.ScalarLong("SELECT COUNT(*) FROM battle_participants WHERE role='unit_assist' AND person_id=101") == 2,
            "同次出征早期造成的有效伤害超过缓存窗口后仍记助攻");
    }

    private static RawDamageEvent Hit(ulong n, int actor) => new(n, "unit", 0, 200, 25, actor, null, 0);

    private static RawUnitRecord Unit(int slot, ushort leader)
    {
        byte[] data = new byte[0x200];
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(0x12), leader);
        return new(slot, leader, 5, 5, "city", null, data);
    }
}
