using System.Globalization;

namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>
/// Builds the seven legacy query pages (query_page.py) with the same columns, filters and
/// display semantics. All values stay typed so filtering and sorting can be numeric where the
/// legacy page used tree.sort_values mappings.
/// </summary>
internal static class RecordQueryTableBuilder
{
    public const string ForceSummary = RecordPageNames.ForceSummary;
    public const string PersonForces = RecordPageNames.PersonForces;
    public const string PersonBattle = RecordPageNames.PersonBattle;
    public const string BattleDetails = RecordPageNames.BattleDetails;
    public const string SiegeRecords = RecordPageNames.SiegeRecords;
    public const string CitySummary = RecordPageNames.CitySummary;
    public const string CityHarm = RecordPageNames.CityHarm;

    public static readonly IReadOnlyList<string> Pages = RecordPageNames.Queries;

    public static RecordTable Build(string page, object rows, IReadOnlyDictionary<long, string>? forceNames = null)
    {
        forceNames ??= new Dictionary<long, string>();
        return page switch
        {
            ForceSummary => ForceSummaryTable((IEnumerable<ForceQueryRow>)rows),
            PersonForces => PersonForcesTable((IEnumerable<OfficerQueryRow>)rows, forceNames),
            PersonBattle => PersonBattleTable((IEnumerable<BattlePerformanceRow>)rows),
            BattleDetails => BattleDetailsTable((IEnumerable<BattleDetailRow>)rows),
            SiegeRecords => SiegeTable((IEnumerable<CityFallDetail>)rows, forceNames),
            CitySummary => CityTable((IEnumerable<CityQueryRow>)rows, forceNames),
            CityHarm => CityHarmTable((IEnumerable<CityHarmQueryRow>)rows),
            _ => throw new ArgumentOutOfRangeException(nameof(page), page, "未知战绩查询页面。"),
        };
    }

