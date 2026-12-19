using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace LiKanhaiTools;

/// <summary>
/// 战法标题图原生渲染器。
/// 按 0256 模板参数渲染：FOT-KsoTouryu 字体、字号 210px、Tracking 230（1/1000 em），
/// 输出 1024x256、32bpp ARGB、透明背景位图；并合成参考图那种厚实深红外轮廓 +
/// 外圈柔光 + 轮廓内侧暗红亮边 + 字芯上沿高光/下缘透色。
///
/// 算法是 <c>tools/tactic-title-maker/tactic_title_maker.py</c>（halo=thick）的 C# 移植：
/// 字形用 GDI+ <see cref="GraphicsPath.AddString"/> 走路径渲染得到抗锯齿掩码（FOT OTF 实测可用），
/// 外扩/柔光/边缘起伏用自带的 MaxFilter、GaussianBlur 在 LockBits 数组上完成，不依赖外部 NuGet。
///
/// 缺字策略：FOT-KsoTouryu 是日文字体，缺简体字时先用本文件的繁体/异体映射表
/// （业→業、龙→龍、诞→誕、击→撃、绝→絶、步→歩、俱→倶、吞→呑、姬→姫 等），
/// 仍缺则用 <c>C:\Windows\Fonts\STXINGKA.TTF</c> 后备字体补，最后才抛出可读异常。
/// </summary>
public static partial class TacticTitleRenderer
{
    /// <summary>输出图宽度（0256 大战法模板）。</summary>
    public const int Width = 1024;

    /// <summary>输出图高度（0256 大战法模板）。</summary>
    public const int Height = 256;

    /// <summary>字号（像素，em size）。</summary>
    public const float FontSize = 210f;

    /// <summary>Tracking，单位 1/1000 em（Photoshop 值 230）。</summary>
    public const int Tracking = 230;

    /// <summary>画布左右最小留白（与 Python 版一致）。</summary>
    private const int CanvasMargin = 12;

    private static readonly float TrackPx = FontSize * Tracking / 1000f; // 48.3px

    /// <summary>可用的标题配色，来自共享模型 <see cref="TacticCatalog.Palettes"/>。</summary>
    public static IReadOnlyList<TitlePalette> Palettes => TacticCatalog.Palettes;

    /// <summary>返回某套配色对应的厚轮廓颜色，UI 可用于色板提示。</summary>
    public static Color GetHaloColor(string paletteName)
    {
        TitlePalette palette = ResolvePalette(paletteName);
        return HaloColorFor(ParseHex(palette.Rim, "Rim"), ParseHex(palette.Shadow, "Shadow"));
    }

    /// <summary>
    /// 厚轮廓跟随配色：以暗部色为主、混入少量下缘色，再提亮到可见的深色轮廓。
    /// 青碧得到深青、冰蓝得到深蓝、银白得到深灰蓝，避免所有配色都是红边。
    /// </summary>
    private static Color HaloColorFor(Color rim, Color dark)
    {
        static int Mix(float darkPart, float rimPart, int lift) =>
            Math.Clamp((int)MathF.Round(darkPart * 0.55f + rimPart * 0.10f + lift), 0, 255);

        return Color.FromArgb(
            Mix(dark.R, rim.R, 12),
            Mix(dark.G, rim.G, 12),
            Mix(dark.B, rim.B, 12));
    }

    // FOT-KsoTouryu 是日文字体，缺简体字形时优先换成繁体/日文异体。
    // 与 Python 版 tactic_title_maker.py 的 TRADITIONAL_MAP 一致（键=简体，值=繁/异体）。
    private static readonly Dictionary<int, string> TraditionalMap = BuildTraditionalMap();

    private static readonly string[] FallbackFontCandidates =
    [
        Path.Combine(AppContext.BaseDirectory,"fonts","STXINGKA.TTF"),
        @"C:\Windows\Fonts\STXINGKA.TTF",
        @"C:\Windows\Fonts\STKAITI.TTF",
        @"C:\Windows\Fonts\STLITI.TTF",
        @"C:\Windows\Fonts\FZSTK.TTF",
    ];

    // ---------------------------------------------------------------------
    // 公开 API
    // ---------------------------------------------------------------------

