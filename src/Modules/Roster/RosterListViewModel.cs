using System.Buffers.Binary;
using System.Globalization;

namespace LiKanhaiTools;

internal sealed class RosterListViewModel<T>(Func<T, int> id, Func<T, string> text) where T : class
{
    private readonly ListQuery<T> _query = new();
    public IReadOnlyList<T> Rows { get; private set; } = [];
    public T? Selected { get; private set; }
    public T? PendingTrait { get; private set; }

    public T StageTrait(Func<T> create, Action<T> append)
    {
        if (PendingTrait is { } existing) return existing;
        var row = create();
        PendingTrait = row;
        append(row);
        return row;
    }

    public void ClearPendingTrait() => PendingTrait = null;

    public void Officers(IEnumerable<T> source, string? search, int? restoreId)
    {
        string term = search?.Trim() ?? "";
        Rows = _query.Apply(source, row => SearchTerms.Contains(text(row), term));
        Selected = restoreId.HasValue ? Find(restoreId) : Rows.FirstOrDefault();
    }

    public void Traits(IEnumerable<T> source, string? search, int? selectedId, int? draftId, int? restoreId)
    {
        string term = search?.Trim() ?? "";
        Rows = _query.Apply(source, row => id(row) == draftId || SearchTerms.Numbered(id(row), text(row), term));
        Selected = restoreId.HasValue ? Find(restoreId) : Find(selectedId) ?? Rows.FirstOrDefault();
    }

    private T? Find(int? key) => key.HasValue ? Rows.FirstOrDefault(row => id(row) == key.Value) : null;
}

internal sealed class RosterEdits
{
    public bool IsBusy { get; private set; }

    private byte[]? _committed;
    private bool _publishing;

    public static int HeartValue(int? grade, int original) => grade switch
    {
        null => original,
        >= 1 and <= 5 => (grade.Value - 3) * 10,
        _ => throw new InvalidDataException("内心等级须为 1–5。")
    };

    public static IReadOnlyList<(int Id, string Name)> Doctrines { get; } =
        Array.AsReadOnly<(int, string)>([(0, "无"), (1, "王道"), (2, "霸道"), (3, "我道"), (4, "割据"), (5, "功名"), (6, "礼教")]);
    public static IReadOnlyList<int> HeartLevels { get; } = Array.AsReadOnly<int>([-20, -10, 0, 10, 20]);
    public static IReadOnlyList<int> HeartSlots { get; } = Array.AsReadOnly<int>([0, 1, 2, 6, 7, 8, 9, 10, 11]);
    public static int[] HeartDefaults() => [0, 0, 0, 20, 0, 0, 0, 0, 0, 0, 0, 0];
    public static int HeartMaterial(int[] values) => Array.IndexOf(values, 20, 3, 3) - 3;
    public static uint InitialFormations(uint original, bool isNew) =>
        (isNew ? original | 2u : original) & FormationBits;
    public static uint FormationBit(int index) => index is >= 0 and < FormationCount
        ? 1u << (index + 1) : throw new InvalidDataException("阵型编号无效。");

    public static bool ConfirmDelete(bool custom, bool readOnly, Func<bool> current, Func<bool> confirm) =>
        custom && !readOnly && current() && confirm() && current();

    public string? CommitTrait(TraitDraft draft, byte[] original, int? id, string? name,
        Action guard, Action<byte[]> write, Func<string?> reload, Action notify)
    {
        if (!draft.Changed(original)) return null;
        return Commit(original, () => SaveTrait(draft, id, name, guard, write), () =>
        {
            draft.Reset(original);
            string? error;
            try { error = reload(); }
            finally { notify(); }
            if (error is not null) return "已保存，重新载入失败。" + error;
            return name is null ? "个性改动已保存。" : $"已保存 {id:D4}「{name}」。可在武将编辑中选择。";
        });
    }

    public string? CommitOfficer(byte[] original, IEnumerable<Action<byte[]>> changes, Func<byte[], byte[]>? heart,
        Action guard, Action<byte[]> write, Action saved) =>
        Commit(original, () => SaveOfficer(original, changes, heart, guard, write), () => { saved(); return null; });

    private string? Commit(byte[] original, Action submit, Func<string?> publish)
    {
        if (_publishing || IsBusy) return "正在保存，请稍候。";
        if (ReferenceEquals(_committed, original)) return "已保存，请重新载入后再编辑。";
        _publishing = true;
        try
        {
            try { submit(); }
            catch (Exception error) { return error.Message; }
            _committed = original;
            try { return publish(); }
            catch (Exception error) { return "已保存，刷新失败。" + error.Message; }
        }
        finally { _publishing = false; }
    }

