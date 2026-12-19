namespace LiKanhaiTools.Native.Records.Capture.Correlators;

/// <summary>
/// 关隘/耐久/势力补充（gate_monitor.py:30-205,264-556 + monitor.py refresh_roster:177-278）：
/// 关隘名与归属、关隘兵力伤害、城市与关隘耐久伤害、势力名/君主/灭亡、person_forces/status/官职、
/// person_force_changed、city_current_force。所有输入都可能缺失：缺数据时只记降级说明，不抛异常。
/// </summary>
internal sealed class GateRosterDeriver : ICaptureDeriver
{
    public string Name => "关隘/耐久/势力补充";

    /// <summary>gate_monitor.py GATE_NAMES。</summary>
    internal static readonly IReadOnlyDictionary<int, string> GateNames = new Dictionary<int, string>
    {
        [52] = "壶关", [53] = "虎牢关", [54] = "潼关", [55] = "韶关", [56] = "武关",
        [57] = "阳平关", [58] = "白水关", [59] = "剑阁", [60] = "山海关", [61] = "绵竹关",
    };

    /// <summary>post_names.py TITLE_NAMES（person_status.title_name 的官方译名表）。</summary>
    internal static readonly IReadOnlyList<string> TitleNames =
    [
        "无效", "丞相", "太傅", "太尉", "司徒", "司空", "骠骑将军", "车骑将军", "卫将军", "前将军", "後将军", "左将军", "右将军", "征东将军", "征西将军",
        "征南将军", "征北将军", "太常", "光禄勋", "卫尉", "太仆", "廷尉", "大鸿胪", "宗正", "大司农", "少府", "执金吾", "太子太傅", "将作大匠", "尚书令",
        "中书令", "中常侍", "侍中", "安东将军", "安南将军", "安西将军", "安北将军", "中军将军", "镇军将军", "抚军将军", "辅国将军", "尚书仆射", "中书仆射",
        "散骑常侍", "秘书监", "龙骧将军", "征虏将军", "镇远将军", "安远将军", "平寇将军", "平虏将军", "平狄将军", "平难将军", "御史中丞", "谒者仆射", "太学博士",
        "黄门侍郎", "骁骑将军", "游骑将军", "宁朔将军", "扬武将军", "建威将军", "建武将军", "振威将军", "振武将军", "奋威将军", "奋武将军", "广威将军",
        "广武将军", "太守", "太守", "太守", "太守", "无", "镇东将军", "镇南将军", "镇西将军", "镇北将军", "平东将军", "平南将军", "平西将军", "平北将军",
        "威东将军", "威南将军", "威西将军", "威北将军", "贰师将军", "度辽将军", "安国将军", "扬威将军", "安汉将军", "武威将军", "昭文将军", "游击将军",
        "居延将军", "材官将军", "强弩将军", "积射将军", "城门校尉", "司隶校尉", "屯骑校尉", "步兵校尉", "越骑校尉", "长水校尉", "射声校尉", "护羌校尉",
        "乌桓校尉", "东夷校尉", "胡骑校尉", "虎贲校尉", "方头祭酒", "方头祭酒", "方头祭酒", "方头祭酒", "方头祭酒", "小方渠帅", "小方渠帅", "小方渠帅",
        "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅", "小方渠帅",
        "小方渠帅", "小方渠帅", "小方渠帅", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒", "祭酒",
        "将军长史", "将军司马", "军师祭酒", "从事中郎", "虎威将军", "虎烈将军", "威远将军", "宁远将军", "宣威将军", "鹰扬将军", "轻车将军", "折冲将军",
        "武牙将军", "横野将军", "伏波将军", "凌江将军", "太史令", "太中大夫", "中散大夫", "谏议大夫", "军师将军", "荡寇将军", "破虏将军", "威虏将军", "讨逆将军",
        "讨寇将军", "宣德将军", "扬烈将军", "昭武将军", "昭德将军", "怀远将军", "怀集将军", "别驾从事", "治中从事", "薄曹从事", "部郡从事", "偏将军", "裨将军",
        "牙门将", "中护军", "监军校尉", "军议校尉", "参军校尉", "赞军校尉", "昭信校尉", "昭武校尉", "建忠校尉", "建德校尉", "议曹从事", "师友从事", "劝学从事",
        "从事祭酒", "奋武校尉", "奋勇校尉", "振威校尉", "振武校尉", "褒义校尉", "绥民校尉", "武猛校尉", "扬武校尉", "定威校尉", "威越校尉", "降虏校尉",
        "荡寇校尉", "功曹", "主薄", "记室", "书佐", "建武校尉", "建义校尉", "破贼校尉", "灭贼校尉", "立武校尉", "立信校尉", "忠义校尉", "忠武校尉",
        "奉业校尉", "奉义校尉", "恭义校尉", "怀义校尉", "大将", "大将", "大将", "大将", "大将", "大将", "上将", "上将", "上将", "上将", "上将",
        "上将", "中将", "中将", "中将", "中将", "中将", "中将", "少将", "少将", "少将", "少将", "少将", "少将", "准将", "准将", "准将", "准将",
        "准将", "无效",
    ];

