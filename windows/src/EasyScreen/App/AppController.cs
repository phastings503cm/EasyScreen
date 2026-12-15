using System.Diagnostics;
using EasyScreen.Capture;
using EasyScreen.Editor;
using EasyScreen.Library;
using EasyScreen.Settings;
using EasyScreen.Support;

namespace EasyScreen;

/// <summary>What the tray menu, hotkeys and windows ask the app to do.</summary>
internal interface IAppController
{
    void CaptureRegion();
    void CaptureFullScreen();
    void OpenImage(IWin32Window? owner);
    void OpenImageFile(string path);
    void ShowLibrary();
    void ShowSettings();
    void OpenEditor(Guid id, bool forceNewWindow = false);
    void CopyItem(Guid id);
    void ShowItemInExplorer(Guid id);
    void DeleteItems(IReadOnlyList<Guid> ids, IWin32Window? owner);
    void Quit();
}

/// <summary>Owns the windows and runs captures and their after-capture actions.</summary>
internal sealed class AppController : IAppController
{
    private MainWindow? _main;
    private readonly List<EditorWindow> _editors = [];
    private SettingsWindow? _settings;

    /// <summary>Raised when the app should exit (the tray context ends the message loop).</summary>
    public event Action? QuitRequested;

    public MainWindow? MainWindow => _main;

    // MARK: Capture

    public void CaptureRegion()
    {
        if (CaptureSession.IsRunning) return;
        CaptureSession.Begin(image =>
        {
            if (image is not null) HandleCapture(image);
        });
    }

    public void CaptureFullScreen()
    {
        if (CaptureSession.IsRunning) return;
        HandleCapture(ScreenCapture.CaptureScreen(Screen.FromPoint(Cursor.Position)));
    }

