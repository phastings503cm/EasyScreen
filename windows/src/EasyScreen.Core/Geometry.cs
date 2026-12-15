namespace EasyScreen.Core;

/// <summary>A point in image points (pixels ÷ scale), top-left origin.</summary>
public readonly record struct PointD(double X, double Y)
{
    public static readonly PointD Zero = new(0, 0);

    public PointD Offset(double dx, double dy) => new(X + dx, Y + dy);

    public double DistanceTo(PointD other) => Math.Sqrt((X - other.X) * (X - other.X) + (Y - other.Y) * (Y - other.Y));

    public override string ToString() => $"({X:0.##}, {Y:0.##})";
}

public readonly record struct SizeD(double Width, double Height)
{
    public static readonly SizeD Zero = new(0, 0);
}

/// <summary>An axis-aligned rectangle. May have a negative size until <see cref="Standardized"/>.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static readonly RectD Empty = new(0, 0, 0, 0);

    public RectD(PointD origin, SizeD size) : this(origin.X, origin.Y, size.Width, size.Height) { }

    public double MinX => Math.Min(X, X + Width);
    public double MaxX => Math.Max(X, X + Width);
    public double MinY => Math.Min(Y, Y + Height);
    public double MaxY => Math.Max(Y, Y + Height);
    public double MidX => (MinX + MaxX) / 2;
    public double MidY => (MinY + MaxY) / 2;
    public PointD Center => new(MidX, MidY);
    public PointD Origin => new(X, Y);
    public SizeD Size => new(Width, Height);

    /// <summary>True when the rectangle has no area.</summary>
    public bool IsEmpty => Width == 0 || Height == 0 || double.IsNaN(Width) || double.IsNaN(Height);

    /// <summary>The same rectangle with a non-negative width and height.</summary>
    public RectD Standardized => new(MinX, MinY, Math.Abs(Width), Math.Abs(Height));

    public RectD Inset(double dx, double dy)
    {
        var r = Standardized;
        return new RectD(r.X + dx, r.Y + dy, r.Width - dx * 2, r.Height - dy * 2);
    }

    public RectD Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    /// <summary>Contains, with the max edges inclusive for zero-size tolerance.</summary>
    public bool Contains(PointD p)
    {
        var r = Standardized;
        return r.Width >= 0 && r.Height >= 0 && p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;
    }

    public RectD Union(RectD other)
    {
        var a = Standardized;
        var b = other.Standardized;
        double minX = Math.Min(a.X, b.X), minY = Math.Min(a.Y, b.Y);
        double maxX = Math.Max(a.MaxX, b.MaxX), maxY = Math.Max(a.MaxY, b.MaxY);
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    /// <summary>The overlap of both rectangles, or null when they don't overlap.</summary>
    public RectD? Intersection(RectD other)
    {
        var a = Standardized;
        var b = other.Standardized;
        double minX = Math.Max(a.X, b.X), minY = Math.Max(a.Y, b.Y);
        double maxX = Math.Min(a.MaxX, b.MaxX), maxY = Math.Min(a.MaxY, b.MaxY);
        if (maxX < minX || maxY < minY) return null;
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    public bool IntersectsWith(RectD other)
    {
        var i = Intersection(other);
        return i is { } r && r.Width > 0 && r.Height > 0;
    }

    /// <summary>Smallest rectangle with integer edges that contains this one.</summary>
    public RectD Integral()
    {
        var r = Standardized;
        double minX = Math.Floor(r.X + 1e-9), minY = Math.Floor(r.Y + 1e-9);
        double maxX = Math.Ceiling(r.MaxX - 1e-9), maxY = Math.Ceiling(r.MaxY - 1e-9);
        return new RectD(minX, minY, maxX - minX, maxY - minY);
    }

    public RectD Scaled(double factor) => new(X * factor, Y * factor, Width * factor, Height * factor);

    public static RectD FromPoints(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    public override string ToString() => $"[{X:0.##}, {Y:0.##}, {Width:0.##} × {Height:0.##}]";
}

public static class Geo
{
    public static double DistanceToSegment(PointD p, PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double lengthSquared = dx * dx + dy * dy;
        if (lengthSquared <= 0) return p.DistanceTo(a);
        double t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0, 1);
        return p.DistanceTo(new PointD(a.X + t * dx, a.Y + t * dy));
    }

    /// <summary>The rectangle spanned by dragging from <paramref name="a"/> to <paramref name="b"/>.</summary>
    public static RectD RectFrom(PointD a, PointD b, bool square)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        if (square)
        {
            double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -side : side;
            dy = dy < 0 ? -side : side;
        }
        return new RectD(Math.Min(a.X, a.X + dx), Math.Min(a.Y, a.Y + dy), Math.Abs(dx), Math.Abs(dy));
    }

    /// <summary>Like <see cref="RectFrom"/>, optionally growing out from <paramref name="start"/> as the centre.</summary>
    public static RectD SelectionRect(PointD start, PointD end, bool square, bool fromCenter)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y;
        if (square)
        {
            double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -side : side;
            dy = dy < 0 ? -side : side;
        }
        if (fromCenter)
            return new RectD(start.X - Math.Abs(dx), start.Y - Math.Abs(dy), Math.Abs(dx) * 2, Math.Abs(dy) * 2);
        return new RectD(Math.Min(start.X, start.X + dx), Math.Min(start.Y, start.Y + dy), Math.Abs(dx), Math.Abs(dy));
    }

    /// <summary>Snaps the direction from <paramref name="a"/> to <paramref name="b"/> to the nearest 45°.</summary>
    public static PointD Snap45(PointD a, PointD b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length = Math.Sqrt(dx * dx + dy * dy);
        double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
        return new PointD(a.X + Math.Cos(angle) * length, a.Y + Math.Sin(angle) * length);
    }

    /// <summary>The four corners: 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right.</summary>
    public static PointD[] Corners(RectD raw)
    {
        var r = raw.Standardized;
        return
        [
            new PointD(r.MinX, r.MinY), new PointD(r.MaxX, r.MinY),
            new PointD(r.MinX, r.MaxY), new PointD(r.MaxX, r.MaxY),
        ];
    }

    /// <summary><paramref name="raw"/> with corner <paramref name="corner"/> dragged to <paramref name="p"/> (the opposite corner stays put).</summary>
    public static RectD ResizeCorner(RectD raw, int corner, PointD p, bool square)
    {
        var corners = Corners(raw);
        return RectFrom(corners[3 - Math.Clamp(corner, 0, 3)], p, square);
    }
}
