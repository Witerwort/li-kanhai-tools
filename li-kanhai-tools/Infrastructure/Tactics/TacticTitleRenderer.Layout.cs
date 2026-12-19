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

public static partial class TacticTitleRenderer
{
    private static List<int> EnumerateCodePoints(string text)
    {
        var codePoints = new List<int>();
        for (int i = 0; i < text.Length;)
        {
            int cp = char.ConvertToUtf32(text, i);
            codePoints.Add(cp);
            i += char.IsSurrogatePair(text, i) ? 2 : 1;
        }
        return codePoints;
    }

    private static List<GlyphPlacement> SelectGlyphs(List<int> codePoints, FontFace face,
        FontFace? fallback, out List<string> missing)
    {
        var placements = new List<GlyphPlacement>(codePoints.Count);
        missing = new List<string>();
        foreach (int cp in codePoints)
        {
            string original = char.ConvertFromUtf32(cp);
            if (HasGlyph(face, cp))
            {
                placements.Add(new GlyphPlacement { Face = face, Display = original });
                continue;
            }
            if (TraditionalMap.TryGetValue(cp, out string? alt) && HasGlyph(face, alt[0]))
            {
                placements.Add(new GlyphPlacement { Face = face, Display = alt });
                continue;
            }
            if (fallback is not null && HasGlyph(fallback, cp))
            {
                placements.Add(new GlyphPlacement { Face = fallback, Display = original });
                continue;
            }
            missing.Add(original);
        }
        return placements;
    }

    /// <summary>
    /// 旧排版（整行居中/自适应）；保留给非演出用途，演出标题改用 BuildCellMask。
    /// </summary>
    private static float[] BuildMask(string text, FontFace face, FontFace? fallback, out Rectangle bbox)
    {
        var codePoints = EnumerateCodePoints(text);
        if (codePoints.Count == 0)
        {
            throw new ArgumentException("战法名不能为空。", nameof(text));
        }

        var placements = SelectGlyphs(codePoints, face, fallback, out var missing);
        if (missing.Count > 0)
        {
            string missingText = string.Join("", missing);
            string fallbackName = fallback?.Family.Name ?? "（未找到后备字体）";
            throw new InvalidOperationException(
                $"字体「{face.Family.Name}」缺少字形：{missingText}。" +
                $"这些字没有繁体/异体映射，后备字体 {fallbackName} 也没有。" +
                "请更换字体、改用繁体字，或更换战法名。");
        }

        using var measureBitmap = new Bitmap(1, 1);
        using var measureGraphics = Graphics.FromImage(measureBitmap);
        using var measureFormat = CreateTypographicFormat();

        var (totalWidth, fontSize, trackPx) = MeasureLine(placements, measureGraphics, measureFormat);
        // 先用 2 倍画布排版，最后按视觉包围盒裁切居中（与 Python 版一致）。
        int layoutW = Width * 2;
        int layoutH = Height * 2;
        using var layoutBitmap = new Bitmap(layoutW, layoutH, PixelFormat.Format32bppArgb);
        DrawLineLayout(layoutBitmap, placements, totalWidth, fontSize, trackPx);
        // 读 alpha 通道作为掩码，找视觉包围盒。
        byte[] alpha = ReadAlpha(layoutBitmap);
        var bounds = FindInkBounds(alpha, layoutW, layoutH);
        return CenterInk(alpha, layoutW, bounds, placements.Count, out bbox);
    }

    private static (float Width, float FontSize, float Tracking) MeasureLine(
        List<GlyphPlacement> placements, Graphics measureGraphics, StringFormat measureFormat)
    {
        // 每个字的 advance + Tracking。4 字保持原模板；不足 4 字把字距撑到
        // 4 字宽度，避免游戏里短标题明显缩成一小团；超过 4 字则等比缩小字号。
        float maxWidth = Width - CanvasMargin * 2f;
        float targetWidth = Math.Min(maxWidth, FontSize * 4f + TrackPx * 3f);
        float fontSize = FontSize;
        float trackPx = TrackPx;

        float sumAdvances = SetAdvances(placements, fontSize, measureGraphics, measureFormat);
        if (placements.Count > 4)
        {
            // 长标题：整体缩小到目标宽度，避免超出 1024。
            float natural = sumAdvances + TrackPx * (placements.Count - 1);
            float scale = Math.Clamp(targetWidth / Math.Max(1f, natural), 0.55f, 1f);
            fontSize = FontSize * scale;
            trackPx = TrackPx * scale;
            sumAdvances = SetAdvances(placements, fontSize, measureGraphics, measureFormat);
        }

        float totalWidth = sumAdvances + trackPx * (placements.Count - 1);
        if (totalWidth > maxWidth)
        {
            throw new InvalidOperationException(
                $"文字总宽 {totalWidth:F1}px 超过画布可用宽度 {maxWidth:F0}px；" +
                "请减少字数或调小字号/Tracking。");
        }
        return (totalWidth, fontSize, trackPx);
    }

