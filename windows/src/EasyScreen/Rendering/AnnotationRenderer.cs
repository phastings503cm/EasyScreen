using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using EasyScreen.Support;

namespace EasyScreen.Rendering;

/// <summary>
/// Draws annotations onto a screenshot at its full pixel resolution (annotation geometry is in
/// points; one point is <see cref="Scale"/> pixels). Obfuscations read the untouched original
/// pixels; highlights multiply each pixel by the marker colour so dark text stays readable.
/// </summary>
internal sealed class AnnotationRenderer : IDisposable
{
    private PixelBuffer? _originalPixels;

    public AnnotationRenderer(Bitmap original, double scale)
    {
        Original = original;
        Scale = scale;
    }

    public Bitmap Original { get; }
    public double Scale { get; }
    public int Width => Original.Width;
    public int Height => Original.Height;

    public PixelBuffer OriginalPixels => _originalPixels ??= ImageIO.ToPixelBuffer(Original);

    public void Dispose()
    {
        // The original belongs to the caller.
    }

    /// <summary>A new bitmap: the original with every annotation drawn on it.</summary>
    public Bitmap Render(IReadOnlyList<Annotation> annotations, Guid? editingTextId = null)
    {
        var target = ImageIO.CloneArgb(Original);
        Draw(target, annotations, 0, editingTextId);
        return target;
    }

    /// <summary>Draws <paramref name="annotations"/>[<paramref name="start"/>..] onto <paramref name="target"/>.</summary>
    /// <param name="editingTextId">A text box being typed into: only its background is drawn (the live text box shows the text).</param>
    public void Draw(Bitmap target, IReadOnlyList<Annotation> annotations, int start, Guid? editingTextId = null)
    {
        Graphics? g = null;
        try
        {
            for (int i = start; i < annotations.Count; i++)
            {
                var a = annotations[i];
                switch (a.Shape)
                {
                    case ObfuscateShape o:
                        g?.Dispose();
                        g = null;
                        DrawObfuscation(target, o.Obfuscation, a.Color);
                        break;
                    case HighlightPenShape or HighlightBoxShape:
                        g?.Dispose();
                        g = null;
                        DrawHighlight(target, a);
                        break;
                    default:
                        g ??= CreateGraphics(target);
                        DrawVector(g, a, a.Id == editingTextId);
                        break;
                }
            }
        }
        finally
        {
            g?.Dispose();
        }
    }

    private Graphics CreateGraphics(Bitmap target)
    {
        var g = Graphics.FromImage(target);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.ScaleTransform((float)Scale, (float)Scale);
        return g;
    }

    // MARK: Vector annotations

    private static void DrawVector(Graphics g, Annotation a, bool editing)
    {
        switch (a.Shape)
        {
            case RectangleShape r:
            {
                using var path = new GraphicsPath();
                path.AddRectangle(ToRectF(r.Rect.Standardized));
                StrokeWithShadow(g, path, a.Color, a.LineWidth);
                break;
            }
            case EllipseShape e:
            {
                using var path = new GraphicsPath();
                path.AddEllipse(ToRectF(e.Rect.Standardized));
                StrokeWithShadow(g, path, a.Color, a.LineWidth);
                break;
            }
            case ArrowShape arrow:
                DrawArrow(g, arrow.From, arrow.To, a.Color, a.LineWidth);
                break;
            case TextShape t:
                DrawText(g, t.Box, a.Color, editing);
                break;
            case StepShape s:
                DrawStep(g, s.Marker, a.Color);
                break;
        }
    }

    /// <summary>A soft drop shadow (a few widening translucent passes) under a stroked path.</summary>
    private static void StrokeWithShadow(Graphics g, GraphicsPath path, Rgba color, double lineWidth)
    {
        float w = (float)Math.Max(lineWidth, 0.5);
        var state = g.Save();
        g.TranslateTransform(0, 1.2f);
        foreach (var (extra, alpha) in new[] { (3.5f, 14), (2f, 22), (0.6f, 34) })
        {
            using var shadow = new Pen(Color.FromArgb(alpha, 0, 0, 0), w + extra) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawPath(shadow, path);
        }
        g.Restore(state);
        using var pen = new Pen(Theme.ToColor(color), w) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawPath(pen, path);
    }

