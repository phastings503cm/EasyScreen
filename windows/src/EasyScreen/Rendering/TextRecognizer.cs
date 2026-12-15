using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using EasyScreen.Support;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace EasyScreen.Rendering;

/// <summary>Finds the words in a screenshot (Windows.Media.Ocr) for the Edit Text tool.</summary>
internal static class TextRecognizer
{
    /// <summary>Lines of text in points (image pixels ÷ scale), top to bottom. Empty when OCR isn't available.</summary>
    public static async Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, double scale)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return [];

            // Small text recognises much better when enlarged; stay within the engine's limit.
            double upscale = scale < 1.75 ? 2 : 1;
            double maxDimension = OcrEngine.MaxImageDimension;
            upscale = Math.Min(upscale, maxDimension / Math.Max(image.Width, image.Height));
            int w = Math.Max(1, (int)(image.Width * upscale)), h = Math.Max(1, (int)(image.Height * upscale));

            byte[] pixels;
            using (var scaled = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(scaled))
                {
                    g.Clear(Color.White);
                    g.InterpolationMode = upscale > 1 ? InterpolationMode.HighQualityBicubic : InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(image, new Rectangle(0, 0, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel);
                }
                pixels = ImageIO.ToPixelBuffer(scaled).Data;
            }

            using var softwareBitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(softwareBitmap);
            double toPoints = 1 / (upscale * scale);

            var lines = new List<RecognizedLine>();
            foreach (var line in result.Lines)
            {
                var words = line.Words
                    .Select(word => (word.Text, Rect: new RectD(word.BoundingRect.X * toPoints, word.BoundingRect.Y * toPoints,
                                                                word.BoundingRect.Width * toPoints, word.BoundingRect.Height * toPoints)))
                    .Where(word => !string.IsNullOrWhiteSpace(word.Text))
                    .ToList();
                foreach (var segment in SplitColumns(words))
                    lines.Add(RecognizedLine.FromWords(segment));
            }
            return lines.OrderBy(l => l.Rect.MinY).ThenBy(l => l.Rect.MinX).ToList();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or TypeLoadException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>
    /// Windows OCR sometimes joins words from side-by-side columns into one line; a gap much
    /// wider than the text height starts a new line so a pick stays within one column.
    /// </summary>
    private static IEnumerable<List<(string Text, RectD Rect)>> SplitColumns(List<(string Text, RectD Rect)> words)
    {
        if (words.Count == 0) yield break;
        var current = new List<(string, RectD)> { words[0] };
        for (int i = 1; i < words.Count; i++)
        {
            double height = Math.Max(words[i - 1].Rect.Height, words[i].Rect.Height);
            double gap = words[i].Rect.MinX - words[i - 1].Rect.MaxX;
            if (gap > height * 2.2)
            {
                yield return current;
                current = [];
            }
            current.Add(words[i]);
        }
        yield return current;
    }

    /// <summary>
    /// Whether text in the screenshot looks bold: renders it both ways in the system font and
    /// compares how much "ink" each covers with the original (port of the Mac heuristic).
    /// </summary>
    public static bool LooksBold(string text, RectD rect, ColorSampler.Result original, double scale)
    {
        if (text.Length < 2 || original.InkRatio <= 0) return false;
        const double margin = 8;
        double? Ratio(bool bold)
        {
            double fontSize = TextEditFactory.EstimatedFontSize(text, rect, bold);
            int w = (int)Math.Ceiling((rect.Width + margin * 2) * scale), h = (int)Math.Ceiling((rect.Height + margin * 2) * scale);
            if (w <= 0 || h <= 0 || w > 8000 || h > 8000) return null;
            using var bitmap = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Theme.ToColor(original.Background));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.ScaleTransform((float)scale, (float)scale);
                double lineHeight = TextMetrics.Measurer.LineHeight(AnnotationFonts.System, fontSize, bold, false);
                double y = (rect.Height + margin * 2) / 2 - lineHeight / 2;
                using var path = FontResolver.TextPath(text, AnnotationFonts.System, fontSize, bold, false, margin, y);
                using var brush = new SolidBrush(Theme.ToColor(original.Text));
                g.FillPath(brush, path);
            }
            return ColorSampler.Sample(ImageIO.ToPixelBuffer(bitmap), scale, new RectD(margin, margin, rect.Width, rect.Height)).InkRatio;
        }
        if (Ratio(false) is not { } regular || Ratio(true) is not { } bold) return false;
        return Math.Abs(bold - original.InkRatio) < Math.Abs(regular - original.InkRatio);
    }
}