    private static float SetAdvances(List<GlyphPlacement> placements, float fontSize,
        Graphics measureGraphics, StringFormat measureFormat)
    {
        float MeasureAdvance(GlyphPlacement placement, float size)
        {
            using var font = new Font(placement.Face.Family, size, FontStyle.Regular, GraphicsUnit.Pixel);
            return measureGraphics.MeasureString(
                placement.Display, font, PointF.Empty, measureFormat).Width;
        }

        var advances = new float[placements.Count];
        float sumAdvances = 0f;
        for (int i = 0; i < placements.Count; i++)
        {
            advances[i] = MeasureAdvance(placements[i], fontSize);
            placements[i] = new GlyphPlacement
            {
                Face = placements[i].Face,
                Display = placements[i].Display,
                Advance = advances[i],
            };
            sumAdvances += advances[i];
        }
        return sumAdvances;
    }

    private static void DrawLineLayout(Bitmap layoutBitmap, List<GlyphPlacement> placements,
        float totalWidth, float fontSize, float trackPx)
    {
        int layoutW = layoutBitmap.Width;
        using (Graphics graphics = Graphics.FromImage(layoutBitmap))
        using (var measureFormat2 = CreateTypographicFormat())
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingMode = CompositingMode.SourceOver;

            float penX = (layoutW - totalWidth) / 2f;
            float baseline = Height * 1.45f;
            for (int i = 0; i < placements.Count; i++)
            {
                GlyphPlacement item = placements[i];
                float originY = baseline - item.Face.AscentPx * (fontSize / FontSize);
                using var path = new GraphicsPath();
                path.AddString(
                    item.Display,
                    item.Face.Family,
                    (int)FontStyle.Regular,
                    fontSize,
                    new PointF(penX, originY),
                    measureFormat2);
                graphics.FillPath(Brushes.White, path);
                penX += item.Advance + trackPx;
            }
        }
    }

    private static Rectangle FindInkBounds(byte[] alpha, int layoutW, int layoutH)
    {
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = 0; y < layoutH; y++)
        {
            int row = y * layoutW;
            for (int x = 0; x < layoutW; x++)
            {
                if (alpha[row + x] == 0)
                {
                    continue;
                }

                left = Math.Min(left, x);
                right = Math.Max(right, x);
                top = Math.Min(top, y);
                bottom = Math.Max(bottom, y);
            }
        }

        if (right < 0)
        {
            throw new InvalidOperationException("文字渲染为空：字体没有画出任何字形，请检查字体文件是否损坏。");
        }

        int inkW = right - left + 1;
        int inkH = bottom - top + 1;
        if (inkW > Width || inkH > Height)
        {
            throw new InvalidOperationException(
                $"字形尺寸 {inkW}x{inkH} 超出画布 1024x256；请减少字数或调小字号/Tracking。");
        }
        return new Rectangle(left, top, inkW, inkH);
    }

    private static float[] CenterInk(byte[] alpha, int layoutW, Rectangle bounds, int count, out Rectangle bbox)
    {
        int inkW = bounds.Width, inkH = bounds.Height, top = bounds.Y, left = bounds.X;
        // 原版标题不是“短名铺满 4 字宽”：实测三字标题字芯约 750×229，
        // 四字约 1004×233。这里按字数给短名一个固定目标框，保留左右留白；
        // 四字维持原模板；五字在上方已缩小字号。
        int targetW = inkW, targetH = inkH;
        if (count != 4)
        {
            (targetW, targetH) = count switch
            {
                1 => (210, 190),
                2 => (460, 190),
                3 => (710, 190),
                _ => (930, 190),
            };
        }

        int destX = (Width - targetW) / 2;
        int destY = (Height - targetH) / 2;
        var mask = new float[Width * Height];
        for (int y = 0; y < targetH; y++)
        {
            int srcY = targetH == inkH ? y : (int)((long)y * inkH / targetH);
            int srcRow = (top + srcY) * layoutW + left;
            int dstRow = (destY + y) * Width + destX;
            for (int x = 0; x < targetW; x++)
            {
                int srcX = targetW == inkW ? x : (int)((long)x * inkW / targetW);
                mask[dstRow + x] = alpha[srcRow + srcX] / 255f;
            }
        }

        bbox = new Rectangle(destX, destY, targetW, targetH);
        return mask;
    }
}
