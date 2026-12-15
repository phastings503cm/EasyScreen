using EasyScreen.Editor;
using EasyScreen.Native;
using EasyScreen.Support;

namespace EasyScreen.Library;

/// <summary>The main window: the screenshot library, or the editor for one screenshot ("‹ Library" goes back).</summary>
internal sealed class MainWindow : Form
{
    private readonly Panel _libraryPanel;
    private readonly BarControl _header;
    private readonly LibraryGrid _grid;
    private readonly ContextMenuStrip _itemMenu = new();
    private EditorView? _editor;

    public MainWindow()
    {
        Text = "EasyScreen";
        Icon = App.Icon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Theme.WindowBackground;
        KeyPreview = true;

        float s = NativeMethods.DpiForPoint(Cursor.Position) / 96f;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var size = new Size(Math.Min((int)(1140 * s), area.Width - 40), Math.Min((int)(780 * s), area.Height - 40));
        Bounds = new Rectangle(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height);
        MinimumSize = new Size(Math.Min((int)(1000 * s), area.Width), Math.Min((int)(600 * s), area.Height));

        _grid = new LibraryGrid { Dock = DockStyle.Fill };
        _grid.ItemActivated += id => App.Controller?.OpenEditor(id);
        _grid.ItemContextMenu += ShowItemMenu;
        _header = new BarControl(54, Theme.BarBackground);
        _header.SetItems(HeaderItems());
        _libraryPanel = new Panel { Dock = DockStyle.Fill };
        _libraryPanel.Controls.Add(_grid);
        _libraryPanel.Controls.Add(_header);
        Controls.Add(_libraryPanel);
        App.Library.Changed += UpdateHeader;
    }

    public EditorView? Editor => _editor;
    public LibraryGrid Grid => _grid;
    internal BarControl Header => _header;

    private IEnumerable<BarItem> HeaderItems()
    {
        yield return new LabelItem(() => "Library", bold: true, secondary: false);
        yield return new LabelItem(() => App.Library.Items.Count switch
        {
            0 => "",
            1 => "1 screenshot",
            var n => $"{n} screenshots",
        });
        yield return new SpacerItem();
        yield return new ButtonItem
        {
            Icon = Icons.CaptureRegion,
            Text = () => "Capture Region",
            Accent = true,
            Tooltip = App.Settings.GetHotkey(HotkeyAction.CaptureRegion) is { } c ? $"Capture part of the screen ({c.DisplayString})" : "Capture part of the screen",
            Click = () => App.Controller?.CaptureRegion(),
        };
        yield return new ButtonItem { Text = () => "Full Screen", Tooltip = "Capture the screen under the mouse", Click = () => App.Controller?.CaptureFullScreen() };
        yield return new ButtonItem { Icon = Icons.OpenImage, Text = () => "Open Image…", Tooltip = "Edit an image file", Click = () => App.Controller?.OpenImage(this) };
        yield return new SeparatorItem();
        yield return new ButtonItem { Icon = Icons.Gear, Tooltip = "Settings", Click = () => App.Controller?.ShowSettings(), MinWidth = 34 };
    }

    private void UpdateHeader()
    {
        _header.PerformLayoutItems();
        _header.Invalidate();
    }

    private void ShowItemMenu(Guid id, Point location)
    {
        _itemMenu.Items.Clear();
        _itemMenu.Items.Add("Open", null, (_, _) => App.Controller?.OpenEditor(id));
        _itemMenu.Items.Add("Open in New Window", null, (_, _) => App.Controller?.OpenEditor(id, forceNewWindow: true));
        _itemMenu.Items.Add(new ToolStripSeparator());
        _itemMenu.Items.Add("Copy", null, (_, _) => App.Controller?.CopyItem(id));
        _itemMenu.Items.Add("Show in Explorer", null, (_, _) => App.Controller?.ShowItemInExplorer(id));
        _itemMenu.Items.Add(new ToolStripSeparator());
        var delete = new ToolStripMenuItem("Delete (Move to Recycle Bin)", null, (_, _) => App.Controller?.DeleteItems([id], this))
        {
            Enabled = !App.Library.IsOpen(id),
        };
        _itemMenu.Items.Add(delete);
        _itemMenu.Show(_grid, location);
    }

    // MARK: Library ⇄ editor

    /// <summary>Shows <paramref name="document"/> in this window (closing any other screenshot first).</summary>
    public void ShowEditor(EditorDocument document)
    {
        CloseEditor();
        var view = new EditorView(document, showLibraryButton: true);
        view.BackRequested += ShowLibrary;
        view.TitleChanged += UpdateTitle;
        _editor = view;
        SuspendLayout();
        Controls.Add(view);
        _libraryPanel.Visible = false;
        view.BringToFront();
        ResumeLayout();
        UpdateTitle();
        view.Canvas.Focus();
    }

    public void ShowLibrary()
    {
        CloseEditor();
        _libraryPanel.Visible = true;
        _grid.Rebuild();
        _grid.Focus();
        UpdateTitle();
    }

    private void CloseEditor()
    {
        if (_editor is not { } view) return;
        _editor = null;
        view.PrepareToClose();
        Controls.Remove(view);
        var document = view.Document;
        view.Dispose();
        document.Dispose();
    }

    private void UpdateTitle() => Text = _editor is { } view ? $"{view.Document.Title} — EasyScreen" : "EasyScreen";

    public void ShowAndActivate()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        NativeMethods.SetForegroundWindow(Handle);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_editor is null)
        {
            switch (keyData)
            {
                case Keys.Control | Keys.O:
                    App.Controller?.OpenImage(this);
                    return true;
                case Keys.Control | Keys.Oemcomma:
                    App.Controller?.ShowSettings();
                    return true;
                case Keys.Control | Keys.W:
                    Close();
                    return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        CloseEditor();
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            App.Library.Changed -= UpdateHeader;
            _itemMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>A screenshot in its own window (the "separate windows" setting or "Open in New Window").</summary>
internal sealed class EditorWindow : Form
{
    public EditorWindow(EditorDocument document)
    {
        Icon = App.Icon;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        KeyPreview = true;
        float s = NativeMethods.DpiForPoint(Cursor.Position) / 96f;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        var canvas = document.State.CanvasSize;
        // Fit the screenshot, but on small screens (where the preferred minimum
        // is larger than the screen allows) the screen wins.
        int width = (int)Fit(canvas.Width * s + 80 * s, 1000 * s, area.Width * 0.88);
        int height = (int)Fit(canvas.Height * s + 190 * s, 600 * s, area.Height * 0.9);
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        Bounds = new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
        MinimumSize = new Size(Math.Min((int)(1000 * s), area.Width), Math.Min((int)(560 * s), area.Height));

        View = new EditorView(document, showLibraryButton: false);
        View.BackRequested += Close;
        View.TitleChanged += UpdateTitle;
        Controls.Add(View);
        UpdateTitle();
    }

    public EditorView View { get; }
    public Guid? LibraryId => View.LibraryId;

    private void UpdateTitle() => Text = $"{View.Document.Title} — EasyScreen";

    /// <summary><paramref name="value"/> kept within [min, max]; when min exceeds max (a small screen), max wins.</summary>
    internal static double Fit(double value, double min, double max) => Math.Min(Math.Max(value, Math.Min(min, max)), max);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        View.Canvas.Focus();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        View.PrepareToClose();
        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        var document = View.Document;
        View.Dispose();
        document.Dispose();
        base.OnFormClosed(e);
    }
}
