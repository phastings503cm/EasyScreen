namespace EasyScreen.Core;

/// <summary>A word found in the screenshot. Geometry is in image points, top-left origin.</summary>
/// <param name="Start">Character offset into the owning line's text.</param>
/// <param name="End">Character offset (exclusive).</param>
public sealed record RecognizedWord(RectD Rect, int Start, int End);

public sealed record RecognizedLine(string Text, RectD Rect, IReadOnlyList<RecognizedWord> Words)
{
    /// <summary>The text covered by words first…last (including the original spacing between them).</summary>
    public string TextFrom(int first, int last)
    {
        if (first < 0 || last < 0 || first >= Words.Count || last >= Words.Count) return "";
        int lower = Math.Min(Words[first].Start, Words[last].Start);
        int upper = Math.Min(Math.Max(Words[first].End, Words[last].End), Text.Length);
        return lower >= upper ? "" : Text[lower..upper];
    }

    public RectD RectFrom(int first, int last)
    {
        int lower = Math.Min(first, last), upper = Math.Max(first, last);
        if (lower < 0 || upper >= Words.Count) return RectD.Empty;
        var rect = Words[lower].Rect;
        for (int i = lower + 1; i <= upper; i++) rect = rect.Union(Words[i].Rect);
        return rect;
    }

    /// <summary>Builds a line from words in reading order, joined by single spaces.</summary>
    public static RecognizedLine FromWords(IReadOnlyList<(string Text, RectD Rect)> words)
    {
        var text = new System.Text.StringBuilder();
        var list = new List<RecognizedWord>();
        RectD? bounds = null;
        foreach (var (word, rect) in words)
        {
            if (word.Length == 0) continue;
            if (text.Length > 0) text.Append(' ');
            int start = text.Length;
            text.Append(word);
            list.Add(new RecognizedWord(rect, start, text.Length));
            bounds = bounds is { } b ? b.Union(rect) : rect;
        }
        return new RecognizedLine(text.ToString(), bounds ?? RectD.Empty, list);
    }
}

/// <summary>A word in <see cref="EditorState.RecognizedLines"/>: (line index, word index).</summary>
public readonly record struct WordRef(int Line, int Word);

/// <summary>Estimates the colours of a piece of text and the surface behind it.</summary>
public static class ColorSampler
{
    public readonly record struct Result(Rgba Background, Rgba Text, double InkRatio = 0);

    /// <param name="rect">The text's rectangle in image points.</param>
    public static Result Sample(PixelBuffer image, double scale, RectD rect)
    {
        var fallback = new Result(Rgba.White, Rgba.Black);
        var imageBounds = new RectD(0, 0, image.Width, image.Height);
        if (rect.Scaled(scale).Integral().Intersection(imageBounds) is not { } inner || inner.Width < 1 || inner.Height < 1)
            return fallback;

        const double margin = 4;
        var outer = inner.Inset(-margin, -margin).Intersection(imageBounds)!.Value;
        int ox = (int)outer.X, oy = (int)outer.Y, w = (int)outer.Width, h = (int)outer.Height;
        int ix0 = (int)(inner.X - outer.X), iy0 = (int)(inner.Y - outer.Y);
        int ix1 = Math.Min(w, ix0 + (int)inner.Width), iy1 = Math.Min(h, iy0 + (int)inner.Height);

        // Background: the most common colour just around the text.
        var buckets = new Dictionary<int, (int Count, long R, long G, long B)>();
        (int Count, long R, long G, long B) all = (0, 0, 0, 0);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = image.GetRgb(ox + x, oy + y);
                all = (all.Count + 1, all.R + r, all.G + g, all.B + b);
                if (x >= ix0 && x < ix1 && y >= iy0 && y < iy1) continue;
                int key = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3);
                buckets.TryGetValue(key, out var bucket);
                buckets[key] = (bucket.Count + 1, bucket.R + r, bucket.G + g, bucket.B + b);
            }
        }
        var dominant = buckets.Count > 0 ? buckets.Values.MaxBy(v => v.Count) : all;
        if (dominant.Count == 0) return fallback;
        int bgR = (int)(dominant.R / dominant.Count), bgG = (int)(dominant.G / dominant.Count), bgB = (int)(dominant.B / dominant.Count);
        var background = new Rgba((byte)bgR, (byte)bgG, (byte)bgB);

        int Distance(int r, int g, int b) => (r - bgR) * (r - bgR) + (g - bgG) * (g - bgG) + (b - bgB) * (b - bgB);

        // Text: average of the pixels furthest from the background.
        int maxDistance = 0;
        for (int y = iy0; y < iy1; y++)
            for (int x = ix0; x < ix1; x++)
            {
                var (r, g, b) = image.GetRgb(ox + x, oy + y);
                maxDistance = Math.Max(maxDistance, Distance(r, g, b));
            }

        // Nothing distinguishable from the background: pick a readable colour.
        if (maxDistance <= 40 * 40)
            return new Result(background, background.PerceivedBrightness > 0.5 ? Rgba.Black : Rgba.White);

        long sr = 0, sg = 0, sb = 0;
        int count = 0, ink = 0;
        for (int y = iy0; y < iy1; y++)
            for (int x = ix0; x < ix1; x++)
            {
                var (r, g, b) = image.GetRgb(ox + x, oy + y);
                int d = Distance(r, g, b);
                if (d * 10 >= maxDistance * 6)
                {
                    sr += r; sg += g; sb += b; count++;
                }
                if (d * 4 >= maxDistance) ink++;
            }
        int area = Math.Max(1, (ix1 - ix0) * (iy1 - iy0));
        count = Math.Max(count, 1);
        var text = new Rgba((byte)(sr / count), (byte)(sg / count), (byte)(sb / count));
        return new Result(background, text, (double)ink / area);
    }
}

public static class TextEditFactory
{
    /// <summary>A font size that makes <paramref name="text"/> (in the system font) about as wide as <paramref name="rect"/>.</summary>
    public static double EstimatedFontSize(string text, RectD rect, bool bold = false)
    {
        double heightBased = rect.Height * 0.9;
        const double reference = 20;
        double width = TextMetrics.Measurer.Measure(text, AnnotationFonts.System, reference, bold, false).Width;
        if (text.Length < 2 || width <= 0) return Math.Max(heightBased, 8);
        double widthBased = reference * rect.Width / width;
        return Math.Round(Math.Clamp(widthBased, rect.Height * 0.5, rect.Height * 1.6));
    }

    /// <summary>
    /// Builds a "replace this text" annotation: the original is covered with the sampled
    /// background and the (initially identical) text is drawn on top.
    /// </summary>
    /// <param name="looksBold">Optional weight detector (the app renders both weights and compares ink).</param>
    public static Annotation MakeTextEdit(string text, RectD rect, PixelBuffer image, double scale,
                                          Func<string, RectD, ColorSampler.Result, bool>? looksBold = null)
    {
        var colors = ColorSampler.Sample(image, scale, rect);
        bool bold = looksBold?.Invoke(text, rect, colors) ?? false;
        var box = new TextBoxModel(PointD.Zero, text, EstimatedFontSize(text, rect, bold), true, colors.Background,
                                   bold, false, AnnotationFonts.System, rect);
        var frame = AnnotationGeometry.TextFrame(box);
        var pad = AnnotationGeometry.TextPadding(box.FontSize);
        box = box with { Origin = new PointD(rect.MinX - pad.Width, rect.MidY - frame.Height / 2) };
        return Annotation.Create(new TextShape(box), colors.Text, 0);
    }
}