    internal static string TitleName(int titleId) =>
        titleId > 0 && titleId < TitleNames.Count && TitleNames[titleId] != "无效"
            ? TitleNames[titleId] : "";

    internal static string GateName(int entityId) =>
        GateNames.TryGetValue(entityId, out string? name) ? name : $"关隘{entityId}";

    public DerivationResult Derive(DerivationContext context)
    {
        var events = new List<DerivedEvent>();
        var notes = new List<string>();
        var warnings = new List<string>();
        int currentForces = AddCityForces(context, events);
        DeriveOwnerChanges(context, events);
        // —— 关隘归属：太守(+0x2E) 的势力优先，读不到时退回关隘记录 +0x30（gate_monitor.py:129-156）——
        var personForceById = EvidenceLookup.PersonForceById(context);
        var rosterForceById = context.PersonRoster.GroupBy(x => x.PersonId)
            .ToDictionary(g => g.Key, g => g.Last().ForceId);
        var previousByCity = context.PreviousCitySnapshots.GroupBy(x => x.CityId)
            .ToDictionary(g => g.Key, g => g.Last());
        var sources = new DamageSources(personForceById, rosterForceById, previousByCity);
        int gateOwnership = CountGateOwners(context, sources, notes);
        var (roster, destroyed) = DeriveForces(context, events, notes);
        var (personForces, forceChanges, personStatuses) = DerivePeople(context, events, notes);
        var damageRows = context.DamageObservations;
        var (gateHits, durabilityHits) = DeriveDamage(context, sources, damageRows, events, notes);
        int sourceFills = DeriveGateHits(context, damageRows, events, notes);

        notes.Add($"补充派生：city_current_force {currentForces}；关隘归属 {gateOwnership}；势力名单 {roster}；" +
                  $"灭亡标记 {destroyed}；person_forces {personForces}；势力变化 {forceChanges}；" +
                  $"person_status {personStatuses}；关隘伤害 {gateHits}；耐久伤害 {durabilityHits}；来源补写 {sourceFills}");
        return new DerivationResult(events, notes, warnings);
    }

    private sealed record DamageSources(Dictionary<int, int> PersonForces, Dictionary<int, int> RosterForces,
        Dictionary<int, CitySnapshotRecord> Previous);

    private static int AddCityForces(DerivationContext context, List<DerivedEvent> events)
    {
        int currentForces = 0;
        // —— city_current_force：所有城市与关隘的当前归属（records.py:666-674）——
        foreach (var snapshot in context.CitySnapshots)
        {
            events.Add(new DerivedEvent(DerivedEventKind.CityCurrentForce, DerivedAction.Upsert)
            {
                CityId = snapshot.CityId,
                NewForceId = snapshot.ForceId,
                ObservedAt = snapshot.ObservedAt ?? context.Now,
                SourceKey = $"cityforce:{context.CampaignId}:{snapshot.CityId}",
            });
            currentForces++;
        }
        return currentForces;
    }

