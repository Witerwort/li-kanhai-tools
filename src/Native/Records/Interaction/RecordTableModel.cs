using System.Globalization;

namespace LiKanhaiTools.Native.Records.Interaction;

/// <summary>One filter control on a record page, mirroring query_page.py's filter_spec.</summary>
internal enum RecordFilterKind
{
    Text,
    NumberRange,
    Choice,
}

/// <summary>A filter control bound to one table column. A column may carry more than one control,
/// exactly like the legacy query page (e.g. 单挑次数 range and 单挑对手 text on the same column).</summary>
internal sealed record RecordFilterSpec(int Column, RecordFilterKind Kind, string Label, string[]? Choices = null);

/// <summary>
/// One visible table row. <see cref="Numbers"/> keeps the legacy sort/filter mapping values
/// (the old tree.sort_values dictionaries); <see cref="Texts"/> is what the user sees.
/// A cell whose display is "-" is treated as empty even when a mapping number exists.
/// </summary>
internal sealed class RecordRow(object? tag = null)
{
    public object? Tag { get; set; } = tag;
    public long[] People { get; init; } = [];
    public object?[] Numbers { get; init; } = [];
    public string[] Texts { get; init; } = [];
}

internal static class RecordPageNames
{
    public const string ForceSummary = "势力概况";
    public const string PersonForces = "武将势力";
    public const string PersonBattle = "武将战绩";
    public const string BattleDetails = "战绩明细";
    public const string SiegeRecords = "下城记录";
    public const string CitySummary = "城市概况";
    public const string CityHarm = "城市关隘伤害";

    public static IReadOnlyList<string> Queries { get; } = Array.AsReadOnly<string>(
        [ForceSummary, PersonForces, PersonBattle, BattleDetails, SiegeRecords, CitySummary, CityHarm]);
    public static IReadOnlyList<string> Battles { get; } = Array.AsReadOnly<string>(
        ["单挑", "抓捕", "攻城", "攻城伤害", "武将战绩"]);
}

/// <summary>A page table: column titles, filter controls and rows.</summary>
internal sealed class RecordTable
{
    public RecordTable(IReadOnlyList<string> columns, IReadOnlyList<RecordFilterSpec> filters,
        IReadOnlyList<RecordRow> rows)
    {
        Columns = columns;
        Filters = filters;
        Rows = rows;
    }

    public IReadOnlyDictionary<string, RecordTable> Views { get; init; } = new Dictionary<string, RecordTable>();
    public bool ReadFailed { get; init; }
    public long? CampaignId { get; internal set; }
    public IReadOnlyList<string> Columns { get; }
    public IReadOnlyList<RecordFilterSpec> Filters { get; }
    public IReadOnlyList<RecordRow> Rows { get; }
}

/// <summary>Editable state of every filter control on one page.</summary>
internal sealed class RecordFilterState
{
    private readonly Dictionary<int, string> _text = [];
    private readonly Dictionary<int, string> _low = [];
    private readonly Dictionary<int, string> _high = [];
    private readonly Dictionary<int, string> _choice = [];

    public string Text(int filter) => _text.GetValueOrDefault(filter, "");
    public string Low(int filter) => _low.GetValueOrDefault(filter, "");
    public string High(int filter) => _high.GetValueOrDefault(filter, "");
    public string Choice(int filter) => _choice.GetValueOrDefault(filter, "");

    public void SetText(int filter, string? value) => _text[filter] = value ?? "";
    public void SetLow(int filter, string? value) => _low[filter] = value ?? "";
    public void SetHigh(int filter, string? value) => _high[filter] = value ?? "";
    public void SetChoice(int filter, string? value) => _choice[filter] = value ?? "";

    public void Reset(IReadOnlyList<RecordFilterSpec> filters)
    {
        for (int i = 0; i < filters.Count; i++)
            Clear(i, filters[i]);
    }

    public void Clear(int filter, RecordFilterSpec spec)
    {
        _text[filter] = "";
        _low[filter] = "";
        _high[filter] = "";
        _choice[filter] = spec.Choices is { Length: > 0 } choices ? choices[0] : "";
    }
}

/// <summary>
/// Port of query_page.py's filtering and sorting behaviour:
/// comma separated text = OR-of-substrings, numeric inclusive bounds, choice dropdown,
/// and empty display values ("", "-", "—") always land at the bottom in both directions.
/// </summary>
internal static class RecordTableModel
{
    private static readonly string[] EmptyMarks = ["", "-", "—"];

