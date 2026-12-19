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
    // 基础图像操作（对应 PIL 的 shift/subtract/lighter/MaxFilter/GaussianBlur）
    // ---------------------------------------------------------------------

    private static float[] Shift(float[] src, int dx, int dy)
    {
        int w = Width;
        int h = Height;
        var dst = new float[src.Length];
        int x0 = Math.Max(0, dx), x1 = Math.Min(w, w + dx);
        int y0 = Math.Max(0, dy), y1 = Math.Min(h, h + dy);
        if (x1 <= x0 || y1 <= y0)
        {
            return dst;
        }

        int copy = x1 - x0;
        for (int y = y0; y < y1; y++)
        {
            Array.Copy(src, (y - dy) * w + (x0 - dx), dst, y * w + x0, copy);
        }

        return dst;
    }

    private static float[] Subtract(float[] a, float[] b)
    {
        var dst = new float[a.Length];
        for (int i = 0; i < a.Length; i++)
        {
            float v = a[i] - b[i];
            dst[i] = v > 0f ? v : 0f;
        }

        return dst;
    }

    private static float[] Max(float[] a, float[] b)
    {
        var dst = new float[a.Length];
        for (int i = 0; i < a.Length; i++)
        {
            dst[i] = a[i] > b[i] ? a[i] : b[i];
        }

        return dst;
    }

    /// <summary>方形最大值滤波（PIL MaxFilter(size)）：可分离为横向 + 纵向。</summary>
    private static float[] MaxFilter(float[] src, int size)
    {
        int w = Width;
        int h = Height;
        int radius = Math.Max(0, size / 2);
        var tmp = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int from = Math.Max(0, x - radius);
                int to = Math.Min(w - 1, x + radius);
                float m = 0f;
                for (int k = from; k <= to; k++)
                {
                    float v = src[row + k];
                    if (v > m) m = v;
                }

                tmp[row + x] = m;
            }
        }

        var dst = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            int from = Math.Max(0, y - radius);
            int to = Math.Min(h - 1, y + radius);
            for (int x = 0; x < w; x++)
            {
                float m = 0f;
                for (int k = from; k <= to; k++)
                {
                    float v = tmp[k * w + x];
                    if (v > m) m = v;
                }

                dst[y * w + x] = m;
            }
        }

        return dst;
    }

    /// <summary>可分离高斯模糊；sigma 单位与 PIL GaussianBlur 的 radius 对应。</summary>
    private static float[] Blur(float[] src, float sigma)
    {
        if (sigma <= 0.01f)
        {
            return (float[])src.Clone();
        }

        int w = Width;
        int h = Height;
        int radius = Math.Max(1, (int)MathF.Ceiling(sigma * 3f));
        var kernel = GaussianKernel(sigma, radius);
        var tmp = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                float acc = 0f;
                int from = Math.Max(-radius, -x);
                int to = Math.Min(radius, w - 1 - x);
                for (int k = from; k <= to; k++)
                {
                    acc += src[row + x + k] * kernel[k + radius];
                }

                tmp[row + x] = acc;
            }
        }

        var dst = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            int from = Math.Max(-radius, -y);
            int to = Math.Min(radius, h - 1 - y);
            for (int x = 0; x < w; x++)
            {
                float acc = 0f;
                int i = y * w + x;
                for (int k = from; k <= to; k++)
                {
                    acc += tmp[i + k * w] * kernel[k + radius];
                }

                dst[i] = acc;
            }
        }

        return dst;
    }

    private static float[] GaussianKernel(float sigma, int radius)
    {
        var kernel = new float[radius * 2 + 1];
        float factor = 1f / (2f * sigma * sigma);
        float sum = 0f;
        for (int i = -radius; i <= radius; i++)
        {
            float v = MathF.Exp(-i * i * factor);
            kernel[i + radius] = v;
            sum += v;
        }

        for (int i = 0; i < kernel.Length; i++)
        {
            kernel[i] /= sum;
        }
        return kernel;
    }

    /// <summary>中心差分（边界单侧差分），与 numpy.gradient 默认行为一致。</summary>
    private static void Gradient(float[] src, out float[] gx, out float[] gy)
    {
        int w = Width;
        int h = Height;
        gx = new float[src.Length];
        gy = new float[src.Length];
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                if (w == 1)
                {
                    gx[i] = 0f;
                }
                else if (x == 0)
                {
                    gx[i] = src[i + 1] - src[i];
                }
                else if (x == w - 1)
                {
                    gx[i] = src[i] - src[i - 1];
                }
                else
                {
                    gx[i] = (src[i + 1] - src[i - 1]) * 0.5f;
                }

                if (h == 1)
                {
                    gy[i] = 0f;
                }
                else if (y == 0)
                {
                    gy[i] = src[i + w] - src[i];
                }
                else if (y == h - 1)
                {
                    gy[i] = src[i] - src[i - w];
                }
                else
                {
                    gy[i] = (src[i + w] - src[i - w]) * 0.5f;
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // 小工具
    // ---------------------------------------------------------------------

    private static byte[] ReadAlpha(Bitmap bitmap)
    {
        int w = bitmap.Width;
        int h = bitmap.Height;
        BitmapData data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        var alpha = new byte[w * h];
        try
        {
            int stride = data.Stride;
            var row = new byte[stride];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * stride, row, 0, stride);
                for (int x = 0; x < w; x++)
                {
                    alpha[y * w + x] = row[x * 4 + 3];
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }

        return alpha;
    }

    private static byte ToByteUnit(float value)
    {
        float v = value * 255f;
        if (v <= 0f) return 0;
        if (v >= 255f) return 255;
        return (byte)MathF.Round(v);
    }

    private static byte ToByte255(float value)
    {
        if (value <= 0f) return 0;
        if (value >= 255f) return 255;
        return (byte)MathF.Round(value);
    }

    private static float Clamp(float value, float min, float max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}
