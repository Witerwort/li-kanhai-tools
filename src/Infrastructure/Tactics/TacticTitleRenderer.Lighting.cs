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
    // ---------------------------------------------------------------------
    // 光影合成（移植 tactic_title_maker.py halo=thick）
    // ---------------------------------------------------------------------

    private sealed class PixelBuffer
    {
        public required int W { get; init; }
        public required int H { get; init; }
        public required float[] R { get; init; }
        public required float[] G { get; init; }
        public required float[] B { get; init; }
        public required float[] A { get; init; }

        public Bitmap ToBitmap()
        {
            var bitmap = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            BitmapData data = bitmap.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride;
                var pixels = new byte[stride * H];
                for (int y = 0; y < H; y++)
                {
                    int row = y * stride;
                    int src = y * W;
                    for (int x = 0; x < W; x++)
                    {
                        float a = A[src + x];
                        if (a <= 0f)
                        {
                            continue;
                        }

                        if (a > 1f)
                        {
                            a = 1f;
                        }

                        // R/G/B 是预乘后的 0..255 量纲，先反预乘再裁剪到字节。
                        float inv = 1f / a;
                        int index = row + x * 4;
                        pixels[index] = ToByte255(B[src + x] * inv);
                        pixels[index + 1] = ToByte255(G[src + x] * inv);
                        pixels[index + 2] = ToByte255(R[src + x] * inv);
                        pixels[index + 3] = ToByteUnit(a);
                    }
                }

                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return bitmap;
        }
    }

    private static PixelBuffer RenderEffects(float[] mask, Rectangle bbox, Color hi, Color core, Color rim, Color dark)
    {
        int w = Width;
        int h = Height;
        int n = w * h;

        float[] top = Subtract(mask, Shift(mask, 0, 3));
        float[] bottom = Subtract(mask, Shift(mask, 0, -4));
        float[] left = Subtract(mask, Shift(mask, 3, 0));
        float[] right = Subtract(mask, Shift(mask, -3, 0));

        var ndotl = LightDirection(mask);
        var face = FaceGradient(bbox, hi, core, dark);
        ShadeFace(face, bottom, right, ndotl);
        WarmFace(face, mask, bbox, hi);
        // 预乘 RGBA 合成缓冲。
        var outR = new float[n];
        var outG = new float[n];
        var outB = new float[n];
        var outA = new float[n];

        var output = new PixelBuffer { W = w, H = h, R = outR, G = outG, B = outB, A = outA };
        PaintOutline(output, mask, rim, dark);
        CompositeFace(output, mask, face);
        PaintHighlights(output, mask, hi, bbox, ndotl, top, left);
        PaintLowerRim(output, bottom, rim);
        return output;
    }

    private static float[] LightDirection(float[] mask)
    {
        int n = Width * Height;
        // 笔画方向 / 左上光源。
        float[] field = Blur(mask, 2.4f);
        Gradient(field, out float[] gx, out float[] gy);
        var ndotl = new float[n];
        for (int i = 0; i < n; i++)
        {
            float norm = MathF.Sqrt(gx[i] * gx[i] + gy[i] * gy[i]) + 1e-6f;
            float nx = gx[i] / norm;
            float ny = gy[i] / norm;
            ndotl[i] = Clamp(nx * -0.52f + ny * -0.85f, 0f, 1f);
        }
        return ndotl;
    }

    private static (float[] R, float[] G, float[] B) FaceGradient(Rectangle bbox, Color hi, Color core, Color dark)
    {
        int w = Width, h = Height, n = w * h;
        // 字芯：大面积主色，顶部窄高光，底部沉入阴影。
        float[] faceR = new float[n];
        float[] faceG = new float[n];
        float[] faceB = new float[n];
        float hiR = hi.R, hiG = hi.G, hiB = hi.B;
        float coreR = core.R, coreG = core.G, coreB = core.B;
        float darkR = dark.R, darkG = dark.G, darkB = dark.B;
        float lowR = coreR * 0.90f + darkR * 0.10f;
        float lowG = coreG * 0.90f + darkG * 0.10f;
        float lowB = coreB * 0.90f + darkB * 0.10f;

        int by0 = bbox.Y, by1 = bbox.Y + bbox.Height;
        float bh = Math.Max(1, by1 - by0);
        for (int y = 0; y < h; y++)
        {
            float t = Clamp((y - by0) / bh, 0f, 1f);
            GradStops(t,
                (0.00f, hiR, hiG, hiB),
                (0.08f, hiR, hiG, hiB),
                (0.24f, coreR, coreG, coreB),
                (0.76f, coreR, coreG, coreB),
                (0.92f, lowR, lowG, lowB),
                (1.00f, lowR * 0.85f, lowG * 0.85f, lowB * 0.85f),
                out float r, out float g, out float b);
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                faceR[row + x] = r;
                faceG[row + x] = g;
                faceB[row + x] = b;
            }
        }
        return (faceR, faceG, faceB);
    }

    private static void ShadeFace((float[] R, float[] G, float[] B) face, float[] bottom,
        float[] right, float[] ndotl)
    {
        var (faceR, faceG, faceB) = face;
        int n = Width * Height;
        // 内侧背光：右下、下沿压暗。
        var shade = new float[n];
        for (int i = 0; i < n; i++)
        {
            shade[i] = Clamp((bottom[i] * 0.95f + right[i] * 0.75f) * (1f - ndotl[i]), 0f, 1f);
        }

        shade = Blur(shade, 2.8f);
        for (int i = 0; i < n; i++)
        {
            float factor = 1f - 0.18f * shade[i];
            faceR[i] *= factor;
            faceG[i] *= factor;
            faceB[i] *= factor;
        }
    }

    private static void WarmFace((float[] R, float[] G, float[] B) face, float[] mask, Rectangle bbox, Color hi)
    {
        var (faceR, faceG, faceB) = face;
        int w = Width, h = Height;
        float hiR = hi.R, hiG = hi.G, hiB = hi.B;
        int bx0 = bbox.X, bx1 = bbox.X + bbox.Width;
        int by0 = bbox.Y, by1 = bbox.Y + bbox.Height;
        float bw = Math.Max(1, bx1 - bx0);
        float bh = Math.Max(1, by1 - by0);
        // 左上轻微暖光，不形成大面积粉面。
        for (int y = 0; y < h; y++)
        {
            float ly = (y - by0) / bh;
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                float lift = Clamp(1f - ((x - bx0) / bw * 0.55f + ly * 0.45f), 0f, 1f);
                int i = row + x;
                float k = lift * mask[i] * 0.10f;
                faceR[i] += (hiR - faceR[i]) * k;
                faceG[i] += (hiG - faceG[i]) * k;
                faceB[i] += (hiB - faceB[i]) * k;
            }
        }
    }

    private static void PaintOutline(PixelBuffer output, float[] mask, Color rim, Color dark)
    {
        // 1) 厚实深色外轮廓：先向外扩 9px，再在边缘加不规则起伏。
        // 轮廓颜色跟随预设配色（青碧=深青、冰蓝=深蓝、银白=深灰蓝…），
        // 不再统一用参考图的深红，否则青/蓝字会出现违和的红边。
        Color halo = HaloColorFor(rim, dark);
        float[] sil = MaxFilter(mask, 19);
        float[] wideSil = MaxFilter(mask, 15);
        sil = Max(sil, Shift(wideSil, 2, 1));
        sil = Max(sil, Shift(wideSil, -1, -1));
        sil = Blur(sil, 1.4f);

        // 2) 外圈柔光：保留贴边软光，但收敛到较窄范围，避免整张画布被半透明填充。
        float[] outer = Blur(sil, 5.5f);
        CompositeSolid(output.R, output.G, output.B, output.A, rim.R, rim.G, rim.B, outer, 0.18f);

        // 3) 厚轮廓本体。
        CompositeSolid(output.R, output.G, output.B, output.A, halo.R, halo.G, halo.B, sil, 0.94f);

        // 4) 轮廓内侧（贴着字芯的一圈）的亮边，避免轮廓变成纯黑块；
        //    只取贴边 2~3px，颜色仍用该配色的下缘色。
        float[] ring = Blur(Subtract(MaxFilter(mask, 5), mask), 1.6f);
        CompositeSolid(output.R, output.G, output.B, output.A, rim.R, rim.G, rim.B, ring, 0.54f);
    }

    private static void CompositeFace(PixelBuffer output, float[] mask, (float[] R, float[] G, float[] B) face)
    {
        int n = Width * Height;
        var (faceR, faceG, faceB) = face;
        // 5) 字芯。
        for (int i = 0; i < n; i++)
        {
            float sa = mask[i];
            if (sa <= 0f)
            {
                continue;
            }

            float inv = 1f - sa;
            output.R[i] = faceR[i] * sa + output.R[i] * inv;
            output.G[i] = faceG[i] * sa + output.G[i] * inv;
            output.B[i] = faceB[i] * sa + output.B[i] * inv;
            output.A[i] = sa + output.A[i] * inv;
        }
    }

    private static void PaintHighlights(PixelBuffer output, float[] mask, Color hi,
        Rectangle bbox, float[] ndotl, float[] top, float[] left)
    {
        int w = Width, h = Height, n = w * h;
        float hiR = hi.R, hiG = hi.G, hiB = hi.B;
        int by0 = bbox.Y, by1 = bbox.Y + bbox.Height;
        float bh = Math.Max(1, by1 - by0);
        // 6) 左上方大面积柔光。
        var broad = new float[n];
        for (int y = 0; y < h; y++)
        {
            float up = Clamp(1f - (y - by0) / bh, 0f, 1f);
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                broad[i] = mask[i] * (0.20f + 0.80f * ndotl[i]) * (0.45f + 0.55f * up);
            }
        }

        broad = Blur(broad, 5.0f);
        CompositeSolid(output.R, output.G, output.B, output.A, hiR, hiG, hiB, broad, 0.18f);

        // 7) 上沿短高光。
        var topHighlight = new float[n];
        for (int i = 0; i < n; i++)
        {
            topHighlight[i] = Clamp((top[i] * 1.20f + left[i] * 0.55f) * (0.20f + 0.80f * ndotl[i]), 0f, 1f);
        }

        topHighlight = Blur(topHighlight, 1.2f);
        CompositeSolid(output.R, output.G, output.B, output.A, hiR, hiG, hiB, topHighlight, 0.96f);
    }

    private static void PaintLowerRim(PixelBuffer output, float[] bottom, Color rim)
    {
        int n = Width * Height;
        // 8) 下缘透色。
        var rimMask = new float[n];
        for (int i = 0; i < n; i++)
        {
            rimMask[i] = bottom[i] * 1.10f;
        }

        rimMask = Blur(rimMask, 2.0f);
        for (int i = 0; i < n; i++)
        {
            rimMask[i] = Clamp(rimMask[i], 0f, 1f);
        }

        CompositeSolid(output.R, output.G, output.B, output.A, rim.R, rim.G, rim.B, rimMask, 0.78f);
    }

    /// <summary>以固定颜色、给定 alpha 掩码做 source-over 合成（alpha 已预乘）。</summary>
    private static void CompositeSolid(
        float[] outR, float[] outG, float[] outB, float[] outA,
        float r, float g, float b, float[] alpha, float strength)
    {
        for (int i = 0; i < alpha.Length; i++)
        {
            float sa = Clamp(alpha[i] * strength, 0f, 1f);
            if (sa <= 0f)
            {
                continue;
            }

            float inv = 1f - sa;
            outR[i] = r * sa + outR[i] * inv;
            outG[i] = g * sa + outG[i] * inv;
            outB[i] = b * sa + outB[i] * inv;
            outA[i] = sa + outA[i] * inv;
        }
    }

    private static void GradStops(
        float t,
        (float Pos, float R, float G, float B) s0,
        (float Pos, float R, float G, float B) s1,
        (float Pos, float R, float G, float B) s2,
        (float Pos, float R, float G, float B) s3,
        (float Pos, float R, float G, float B) s4,
        (float Pos, float R, float G, float B) s5,
        out float r, out float g, out float b)
    {
        if (t <= s0.Pos) { r = s0.R; g = s0.G; b = s0.B; return; }
        if (t >= s5.Pos) { r = s5.R; g = s5.G; b = s5.B; return; }

        (float Pos, float R, float G, float B) from = s0;
        (float Pos, float R, float G, float B) to = s1;
        if (t >= s5.Pos) { from = s5; to = s5; }
        else if (t >= s4.Pos) { from = s4; to = s5; }
        else if (t >= s3.Pos) { from = s3; to = s4; }
        else if (t >= s2.Pos) { from = s2; to = s3; }
        else if (t >= s1.Pos) { from = s1; to = s2; }

        float span = to.Pos - from.Pos;
        float k = span <= 0f ? 0f : (t - from.Pos) / span;
        r = from.R + (to.R - from.R) * k;
        g = from.G + (to.G - from.G) * k;
        b = from.B + (to.B - from.B) * k;
    }
}
