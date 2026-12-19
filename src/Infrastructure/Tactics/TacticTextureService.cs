using System.Buffers.Binary;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LiKanhaiTools;

/// <summary>
/// 把战法标题图写进 0002/ScreenLayout.rdb 的 512×128 / 1024×256 两个 G1T 纹理槽。
/// 文件从共享剧本路径自动推导：&lt;游戏根&gt;\0010_SC\fixdataex.s14 → &lt;游戏根&gt;\0002\ScreenLayout.rdb。
/// 不新增 RDB 索引条目：优先复用已有 ch_texture_senpo_&lt;slot&gt;，否则改名一个未使用的 kr_/en_/tw_ 载体。
/// </summary>
public static class TacticTextureService
{
    public const int MaxSupportedTitleSlot = 200;

    public sealed record ApplyResult(string RdbPath, string BackupDirectory, string TextureName, string CarrierName);
    public sealed record DeleteResult(string RdbPath, string BackupDirectory, string RestoredName);

    // ------------------------------------------------------------------
    // 入口
    // ------------------------------------------------------------------

    public static ApplyResult Apply(string fixdataexPath, int slotId, Bitmap big, Bitmap small)
    {
        return TacticIndependentResourceService.Apply(fixdataexPath,slotId,big,small);
    }

    public static DeleteResult Delete(string path,int slot)=>TacticIndependentResourceService.Delete(path,slot);

    public static string FindRdbPath(string fixdataexPath)
    {
        string fix = Path.GetFullPath(fixdataexPath);
        if (!File.Exists(fix)) throw new FileNotFoundException("找不到共享剧本。", fix);
        string? dataDir = Path.GetDirectoryName(fix);
        string? root = dataDir is null ? null : Path.GetDirectoryName(dataDir);
        if (root is null) throw new DirectoryNotFoundException("共享剧本路径无法推导游戏根目录。");
        string rdb = Path.Combine(root, "0002", "ScreenLayout.rdb");
        if (!File.Exists(rdb))
            throw new FileNotFoundException($"找不到游戏贴图索引：{rdb}（请确认共享剧本来自 0010_SC 目录）", rdb);
        return rdb;
    }

    private sealed record TextureInfo(int Index, int Start, int Width, int Height, int Format,
        int BlockStart, int BlockLength);

    private static class G1TTextures
    {
        public static List<TextureInfo> Parse(byte[] data)
        {
            var (table, count) = ReadTableHeader(data);
            var offsets = new int[count];
            for (int i = 0; i < count; i++) offsets[i] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(table + i * 4));
            var list = new List<TextureInfo>();
            for (int i = 0; i < count; i++)
                list.Add(ReadTexture(data, table, offsets, i));
            return list;
        }

