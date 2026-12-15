<p align="center">
  <img src="docs/icon.png" width="128" alt="EasyScreen icon">
</p>

<h1 align="center">EasyScreen</h1>

<p align="center">
  A free, open-source screenshot tool for Apple Silicon Macs and Windows.<br>
  Lives in your menu bar (or system tray) · <b>⇧⌘1</b> / <b>Ctrl+Shift+1</b> to grab a region · annotate · copy, save, or both at once.
</p>

<p align="center">
  <a href="https://github.com/phastings503cm/EasyScreen/releases/latest"><b>Download the latest release</b></a> — DMG for Mac · installer or portable zip for Windows
</p>

---

![Screenshot mode](docs/screenshot-mode.png)

## Features

- **Menu bar app that starts at login** — no Dock icon until you open the editor or settings.
- **Region capture with ⇧⌘1** (changeable). Screenshot mode is unmistakable: the screen freezes and dims,
  an accent border and a "Screenshot mode" banner appear, plus crosshair guides, a pixel loupe and a live size readout.
  - Drag to select a region · **Shift** for a square · **Option** to draw from the centre · hold **Space** to move the selection
  - **Click** a window to capture just that window, or click the desktop / press **Return** for the whole screen
  - **Esc** or right-click to cancel
- **After-capture actions you can combine** — tick any of these and they all run at the same time on every capture:
  - Open in editor
  - Copy to clipboard
  - Save to a folder (PNG or JPEG, custom filename prefix)
- **One EasyScreen window with all your screenshots** — a grid of every capture, newest first and grouped by day.
  Click one to edit it right there, then **‹ Library** (or Esc) to go back. New captures open in the same window, so ten
  screenshots don't mean ten editor windows. Prefer separate windows? Right-click → *Open in New Window*, or change
  *Settings → Library → Open screenshots in*.
  - Every capture is kept in the library (independently of "Save to folder"), and **annotations stay editable** — come back
    tomorrow and move that arrow. Choose how long to keep screenshots: forever, 3 months, 1 month, 1 week or 1 day.