    private static void FillWithShadow(Graphics g, GraphicsPath path, Color fill, float shadowRadius = 2.5f)
    {
        var state = g.Save();
        g.TranslateTransform(0, 1.2f);
        foreach (var (extra, alpha) in new[] { (shadowRadius * 2, 12), (shadowRadius, 22), (0f, 30) })
        {
            using var brush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0));
            g.FillPath(brush, path);
            if (extra > 0)
            {
                using var pen = new Pen(Color.FromArgb(alpha, 0, 0, 0), extra) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
            }
        }
        g.Restore(state);
        using var fillBrush = new SolidBrush(fill);
        g.FillPath(fillBrush, path);
    }

    private static void DrawArrow(Graphics g, PointD from, PointD to, Rgba color, double lineWidth)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 0.5) return;
        double ux = dx / length, uy = dy / length;
        double head = Math.Min(AnnotationGeometry.ArrowHeadLength(lineWidth), length * 0.9);
        double halfWidth = head * 0.55;
        var tip = new PointF((float)to.X, (float)to.Y);
        var baseCenter = new PointD(to.X - ux * head, to.Y - uy * head);
        var left = new PointF((float)(baseCenter.X - uy * halfWidth), (float)(baseCenter.Y + ux * halfWidth));
        var right = new PointF((float)(baseCenter.X + uy * halfWidth), (float)(baseCenter.Y - ux * halfWidth));
        var shaftEnd = new PointF((float)(to.X - ux * head * 0.8), (float)(to.Y - uy * head * 0.8));

        using var shaft = new GraphicsPath();
        shaft.AddLine(new PointF((float)from.X, (float)from.Y), shaftEnd);
        using var headPath = new GraphicsPath();
        headPath.AddPolygon([tip, left, right]);

        // Shadow for both parts first so the head's shadow doesn't darken the shaft.
        var state = g.Save();
        g.TranslateTransform(0, 1.2f);
        foreach (var (extra, alpha) in new[] { (3.5f, 14), (2f, 22), (0.6f, 34) })
        {
            using var pen = new Pen(Color.FromArgb(alpha, 0, 0, 0), (float)lineWidth + extra) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(pen, shaft);
            g.DrawPath(pen, headPath);
        }
        g.Restore(state);

        var c = Theme.ToColor(color);
        using (var pen = new Pen(c, (float)lineWidth) { StartCap = LineCap.Round, EndCap = LineCap.Flat })
            g.DrawPath(pen, shaft);
        using (var brush = new SolidBrush(c))
            g.FillPath(brush, headPath);
        using (var joinPen = new Pen(c, (float)Math.Max(1, lineWidth * 0.35)) { LineJoin = LineJoin.Round })
            g.DrawPath(joinPen, headPath);
    }

    private static void DrawText(Graphics g, TextBoxModel box, Rgba color, bool editing)
    {
        var frame = AnnotationGeometry.TextFrame(box);
        var background = Theme.ToColor(box.BackgroundColor);
        if (box.Replacing is not null)
        {
            // Covers the original words so the replacement can be drawn on top; no shadow, so it blends in.
            using var brush = new SolidBrush(background);
            if (AnnotationGeometry.ReplacementCover(box) is { } cover) g.FillRectangle(brush, ToRectF(cover));
            g.FillRectangle(brush, ToRectF(frame));
        }
        else if (box.HasBackground)
        {
            using var path = Theme.RoundedRect(ToRectF(frame), (float)AnnotationGeometry.CornerRadius(box.FontSize));
            FillWithShadow(g, path, background);
        }
        if (editing || string.IsNullOrEmpty(box.Text)) return;

        var textRect = AnnotationGeometry.TextRect(box);
        using var textPath = FontResolver.TextPath(box.Text, box.FontName, box.FontSize, box.IsBold, box.IsItalic, textRect.X, textRect.Y);
        if (!box.HasBackground)
        {
            using var outline = new Pen(Theme.ToColor(TextStyle.OutlineColor(color)), (float)(box.FontSize * 0.16)) { LineJoin = LineJoin.Round };
            var state = g.Save();
            g.TranslateTransform(0, (float)Math.Max(0.6, box.FontSize * 0.03));
            using (var shadow = new Pen(Color.FromArgb(40, 0, 0, 0), (float)(box.FontSize * 0.2)) { LineJoin = LineJoin.Round })
                g.DrawPath(shadow, textPath);
            g.Restore(state);
            g.DrawPath(outline, textPath);
        }
        using var fill = new SolidBrush(Theme.ToColor(color));
        g.FillPath(fill, textPath);
    }

    private static void DrawStep(Graphics g, StepMarker marker, Rgba color)
    {
        var frame = ToRectF(AnnotationGeometry.StepFrame(marker));
        using (var path = Theme.RoundedRect(frame, frame.Height / 2))
            FillWithShadow(g, path, Theme.ToColor(color), (float)(marker.Size * 0.06));
        float ring = (float)StepStyle.RingWidth(marker);
        using (var path = Theme.RoundedRect(RectangleF.Inflate(frame, -ring / 2, -ring / 2), (frame.Height - ring) / 2))
        using (var pen = new Pen(Theme.ToColor(StepStyle.RingColor(color)), ring))
            g.DrawPath(pen, path);

        var text = marker.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        double fontSize = AnnotationGeometry.StepFontSize(marker);
        using var textPath = FontResolver.TextPath(text, marker.FontName, fontSize, true, false, 0, 0);
        var bounds = textPath.GetBounds();
        if (bounds.Width <= 0) return;
        using var matrix = new Matrix();
        matrix.Translate(frame.X + frame.Width / 2 - (bounds.X + bounds.Width / 2), frame.Y + frame.Height / 2 - (bounds.Y + bounds.Height / 2));
        textPath.Transform(matrix);
        using var brush = new SolidBrush(Theme.ToColor(StepStyle.TextColor(color)));
        g.FillPath(brush, textPath);
    }

    // MARK: Pixel annotations

    private Rectangle PixelRect(RectD pointRect, int margin = 0)
    {
        var r = pointRect.Standardized.Scaled(Scale);
        var rect = Rectangle.FromLTRB((int)Math.Floor(r.MinX) - margin, (int)Math.Floor(r.MinY) - margin,
                                      (int)Math.Ceiling(r.MaxX) + margin, (int)Math.Ceiling(r.MaxY) + margin);
        rect.Intersect(new Rectangle(0, 0, Width, Height));
        return rect;
    }

    private void DrawObfuscation(Bitmap target, Obfuscation o, Rgba color)
    {
        var rect = PixelRect(o.Rect);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        PixelBuffer result;
        switch (o.Style)
        {
            case ObfuscationStyle.Pixelate:
            {
                int block = Math.Max(2, (int)Math.Round(o.Strength * Scale));
                result = ImageOps.Pixelate(OriginalPixels.Crop(rect.X, rect.Y, rect.Width, rect.Height), block);
                break;
            }
            case ObfuscationStyle.Blur:
            {
                double sigma = Math.Max(1, o.Strength * Scale * 0.6);
                // Blur a wider area so the edges get real neighbours, then keep the inside.
                var wide = PixelRect(o.Rect, (int)Math.Ceiling(sigma * 2));
                var blurred = ImageOps.Blur(OriginalPixels.Crop(wide.X, wide.Y, wide.Width, wide.Height), sigma);
                result = blurred.Crop(rect.X - wide.X, rect.Y - wide.Y, rect.Width, rect.Height);
                break;
            }
            default:
                result = PixelBuffer.Solid(rect.Width, rect.Height, new Rgba(24, 24, 26));
                break;
        }
        PixelRegion.Write(target, rect, result);
    }

    private void DrawHighlight(Bitmap target, Annotation a)
    {
        int margin = 2;
        var rect = PixelRect(AnnotationGeometry.Bounds(a), margin);
        if (rect.Width <= 0 || rect.Height <= 0) return;
        byte[] coverage;
        using (var mask = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(mask))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(-rect.X, -rect.Y);
                g.ScaleTransform((float)Scale, (float)Scale);
                using var path = HighlightPath(a, out bool stroke);
                if (stroke)
                {
                    using var pen = new Pen(Color.White, (float)a.LineWidth) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                    g.DrawPath(pen, path);
                }
                else
                {
                    g.FillPath(Brushes.White, path);
                }
            }
            coverage = PixelRegion.Alpha(mask);
        }
        var region = PixelRegion.Read(target, rect);
        ImageOps.MultiplyBlend(region, 0, 0, coverage, rect.Width, rect.Height, a.Color);
        PixelRegion.Write(target, rect, region);
    }

    private static GraphicsPath HighlightPath(Annotation a, out bool stroke)
    {
        var path = new GraphicsPath();
        switch (a.Shape)
        {
            case HighlightPenShape pen when pen.Points.Count > 0:
                stroke = true;
                if (pen.Points.Count == 1)
                {
                    // A click: a tiny segment that the round caps turn into a dot.
                    var p = ToPointF(pen.Points[0]);
                    path.AddLine(p, new PointF(p.X + 0.01f, p.Y));
                }
                else
                {
                    path.AddLines(pen.Points.Select(ToPointF).ToArray());
                }
                return path;
            case HighlightBoxShape box:
                stroke = false;
                path.AddRectangle(ToRectF(box.Rect.Standardized));
                return path;
            default:
                stroke = false;
                return path;
        }
    }

    public static RectangleF ToRectF(RectD r) => new((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height);

    public static PointF ToPointF(PointD p) => new((float)p.X, (float)p.Y);
}