    /// <summary>The after-capture actions: library, file, clipboard, editor, sound and confirmation.</summary>
    public Guid HandleCapture(CapturedImage image)
    {
        var settings = App.Settings;
        using (image)
        {
            if (settings.PlaySound) CaptureSound.Play();
            string? savedPath = null;
            bool saveFailed = false;
            if (settings.SaveToFolder)
            {
                try
                {
                    savedPath = ImageIO.Save(image.Bitmap, image.Scale, settings.SaveFolderPath, settings.FilenamePrefix, image.Date, settings.ImageFormat);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
                {
                    saveFailed = true;
                }
            }
            var item = App.Library.Add(image, savedPath);
            App.Library.ApplyRetention();
            bool copied = settings.CopyToClipboard && ClipboardOutput.CopyImage(image.Bitmap, image.Scale);

            if (settings.ShowConfirmation)
            {
                string? message = saveFailed ? $"Couldn't save to {settings.SaveFolderPath}"
                    : copied && savedPath is not null ? "Copied to clipboard and saved"
                    : copied ? "Copied to clipboard"
                    : savedPath is not null ? $"Saved “{Path.GetFileName(savedPath)}”"
                    : settings.CopyToClipboard ? "Couldn't copy — the clipboard is busy"
                    : !settings.OpenEditor ? "Saved to the EasyScreen library"
                    : null;
                if (message is not null) Toast.Show(message, warning: saveFailed || (settings.CopyToClipboard && !copied));
            }
            if (settings.OpenEditor)
                OpenDocument(item.Id, false, () => new EditorDocument(image.Clone(), [], item.Id, savedPath, settings.Editor));
            return item.Id;
        }
    }

    // MARK: Windows

    private MainWindow EnsureMain()
    {
        if (_main is null || _main.IsDisposed)
        {
            _main = new MainWindow();
            _main.FormClosed += (_, _) => _main = null;
        }
        return _main;
    }

    public void ShowLibrary()
    {
        var main = EnsureMain();
        if (main.Editor is not null && !main.Visible) main.ShowLibrary();
        main.ShowAndActivate();
    }

    public void OpenEditor(Guid id, bool forceNewWindow = false) => OpenDocument(id, forceNewWindow, () => EditorDocument.FromLibrary(id));

    /// <summary>Shows screenshot <paramref name="id"/> in an editor, loading it with <paramref name="load"/> unless it's already open.</summary>
    private void OpenDocument(Guid id, bool forceNewWindow, Func<EditorDocument?> load)
    {
        if (_editors.FirstOrDefault(w => w.LibraryId == id) is { } existing)
        {
            if (existing.WindowState == FormWindowState.Minimized) existing.WindowState = FormWindowState.Normal;
            existing.Activate();
            return;
        }
        if (_main?.Editor?.LibraryId == id && !forceNewWindow)
        {
            _main.ShowAndActivate();
            return;
        }
        if (_main?.Editor?.LibraryId == id)
        {
            // Move it out of the main window.
            _main.ShowLibrary();
        }
        var document = load();
        if (document is null)
        {
            Toast.Show("That screenshot couldn't be opened", warning: true);
            return;
        }
        if (forceNewWindow || App.Settings.EditorPresentation == EditorPresentation.SeparateWindows)
        {
            var window = new EditorWindow(document);
            window.FormClosed += (_, _) => _editors.Remove(window);
            _editors.Add(window);
            window.Show();
            window.Activate();
            return;
        }
        var main = EnsureMain();
        main.ShowEditor(document);
        main.ShowAndActivate();
    }

    public void OpenImage(IWin32Window? owner)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Open Image",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files (*.*)|*.*",
            Multiselect = false,
        };
        if (dialog.ShowDialog(owner) == DialogResult.OK) OpenImageFile(dialog.FileName);
    }

    public void OpenImageFile(string path)
    {
        var image = CapturedImage.Load(path);
        if (image is null)
        {
            MessageBox.Show($"“{Path.GetFileName(path)}” isn't an image EasyScreen can open.", "EasyScreen", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        using (image)
        {
            // Saving an opened image writes back to its file (like other image editors).
            var item = App.Library.Add(image, path);
            OpenDocument(item.Id, false, () => new EditorDocument(image.Clone(), [], item.Id, path, App.Settings.Editor));
        }
    }

    public void ShowSettings()
    {
        if (_settings is null || _settings.IsDisposed)
        {
            _settings = new SettingsWindow();
            _settings.FormClosed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == FormWindowState.Minimized) _settings.WindowState = FormWindowState.Normal;
        _settings.Activate();
    }

    // MARK: Library items

    public void CopyItem(Guid id)
    {
        var document = EditorDocument.FromLibrary(id);
        if (document is null) return;
        using (document)
        using (var image = document.RenderExport())
        {
            bool ok = ClipboardOutput.CopyImage(image, document.Image.Scale);
            if (App.Settings.ShowConfirmation) Toast.Show(ok ? "Copied to clipboard" : "Couldn't copy — the clipboard is busy", warning: !ok);
        }
    }

    public void ShowItemInExplorer(Guid id)
    {
        var item = App.Library.Store.Item(id);
        if (item is null) return;
        var path = item.ExportPath is { } p && File.Exists(p) ? p : App.Library.Store.OriginalPath(id);
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    public void DeleteItems(IReadOnlyList<Guid> ids, IWin32Window? owner)
    {
        if (ids.Any(App.Library.IsOpen))
        {
            MessageBox.Show(owner, "Close the screenshot in the editor before deleting it.", "EasyScreen", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        App.Library.Delete(ids);
    }

    // MARK: Quit

    /// <summary>Saves open editors and settings, then closes every window.</summary>
    public void CloseAll()
    {
        foreach (var window in _editors.ToList()) window.Close();
        _main?.Close();
        _settings?.Close();
        App.Library.Flush();
        App.FlushSettings();
    }

    public void Quit()
    {
        CloseAll();
        QuitRequested?.Invoke();
    }
}
