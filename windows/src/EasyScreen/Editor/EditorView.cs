using System.Diagnostics;
using EasyScreen.Rendering;
using EasyScreen.Support;

namespace EasyScreen.Editor;

/// <summary>
/// The annotation editor: tool row, style row and the canvas. Lives in the main window (with a
/// "‹ Library" button) or in its own <see cref="EditorWindow"/>.
/// </summary>
internal sealed class EditorView : UserControl
{
    private readonly BarControl _toolbar;
    private readonly BarControl _styleBar;
    private readonly EditorCanvas _canvas;
    private readonly System.Windows.Forms.Timer _autosave = new() { Interval = 800 };
    private readonly ContextMenuStrip _moreMenu = new();
    private readonly ContextMenuStrip _zoomMenu = new();
    private ContextMenuStrip? _fontMenu;
    private bool _styleBarDirty;
    private bool _closed;

    public EditorView(EditorDocument document, bool showLibraryButton)
    {
        Document = document;
        ShowLibraryButton = showLibraryButton;
        BackColor = Theme.BarBackground;
        AutoScaleMode = AutoScaleMode.None;
        Dock = DockStyle.Fill;

        _canvas = new EditorCanvas(document) { Dock = DockStyle.Fill };
        _styleBar = new BarControl(42, Color.FromArgb(246, 246, 246));
        _toolbar = new BarControl(48, Theme.BarBackground);
        // Docked controls lay out in reverse order of addition: toolbar on top, then the style bar.
        Controls.Add(_canvas);
        Controls.Add(_styleBar);
        Controls.Add(_toolbar);

        _toolbar.SetItems(ToolbarItems());
        RebuildStyleBar();
        _styleBar.ReleasedAfterTracking += () =>
        {
            if (_styleBarDirty) RebuildStyleBar();
        };

        State.Changed += OnStateChanged;
        State.DefaultsChanged += App.SaveSettings;
        State.TextRecognitionRequested += RecognizeText;
        _canvas.Interaction.WordsPicked += OnWordsPicked;
        _canvas.ZoomChanged += () => _toolbar.Invalidate();
        _autosave.Tick += (_, _) => SaveToLibrary();
        BuildMoreMenu();
    }

    public EditorDocument Document { get; }
    public EditorState State => Document.State;
    public EditorCanvas Canvas => _canvas;
    internal BarControl Toolbar => _toolbar;
    public bool ShowLibraryButton { get; }

    /// <summary>"‹ Library" or Esc with nothing selected.</summary>
    public event Action? BackRequested;

    /// <summary>The window title changed (the screenshot was saved under a new name).</summary>
    public event Action? TitleChanged;

