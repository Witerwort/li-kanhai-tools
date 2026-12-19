namespace LiKanhaiTools;

internal sealed class TacticStore : ITacticStore
{
    public IReadOnlyList<string> Errors(TacticDraft draft, bool keep) =>
        TacticDataService.Validate(TacticDataService.Normalize(draft), keep);

    public Task<TacticFile> LoadAsync(string path) => Task.Run(() => TacticDataService.Load(path));
    public TacticDraft Read(TacticFile file, int id)
    {
        var draft = TacticDataService.ReadDraft(file.Bytes, id);
        if (file.Bytes[TacticDataService.RecordOffset(id) + TacticDataService.FieldTargetBase] == 0)
            draft.BaseTacticId = draft.Category == 0 && file.BaseTactics.Any(item => item.Id == 49)
                ? 49 : TacticDataService.ChooseInitializedTemplate(file.Bytes, draft);
        return draft;
    }

    public Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TitleOptions? title) =>
        TacticTitle.SaveAsync(file, draft, keep, title is null ? null :
            new TacticTitle(draft.Name, title.Palette, title.Font, title.Image, title.Effect));
    public Task ExportPngAsync(string target, string name, TitleOptions title) =>
        TacticTitle.ExportAsync(name, title.Palette, title.Font, title.Effect, target);

    public async Task<string> WriteTextureAsync(TacticFile file, int slot, string name, TitleOptions title)
    {
        var result = await new TacticTitle(name, title.Palette, title.Font, title.Image, title.Effect)
            .ApplyAsync(file.Path, slot, file.Bytes);
        return result.TextureName;
    }

    public Task DeleteAsync(TacticFile file, int slot) => Task.Run(() => TacticEditorService.Delete(file, slot));
}