/// <summary>Copies rectangles of 32-bit pixels between bitmaps and <see cref="PixelBuffer"/>s.</summary>
internal static class PixelRegion
{
    public static PixelBuffer Read(Bitmap bitmap, Rectangle rect)
    {
        var buffer = new PixelBuffer(rect.Width, rect.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < rect.Height; y++)
                Marshal.Copy(data.Scan0 + y * data.Stride, buffer.Data, y * buffer.Stride, buffer.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return buffer;
    }

    public static void Write(Bitmap bitmap, Rectangle rect, PixelBuffer buffer)
    {
        int width = Math.Min(rect.Width, buffer.Width), height = Math.Min(rect.Height, buffer.Height);
        if (width <= 0 || height <= 0) return;
        var data = bitmap.LockBits(new Rectangle(rect.X, rect.Y, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            for (int y = 0; y < height; y++)
                Marshal.Copy(buffer.Data, y * buffer.Stride, data.Scan0 + y * data.Stride, width * 4);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>The alpha channel of a 32-bit bitmap, row by row.</summary>
    public static byte[] Alpha(Bitmap bitmap)
    {
        var pixels = Read(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        var alpha = new byte[bitmap.Width * bitmap.Height];
        for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels.Data[i * 4 + 3];
        return alpha;
    }
}
