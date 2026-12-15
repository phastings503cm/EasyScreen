namespace EasyScreen.Core;

/// <summary>Font names used by text annotations and number badges.</summary>
public static class AnnotationFonts
{
    /// <summary>The platform UI font (Segoe UI on Windows).</summary>
    public const string System = "System";
    public const string Rounded = "Rounded";
    public const string Serif = "Serif";
    public const string Monospaced = "Monospaced";

    public static IReadOnlyList<string> Presets { get; } = [System, Rounded, Serif, Monospaced];

    /// <summary>Common Windows fonts offered below the presets.</summary>
    public static IReadOnlyList<string> Curated { get; } =
    [
        "Segoe UI", "Arial", "Calibri", "Cambria", "Consolas", "Georgia", "Times New Roman", "Verdana",
        "Tahoma", "Trebuchet MS", "Comic Sans MS", "Impact",
    ];

    public static bool IsPreset(string name) => Presets.Contains(name);

    /// <summary>Short label for the font picker.</summary>
    public static string DisplayName(string name) => string.IsNullOrWhiteSpace(name) ? System : name;
}

/// <summary>Measures text for layout. The app plugs in a GDI+ measurer; tests use the approximate one.</summary>
public interface ITextMeasurer
{
    /// <summary>Size of a (possibly multi-line) string without padding.</summary>
    SizeD Measure(string text, string fontName, double fontSize, bool bold, bool italic);

    /// <summary>Height of one line.</summary>
    double LineHeight(string fontName, double fontSize, bool bold, bool italic);
}

/// <summary>Deterministic stand-in: every character is 0.55 em wide (0.6 bold), lines are 1.2 em.</summary>
public sealed class ApproximateTextMeasurer : ITextMeasurer
{
    public SizeD Measure(string text, string fontName, double fontSize, bool bold, bool italic)
    {
        var lines = text.Split('\n');
        double perChar = fontSize * (bold ? 0.6 : 0.55);
        double width = lines.Max(l => l.Length) * perChar;
        return new SizeD(width, lines.Length * LineHeight(fontName, fontSize, bold, italic));
    }

    public double LineHeight(string fontName, double fontSize, bool bold, bool italic) => fontSize * 1.2;
}

public static class TextMetrics
{
    /// <summary>The measurer used for text frames and badge widths.</summary>
    public static ITextMeasurer Measurer { get; set; } = new ApproximateTextMeasurer();
}