    public static bool IsEmptyText(string? text) => EmptyMarks.Contains((text ?? "").Trim(), StringComparer.Ordinal);

    public static IReadOnlyList<int> Filter(RecordTable table, RecordFilterState state)
    {
        var visible = new List<int>(table.Rows.Count);
        for (int row = 0; row < table.Rows.Count; row++)
            if (Matches(table, state, row)) visible.Add(row);
        return visible;
    }

    private static bool Matches(RecordTable table, RecordFilterState state, int row)
    {
        for (int filter = 0; filter < table.Filters.Count; filter++)
        {
            var spec = table.Filters[filter];
            if (spec.Column < 0 || spec.Column >= table.Columns.Count) continue;
            string text = table.Rows[row].Texts.Length > spec.Column ? table.Rows[row].Texts[spec.Column] : "";
            if (spec.Label == "生涯")
            {
                string target = state.Text(filter).Trim();
                if (target.StartsWith('#'))
                {
                    if (!long.TryParse(target.AsSpan(1), out long id) || !table.Rows[row].People.Contains(id)) return false;
                    continue;
                }
                text = string.Join(" ", table.Rows[row].Texts.Skip(3));
            }
            bool match = spec.Kind switch
            {
                RecordFilterKind.Text => MatchesText(text, state.Text(filter).Trim()),
                RecordFilterKind.NumberRange => MatchesRange(table, row, spec.Column, state, filter),
                RecordFilterKind.Choice => MatchesChoice(text, state.Choice(filter), spec.Choices),
                _ => true
            };
            if (!match) return false;
        }
        return true;
    }

    private static bool MatchesText(string text, string raw)
    {
        if (raw.Length == 0) return true;
        string[] names = raw.Replace('，', ',').Replace(' ', ',')
            .Split(',', StringSplitOptions.RemoveEmptyEntries);
        return names.Length == 0 || names.Any(name => text.Contains(name, StringComparison.Ordinal));
    }

