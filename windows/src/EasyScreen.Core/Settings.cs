using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyScreen.Core;

public enum ImageFormatKind
{
    Png,
    Jpeg,
}

public enum EditorPresentation
{
    MainWindow,
    SeparateWindows,
}

public enum LibraryRetention
{
    Forever,
    ThreeMonths,
    OneMonth,
    OneWeek,
    OneDay,
}

public static class SettingsEnums
{
    public static string Extension(this ImageFormatKind format) => format == ImageFormatKind.Jpeg ? "jpg" : "png";
    public static string Title(this ImageFormatKind format) => format == ImageFormatKind.Jpeg ? "JPEG" : "PNG";

    public static ImageFormatKind FormatForPath(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" ? ImageFormatKind.Jpeg : ImageFormatKind.Png;
    }

    public static string Title(this EditorPresentation p) =>
        p == EditorPresentation.MainWindow ? "The EasyScreen window" : "A new window each time";

    public static string Title(this LibraryRetention r) => r switch
    {
        LibraryRetention.Forever => "Forever",
        LibraryRetention.ThreeMonths => "3 months",
        LibraryRetention.OneMonth => "1 month",
        LibraryRetention.OneWeek => "1 week",
        LibraryRetention.OneDay => "1 day",
        _ => r.ToString(),
    };

    public static TimeSpan? MaxAge(this LibraryRetention r) => r switch
    {
        LibraryRetention.Forever => null,
        LibraryRetention.ThreeMonths => TimeSpan.FromDays(90),
        LibraryRetention.OneMonth => TimeSpan.FromDays(30),
        LibraryRetention.OneWeek => TimeSpan.FromDays(7),
        LibraryRetention.OneDay => TimeSpan.FromDays(1),
        _ => null,
    };
}

/// <summary>Remembered editor style (what new annotations look like).</summary>
public sealed class EditorDefaults
{
    public string Color { get; set; } = Rgba.Red.Hex;
    public string TextBackgroundColor { get; set; } = Rgba.White.Hex;
    public double LineWidth { get; set; } = 4;
    public double FontSize { get; set; } = 24;
    public string FontName { get; set; } = AnnotationFonts.System;
    public bool TextBackground { get; set; } = true;
    public bool TextBold { get; set; } = true;
    public bool TextItalic { get; set; }
    public string HighlighterColor { get; set; } = Rgba.Yellow.Hex;
    public double HighlighterWidth { get; set; } = 18;
    public HighlighterMode HighlighterMode { get; set; } = HighlighterMode.Pen;
    public ObfuscationStyle ObfuscationStyle { get; set; } = ObfuscationStyle.Pixelate;
    public double ObfuscationStrength { get; set; } = Obfuscation.DefaultStrength;
    public double StepSize { get; set; } = StepMarker.DefaultSize;
}

/// <summary>All user settings, stored as JSON in %APPDATA%\EasyScreen\settings.json.</summary>
public sealed class AppSettings
{
    // After-capture actions (each runs independently, all at once).
    public bool OpenEditor { get; set; } = true;
    public bool CopyToClipboard { get; set; } = true;
    public bool SaveToFolder { get; set; }
    public string SaveFolderPath { get; set; } = DefaultSaveFolder;
    public ImageFormatKind ImageFormat { get; set; } = ImageFormatKind.Png;
    public string FilenamePrefix { get; set; } = "Screenshot";

    // Library.
    public EditorPresentation EditorPresentation { get; set; } = EditorPresentation.MainWindow;
    public LibraryRetention LibraryRetention { get; set; } = LibraryRetention.Forever;

    // Feedback.
    public bool PlaySound { get; set; } = true;
    public bool ShowConfirmation { get; set; } = true;
    public bool ShowMagnifier { get; set; } = true;

    public bool HasCompletedFirstLaunch { get; set; }
    public bool HasConfiguredLoginItem { get; set; }

