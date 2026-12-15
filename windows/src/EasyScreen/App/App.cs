using System.Reflection;
using EasyScreen.Library;

namespace EasyScreen;

/// <summary>App-wide services: settings and the screenshot library.</summary>
internal static class App
{
    private static System.Windows.Forms.Timer? _saveTimer;
    private static Icon? _icon;

    public static AppSettings Settings { get; private set; } = new();
    public static string SettingsPath { get; private set; } = SettingsStore.DefaultPath;
    public static LibraryService Library { get; private set; } = null!;

    /// <summary>Window management and capture (null until the app has started).</summary>
    public static IAppController? Controller { get; set; }

    /// <summary>Running with --self-test: no tray, hotkeys, dialogs or toasts; temp folders only.</summary>
    public static bool IsSelfTest { get; private set; }

    /// <summary>Raised whenever a setting changes (tray menu, hotkeys and open windows follow it).</summary>
    public static event Action? SettingsChanged;

    public static string Version
    {
        get
        {
            var info = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (string.IsNullOrEmpty(info)) return typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
            int plus = info.IndexOf('+');
            return plus >= 0 ? info[..plus] : info;
        }
    }

    public const string RepositoryUrl = "https://github.com/phastings503cm/EasyScreen";

    public static void Initialize(string settingsPath, string libraryRoot, bool selfTest)
    {
        IsSelfTest = selfTest;
        SettingsPath = settingsPath;
        Settings = SettingsStore.Load(settingsPath);
        TextMetrics.Measurer = new Rendering.GdiTextMeasurer();
        Library = new LibraryService(libraryRoot, useRecycleBin: !selfTest);
    }

    /// <summary>Notifies listeners and writes settings.json shortly after (bursts are coalesced).</summary>
    public static void SaveSettings()
    {
        SettingsChanged?.Invoke();
        if (_saveTimer is null)
        {
            _saveTimer = new System.Windows.Forms.Timer { Interval = 400 };
            _saveTimer.Tick += (_, _) => FlushSettings();
        }
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public static void FlushSettings()
    {
        _saveTimer?.Stop();
        try
        {
            SettingsStore.Save(Settings, SettingsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Settings will be written next time; nothing to tell the user.
        }
    }

    /// <summary>The EasyScreen icon (multi-size, from the embedded .ico).</summary>
    public static Icon Icon
    {
        get
        {
            if (_icon is null)
            {
                using var stream = typeof(App).Assembly.GetManifestResourceStream("EasyScreen.ico");
                _icon = stream is null ? SystemIcons.Application : new Icon(stream);
            }
            return _icon;
        }
    }

    public static Icon IconSized(int size)
    {
        using var stream = typeof(App).Assembly.GetManifestResourceStream("EasyScreen.ico");
        return stream is null ? SystemIcons.Application : new Icon(stream, new Size(size, size));
    }
}
