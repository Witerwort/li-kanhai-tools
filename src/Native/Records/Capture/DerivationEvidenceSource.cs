using LiKanhaiTools.Native.Records.Capture.Correlators;

namespace LiKanhaiTools.Native.Records.Capture;

/// <summary>
/// 一帧部队记录。调试模式保留 0x200 字节原始行，精简模式传递已解码的主将、目标、兵力、陆上阵型与士气。
/// </summary>
internal sealed record RawUnitRecord(int Slot, int LeaderId, int TargetType, int TargetId,
    string? TargetKind, int? TargetLeaderId, byte[] RecordData,
    int Troops = 0, byte LandFormation = 0, byte Morale = 0);

/// <summary>城市或关隘原始记录；关隘 Raw 为 0xC0 字节，城市为 0x168 字节。</summary>
internal sealed record RawFootholdEvidence(int CityId, bool IsGate, int ForceId,
    int? GovernorPersonId, int Soldiers, int? Durability, byte[] Raw);

/// <summary>伤害环原始事件计数是该游戏会话内的稳定去重键，落库后再使用数据库自增 id 派生。</summary>
internal sealed record RawDamageEvent(ulong Counter, string Kind, int CityId, int LeaderId,
    int Damage, int? AttackerId, int? AttackerCityId, ushort SourcePointerLow);

internal sealed record UnitDefeatEvidence(string SourceKey, DateTimeOffset ObservedAt,
    int VictimSlot, int VictimId, int? ActorId, int? OldForceId, int? NewForceId)
{
    public static bool IsUnit(int targetType, int slot, int result) =>
        targetType == 27 && slot is >= 0 and <= 500 && result == 1;
}

/// <summary>真实游戏的一次补充读取。各集合独立校验；单项失败返回空集而不伪造证据。</summary>
internal sealed record CaptureEvidenceFrame(
    DateTimeOffset ObservedAt,
    IReadOnlyDictionary<int, string> CityNames,
    IReadOnlyList<RawUnitRecord> RawUnits,
    IReadOnlyList<RawFootholdEvidence> RawFootholds,
    IReadOnlyList<UnitObservationRecord> UnitObservations,
    IReadOnlyList<RawDamageEvent> RawDamageEvents,
    IReadOnlyList<SiegeDamageRecord> DamageObservations,
    IReadOnlyList<ForceRosterRecord> ForceRoster,
    IReadOnlyList<GateHitRecord> GateHits,
    bool UnitsValid,
    bool FootholdsValid,
    bool DamageValid,
    int DamageGeneration = 0)
{
    public IReadOnlyDictionary<int, int> PersonForces { get; init; } = new Dictionary<int, int>();
    public bool DefeatEnabled { get; init; }
    public bool CaptureEnabled { get; init; }
    public IReadOnlyList<UnitDefeatEvidence> Defeats { get; init; } = [];
    public static CaptureEvidenceFrame Empty(DateTimeOffset observedAt) => new(observedAt,
        new Dictionary<int, string>(), [], [], [], [], [], [], [], false, false, false);
}

/// <summary>
/// 可选的派生补充证据源。宿主通过 <c>session is ICaptureDerivationEvidence</c> 探测；
/// 缺少或校验失败的证据按空集合降级，绝不猜测人物/部队归属。
/// </summary>
internal interface ICaptureDerivationEvidence
{
    CaptureEvidenceFrame ReadFrame(DateTimeOffset observedAt) => CaptureEvidenceFrame.Empty(observedAt);
    IReadOnlyDictionary<int, string> CityNames => new Dictionary<int, string>();
    IReadOnlyList<UnitObservationRecord> UnitObservations => [];
    IReadOnlyList<SiegeDamageRecord> DamageObservations => [];
    IReadOnlyList<ForceRosterRecord> ForceRoster => [];
    IReadOnlyList<CaptureHookRecord> CaptureHooks => [];
    IReadOnlyList<SiegeCaptureRecord> SiegeCaptures => [];
    IReadOnlyList<GateHitRecord> GateHits => [];
}
