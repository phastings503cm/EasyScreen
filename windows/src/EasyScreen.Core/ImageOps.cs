namespace EasyScreen.Core;

/// <summary>32-bit BGRA pixels (straight alpha), rows top-first, stride = width × 4. Matches GDI+'s Format32bppArgb.</summary>
public sealed class PixelBuffer
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }
    public int Stride => Width * 4;

    public PixelBuffer(int width, int height, byte[]? data = null)
    {
        if (width < 0 || height < 0) throw new ArgumentOutOfRangeException(nameof(width));
        Width = width;
        Height = height;
        Data = data ?? new byte[width * height * 4];
        if (Data.Length < width * height * 4) throw new ArgumentException("Pixel data is too short.", nameof(data));
    }

    public static PixelBuffer Solid(int width, int height, Rgba color)
    {
        var buffer = new PixelBuffer(width, height);
        for (int i = 0; i < width * height; i++)
        {
            buffer.Data[i * 4] = color.B;
            buffer.Data[i * 4 + 1] = color.G;
            buffer.Data[i * 4 + 2] = color.R;
            buffer.Data[i * 4 + 3] = color.A;
        }
        return buffer;
    }

    public (int R, int G, int B) GetRgb(int x, int y)
    {
        int o = (y * Width + x) * 4;
        return (Data[o + 2], Data[o + 1], Data[o]);
    }

    public Rgba Get(int x, int y)
    {
        int o = (y * Width + x) * 4;
        return new Rgba(Data[o + 2], Data[o + 1], Data[o], Data[o + 3]);
    }

    public void Set(int x, int y, Rgba c)
    {
        int o = (y * Width + x) * 4;
        Data[o] = c.B;
        Data[o + 1] = c.G;
        Data[o + 2] = c.R;
        Data[o + 3] = c.A;
    }

    public void Fill(int x0, int y0, int width, int height, Rgba color)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(Height, y0 + height); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(Width, x0 + width); x++)
                Set(x, y, color);
    }

    /// <summary>A copy of the given region (clipped to the buffer).</summary>
    public PixelBuffer Crop(int x, int y, int width, int height)
    {
        int x0 = Math.Clamp(x, 0, Width), y0 = Math.Clamp(y, 0, Height);
        int x1 = Math.Clamp(x + width, 0, Width), y1 = Math.Clamp(y + height, 0, Height);
        var crop = new PixelBuffer(x1 - x0, y1 - y0);
        for (int row = y0; row < y1; row++)
            Buffer.BlockCopy(Data, (row * Width + x0) * 4, crop.Data, (row - y0) * crop.Stride, crop.Stride);
        return crop;
    }
}

/// <summary>Pixel effects used by obfuscation and the highlighter. They only ever read pixels inside the region.</summary>
public static class ImageOps
{
    /// <summary>Replaces every <paramref name="block"/>×<paramref name="block"/> tile with its average colour.</summary>
    public static PixelBuffer Pixelate(PixelBuffer source, int block)
    {
        block = Math.Max(1, block);
        int w = source.Width, h = source.Height;
        var result = new PixelBuffer(w, h);
        var src = source.Data;
        var dst = result.Data;
        for (int tileY = 0; tileY < h; tileY += block)
        {
            for (int tileX = 0; tileX < w; tileX += block)
            {
                int endY = Math.Min(tileY + block, h), endX = Math.Min(tileX + block, w);
                long b = 0, g = 0, r = 0, a = 0;
                for (int y = tileY; y < endY; y++)
                {
                    int o = (y * w + tileX) * 4;
                    for (int x = tileX; x < endX; x++, o += 4)
                    {
                        b += src[o]; g += src[o + 1]; r += src[o + 2]; a += src[o + 3];
                    }
                }
                int count = (endY - tileY) * (endX - tileX);
                byte ab = (byte)(b / count), ag = (byte)(g / count), ar = (byte)(r / count), aa = (byte)(a / count);
                for (int y = tileY; y < endY; y++)
                {
                    int o = (y * w + tileX) * 4;
                    for (int x = tileX; x < endX; x++, o += 4)
                    {
                        dst[o] = ab; dst[o + 1] = ag; dst[o + 2] = ar; dst[o + 3] = aa;
                    }
                }
            }
        }
        return result;
    }

