using System.Text.Json;

namespace LiKanhaiTools;

// 历史快照可以共享已验证的图像，外部只能读到副本。重复导入相同内容不会新增撤销步骤。
internal sealed class TacticImage : IEquatable<TacticImage>
{
    private readonly byte[] _bytes;

    public TacticImage(byte[] bytes) => _bytes = bytes.ToArray();
    public byte[] Copy() => _bytes.ToArray();
    public bool Equals(TacticImage? other) =>
        ReferenceEquals(this, other) || (other is not null && _bytes.AsSpan().SequenceEqual(other._bytes));
    public override bool Equals(object? obj) => obj is TacticImage other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(_bytes);
        return hash.ToHashCode();
    }
}

internal sealed record TacticSnapshot(string Fields, bool Keep, bool Title, int Palette, int Effect, TacticImage? Source)
{
    public byte[]? Image => Source?.Copy();
    public TacticDraft Draft => JsonSerializer.Deserialize<TacticDraft>(Fields)!;
    public static TacticSnapshot From(TacticDraft draft, bool keep, bool title, int palette, int effect, byte[]? image) =>
        new(JsonSerializer.Serialize(draft), keep, title, palette, effect, image is null ? null : new TacticImage(image));
}

internal readonly record struct TacticEffectState(
    bool AmountEnabled, bool DurationEnabled, bool RangeEnabled, bool AmountVisible, bool DurationVisible);

internal sealed class TacticDocumentStore(ITacticStore validation, Func<string, Task<TacticFile>> load,
    Func<TacticFile, int, TacticDraft> read, Func<TacticFile, TacticDraft, bool, Task> save,
    Func<TacticFile, int, Task> delete) : ITacticStore
{
    public IReadOnlyList<string> Errors(TacticDraft draft, bool keep) => validation.Errors(draft, keep);
    public TacticDraft Read(TacticFile file, int id) => read(file, id);
    public Task<TacticFile> LoadAsync(string path) => load(path);
    public Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TitleOptions? title) => save(file, draft, keep);
    public Task DeleteAsync(TacticFile file, int slot) => delete(file, slot);
}

internal sealed record TacticSelection(TacticFile File, int Slot, TacticDraft Original, TacticDraft Fields)
{
    public bool ApplyTexture => Original.Category == 0;
}

internal readonly record struct TacticEffectInput(int? Id, double? Amount, double? Duration, int? Range)
{
    public int AmountOr(int fallback) => TacticInput.Number(Amount, 0, 255, fallback);

    // The serialized draft retains the byte range. The editor and summary display at most 63 days.
    public int Days => TacticInput.Number(Duration, 0, 255, 0);
    public string Summary => Id is null or 0 ? "无" :
        TacticCatalog.EffectSummary(Id.Value, AmountOr(0), TacticInput.Number(Duration, 0, 63, 0), Range ?? 0);
}

internal sealed record TacticFields(int? Slot = null, int? Template = null, string? Name = null,
    string? Pinyin = null, int? Category = null, int? Ability = null, bool TargetBase = false,
    TacticEffectInput First = default, TacticEffectInput Second = default);

internal sealed class TacticReloadException(Exception error)
    : InvalidOperationException("已写入，重新读取失败，请手动重新载入。" + error.Message, error);