    /// <summary>Every action is stored explicitly, with null meaning "no shortcut", so clearing a default sticks.</summary>
    public Dictionary<string, HotkeyCombo?> Hotkeys { get; set; } = DefaultHotkeyTable();

    public EditorDefaults Editor { get; set; } = new();

    [JsonIgnore]
    public bool HasNoActions => !OpenEditor && !CopyToClipboard && !SaveToFolder;

    public static string DefaultSaveFolder
    {
        get
        {
            var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (string.IsNullOrEmpty(pictures))
                pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Pictures");
            return Path.Combine(pictures, "EasyScreen");
        }
    }

    public static IReadOnlyDictionary<HotkeyAction, HotkeyCombo> DefaultHotkeys { get; } =
        new Dictionary<HotkeyAction, HotkeyCombo> { [HotkeyAction.CaptureRegion] = HotkeyCombo.DefaultRegion };

    private static Dictionary<string, HotkeyCombo?> DefaultHotkeyTable() =>
        HotkeyActions.All.ToDictionary(a => a.Key(), a => DefaultHotkeys.TryGetValue(a, out var c) ? c : (HotkeyCombo?)null);

    public HotkeyCombo? GetHotkey(HotkeyAction action) =>
        Hotkeys.TryGetValue(action.Key(), out var combo) ? combo : null;

    /// <summary>Assigns <paramref name="combo"/>; a combo drives only one action, so it's taken from any other.</summary>
    public void SetHotkey(HotkeyAction action, HotkeyCombo? combo)
    {
        if (combo is { } c)
        {
            foreach (var other in HotkeyActions.All)
                if (other != action && GetHotkey(other) == c) Hotkeys[other.Key()] = null;
        }
        Hotkeys[action.Key()] = combo;
    }

    public void ResetHotkeys() => Hotkeys = DefaultHotkeyTable();

    public IReadOnlyDictionary<HotkeyAction, HotkeyCombo> HotkeyBindings =>
        HotkeyActions.All.Where(a => GetHotkey(a) is not null).ToDictionary(a => a, a => GetHotkey(a)!.Value);

    /// <summary>Fills in anything a settings file from an older version is missing.</summary>
    internal void Normalize()
    {
        Hotkeys ??= DefaultHotkeyTable();
        foreach (var action in HotkeyActions.All)
        {
            // Actions added in newer versions get their default.
            if (!Hotkeys.ContainsKey(action.Key()))
                Hotkeys[action.Key()] = DefaultHotkeys.TryGetValue(action, out var c) ? c : null;
        }
        Editor ??= new EditorDefaults();
        if (string.IsNullOrWhiteSpace(SaveFolderPath)) SaveFolderPath = DefaultSaveFolder;
        FilenamePrefix ??= "Screenshot";
        Editor.ObfuscationStrength = Math.Clamp(Editor.ObfuscationStrength, Obfuscation.MinStrength, Obfuscation.MaxStrength);
        Editor.StepSize = Math.Clamp(Editor.StepSize, StepMarker.MinSize, StepMarker.MaxSize);
        if (Editor.LineWidth <= 0) Editor.LineWidth = 4;
        if (Editor.FontSize <= 0) Editor.FontSize = 24;
        if (Editor.HighlighterWidth <= 0) Editor.HighlighterWidth = 18;
        if (string.IsNullOrWhiteSpace(Editor.FontName)) Editor.FontName = AnnotationFonts.System;
    }
}

public static class SettingsStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EasyScreen", "settings.json");

    /// <summary>Loads settings, falling back to defaults when the file is missing or unreadable.</summary>
    public static AppSettings Load(string path)
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(path))
                settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions);
        }
        catch (Exception)
        {
            settings = null;
        }
        settings ??= new AppSettings();
        settings.Normalize();
        return settings;
    }

    public static void Save(AppSettings settings, string path)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, path, overwrite: true);
    }
}