    private static RecordTable ForceSummaryTable(IEnumerable<ForceQueryRow> rows)
    {
        string[] columns = ["势力", "君主", "官职", "当前城池", "最大城池", "状态", "君主变化链"];
        RecordFilterSpec[] filters =
        [
            new(0, RecordFilterKind.Text, "势力"),
            new(1, RecordFilterKind.Text, "君主"),
            new(2, RecordFilterKind.Text, "官职"),
            new(3, RecordFilterKind.NumberRange, "当前城池"),
            new(4, RecordFilterKind.NumberRange, "最大城池"),
            new(5, RecordFilterKind.Text, "状态"),
            new(6, RecordFilterKind.Text, "君主变化链"),
        ];
        var data = rows.Select(row => new RecordRow
        {
            Numbers = [null, null, null, row.CurrentCities, row.MaxCities, null, null],
            Texts =
            [
                row.Name,
                Dash(row.RulerName),
                Dash(row.Title),
                Num(row.CurrentCities),
                Num(row.MaxCities),
                row.Destroyed ? "已灭亡" : "存续",
                row.RulerChanges.Count == 0 ? "-" : string.Join(" → ", row.RulerChanges),
            ],
        }).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static RecordTable PersonForcesTable(IEnumerable<OfficerQueryRow> rows,
        IReadOnlyDictionary<long, string> forceNames)
    {
        string[] columns = ["ID", "武将", "现势力", "官职", "势力变化", "状态"];
        RecordFilterSpec[] filters =
        [
            new(1, RecordFilterKind.Text, "武将"),
            new(2, RecordFilterKind.Text, "现势力"),
            new(3, RecordFilterKind.Text, "官职"),
            new(4, RecordFilterKind.NumberRange, "变化次数"),
            new(5, RecordFilterKind.Text, "状态"),
        ];
        var data = rows.Select(row => new RecordRow(row.OfficerId)
        {
            Numbers = [row.OfficerId, null, null, null, (long)row.ForceChanges.Count, null],
            Texts =
            [
                Num(row.OfficerId),
                row.Name,
                row.CurrentForceName,
                Dash(row.Title),
                RecordTableModel.ForceChain(row.ForceChanges, forceNames) ?? "-",
                row.Status,
            ],
        }).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static RecordTable PersonBattleTable(IEnumerable<BattlePerformanceRow> rows)
    {
        string[] columns = ["ID", "武将", "伤害造成", "伤害承受", "单挑对手", "总战绩", "抓捕", "被抓",
            "攻城", "攻关", "击杀", "阵亡"];
        RecordFilterSpec[] filters =
        [
            new(1, RecordFilterKind.Text, "武将"),
            new(2, RecordFilterKind.NumberRange, "伤害造成"),
            new(3, RecordFilterKind.NumberRange, "伤害承受"),
            new(4, RecordFilterKind.NumberRange, "单挑次数"),
            new(4, RecordFilterKind.Text, "单挑对手"),
            new(6, RecordFilterKind.NumberRange, "抓捕次数"),
            new(6, RecordFilterKind.Text, "抓捕对象"),
            new(7, RecordFilterKind.NumberRange, "被抓次数"),
            new(7, RecordFilterKind.Text, "被谁抓"),
            new(8, RecordFilterKind.NumberRange, "攻城"),
            new(9, RecordFilterKind.NumberRange, "攻关"),
            new(10, RecordFilterKind.NumberRange, "击杀"),
            new(11, RecordFilterKind.NumberRange, "阵亡"),
        ];
        var data = rows.Select(PersonBattleRow).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static RecordRow PersonBattleRow(BattlePerformanceRow row)
    {
        string opponents = JoinOpponents(row.Opponents);
        (long wins, long losses) = (row.Opponents.Sum(x => x.Wins), row.Opponents.Sum(x => x.Losses));
        long captures = row.Captures.Sum(x => x.Times);
        long captured = row.CapturedBy.Sum(x => x.Times);
        return new RecordRow(row.OfficerId)
        {
            Numbers =
            [
                row.OfficerId, null, null, null, row.Opponents.Sum(x => x.Wins + x.Losses), null,
                captures, captured, null, null, null, null,
            ],
            Texts =
            [
                Num(row.OfficerId), row.Name,
                row.DamageDone == 0 ? "-" : Num(row.DamageDone),
                row.DamageTaken == 0 ? "-" : Num(row.DamageTaken),
                opponents.Length == 0 ? "-" : opponents,
                row.Opponents.Count == 0 ? "-" : $"{wins}-{losses}",
                JoinCounters(row.Captures),
                JoinCounters(row.CapturedBy),
                row.SiegeCount == 0 ? "-" : Num(row.SiegeCount),
                row.GateCount == 0 ? "-" : Num(row.GateCount),
                row.Kills == 0 ? "-" : Num(row.Kills),
                row.Deaths == 0 ? "-" : Num(row.Deaths),
            ],
        };
    }

    private static RecordTable BattleDetailsTable(IEnumerable<BattleDetailRow> rows)
    {
        string[] columns = ["时间", "类型", "城市", "武将甲", "武将乙", "详情"];
        RecordFilterSpec[] filters =
        [
            new(1, RecordFilterKind.Choice, "类型", ["全部", "单挑", "抓捕", "攻城", "死亡"]),
            new(2, RecordFilterKind.Text, "城市"),
            new(3, RecordFilterKind.Text, "武将甲"),
            new(4, RecordFilterKind.Text, "武将乙"),
        ];
        var data = rows.Select(row => new RecordRow(row.Id)
        {
            Texts =
            [
                RecordTableModel.LocalTimeSecond(row.ObservedAtUtc),
                KindLabel(row.Kind),
                row.CityName ?? "",
                row.ActorName ?? "",
                row.TargetName ?? "",
                row.DetailText,
            ],
        }).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static RecordTable SiegeTable(IEnumerable<CityFallDetail> rows, IReadOnlyDictionary<long, string> forceNames)
    {
        string[] columns = ["时间", "城市", "记名镇压武将", "辅佐部队", "原势力", "新势力", "抓获武将"];
        RecordFilterSpec[] filters =
        [
            new(1, RecordFilterKind.Text, "城市"),
            new(2, RecordFilterKind.Text, "镇压武将"),
            new(3, RecordFilterKind.Text, "辅佐部队"),
            new(4, RecordFilterKind.Text, "原势力"),
            new(5, RecordFilterKind.Text, "新势力"),
            new(6, RecordFilterKind.Text, "抓获武将"),
        ];
        var data = rows.Select(row => new RecordRow(row.Id)
        {
            Texts =
            [
                RecordTableModel.LocalTimeSecond(row.ObservedAtUtc),
                row.CityName ?? (row.CityId is null or 0 ? "" : Num(row.CityId.Value)),
                ActorText(row),
                Join(row.AssistingNames),
                TaggedForce(row.OldForceId, forceNames),
                TaggedForce(row.NewForceId, forceNames),
                Join(row.CapturedNames),
            ],
        }).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static RecordTable CityTable(IEnumerable<CityQueryRow> rows, IReadOnlyDictionary<long, string> forceNames)
    {
        string[] columns = ["城市", "当前所属势力", "换手次数", "势力变化链"];
        RecordFilterSpec[] filters =
        [
            new(0, RecordFilterKind.Text, "城市"),
            new(1, RecordFilterKind.Text, "当前所属势力"),
            new(2, RecordFilterKind.NumberRange, "换手次数"),
            new(3, RecordFilterKind.Text, "势力变化链"),
        ];
        var data = rows.Select(row =>
        {
            // The legacy city page looks up the current force with a "-" fallback (no 势力N text).
            string current = row.CurrentForceId is null or 0 ? "-" :
                forceNames.TryGetValue(row.CurrentForceId.Value, out string? name) && name.Length > 0
                    ? name : "-";
            int turns = row.OwnerChanges.Count;
            return new RecordRow(row.CityId)
            {
                Numbers = [null, null, (long)turns, null],
                Texts =
                [
                    row.Name,
                    current,
                    turns == 0 ? "-" : Num(turns),
                    RecordTableModel.ForceChain(row.OwnerChanges, forceNames) ?? "-",
                ],
            };
        }).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static RecordTable CityHarmTable(IEnumerable<CityHarmQueryRow> rows)
    {
        string[] columns = ["城市/关隘", "受到兵力伤害", "受到耐久伤害", "造成伤害", "受伤次数"];
        RecordFilterSpec[] filters =
        [
            new(0, RecordFilterKind.Text, "城市/关隘"),
            new(1, RecordFilterKind.NumberRange, "受到兵力"),
            new(2, RecordFilterKind.NumberRange, "受到耐久"),
            new(3, RecordFilterKind.NumberRange, "造成伤害"),
            new(4, RecordFilterKind.NumberRange, "受伤次数"),
        ];
        var data = rows.Select(row => new RecordRow(row.CityId)
        {
            Numbers = [null, row.SoldierDamage, row.DurabilityDamage, row.UnitDamageDealt, row.DamageObservationCount],
            Texts =
            [
                row.Name, Num(row.SoldierDamage), Num(row.DurabilityDamage),
                Num(row.UnitDamageDealt), Num(row.DamageObservationCount),
            ],
        }).ToList();
        return new RecordTable(columns, filters, data);
    }

    private static string ActorText(CityFallDetail row)
    {
        if (!string.IsNullOrWhiteSpace(row.ActorName)) return row.ActorName;
        return row.ActorId is > 0 ? Num(row.ActorId.Value) : "-";
    }

    private static string TaggedForce(long? forceId, IReadOnlyDictionary<long, string> forceNames) =>
        forceId is null or 0 ? "-" : RecordTableModel.ForceTag(forceId) + RecordTableModel.ForceName(forceId, forceNames);

    private static string Join(IReadOnlyList<string> names) =>
        names.Count == 0 ? "-" : string.Join("、", names.Where(name => !string.IsNullOrWhiteSpace(name)));

    private static string JoinOpponents(IReadOnlyList<DuelOpponent> opponents) =>
        opponents.Count == 0 ? "" :
            string.Join("，", opponents.Select(item => $"{item.Name}（{item.Wins}-{item.Losses}）"));

    private static string JoinCounters(IReadOnlyList<CaptureCounter> counters) =>
        counters.Count == 0 ? "-" :
            string.Join("，", counters.Select(item => $"{item.Name}（{item.Times}）"));

    private static string Dash(string? text) => string.IsNullOrWhiteSpace(text) ? "-" : text;

    private static string Num(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string KindLabel(string kind) => kind switch
    {
        "duel" => "单挑", "capture" => "抓捕", "city_fall" => "攻城", "death" => "死亡", _ => kind,
    };
}
