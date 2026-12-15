namespace EasyScreen.Core;

public enum HandleKind
{
    Corner,
    ArrowStart,
    ArrowEnd,
}

/// <summary>A resize handle. <see cref="Corner"/>: 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right.</summary>
public readonly record struct ResizeHandle(HandleKind Kind, int Corner = 0)
{
    public static ResizeHandle CornerAt(int index) => new(HandleKind.Corner, index);
    public static readonly ResizeHandle Start = new(HandleKind.ArrowStart);
    public static readonly ResizeHandle End = new(HandleKind.ArrowEnd);
}

/// <summary>Layout, hit testing, moving and resizing of annotations (all in image points).</summary>
public static class AnnotationGeometry
{
    public const double MinFontSize = 6;
    public const double MaxFontSize = 400;

    public static SizeD TextPadding(double fontSize) => new(Math.Round(fontSize * 0.4), Math.Round(fontSize * 0.2));

    public static double CornerRadius(double fontSize) => Math.Round(fontSize * 0.3);

    public static double ArrowHeadLength(double lineWidth) => Math.Max(lineWidth * 3.6, 14);

    /// <summary>Size of the text itself (no padding). Empty strings still get one line so the caret has somewhere to live.</summary>
    public static SizeD TextSize(TextBoxModel box)
    {
        var m = TextMetrics.Measurer;
        if (box.Text.Length == 0)
            return new SizeD(box.FontSize * 0.5, Math.Ceiling(m.LineHeight(box.FontName, box.FontSize, box.IsBold, box.IsItalic)));
        var size = m.Measure(box.Text, box.FontName, box.FontSize, box.IsBold, box.IsItalic);
        return new SizeD(Math.Ceiling(size.Width), Math.Ceiling(size.Height));
    }

    public static RectD TextFrame(TextBoxModel box)
    {
        var size = TextSize(box);
        var pad = TextPadding(box.FontSize);
        return new RectD(box.Origin.X, box.Origin.Y, size.Width + pad.Width * 2, size.Height + pad.Height * 2);
    }

    /// <summary>The rectangle the text is laid out in (frame minus padding).</summary>
    public static RectD TextRect(TextBoxModel box)
    {
        var pad = TextPadding(box.FontSize);
        return TextFrame(box).Inset(pad.Width, pad.Height);
    }

    /// <summary>
    /// The area painted over the original pixels when text replaces existing text: the original
    /// region (with a little slack for antialiasing) plus wherever the new text lands.
    /// </summary>
    public static RectD? ReplacementCover(TextBoxModel box)
    {
        if (box.Replacing is not { } original) return null;
        return original.Inset(-2, -1.5).Union(TextRect(box));
    }

    public static double StepFontSize(StepMarker marker) => marker.Size * 0.55;

    /// <summary>A circle of the badge's size; numbers that don't fit widen it into a pill.</summary>
    public static RectD StepFrame(StepMarker marker)
    {
        var text = marker.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        double textWidth = TextMetrics.Measurer.Measure(text, marker.FontName, StepFontSize(marker), true, false).Width;
        double width = Math.Max(marker.Size, textWidth + marker.Size * 0.45);
        return new RectD(marker.Center.X - width / 2, marker.Center.Y - marker.Size / 2, width, marker.Size);
    }

    /// <summary>Bounding box used for selection outlines and hit testing.</summary>
    public static RectD Bounds(Annotation a)
    {
        double half = a.LineWidth / 2;
        switch (a.Shape)
        {
            case RectangleShape r: return r.Rect.Standardized.Inset(-half, -half);
            case EllipseShape e: return e.Rect.Standardized.Inset(-half, -half);
            case ArrowShape arrow:
                double head = ArrowHeadLength(a.LineWidth);
                return RectD.FromPoints(arrow.From, arrow.To).Inset(-head / 2, -head / 2);
            case TextShape t: return TextFrame(t.Box);
            case ObfuscateShape o: return o.Obfuscation.Rect.Standardized;
            case HighlightBoxShape hb: return hb.Rect.Standardized;
            case StepShape s: return StepFrame(s.Marker);
            case HighlightPenShape pen:
                if (pen.Points.Count == 0) return RectD.Empty;
                var bounds = new RectD(pen.Points[0].X, pen.Points[0].Y, 0, 0);
                foreach (var p in pen.Points) bounds = bounds.Union(new RectD(p.X, p.Y, 0, 0));
                return bounds.Inset(-half, -half);
            default: return RectD.Empty;
        }
    }