internal sealed partial class TacticViewModel(ITacticStore store,
    Func<string, Task<TacticFile>> readTitleFile,
    Func<string, string, TitleOptions, Task> exportPng,
    Func<TacticFile, int, string, TitleOptions, Task<string>> writeTexture)
{
    public TacticViewModel(ITacticStore store)
        : this(store, store.LoadAsync, store.ExportPngAsync, store.WriteTextureAsync) { }

    private bool _editing;
    private TacticSelection? _selection;
    public bool RequiresReload { get; private set; }
    public bool IsBusy => _editing || IsOutputBusy || History.IsBusy;
    public bool IsOutputBusy { get; private set; }

    // Initial controls select both effects. An empty selection in an existing draft means "none".
    public static TacticDraft InitialFields() => new() { Effect2Id = 23 };

    public static TacticDraft BuildDraft(TacticFields fields)
    {
        var draft = CreateDraft(fields);
        draft.Category = fields.Category ?? draft.Category;
        draft.Ability = fields.Ability ?? draft.Ability;
        draft.Effect1Value = fields.First.AmountOr(draft.Effect1Value);
        draft.Effect2Value = fields.Second.AmountOr(draft.Effect2Value);
        return draft;
    }

    private static TacticDraft CreateDraft(TacticFields fields) => new()
    {
        SlotId = fields.Slot ?? 0,
        BaseTacticId = fields.Template ?? 0,
        Name = fields.Name?.Trim() ?? "",
        Pinyin = fields.Pinyin?.Trim() ?? "",
        CanTargetBase = fields.TargetBase,
        Effect1Id = fields.First.Id ?? 0,
        Effect2Id = fields.Second.Id ?? 0,
        Effect1Duration = fields.First.Days,
        Effect2Duration = fields.Second.Days,
        Effect1Range = fields.First.Range ?? 0,
        Effect2Range = fields.Second.Range ?? 0
    };

    public bool EditAppearance(bool rename, bool loaded, bool applyTexture)
    {
        if (IsBusy) return applyTexture;
        if (rename) _preview.Invalidate();
        else UseGeneratedTitle();
        return rename || loaded || applyTexture;
    }

    private void EnsureIdle()
    {
        if (IsBusy) throw new InvalidOperationException("战法正在读写，请稍候。");
    }

    // 对话框和字体检测也在互斥范围内。使用 UI 调用者的同步上下文。
    private async Task<T> OutputAsync<T>(Func<Task<T>> execute)
    {
        EnsureIdle();
        IsOutputBusy = true;
        try { return await execute(); }
        finally { IsOutputBusy = false; }
    }

    public Task<string?> ExportPngAsync(string input, string palette, string effect,
        Func<Task<string?>> font, Func<string, string?> select, string? sourcePath = null) => OutputAsync<string?>(async () =>
    {
        string name = TacticInput.Name(input);
        string? target = select(TacticInput.SafeFileName($"战法-{name}-{palette}-{effect}.png"));
        if (target is null) return null;
        if (!string.Equals(Path.GetExtension(target), ".png", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("请使用 .png 扩展名导出图片。");
        if (!string.IsNullOrWhiteSpace(sourcePath) &&
            string.Equals(Path.GetFullPath(target), Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("导出目标不能覆盖已载入的共享剧本。");
        // 导出沿用文字生成规则，即便草稿中另有导入图。
        await exportPng(target, name, new TitleOptions(palette, await font(), null, effect));
        return target;
    });

    public Task<string?> SaveTextureAsync(TacticFile file, int slot, string palette, string effect,
        Func<Task<string?>> font, Func<int, string, bool> confirm, Func<bool> current) =>
        OutputAsync(() => WriteTextureAsync(file, slot, palette, effect, font, confirm, current));

    public Task<(string Path, T Image)?> SaveTextureAndReadAsync<T>(TacticFile file, int slot,
        string palette, string effect, Func<Task<string?>> font, Func<int, string, bool> confirm,
        Func<bool> current, Func<string, int, Task<T?>> read) where T : class =>
        OutputAsync<(string Path, T Image)?>(async () =>
        {
            var path = await WriteTextureAsync(file, slot, palette, effect, font, confirm, current);
            if (path is null) return null;
            try
            {
                if (!current()) throw new InvalidOperationException("当前战法已变更。");
                var image = await read(file.Path, slot);
                if (!current()) throw new InvalidOperationException("当前战法已变更。");
                if (image is null) throw new InvalidDataException("未找到已写入的标题图。");
                return (path, image);
            }
            catch (Exception error)
            {
                RequiresReload = true;
                throw new TacticReloadException(error);
            }
        });

    private async Task<string?> WriteTextureAsync(TacticFile file, int slot, string palette, string effect,
        Func<Task<string?>> font, Func<int, string, bool> confirm, Func<bool> current)
    {
        EnsureWritable();
        void CheckSelection()
        {
            if (slot != Slot || (_selection is not null && !ReferenceEquals(file, _selection.File)) || !current()) throw new InvalidOperationException("请核对路径、文档和槽位后再写入。");
        }

        CheckSelection();
        var image = ImportedTitle;
        var bytes = file.Bytes.ToArray();
        string name = StoredName(file, bytes, slot, await readTitleFile(file.Path));
        CheckSelection();
        if (!confirm(slot, name)) return null;
        CheckSelection();
        string? fontPath = image is null ? await font() : null;
        CheckSelection();
        var confirmed = await readTitleFile(file.Path);
        if (StoredName(file, bytes, slot, confirmed) != name)
            throw new InvalidOperationException("战法名称已变化，请重新载入后再写入。");
        CheckSelection();
        return await writeTexture(confirmed, slot, name, new TitleOptions(palette, fontPath, image, effect));
    }

    private static string StoredName(TacticFile opened, byte[] bytes, int slot, TacticFile loaded)
    {
        var item = loaded.Slots.SingleOrDefault(candidate => candidate.Id == slot);
        if (item is null || string.IsNullOrWhiteSpace(item.Name) || item.Name == $"战{slot}")
            throw new InvalidOperationException("请先保存此槽位的战法名称。");
        if (!string.Equals(opened.Path, loaded.Path, StringComparison.OrdinalIgnoreCase) ||
            !bytes.AsSpan().SequenceEqual(loaded.Bytes) ||
            opened.Slots.SingleOrDefault(candidate => candidate.Id == slot)?.Name != item.Name)
            throw new InvalidOperationException("共享剧本已变化，请重新载入后再写入。");
        return item.Name;
    }

    public EditorSession<TacticSnapshot> History { get; } = new();
    private readonly LatestRequest _preview = new();
    private TacticImage? _source;
    public long PreviewVersion { get; private set; }
    public bool IsPreviewCurrent(long version) => !HasImportedTitle && _preview.Current(version);
    public bool HasImportedTitle => _source is not null;
    public byte[]? ImportedTitle => _source?.Copy();
    public int? Slot { get; private set; }

    // null 是列表尚未选中，只有显式选择“无”(0) 才关闭范围。
    internal static TacticEffectState EffectState(int? effectId)
    {
        int id = effectId ?? 0;
        bool duration = TacticCatalog.RequiresDuration(id);
        return new TacticEffectState(
            AmountEnabled: id != 0 && !TacticCatalog.IsStatusEffect(id),
            DurationEnabled: id != 0 && duration,
            RangeEnabled: effectId != 0,
            AmountVisible: TacticCatalog.HasEffectAmount(id),
            DurationVisible: duration);
    }

    // 仅用于切换效果。current 是控件中的天数（0–63），返回 null 表示无需赋值。
    internal static int? DurationAfterSelection(int? effectId, int current)
    {
        if (effectId is null) return null;
        if (!EffectState(effectId).DurationEnabled) return 0;
        return current == 0 ? 6 : current;
    }

    public TacticSnapshot Snapshot(TacticDraft draft, bool keep, bool title, int palette, int effect) =>
        new(JsonSerializer.Serialize(draft), keep, title, palette, effect, _source);

    // 只在图像完整解码并可显示后提交，失败时不替换原图。
    public void ImportTitle(byte[] image) => SetSource(new TacticImage(image));
    public void UseGeneratedTitle() => SetSource(null);

    public (TacticSnapshot Snapshot, T Image) ImportFile<T>(TacticSnapshot fields, string path,
        Func<string, byte[]> read, Func<byte[], T> decode)
    {
        EnsureIdle();
        _editing = true;
        byte[] bytes;
        T image;
        try
        {
            bytes = read(path);
            image = decode(bytes);
        }
        finally { _editing = false; }
        return (EditTitle(fields, bytes), image);
    }

    // 导入和主动刷新都启用纹理，源图与复选框作为同一步撤销。
    public TacticSnapshot EditTitle(TacticSnapshot fields, byte[]? image)
    {
        EnsureIdle();
        if (Slot.HasValue && fields.Draft.SlotId != Slot)
            throw new InvalidOperationException("槽位已切换，请重新载入。");
        if (image is null) UseGeneratedTitle();
        else ImportTitle(image);
        var edited = fields with { Source = _source, Title = true };
        Capture(edited);
        return edited;
    }

    private void SetSource(TacticImage? source)
    {
        EnsureIdle();
        _preview.Invalidate();
        _source = source;
    }

    public bool SchedulePreview()
    {
        _preview.Invalidate();
        return !HasImportedTitle;
    }

    // 由 UI 线程发起并继续。已有导入图、等待或绘制期间失效时返回 null。
    public Task<T?> GenerateAsync<T>(Func<Task> prepare, Func<Task<T>> render) where T : class =>
        GenerateAsync(prepare, render, out _);

    public Task<T?> GenerateAsync<T>(Func<Task> prepare, Func<Task<T>> render, out long version) where T : class
    {
        version = PreviewVersion = _preview.Begin();
        return HasImportedTitle ? Task.FromResult<T?>(null) : RenderAsync(prepare, render, version);
    }

    private async Task<T?> RenderAsync<T>(Func<Task> prepare, Func<Task<T>> render, long version) where T : class
    {
        try
        {
            await prepare();
            if (!_preview.Current(version)) return null;
            var result = await render();
            return _preview.Current(version) ? result : null;
        }
        catch (Exception) when (!_preview.Current(version))
        {
            return null;
        }
    }

    public TacticSnapshot? Undo()
    {
        if (IsBusy || !History.CanUndo) return null;
        History.Undo();
        SetSource(History.Current.Source);
        return History.Current;
    }

    public void Begin(TacticSnapshot snapshot)
    {
        EnsureIdle();
        Accept(snapshot);
    }

    private void Accept(TacticSnapshot snapshot)
    {
        int slot = snapshot.Draft.SlotId;
        _preview.Invalidate();
        _source = snapshot.Source;
        Slot = slot;
        History.Load(snapshot);
    }
    public void Capture(TacticSnapshot snapshot)
    {
        if (Slot.HasValue && !IsBusy) History.Change(snapshot);
    }

    private void EnsureWritable()
    {
        if (RequiresReload) throw new InvalidOperationException("已写入，请重新载入后再操作。");
    }

    private async Task<T> EditAsync<T>(Func<Task<T>> execute)
    {
        EnsureIdle();
        _editing = true;
        try { return await execute(); }
        finally { _editing = false; }
    }

    public Task<TacticSelection?> OpenAsync(string path, int preferred, Func<bool> discard) =>
        EditAsync<TacticSelection?>(async () =>
        {
            if (History.IsDirty && !discard()) return null;
            string input = TacticInput.NormalizePath(path);
            if (input.Length == 0) throw new InvalidOperationException("请先选择或拖入 fixdataex.s14 文件。");
            var file = await store.LoadAsync(input);
            int slot = file.Slots.Any(item => item.Id == preferred) ? preferred :
                file.Slots.FirstOrDefault()?.Id ?? throw new InvalidOperationException("剧本没有可选槽位。");
            var selection = Select(file, slot);
            RequiresReload = false;
            return selection;
        });

    public TacticSelection? SelectSlot(TacticFile file, int slot, Func<bool> discard)
    {
        EnsureIdle();
        _editing = true;
        try
        {
            if (_selection is not null && !ReferenceEquals(_selection.File, file))
                throw new InvalidOperationException("共享剧本已切换。");
            return History.IsDirty && !discard() ? null : Select(file, slot);
        }
        finally { _editing = false; }
    }

    private TacticSelection Select(TacticFile file, int slot)
    {
        if (!file.Slots.Any(item => item.Id == slot) ||
            file.Slots.Select(item => item.Id).Distinct().Count() != file.Slots.Count ||
            file.BaseTactics.Select(item => item.Id).Distinct().Count() != file.BaseTactics.Count)
            throw new InvalidOperationException("槽位不存在或模板编号重复。");
        var original = ReadRecord(file, slot);
        int basis = original.BaseTacticId;
        if (basis != slot && !file.BaseTactics.Any(item => item.Id == basis) &&
            !file.Slots.Any(item => item.Id == basis))
            throw new InvalidOperationException("基础模板不存在。");
        var fields = original.Category == 0 ? ReadRecord(file, basis) : original;
        var selection = new TacticSelection(file, slot, original, fields);
        var draft = JsonSerializer.Deserialize<TacticDraft>(JsonSerializer.Serialize(fields))!;
        draft.Name = original.Name;
        draft.Pinyin = original.Pinyin;
        draft.SlotId = slot;
        draft.BaseTacticId = basis;
        var previous = History.Current;
        var snapshot = TacticSnapshot.From(draft, false, selection.ApplyTexture,
            previous?.Palette ?? 0, previous?.Effect ?? 0, null);
        Accept(snapshot);
        return _selection = selection;
    }

    private TacticDraft ReadRecord(TacticFile file, int id)
    {
        var draft = store.Read(file, id);
        if (draft.SlotId != id) throw new InvalidOperationException("战法编号不匹配。");
        return draft;
    }

    public TacticDraft ReadTemplate(TacticFile file, int id)
    {
        EnsureIdle();
        if (_selection is not { } selection || !ReferenceEquals(file, selection.File) ||
            (id != selection.Original.BaseTacticId && !file.BaseTactics.Any(item => item.Id == id)))
            throw new InvalidOperationException("模板已变化，请重新载入。");
        return ReadRecord(file, id);
    }

    public async Task<T?> OriginalAsync<T>(TacticSelection selection, Func<string, int, Task<T?>> load) where T : class
    {
        if (!ReferenceEquals(_selection, selection)) return null;
        try
        {
            var image = await load(selection.File.Path, selection.Slot);
            return ReferenceEquals(_selection, selection) ? image : null;
        }
        catch (Exception) when (!ReferenceEquals(_selection, selection)) { return null; }
    }

    private void CheckDocument(TacticFile file, int slot, Func<bool> current)
    {
        EnsureWritable();
        if (Slot != slot || !ReferenceEquals(_selection?.File, file) ||
            file.Slots.Count(item => item.Id == slot) != 1 || !current())
            throw new InvalidOperationException("请核对路径、文档和槽位后再写入。");
    }

    private async Task<TacticSelection> ReloadAsync(TacticFile file, int slot)
    {
        RequiresReload = true;
        try
        {
            var loaded = await store.LoadAsync(file.Path);
            if (!string.Equals(loaded.Path, file.Path, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("重新载入的剧本路径不匹配。");
            var selection = Select(loaded, slot);
            RequiresReload = false;
            return selection;
        }
        catch (Exception error) { throw new TacticReloadException(error); }
    }

    public Task<TacticSelection?> DeleteAndReloadAsync(TacticFile file, int slot,
        Func<int, string, bool> confirm, Func<bool> current) => EditAsync<TacticSelection?>(async () =>
    {
        CheckDocument(file, slot, current);
        var item = file.Slots.Single(candidate => candidate.Id == slot);
        var bytes = file.Bytes.ToArray();
        if (!confirm(slot, item.Name)) return null;
        CheckDocument(file, slot, current);
        if (!bytes.AsSpan().SequenceEqual(file.Bytes) || item != file.Slots.Single(candidate => candidate.Id == slot))
            throw new InvalidOperationException("剧本已变化，请重新载入。");
        await store.DeleteAsync(file, slot);
        return await ReloadAsync(file, slot);
    });

    public Task<TacticSelection> SaveAndReloadAsync(TacticFile file, TacticSnapshot snapshot, string palette,
        string effect, Func<Task<string?>> font, Func<bool> current) => EditAsync(async () =>
    {
        var draft = snapshot.Draft;
        CheckDocument(file, draft.SlotId, current);
        if (draft.BaseTacticId != _selection!.Original.BaseTacticId &&
            !file.BaseTactics.Any(template => template.Id == draft.BaseTacticId))
            throw new InvalidOperationException("模板已变化，请重新载入。");
        var errors = Errors(draft, snapshot.Keep);
        if (errors.Count != 0) throw new InvalidOperationException(errors[0]);
        History.Change(snapshot);
        CheckDocument(file, draft.SlotId, current);
        var bytes = file.Bytes.ToArray();
        string? path = snapshot.Title && snapshot.Source is null ? await font() : null;
        CheckDocument(file, draft.SlotId, current);
        if (!bytes.AsSpan().SequenceEqual(file.Bytes))
            throw new InvalidOperationException("剧本已变化，请重新载入。");
        var title = snapshot.Title ? new TitleOptions(palette, path, snapshot.Image, effect) : null;
        await store.SaveAsync(file, draft, snapshot.Keep, title);
        return await ReloadAsync(file, draft.SlotId);
    });

    public Task<TacticFile> LoadAsync(string path)
    {
        return EditAsync(() => store.LoadAsync(path));
    }

    public Task DeleteAsync(TacticFile file, int slot)
    {
        EnsureIdle();
        EnsureWritable();
        if (_selection is not null)
            throw new InvalidOperationException("清空槽位前需要确认。");
        return EditAsync(async () => { await store.DeleteAsync(file, slot); return true; });
    }

    public IReadOnlyList<string> Errors(TacticDraft draft, bool keep) => store.Errors(draft, keep);

    public Task SaveAsync(TacticFile file, TacticSnapshot snapshot, string palette, string effect, string? font)
    {
        EnsureIdle();
        EnsureWritable();
        if (_selection is not null)
            return SaveAndReloadAsync(file, snapshot, palette, effect, () => Task.FromResult(font), () => true);
        var draft = snapshot.Draft;
        if (draft.SlotId != Slot) throw new InvalidOperationException("槽位已切换，请重新载入。");
        var errors = Errors(draft, snapshot.Keep);
        if (errors.Count != 0) throw new InvalidOperationException(errors[0]);
        History.Change(snapshot);
        return History.SaveAsync(async current =>
        {
            var title = current.Title ? new TitleOptions(palette, font, current.Image, effect) : null;
            await store.SaveAsync(file, draft, current.Keep, title);
            return current;
        });
    }
}