        private static (int Table, int Count) ReadTableHeader(byte[] data)
        {
            if (data.Length < 24 || data[0] != 'G' || data[1] != 'T' || data[2] != '1' || data[3] != 'G')
                throw new InvalidDataException("不是 G1T 纹理。");
            int table = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12));
            int count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(16));
            if (count <= 0 || table < 0 || table + count * 4 > data.Length)
                throw new InvalidDataException("G1T 纹理表无效。");
            return (table, count);
        }

        private static TextureInfo ReadTexture(byte[] data, int table, int[] offsets, int i)
        {
            int pos = table + offsets[i];
            if (pos + 8 > data.Length) throw new InvalidDataException("G1T 纹理偏移越界。");
            int fmt = data[pos + 1];
            int dxdy = data[pos + 2];
            int width = 1 << (dxdy & 0xF);
            int height = 1 << (dxdy >> 4);
            int header = 8;
            if (data[pos + 7] != 0)
            {
                int extra = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 8));
                header += extra;
                if (extra >= 16) width = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 20));
                if (extra >= 20) height = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(pos + 24));
            }
            int next = i + 1 < offsets.Length ? table + offsets[i + 1] : data.Length;
            return new TextureInfo(i, pos + header, width, height, fmt, pos, next - pos);
        }
    }

    public static Bitmap DecodeG1T(byte[] data, int index)
    {
        var texture = G1TTextures.Parse(data).Single(x => x.Index == index);
        if (texture.Format != 0x5B)
            throw new InvalidDataException($"暂不支持标题纹理格式0x{texture.Format:X2}");
        var bitmap = new Bitmap(texture.Width, texture.Height, PixelFormat.Format32bppArgb);
        try
        {
            var pixels = new byte[texture.Width * texture.Height * 4];
            int at = texture.Start;
            for (int y = 0; y < texture.Height; y += 4)
            {
                for (int x = 0; x < texture.Width; x += 4)
                {
                    DecodeBlock(data, at, texture, x, y, pixels);
                    at += 16;
                }
            }
            var bits = bitmap.LockBits(new Rectangle(0, 0, texture.Width, texture.Height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < texture.Height; y++)
                    Marshal.Copy(pixels, y * texture.Width * 4, bits.Scan0 + y * bits.Stride, texture.Width * 4);
            }
            finally { bitmap.UnlockBits(bits); }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void DecodeBlock(byte[] data, int at, TextureInfo texture, int x, int y, byte[] pixels)
    {
        if (at + 16 > data.Length) throw new InvalidDataException("BC3纹理长度不足");
        var alpha = DecodeAlpha(data[at], data[at + 1]);
        ulong alphaBits = 0;
        for (int i = 0; i < 6; i++) alphaBits |= (ulong)data[at + 2 + i] << (8 * i);
        int c0 = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 8));
        int c1 = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at + 10));
        var palette = ColorPalette(c0, c1);
        uint colorBits = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 12));
        for (int i = 0; i < 16; i++)
        {
            int px = x + i % 4, py = y + i / 4;
            if (px >= texture.Width || py >= texture.Height) continue;
            var rgb = palette[(colorBits >> (2 * i)) & 3];
            int offset = (py * texture.Width + px) * 4;
            pixels[offset] = (byte)rgb[2];
            pixels[offset + 1] = (byte)rgb[1];
            pixels[offset + 2] = (byte)rgb[0];
            pixels[offset + 3] = alpha[(alphaBits >> (3 * i)) & 7];
        }
    }

    private static byte[] DecodeAlpha(byte a0, byte a1)
    {
        var alpha = new byte[8];
        alpha[0] = a0;
        alpha[1] = a1;
        if (a0 > a1)
        {
            for (int i = 1; i <= 6; i++) alpha[i + 1] = (byte)(((7 - i) * a0 + i * a1) / 7);
        }
        else
        {
            for (int i = 1; i <= 4; i++) alpha[i + 1] = (byte)(((5 - i) * a0 + i * a1) / 5);
            alpha[6] = 0;
            alpha[7] = 255;
        }
        return alpha;
    }

    internal static void PatchG1T(byte[] data, Bitmap big, Bitmap small)
    {
        var textures = G1TTextures.Parse(data);
        bool bigDone = false, smallDone = false;
        foreach (TextureInfo texture in textures)
        {
            if (texture.Format != 0x5B) continue;
            Bitmap source;
            if (texture.Width == 1024 && texture.Height == 256) source = big;
            else if (texture.Width == 512 && texture.Height == 128) source = small;
            else continue;
            WriteTexture(data, texture, source);
            if (texture.Width == 1024) bigDone = true; else smallDone = true;
        }
        if (!bigDone || !smallDone) throw new InvalidDataException("G1T 缺少 512×128 或 1024×256 标题纹理。");
    }

    private static void WriteTexture(byte[] data, TextureInfo texture, Bitmap source)
    {
        byte[] bc3 = EncodeBC3(source);
        if (bc3.Length != texture.Width * texture.Height)
            throw new InvalidDataException("BC3 数据长度与纹理尺寸不一致。");
        bc3.CopyTo(data, texture.Start);
    }

    private static byte[] EncodeBC3(Bitmap bitmap)
    {
        using var source = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(source))
        {
            graphics.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            graphics.DrawImage(bitmap, 0, 0, bitmap.Width, bitmap.Height);
        }
        BitmapData data = source.LockBits(new Rectangle(0, 0, source.Width, source.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte[] pixels = new byte[stride * source.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            using var output = new MemoryStream(source.Width * source.Height);
            for (int y = 0; y < source.Height; y += 4)
            {
                for (int x = 0; x < source.Width; x += 4)
                {
                    var block = new byte[64];
                    for (int by = 0; by < 4; by++)
                    {
                        for (int bx = 0; bx < 4; bx++)
                        {
                            int si = (y + by) * stride + (x + bx) * 4;
                            int di = (by * 4 + bx) * 4;
                            block[di + 0] = pixels[si + 2]; // R
                            block[di + 1] = pixels[si + 1]; // G
                            block[di + 2] = pixels[si + 0]; // B
                            block[di + 3] = pixels[si + 3]; // A
                        }
                    }
                    output.Write(EncodeBC3Block(block));
                }
            }
            return output.ToArray();
        }
        finally { source.UnlockBits(data); }
    }

    private static byte[] EncodeBC3Block(byte[] rgba)
    {
        var (a0, a1, alphaBits) = EncodeAlpha(rgba);
        var (c0, c1) = ColorEndpoints(rgba);
        uint colorBits = EncodeColors(rgba, ColorPalette(c0, c1));
        var result = new byte[16];
        result[0] = (byte)a0; result[1] = (byte)a1;
        for (int i = 0; i < 6; i++) result[2 + i] = (byte)(alphaBits >> (8 * i));
        result[8] = (byte)c0; result[9] = (byte)(c0 >> 8);
        result[10] = (byte)c1; result[11] = (byte)(c1 >> 8);
        for (int i = 0; i < 4; i++) result[12 + i] = (byte)(colorBits >> (8 * i));
        return result;
    }

    private static (int First, int Second, ulong Bits) EncodeAlpha(byte[] rgba)
    {
        int a0 = 0, a1 = 255;
        for (int i = 0; i < 16; i++) { int a = rgba[i * 4 + 3]; if (a > a0) a0 = a; if (a < a1) a1 = a; }
        if (a0 == a1) { a1 = Math.Max(0, a0 - 1); a0 = Math.Min(255, a1 + 1); }
        var alphaPalette = new int[8];
        alphaPalette[0] = a0; alphaPalette[1] = a1;
        for (int i = 0; i < 6; i++) alphaPalette[i + 2] = ((6 - i) * a0 + i * a1 + 3) / 7;
        ulong alphaBits = 0;
        for (int i = 0; i < 16; i++)
        {
            int a = rgba[i * 4 + 3], best = 0, distance = int.MaxValue;
            for (int p = 0; p < 8; p++)
            {
                int d = Math.Abs(a - alphaPalette[p]);
                if (d < distance) { distance = d; best = p; }
            }
            alphaBits |= (ulong)best << (3 * i);
        }
        return (a0, a1, alphaBits);
    }

    private static (int First, int Second) ColorEndpoints(byte[] rgba)
    {
        int c0 = 0, c1 = 0;
        int maxLum = -1, minLum = int.MaxValue;
        for (int i = 0; i < 16; i++)
        {
            int r = rgba[i * 4 + 0], g = rgba[i * 4 + 1], b = rgba[i * 4 + 2];
            int lum = r * 299 + g * 587 + b * 114;
            if (lum > maxLum) { maxLum = lum; c0 = Rgb565(r, g, b); }
            if (lum < minLum) { minLum = lum; c1 = Rgb565(r, g, b); }
        }
        if (c0 < c1) (c0, c1) = (c1, c0);
        if (c0 == c1) { c0 = Math.Min(0xFFFF, c0 + 1); c1 = Math.Max(0, c0 - 1); }
        return (c0, c1);
    }

    private static int[][] ColorPalette(int c0, int c1)
    {
        int[] p0 = Unpack565(c0), p1 = Unpack565(c1);
        return
        [
            p0, p1,
            new[] { (2 * p0[0] + p1[0]) / 3, (2 * p0[1] + p1[1]) / 3, (2 * p0[2] + p1[2]) / 3 },
            new[] { (p0[0] + 2 * p1[0]) / 3, (p0[1] + 2 * p1[1]) / 3, (p0[2] + 2 * p1[2]) / 3 }
        ];
    }

    private static uint EncodeColors(byte[] rgba, int[][] palette)
    {
        uint colorBits = 0;
        for (int i = 0; i < 16; i++)
        {
            int r = rgba[i * 4 + 0], g = rgba[i * 4 + 1], b = rgba[i * 4 + 2];
            int best = 0, distance = int.MaxValue;
            for (int p = 0; p < 4; p++)
            {
                int dr = r - palette[p][0], dg = g - palette[p][1], db = b - palette[p][2];
                int d = dr * dr + dg * dg + db * db;
                if (d < distance) { distance = d; best = p; }
            }
            colorBits |= (uint)best << (2 * i);
        }
        return colorBits;
    }

    private static int Rgb565(int r, int g, int b) =>
        ((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255);

    private static int[] Unpack565(int value) =>
    [
        ((value >> 11) & 31) * 255 / 31,
        ((value >> 5) & 63) * 255 / 63,
        (value & 31) * 255 / 31
    ];
}
