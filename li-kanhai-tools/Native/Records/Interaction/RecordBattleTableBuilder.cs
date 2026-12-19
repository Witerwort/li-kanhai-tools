namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>
/// The five tables of app.py's "战绩查看" window (查看战绩): 单挑 / 抓捕 / 攻城 / 攻城伤害 /
/// 武将战绩. Column order, time format and empty-value text follow app.py; 攻城 and 攻城伤害 keep
/// the delete key in Tag so the native page can delete the exact database rows.
/// </summary>
internal static class RecordBattleTableBuilder
{
    public static RecordTable Duels(IEnumerable<DuelDetail> rows)
    {
        string[] columns = ["武将甲", "武将乙", "胜者", "甲体力", "乙体力"];
        var data = rows.Select(row => new RecordRow
        {
            Texts =
            [
                Empty(row.FirstName), Empty(row.SecondName), Empty(row.WinnerName),
                Empty(row.FirstHp), Empty(row.SecondHp),
            ],
        }).ToList();
        return new RecordTable(columns, [], data);
    }

    public static RecordTable Captures(IEnumerable<CaptureDetail> rows)
    {
        string[] columns = ["抓捕者", "被俘武将"];
        var data = rows.Select(row => new RecordRow(row.Id)
        {
            Texts =
            [
                Empty(row.CaptorName), Empty(row.CaptiveName),
            ],
        }).ToList();
        return new RecordTable(columns, [], data);
    }

    public static RecordTable CityFalls(IEnumerable<CityFallDetail> rows)
    {
        string[] columns = ["时间", "城市", "记名压制武将", "辅佐部队", "原势力", "新势力", "证据"];
        var data = rows.Select(row => new RecordRow(row.Id)
        {
            Texts =
            [
                RecordTableModel.LocalTimeSecond(row.ObservedAtUtc),
                Empty(row.CityName), Empty(row.ActorName),
                row.AssistingNames.Count == 0 ? "" : string.Join("、", row.AssistingNames),
                Empty(row.OldForceId), Empty(row.NewForceId), Empty(row.Evidence),
            ],
        }).ToList();
        return new RecordTable(columns, [], data);
    }

    public static RecordTable SiegeDamage(IEnumerable<SiegeDamageDetail> rows)
    {
        string[] columns = ["时间", "城市／关隘", "类型", "伤害", "攻击部队"];
        var data = rows.Select(row => new RecordRow
        {
            Tag = new RecordDamageKey(row.ObservedAtBucket ?? row.ObservedAtUtc, row.CityId),
            Texts =
            [
                RecordTableModel.LocalTimeSecond(row.ObservedAtUtc),
                string.IsNullOrWhiteSpace(row.CityName) ? "-" : row.CityName,
                row.Kind == "durability" ? "耐久" : "兵力",
                RecordTableModel.DisplayNumber(row.TotalDamage ?? 0),
                row.AttackerNames.Count == 0 ? "-" : string.Join("、", row.AttackerNames),
            ],
        }).ToList();
        return new RecordTable(columns, [], data);
    }

    public static RecordTable Officers(IEnumerable<OfficerBattleAggregate> rows)
    {
        string[] columns = ["武将", "单挑胜", "单挑负", "抓捕人数", "被俘次数", "指名攻城", "辅佐攻城"];
        var data = rows.Select(row => new RecordRow
        {
            Texts =
            [
                row.Name, RecordTableModel.DisplayNumber(row.DuelWins),
                RecordTableModel.DisplayNumber(row.DuelLosses), RecordTableModel.DisplayNumber(row.Captures),
                RecordTableModel.DisplayNumber(row.CapturedTimes),
                RecordTableModel.DisplayNumber(row.NamedCityFalls),
                RecordTableModel.DisplayNumber(row.AssistedCityFalls),
            ],
        }).ToList();
        return new RecordTable(columns, [], data);
    }

    private static string Empty(object? value) => value is null ? "" : Convert.ToString(value,
        System.Globalization.CultureInfo.InvariantCulture) ?? "";
}
