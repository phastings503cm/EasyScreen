# EasyScreen for Windows

The Windows version of EasyScreen: a notification-area app that captures part of the screen,
keeps every capture in a library, and opens it in an annotation editor (rectangles, circles,
arrows, a pen or box highlighter, text, numbered badges, pixelate / blur / solid obfuscation and
Edit Text, which replaces words in the screenshot itself).

Requires Windows 10 (1809) or later, x64 or Arm64. No .NET install needed: the app is self-contained.

## Install

Download from the [latest release](https://github.com/phastings503cm/EasyScreen/releases/latest):

| File | What it is |
| --- | --- |
| `EasyScreen-<version>-win-x64-setup.exe` | Installer for Intel / AMD PCs |
| `EasyScreen-<version>-win-arm64-setup.exe` | Installer for Arm PCs (Snapdragon) |
| `EasyScreen-<version>-win-x64.zip` / `-win-arm64.zip` | Portable `EasyScreen.exe`, no installer |
| `*.sha256` | SHA-256 checksums |

The installer is per-user: it installs to `%LOCALAPPDATA%\Programs\EasyScreen` without asking for
admin rights, adds a Start menu shortcut, can start EasyScreen when you sign in, closes a running
copy before upgrading, and has an uninstaller (Settings → Apps). Your screenshots and settings are
kept when you uninstall.

**SmartScreen:** the builds aren't code-signed yet, so Windows may say "Windows protected your PC".
Click **More info → Run anyway**. You can check the download against its `.sha256` file:

```powershell
(Get-FileHash .\EasyScreen-1.0.0-win-x64-setup.exe -Algorithm SHA256).Hash
```

## Using it

- **Ctrl+Shift+1** captures a region (change it in Settings). The tray icon menu also has
  Capture Region, Capture Full Screen, Open EasyScreen, Open Image…, the after-capture options and
  Settings. Double-click the icon to open the library.
- While selecting: drag to select (Shift = square, Alt = from the centre, hold Space to move the
  selection), click a window to capture it, click the desktop or press Enter for the whole screen,
  Esc or right-click to cancel.
- After a capture EasyScreen can open the editor, copy to the clipboard and save to a folder
  (`Pictures\EasyScreen` by default) — any combination.
- Editor shortcuts: **V** select, **R** rectangle, **O** circle, **A** arrow, **H** highlighter
  (press again to switch Pen / Box), **T** text, **N** number, **B** obfuscate, **E** edit text;
  Shift constrains shapes; Delete removes the selection; arrow keys nudge (Shift = 10);
  Ctrl+Z / Ctrl+Y undo / redo; Ctrl+C copy; Ctrl+S save; Ctrl+Shift+S save as; Ctrl+0 actual
  size; Ctrl+9 fit; Ctrl+= / Ctrl+- or Ctrl+wheel zoom; Esc deselects, then goes back.
- Select anything you added to change it afterwards: colour, line width, text font / size / bold /
  italic / background, a badge's number, size and font, a highlight's colour, an obfuscation's style.
  Drag the corners to resize (text corners scale the font).

Data lives in `%APPDATA%\EasyScreen\settings.json` and `%LOCALAPPDATA%\EasyScreen\Library`.

## Build

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download). From the repository root:

```powershell
dotnet build windows/EasyScreen.Windows.slnx -c Release
dotnet test windows/tests/EasyScreen.Core.Tests -c Release
./windows/scripts/build.ps1 -Version 1.0.0 -Runtime win-x64     # or win-arm64
```

`build.ps1` publishes a self-contained, compressed single-file `EasyScreen.exe` to
`windows/artifacts/publish/<runtime>/` and writes to `windows/artifacts/`:

- `EasyScreen-<version>-<runtime>.zip`
- `EasyScreen-<version>-<runtime>-setup.exe` (only when [Inno Setup 6](https://jrsoftware.org/isinfo.php)
  is installed: `choco install innosetup`)
- a `.sha256` file next to each

The projects also build on macOS and Linux (`EnableWindowsTargeting` is on in
`Directory.Build.props`), and the Core tests run there, but the app itself only runs on Windows.

### Self-test

```powershell
windows/artifacts/publish/win-x64/EasyScreen.exe --self-test C:\temp\easyscreen-selftest
```

Runs the real app code without the tray, hotkeys or dialogs (temporary settings and library):
annotates a synthetic screenshot with every kind of annotation, renders the export, the editor,
library, settings and capture-overlay windows to PNGs, captures the real screen once, and writes
`summary.txt`. Exit code 0 means every check passed. CI runs it on every build.

### Layout

| Path | Contents |
| --- | --- |
| `src/EasyScreen.Core` | Platform-neutral logic: annotation model and JSON, editor state and undo, hit testing / resize geometry, number badges, image operations, settings, library storage, hotkey model |
| `src/EasyScreen` | The WinForms app: tray, hotkeys, capture overlay, GDI+ rendering, editor, library, settings, OCR (Windows.Media.Ocr), self-test |
| `tests/EasyScreen.Core.Tests` | xUnit tests for Core |
| `scripts/build.ps1` | Publish + zip + installer + checksums |
| `scripts/make-ico.py` | Regenerates `Assets/EasyScreen.ico` from `docs/icon.png` (needs Pillow) |
| `installer/EasyScreen.iss` | Inno Setup script |
