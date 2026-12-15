using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace EasyScreen.Rendering;

/// <summary>Maps annotation font names ("System", "Serif", "Georgia", …) to installed Windows fonts.</summary>
internal static class FontResolver
{
    private static readonly Dictionary<string, FontFamily> Families = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<string>? _installed;

    private static string[] Candidates(string name) => name switch
    {
        AnnotationFonts.System => ["Segoe UI", "Arial"],
        AnnotationFonts.Rounded => ["Arial Rounded MT Bold", "Nunito", "Varela Round", "Segoe UI Variable Display", "Segoe UI"],
        AnnotationFonts.Serif => ["Cambria", "Georgia", "Times New Roman"],
        AnnotationFonts.Monospaced => ["Cascadia Mono", "Consolas", "Courier New"],
        _ => [name, "Segoe UI", "Arial"],
    };

    public static FontFamily Family(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? AnnotationFonts.System : name;
        lock (Families)
        {
            if (Families.TryGetValue(name, out var cached)) return cached;
            FontFamily? family = null;
            foreach (var candidate in Candidates(name))
            {
                try
                {
                    family = new FontFamily(candidate);
                    break;
                }
                catch (ArgumentException)
                {
                    // Not installed; try the next one.
                }
            }
            family ??= FontFamily.GenericSansSerif;
            Families[name] = family;
            return family;
        }
    }

    /// <summary>The closest style the family has to bold / italic.</summary>
    public static FontStyle Style(FontFamily family, bool bold, bool italic)
    {
        var wanted = (bold ? FontStyle.Bold : FontStyle.Regular) | (italic ? FontStyle.Italic : FontStyle.Regular);
        foreach (var style in new[] { wanted, wanted & ~FontStyle.Italic, wanted & ~FontStyle.Bold, FontStyle.Regular, FontStyle.Bold, FontStyle.Italic })
            if (family.IsStyleAvailable(style)) return style;
        return FontStyle.Regular;
    }

    /// <summary>A font whose em size is <paramref name="size"/> world units.</summary>
    public static Font Create(string name, float size, bool bold, bool italic)
    {
        var family = Family(name);
        return new Font(family, Math.Max(size, 0.5f), Style(family, bold, italic), GraphicsUnit.Pixel);
    }

    public static double LineHeight(string name, double size, bool bold, bool italic)
    {
        var family = Family(name);
        var style = Style(family, bold, italic);
        return size * family.GetLineSpacing(style) / family.GetEmHeight(style);
    }

    /// <summary>Every installed font family, alphabetically.</summary>
    public static IReadOnlyList<string> InstalledFamilies()
    {
        if (_installed is null)
        {
            using var collection = new InstalledFontCollection();
            _installed = collection.Families.Select(f => f.Name).Where(n => !n.StartsWith('@')).Distinct().OrderBy(n => n).ToList();
        }
        return _installed;
    }

    public static bool IsInstalled(string family) => InstalledFamilies().Contains(family, StringComparer.OrdinalIgnoreCase);

    private static readonly StringFormat Typographic = CreateTypographic();

    private static StringFormat CreateTypographic()
    {
        var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoClip;
        return format;
    }

    public static StringFormat TypographicFormat => Typographic;

    /// <summary>Glyph outlines for (possibly multi-line) text with its layout box's top-left at (x, y).</summary>
    public static GraphicsPath TextPath(string text, string fontName, double fontSize, bool bold, bool italic, double x, double y)
    {
        var family = Family(fontName);
        var style = Style(family, bold, italic);
        double lineHeight = fontSize * family.GetLineSpacing(style) / family.GetEmHeight(style);
        var path = new GraphicsPath(FillMode.Winding);
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (line.Length == 0) continue;
            path.AddString(line, family, (int)style, (float)fontSize, new PointF((float)x, (float)(y + i * lineHeight)), Typographic);
        }
        return path;
    }
}

/// <summary>GDI+ text measurement for the Core layout code (text frames, badge widths).</summary>
internal sealed class GdiTextMeasurer : ITextMeasurer
{
    private readonly Bitmap _bitmap = new(1, 1);
    private readonly Graphics _graphics;
    private readonly Dictionary<(string, float, bool, bool), Font> _fonts = new();
    private readonly object _lock = new();

    public GdiTextMeasurer()
    {
        _graphics = Graphics.FromImage(_bitmap);
        _graphics.PageUnit = GraphicsUnit.Pixel;
        _graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
    }

    private Font FontFor(string name, double size, bool bold, bool italic)
    {
        var key = (name, (float)size, bold, italic);
        if (!_fonts.TryGetValue(key, out var font))
        {
            if (_fonts.Count > 256)
            {
                foreach (var f in _fonts.Values) f.Dispose();
                _fonts.Clear();
            }
            font = FontResolver.Create(name, (float)size, bold, italic);
            _fonts[key] = font;
        }
        return font;
    }

    public SizeD Measure(string text, string fontName, double fontSize, bool bold, bool italic)
    {
        lock (_lock)
        {
            var font = FontFor(fontName, fontSize, bold, italic);
            double lineHeight = FontResolver.LineHeight(fontName, fontSize, bold, italic);
            var lines = text.Split('\n');
            double width = 0;
            foreach (var raw in lines)
            {
                var line = raw.TrimEnd('\r');
                if (line.Length == 0) continue;
                width = Math.Max(width, _graphics.MeasureString(line, font, PointF.Empty, FontResolver.TypographicFormat).Width);
            }
            return new SizeD(width, lines.Length * lineHeight);
        }
    }

    public double LineHeight(string fontName, double fontSize, bool bold, bool italic)
    {
        lock (_lock) return FontResolver.LineHeight(fontName, fontSize, bold, italic);
    }
}
