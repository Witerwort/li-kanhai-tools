using LiKanhaiTools.Native.Records.Engine;

namespace LiKanhaiTools.Native.Records.Capture.Correlators;

/// <summary>
/// 派生管线契约：输入一次采集决策所需的全部证据（纯数据），输出“待写事件”列表。
/// 宿主（capture-core）负责把 <see cref="DerivedEvent"/> 映射成 records.py 的 SQL；
/// 本目录不打开数据库、不连接游戏进程、不创建 session。
/// </summary>
internal interface ICaptureDeriver
{
    /// <summary>用于诊断与文档的稳定名称（中文，写入宿主日志）。</summary>
    string Name { get; }

    DerivationResult Derive(DerivationContext context);
}

internal interface ICaptureDerivationPipeline
{
    IReadOnlyList<ICaptureDeriver> Derivers { get; }

    DerivationResult Run(DerivationContext context);
}

internal enum DerivedAction
{
    Insert,
    /// <summary>更新既有行（10 秒城陷去重、抓捕补链、关隘伤害来源补写）。</summary>
    Update,
    /// <summary>回链/关联既有行（capture_hook_observations.linked_battle_event_id 等）。</summary>
    Link,
    /// <summary>INSERT ... ON CONFLICT DO UPDATE（forces/person_forces/person_status/city_current_force）。</summary>
    Upsert,
}

internal enum DerivedEventKind
{
    /// <summary>events(kind='city_owner_changed')。</summary>
    CityOwnerChanged,
    /// <summary>battle_events(kind='city_fall')。</summary>
    CityFall,
    ForceFall,
    /// <summary>battle_events(kind='death')。</summary>
    Death,
    /// <summary>battle_events(kind='capture')。</summary>
    Capture,
    /// <summary>battle_participants。</summary>
    BattleParticipant,
    /// <summary>battle_units。</summary>
    BattleUnit,
    /// <summary>siege_captures（城陷俘虏，不写抓捕战绩）。</summary>
    SiegeCapture,
    /// <summary>capture_hook_observations.linked_battle_event_id 回链。</summary>
    CaptureHookLink,
    /// <summary>siege_damage_observations（关隘/耐久伤害）。</summary>
    SiegeDamageObservation,
    /// <summary>forces 名称/颜色/君主/灭亡标记。</summary>
    ForceRoster,
    /// <summary>force_ruler_changes + forces.ruler_* 更新。</summary>
    ForceRulerChange,
    /// <summary>forces.title（自称为XX）。</summary>
    ForceTitle,
    /// <summary>person_forces upsert。</summary>
    PersonForce,
    /// <summary>person_status upsert（含官职名）。</summary>
    PersonStatus,
    /// <summary>events(kind='person_force_changed')。</summary>
    PersonForceChanged,
    /// <summary>city_current_force upsert。</summary>
    CityCurrentForce,
}

/// <summary>一条待写事件。字段按 <see cref="Kind"/> 取用，未使用者保持 null。</summary>
internal sealed record DerivedEvent(DerivedEventKind Kind, DerivedAction Action = DerivedAction.Insert)
{
    /// <summary>既有行主键（Update/Link 目标；battle_events.id 或 siege_damage_observations.id）。</summary>
    public long? TargetRowId { get; init; }
    /// <summary>events.id（城陷来源状态事件、状态变化事件）。</summary>
    public long? OwnerEventId { get; init; }
    public long? SourceStateEventId { get; init; }
    /// <summary>所属城陷 base 事件 id：宿主据此把参战者/部队挂到刚写入的 battle_events 行上。</summary>
    public long? BattleOwnerStateEventId { get; init; }
    public long? SourceLogId { get; init; }
    public long? SourceObservationId { get; init; }
    public long? CaptureHookObservationId { get; init; }
    public int? CityId { get; init; }
    public int? PersonId { get; init; }
    public int? ActorId { get; init; }
    public int? TargetId { get; init; }
    public int? OldForceId { get; init; }
    public int? NewForceId { get; init; }
    public int? OldStatus { get; init; }
    public int? NewStatus { get; init; }
    public int? ForceId { get; init; }
    public int? RulerId { get; init; }
    public int? OldRulerId { get; init; }
    public string? OldRulerName { get; init; }
    public int? UnitSlot { get; init; }
    public int? TitleId { get; init; }
    public int? Color { get; init; }
    /// <summary>siege_damage_observations.leader_id（部队伤害的受方主将；据点伤害为 0）。</summary>
    public int? LeaderId { get; init; }
    public int? Damage { get; init; }
    public DateTimeOffset ObservedAt { get; init; }
    /// <summary>siege_captures.fall_time：所属城陷事件的发生时间。</summary>
    public DateTimeOffset? FallTime { get; init; }
    /// <summary>覆盖行内 session_id（日志派生的死亡事件旧版写 0）。</summary>
    public long? SessionId { get; init; }
    public string? Certainty { get; init; }
    public string? Evidence { get; init; }
    public string? Role { get; init; }
    public string? SourceKey { get; init; }
    public string? ForceName { get; init; }
    public string? RulerName { get; init; }
    public string? TitleName { get; init; }
    public string? CountryName { get; init; }
    public string? AttackerIds { get; init; }
    public string? DamageKind { get; init; }
    public bool? Destroyed { get; init; }
    public int? CurrentCities { get; init; }
    public int? MaxCities { get; init; }
    public string? DetailsJson { get; init; }
    /// <summary>退化/降级原因（例如旧库缺少 person_forces 表）。</summary>
    public string? Note { get; init; }
}