    private static void DeriveOwnerChanges(DerivationContext context, List<DerivedEvent> events)
    {
        // Game logs are the strongest evidence, but some ownership changes have no
        // matching log. Persist those observed in consecutive stable memory snapshots.
        var previousOwners = context.PreviousCitySnapshots
            .GroupBy(x => x.CityId).ToDictionary(x => x.Key, x => x.Last().ForceId);
        foreach (var snapshot in context.CitySnapshots)
        {
            if (!previousOwners.TryGetValue(snapshot.CityId, out int oldForce) ||
                oldForce == snapshot.ForceId) continue;
            DateTimeOffset at = snapshot.ObservedAt ?? context.Now;
            bool logged = context.CityOwnerEvents.Any(x =>
                x.SessionId == context.SessionId && x.CityId == snapshot.CityId &&
                x.NewForceId == snapshot.ForceId &&
                (x.OldForceId is null || x.OldForceId == oldForce) &&
                Math.Abs((x.ObservedAt - at).TotalSeconds) <= 3);
            if (logged) continue;
            events.Add(new DerivedEvent(DerivedEventKind.CityOwnerChanged)
            {
                CityId = snapshot.CityId,
                OldForceId = oldForce,
                NewForceId = snapshot.ForceId,
                ObservedAt = at,
                Certainty = "state_only",
                SourceKey = $"citystate:{context.CampaignId}:{context.SessionId}:" +
                            $"{snapshot.CityId}:{oldForce}->{snapshot.ForceId}:{at.ToUnixTimeMilliseconds()}",
                DetailsJson = "{}",
            });
        }
    }

    private static int CountGateOwners(DerivationContext context, DamageSources sources, List<string> notes)
    {
        int gateOwnership = 0;
        foreach (var snapshot in context.CitySnapshots)
        {
            if (!GateNames.ContainsKey(snapshot.CityId)) continue;
            int owner = GateOwner(snapshot, sources);
            if (owner <= 0) continue;
            gateOwnership++;
            if (sources.Previous.TryGetValue(snapshot.CityId, out var previous) &&
                previous.ForceId > 0 && previous.ForceId != owner)
                notes.Add($"关隘归属变化：{GateName(snapshot.CityId)} {previous.ForceId}→{owner}");
        }
        if (context.CitySnapshots.Count == 0)
            notes.Add("关隘补充降级：本批无关隘/城市快照，跳过归属与耐久伤害");
        return gateOwnership;
    }

    private static int GateOwner(CitySnapshotRecord snapshot, DamageSources sources)
    {
        int owner = 0;
        if (snapshot.GovernorPersonId is int governor && governor > 0)
        {
            if (sources.PersonForces.TryGetValue(governor, out int viaTable)) owner = viaTable;
            else if (sources.RosterForces.TryGetValue(governor, out int viaRoster)) owner = viaRoster;
        }
        if (owner <= 0) owner = snapshot.ForceId;
        return owner;
    }

