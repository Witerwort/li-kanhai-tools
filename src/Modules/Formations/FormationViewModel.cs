using System.Text.Json;

namespace LiKanhaiTools;

internal sealed record FormationRow(int Id, string Name, string Pinyin, string Role,
        Dictionary<string, string> Values, bool InitiallyRanged)
    {
        public bool IsRanged { get; set; } = InitiallyRanged;
    }

internal sealed class FormationViewModel(IFormationStore store, Func<string, FormationCopyPlan> prepareCopy) : ObservableState
{
    public FormationViewModel(IFormationStore store) : this(store, store.PrepareCopy) { }

    private IFormationDocument? _document;
    public EditorSession<string> History { get; } = new();
    public FormationRow[] Rows { get; private set; } = [];
    public bool Ready => _document is not null;
    private bool _requiresReload;
    private string _requestedPath = "";
    private bool _isBusy;

    public string RequestedPath
    {
        get => _requestedPath;
        set
        {
            if (Set(ref _requestedPath, value ?? "")) NotifyAvailability();
        }
    }

    public bool CanReload => !IsBusy && NormalizePath(RequestedPath).Length > 0;
    public bool CanSave => !IsBusy && Ready && !_requiresReload && PathMatches;
    private bool PathMatches => string.Equals(NormalizePath(RequestedPath), Path, StringComparison.Ordinal);
    private static string NormalizePath(string path) => path.Trim().Trim('"');

