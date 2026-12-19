namespace LiKanhaiTools;

internal sealed record TitleOptions(string Palette, string? Font, byte[]? Image, string Effect);

internal interface ITacticStore
{
    IReadOnlyList<string> Errors(TacticDraft draft, bool keep);
    Task<TacticFile> LoadAsync(string path);
    // 从已加载字节读取指定记录，BaseTacticId 表示可用的初始模板。
    TacticDraft Read(TacticFile file, int id) => throw new NotSupportedException("此存储不支持读取战法记录。");
    Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TitleOptions? title);
    Task DeleteAsync(TacticFile file, int slot);
    Task ExportPngAsync(string target, string name, TitleOptions title) =>
        throw new NotSupportedException("此存储不支持标题导出。");
    Task<string> WriteTextureAsync(TacticFile file, int slot, string name, TitleOptions title) =>
        throw new NotSupportedException("此存储不支持单独写入标题贴图。");
}

