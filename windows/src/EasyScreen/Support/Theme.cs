using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace EasyScreen.Support;

/// <summary>Colours, fonts and drawing helpers shared by the custom-drawn UI.</summary>
internal static class Theme
{
    public static readonly Color WindowBackground = Color.FromArgb(243, 243, 243);
    public static readonly Color BarBackground = Color.FromArgb(250, 250, 250);
    public static readonly Color Border = Color.FromArgb(222, 222, 222);
    public static readonly Color Text = Color.FromArgb(26, 26, 26);
    public static readonly Color SecondaryText = Color.FromArgb(100, 100, 100);
    public static readonly Color DisabledText = Color.FromArgb(170, 170, 170);
    public static readonly Color UnderPage = Color.FromArgb(228, 228, 230);
    public static readonly Color Hover = Color.FromArgb(18, 0, 0, 0);
    public static readonly Color Pressed = Color.FromArgb(34, 0, 0, 0);
    public static readonly Color GroupFill = Color.FromArgb(14, 0, 0, 0);
    public static readonly Color Danger = Color.FromArgb(196, 43, 28);

    private static Color? _accent;

    /// <summary>The user's Windows accent colour (falls back to the Windows 11 default blue).</summary>
    public static Color Accent => _accent ??= ReadAccent();

    private static Color ReadAccent()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr)
            {
                var c = Color.FromArgb(255, abgr & 0xFF, (abgr >> 8) & 0xFF, (abgr >> 16) & 0xFF);
                // Very light accents don't work as button fills with white text.
                if (c.GetBrightness() < 0.75f) return c;
            }
        }
        catch (Exception) { }
        return Color.FromArgb(0, 103, 192);
    }

    private static readonly Dictionary<(float, FontStyle, string), Font> Fonts = new();

    /// <summary>A UI font sized in device pixels (callers scale by DPI).</summary>
    public static Font UiFont(float pixels, FontStyle style = FontStyle.Regular, string family = "Segoe UI")
    {
        var key = (MathF.Round(pixels * 2) / 2, style, family);
        lock (Fonts)
        {
            if (!Fonts.TryGetValue(key, out var font))
            {
                try { font = new Font(family, key.Item1, style, GraphicsUnit.Pixel); }
                catch (ArgumentException) { font = new Font(FontFamily.GenericSansSerif, key.Item1, style, GraphicsUnit.Pixel); }
                Fonts[key] = font;
            }
            return font;
        }
    }

    public static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void FillRounded(Graphics g, Color color, RectangleF r, float radius)
    {
        using var path = RoundedRect(r, radius);
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    public static void StrokeRounded(Graphics g, Color color, float width, RectangleF r, float radius)
    {
        using var path = RoundedRect(r, radius);
        using var pen = new Pen(color, width);
        g.DrawPath(pen, path);
    }

    public static void HighQuality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    }

    public static Color ToColor(Rgba c) => Color.FromArgb(c.A, c.R, c.G, c.B);

    public static Rgba ToRgba(Color c) => new(c.R, c.G, c.B, c.A);

    /// <summary>Draws single-line text vertically centred in <paramref name="bounds"/>.</summary>
    public static void DrawText(Graphics g, string text, Font font, Color color, Rectangle bounds,
                                TextFormatFlags align = TextFormatFlags.Left)
    {
        // GDI text ignores the Graphics transform / clip unless asked to keep them (scrolling views translate).
        TextRenderer.DrawText(g, text, font, bounds, color,
                              align | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                              TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding |
                              TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping);
    }

    public static int MeasureText(string text, Font font) =>
        TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
}
