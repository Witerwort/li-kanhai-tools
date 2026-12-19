using System.Data;

namespace LiKanhaiTools.Native.Records;

/// <summary>Turns recorder data into reader-facing tables without changing the stored evidence.</summary>
internal static class RecordDetailPresentation
{
    private sealed record Column<T>(string Title, Type Type, Func<T, object?> Value);

    public static DataTable Build(string kind, object rows, IReadOnlyDictionary<long, string>? forceNames = null)
    {
        forceNames ??= new Dictionary<long, string>();
        return kind switch
        {
            "单挑" => Table((IEnumerable<DuelDetail>)rows,
                Text<DuelDetail>("武将甲", x => x.FirstName),
                Text<DuelDetail>("武将乙", x => x.SecondName),
                Text<DuelDetail>("胜者", x => x.WinnerName),
                Number<DuelDetail>("甲剩余体力", x => x.FirstHp),
                Number<DuelDetail>("乙剩余体力", x => x.SecondHp)),
            "抓捕" => Table((IEnumerable<CaptureDetail>)rows,
                Text<CaptureDetail>("抓捕者", x => x.CaptorName ?? "未确认"),
                Text<CaptureDetail>("被俘武将", x => x.CaptiveName)),
            "攻城" => Table((IEnumerable<CityFallDetail>)rows,
                Text<CityFallDetail>("城市", x => x.CityName),
                Text<CityFallDetail>("记名压制武将", x => x.ActorName),
                Text<CityFallDetail>("辅佐武将", x => Join(x.AssistingNames)),
                Text<CityFallDetail>("原势力", x => Force(x.OldForceId, forceNames)),
                Text<CityFallDetail>("新势力", x => Force(x.NewForceId, forceNames)),
                Text<CityFallDetail>("城陷被俘武将", x => Join(x.CapturedNames))),
            "攻城伤害" => Table((IEnumerable<SiegeDamageDetail>)rows,
                Text<SiegeDamageDetail>("城市", x => x.CityName),
                Text<SiegeDamageDetail>("伤害类型", x => x.Kind switch
                {
                    "soldier" => "兵力", "durability" => "耐久", _ => "其他",
                }),
                Number<SiegeDamageDetail>("伤害合计", x => x.TotalDamage),
                Text<SiegeDamageDetail>("攻击武将", x => Join(x.AttackerNames))),
            "武将战绩" => Table((IEnumerable<OfficerBattleAggregate>)rows,
                Text<OfficerBattleAggregate>("武将", x => x.Name),
                Number<OfficerBattleAggregate>("单挑胜", x => x.DuelWins),
                Number<OfficerBattleAggregate>("单挑负", x => x.DuelLosses),
                Number<OfficerBattleAggregate>("抓捕人数", x => x.Captures),
                Number<OfficerBattleAggregate>("被俘次数", x => x.CapturedTimes),
                Number<OfficerBattleAggregate>("主攻城池", x => x.NamedCityFalls),
                Number<OfficerBattleAggregate>("协助攻城", x => x.AssistedCityFalls)),
            _ => BuildQuery(kind, rows, forceNames)
        };
    }