    public static T CreateTrait<T>(TraitDraft draft, bool custom, Func<T> create,
        Func<T, (int Offset, int Id)> address)
    {
        if (!custom) throw new InvalidOperationException("只能新建自建个性。");
        var entry = create();
        var (offset, id) = address(entry);
        draft.Create(offset, id);
        return entry;
    }

    public static byte Number(string label, string text, int min, int max)
    {
        if (!byte.TryParse(text, out var value) || value < min || value > max)
            throw new InvalidDataException($"{label}须为 {min}–{max} 的整数。");
        return value;
    }

    public static ushort Word(string label, string text, int max)
    {
        if (!ushort.TryParse(text, out var value) || value > max)
            throw new InvalidDataException($"{label}须为 0–{max} 的整数。");
        return value;
    }

    public static string Text(string label, string text, bool required)
    {
        string value = text.Trim();
        if (required && value.Length == 0) throw new InvalidDataException($"请填写{label}。");
        return value;
    }

    public static Action<byte[]> TextEdit(string label, string text, string initial, bool required, int offset,
        int length, Action<byte[], int, int, string> put) => data =>
    {
        var value = Text(label, text, required);
        if (text != initial) put(data, offset, length, value);
    };

    public static Action<byte[]> NumericEdit(string label, string text, string initial, int offset,
        int min, int max, bool wide = false) => data =>
    {
        // 范围外的旧值原样保留，仅校验新输入。
        if (text == initial) return;
        if (wide) PutWord(data, offset, Word(label, text, max));
        else data[offset] = Number(label, text, min, max);
    };

    public static Action<byte[]> ChoiceEdit(string label, int? id, int offset, bool wide) => data =>
    {
        if (!id.HasValue) throw new InvalidDataException($"请选择{label}。");
        if (wide) PutWord(data, offset, id.Value);
        else data[offset] = checked((byte)id.Value);
    };

    public static Action<byte[]> DerivedType(int offset, int derived, byte initial) => data =>
    {
        if (data[offset] != initial)
            data[derived] = data[offset] is >= 1 and <= 13 ? data[offset] : (byte)0;
    };

    public static Action<byte[]> NewOfficer(int at, int id) => data =>
    {
        if (id is < 3001 or > 3150) throw new InvalidDataException("自建武将槽位无效。");
        PutWord(data, at, id);
        PutWord(data, at + 2, 4);
    };

    public static Action<byte[]> Relations(int offset, int[] original, int[] selected, int capacity) => data =>
    {
        if (original.AsSpan().SequenceEqual(selected)) return;
        if (selected.Length > capacity) throw new InvalidDataException("已超过人物关系数量上限。");
        for (int i = 0; i < capacity; i++)
            PutWord(data, offset + i * 2, i < selected.Length ? selected[i] : 0);
    };

    public const int FormationCount = 10;
    public const uint FormationBits = (1u << (FormationCount + 1)) - 2;

