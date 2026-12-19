using System.Globalization;

namespace LiKanhaiTools;

internal sealed class RegionViewModel(Func<string, string?, Task<RegionIncomeDocument>> load,
    Func<RegionIncomeDocument, string, Task<RegionIncomeDocument>> save) : ObservableState
{
    public RegionViewModel(IRegionStore store) : this(store.LoadAsync, store.SaveAsync) { }

    private string _search = "";
    private int _city;
    public RegionIncome? Selected { get; private set; }
    public IReadOnlyList<RegionIncome> Filtered { get; private set; } = [];
    public bool InputValid { get; private set; } = true;
    public bool CanEdit => !IsBusy && Selected is not null;
    public bool CanCompare => Document is not null && InputValid && !IsBusy;
    public bool CanSave => CanCompare && Dirty;
    public bool CanBatch => CanCompare && Filtered.Count > 0;
    public bool CanResetAll => !IsBusy && Dirty;
    public bool HasPendingChanges => Dirty || !InputValid;
    public bool Select(int id) =>
        Document?.Regions.FirstOrDefault(row => row.Id == id) is { } row && SelectRow(row);

    public bool SelectRow(RegionIncome row)
    {
        if (!CanCompare || !Document!.Regions.Contains(row)) return false;
        Selected = row;
        return true;
    }

    public bool Edit(RegionIncome row, string gold, string food, string troops)
    {
        if (!CanEdit || !ReferenceEquals(Selected, row)) return false;
        if (!Number(gold, out int g) || !Number(food, out int f) || !Number(troops, out int t))
        {
            InputValid = false;
            return false;
        }
        InputValid = true;
        return Change(row, g, f, t);
    }

    private readonly ListQuery<RegionIncome> _query = new();
    private readonly RegionHistory _history = new();
    public RegionIncomeDocument? Document { get; private set; }
    public bool IsBusy { get; private set; }
    public bool CanUndo => !IsBusy && _history.Count > 0;
    public bool Dirty => Document?.ChangedCount > 0;

    public Task<RegionIncomeDocument> LoadAsync(string path, string? mapOverride) =>
        ReplaceAsync(() => load(path, mapOverride), false);

    public Task<RegionIncomeDocument> SaveAsync(string path)
    {
        if (!CanSave || Document is not { } source) throw new InvalidOperationException("没有可保存的府域修改。");
        if (!string.Equals(path, source.Path, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("当前府域文件已变化，请重新载入。");
        return ReplaceAsync(() => save(source, source.Path), true);
    }

    private async Task<RegionIncomeDocument> ReplaceAsync(Func<Task<RegionIncomeDocument>> operation, bool saving)
    {
        if (IsBusy) throw new InvalidOperationException("府域操作尚未结束。");
        IsBusy = true;
        try
        {
            Notify(nameof(IsBusy));
            int? selected = saving ? Selected?.Id : null;
            var next = await operation();
            if (next.Regions.Count == 0 || next.Regions.Select(row => row.Id).Distinct().Count() != next.Regions.Count)
                throw new InvalidDataException("府域列表为空或包含重复编号。");
            Document = next;
            Selected = selected.HasValue ? next.Regions.FirstOrDefault(row => row.Id == selected) : next.Regions[0];
            InputValid = true;
            if (!saving) { _search = ""; _city = 0; }
            Filtered = Query(_search, _city);
            _history.Clear();
            Notify(nameof(Document));
            return next;
        }
        finally
        {
            IsBusy = false;
            Notify(nameof(IsBusy));
            Notify(nameof(CanUndo));
        }
    }

    public List<RegionIncome> Filter(string query, int city)
    {
        if (IsBusy) return Filtered.ToList();
        _search = query.Trim();
        _city = city;
        Filtered = Query(_search, _city);
        return Filtered.ToList();
    }

    private List<RegionIncome> Query(string query, int city) =>
        _query.Apply(Document?.Regions ?? [], r =>
            RegionRules.Matches(r.Id, r.Name, r.CityId, r.CityName, city, query.Trim())).ToList();

    public static bool Number(string text, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value is >= 0 and <= ushort.MaxValue;

    public bool Change(RegionIncome row, int gold, int food, int troops)
    {
        if (Document is null || IsBusy || !InputValid || !Document.Regions.Contains(row) ||
            (uint)gold > ushort.MaxValue || (uint)food > ushort.MaxValue || (uint)troops > ushort.MaxValue ||
            (row.Gold, row.Food, row.Troops) == (gold, food, troops)) return false;
        Remember();
        (row.Gold, row.Food, row.Troops) = (gold, food, troops);
        return true;
    }

    private static bool ContainsTarget(RegionIncomeDocument document, RegionIncome? row) =>
        row is null || document.Regions.Contains(row);

    public void Reset(RegionIncome? row = null)
    {
        if (IsBusy || Document is null || !ContainsTarget(Document, row)) return;
        if (row is null || ReferenceEquals(row, Selected)) InputValid = true;
        if (!(row?.IsChanged ?? Dirty)) return;
        Remember();
        if (row != null) row.Reset();
        else foreach (var region in Document.Regions) region.Reset();
    }

    public (int Count, string Message) ApplyBatch(IReadOnlyList<RegionIncome> rows, string[] fields, bool percent)
    {
        if (!CanBatch || !rows.SequenceEqual(Filtered))
            return (0, "府域范围已失效，请重新筛选。");
        if (fields.Length != 3) throw new ArgumentException("须提供金、粮、兵三个输入。", nameof(fields));
        var inputs = new int?[3];
        for (int i = 0; i < fields.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(fields[i])) continue;
            if (!Number(fields[i], out int value)) return (0, "批量参数须为0–65535的整数，留空才表示不修改。");
            inputs[i] = value;
        }
        if (inputs.All(v => v is null)) return (0, "请至少填写一项批量参数。");
        return ApplyPlan(RegionBatch.Plan(rows, inputs, percent));
    }

    private (int Count, string Message) ApplyPlan(IReadOnlyList<RegionBatch>? planned)
    {
        if (planned is null) return (0, "批量结果超出0–65535，未应用任何修改。请减小百分比。");
        if (planned.Count == 0) return (0, "筛选范围内的数值没有变化。");
        Remember();
        foreach (var edit in planned) edit.Apply();
        return (planned.Count, $"已暂存{planned.Count}府的批量修改，可撤销；点击保存写入剧本。");
    }

    public void Remember()
    {
        if (IsBusy || Document is null) throw new InvalidOperationException("府域未就绪。");
        _history.Remember(Document.Regions);
        Notify(nameof(CanUndo));
    }

    public bool Undo()
    {
        bool restored = CanUndo && _history.Restore();
        if (restored) InputValid = true;
        Notify(nameof(CanUndo));
        return restored;
    }
}