- **Annotation editor**
  - Rectangles/squares, circles/ellipses, arrows, and text — **with or without a background label**
  - **Numbered steps**: pick the Number tool and click — each click drops the next number (1, 2, 3…). Set the number the
    next click uses, change any badge's number, or **Renumber** them all in order. Badges have their own size, font and colour
  - **Highlighter** with two modes: **Pen**, a freehand marker that tints like a real one (Shift for a straight line), and
    **Box**, which highlights a rectangular block you drag out. Either way the text underneath stays crisp
  - **Obfuscate** passwords, emails, faces or anything else: **pixelate**, **blur** or cover with a **solid** block. The effect is
    computed from the original pixels, so nothing underneath survives in the saved or copied image
  - **Edit Text**: EasyScreen finds the text in your screenshot (using Apple's on-device Vision framework). Click a word, or drag across
    several, and retype it — the original is painted over with the sampled background and the new text is set in a matching size,
    weight and colour
  - Colour swatches + full colour picker, line thickness, **font family**, font size, **bold** and *italic*
  - **Everything you've placed stays editable**: select any annotation and the style bar shows *its* settings — change its colour,
    thickness, font, size, number or highlight colour, drag its corner handles to resize it (corners of a text box scale the text),
    move it, or delete it
  - Full undo/redo; zoom
  - **Copy** (⌘C) or **Save** (⌘S) the annotated image; *Save As…* for anywhere else
- **Custom keyboard shortcuts** for capture region, capture full screen, and opening settings.
- Retina-aware: output keeps full resolution and the right DPI.
- Built natively in Swift with ScreenCaptureKit. No dependencies, no analytics, no network access.

![Numbered steps, highlight boxes and a custom font](docs/numbers.png)

*Number badges placed with one click each, box highlights, and italic Georgia text. The style bar edits whatever is selected.*

![Library](docs/library.png)

![Editor with highlighter](docs/editor-highlighter.png)

![Editor](docs/editor.png)

![Obfuscation and text edits](docs/obfuscate.png)

*Email pixelated, name blurred, card number blacked out, and the invoice number and status changed with Edit Text.*

## Install on a Mac

1. Download `EasyScreen-<version>-arm64.dmg` from [Releases](https://github.com/phastings503cm/EasyScreen/releases/latest).
2. Open the DMG and drag **EasyScreen** into **Applications**.
3. Open EasyScreen from Applications.
   - Release builds are not notarized by Apple, so the first launch is blocked.
     Go to **System Settings → Privacy & Security** and click **Open Anyway**, or run:
     ```bash
     xattr -dr com.apple.quarantine /Applications/EasyScreen.app
     ```
4. When macOS asks, allow **Screen Recording** (System Settings → Privacy & Security → Screen & System Audio Recording),
   then choose **Quit & Reopen** (or use **Relaunch** in EasyScreen's Settings).

**Requirements:** an Apple Silicon Mac (M1 or newer) running macOS 14 Sonoma or later.

Releases from 1.0.1 on are all signed with the same certificate, so macOS keeps the Screen Recording permission when you update.
Recent macOS versions occasionally re-confirm that screen-capture apps may keep recording; choose **Allow** if asked.

### "It's switched on but EasyScreen still asks for permission"

macOS stores Screen Recording permission against an app's code signature. An entry left by a differently-signed copy
(EasyScreen 1.0.0, or a build from source) shows as switched on but doesn't apply to the app you're running.
Fix it once:

- In EasyScreen's **Settings → Screen Recording**, click **Reset Permission**. EasyScreen removes its old entry and relaunches,
  and macOS asks again — allow it, then **Quit & Reopen**.
- Or remove EasyScreen from the list with the **–** button in System Settings, or run
  `tccutil reset ScreenCapture io.github.phastings503cm.EasyScreen`, then reopen EasyScreen.

## Windows

EasyScreen for Windows is a native app (C# / .NET 10, WinForms) with the same features: tray icon that starts at login,
a frozen-screen region picker with window snapping, loupe and size readout, the same after-capture actions, the library
window, and the same editor — shapes, arrows, text with fonts, numbered steps, Pen and Box highlighter, obfuscation and
Edit Text (using Windows' built-in OCR).

1. Download from [Releases](https://github.com/phastings503cm/EasyScreen/releases/latest):
   - `EasyScreen-<version>-win-x64-setup.exe` for most PCs, or `…-win-arm64-setup.exe` for ARM PCs (e.g. Snapdragon laptops).
     It installs for your user only, no admin rights needed.
   - Or the matching `.zip` for a portable copy: unzip anywhere and run `EasyScreen.exe`.
2. The Windows builds aren't code-signed yet, so SmartScreen may say *Windows protected your PC*: click **More info → Run anyway**.
3. EasyScreen sits in the system tray (click **^** next to the clock if you don't see it). Press **Ctrl+Shift+1** to capture a region.

**Requirements:** Windows 10 (version 2004 or later) or Windows 11, x64 or ARM64. Everything is bundled; no .NET install needed.

On Windows the shortcuts use **Ctrl** where the Mac uses **⌘** (Ctrl+C copy, Ctrl+S save, Ctrl+Z undo, Ctrl+Y redo), and the
editor's single-letter tool keys are the same. See [`windows/README.md`](windows/README.md) to build it from source.

## Using it

| Action | How |
| --- | --- |
| Capture a region | **⇧⌘1**, or menu bar icon → *Capture Region* |
| See all screenshots | Click EasyScreen in the Dock, menu bar icon → *Open EasyScreen*, or ⌘L |
| Capture full screen | menu bar icon → *Capture Full Screen* (assign a shortcut in Settings) |
| Choose what happens after capture | Settings → *After capture*, or the menu bar icon's quick toggles |
| Change shortcuts | Settings → *Keyboard shortcuts* → click a shortcut and type a new one (⌫ clears, Esc cancels) |
| Annotate an existing image | menu bar icon → *Open Image…* |

### Notes on obfuscating and editing text

- Use **Solid** for anything truly sensitive. Pixelate and blur are strong at their default sizes, but light settings on large text
  can sometimes be reversed; raise the strength slider if in doubt.
- Edit Text works best on flat backgrounds (UI, documents, code). Over photos or gradients the painted-over patch can show.
  Text is replaced in place: a longer word overlaps what's next to it rather than pushing it along.
- The fonts used for replacement text are the system font; EasyScreen can't match custom typefaces exactly.

### Editor shortcuts

| Key | Tool / action |
| --- | --- |
| V · R · O · A · H · T · N · B · E | Select · Rectangle · Circle · Arrow · **H**ighlighter · Text · **N**umber · Obfuscate (**B**lur) · **E**dit Text |
| H again | Switch the highlighter between Pen and Box |
| Shift while highlighting | Straight highlighter line (Pen) or a square (Box) |
| Number tool | Click to drop the next number · drag right after clicking to position it · click a badge to move it |
| Shift while drawing | Square / circle / 45° arrow |
| Double-click text | Edit it (Return finishes, Shift-Return adds a line) |
| Drag a corner of selected text or a badge | Resize it (text scales its font size) |
| Edit Text tool | Click a word to change it · drag across words to change several · Delete the text to erase it |
| ⌫ | Delete selected annotation |
| Arrow keys (+ Shift) | Nudge selection 1 pt (10 pt) |
| ⌘Z / ⇧⌘Z | Undo / redo |
| ⌘C · ⌘S · ⇧⌘S | Copy · Save · Save As |
| ⌘0 · ⌘9 · ⌘+ · ⌘- | Actual size · Zoom to fit · Zoom in · Zoom out |
| Esc | Deselect, then back to the library (or close a separate editor window) |

## Build from source

The Windows app lives in [`windows/`](windows/) — see [`windows/README.md`](windows/README.md). For the Mac app:

Requires Xcode 16 or newer (Swift 5.10+).

Unsigned local builds are named **EasyScreen Dev** and use the bundle ID `io.github.phastings503cm.EasyScreen.dev`,
so they get their own permission entry and never disturb the release app's.

```bash
swift test                          # unit tests
VERSION=1.0.0 ./scripts/build-app.sh   # → build/EasyScreen.app (arm64 only)
VERSION=1.0.0 ./scripts/make-dmg.sh    # → build/EasyScreen-1.0.0-arm64.dmg
open build/EasyScreen.app
```

To exercise the real ScreenCaptureKit capture and global-hotkey registration (needs Screen Recording permission for your terminal; pixels are only measured in memory):

```bash
EASYSCREEN_LIVE_TESTS=1 swift test --filter LiveSystemTests
```

To render the overlay, editor and settings UI to PNGs for a visual check:

```bash
EASYSCREEN_SNAPSHOT_DIR=/tmp/easyscreen-shots swift test --filter SnapshotRenderTests
```

## Releases (CI)

[`.github/workflows/build.yml`](.github/workflows/build.yml) runs on every push and pull request. It tests and builds
the Mac app on a GitHub Apple Silicon runner (arm64 DMG) and the Windows app on a Windows runner (x64 and ARM64
installers and portable zips, plus a headless self-test that renders the editor to PNGs), and uploads them as build artifacts.

**Every push to `main` is released automatically.** The workflow works out the next version from the commits since the
last tag ([`scripts/next-version.sh`](scripts/next-version.sh)), creates the `vX.Y.Z` tag, and publishes a GitHub Release
with the DMG, the Windows installers and zips, and their SHA-256 checksums:

| Commit messages since the last release | Next version |
| --- | --- |
| any says `BREAKING CHANGE` or `[major]` | 1.2.0 → **2.0.0** |
| any subject starts with *Add*, *Feat* or *New*, or says `[minor]` | 1.2.0 → **1.3.0** |
| anything else | 1.2.0 → **1.2.1** |

Put `[skip release]` in a commit message to push to `main` without releasing. To release by hand instead, run the
workflow from the Actions tab (choose the bump), or push a tag yourself — that exact version is built and released:

```bash
git tag v1.4.0
git push origin v1.4.0
```

### Signing

Mac releases must be signed (the workflow fails otherwise), because a stable signature is what lets macOS remember
Screen Recording permission across updates. This repository signs with a long-lived **self-signed** certificate:

| Secret | Value |
| --- | --- |
| `MACOS_CERTIFICATE_P12` | Base64 of the signing certificate + private key exported as .p12 |
| `MACOS_CERTIFICATE_PASSWORD` | Password for that .p12 |

Keep the same certificate for every release — replacing it makes users grant permission again once.
To create your own (for a fork), make a code-signing certificate and export it with
`openssl pkcs12 -export -legacy …` so macOS's `security` tool can import it.

To also get past Gatekeeper without the "Open Anyway" step, use a **Developer ID Application** certificate instead and add:

| Secret | Value |
| --- | --- |
| `MACOS_SIGN_IDENTITY` | e.g. `Developer ID Application: Your Name (TEAMID)` |
| `APPLE_ID` | Apple ID email used for notarization |
| `APPLE_TEAM_ID` | Your 10-character team ID |
| `APPLE_APP_PASSWORD` | An [app-specific password](https://support.apple.com/102654) for that Apple ID |

## License

[MIT](LICENSE) © 2026 Patrick Hastings