internal sealed record DerivationResult(
    IReadOnlyList<DerivedEvent> Events,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Warnings)
{
    public static DerivationResult Empty { get; } = new([], [], []);
}

/// <summary>与 correlate.py / capture_service.py / gate_monitor.py 对齐的时间容差。</summary>
internal sealed record DerivationTolerances
{
    /// <summary>城陷日志同场关联（correlate.py:3.0）。</summary>
    public double SiegeLogSeconds { get; init; } = 3.0;
    /// <summary>城陷去重更新窗口（correlate.py:10）。</summary>
    public double CityFallDedupSeconds { get; init; } = 10.0;
    /// <summary>城陷前伤害/辅佐窗口（correlate.py:90）。</summary>
    public double AssistWindowSeconds { get; init; } = 90.0;
    /// <summary>城陷后仍纳入伤害窗口的尾长（correlate.py:10）。</summary>
    public double AssistTailSeconds { get; init; } = 10.0;
    /// <summary>城陷俘虏判定窗口（correlate.py:3.0）。</summary>
    public double CityCaptiveSeconds { get; init; } = 3.0;
    /// <summary>抓捕探针匹配窗口（import_capture_hooks.py:120）。</summary>
    public double CaptureHookSeconds { get; init; } = 120.0;
    /// <summary>同一武将在窗口内重复进入俘虏状态不再生成抓捕（correlate.py:120）。</summary>
    public double CaptureDuplicateSeconds { get; init; } = 120.0;
    /// <summary>部队观测回填 battle_units 的向前窗口（correlate.py:5.0）。</summary>
    public double UnitObservationSeconds { get; init; } = 5.0;
    /// <summary>关隘/耐久伤害攻击部队归属窗口（gate_monitor.py:6.0）。</summary>
    public double DurabilityAttackerSeconds { get; init; } = 6.0;
}

/// <summary>游戏日志一行的解码结果（monitor.py 读内存 → game_logs 表）。</summary>
internal sealed record GameLogEvidence(long Id, long SessionId, DateTimeOffset ObservedAt,
    int Slot, string FirstText, string SecondText, string CodesHex);

/// <summary>entities 表一行（城市/关隘与武将名）。</summary>
internal sealed record EntityNameRecord(string Kind, int EntityId, string Name);

/// <summary>forces 表既有行；旧库可能没有 ruler/title/destroyed 列，因此均可空。</summary>
internal sealed record ForceRecord(int ForceId, string Name, int Color,
    int? RulerId = null, string? RulerName = null, string? Title = null,
    bool? Destroyed = null, int? CurrentCities = null, int? MaxCities = null,
    string? CountryName = null);

/// <summary>势力数组当前快照（monitor.py refresh_roster / gate_monitor.py refresh_forces）。</summary>
internal sealed record ForceRosterRecord(int ForceId, string RulerName, int Color,
    int? RulerId, bool Active = true);

/// <summary>武将数组当前快照（状态/势力/官职）。</summary>
internal sealed record PersonRosterRecord(int PersonId, int ForceId, int Status, int TitleId = 0);

/// <summary>单个城市/关隘的当前或上一轮观测（含关隘 52-61）。</summary>
internal sealed record CitySnapshotRecord(int CityId, int ForceId, int? GovernorPersonId = null,
    int? Durability = null, int? Soldiers = null, DateTimeOffset? ObservedAt = null);

/// <summary>person_forces 表既有归属（旧库可能缺表，故由调用方传空集合）。</summary>
internal sealed record PersonForceRecord(int PersonId, int ForceId);

/// <summary>person_status 表既有状态。</summary>
internal sealed record PersonStatusRecord(int PersonId, int Status, int? ForceId, int? TitleId = null);

/// <summary>battle_events 既有行。</summary>
internal sealed record BattleEventRecord(long Id, long SessionId, string Kind, int? CityId,
    int? ActorId, int? TargetId, int? OldForceId, int? NewForceId, DateTimeOffset ObservedAt,
    string Evidence, long? SourceStateEventId = null);

/// <summary>siege_damage_observations 既有行。</summary>
internal sealed record SiegeDamageRecord(long Id, long SessionId, DateTimeOffset ObservedAt,
    string Kind, int CityId, int LeaderId, int Damage, string? AttackerIds = null,
    int? AttackerId = null, int? AttackerCityId = null);

