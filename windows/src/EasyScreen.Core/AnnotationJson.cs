using System.Globalization;
using System.Text;
using System.Text.Json;

namespace EasyScreen.Core;

/// <summary>
/// Annotations are stored as JSON next to each library screenshot so edits stay editable. The
/// schema follows the Mac app (rects as [[x, y], [w, h]], points as [x, y], colours as "#RRGGBBAA").
/// </summary>
public static class AnnotationJson
{
    public static string Serialize(IEnumerable<Annotation> annotations)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            w.WriteStartArray();
            foreach (var a in annotations) Write(w, a);
            w.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Reads annotations, skipping entries it doesn't understand.</summary>
    public static List<Annotation> Deserialize(string json)
    {
        var result = new List<Annotation>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
        foreach (var element in doc.RootElement.EnumerateArray())
        {
            try
            {
                if (Read(element) is { } a) result.Add(a);
            }
            catch (Exception e) when (e is FormatException or InvalidOperationException or KeyNotFoundException or JsonException)
            {
                // Unknown or damaged entry: keep the rest.
            }
        }
        return result;
    }

    // MARK: Writing

    private static void Write(Utf8JsonWriter w, Annotation a)
    {
        w.WriteStartObject();
        w.WriteString("id", a.Id.ToString().ToUpperInvariant());
        w.WriteString("color", a.Color.Hex);
        w.WriteNumber("lineWidth", a.LineWidth);
        switch (a.Shape)
        {
            case RectangleShape r:
                w.WriteString("type", "rectangle");
                WriteRect(w, "rect", r.Rect);
                break;
            case EllipseShape e:
                w.WriteString("type", "ellipse");
                WriteRect(w, "rect", e.Rect);
                break;
            case ArrowShape arrow:
                w.WriteString("type", "arrow");
                WritePoint(w, "from", arrow.From);
                WritePoint(w, "to", arrow.To);
                break;
            case TextShape t:
                w.WriteString("type", "text");
                w.WriteStartObject("text");
                WritePoint(w, "origin", t.Box.Origin);
                w.WriteString("string", t.Box.Text);
                w.WriteNumber("fontSize", t.Box.FontSize);
                w.WriteBoolean("hasBackground", t.Box.HasBackground);
                w.WriteString("backgroundColor", t.Box.BackgroundColor.Hex);
                w.WriteBoolean("isBold", t.Box.IsBold);
                w.WriteBoolean("isItalic", t.Box.IsItalic);
                w.WriteString("fontName", t.Box.FontName);
                if (t.Box.Replacing is { } replacing) WriteRect(w, "replacing", replacing);
                w.WriteEndObject();
                break;
            case ObfuscateShape o:
                w.WriteString("type", "obfuscate");
                w.WriteStartObject("obfuscation");
                WriteRect(w, "rect", o.Obfuscation.Rect);
                w.WriteString("style", StyleName(o.Obfuscation.Style));
                w.WriteNumber("strength", o.Obfuscation.Strength);
                w.WriteEndObject();
                break;
            case HighlightPenShape pen:
                w.WriteString("type", "highlight");
                w.WriteStartArray("points");
                foreach (var p in pen.Points) WritePointValue(w, p);
                w.WriteEndArray();
                break;
            case HighlightBoxShape hb:
                w.WriteString("type", "highlightRect");
                WriteRect(w, "rect", hb.Rect);
                break;
            case StepShape s:
                w.WriteString("type", "step");
                w.WriteStartObject("step");
                WritePoint(w, "center", s.Marker.Center);
                w.WriteNumber("number", s.Marker.Number);
                w.WriteNumber("size", s.Marker.Size);
                w.WriteString("fontName", s.Marker.FontName);
                w.WriteEndObject();
                break;
        }
        w.WriteEndObject();
    }

    private static void WritePointValue(Utf8JsonWriter w, PointD p)
    {
        w.WriteStartArray();
        w.WriteNumberValue(p.X);
        w.WriteNumberValue(p.Y);
        w.WriteEndArray();
    }

    private static void WritePoint(Utf8JsonWriter w, string name, PointD p)
    {
        w.WritePropertyName(name);
        WritePointValue(w, p);
    }

