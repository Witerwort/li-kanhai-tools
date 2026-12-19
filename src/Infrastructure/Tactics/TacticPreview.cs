namespace LiKanhaiTools;

internal static class TacticPreview
{
    // Conversion runs on the worker. It must detach the result from the source bitmap.
    public static Task<T> RenderAsync<T>(string text, string palette, string? fontPath,
        string effect, Func<System.Drawing.Bitmap, T> convert) => Task.Run(() =>
    {
        using var bitmap = TacticTitleRenderer.Render(text, palette, fontPath, effect);
        return convert(bitmap);
    });
}