    private static (int Roster, int Destroyed) DeriveForces(DerivationContext context, List<DerivedEvent> events,
        List<string> notes)
    {
        int roster = 0, destroyed = 0;
        // —— forces：名称/颜色/君主/灭亡（monitor.py:177-220、records.py:691-755）——
        var activeForces = context.ForceRoster.Where(x => x.Active).ToList();
        bool completeCitySnapshot = context.CitySnapshots.Count(x => x.CityId is >= 1 and <= 46) == 46;
        var cityCounts = context.CitySnapshots.Where(x => x.CityId is >= 1 and <= 46 && x.ForceId > 0)
            .GroupBy(x => x.ForceId).ToDictionary(group => group.Key, group => group.Count());
        if (activeForces.Count > 0)
        {
            foreach (var force in activeForces)
            {
                string name = force.RulerName.Length > 0 ? $"{force.RulerName}势力" : "";
                if (name.Length == 0 && force.RulerId is null) continue;
                events.Add(new DerivedEvent(DerivedEventKind.ForceRoster, DerivedAction.Upsert)
                {
                    ForceId = force.ForceId,
                    ForceName = name,
                    RulerId = force.RulerId,
                    RulerName = force.RulerName,
                    Color = force.Color,
                    Destroyed = false,
                    CurrentCities = completeCitySnapshot ? cityCounts.GetValueOrDefault(force.ForceId) : null,
                    MaxCities = completeCitySnapshot ? cityCounts.GetValueOrDefault(force.ForceId) : null,
                    ObservedAt = context.Now,
                    SourceKey = $"force:{context.CampaignId}:{force.ForceId}",
                });
                roster++;
            }
            var activeIds = activeForces.Select(x => x.ForceId).ToHashSet();
            destroyed = MarkDestroyed(context, events, activeIds);
        }
        else
        {
            notes.Add("势力补充降级：本批无势力数组快照，跳过势力名/君主/灭亡标记");
        }
        return (roster, destroyed);
    }

    private static int MarkDestroyed(DerivationContext context, List<DerivedEvent> events, HashSet<int> activeIds)
    {
        int destroyed = 0;
        foreach (var force in context.Forces.Where(x => !activeIds.Contains(x.ForceId)))
        {
            events.Add(new DerivedEvent(DerivedEventKind.ForceRoster, DerivedAction.Upsert)
            {
                ForceId = force.ForceId,
                ForceName = force.Name,
                Color = force.Color,
                Destroyed = true,
                CurrentCities = 0,
                ObservedAt = context.Now,
                SourceKey = $"forcedestroyed:{context.CampaignId}:{force.ForceId}",
            });
            destroyed++;
        }
        return destroyed;
    }

    private static (int Forces, int Changes, int Statuses) DerivePeople(DerivationContext context,
        List<DerivedEvent> events, List<string> notes)
    {
        int personForces = 0, forceChanges = 0, personStatuses = 0;
        // —— person_forces / person_status / 官职 / person_force_changed（monitor.py:222-278）——
        var previousForces = EvidenceLookup.PersonForceById(context);
        if (context.PersonRoster.Count == 0)
            notes.Add("名册补充降级：本批无武将数组快照，跳过 person_forces/status/官职/person_force_changed");
        foreach (var person in context.PersonRoster)
        {
            if (!EvidenceLookup.IsValidPersonId(person.PersonId)) continue;
            string titleName = TitleName(person.TitleId);
            if (person.Status is 1 or 2 or 3 or 4)
            {
                if (AddPersonForce(context, events, person, previousForces)) forceChanges++;
                personForces++;
                events.Add(new DerivedEvent(DerivedEventKind.PersonStatus, DerivedAction.Upsert)
                {
                    PersonId = person.PersonId,
                    NewStatus = person.Status,
                    NewForceId = person.ForceId > 0 ? person.ForceId : null,
                    TitleId = person.TitleId,
                    TitleName = titleName,
                    ObservedAt = context.Now,
                    SourceKey = $"personstatus:{context.CampaignId}:{person.PersonId}",
                });
                personStatuses++;
            }
            else if (person.Status == 9)
            {
                // 死亡状态单独写 person_status，但不参与势力变化历史（避免整批 2→0 假记录）。
                events.Add(new DerivedEvent(DerivedEventKind.PersonStatus, DerivedAction.Upsert)
                {
                    PersonId = person.PersonId,
                    NewStatus = person.Status,
                    TitleId = person.TitleId,
                    TitleName = titleName,
                    ObservedAt = context.Now,
                    SourceKey = $"personstatus:{context.CampaignId}:{person.PersonId}",
                });
                personStatuses++;
            }
        }
        return (personForces, forceChanges, personStatuses);
    }

