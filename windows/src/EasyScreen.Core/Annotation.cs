using System.Collections;

namespace EasyScreen.Core;

public enum EditorTool
{
    Select,
    Rectangle,
    Ellipse,
    Arrow,
    Highlighter,
    Text,
    Step,
    Obfuscate,
    EditText,
}

public enum HighlighterMode
{
    Pen,
    Box,
}

public enum ObfuscationStyle
{
    Pixelate,
    Blur,
    Redact,
}

public static class EditorTools
{
    public static IReadOnlyList<EditorTool> All { get; } = Enum.GetValues<EditorTool>();

    public static string Title(this EditorTool tool) => tool switch
    {
        EditorTool.Select => "Select",
        EditorTool.Rectangle => "Rectangle",
        EditorTool.Ellipse => "Circle",
        EditorTool.Arrow => "Arrow",
        EditorTool.Highlighter => "Highlighter",
        EditorTool.Text => "Text",
        EditorTool.Step => "Number",
        EditorTool.Obfuscate => "Obfuscate",
        EditorTool.EditText => "Edit Text",
        _ => tool.ToString(),
    };

    /// <summary>Single-key shortcut, lowercase.</summary>
    public static char Shortcut(this EditorTool tool) => tool switch
    {
        EditorTool.Select => 'v',
        EditorTool.Rectangle => 'r',
        EditorTool.Ellipse => 'o',
        EditorTool.Arrow => 'a',
        EditorTool.Highlighter => 'h',
        EditorTool.Text => 't',
        EditorTool.Step => 'n',
        EditorTool.Obfuscate => 'b',
        EditorTool.EditText => 'e',
        _ => '\0',
    };

    public static EditorTool? ForShortcut(char c)
    {
        c = char.ToLowerInvariant(c);
        foreach (var tool in All)
            if (tool.Shortcut() == c) return tool;
        return null;
    }

    public static string Title(this ObfuscationStyle style) => style switch
    {
        ObfuscationStyle.Pixelate => "Pixelate",
        ObfuscationStyle.Blur => "Blur",
        ObfuscationStyle.Redact => "Solid",
        _ => style.ToString(),
    };

    public static string Title(this HighlighterMode mode) => mode == HighlighterMode.Pen ? "Pen" : "Box";
}

/// <summary>An immutable list of points with value equality (so undo snapshots compare by content).</summary>
public sealed class PointList : IReadOnlyList<PointD>, IEquatable<PointList>
{
    private readonly PointD[] _points;

    public PointList(IEnumerable<PointD> points) => _points = points.ToArray();

    public static readonly PointList Empty = new([]);

    public PointD this[int index] => _points[index];
    public int Count => _points.Length;
    public IEnumerator<PointD> GetEnumerator() => ((IEnumerable<PointD>)_points).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _points.GetEnumerator();

    public PointList Append(PointD p) => new(_points.Append(p));

    public bool Equals(PointList? other) => other is not null && _points.AsSpan().SequenceEqual(other._points);
    public override bool Equals(object? obj) => obj is PointList other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var p in _points) hash.Add(p);
        return hash.ToHashCode();
    }
}

/// <summary>Text set on the screenshot. <see cref="Origin"/> is the top-left of the box including padding.</summary>
public sealed record TextBoxModel(
    PointD Origin,
    string Text,
    double FontSize,
    bool HasBackground,
    Rgba BackgroundColor,
    bool IsBold = true,
    bool IsItalic = false,
    string FontName = AnnotationFonts.System,
    // Set when this text replaces text that is already in the screenshot: that region is
    // covered with BackgroundColor and the new text drawn on top. Moving the text leaves
    // the cover where it is.
    RectD? Replacing = null);

/// <summary>A numbered badge ("1", "2", …). The annotation's colour is the fill.</summary>
public sealed record StepMarker(PointD Center, int Number, double Size, string FontName = AnnotationFonts.System)
{
    public const double MinSize = 16;
    public const double MaxSize = 120;
    public const double DefaultSize = 32;
}

/// <summary>A region of the screenshot to hide; computed from the original pixels.</summary>
public sealed record Obfuscation(RectD Rect, ObfuscationStyle Style, double Strength)
{
    public const double MinStrength = 4;
    public const double MaxStrength = 40;
    public const double DefaultStrength = 12;
}

/// <summary>What an annotation draws. One subtype per kind.</summary>
public abstract record Shape;

public sealed record RectangleShape(RectD Rect) : Shape;

public sealed record EllipseShape(RectD Rect) : Shape;

public sealed record ArrowShape(PointD From, PointD To) : Shape;

public sealed record TextShape(TextBoxModel Box) : Shape;

public sealed record ObfuscateShape(Obfuscation Obfuscation) : Shape;

/// <summary>Freehand highlighter stroke; the annotation's line width is the marker width.</summary>
public sealed record HighlightPenShape(PointList Points) : Shape;

/// <summary>Highlighter "Box" mode: a filled block tinted with a multiply blend.</summary>
public sealed record HighlightBoxShape(RectD Rect) : Shape;

public sealed record StepShape(StepMarker Marker) : Shape;

/// <summary>A single mark drawn on top of the screenshot. Geometry is in image points (pixels ÷ scale), top-left origin.</summary>
public sealed record Annotation(Guid Id, Shape Shape, Rgba Color, double LineWidth)
{
    public static Annotation Create(Shape shape, Rgba color, double lineWidth) => new(Guid.NewGuid(), shape, color, lineWidth);

    public bool IsText => Shape is TextShape;
    public bool IsStep => Shape is StepShape;
    public bool IsHighlight => Shape is HighlightPenShape or HighlightBoxShape;
    public bool IsObfuscation => Shape is ObfuscateShape;

    public TextBoxModel? TextBox => (Shape as TextShape)?.Box;
    public StepMarker? Step => (Shape as StepShape)?.Marker;

    /// <summary>Lowercase noun for UI labels ("rectangle", "text", …).</summary>
    public string KindName => Shape switch
    {
        RectangleShape => "rectangle",
        EllipseShape => "circle",
        ArrowShape => "arrow",
        TextShape t when t.Box.Replacing is not null => "text edit",
        TextShape => "text",
        ObfuscateShape => "obfuscation",
        HighlightPenShape => "highlight",
        HighlightBoxShape => "highlight box",
        StepShape => "number",
        _ => "item",
    };
}