    public static Action<byte[]> Formations(int offset, uint original, uint selected) => data =>
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset),
            (original & ~FormationBits) | (selected & FormationBits));

    private static void PutWord(byte[] data, int offset, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), checked((ushort)value));

    public static Action<byte[]> HeartGrade(int offset, int value) => data =>
        PutWord(data, offset, unchecked((ushort)value));

    public static Func<byte[], byte[]> Heart(bool enabled, int? material, int[]? saved, int[] edited,
        int entry, Func<byte[], int, int[], byte[]> write) => bytes =>
    {
        if (!enabled) return bytes;
        if (material is not (>= 0 and <= 2)) throw new InvalidDataException("请选择物资偏好。");
        if (entry is < 3001 or > 3150 || edited.Length != 12)
            throw new InvalidDataException("自建武将槽位或内心数量无效。");
        var values = (int[])edited.Clone();
        Array.Clear(values, 3, 3);
        values[3 + material.Value] = 20;
        if (saved is not null && saved.AsSpan().SequenceEqual(values)) return bytes;
        return write(bytes, entry, values);
    };

    public static object ReadTrait(byte[] data, int at, int size, int bit, bool hex, bool choice,
        Func<byte[], int, int, string> decode)
    {
        var span = data.AsSpan(at, size);
        if (bit >= 0) return (span[0] >> bit) & 1;
        if (hex) return $"0x{span[0]:X2}";
        if (choice) return (int)span[0];
        return size switch
        {
            2 => BinaryPrimitives.ReadInt16LittleEndian(span).ToString(),
            4 => BinaryPrimitives.ReadInt32LittleEndian(span).ToString(),
            _ => decode(data, at, size)
        };
    }

    public static void SetTrait(byte[] data, int at, int size, string label, int bit, bool hex, bool choice,
        object value, Action<byte[], int, int, string> putText)
    {
        var span = data.AsSpan(at, size);
        if (bit >= 0)
        {
            if (bit > 7 || value is not int flag || flag is < 0 or > 1)
                throw new InvalidDataException("标志只能为 0 或 1。");
            span[0] = (byte)((span[0] & ~(1 << bit)) | (flag << bit));
        }
        else if (choice && value is int id) span[0] = checked((byte)id);
        else if (value is string raw)
        {
            WriteTraitValue(span, size, label, hex, raw.Trim(), putText);
        }
    }

    private static void WriteTraitValue(Span<byte> span, int size, string label, bool hex, string text,
        Action<byte[], int, int, string> putText)
    {
        if (hex)
        {
            string digits = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text[2..] : text;
            if (!byte.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte mask))
                throw new InvalidDataException("适用标志须为两位十六进制数。");
            span[0] = mask;
        }
        else if (size == 2)
        {
            if (!short.TryParse(text, out short small)) throw new InvalidDataException("请输入 -32768 到 32767 的整数。");
            BinaryPrimitives.WriteInt16LittleEndian(span, small);
        }
        else if (size == 4)
        {
            if (!int.TryParse(text, out int large)) throw new InvalidDataException("请输入 32 位有符号整数。");
            BinaryPrimitives.WriteInt32LittleEndian(span, large);
        }
        else
        {
            if (label == "名称" && text.Length == 0) throw new InvalidDataException("名称不能为空。");
            // 编码失败不能清空当前草稿字段。
            var field = span.ToArray();
            putText(field, 0, size, text);
            field.CopyTo(span);
        }
    }

    public void SaveTrait(TraitDraft draft, int? id, string? name, Action guard, Action<byte[]> save)
    {
        if (id.HasValue && string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("请给新建个性填写名称。");
        Submit(guard, draft.Snapshot, save);
    }

    public void SaveOfficer(byte[] original, IEnumerable<Action<byte[]>> edits, Func<byte[], byte[]>? heart,
        Action guard, Action<byte[]> save) => Submit(guard, () =>
    {
        byte[] bytes = (byte[])original.Clone();
        foreach (var apply in edits) apply(bytes);
        return heart?.Invoke(bytes) ?? bytes;
    }, save);

    private void Submit(Action guard, Func<byte[]> prepare, Action<byte[]> save)
    {
        if (IsBusy) throw new InvalidOperationException("正在保存，请稍候。");
        IsBusy = true;
        try
        {
            guard();
            save(prepare());
        }
        finally { IsBusy = false; }
    }
}

internal sealed class PortraitSelection
{
    private readonly LatestRequest _request = new();
    private CancellationTokenSource? _pending;

    public void Clear()
    {
        _request.Invalidate();
        _pending?.Cancel();
    }

    public async Task ShowAsync<T>(string? directory, string? root, string name, int id,
        Func<string, T?> read, Action<T, bool> publish, Action<Exception> error) where T : class
    {
        Clear();
        long version = _request.Begin();
        using var pending = _pending = new CancellationTokenSource();
        try
        {
            var match = await Task.Run(() => Find(directory, root, name, id, read, pending.Token));
            if (_request.Current(version) && match.Image is not null) publish(match.Image, match.ByName);
        }
        catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (_request.Current(version)) error(ex);
        }
        finally
        {
            if (ReferenceEquals(_pending, pending)) _pending = null;
        }
    }

    private static (T? Image, bool ByName) Find<T>(string? directory, string? root, string name, int id,
        Func<string, T?> read, CancellationToken stop) where T : class
    {
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return default;
        string? sibling = root is null ? null : Path.GetDirectoryName(root);
        string? searchTool = sibling is null ? null : Path.Combine(sibling, "曲海金戈_武将搜索器",
            "曲海金戈_武将搜索器", "曲海金戈武将搜索器", "images");
        string? local = root is null ? null : Path.Combine(root, "立绘");
        foreach (string folder in new[] { directory, local, searchTool }.OfType<string>())
        foreach (string key in new[] { id.ToString(), name })
        foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                if (read(Path.Combine(folder, key + extension)) is T image) return (image, key == name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FormatException)
            {
                // 单张图片不可用时继续尝试其他扩展名和目录。
            }
        }
        return default;
    }
}

internal sealed class OfficerRemoval
{
    private (int Id, int Offset)? target;
    public bool Pending => target.HasValue;
    public bool Matches(int id, int offset) => target == (id, offset);

    public void Stage(int id, int offset)
    {
        if (Pending) throw new InvalidOperationException("请先保存或撤销上次删除。");
        if (id is < 3001 or > 3150 || offset != (id - 3001) * 1153)
            throw new InvalidDataException("自建武将编号与位置不符。");
        target = (id, offset);
    }

    public void Undo() => target = null;
}
