using System.Globalization;

namespace EasyScreen.Core;

/// <summary>An sRGB colour with straight (non-premultiplied) alpha.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public static readonly Rgba Black = new(0, 0, 0);
    public static readonly Rgba White = new(255, 255, 255);
    public static readonly Rgba Transparent = new(0, 0, 0, 0);

    // The same swatches as the Mac editor.
    public static readonly Rgba Red = new(255, 59, 48);
    public static readonly Rgba Yellow = new(255, 204, 0);
    public static readonly Rgba Green = new(51, 199, 89);
    public static readonly Rgba Blue = new(0, 122, 255);
    public static readonly Rgba Purple = new(176, 82, 222);

    public static IReadOnlyList<Rgba> Swatches { get; } = [Red, Yellow, Green, Blue, Purple, Black, White];

    /// <summary>"#RRGGBBAA", the format the Mac app stores.</summary>
    public string Hex => $"#{R:X2}{G:X2}{B:X2}{A:X2}";

    public double Alpha => A / 255.0;

    /// <summary>Rough perceived brightness (0…1) used to pick contrasting decorations.</summary>
    public double PerceivedBrightness => (0.299 * R + 0.587 * G + 0.114 * B) / 255.0;

    public Rgba WithAlpha(double alpha) => this with { A = (byte)Math.Clamp(Math.Round(alpha * 255), 0, 255) };

    public static Rgba FromDouble(double r, double g, double b, double a = 1) =>
        new(ToByte(r), ToByte(g), ToByte(b), ToByte(a));

    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);

    /// <summary>Parses "#RRGGBB" or "#RRGGBBAA" (the leading # is optional).</summary>
    public static Rgba? FromHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        var s = hex.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length != 6 && s.Length != 8) return null;
        if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value)) return null;
        if (s.Length == 6) return new Rgba((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return new Rgba((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public override string ToString() => Hex;
}