    public static Annotation Offset(Annotation a, double dx, double dy) => a with
    {
        Shape = a.Shape switch
        {
            RectangleShape r => new RectangleShape(r.Rect.Offset(dx, dy)),
            EllipseShape e => new EllipseShape(e.Rect.Offset(dx, dy)),
            ArrowShape arrow => new ArrowShape(arrow.From.Offset(dx, dy), arrow.To.Offset(dx, dy)),
            TextShape t => new TextShape(t.Box with { Origin = t.Box.Origin.Offset(dx, dy) }),
            ObfuscateShape o => new ObfuscateShape(o.Obfuscation with { Rect = o.Obfuscation.Rect.Offset(dx, dy) }),
            HighlightPenShape pen => new HighlightPenShape(new PointList(pen.Points.Select(p => p.Offset(dx, dy)))),
            HighlightBoxShape hb => new HighlightBoxShape(hb.Rect.Offset(dx, dy)),
            StepShape s => new StepShape(s.Marker with { Center = s.Marker.Center.Offset(dx, dy) }),
            var other => other,
        },
    };

    private static bool RectangleHit(RectD r, PointD p, double reach, bool includeInterior)
    {
        var outer = r.Inset(-reach, -reach);
        if (includeInterior) return outer.Contains(p);
        var inner = r.Inset(reach, reach);
        return outer.Contains(p) && (inner.Width <= 0 || inner.Height <= 0 || !inner.Contains(p));
    }

    /// <param name="tolerance">Grab distance in image points.</param>
    /// <param name="includeInterior">When true, clicking inside a rectangle / circle / box hits it.</param>
    public static bool HitTest(Annotation a, PointD p, double tolerance, bool includeInterior)
    {
        double reach = tolerance + a.LineWidth / 2;
        switch (a.Shape)
        {
            case RectangleShape r:
                return RectangleHit(r.Rect.Standardized, p, reach, includeInterior);
            case ObfuscateShape o:
                return RectangleHit(o.Obfuscation.Rect.Standardized, p, tolerance, includeInterior);
            case HighlightBoxShape hb:
                return RectangleHit(hb.Rect.Standardized, p, tolerance, includeInterior);
            case EllipseShape e:
            {
                var r = e.Rect.Standardized;
                double rx = Math.Max(r.Width / 2, 0.5), ry = Math.Max(r.Height / 2, 0.5);
                double nx = (p.X - r.MidX) / rx, ny = (p.Y - r.MidY) / ry;
                double d = Math.Sqrt(nx * nx + ny * ny);
                if (includeInterior && d <= 1) return true;
                return Math.Abs(d - 1) * Math.Min(rx, ry) <= reach;
            }
            case ArrowShape arrow:
                return Geo.DistanceToSegment(p, arrow.From, arrow.To) <= reach + 2;
            case HighlightPenShape pen:
                if (pen.Points.Count == 0) return false;
                if (pen.Points.Count == 1) return p.DistanceTo(pen.Points[0]) <= reach;
                for (int i = 0; i + 1 < pen.Points.Count; i++)
                    if (Geo.DistanceToSegment(p, pen.Points[i], pen.Points[i + 1]) <= reach) return true;
                return false;
            case TextShape t:
                return TextFrame(t.Box).Inset(-tolerance / 2, -tolerance / 2).Contains(p);
            case StepShape s:
                return StepFrame(s.Marker).Inset(-tolerance / 2, -tolerance / 2).Contains(p);
            default:
                return false;
        }
    }

    public static IReadOnlyList<(ResizeHandle Handle, PointD Point)> Handles(Annotation a)
    {
        static IReadOnlyList<(ResizeHandle, PointD)> CornersOf(RectD r) =>
            Geo.Corners(r).Select((p, i) => (ResizeHandle.CornerAt(i), p)).ToArray();

        return a.Shape switch
        {
            RectangleShape r => CornersOf(r.Rect),
            EllipseShape e => CornersOf(e.Rect),
            ObfuscateShape o => CornersOf(o.Obfuscation.Rect),
            HighlightBoxShape hb => CornersOf(hb.Rect),
            TextShape t => CornersOf(TextFrame(t.Box)),
            StepShape s => CornersOf(StepFrame(s.Marker)),
            ArrowShape arrow => [(ResizeHandle.Start, arrow.From), (ResizeHandle.End, arrow.To)],
            _ => [],
        };
    }

