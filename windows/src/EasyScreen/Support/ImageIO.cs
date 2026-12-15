using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace EasyScreen.Support;

/// <summary>A captured or opened image: 32-bit pixels plus the display scale (DPI ÷ 96) it came from.</summary>
internal sealed class CapturedImage : IDisposable
{
    public CapturedImage(Bitmap bitmap, double scale, DateTime date)
    {
        Bitmap = bitmap;
        Scale = scale > 0 ? scale : 1;
        Date = date;
    }

    public Bitmap Bitmap { get; }
    public double Scale { get; }
    public DateTime Date { get; }
    public int Width => Bitmap.Width;
    public int Height => Bitmap.Height;

    public CapturedImage Clone() => new(ImageIO.CloneArgb(Bitmap), Scale, Date);

    public void Dispose() => Bitmap.Dispose();

    /// <summary>Loads an image file (without keeping it locked). Scale comes from the file's DPI.</summary>
    public static CapturedImage? Load(string path)
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using var image = Image.FromStream(stream);
            double dpi = image.HorizontalResolution;
            double scale = dpi >= 120 ? Math.Round(dpi / 96 * 4) / 4 : 1;
            return new CapturedImage(ImageIO.CloneArgb(image), scale, File.GetLastWriteTime(path));
        }
        catch (Exception e) when (e is ArgumentException or IOException or OutOfMemoryException or UnauthorizedAccessException or ExternalException)
        {
            return null;
        }
    }
}

/// <summary>Encoding, conversion and file output for captured / edited images.</summary>
internal static class ImageIO
{
    /// <summary>An independent Format32bppArgb copy.</summary>
    public static Bitmap CloneArgb(Image image)
    {
        var copy = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);
        copy.SetResolution(96, 96);
        using var g = Graphics.FromImage(copy);
        g.CompositingMode = CompositingMode.SourceCopy;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(image, new Rectangle(0, 0, image.Width, image.Height), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        return copy;
    }

    public static PixelBuffer ToPixelBuffer(Bitmap bitmap)
    {
        var buffer = new PixelBuffer(bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < bitmap.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, buffer.Data, y * buffer.Stride, buffer.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return buffer;
    }

    public static Bitmap ToBitmap(PixelBuffer buffer)
    {
        var bitmap = new Bitmap(Math.Max(1, buffer.Width), Math.Max(1, buffer.Height), PixelFormat.Format32bppArgb);
        if (buffer.Width == 0 || buffer.Height == 0) return bitmap;
        WritePixels(bitmap, buffer);
        return bitmap;
    }

    /// <summary>Copies <paramref name="buffer"/> into <paramref name="bitmap"/> (same size).</summary>
    public static void WritePixels(Bitmap bitmap, PixelBuffer buffer)
    {
        var data = bitmap.LockBits(new Rectangle(0, 0, buffer.Width, buffer.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < buffer.Height; y++)
                Marshal.Copy(buffer.Data, y * buffer.Stride, data.Scan0 + y * data.Stride, buffer.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>Encodes, tagging the right DPI (e.g. 144 on a 150% display) so the file opens at its on-screen size.</summary>
    public static byte[] Encode(Bitmap bitmap, double scale, ImageFormatKind format)
    {
        using var stream = new MemoryStream();
        float dpi = (float)(96 * scale);
        if (format == ImageFormatKind.Jpeg)
        {
            using var opaque = new Bitmap(bitmap.Width, bitmap.Height, PixelFormat.Format24bppRgb);
            opaque.SetResolution(dpi, dpi);
            using (var g = Graphics.FromImage(opaque))
            {
                g.Clear(Color.White);
                g.DrawImage(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height), 0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel);
            }
            SaveJpeg(opaque, stream, 92);
        }
        else
        {
            float oldX = bitmap.HorizontalResolution, oldY = bitmap.VerticalResolution;
            bitmap.SetResolution(dpi, dpi);
            try { bitmap.Save(stream, ImageFormat.Png); }
            finally { bitmap.SetResolution(oldX, oldY); }
        }
        return stream.ToArray();
    }

    public static byte[] EncodeJpeg(Bitmap bitmap, long quality)
    {
        using var stream = new MemoryStream();
        SaveJpeg(bitmap, stream, quality);
        return stream.ToArray();
    }

    private static void SaveJpeg(Image image, Stream stream, long quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        image.Save(stream, codec, parameters);
    }

    public static void Write(Bitmap bitmap, double scale, string path, ImageFormatKind format)
    {
        var data = Encode(bitmap, scale, format);
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Writes a new file into <paramref name="folder"/>, creating the folder if needed.</summary>
    public static string Save(Bitmap bitmap, double scale, string folder, string prefix, DateTime date, ImageFormatKind format)
    {
        Directory.CreateDirectory(folder);
        var path = FileNaming.UniquePath(folder, FileNaming.BaseFilename(prefix, date), format.Extension());
        Write(bitmap, scale, path, format);
        return path;
    }

    /// <summary>A copy no larger than <paramref name="maxPixels"/> on its long side, on white.</summary>
    public static Bitmap MakeThumbnail(Image image, int maxPixels = 640)
    {
        double scale = Math.Min(1, (double)maxPixels / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
        var thumb = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using var g = Graphics.FromImage(thumb);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
        return thumb;
    }

    /// <summary>Loads a bitmap without locking the file.</summary>
    public static Bitmap? LoadBitmap(string path)
    {
        try
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using var image = Image.FromStream(stream);
            return new Bitmap(image);
        }
        catch (Exception e) when (e is ArgumentException or IOException or OutOfMemoryException or UnauthorizedAccessException or ExternalException)
        {
            return null;
        }
    }
}

/// <summary>Puts images on the clipboard as PNG (keeps transparency, used by modern apps) and as a bitmap.</summary>
internal static class ClipboardOutput
{
    public static bool CopyImage(Bitmap bitmap, double scale)
    {
        var png = ImageIO.Encode(bitmap, scale, ImageFormatKind.Png);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var pngStream = new MemoryStream(png);
                var data = new DataObject();
                data.SetData("PNG", false, pngStream);
                data.SetImage(bitmap);
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (ExternalException)
            {
                // Another app holds the clipboard; try again shortly.
                Thread.Sleep(60);
            }
        }
        return false;
    }
}