    private static bool MatchesRange(RecordTable table, int row, int column, RecordFilterState state, int filter)
    {
        string low = state.Low(filter).Trim();
        string high = state.High(filter).Trim();
        foreach (var (raw, isLow) in new[] { (low, true), (high, false) })
        {
            if (raw.Length == 0) continue;
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double bound))
                continue;
            double? value = NumericValue(table.Rows[row], column);
            if (value is null) return false;
            if (isLow && value.Value < bound) return false;
            if (!isLow && value.Value > bound) return false;
        }
        return true;
    }

    private static bool MatchesChoice(string text, string choice, string[]? choices)
    {
        choices ??= [];
        return choice.Length == 0 || (choices.Length > 0 && choice == choices[0]) ||
            text.Contains(choice, StringComparison.Ordinal);
    }

    private static double? NumericValue(RecordRow row, int column)
    {
        if (column < row.Numbers.Length && row.Numbers[column] is { } number &&
            number is not string and not bool)
        {
            try
            {
                return Convert.ToDouble(number, CultureInfo.InvariantCulture);
            }
            catch (Exception error) when (error is InvalidCastException or FormatException or OverflowException)
            {
                return null;
            }
        }
        if (column < row.Texts.Length && !IsEmptyText(row.Texts[column]) &&
            double.TryParse(row.Texts[column].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
            return parsed;
        return null;
    }

    /// <summary>
    /// Sort visible row indices by one column. Empty cells are appended at the end in ascending
    /// display order for both directions, matching _sort_by in query_page.py.
    /// </summary>
    public static IReadOnlyList<int> Sort(RecordTable table, IReadOnlyList<int> visible,
        int column, bool descending)
    {
        if (column < 0 || column >= table.Columns.Count) return visible;
        var nonEmpty = new List<int>();
        var empty = new List<int>();
        foreach (int row in visible)
        {
            string text = CellText(table.Rows[row], column).Trim();
            if (IsEmptyText(text)) empty.Add(row);
            else nonEmpty.Add(row);
        }

        bool allNumeric = nonEmpty.All(row => NumericValue(table.Rows[row], column) is not null);
        List<int> ordered;
        if (allNumeric)
        {
            var source = nonEmpty.Select(row => (Row: row, Value: NumericValue(table.Rows[row], column)!.Value));
            ordered = (descending ? source.OrderByDescending(item => item.Value)
                                  : source.OrderBy(item => item.Value))
                .Select(item => item.Row).ToList();
        }
        else
        {
            // The legacy fallback sorts the whole page by display text when key types are mixed.
            var source = nonEmpty.Select(row => (Row: row, Text: CellText(table.Rows[row], column)));
            ordered = (descending ? source.OrderByDescending(item => item.Text, StringComparer.Ordinal)
                                  : source.OrderBy(item => item.Text, StringComparer.Ordinal))
                .Select(item => item.Row).ToList();
        }
        ordered.AddRange(empty.OrderBy(row => CellText(table.Rows[row], column), StringComparer.Ordinal));
        return ordered;
    }

    /// <summary>First click on a header sorts ascending, repeated clicks on it flip direction.</summary>
    public static bool NextDescending(int column, int? previousColumn, bool previousDescending) =>
        previousColumn == column && !previousDescending;

    public static string CellText(RecordRow row, int column) =>
        column >= 0 && column < row.Texts.Length ? row.Texts[column] : "";

    /// <summary>Formatting helpers shared by the seven legacy pages.</summary>
    public static string DisplayNumber(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static string DisplayOrDash(long value) => value == 0 ? "-" : DisplayNumber(value);

    /// <summary>local_time in query_page.py: yyyy-MM-dd HH:mm (China time, minutes).</summary>
    public static string LocalTimeMinute(string? observedAtUtc) => LocalTime(observedAtUtc, "yyyy-MM-dd HH:mm");

    /// <summary>local_time in app.py/report_xlsx.py: yyyy-MM-dd HH:mm:ss (China time).</summary>
    public static string LocalTimeSecond(string? observedAtUtc) => LocalTime(observedAtUtc, "yyyy-MM-dd HH:mm:ss");

    private static string LocalTime(string? observedAtUtc, string format)
    {
        if (string.IsNullOrWhiteSpace(observedAtUtc)) return "";
        string text = observedAtUtc.Trim();
        bool explicitOffset = text.EndsWith('Z') || text.EndsWith('z') ||
            (text.Length > 16 && text.Contains('T') &&
             (text[^6] is '+' or '-' || text[^3] is '+' or '-'));
        if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var time))
            return observedAtUtc;
        // Python's fromisoformat keeps naive timestamps as machine-local time, so they do not
        // shift; only explicit UTC/offset values are converted to China time.
        return explicitOffset
            ? time.ToOffset(TimeSpan.FromHours(8)).ToString(format, CultureInfo.InvariantCulture)
            : time.DateTime.ToString(format, CultureInfo.InvariantCulture);
    }

    public static string ForceTag(long? forceId)
    {
        string[] emoji =
        [
            "🟥", "🟦", "🟩", "🟨", "🟪", "🟫", "⬛", "⬜", "🔴", "🔵", "🟢", "🟠",
            "🟣", "🟤", "⚫", "⚪", "🔶", "🔷",
        ];
        return forceId is > 0 ? emoji[(int)((forceId.Value - 1) % emoji.Length)] : "?";
    }

    /// <summary>_chain_text: first old force, then every new force, separated by " → ".</summary>
    public static string? ForceChain(IReadOnlyList<ForceChange> changes, IReadOnlyDictionary<long, string> forceNames)
    {
        if (changes.Count == 0) return null;
        var parts = new List<string> { ForceLabel(changes[0].OldForceId, forceNames) };
        foreach (var change in changes) parts.Add(ForceLabel(change.NewForceId, forceNames));
        return string.Join(" → ", parts);
    }

    /// <summary>label() in _chain_text: 0/absent = 在野, otherwise emoji + force name/势力N.</summary>
    public static string ForceLabel(long? forceId, IReadOnlyDictionary<long, string> forceNames)
    {
        if (forceId is null or 0) return "在野";
        return ForceTag(forceId) + ForceName(forceId.Value, forceNames);
    }

    /// <summary>force_meta.get(id, (f"势力{id}", 0))[0].</summary>
    public static string ForceName(long? forceId, IReadOnlyDictionary<long, string> forceNames)
    {
        if (forceId is null or 0) return "-";
        return forceNames.TryGetValue(forceId.Value, out string? name) && !string.IsNullOrWhiteSpace(name)
            ? name : $"势力{forceId.Value}";
    }
}