    /// <summary>Box sizes whose three passes approximate a Gaussian with the given sigma.</summary>
    internal static int[] BoxesForGauss(double sigma, int n = 3)
    {
        double wIdeal = Math.Sqrt(12 * sigma * sigma / n + 1);
        int wl = (int)Math.Floor(wIdeal);
        if (wl % 2 == 0) wl--;
        wl = Math.Max(wl, 1);
        int wu = wl + 2;
        double mIdeal = (12 * sigma * sigma - n * wl * wl - 4 * n * wl - 3 * n) / (-4.0 * wl - 4);
        int m = (int)Math.Round(mIdeal);
        var sizes = new int[n];
        for (int i = 0; i < n; i++) sizes[i] = i < m ? wl : wu;
        return sizes;
    }

    /// <summary>Gaussian-like blur that stays inside the region (edges are extended, not faded).</summary>
    public static PixelBuffer Blur(PixelBuffer source, double sigma)
    {
        var result = new PixelBuffer(source.Width, source.Height, (byte[])source.Data.Clone());
        if (source.Width == 0 || source.Height == 0 || sigma <= 0) return result;
        var temp = new byte[result.Data.Length];
        foreach (int size in BoxesForGauss(sigma))
        {
            int radius = (size - 1) / 2;
            if (radius <= 0) continue;
            BoxBlurHorizontal(result.Data, temp, source.Width, source.Height, radius);
            BoxBlurVertical(temp, result.Data, source.Width, source.Height, radius);
        }
        return result;
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int w, int h, int r)
    {
        double scale = 1.0 / (r + r + 1);
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            for (int c = 0; c < 4; c++)
            {
                double sum = 0;
                for (int i = -r; i <= r; i++) sum += src[(row + Math.Clamp(i, 0, w - 1)) * 4 + c];
                for (int x = 0; x < w; x++)
                {
                    dst[(row + x) * 4 + c] = (byte)Math.Clamp(Math.Round(sum * scale), 0, 255);
                    int add = Math.Min(x + r + 1, w - 1), remove = Math.Max(x - r, 0);
                    sum += src[(row + add) * 4 + c] - src[(row + remove) * 4 + c];
                }
            }
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int w, int h, int r)
    {
        double scale = 1.0 / (r + r + 1);
        for (int x = 0; x < w; x++)
        {
            for (int c = 0; c < 4; c++)
            {
                double sum = 0;
                for (int i = -r; i <= r; i++) sum += src[(Math.Clamp(i, 0, h - 1) * w + x) * 4 + c];
                for (int y = 0; y < h; y++)
                {
                    dst[(y * w + x) * 4 + c] = (byte)Math.Clamp(Math.Round(sum * scale), 0, 255);
                    int add = Math.Min(y + r + 1, h - 1), remove = Math.Max(y - r, 0);
                    sum += src[(add * w + x) * 4 + c] - src[(remove * w + x) * 4 + c];
                }
            }
        }
    }

    /// <summary>
    /// Multiplies <paramref name="color"/> into <paramref name="target"/> like a real highlighter:
    /// light backgrounds take the tint, dark text stays dark. <paramref name="coverage"/> is one
    /// byte per pixel of a <paramref name="maskWidth"/>-wide mask placed at (<paramref name="x0"/>, <paramref name="y0"/>);
    /// a whole mark is one mask, so overlapping parts of the same stroke don't get darker.
    /// </summary>
    public static void MultiplyBlend(PixelBuffer target, int x0, int y0, byte[] coverage, int maskWidth, int maskHeight, Rgba color)
    {
        double alpha = Math.Min(color.Alpha, 0.9);
        double fr = color.R / 255.0, fg = color.G / 255.0, fb = color.B / 255.0;
        var data = target.Data;
        for (int my = 0; my < maskHeight; my++)
        {
            int y = y0 + my;
            if (y < 0 || y >= target.Height) continue;
            for (int mx = 0; mx < maskWidth; mx++)
            {
                int x = x0 + mx;
                if (x < 0 || x >= target.Width) continue;
                byte cov = coverage[my * maskWidth + mx];
                if (cov == 0) continue;
                double f = cov / 255.0 * alpha;
                int o = (y * target.Width + x) * 4;
                data[o] = (byte)Math.Round(data[o] * (1 - f + f * fb));
                data[o + 1] = (byte)Math.Round(data[o + 1] * (1 - f + f * fg));
                data[o + 2] = (byte)Math.Round(data[o + 2] * (1 - f + f * fr));
            }
        }
    }
}