    /// <summary>
    /// 依次在工作区常见位置查找 FOT-KsoTouryu 大字 OTF；找不到返回 null。
    /// </summary>
    public static string? FindFont()
    {
        foreach (string candidate in EnumerateFontCandidates())
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (IOException)
            {
                // 路径异常（例如超长/非法字符）直接跳过。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    /// <summary>
    /// 生成战法标题图。
    /// </summary>
    /// <param name="text">战法名（通常四字）。</param>
    /// <param name="paletteName">配色名，见 <see cref="Palettes"/>；空值默认“橙红”。</param>
    /// <param name="fontPath">FOT-KsoTouryu OTF 路径；null 时用 <see cref="FindFont"/>。</param>
    /// <returns>1024x256、32bpp ARGB、透明背景的位图；调用方负责 Dispose。</returns>
    /// <exception cref="ArgumentException">战法名/配色为空或配色不存在。</exception>
    /// <exception cref="FileNotFoundException">找不到可用字体。</exception>
    /// <exception cref="InvalidOperationException">文字过宽、字体缺字且无映射/后备字体。</exception>
    public static IReadOnlyList<string> StaticEffects { get; } =
    [
        "无", "雷霆", "雷暴", "云雾", "烟尘", "火雨", "烈焰", "火星",
        "风雪", "冰爆", "墨迹", "墨爆", "光尘", "星爆", "圣光", "旋涡"
    ];

    private static readonly Dictionary<string, string> EffectAssets = new()
    {
        ["雷霆"] = "thunder", ["雷暴"] = "storm", ["云雾"] = "cloud",
        ["烟尘"] = "smoke", ["火雨"] = "firerain", ["烈焰"] = "inferno",
        ["火星"] = "embers", ["风雪"] = "snow", ["冰爆"] = "iceburst",
        ["墨迹"] = "ink", ["墨爆"] = "inkburst", ["光尘"] = "dust",
        ["星爆"] = "stars", ["圣光"] = "holy", ["旋涡"] = "vortex",
    };

    public static Bitmap Render(string text, string paletteName, string? fontPath = null, string effectName = "无")
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("战法名不能为空。", nameof(text));
        }

        text = text.Trim();
        TitlePalette palette = ResolvePalette(paletteName);

        string resolvedFont = fontPath is { Length: > 0 }
            ? Path.GetFullPath(fontPath)
            : FindFont() ?? throw new FileNotFoundException(
                "找不到 FOT-KsoTouryu 大字字体。" +
                "请把 FOT-KsoTouryu大字.otf 放到程序目录的 fonts/ 或 san14_手动模板（稳定版）/ 下，" +
                "或通过 fontPath 参数显式指定。");

        if (!File.Exists(resolvedFont))
        {
            throw new FileNotFoundException($"字体文件不存在：{resolvedFont}", resolvedFont);
        }

        FontFace face = GetFace(resolvedFont);
        FontFace? fallback = TryGetFallbackFace();
        float[] mask = BuildCellMask(text, face, fallback, out Rectangle bbox);

        Color hi = ParseHex(palette.Highlight, "Highlight");
        Color core = ParseHex(palette.Core, "Core");
        Color rim = ParseHex(palette.Rim, "Rim");
        Color dark = ParseHex(palette.Shadow, "Shadow");

        PixelBuffer buffer = RenderEffects(mask, bbox, hi, core, rim, dark);
        ApplyStaticEffect(buffer, mask, effectName, hi, core, rim, dark);
        return buffer.ToBitmap();
    }