    /// <summary><paramref name="original"/> with <paramref name="handle"/> dragged to <paramref name="p"/>.</summary>
    public static Annotation Resize(Annotation original, ResizeHandle handle, PointD p, bool shift)
    {
        int corner = handle.Corner;
        switch (original.Shape, handle.Kind)
        {
            case (RectangleShape r, HandleKind.Corner):
                return original with { Shape = new RectangleShape(Geo.ResizeCorner(r.Rect, corner, p, shift)) };
            case (EllipseShape e, HandleKind.Corner):
                return original with { Shape = new EllipseShape(Geo.ResizeCorner(e.Rect, corner, p, shift)) };
            case (ObfuscateShape o, HandleKind.Corner):
                return original with
                {
                    Shape = new ObfuscateShape(o.Obfuscation with { Rect = Geo.ResizeCorner(o.Obfuscation.Rect, corner, p, shift) }),
                };
            case (HighlightBoxShape hb, HandleKind.Corner):
                return original with { Shape = new HighlightBoxShape(Geo.ResizeCorner(hb.Rect, corner, p, shift)) };
            case (ArrowShape arrow, HandleKind.ArrowStart):
                return original with { Shape = new ArrowShape(shift ? Geo.Snap45(arrow.To, p) : p, arrow.To) };
            case (ArrowShape arrow, HandleKind.ArrowEnd):
                return original with { Shape = new ArrowShape(arrow.From, shift ? Geo.Snap45(arrow.From, p) : p) };
            case (TextShape t, HandleKind.Corner):
                return original with { Shape = new TextShape(ScaleText(t.Box, corner, p)) };
            case (StepShape s, HandleKind.Corner):
                return original with { Shape = new StepShape(ResizeStep(s.Marker, p)) };
            default:
                return original;
        }
    }

    /// <summary>Dragging a text box corner scales its font; the opposite corner stays put.</summary>
    public static TextBoxModel ScaleText(TextBoxModel box, int corner, PointD p)
    {
        corner = Math.Clamp(corner, 0, 3);
        var frame = TextFrame(box);
        var corners = Geo.Corners(frame);
        var anchor = corners[3 - corner];
        var dragged = corners[corner];
        double vx = dragged.X - anchor.X, vy = dragged.Y - anchor.Y;
        double lengthSquared = vx * vx + vy * vy;
        if (lengthSquared <= 0) return box;
        double s = ((p.X - anchor.X) * vx + (p.Y - anchor.Y) * vy) / lengthSquared;
        s = Math.Clamp(s, 0.05, 50);
        double fontSize = Math.Clamp(Math.Round(box.FontSize * s * 2) / 2, MinFontSize, MaxFontSize);
        var resized = box with { FontSize = fontSize };
        var size = TextFrame(resized with { Origin = PointD.Zero });
        double x = corner is 1 or 3 ? anchor.X : anchor.X - size.Width;
        double y = corner is 2 or 3 ? anchor.Y : anchor.Y - size.Height;
        return resized with { Origin = new PointD(x, y) };
    }

    /// <summary>Dragging a badge corner resizes it around its centre.</summary>
    public static StepMarker ResizeStep(StepMarker marker, PointD p)
    {
        var frame = StepFrame(marker);
        double widthRatio = frame.Width > 0 ? marker.Size / frame.Width : 1;
        double half = Math.Max(Math.Abs(p.Y - marker.Center.Y), Math.Abs(p.X - marker.Center.X) * widthRatio);
        double size = Math.Clamp(Math.Round(half * 2), StepMarker.MinSize, StepMarker.MaxSize);
        return marker with { Size = size };
    }

    /// <summary>Marks too small to keep (an accidental click).</summary>
    public static bool IsDegenerate(Annotation a) => a.Shape switch
    {
        RectangleShape r => r.Rect.Standardized.Width < 3 && r.Rect.Standardized.Height < 3,
        EllipseShape e => e.Rect.Standardized.Width < 3 && e.Rect.Standardized.Height < 3,
        ArrowShape arrow => arrow.From.DistanceTo(arrow.To) < 4,
        TextShape t => t.Box.Text.Length == 0,
        ObfuscateShape o => o.Obfuscation.Rect.Standardized.Width < 4 || o.Obfuscation.Rect.Standardized.Height < 4,
        HighlightBoxShape hb => hb.Rect.Standardized.Width < 3 || hb.Rect.Standardized.Height < 3,
        HighlightPenShape pen => pen.Points.Count == 0 || pen.Points.All(p => p.DistanceTo(pen.Points[0]) < 2),
        StepShape => false,
        _ => false,
    };
}

/// <summary>Colour choices for number badges.</summary>
public static class StepStyle
{
    /// <summary>White on dark fills, near-black on light ones.</summary>
    public static Rgba TextColor(Rgba fill) => fill.PerceivedBrightness > 0.72 ? new Rgba(26, 26, 26) : Rgba.White;

    /// <summary>A thin contrasting ring around the badge.</summary>
    public static Rgba RingColor(Rgba fill) => fill.PerceivedBrightness > 0.72 ? new Rgba(30, 30, 30, 200) : new Rgba(255, 255, 255, 235);

    public static double RingWidth(StepMarker marker) => Math.Max(1.5, marker.Size * 0.07);
}

/// <summary>Colour choices for outlined (label-less) text.</summary>
public static class TextStyle
{
    public static Rgba OutlineColor(Rgba color) => color.PerceivedBrightness > 0.6 ? new Rgba(20, 20, 20, 230) : new Rgba(255, 255, 255, 242);
}