    private static bool AddPersonForce(DerivationContext context, List<DerivedEvent> events, PersonRosterRecord person,
        Dictionary<int, int> previousForces)
    {
        events.Add(new DerivedEvent(DerivedEventKind.PersonForce, DerivedAction.Upsert)
        {
            PersonId = person.PersonId,
            NewForceId = person.ForceId,
            ObservedAt = context.Now,
            SourceKey = $"personforce:{context.CampaignId}:{person.PersonId}",
        });
        if (previousForces.TryGetValue(person.PersonId, out int oldForce) &&
            oldForce > 0 && person.ForceId > 0 && oldForce != person.ForceId)
        {
            events.Add(new DerivedEvent(DerivedEventKind.PersonForceChanged)
            {
                PersonId = person.PersonId,
                OldForceId = oldForce,
                NewForceId = person.ForceId,
                ObservedAt = context.Now,
                Certainty = "state_only",
                DetailsJson = "{}",
                SourceKey = $"personforce:{context.CampaignId}:{person.PersonId}:" +
                            $"{oldForce}->{person.ForceId}:{context.Now.ToUnixTimeMilliseconds()}",
            });
            return true;
        }
        return false;
    }

    private static (int Gates, int Durability) DeriveDamage(DerivationContext context, DamageSources sources,
        IReadOnlyList<SiegeDamageRecord> damageRows, List<DerivedEvent> events, List<string> notes)
    {
        int gateHits = 0, durabilityHits = 0;
        // —— 关隘兵力伤害 + 城市/关隘耐久伤害（gate_monitor.py:367-406,498-552）——
        var currentByEntity = context.CitySnapshots.GroupBy(x => x.CityId)
            .ToDictionary(g => g.Key, g => g.Last());
        foreach (var (entityId, previous) in sources.Previous)
        {
            currentByEntity.TryGetValue(entityId, out var current);
            var (currentDurability, currentSoldiers, ownerForce) = CurrentState(current, previous);
            if (GateNames.ContainsKey(entityId) && previous.Soldiers is not null && currentSoldiers >= 0)
                gateHits += GateDamage(context, entityId, previous.Soldiers.Value - currentSoldiers,
                    sources, damageRows, ownerForce, events, notes);
            if (previous.Durability is not null && currentDurability >= 0)
                durabilityHits += DurabilityDamage(context, entityId, previous.Durability.Value - currentDurability,
                    sources, damageRows, ownerForce, events, notes);
        }
        return (gateHits, durabilityHits);
    }

    private static (int Durability, int Soldiers, int Force) CurrentState(
        CitySnapshotRecord? current, CitySnapshotRecord previous)
    {
        int currentDurability = current?.Durability ?? previous.Durability ?? 0;
        int currentSoldiers = current?.Soldiers ?? previous.Soldiers ?? 0;
        int ownerForce = current?.ForceId ?? previous.ForceId;
        return (currentDurability, currentSoldiers, ownerForce);
    }

    private static int GateDamage(DerivationContext context, int entityId, int drop, DamageSources sources,
        IReadOnlyList<SiegeDamageRecord> damageRows, int ownerForce, List<DerivedEvent> events, List<string> notes)
    {
        if (drop is >= 1 and <= 3000)
        {
            var attackers = RecentAttackers(context, damageRows, entityId, sources.RosterForces,
                sources.PersonForces, ownerForce);
            if (attackers.Count > 0)
            {
                events.Add(new DerivedEvent(DerivedEventKind.SiegeDamageObservation)
                {
                    CityId = entityId,
                    LeaderId = 0,
                    Damage = drop,
                    DamageKind = "soldier",
                    AttackerIds = string.Join(",", attackers),
                    ObservedAt = context.Now,
                    SourceKey = $"gate:{context.CampaignId}:{entityId}:{context.Now.ToUnixTimeMilliseconds()}",
                });
                return 1;
            }
            else
            {
                notes.Add($"关隘伤害：{GateName(entityId)} 兵力减少 {drop}，但 6 秒内无在场攻击部队，按旧版不猜测（不记录）");
            }
        }
        return 0;
    }