    /// <summary>512×128 小战法图；由 1024×256 版本高质量缩放，保证和大战法图同一套光影。</summary>
    public static Bitmap RenderSmall(string text, string paletteName, string? fontPath = null, string effectName = "无")
    {
        using Bitmap big = Render(text, paletteName, fontPath, effectName);
        var small = new Bitmap(512, 128, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(small);
        graphics.Clear(Color.Transparent);
        graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        graphics.DrawImage(big, new Rectangle(0, 0, 512, 128));
        return small;
    }

    // ---------------------------------------------------------------------
    // 字体与字形
    // ---------------------------------------------------------------------

    private sealed class FontFace
    {
        public required string Path { get; init; }
        public required PrivateFontCollection Collection { get; init; }
        public required FontFamily Family { get; init; }
        public required Font Font { get; init; }
        /// <summary>cmap 覆盖的码位；解析失败时为 null（按“有字形”处理）。</summary>
        public HashSet<int>? Coverage { get; init; }
        /// <summary>line box 顶部到 baseline 的距离（像素，字号 210）。</summary>
        public float AscentPx { get; init; }
    }

    private static readonly object FaceCacheLock = new();
    private static readonly Dictionary<string, FontFace> FaceCache = new(StringComparer.OrdinalIgnoreCase);

    private static FontFace GetFace(string path)
    {
        string full = Path.GetFullPath(path);
        lock (FaceCacheLock)
        {
            if (FaceCache.TryGetValue(full, out FontFace? cached))
            {
                return cached;
            }

            var collection = new PrivateFontCollection();
            try
            {
                collection.AddFontFile(full);
            }
            catch (Exception ex) when (ex is ArgumentException or ExternalException or IOException or FileNotFoundException)
            {
                collection.Dispose();
                throw new InvalidOperationException($"无法加载字体文件：{full}（{ex.Message}）", ex);
            }

            if (collection.Families.Length == 0)
            {
                collection.Dispose();
                throw new InvalidOperationException($"字体文件里没有可用的字体族：{full}");
            }

            FontFamily family = collection.Families[0];
            var font = new Font(family, FontSize, FontStyle.Regular, GraphicsUnit.Pixel);
            int em = family.GetEmHeight(font.Style);
            float ascentPx = FontSize * family.GetCellAscent(font.Style) / Math.Max(1, em);

            var face = new FontFace
            {
                Path = full,
                Collection = collection,
                Family = family,
                Font = font,
                Coverage = SfntCmapCoverage.TryLoad(full),
                AscentPx = ascentPx,
            };
            FaceCache[full] = face;
            return face;
        }
    }

    private static FontFace? TryGetFallbackFace()
    {
        foreach (string candidate in FallbackFontCandidates)
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return GetFace(candidate);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                // 后备字体加载失败则继续尝试下一个。
            }
        }