    private static DataTable BuildQuery(string kind, object rows, IReadOnlyDictionary<long, string> forceNames)
    {
        return kind switch
        {
            "势力查询" => Table((IEnumerable<ForceQueryRow>)rows,
                Text<ForceQueryRow>("势力", x => x.Name),
                Text<ForceQueryRow>("君主", x => x.RulerName),
                Text<ForceQueryRow>("官爵", x => x.Title),
                Number<ForceQueryRow>("当前城池", x => x.CurrentCities),
                Number<ForceQueryRow>("最多城池", x => x.MaxCities),
                Text<ForceQueryRow>("状态", x => x.Destroyed ? "已灭亡" : "存续"),
                Text<ForceQueryRow>("君主变更", x => Join(x.RulerChanges, "；"))),
            "城池查询" => Table((IEnumerable<CityQueryRow>)rows,
                Text<CityQueryRow>("城市", x => x.Name),
                Text<CityQueryRow>("当前所属势力", x => x.CurrentForceName),
                Text<CityQueryRow>("势力变更", x => Changes(x.OwnerChanges, forceNames))),
            "城池战损" => Table((IEnumerable<CityHarmQueryRow>)rows,
                Text<CityHarmQueryRow>("城市", x => x.Name),
                Number<CityHarmQueryRow>("兵力损失", x => x.SoldierDamage),
                Number<CityHarmQueryRow>("耐久损失", x => x.DurabilityDamage),
                Number<CityHarmQueryRow>("对部队造成伤害", x => x.UnitDamageDealt),
                Number<CityHarmQueryRow>("伤害记录数", x => x.DamageObservationCount)),
            "武将查询" => Table((IEnumerable<OfficerQueryRow>)rows,
                Text<OfficerQueryRow>("武将", x => x.Name),
                Text<OfficerQueryRow>("所属势力", x => x.CurrentForceName),
                Text<OfficerQueryRow>("状态", x => x.Status),
                Text<OfficerQueryRow>("官爵", x => x.Title),
                Text<OfficerQueryRow>("势力变更", x => Changes(x.ForceChanges, forceNames)),
                Number<OfficerQueryRow>("部队造成伤害", x => x.UnitDamageDone),
                Number<OfficerQueryRow>("部队承受伤害", x => x.UnitDamageTaken),
                Number<OfficerQueryRow>("单挑胜", x => x.DuelWins),
                Number<OfficerQueryRow>("单挑负", x => x.DuelLosses),
                Number<OfficerQueryRow>("抓捕人数", x => x.Captures),
                Number<OfficerQueryRow>("被俘次数", x => x.CapturedTimes),
                Number<OfficerQueryRow>("主攻城池", x => x.NamedCityFalls),
                Number<OfficerQueryRow>("主攻关隘", x => x.NamedGateFalls),
                Number<OfficerQueryRow>("击杀", x => x.Kills),
                Number<OfficerQueryRow>("死亡", x => x.Deaths)),
            _ => Table((IEnumerable<BattleTimelineDetail>)rows,
                Text<BattleTimelineDetail>("类型", x => Kind(x.Kind)),
                Text<BattleTimelineDetail>("城市", x => x.CityName),
                Text<BattleTimelineDetail>("发起者", x => x.ActorName),
                Text<BattleTimelineDetail>("目标", x => x.TargetName),
                Text<BattleTimelineDetail>("新势力", x => Force(x.NewForceId, forceNames))),
        };
    }

    private static Column<T> Text<T>(string title, Func<T, string?> value) =>
        new(title, typeof(string), x => value(x));

    private static Column<T> Number<T>(string title, Func<T, long?> value) =>
        new(title, typeof(long), x => value(x));

    private static DataTable Table<T>(IEnumerable<T> source, params Column<T>[] columns)
    {
        var values = source.Select(item => columns.Select(column => column.Value(item)).ToArray()).ToArray();
        var visible = Enumerable.Range(0, columns.Length)
            .Where(index => values.Length == 0 || values.Any(row => HasValue(row[index])))
            .ToArray();
        var table = new DataTable { Locale = System.Globalization.CultureInfo.CurrentCulture };
        foreach (int index in visible) table.Columns.Add(columns[index].Title, columns[index].Type);
        foreach (object?[] row in values)
        {
            DataRow added = table.NewRow();
            for (int i = 0; i < visible.Length; i++) added[i] = row[visible[i]] ?? DBNull.Value;
            table.Rows.Add(added);
        }
        return table;
    }

    private static bool HasValue(object? value) => value switch
    {
        null => false,
        string text => !string.IsNullOrWhiteSpace(text),
        _ => true,
    };

    private static string? Join(IReadOnlyList<string> names, string separator = "、") =>
        names.Count == 0 ? null : string.Join(separator, names.Where(x => !string.IsNullOrWhiteSpace(x)));

    private static string? Force(long? id, IReadOnlyDictionary<long, string> names) =>
        id is null or 0 ? null : names.GetValueOrDefault(id.Value, "未记录势力");

    private static string? Changes(IReadOnlyList<ForceChange> changes, IReadOnlyDictionary<long, string> names) =>
        changes.Count == 0 ? null : string.Join("；", changes.Select(change =>
            $"{Force(change.OldForceId, names) ?? "无所属"}→{Force(change.NewForceId, names) ?? "无所属"}"));

    private static string Kind(string code) => code switch
    {
        "duel" => "单挑", "capture" => "抓捕", "city_fall" => "攻城", "death" => "死亡",
        _ => "其他战绩",
    };
}
