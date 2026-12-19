using System.Drawing;
using System.Drawing.Imaging;

namespace LiKanhaiTools;

// Imported bytes are a private snapshot and never read from a control on a worker.
internal sealed class TacticTitle(string name, string palette, string? font, byte[]? imported, string effect)
{
    private readonly byte[]? _image = imported?.ToArray();

    public Bitmap Render()
    {
        if (_image is null) return TacticTitleRenderer.Render(name, palette, font, effect);
        using var stream = new MemoryStream(_image);
        using var source = new Bitmap(stream);
        return new Bitmap(source, 1024, 256);
    }

    public static Task ExportAsync(string name, string palette, string? font, string effect, string target) =>
        Task.Run(() =>
        {
            using var bitmap = TacticTitleRenderer.Render(name, palette, font, effect);
            bitmap.Save(target, ImageFormat.Png);
        });

    public static Task SaveAsync(TacticFile file, TacticDraft draft, bool keep, TacticTitle? title) =>
        Task.Run(() =>
        {
            using var big = title?.Render();
            using var small = big is null ? null : new Bitmap(big, 512, 128);
            TacticEditorService.Save(file, draft, keep, big, small);
        });

    public Task<TacticTextureService.ApplyResult> ApplyAsync(string path, int slotId) =>
        ApplyAsync(path, slotId, null);

    internal Task<TacticTextureService.ApplyResult> ApplyAsync(string path, int slotId, byte[]? expected) =>
        Task.Run(() =>
        {
            TacticWriteGuard.EnsureGameClosed(path);
            using var big = Render();
            using var small = new Bitmap(big, 512, 128);
            // 绘制期间原剧本也可能被外部程序替换。
            if (expected is not null && !File.ReadAllBytes(path).AsSpan().SequenceEqual(expected))
                throw new InvalidOperationException("共享剧本已变化，请重新载入后再写入。");
            return TacticTextureService.Apply(path, slotId, big, small);
        });
}