    public Guid? LibraryId => Document.LibraryId;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _canvas.Focus();
    }

    // MARK: Bars

    private IEnumerable<BarItem> ToolbarItems()
    {
        if (ShowLibraryButton)
        {
            yield return new ButtonItem { Icon = Icons.Back, Text = () => "Library", Tooltip = "Back to the library (Esc)", Click = () => BackRequested?.Invoke() };
            yield return new SeparatorItem();
        }
        foreach (var tool in EditorTools.All)
        {
            var t = tool;
            yield return new ButtonItem
            {
                Icon = (g, r, c, s) => Icons.ForTool(t, g, r, c, s),
                Checked = () => State.Tool == t,
                Tooltip = t == EditorTool.Highlighter
                    ? $"{t.Title()} ({char.ToUpperInvariant(t.Shortcut())}; press again for Pen / Box)"
                    : $"{t.Title()} ({char.ToUpperInvariant(t.Shortcut())})",
                Click = () => SelectTool(t),
                MinWidth = 34,
            };
        }
        yield return new SpacerItem();
        yield return new DropdownItem(() => $"{Math.Round(_canvas.Zoom * 100)}%", ZoomMenu, 64) { Tooltip = "Zoom (Ctrl+wheel)" };
        yield return new ButtonItem { Icon = Icons.Undo, Tooltip = "Undo (Ctrl+Z)", Enabled = () => State.CanUndo, Click = Undo, MinWidth = 34 };
        yield return new ButtonItem { Icon = Icons.Redo, Tooltip = "Redo (Ctrl+Y)", Enabled = () => State.CanRedo, Click = Redo, MinWidth = 34 };
        yield return new SeparatorItem();
        yield return new ButtonItem { Icon = Icons.Copy, Text = () => "Copy", Tooltip = "Copy the image (Ctrl+C)", Click = () => CopyToClipboard() };
        yield return new ButtonItem { Icon = Icons.Save, Text = () => "Save", Tooltip = "Save (Ctrl+S)", Accent = true, Click = () => Save() };
        yield return new ButtonItem { Icon = Icons.More, Tooltip = "More", Click = ShowMoreMenu, MinWidth = 34 };
    }

    private void SelectTool(EditorTool tool)
    {
        _canvas.CommitTextEditing();
        State.Tool = tool;
        _canvas.Focus();
    }

    private ContextMenuStrip ZoomMenu()
    {
        _zoomMenu.Items.Clear();
        _zoomMenu.Items.Add("Zoom In\tCtrl+=", null, (_, _) => _canvas.ZoomBy(1.25));
        _zoomMenu.Items.Add("Zoom Out\tCtrl+-", null, (_, _) => _canvas.ZoomBy(1 / 1.25));
        _zoomMenu.Items.Add(new ToolStripSeparator());
        _zoomMenu.Items.Add("Actual Size\tCtrl+0", null, (_, _) => _canvas.ZoomToActualSize());
        _zoomMenu.Items.Add("Zoom to Fit\tCtrl+9", null, (_, _) => _canvas.ZoomToFit());
        return _zoomMenu;
    }

    private void BuildMoreMenu()
    {
        _moreMenu.Items.Add("Save As…\tCtrl+Shift+S", null, (_, _) => SaveAs());
        _moreMenu.Items.Add("Copy\tCtrl+C", null, (_, _) => CopyToClipboard());
        _moreMenu.Items.Add(new ToolStripSeparator());
        _moreMenu.Items.Add("Show in Explorer", null, (_, _) => ShowInExplorer());
    }

    private void ShowMoreMenu()
    {
        var item = _toolbar.Items.OfType<ButtonItem>().Last();
        _moreMenu.Show(_toolbar, new Point(item.Bounds.Right - _moreMenu.Width, item.Bounds.Bottom + 2));
    }

    private void RebuildStyleBar()
    {
        _styleBarDirty = false;
        _styleBar.SetItems(StyleItems());
    }

    private IEnumerable<BarItem> StyleItems()
    {
        var s = State;
        yield return new LabelItem(() => s.StyleBarTitle, bold: true, secondary: false, minWidth: 128);

        if (s.ShowsTextEditHint)
        {
            yield return new LabelItem(() => s.TextRecognitionState switch
            {
                TextRecognitionState.Running => "Finding text…",
                TextRecognitionState.Done when s.RecognizedLines.Count == 0 => "No text found in this screenshot",
                _ => "Click a word, or drag across several, to replace it",
            });
        }

        if (s.ShowsHighlighterModePicker)
        {
            yield return new SegmentedItem(["Pen", "Box"], () => s.HighlighterMode == HighlighterMode.Pen ? 0 : 1,
                                           i => s.HighlighterMode = i == 0 ? HighlighterMode.Pen : HighlighterMode.Box)
            { Tooltip = "Draw freehand or drag a box (H toggles)" };
            yield return new SeparatorItem();
        }

        if (s.ShowsColorRow)
        {
            foreach (var swatch in Rgba.Swatches)
            {
                var c = swatch;
                yield return new SwatchItem(() => c, () => s.ActiveColor == c, () => s.ActiveColor = c) { Tooltip = ColorName(c) };
            }
            yield return new ColorWheelItem(() => s.ActiveColor, () => !Rgba.Swatches.Contains(s.ActiveColor),
                                            () => PickColor(s.ActiveColor, c => s.ActiveColor = c)) { Tooltip = "Custom colour…" };
        }

        if (s.ShowsLineWidth)
        {
            yield return new SeparatorItem();
            yield return new SliderItem
            {
                Caption = "Width",
                Value = () => s.ActiveLineWidth,
                SetValue = v => s.ActiveLineWidth = v,
                Range = () => s.ActiveLineWidthRange,
                Format = v => $"{v:0} pt",
                Tooltip = "Line width",
            };
        }

        if (s.ShowsTextControls)
        {
            yield return new SeparatorItem();
            yield return FontDropdown();
            yield return new SliderItem
            {
                Caption = "Size",
                Value = () => s.FontSize,
                SetValue = v => s.FontSize = v,
                Range = () => (8, 144),
                Format = v => $"{v:0} pt",
                TrackWidth = 110,
                Tooltip = "Font size (or drag a corner of the text)",
            };
            yield return new ButtonItem { Text = () => "B", TextStyle = FontStyle.Bold, Checked = () => s.TextBold, Click = () => s.TextBold = !s.TextBold, Tooltip = "Bold", MinWidth = 30 };
            yield return new ButtonItem { Text = () => "I", TextStyle = FontStyle.Italic, TextFamily = "Georgia", Checked = () => s.TextItalic, Click = () => s.TextItalic = !s.TextItalic, Tooltip = "Italic", MinWidth = 30 };
            yield return new ButtonItem
            {
                Text = () => "Background",
                Checked = () => s.TextBackground || s.SelectionReplacesText,
                Enabled = () => !s.SelectionReplacesText,
                Click = () => s.TextBackground = !s.TextBackground,
                Tooltip = "Label background (off: outlined text)",
            };
            yield return new ButtonItem
            {
                Icon = (g, r, c, scale) =>
                {
                    var box = RectangleF.Inflate(r, -2 * scale, -2 * scale);
                    Theme.FillRounded(g, Theme.ToColor(s.TextBackgroundColor), box, 4 * scale);
                    Theme.StrokeRounded(g, Color.FromArgb(70, 0, 0, 0), Math.Max(1, scale), box, 4 * scale);
                },
                Enabled = () => s.TextBackground || s.SelectionReplacesText,
                Click = () => PickColor(s.TextBackgroundColor, c => s.TextBackgroundColor = c),
                Tooltip = "Background colour…",
                MinWidth = 30,
            };
        }

        if (s.ShowsStepControls)
        {
            yield return new SeparatorItem();
            if (s.Selected?.Step is not null)
                yield return new StepperItem("Number", () => s.Selected?.Step?.Number ?? 1, d => s.SetSelectedStepNumber((s.Selected?.Step?.Number ?? 1) + d)) { Tooltip = "This badge's number" };
            else
                yield return new StepperItem("Next:", () => s.NextStepNumber, d => s.SetNextStepNumber(s.NextStepNumber + d)) { Tooltip = "Number the next click places (used once)" };
            yield return new SliderItem
            {
                Caption = "Size",
                Value = () => s.StepSize,
                SetValue = v => s.StepSize = v,
                Range = () => (StepMarker.MinSize, StepMarker.MaxSize),
                Format = v => $"{v:0}",
                Tooltip = "Badge size (or drag a corner of the badge)",
            };
            yield return FontDropdown();
            yield return new ButtonItem
            {
                Text = () => "Renumber",
                Visible = () => s.Annotations.Any(a => a.IsStep),
                Click = s.RenumberSteps,
                Tooltip = "Number the badges 1, 2, 3… in the order they were added",
            };
        }

        if (s.ShowsObfuscationControls)
        {
            yield return new SeparatorItem();
            var styles = Enum.GetValues<ObfuscationStyle>();
            yield return new SegmentedItem(styles.Select(o => o.Title()).ToList(), () => Array.IndexOf(styles, s.ObfuscationStyle), i => s.ObfuscationStyle = styles[i]);
            yield return new SliderItem
            {
                Caption = "Strength",
                Value = () => s.ObfuscationStrength,
                SetValue = v => s.ObfuscationStrength = v,
                Range = () => (Obfuscation.MinStrength, Obfuscation.MaxStrength),
                Visible = () => s.ObfuscationStyle != ObfuscationStyle.Redact,
                Tooltip = "How strongly the area is pixelated or blurred",
            };
        }

        yield return new SpacerItem();
        yield return new ButtonItem
        {
            Icon = Icons.Trash,
            Text = () => "Delete",
            Danger = true,
            Visible = () => s.Selected is not null,
            Click = () => s.DeleteSelected(),
            Tooltip = "Delete the selection (Del)",
        };
    }

    private DropdownItem FontDropdown() =>
        new(() => FontLabel(State.FontName), () => _fontMenu = FontMenu.Build(State.FontName, name => State.FontName = name, _fontMenu), 120)
        {
            Tooltip = "Font",
        };

    private static string FontLabel(string name) => AnnotationFonts.DisplayName(name);

    private static string ColorName(Rgba c) =>
        c == Rgba.Red ? "Red" : c == Rgba.Yellow ? "Yellow" : c == Rgba.Green ? "Green" : c == Rgba.Blue ? "Blue" :
        c == Rgba.Purple ? "Purple" : c == Rgba.Black ? "Black" : c == Rgba.White ? "White" : c.Hex;

    private void PickColor(Rgba current, Action<Rgba> set)
    {
        if (App.IsSelfTest) return;
        using var dialog = new ColorDialog { FullOpen = true, AnyColor = true, Color = Theme.ToColor(current with { A = 255 }) };
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK) set(Theme.ToRgba(dialog.Color));
    }

    // MARK: State

    private void OnStateChanged()
    {
        _toolbar.Invalidate();
        if (_styleBar.IsTracking)
        {
            _styleBarDirty = true;
            _styleBar.Invalidate();
        }
        else
        {
            RebuildStyleBar();
        }
        if (State.AnnotationsVersion != Document.SavedVersion)
        {
            _autosave.Stop();
            _autosave.Start();
        }
    }

    private async void RecognizeText()
    {
        var lines = await TextRecognizer.RecognizeAsync(Document.Image.Bitmap, Document.Image.Scale);
        if (_closed) return;
        State.SetRecognizedLines(lines);
    }

    private void OnWordsPicked(int line, int first, int last)
    {
        var recognized = State.RecognizedLines[line];
        string text = recognized.TextFrom(first, last);
        var rect = recognized.RectFrom(first, last);
        double scale = Document.Image.Scale;
        var annotation = TextEditFactory.MakeTextEdit(text, rect, Document.Renderer.OriginalPixels, scale,
                                                      (t, r, colors) => TextRecognizer.LooksBold(t, r, colors, scale));
        _canvas.Interaction.BeginEditingNew(annotation, selectAll: true);
    }

    // MARK: Commands

    public void Undo()
    {
        _canvas.CommitTextEditing();
        State.Undo();
    }

    public void Redo()
    {
        _canvas.CommitTextEditing();
        State.Redo();
    }

    public bool CopyToClipboard()
    {
        _canvas.CommitTextEditing();
        using var image = Document.RenderExport();
        bool ok = ClipboardOutput.CopyImage(image, Document.Image.Scale);
        if (App.Settings.ShowConfirmation)
            Toast.Show(ok ? "Copied to clipboard" : "Couldn't copy — the clipboard is busy", Screen.FromControl(this), warning: !ok);
        return ok;
    }

    /// <summary>Writes the annotated image to its file (or a new file in the save folder).</summary>
    public string? Save()
    {
        _canvas.CommitTextEditing();
        var path = Document.ExportPath;
        var format = path is null ? App.Settings.ImageFormat : SettingsEnums.FormatForPath(path);
        try
        {
            using var image = Document.RenderExport();
            if (path is null)
                path = ImageIO.Save(image, Document.Image.Scale, App.Settings.SaveFolderPath, App.Settings.FilenamePrefix, Document.Image.Date, format);
            else
                ImageIO.Write(image, Document.Image.Scale, path, format);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            if (!App.IsSelfTest)
                MessageBox.Show(FindForm(), $"EasyScreen couldn't save the screenshot.\n\n{e.Message}", "Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }
        MarkExported(path);
        if (App.Settings.ShowConfirmation) Toast.Show($"Saved “{Path.GetFileName(path)}”", Screen.FromControl(this));
        return path;
    }

    public void SaveAs()
    {
        if (App.IsSelfTest) return;
        _canvas.CommitTextEditing();
        using var dialog = new SaveFileDialog
        {
            Title = "Save Screenshot As",
            Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg)|*.jpg;*.jpeg",
            FilterIndex = (Document.ExportPath is { } p ? SettingsEnums.FormatForPath(p) : App.Settings.ImageFormat) == ImageFormatKind.Jpeg ? 2 : 1,
            FileName = Path.GetFileNameWithoutExtension(Document.ExportPath) ?? FileNaming.BaseFilename(App.Settings.FilenamePrefix, Document.Image.Date),
            InitialDirectory = Document.ExportPath is { } existing ? Path.GetDirectoryName(existing) : App.Settings.SaveFolderPath,
            AddExtension = true,
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        var path = dialog.FileName;
        var format = dialog.FilterIndex == 2 ? ImageFormatKind.Jpeg : ImageFormatKind.Png;
        if (Path.GetExtension(path).Length == 0) path += "." + format.Extension();
        format = SettingsEnums.FormatForPath(path);
        try
        {
            using var image = Document.RenderExport();
            ImageIO.Write(image, Document.Image.Scale, path, format);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show(FindForm(), $"EasyScreen couldn't save the screenshot.\n\n{e.Message}", "Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        MarkExported(path);
        if (App.Settings.ShowConfirmation) Toast.Show($"Saved “{Path.GetFileName(path)}”", Screen.FromControl(this));
    }

    private void MarkExported(string path)
    {
        Document.ExportPath = path;
        State.ExportedChangeCount = State.ChangeCount;
        if (Document.LibraryId is { } id) App.Library.SetExportPath(id, path);
        TitleChanged?.Invoke();
    }

    public void ShowInExplorer()
    {
        if (App.IsSelfTest) return;
        string? path = Document.ExportPath is { } p && File.Exists(p) ? p
            : Document.LibraryId is { } id ? App.Library.Store.OriginalPath(id) : null;
        if (path is null) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    /// <summary>Writes the annotations (and a fresh thumbnail) to the library if they changed.</summary>
    public void SaveToLibrary()
    {
        _autosave.Stop();
        if (Document.LibraryId is not { } id || State.AnnotationsVersion == Document.SavedVersion) return;
        Document.SavedVersion = State.AnnotationsVersion;
        App.Library.SaveEdits(id, State.Annotations, Document.RenderExport());
    }

    /// <summary>Finishes typing and saves; call before the view goes away.</summary>
    public void PrepareToClose()
    {
        _canvas.CommitTextEditing();
        SaveToLibrary();
    }

    // MARK: Keyboard

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_canvas.IsEditingText) return base.ProcessCmdKey(ref msg, keyData);
        var key = keyData & Keys.KeyCode;
        var mods = keyData & Keys.Modifiers;
        bool ctrl = (mods & Keys.Control) != 0, shift = (mods & Keys.Shift) != 0, alt = (mods & Keys.Alt) != 0;

        if (ctrl && !alt)
        {
            switch (key)
            {
                case Keys.Z when shift: Redo(); return true;
                case Keys.Z: Undo(); return true;
                case Keys.Y: Redo(); return true;
                case Keys.C: CopyToClipboard(); return true;
                case Keys.S when shift: SaveAs(); return true;
                case Keys.S: Save(); return true;
                case Keys.D0 or Keys.NumPad0: _canvas.ZoomToActualSize(); return true;
                case Keys.D9 or Keys.NumPad9: _canvas.ZoomToFit(); return true;
                case Keys.Oemplus or Keys.Add: _canvas.ZoomBy(1.25); return true;
                case Keys.OemMinus or Keys.Subtract: _canvas.ZoomBy(1 / 1.25); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }
        if (alt) return base.ProcessCmdKey(ref msg, keyData);

        switch (key)
        {
            case Keys.Escape:
                if (_canvas.Interaction.IsGestureActive) _canvas.Interaction.CancelGesture();
                else if (State.SelectedId is not null) State.SelectedId = null;
                else BackRequested?.Invoke();
                return true;
            case Keys.Delete or Keys.Back:
                State.DeleteSelected();
                return true;
            case Keys.Enter when State.Selected is { IsText: true } text:
                _canvas.Interaction.BeginEditing(text.Id);
                return true;
            case Keys.Left or Keys.Right or Keys.Up or Keys.Down when State.SelectedId is not null:
            {
                double step = shift ? 10 : 1;
                double dx = key == Keys.Left ? -step : key == Keys.Right ? step : 0;
                double dy = key == Keys.Up ? -step : key == Keys.Down ? step : 0;
                State.Nudge(dx, dy);
                return true;
            }
        }
        if (!shift && key is >= Keys.A and <= Keys.Z)
        {
            char c = char.ToLowerInvariant((char)key);
            if (EditorTools.ForShortcut(c) is not null)
            {
                State.HandleToolShortcut(c);
                return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_closed)
        {
            _closed = true;
            _autosave.Dispose();
            State.Changed -= OnStateChanged;
            State.DefaultsChanged -= App.SaveSettings;
            _moreMenu.Dispose();
            _zoomMenu.Dispose();
            _fontMenu?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>The font picker menu: presets, a curated list and every installed font.</summary>
internal static class FontMenu
{
    public static ContextMenuStrip Build(string current, Action<string> choose, ContextMenuStrip? previous)
    {
        previous?.Dispose();
        var menu = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
        ToolStripMenuItem Item(string name, string label)
        {
            var item = new ToolStripMenuItem(label) { Checked = string.Equals(name, current, StringComparison.OrdinalIgnoreCase) };
            try { item.Font = new Font(FontResolver.Family(name), 10.5f, FontStyle.Regular, GraphicsUnit.Point); }
            catch (ArgumentException) { }
            item.Click += (_, _) => choose(name);
            return item;
        }
        foreach (var preset in AnnotationFonts.Presets) menu.Items.Add(Item(preset, preset));
        menu.Items.Add(new ToolStripSeparator());
        foreach (var name in AnnotationFonts.Curated.Where(FontResolver.IsInstalled)) menu.Items.Add(Item(name, name));
        menu.Items.Add(new ToolStripSeparator());
        var more = new ToolStripMenuItem("More fonts…");
        var all = FontResolver.InstalledFamilies();
        var isOther = !AnnotationFonts.IsPreset(current) && !AnnotationFonts.Curated.Contains(current, StringComparer.OrdinalIgnoreCase);
        if (isOther) more.Checked = true;
        foreach (var name in all)
        {
            var item = new ToolStripMenuItem(name) { Checked = string.Equals(name, current, StringComparison.OrdinalIgnoreCase) };
            var chosen = name;
            item.Click += (_, _) => choose(chosen);
            more.DropDownItems.Add(item);
        }
        if (more.DropDown is ToolStripDropDownMenu dropDown) dropDown.MaximumSize = new Size(360, 640);
        menu.Items.Add(more);
        return menu;
    }
}