/// <summary>unit_observations 解码后的最小字段（槽位、主将、目标）。</summary>
internal sealed record UnitObservationRecord(long Id, long SessionId, int Slot, int LeaderId,
    int? TargetType, int? TargetId, DateTimeOffset ObservedAt)
{
    // 同一槽位、主将与目标保持不变时沿用来源 ID，以连续观测区间参与归因。
    public DateTimeOffset FirstSeen { get; init; } = ObservedAt;
    public DateTimeOffset? EndedAt { get; init; }
}

/// <summary>capture_hook_observations 行；LinkedBattleEventId 为 null 表示尚未回链。</summary>
internal sealed record CaptureHookRecord(long Id, long SessionId, int VictimId, int UnitLeaderId,
    int? UnitLeaderForceId, DateTimeOffset ObservedAt, long? LinkedBattleEventId = null);

/// <summary>siege_captures 既有行（防止重复记录城陷俘虏）。</summary>
internal sealed record SiegeCaptureRecord(long OwnerEventId, int CityId, int PersonId);

/// <summary>关隘伤害环形缓冲解码出的一对“受击部队 + 来源关隘”。</summary>
internal sealed record GateHitRecord(int LeaderId, int Damage, int GateId, DateTimeOffset ObservedAt);

/// <summary>一次派生所需的全部证据。所有集合都可为空：缺数据时降级而不是抛异常。</summary>
internal sealed record DerivationContext
{
    public long CampaignId { get; init; }
    public long SessionId { get; init; }
    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;
    public DerivationTolerances Tolerances { get; init; } = new();

    public IReadOnlyList<GameLogEvidence> GameLogs { get; init; } = [];
    /// <summary>待处理的 city_owner_changed 基础事件（旧库 events 表或本 session 新增）。</summary>
    public IReadOnlyList<CityOwnerEvidence> CityOwnerEvents { get; init; } = [];
    /// <summary>待处理的武将状态变化（死亡 9 / 俘虏 6）。</summary>
    public IReadOnlyList<PrisonerStatusEvidence> StatusEvents { get; init; } = [];
    public IReadOnlyList<BattleEventRecord> BattleEvents { get; init; } = [];
    public IReadOnlyList<SiegeDamageRecord> DamageObservations { get; init; } = [];
    public IReadOnlyList<UnitObservationRecord> UnitObservations { get; init; } = [];
    public IReadOnlyList<CaptureHookRecord> CaptureHooks { get; init; } = [];
    public IReadOnlyList<SiegeCaptureRecord> SiegeCaptures { get; init; } = [];
    public IReadOnlyList<GateHitRecord> GateHits { get; init; } = [];

    public IReadOnlyList<EntityNameRecord> Entities { get; init; } = [];
    public IReadOnlyList<ForceRecord> Forces { get; init; } = [];
    public IReadOnlyList<ForceRosterRecord> ForceRoster { get; init; } = [];
    public IReadOnlyList<PersonRosterRecord> PersonRoster { get; init; } = [];
    public IReadOnlyList<PersonForceRecord> PersonForces { get; init; } = [];
    public IReadOnlyList<PersonStatusRecord> PersonStatuses { get; init; } = [];
    public IReadOnlyList<CitySnapshotRecord> CitySnapshots { get; init; } = [];
    public IReadOnlyList<CitySnapshotRecord> PreviousCitySnapshots { get; init; } = [];
}

/// <summary>证据索引构建（纯函数；所有派生器共享）。</summary>
internal static class EvidenceLookup
{
    public static Dictionary<int, string> CityNames(DerivationContext context) =>
        context.Entities.Where(x => x.Kind == "city")
            .GroupBy(x => x.EntityId).ToDictionary(g => g.Key, g => g.Last().Name);

    public static Dictionary<int, string> PersonNames(DerivationContext context) =>
        context.Entities.Where(x => x.Kind == "person")
            .GroupBy(x => x.EntityId).ToDictionary(g => g.Key, g => g.Last().Name);

    /// <summary>同名武将出现多次时保留全部 ID，调用方必须拒绝归因（唯一姓名规则）。</summary>
    public static Dictionary<string, IReadOnlyList<int>> PersonIdsByName(DerivationContext context) =>
        context.Entities.Where(x => x.Kind == "person")
            .GroupBy(x => x.Name)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<int>)g.Select(x => x.EntityId).Distinct().ToList());

    /// <summary>forces.name 在旧库里保存为“XX势力”，比对时去掉后缀（correlate.py:85）。</summary>
    public static Dictionary<string, int> ForceIdsByName(DerivationContext context)
    {
        var map = new Dictionary<string, int>();
        foreach (var force in context.Forces)
        {
            string name = force.Name.Replace("势力", "").Trim();
            if (!string.IsNullOrEmpty(name)) map.TryAdd(name, force.ForceId);
            // 称帝后日志改用国号，势力数组仍以君主命名。
            if (force.Destroyed != true && !string.IsNullOrWhiteSpace(force.CountryName))
                map.TryAdd(force.CountryName.Trim(), force.ForceId);
        }
        return map;
    }

    public static Dictionary<int, int> PersonForceById(DerivationContext context) =>
        context.PersonForces.GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.Last().ForceId);

    public static bool IsValidPersonId(int personId) => personId > 0 && !(personId is >= 5000 and <= 6000);
}

