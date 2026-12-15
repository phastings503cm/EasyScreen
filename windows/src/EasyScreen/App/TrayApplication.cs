using EasyScreen.Support;

namespace EasyScreen;

/// <summary>
/// EasyScreen's normal run: a notification-area icon with the capture menu, global shortcuts,
/// start-at-sign-in, single-instance requests and periodic library clean-up.
/// </summary>
internal sealed class TrayApplication : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly HotkeyManager _hotkeys = new();
    private readonly AppController _controller = new();
    private readonly System.Windows.Forms.Timer _retention = new() { Interval = 6 * 60 * 60 * 1000 };
    private readonly SingleInstance _instance;
    private ToolStripMenuItem _captureRegion = null!, _captureFull = null!, _openEditor = null!, _copy = null!, _save = null!;

    public TrayApplication(SingleInstance instance, bool background, string? openPath)
    {
        _instance = instance;
        App.Controller = _controller;
        _controller.QuitRequested += ExitThread;

        BuildMenu();
        _tray = new NotifyIcon
        {
            Icon = App.IconSized(SystemInformation.SmallIconSize.Width),
            Text = "EasyScreen",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => _controller.ShowLibrary();
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) _controller.ShowLibrary();
        };

        _hotkeys.Pressed += OnHotkey;
        _hotkeys.Apply(App.Settings);
        App.SettingsChanged += OnSettingsChanged;
        UpdateMenu();

        _instance.Listen(OnInstanceMessage);
        _retention.Tick += (_, _) => App.Library.ApplyRetention();
        _retention.Start();
        App.Library.ApplyRetention();

        FirstLaunch(background);
        if (openPath is not null) _controller.OpenImageFile(openPath);
        else if (!background) _controller.ShowLibrary();
    }

    private void FirstLaunch(bool background)
    {
        var settings = App.Settings;
        if (!settings.HasConfiguredLoginItem)
        {
            // Start at sign-in by default, unless the installer already asked.
            if (!StartupRegistration.InstallerConfigured) StartupRegistration.SetEnabled(true);
            settings.HasConfiguredLoginItem = true;
            App.SaveSettings();
        }
        else
        {
            StartupRegistration.RefreshPath();
        }
        if (!settings.HasCompletedFirstLaunch)
        {
            settings.HasCompletedFirstLaunch = true;
            App.SaveSettings();
            var shortcut = settings.GetHotkey(HotkeyAction.CaptureRegion)?.DisplayString;
            _tray.ShowBalloonTip(6000, "EasyScreen is running",
                shortcut is null ? "Use the EasyScreen icon in the notification area to capture." : $"Press {shortcut} to capture part of the screen. EasyScreen lives in the notification area.",
                ToolTipIcon.Info);
        }
        if (_hotkeys.Failed.Count > 0 && !background)
        {
            var names = string.Join(", ", _hotkeys.Failed.Select(a => settings.GetHotkey(a)?.DisplayString ?? a.Title()));
            _tray.ShowBalloonTip(6000, "Shortcut unavailable", $"{names} is already used by another app. Choose a different shortcut in Settings.", ToolTipIcon.Warning);
        }
    }

    private void BuildMenu()
    {
        // From the menu, wait for it to fade out so it isn't in the screenshot.
        _captureRegion = new ToolStripMenuItem("Capture Region", null, (_, _) => AfterMenuCloses(_controller.CaptureRegion)) { Font = new Font(_menu.Font, FontStyle.Bold) };
        _captureFull = new ToolStripMenuItem("Capture Full Screen", null, (_, _) => AfterMenuCloses(_controller.CaptureFullScreen));
        _openEditor = new ToolStripMenuItem("Open in Editor", null, (_, _) => Toggle(s => s.OpenEditor = !s.OpenEditor));
        _copy = new ToolStripMenuItem("Copy to Clipboard", null, (_, _) => Toggle(s => s.CopyToClipboard = !s.CopyToClipboard));
        _save = new ToolStripMenuItem("Save to Folder", null, (_, _) => Toggle(s => s.SaveToFolder = !s.SaveToFolder));
        var afterCapture = new ToolStripMenuItem("After Capture");
        afterCapture.DropDownItems.AddRange([_openEditor, _copy, _save]);
        // Keep the submenu open while toggling several options.
        afterCapture.DropDown.Closing += (_, e) =>
        {
            if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
        };

        _menu.Items.AddRange(
        [
            _captureRegion,
            _captureFull,
            new ToolStripSeparator(),
            new ToolStripMenuItem("Open EasyScreen", null, (_, _) => _controller.ShowLibrary()),
            new ToolStripMenuItem("Open Image…", null, (_, _) => _controller.OpenImage(null)),
            new ToolStripSeparator(),
            afterCapture,
            new ToolStripMenuItem("Settings…", null, (_, _) => _controller.ShowSettings()),
            new ToolStripSeparator(),
            new ToolStripMenuItem("Quit EasyScreen", null, (_, _) => _controller.Quit()),
        ]);
    }

    private static void AfterMenuCloses(Action action)
    {
        var timer = new System.Windows.Forms.Timer { Interval = 250 };
        timer.Tick += (_, _) =>
        {
            timer.Dispose();
            action();
        };
        timer.Start();
    }

    private static void Toggle(Action<AppSettings> change)
    {
        change(App.Settings);
        App.SaveSettings();
    }

    private void UpdateMenu()
    {
        var s = App.Settings;
        _captureRegion.ShortcutKeyDisplayString = s.GetHotkey(HotkeyAction.CaptureRegion)?.DisplayString;
        _captureFull.ShortcutKeyDisplayString = s.GetHotkey(HotkeyAction.CaptureFullScreen)?.DisplayString;
        _openEditor.Checked = s.OpenEditor;
        _copy.Checked = s.CopyToClipboard;
        _save.Checked = s.SaveToFolder;
    }

    private HotkeyAssignments _applied = HotkeyAssignments.From(App.Settings);

    private void OnSettingsChanged()
    {
        UpdateMenu();
        var now = HotkeyAssignments.From(App.Settings);
        if (now != _applied)
        {
            _applied = now;
            _hotkeys.Apply(App.Settings);
        }
    }

    /// <summary>The shortcut table, compared to avoid re-registering on unrelated setting changes.</summary>
    private sealed record HotkeyAssignments(string Value)
    {
        public static HotkeyAssignments From(AppSettings s) =>
            new(string.Join(";", s.HotkeyBindings.OrderBy(b => b.Key).Select(b => $"{b.Key}={b.Value.KeyCode}/{(int)b.Value.Modifiers}")));
    }

    private void OnHotkey(HotkeyAction action)
    {
        switch (action)
        {
            case HotkeyAction.CaptureRegion: _controller.CaptureRegion(); break;
            case HotkeyAction.CaptureFullScreen: _controller.CaptureFullScreen(); break;
            case HotkeyAction.OpenSettings: _controller.ShowSettings(); break;
        }
    }

    private void OnInstanceMessage(string message)
    {
        var parts = message.Split('\t', 2);
        switch (parts[0])
        {
            case "open" when parts.Length == 2 && File.Exists(parts[1]):
                _controller.OpenImageFile(parts[1]);
                break;
            case "capture":
                _controller.CaptureRegion();
                break;
            default:
                _controller.ShowLibrary();
                break;
        }
    }

    protected override void ExitThreadCore()
    {
        App.SettingsChanged -= OnSettingsChanged;
        _retention.Dispose();
        _hotkeys.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _menu.Dispose();
        base.ExitThreadCore();
    }
}
