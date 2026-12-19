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
    private static void ApplyAssetEffect(PixelBuffer buffer, float[] mask, string effectName, string assetKey)
    {
        var (pixels, stride) = ReadEffectAsset(assetKey);
        // 粒子铺满字格，扩大范围；字芯附近用膨胀遮罩减淡，只保留更外侧的粒子。
        // 空字格不画，避免 3 字标题第 4 格出现孤立效果。
        int cellWidth = Width / 4;
        var hasGlyph = new bool[4];
        for (int c = 0; c < 4; c++)
        {
            float weight = 0f;
            for (int y = 0; y < Height; y++)
                for (int x = c * cellWidth; x < (c + 1) * cellWidth; x++)
                    weight += mask[y * Width + x];
            hasGlyph[c] = weight >= 0.5f;
        }
        for (int y = 0; y < Height; y++)
        {
            int src = y * stride;
            int row = y * Width;
            for (int x = 0; x < Width; x++, src += 4)
            {
                if (!hasGlyph[x / cellWidth]) continue;
                // 文字在最上层：粒子只画在字形 alpha 之外，字芯和描边不被覆盖。
                float centerClear = 1f - Math.Clamp(mask[row + x], 0f, 1f);
                float a = pixels[src + 3] / 255f * centerClear;
                if (a <= 0.003f) continue;
                // 每个 256px 字格单独向边缘淡出，避免粒子贴满整格形成方块。
                int cx = x % cellWidth;
                float edge = MathF.Min(MathF.Min(cx, cellWidth - 1 - cx), MathF.Min(y, Height - 1 - y)) / 100f;
                edge = Math.Clamp(edge, 0f, 1f);
                edge = edge * edge * (3f - 2f * edge);
                float nx = (cx - (cellWidth - 1) / 2f) / (cellWidth / 2f);
                float ny = (y - (Height - 1) / 2f) / (Height / 2f);
                float radial = Math.Clamp((1.20f - MathF.Sqrt(nx * nx + ny * ny)) / 0.75f, 0f, 1f);
                radial = radial * radial * (3f - 2f * radial);
                a = Math.Clamp(a * edge * radial * 4.0f, 0f, 1f);
                if (a <= 0.003f) continue;
                int i = row + x;
                float inv = 1f - a;
                // PixelBuffer 的 RGB 是预乘后的 0..255 量纲；不能再用 /255 归一化。
                buffer.R[i] = pixels[src + 2] * a + buffer.R[i] * inv;
                buffer.G[i] = pixels[src + 1] * a + buffer.G[i] * inv;
                buffer.B[i] = pixels[src + 0] * a + buffer.B[i] * inv;
                buffer.A[i] = a + buffer.A[i] * inv;
            }
        }
    }

    private static (byte[] Pixels, int Stride) ReadEffectAsset(string assetKey)
    {
        string suffix = ".effects." + assetKey + ".png";
        var assembly = System.Reflection.Assembly.GetExecutingAssembly();
        string? resource = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (resource is null)
            throw new InvalidOperationException($"标题效果素材缺失：{assetKey}.png");

        byte[]? pixels;
        int stride;
        using (Stream stream = assembly.GetManifestResourceStream(resource)!
            ?? throw new InvalidOperationException($"无法读取标题效果素材：{resource}"))
        using (var bitmap = new Bitmap(stream))
        {
            if (bitmap.Width != Width || bitmap.Height != Height)
                throw new InvalidDataException($"标题效果素材尺寸错误：{assetKey} {bitmap.Width}×{bitmap.Height}");
            var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                stride = data.Stride;
                pixels = new byte[stride * bitmap.Height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            }
            finally { bitmap.UnlockBits(data); }
        }
        return (pixels, stride);
    }

    private static void ApplyStaticEffect(PixelBuffer buffer, float[] mask, string effectName,
        Color hi, Color core, Color rim, Color dark)
    {
        if (string.IsNullOrWhiteSpace(effectName) || effectName == "无") return;
        if (!StaticEffects.Contains(effectName))
            throw new ArgumentException($"未知标题效果「{effectName}」。", nameof(effectName));
        if (EffectAssets.TryGetValue(effectName, out string? assetKey))
        {
            ApplyAssetEffect(buffer, mask, effectName, assetKey);
            return;
        }

        int n = Width * Height;
        var er = new float[n];
        var eg = new float[n];
        var eb = new float[n];
        var ea = new float[n];
        int cell = Width / 4;
        DrawParticleCells(mask, effectName, (hi, core, rim, dark), (er, eg, eb, ea), cell);
        for (int i = 0; i < n; i++)
        {
            if (ea[i] <= 0f) continue;
            // 字芯上方实际是预乘合成后的成品，效果只补在字外和边缘，
            // 避免整块彩色雾把字盖糊。
            float keep = 1f - 0.90f * Math.Clamp(mask[i], 0f, 1f);
            float a = Math.Clamp(ea[i] * keep, 0f, 1f);
            if (a <= 0f) continue;
            float inv = 1f - a;
            buffer.R[i] = er[i] * a + buffer.R[i] * inv;
            buffer.G[i] = eg[i] * a + buffer.G[i] * inv;
            buffer.B[i] = eb[i] * a + buffer.B[i] * inv;
            buffer.A[i] = a + buffer.A[i] * inv;
        }
    }

    private static void DrawParticleCells(float[] mask, string effectName,
        (Color Hi, Color Core, Color Rim, Color Dark) colors,
        (float[] R, float[] G, float[] B, float[] A) channels, int cell)
    {
        uint seed = StableHash(effectName);
        for (int c = 0; c < 4; c++)
        {
            int x0 = c * cell;
            float weight = 0f;
            for (int y = 0; y < Height; y++)
                for (int x = x0; x < x0 + cell; x++)
                    weight += mask[y * Width + x];
            if (weight < 0.5f) continue; // 空字格不画，避免 3 字标题第 4 格突兀

            seed = (uint)(seed * 1664525 + 1013904223);
            DrawParticleCell(effectName, colors, channels, x0, cell, seed);
        }
    }

    private static void DrawParticleCell(string effectName,
        (Color Hi, Color Core, Color Rim, Color Dark) colors,
        (float[] R, float[] G, float[] B, float[] A) channels, int x0, int cell, uint seed)
    {
        var (hi, core, rim, dark) = colors;
        var (er, eg, eb, ea) = channels;
        Color aura = effectName switch
        {
            "云雾" => rim,
            "火星" => core,
            _ => hi
        };
        // 每格先铺一层明显的色光底，避免效果在深色背景上完全看不见。
        Disc(er, eg, eb, ea, x0 + cell / 2f, Height / 2f, 128f, 0.20f, aura, x0, x0 + cell);
        Disc(er, eg, eb, ea, x0 + cell / 2f, Height / 2f, 82f, 0.16f, aura, x0, x0 + cell);
        switch (effectName)
        {
            case "闪电": DrawLightning(er, eg, eb, ea, x0, cell, hi, seed); break;
            case "云雾": DrawClouds(er, eg, eb, ea, x0, cell, hi, rim, dark, seed); break;
            case "火星": DrawEmbers(er, eg, eb, ea, x0, cell, core, rim, seed); break;
            case "风雪": DrawSnow(er, eg, eb, ea, x0, cell, hi, seed); break;
            case "墨迹": DrawInk(er, eg, eb, ea, x0, cell, hi, dark, seed); break;
            case "光尘": DrawDust(er, eg, eb, ea, x0, cell, hi, seed); break;
        }
    }

    private static void Plot(float[] er, float[] eg, float[] eb, float[] ea,
        int x, int y, float a, float r, float g, float b, int clipX0, int clipX1)
    {
        if (x < clipX0 || x >= clipX1 || y < 0 || y >= Height || a <= 0f) return;
        int i = y * Width + x;
        a = Math.Clamp(a, 0f, 1f);
        float inv = 1f - a;
        er[i] = r * a + er[i] * inv;
        eg[i] = g * a + eg[i] * inv;
        eb[i] = b * a + eb[i] * inv;
        ea[i] = a + ea[i] * inv;
    }

    private static void Disc(float[] er, float[] eg, float[] eb, float[] ea,
        float cx, float cy, float radius, float alpha, Color color, int clipX0, int clipX1)
    {
        int minX = Math.Max(clipX0, (int)MathF.Floor(cx - radius));
        int maxX = Math.Min(clipX1 - 1, (int)MathF.Ceiling(cx + radius));
        int minY = Math.Max(0, (int)MathF.Floor(cy - radius));
        int maxY = Math.Min(Height - 1, (int)MathF.Ceiling(cy + radius));
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                float dx = x - cx, dy = y - cy;
                float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d > radius) continue;
                float k = 1f - d / MathF.Max(0.01f, radius);
                Plot(er, eg, eb, ea, x, y, alpha * k * k, color.R, color.G, color.B, clipX0, clipX1);
            }
    }

    private static void Line(float[] er, float[] eg, float[] eb, float[] ea,
        float x1, float y1, float x2, float y2, float width, float alpha, Color color,
        int clipX0, int clipX1)
    {
        int steps = Math.Max(2, (int)MathF.Ceiling(MathF.Max(MathF.Abs(x2 - x1), MathF.Abs(y2 - y1))));
        for (int s = 0; s <= steps; s++)
        {
            float t = s / (float)steps;
            float x = x1 + (x2 - x1) * t;
            float y = y1 + (y2 - y1) * t;
            Disc(er, eg, eb, ea, x, y, width, alpha, color, clipX0, clipX1);
        }
    }

    private static void DrawLightning(float[] er, float[] eg, float[] eb, float[] ea,
        int x0, int cell, Color hi, uint seed)
    {
        var rng = new Lcg(seed);
        Color white = Color.FromArgb(255, 255, 245, 220);
        for (int b = 0; b < 3; b++)
        {
            float x = x0 + 34 + (float)rng.NextDouble() * (cell - 68);
            float y = 12 + (float)rng.NextDouble() * 24;
            var points = new List<PointF> { new(x, y) };
            int segs = 6;
            for (int s = 1; s <= segs; s++)
            {
                x += ((float)rng.NextDouble() - 0.5f) * 62;
                y += (Height - 24f) / segs;
                points.Add(new PointF(Math.Clamp(x, x0 + 18, x0 + cell - 18), y));
            }
            for (int s = 1; s < points.Count; s++)
            {
                Line(er, eg, eb, ea, points[s - 1].X, points[s - 1].Y, points[s].X, points[s].Y, 16f, 0.16f, hi, x0, x0 + cell);
                Line(er, eg, eb, ea, points[s - 1].X, points[s - 1].Y, points[s].X, points[s].Y, 7f, 0.42f, hi, x0, x0 + cell);
                Line(er, eg, eb, ea, points[s - 1].X, points[s - 1].Y, points[s].X, points[s].Y, 2.6f, 0.95f, white, x0, x0 + cell);
            }
            if (b < 2)
            {
                var mid = points[3];
                Line(er, eg, eb, ea, mid.X, mid.Y, mid.X - 52, mid.Y + 56, 3.2f, 0.65f, hi, x0, x0 + cell);
                Line(er, eg, eb, ea, mid.X, mid.Y, mid.X + 48, mid.Y + 38, 2.6f, 0.55f, hi, x0, x0 + cell);
            }
        }
    }

    private static void DrawClouds(float[] er, float[] eg, float[] eb, float[] ea,
        int x0, int cell, Color hi, Color rim, Color dark, uint seed)
    {
        var rng = new Lcg(seed);
        // 云带用亮面 + 暗面交替，确保深色/浅色背景都看得见。
        for (int i = 0; i < 14; i++)
        {
            float cx = x0 + 20 + (float)rng.NextDouble() * (cell - 40);
            float cy = 38 + (float)rng.NextDouble() * (Height - 76);
            float r = 38 + (float)rng.NextDouble() * 54;
            Color c = i % 3 == 0 ? hi : (i % 3 == 1 ? rim : dark);
            Disc(er, eg, eb, ea, cx, cy, r, 0.16f, c, x0, x0 + cell);
            Disc(er, eg, eb, ea, cx + r * 0.55f, cy - 8, r * 0.72f, 0.12f, c, x0, x0 + cell);
        }
        for (int i = 0; i < 4; i++)
        {
            float y = 44 + (float)rng.NextDouble() * (Height - 88);
            Line(er, eg, eb, ea, x0 + 8, y, x0 + cell - 8, y + 10, 7f, 0.10f, hi, x0, x0 + cell);
        }
    }

    private static void DrawEmbers(float[] er, float[] eg, float[] eb, float[] ea,
        int x0, int cell, Color core, Color rim, uint seed)
    {
        var rng = new Lcg(seed);
        Color bright = Color.FromArgb(255, 255, 242, 190);
        for (int i = 0; i < 52; i++)
        {
            float x = x0 + 12 + (float)rng.NextDouble() * (cell - 24);
            float y = 16 + (float)rng.NextDouble() * (Height - 32);
            float r = 1.8f + (float)rng.NextDouble() * 4.2f;
            Color c = i % 4 == 0 ? bright : (i % 2 == 0 ? core : rim);
            Disc(er, eg, eb, ea, x, y, r * 4.2f, 0.20f, c, x0, x0 + cell);
            Disc(er, eg, eb, ea, x, y, r, 0.92f, c, x0, x0 + cell);
            if (i % 7 == 0)
                Line(er, eg, eb, ea, x, y, x + 2, y - r * 7, 2.6f, 0.45f, c, x0, x0 + cell);
        }
    }

    private static void DrawSnow(float[] er, float[] eg, float[] eb, float[] ea,
        int x0, int cell, Color hi, uint seed)
    {
        var rng = new Lcg(seed);
        Color white = Color.FromArgb(255, 255, 255, 255);
        for (int i = 0; i < 70; i++)
        {
            float x = x0 + 10 + (float)rng.NextDouble() * (cell - 20);
            float y = 10 + (float)rng.NextDouble() * (Height - 20);
            float r = 1.4f + (float)rng.NextDouble() * 2.6f;
            Disc(er, eg, eb, ea, x, y, r * 2.8f, 0.18f, hi, x0, x0 + cell);
            Disc(er, eg, eb, ea, x, y, r, 0.90f, white, x0, x0 + cell);
        }
        for (int i = 0; i < 6; i++)
        {
            float x = x0 + 30 + (float)rng.NextDouble() * (cell - 60);
            float y = 12 + (float)rng.NextDouble() * 90;
            Line(er, eg, eb, ea, x, y, x - 60, y + 160, 3f, 0.38f, hi, x0, x0 + cell);
        }
    }

    private static void DrawInk(float[] er, float[] eg, float[] eb, float[] ea,
        int x0, int cell, Color hi, Color dark, uint seed)
    {
        var rng = new Lcg(seed);
        for (int i = 0; i < 12; i++)
        {
            float x = x0 + 24 + (float)rng.NextDouble() * (cell - 48);
            float y = 26 + (float)rng.NextDouble() * (Height - 52);
            float r = 12 + (float)rng.NextDouble() * 28;
            Disc(er, eg, eb, ea, x, y, r, 0.22f, dark, x0, x0 + cell);
            Disc(er, eg, eb, ea, x, y, r * 0.58f, 0.28f, hi, x0, x0 + cell);
        }
        for (int i = 0; i < 38; i++)
        {
            float x = x0 + 10 + (float)rng.NextDouble() * (cell - 20);
            float y = 12 + (float)rng.NextDouble() * (Height - 24);
            float r = 1.4f + (float)rng.NextDouble() * 3.4f;
            Disc(er, eg, eb, ea, x, y, r, i % 3 == 0 ? 0.78f : 0.48f,
                i % 3 == 0 ? hi : dark, x0, x0 + cell);
        }
        for (int i = 0; i < 5; i++)
        {
            float x = x0 + 40 + (float)rng.NextDouble() * (cell - 80);
            float y = 30 + (float)rng.NextDouble() * (Height - 60);
            Line(er, eg, eb, ea, x, y, x + 70, y + 50, 2.4f, 0.32f, hi, x0, x0 + cell);
        }
    }

    private static void DrawDust(float[] er, float[] eg, float[] eb, float[] ea,
        int x0, int cell, Color hi, uint seed)
    {
        var rng = new Lcg(seed);
        Color white = Color.FromArgb(255, 255, 253, 225);
        for (int i = 0; i < 64; i++)
        {
            float x = x0 + 10 + (float)rng.NextDouble() * (cell - 20);
            float y = 12 + (float)rng.NextDouble() * (Height - 24);
            float r = 1.2f + (float)rng.NextDouble() * 2.8f;
            Disc(er, eg, eb, ea, x, y, r * 4f, 0.18f, hi, x0, x0 + cell);
            Disc(er, eg, eb, ea, x, y, r, 0.92f, white, x0, x0 + cell);
            if (i % 5 == 0)
            {
                Line(er, eg, eb, ea, x - r * 4, y, x + r * 4, y, 1.8f, 0.40f, white, x0, x0 + cell);
                Line(er, eg, eb, ea, x, y - r * 4, x, y + r * 4, 1.8f, 0.40f, white, x0, x0 + cell);
            }
        }
    }

    private static uint StableHash(string value)
    {
        uint h = 2166136261;
        foreach (char c in value) { h ^= c; h = unchecked(h * 16777619); }
        return h;
    }

    private sealed class Lcg(uint state)
    {
        private uint _state = state == 0 ? 1u : state;
        public double NextDouble()
        {
            _state = unchecked(_state * 1664525 + 1013904223);
            return _state / 4294967296.0;
        }
    }
}