    private static void WriteRect(Utf8JsonWriter w, string name, RectD r)
    {
        w.WriteStartArray(name);
        WritePointValue(w, new PointD(r.X, r.Y));
        WritePointValue(w, new PointD(r.Width, r.Height));
        w.WriteEndArray();
    }

    private static string StyleName(ObfuscationStyle style) => style switch
    {
        ObfuscationStyle.Blur => "blur",
        ObfuscationStyle.Redact => "redact",
        _ => "pixelate",
    };

    // MARK: Reading

    private static Annotation? Read(JsonElement e)
    {
        var id = Guid.Parse(e.GetProperty("id").GetString()!);
        var color = Rgba.FromHex(e.GetProperty("color").GetString()) ?? Rgba.Red;
        double lineWidth = e.TryGetProperty("lineWidth", out var lw) ? lw.GetDouble() : 0;
        Shape? shape = e.GetProperty("type").GetString() switch
        {
            "rectangle" => new RectangleShape(ReadRect(e.GetProperty("rect"))),
            "ellipse" => new EllipseShape(ReadRect(e.GetProperty("rect"))),
            "arrow" => new ArrowShape(ReadPoint(e.GetProperty("from")), ReadPoint(e.GetProperty("to"))),
            "text" => new TextShape(ReadText(e.GetProperty("text"))),
            "obfuscate" => new ObfuscateShape(ReadObfuscation(e.GetProperty("obfuscation"))),
            "highlight" => new HighlightPenShape(new PointList(e.GetProperty("points").EnumerateArray().Select(ReadPoint))),
            "highlightRect" or "highlightBox" => new HighlightBoxShape(ReadRect(e.GetProperty("rect"))),
            "step" => new StepShape(ReadStep(e.GetProperty("step"))),
            _ => null,
        };
        return shape is null ? null : new Annotation(id, shape, color, lineWidth);
    }

    private static PointD ReadPoint(JsonElement e)
    {
        if (e.ValueKind == JsonValueKind.Object) // tolerate {"x":..,"y":..}
            return new PointD(e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble());
        return new PointD(e[0].GetDouble(), e[1].GetDouble());
    }

    private static RectD ReadRect(JsonElement e)
    {
        var origin = ReadPoint(e[0]);
        var size = ReadPoint(e[1]);
        return new RectD(origin.X, origin.Y, size.X, size.Y);
    }

    private static TextBoxModel ReadText(JsonElement e)
    {
        bool Bool(string name, bool fallback) => e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;
        string? fontName = e.TryGetProperty("fontName", out var fn) ? fn.GetString() : null;
        RectD? replacing = e.TryGetProperty("replacing", out var r) && r.ValueKind == JsonValueKind.Array ? ReadRect(r) : null;
        return new TextBoxModel(
            ReadPoint(e.GetProperty("origin")),
            e.GetProperty("string").GetString() ?? "",
            e.GetProperty("fontSize").GetDouble(),
            Bool("hasBackground", true),
            Rgba.FromHex(e.TryGetProperty("backgroundColor", out var bg) ? bg.GetString() : null) ?? Rgba.White,
            Bool("isBold", true),
            Bool("isItalic", false),
            string.IsNullOrWhiteSpace(fontName) ? AnnotationFonts.System : fontName,
            replacing);
    }

    private static Obfuscation ReadObfuscation(JsonElement e)
    {
        var style = e.GetProperty("style").GetString() switch
        {
            "blur" => ObfuscationStyle.Blur,
            "redact" => ObfuscationStyle.Redact,
            _ => ObfuscationStyle.Pixelate,
        };
        return new Obfuscation(ReadRect(e.GetProperty("rect")), style, e.GetProperty("strength").GetDouble());
    }

    private static StepMarker ReadStep(JsonElement e)
    {
        string? fontName = e.TryGetProperty("fontName", out var fn) ? fn.GetString() : null;
        return new StepMarker(
            ReadPoint(e.GetProperty("center")),
            e.GetProperty("number").GetInt32(),
            e.TryGetProperty("size", out var size) ? size.GetDouble() : StepMarker.DefaultSize,
            string.IsNullOrWhiteSpace(fontName) ? AnnotationFonts.System : fontName);
    }

    internal static string Format(double v) => v.ToString("R", CultureInfo.InvariantCulture);
}