    private static int DurabilityDamage(DerivationContext context, int entityId, int drop, DamageSources sources,
        IReadOnlyList<SiegeDamageRecord> damageRows, int ownerForce, List<DerivedEvent> events, List<string> notes)
    {
        if (drop is >= 1 and <= 20000)
        {
            var attackers = RecentAttackers(context, damageRows, entityId, sources.RosterForces,
                sources.PersonForces, ownerForce);
            if (attackers.Count > 0)
            {
                events.Add(new DerivedEvent(DerivedEventKind.SiegeDamageObservation)
                {
                    CityId = entityId,
                    Damage = drop,
                    DamageKind = "durability",
                    AttackerIds = string.Join(",", attackers),
                    ObservedAt = context.Now,
                    SourceKey = $"durability:{context.CampaignId}:{entityId}:{context.Now.ToUnixTimeMilliseconds()}",
                });
                return 1;
            }
            else
            {
                string name = entityId <= 51 ? $"城市 {entityId}" : GateName(entityId);
                notes.Add($"耐久伤害：{name} 耐久减少 {drop}，但 6 秒内无在场攻击部队，按旧版不猜测（不记录）");
            }
        }
        return 0;
    }

    private static int DeriveGateHits(DerivationContext context, IReadOnlyList<SiegeDamageRecord> damageRows,
        List<DerivedEvent> events, List<string> notes)
    {
        int sourceFills = 0;
        // —— 部队伤害来源指针补写（gate_monitor.py:326-366）：把来源关隘补进 attacker_city_id ——
        foreach (var hit in context.GateHits)
        {
            var match = damageRows.Where(x => x.Kind == "unit" && x.LeaderId == hit.LeaderId &&
                                              x.Damage == hit.Damage && x.AttackerId is null &&
                                              x.AttackerCityId is null &&
                                              Math.Abs((context.Now - x.ObservedAt).TotalSeconds) <= 10)
                .OrderByDescending(x => x.Id).FirstOrDefault();
            if (match is null) continue;
            events.Add(new DerivedEvent(DerivedEventKind.SiegeDamageObservation, DerivedAction.Update)
            {
                TargetRowId = match.Id,
                CityId = hit.GateId,
                Damage = hit.Damage,
                DamageKind = "unit",
                ObservedAt = match.ObservedAt,
                SourceKey = $"gatehit:{match.Id}",
            });
            sourceFills++;
        }
        if (context.GateHits.Count == 0)
            notes.Add("关隘伤害来源补写：本批无环形缓冲关隘命中，跳过（不影响其它派生）");
        return sourceFills;
    }

    /// <summary>最近 6 秒内攻击该据点的在场部队：排除该据点所属势力，排除已不在场的部队。</summary>
    private static List<int> RecentAttackers(DerivationContext context,
        IReadOnlyList<SiegeDamageRecord> damage, int entityId,
        IReadOnlyDictionary<int, int> rosterForceById,
        IReadOnlyDictionary<int, int> personForceById, int ownerForce)
    {
        var candidates = damage
            .Where(x => x.Kind == "unit" && x.AttackerCityId == entityId &&
                        Math.Abs((context.Now - x.ObservedAt).TotalSeconds) <=
                        context.Tolerances.DurabilityAttackerSeconds)
            .Select(x => x.LeaderId).Distinct().ToList();
        var alive = context.PersonRoster.Select(x => x.PersonId).ToHashSet();
        var result = new List<int>();
        foreach (int leader in candidates)
        {
            if (alive.Count > 0 && !alive.Contains(leader)) continue;
            int force = rosterForceById.TryGetValue(leader, out int viaRoster) ? viaRoster
                : personForceById.TryGetValue(leader, out int viaTable) ? viaTable : 0;
            if (ownerForce > 0 && force == ownerForce) continue;
            if (!result.Contains(leader)) result.Add(leader);
        }
        return result;
    }
}