        return null;
    }

    private static bool HasGlyph(FontFace face, int codePoint)
    {
        // cmap 解析失败时无法判断，按“有”处理（宁可渲染 .notdef，也不误判可用字体缺字）。
        return face.Coverage is null || face.Coverage.Contains(codePoint);
    }

    private static IEnumerable<string> EnumerateFontCandidates()
    {
        string baseDir = AppContext.BaseDirectory;
        yield return Path.Combine(baseDir, "fonts", "FOT-KsoTouryu大字.otf");
        yield return Path.Combine(baseDir, "san14_手动模板（稳定版）", "FOT-KsoTouryu大字.otf");



        // 再从程序目录向上找最多 5 层，方便从 tests/bin 调试时也能找到工作区模板。
        string? dir = baseDir;
        for (int i = 0; i < 5 && dir is { Length: > 0 }; i++)
        {
            string parent = Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty;
            if (parent.Length == 0 || string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            dir = parent;
            yield return Path.Combine(dir, "san14_手动模板（稳定版）", "FOT-KsoTouryu大字.otf");
        }
    }

    private sealed class GlyphPlacement
    {
        public required FontFace Face { get; init; }
        public required string Display { get; init; }
        public float Advance { get; init; }
    }

    /// <summary>
    /// 游戏把 1024×256 标题图按 4 个 256px 竖条读取，再逐字做演出。
    /// 所以每个字必须放在自己的 256px 格子里；短名靠左占前几格，最后一格留空。
    /// 实测原版三字标题：字芯约 [16,246] [286,505] [546,749]，正是 0/1/2 格。
    /// </summary>
    private static float[] BuildCellMask(string text, FontFace face, FontFace? fallback, out Rectangle bbox)
    {
        return PaintGlyphs(PlaceGlyphs(text, face, fallback), out bbox);
    }

    private static List<GlyphPlacement> PlaceGlyphs(string text, FontFace face, FontFace? fallback)
    {
        var points = ReadCodePoints(text);
        return ResolveGlyphs(points, face, fallback);
    }

    private static List<int> ReadCodePoints(string text)
    {
        var codePoints = EnumerateCodePoints(text);
        if (codePoints.Count is 0 or > 4)
            throw new InvalidOperationException("演出标题最多支持 4 个字；第 5 个字游戏不会按标题格显示。");

        return codePoints;
    }

    private static List<GlyphPlacement> ResolveGlyphs(List<int> codePoints, FontFace face, FontFace? fallback)
    {
        var placements = SelectGlyphs(codePoints, face, fallback, out var missing);
        if (missing.Count > 0)
        {
            string fallbackName = fallback?.Family.Name ?? "（未找到后备字体）";
            throw new InvalidOperationException(
                $"字体「{face.Family.Name}」缺少字形：{string.Join("", missing)}。" +
                $"后备字体 {fallbackName} 也没有。");
        }

        return placements;
    }

    private static float[] PaintGlyphs(List<GlyphPlacement> placements, out Rectangle bbox)
    {
        const int cell = Width / 4;          // 256
        const int glyphW = 200;              // 字芯宽，四周留 28px
        const int glyphH = 180;              // 字芯高，给外发光/轮廓留空间
        int cellY = (Height - glyphH) / 2;
        var mask = new float[Width * Height];
        int bboxLeft = int.MaxValue, bboxTop = int.MaxValue, bboxRight = -1, bboxBottom = -1;
        using var glyphBitmap = new Bitmap(512, 512, PixelFormat.Format32bppArgb);
        using var glyphGraphics = Graphics.FromImage(glyphBitmap);
        using var format = CreateTypographicFormat();

        for (int i = 0; i < placements.Count; i++)
        {
            var alpha = RenderGlyph(glyphBitmap, glyphGraphics, format, placements, i);
            var (left, top, right, bottom) = GlyphBounds(glyphBitmap, alpha);
            int cellX = i * cell + (cell - glyphW) / 2;
            CopyGlyph(mask, alpha, glyphBitmap, left, top, right, bottom, cellX, cellY, glyphW, glyphH);
            bboxLeft = Math.Min(bboxLeft, cellX);
            bboxTop = Math.Min(bboxTop, cellY);
            bboxRight = Math.Max(bboxRight, cellX + glyphW);
            bboxBottom = Math.Max(bboxBottom, cellY + glyphH);
        }

        bbox = new Rectangle(bboxLeft, bboxTop, bboxRight - bboxLeft, bboxBottom - bboxTop);
        return mask;
    }

    private static byte[] RenderGlyph(Bitmap glyphBitmap, Graphics glyphGraphics, StringFormat format,
        List<GlyphPlacement> placements, int i)
    {
        glyphGraphics.Clear(Color.Transparent);
        glyphGraphics.SmoothingMode = SmoothingMode.AntiAlias;
        glyphGraphics.CompositingMode = CompositingMode.SourceOver;
        using var path = new GraphicsPath();
        path.AddString(
            placements[i].Display,
            placements[i].Face.Family,
            (int)FontStyle.Regular,
            FontSize,
            new PointF(48, 48),
            format);
        glyphGraphics.FillPath(Brushes.White, path);

        byte[] alpha = ReadAlpha(glyphBitmap);
        return alpha;
    }

    private static (int Left, int Top, int Right, int Bottom) GlyphBounds(Bitmap glyphBitmap, byte[] alpha)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = 0; y < glyphBitmap.Height; y++)
        {
            int row = y * glyphBitmap.Width;
            for (int x = 0; x < glyphBitmap.Width; x++)
            {
                if (alpha[row + x] == 0) continue;
                if (x < left) left = x;
                if (x > right) right = x;
                if (y < top) top = y;
                if (y > bottom) bottom = y;
            }
        }
        if (right < 0) throw new InvalidOperationException("标题字形渲染为空。");

        return (left, top, right, bottom);
    }

    private static void CopyGlyph(float[] mask, byte[] alpha, Bitmap glyphBitmap, int left, int top, int right,
        int bottom, int cellX, int cellY, int glyphW, int glyphH)
    {
        int srcW = right - left + 1, srcH = bottom - top + 1;
        for (int y = 0; y < glyphH; y++)
        {
            int sy = top + (int)((long)y * srcH / glyphH);
            int dstRow = (cellY + y) * Width + cellX;
            for (int x = 0; x < glyphW; x++)
            {
                int sx = left + (int)((long)x * srcW / glyphW);
                mask[dstRow + x] = alpha[sy * glyphBitmap.Width + sx] / 255f;
            }
        }
    }

    private static StringFormat CreateTypographicFormat()
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoClip | StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
        return format;
    }

    private static TitlePalette ResolvePalette(string? paletteName)
    {
        string key = string.IsNullOrWhiteSpace(paletteName) ? "橙红" : paletteName.Trim();
        TitlePalette? palette = Palettes.FirstOrDefault(p =>
            string.Equals(p.Name, key, StringComparison.OrdinalIgnoreCase));
        if (palette is null)
        {
            string names = string.Join("、", Palettes.Select(p => p.Name));
            throw new ArgumentException($"未知配色「{key}」；可用配色：{names}", nameof(paletteName));
        }

        return palette;
    }

    private static Color ParseHex(string value, string field)
    {
        string text = value.Trim().TrimStart('#');
        if (text.Length != 6 ||
            !int.TryParse(text, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out int rgb))
        {
            throw new ArgumentException($"配色 {field} 不是 6 位十六进制颜色：{value}");
        }

        return Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
    }
}