    public string Path => _document?.InputPath ?? "";
    public string Description => _document is null ? "尚未加载共享剧本。" :
        _requiresReload ? $"读取失败，保留 {System.IO.Path.GetFileName(Path)} 的草稿。请重新载入后再保存。" :
        !PathMatches ? $"当前编辑 {System.IO.Path.GetFileName(Path)}。请载入新路径，或恢复当前路径后保存。" :
        $"{System.IO.Path.GetFileName(Path)} · {_document.ByteCount:N0} 字节";

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (Set(ref _isBusy, value)) NotifyAvailability();
        }
    }

    private void NotifyAvailability()
    {
        Notify(nameof(CanSave));
        Notify(nameof(CanReload));
        Notify(nameof(Description));
    }

    private void BeginOperation()
    {
        if (IsBusy) throw new InvalidOperationException("阵型正在读写，请稍后重试。");
        IsBusy = true;
    }

    // 由 UI 发起。两个选择器在调用方上下文执行，任一返回 null 即取消。
    public async Task<string?> CopyAsync(Func<string?> selectInput, Func<string, string?> selectOutput)
    {
        BeginOperation();
        try
        {
            string? input = selectInput();
            if (input is null) return null;
            var plan = await Task.Run(() => prepareCopy(input));
            string? output = selectOutput(input);
            if (output is null) return null;
            return await Task.Run(() => FormationCopy.WriteCopy(input, output, plan.Bytes, plan.Report));
        }
        finally
        {
            IsBusy = false;
        }
    }

    public bool ConfirmDiscard(Func<bool> commit, Func<bool> confirm)
    {
        if (!Ready) return true;
        bool valid = commit();
        Capture();
        return (valid && !History.IsDirty) || confirm();
    }

    public bool PrepareLoad(string path, Func<bool> commit, Func<bool> confirm)
    {
        if (IsBusy) return false;
        RequestedPath = path;
        return ConfirmDiscard(commit, confirm);
    }

    public async Task LoadAsync(string path)
    {
        BeginOperation();
        try
        {
            _requiresReload = true;
            RequestedPath = path;
            string input = NormalizePath(RequestedPath);
            if (input.Length == 0) throw new InvalidOperationException("请先选择 fixdataex.s14 文件。");
            var loaded = Project(await Task.Run(() => store.Load(input)));
            History.Load(loaded.Snapshot);
            Accept(loaded);
        }
        finally { IsBusy = false; }
    }

    private sealed record Loaded(IFormationDocument Document, FormationRow[] Rows, string Snapshot);

    private static Loaded Project(IFormationDocument source)
    {
        var rows = source.Formations.OrderBy(record => record.PhysicalIndex).Select(record => new FormationRow(
                record.Id, record.Name, record.Pinyin, record.Role,
                record.Values.Where(pair => pair.Key != "ranged")
                    .ToDictionary(pair => pair.Key, pair => FormationFields.Format(pair.Key, pair.Value)),
                record.Values["ranged"] == 1)).ToArray();
        return new Loaded(source, rows, JsonSerializer.Serialize(rows));
    }

    private void Accept(Loaded loaded)
    {
        _document = loaded.Document;
        Rows = loaded.Rows;
        RequestedPath = loaded.Document.InputPath;
        _requiresReload = false;
        Notify(nameof(Rows));
    }

    public void Capture()
    {
        if (Ready && !History.IsBusy) History.Change(JsonSerializer.Serialize(Rows));
    }

    public void Undo()
    {
        if (IsBusy) return;
        Capture();
        if (!History.CanUndo) return;
        History.Undo();
        Rows = JsonSerializer.Deserialize<FormationRow[]>(History.Current)!;
        Notify(nameof(Rows));
    }

    public async Task<int> SaveAsync()
    {
        BeginOperation();
        try { return await SaveCoreAsync(); }
        finally { IsBusy = false; }
    }

    private void EnsureSaveTarget()
    {
        if (_requiresReload || !PathMatches)
            throw new InvalidOperationException("请先重新载入当前路径的阵型，再保存修改。");
    }

    private async Task<int> SaveCoreAsync()
    {
        var document = _document ?? throw new InvalidOperationException("请先载入阵型。");
        EnsureSaveTarget();
        Capture();
        var edits = Validate(document, Rows);
        int changed = 0;
        Loaded? saved = null;
        await History.SaveAsync(async _ =>
        {
            changed = await Task.Run(() =>
            {
                // 历史记录通知可能触发路径修改，写入前再次核对。
                EnsureSaveTarget();
                return store.Save(document, edits);
            });
            _requiresReload = true;
            try
            {
                saved = Project(await Task.Run(() => store.Load(document.InputPath)));
                VerifyReadback(document, saved.Document, edits);
                return saved.Snapshot;
            }
            catch (Exception error)
            {
                throw new IOException("已写入，但重新读取失败。请重新载入后核对文件。", error);
            }
        });
        Accept(saved!);
        return changed;
    }

    private static void VerifyReadback(IFormationDocument expected, IFormationDocument actual,
        Dictionary<int, IReadOnlyDictionary<string, int>> edits)
    {
        if (actual.InputPath != expected.InputPath || actual.ByteCount != expected.ByteCount ||
            actual.Formations.Count != expected.Formations.Count)
            throw new InvalidDataException("回读的剧本路径、长度或阵型数不符。");
        var rows = actual.Formations.ToDictionary(row => row.Id);
        foreach (var row in expected.Formations)
        {
            if (!rows.TryGetValue(row.Id, out var saved) || saved.PhysicalIndex != row.PhysicalIndex ||
                saved.Name != row.Name || saved.Pinyin != row.Pinyin || saved.Role != row.Role ||
                saved.Values.Count != row.Values.Count)
                throw new InvalidDataException($"回读的阵型 {row.Id} 不符。");
            foreach (var (field, original) in row.Values)
            {
                int value = edits[row.Id].GetValueOrDefault(field, original);
                if (!saved.Values.TryGetValue(field, out int result) || result != value)
                    throw new InvalidDataException($"回读的阵型 {row.Id} 字段 {field} 不符。");
            }
        }
    }

    private Dictionary<int, IReadOnlyDictionary<string, int>> Validate(IFormationDocument document,
        IEnumerable<FormationRow> rows)
    {
        var edits = new Dictionary<int, IReadOnlyDictionary<string, int>>();
        foreach (FormationRow row in rows)
        {
            var values = new Dictionary<string, int>();
            var original = document.Formations.Single(record => record.Id == row.Id);
            foreach (var field in row.Values)
            {
                if (!TryParseField(field.Key, field.Value, out int value))
                    throw new InvalidOperationException($"阵型 {row.Name} 的{store.Label(field.Key)}超出可保存范围。");
                if (field.Value.Trim() != FormationFields.Format(field.Key, original.Values[field.Key]))
                    values.Add(field.Key, value);
            }
            if (row.IsRanged != (original.Values["ranged"] == 1))
                values.Add("ranged", row.IsRanged ? 1 : 0);
            edits.Add(row.Id, values);
        }

        return edits;
    }

    internal bool TryParseField(string field, string text, out int value) =>
        int.TryParse(FormationFields.Normalize(field, text), out value) &&
        store.Valid(field, value) && FormationFields.InRange(field, value);

}
