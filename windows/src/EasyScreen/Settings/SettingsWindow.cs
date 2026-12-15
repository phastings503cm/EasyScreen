using System.Diagnostics;
using EasyScreen.Native;
using EasyScreen.Support;

namespace EasyScreen.Settings;

/// <summary>Settings: after-capture actions, saving, library, feedback, start at sign-in, shortcuts, about.</summary>
internal sealed class SettingsWindow : Form
{
    private readonly TableLayoutPanel _layout;
    private readonly Panel _scroller;
    private readonly Label _noActionsWarning;
    private readonly Label _shortcutStatus;
    private readonly TextBox _folder;
    private readonly Dictionary<HotkeyAction, ShortcutRecorder> _recorders = new();
    private bool _loading;

    public SettingsWindow()
    {
        Text = "EasyScreen Settings";
        Icon = App.Icon;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        KeyPreview = true;

        // The rows scroll if the screen is shorter than the window (sized in OnLoad).
        _scroller = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        _layout = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(16, 8, 16, 12),
            Location = Point.Empty,
        };
        _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170));
        _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 380));
        _scroller.Controls.Add(_layout);
        Controls.Add(_scroller);

        var s = App.Settings;
        _loading = true;

        // After capture
        Section("After capturing");
        Row("", Check("Open in the editor", s.OpenEditor, v => s.OpenEditor = v));
        Row("", Check("Copy to the clipboard", s.CopyToClipboard, v => s.CopyToClipboard = v));
        Row("", Check("Save to a folder", s.SaveToFolder, v => s.SaveToFolder = v));
        _noActionsWarning = new Label
        {
            AutoSize = true,
            ForeColor = Theme.Danger,
            Text = "Nothing happens after a capture except adding it to the library.",
            Margin = new Padding(3, 0, 3, 6),
        };
        Row("", _noActionsWarning);

        _folder = new TextBox { ReadOnly = true, Width = 270, Text = s.SaveFolderPath, Margin = new Padding(3, 4, 6, 3) };
        var choose = new Button { Text = "Choose…", AutoSize = true };
        choose.Click += (_, _) => ChooseFolder();
        var folderRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        folderRow.Controls.Add(_folder);
        folderRow.Controls.Add(choose);
        Row("Save to:", folderRow);
        Row("Format:", Combo(Enum.GetValues<ImageFormatKind>(), f => f.Title(), s.ImageFormat, v => s.ImageFormat = v));
        var prefix = new TextBox { Width = 200, Text = s.FilenamePrefix };
        var example = new Label { AutoSize = true, ForeColor = Theme.SecondaryText, Margin = new Padding(3, 0, 3, 6) };
        void UpdateExample() => example.Text = $"e.g. “{FileNaming.BaseFilename(s.FilenamePrefix, DateTime.Now)}.{s.ImageFormat.Extension()}”";
        prefix.TextChanged += (_, _) =>
        {
            s.FilenamePrefix = prefix.Text;
            UpdateExample();
            Changed();
        };
        UpdateExample();
        Row("File name prefix:", prefix);
        Row("", example);

        // Library
        Section("Editor & library");
        Row("Open screenshots in:", Combo(Enum.GetValues<EditorPresentation>(), p => p.Title(), s.EditorPresentation, v => s.EditorPresentation = v));
        Row("Keep screenshots:", Combo(Enum.GetValues<LibraryRetention>(), r => r.Title(), s.LibraryRetention, v =>
        {
            s.LibraryRetention = v;
            App.Library.ApplyRetention();
        }));
        var libraryButtons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        var openFolder = new Button { Text = "Open Library Folder", AutoSize = true };
        openFolder.Click += (_, _) => OpenFolder(App.Library.Store.Root);
        var deleteAll = new Button { Text = "Delete All Screenshots…", AutoSize = true };
        deleteAll.Click += (_, _) => DeleteAll();
        libraryButtons.Controls.Add(openFolder);
        libraryButtons.Controls.Add(deleteAll);
        Row("", libraryButtons);

        // Feedback
        Section("Feedback");
        Row("", Check("Play a sound", s.PlaySound, v => s.PlaySound = v));
        Row("", Check("Show a confirmation (“Copied to clipboard”)", s.ShowConfirmation, v => s.ShowConfirmation = v));
        Row("", Check("Show the magnifier while selecting", s.ShowMagnifier, v => s.ShowMagnifier = v));

        Section("General");
        var startup = new CheckBox { Text = "Start EasyScreen when I sign in", AutoSize = true, Checked = StartupRegistration.IsEnabled };
        startup.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            if (!StartupRegistration.SetEnabled(startup.Checked)) startup.Checked = StartupRegistration.IsEnabled;
            s.HasConfiguredLoginItem = true;
            Changed();
        };
        Row("", startup);

        // Shortcuts
        Section("Keyboard shortcuts");
        foreach (var action in HotkeyActions.All)
        {
            var recorder = new ShortcutRecorder { Combo = s.GetHotkey(action), Width = 200, Margin = new Padding(3, 3, 3, 3) };
            var a = action;
            recorder.ComboChanged += combo =>
            {
                s.SetHotkey(a, combo);
                foreach (var (other, r) in _recorders) r.Combo = s.GetHotkey(other);
                Changed();
            };
            recorder.Rejected += message => _shortcutStatus!.Text = message;
            _recorders[action] = recorder;
            Row(action.Title() + ":", recorder);
        }
        _shortcutStatus = new Label { AutoSize = true, ForeColor = Theme.SecondaryText, MaximumSize = new Size(380, 0), Margin = new Padding(3, 2, 3, 2) };
        Row("", _shortcutStatus);
        var reset = new Button { Text = "Reset to Defaults", AutoSize = true };
        reset.Click += (_, _) =>
        {
            s.ResetHotkeys();
            foreach (var (action, r) in _recorders) r.Combo = s.GetHotkey(action);
            Changed();
        };
        Row("", reset);

        // About
        Section("About");
        var about = new LinkLabel { AutoSize = true, Text = $"EasyScreen {App.Version} for Windows · {App.RepositoryUrl}" };
        about.LinkArea = new LinkArea(about.Text.IndexOf(App.RepositoryUrl, StringComparison.Ordinal), App.RepositoryUrl.Length);
        about.LinkClicked += (_, _) => OpenUrl(App.RepositoryUrl);
        Row("", about);
        Row("", new Label { AutoSize = true, ForeColor = Theme.SecondaryText, Text = "Copyright © 2026 Patrick Hastings. MIT License." });

        _loading = false;
        UpdateWarnings();
        if (HotkeyManager.Current is { } hotkeys) hotkeys.RegistrationChanged += UpdateWarnings;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Fit the content, but never taller than the screen.
        var preferred = _layout.GetPreferredSize(Size.Empty);
        var area = Screen.FromControl(this).WorkingArea;
        int scrollbar = SystemInformation.VerticalScrollBarWidth;
        int height = Math.Min(preferred.Height, area.Height - 60);
        ClientSize = new Size(preferred.Width + (height < preferred.Height ? scrollbar : 0), height);
        Location = new Point(area.X + (area.Width - Width) / 2, area.Y + Math.Max(0, (area.Height - Height) / 2));
    }

    private void Section(string title)
    {
        var label = new Label
        {
            Text = title,
            UseMnemonic = false, // "Editor & library" keeps its ampersand
            AutoSize = true,
            Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold),
            Margin = new Padding(0, _layout.RowCount == 0 ? 4 : 16, 0, 6),
        };
        _layout.Controls.Add(label, 0, _layout.RowCount);
        _layout.SetColumnSpan(label, 2);
        _layout.RowCount++;
    }

    private void Row(string label, Control control)
    {
        if (label.Length > 0)
            _layout.Controls.Add(new Label { Text = label, UseMnemonic = false, AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(3, 6, 6, 3) }, 0, _layout.RowCount);
        control.Anchor = AnchorStyles.Left;
        _layout.Controls.Add(control, 1, _layout.RowCount);
        _layout.RowCount++;
    }

    private CheckBox Check(string text, bool value, Action<bool> set)
    {
        var box = new CheckBox { Text = text, AutoSize = true, Checked = value, Margin = new Padding(3, 2, 3, 2) };
        box.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            set(box.Checked);
            Changed();
        };
        return box;
    }

    private ComboBox Combo<T>(IReadOnlyList<T> values, Func<T, string> title, T current, Action<T> set) where T : struct, Enum
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
        foreach (var v in values) combo.Items.Add(title(v));
        combo.SelectedIndex = Math.Max(0, values.ToList().IndexOf(current));
        combo.SelectedIndexChanged += (_, _) =>
        {
            if (_loading || combo.SelectedIndex < 0) return;
            set(values[combo.SelectedIndex]);
            Changed();
        };
        return combo;
    }

    private void Changed()
    {
        App.SaveSettings();
        UpdateWarnings();
    }

    private void UpdateWarnings()
    {
        _noActionsWarning.Visible = App.Settings.HasNoActions;
        if (HotkeyManager.Current is { Failed.Count: > 0 } hotkeys)
        {
            var names = hotkeys.Failed.Select(a => App.Settings.GetHotkey(a)?.DisplayString ?? a.Title());
            _shortcutStatus.ForeColor = Theme.Danger;
            _shortcutStatus.Text = $"{string.Join(", ", names)} couldn't be registered — another app is already using it. Choose a different shortcut.";
        }
        else if (_shortcutStatus.ForeColor == Theme.Danger)
        {
            _shortcutStatus.ForeColor = Theme.SecondaryText;
            _shortcutStatus.Text = "";
        }
        if (_shortcutStatus.Text.Length == 0)
            _shortcutStatus.Text = "Click a shortcut, then press the keys. Backspace clears it; Esc cancels.";
    }

    private void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Choose where EasyScreen saves screenshots",
            UseDescriptionForTitle = true,
            SelectedPath = App.Settings.SaveFolderPath,
            ShowNewFolderButton = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        App.Settings.SaveFolderPath = dialog.SelectedPath;
        _folder.Text = dialog.SelectedPath;
        Changed();
    }

    private void DeleteAll()
    {
        var keeping = App.Library.Items.Where(i => App.Library.IsOpen(i.Id)).Select(i => i.Id).ToHashSet();
        int count = App.Library.Items.Count - keeping.Count;
        if (count == 0) return;
        var answer = MessageBox.Show(this,
            $"Move {count} screenshot{(count == 1 ? "" : "s")} from the EasyScreen library to the Recycle Bin? Files you saved elsewhere aren't affected.",
            "Delete All Screenshots", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer == DialogResult.OK) App.Library.Delete(App.Library.Items.Select(i => i.Id).Where(id => !keeping.Contains(id)).ToList());
    }

    private static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = false });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException) { }
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && ActiveControl is not ShortcutRecorder { IsRecording: true })
        {
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (HotkeyManager.Current is { } hotkeys) hotkeys.RegistrationChanged -= UpdateWarnings;
        App.FlushSettings();
        base.OnFormClosed(e);
    }
}

/// <summary>
/// Click, then press a shortcut. Backspace / Delete clears it, Esc cancels. A combination needs
/// Ctrl, Alt or Win (Shift alone isn't enough) unless it is an F-key or Print Screen.
/// </summary>
internal sealed class ShortcutRecorder : Control
{
    private HotkeyCombo? _combo;
    private bool _recording;
    private string? _partial;

    public ShortcutRecorder()
    {
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        TabStop = true;
        Height = 28;
        Cursor = Cursors.Hand;
    }

    public HotkeyCombo? Combo
    {
        get => _combo;
        set
        {
            _combo = value;
            Invalidate();
        }
    }

    public bool IsRecording => _recording;

    /// <summary>A new combination (or null when cleared).</summary>
    public event Action<HotkeyCombo?>? ComboChanged;

    /// <summary>A pressed combination can't be used; the message says why.</summary>
    public event Action<string>? Rejected;

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        StopRecording();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (!_recording) StartRecording();
    }

    private void StartRecording()
    {
        _recording = true;
        _partial = null;
        HotkeyManager.Current?.Suspend();
        Invalidate();
    }

    private void StopRecording()
    {
        if (!_recording) return;
        _recording = false;
        _partial = null;
        HotkeyManager.Current?.Resume();
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => _recording || base.IsInputKey(keyData);

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        // While recording, every key (including Tab, Enter, Alt combinations) belongs to the recorder.
        if (_recording && msg.Msg is 0x0100 or 0x0104)
        {
            HandleKey(keyData);
            return true;
        }
        if (!_recording && keyData is Keys.Enter or Keys.Space)
        {
            StartRecording();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        // Print Screen only sends key-up to applications.
        if (_recording && e.KeyCode == Keys.PrintScreen) HandleKey(e.KeyData);
        else if (_recording && HotkeyCombo.IsModifierKey((int)e.KeyCode))
        {
            _partial = ModifierText(CurrentModifiers(Keys.None));
            Invalidate();
        }
    }

    private static HotkeyModifiers CurrentModifiers(Keys keyData)
    {
        var mods = HotkeyModifiers.None;
        var m = keyData & Keys.Modifiers;
        if (m == Keys.None) m = ModifierKeys;
        if ((m & Keys.Control) != 0) mods |= HotkeyModifiers.Control;
        if ((m & Keys.Alt) != 0) mods |= HotkeyModifiers.Alt;
        if ((m & Keys.Shift) != 0) mods |= HotkeyModifiers.Shift;
        if (NativeMethods.IsWinKeyDown) mods |= HotkeyModifiers.Win;
        return mods;
    }

    private static string ModifierText(HotkeyModifiers mods)
    {
        var parts = new List<string>();
        if (mods.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        if (mods.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (mods.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        return parts.Count == 0 ? "" : string.Join("+", parts) + "+";
    }

    private void HandleKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        var mods = CurrentModifiers(keyData);
        if (mods == HotkeyModifiers.None && key == Keys.Escape)
        {
            StopRecording();
            return;
        }
        if (mods == HotkeyModifiers.None && key is Keys.Back or Keys.Delete)
        {
            _combo = null;
            StopRecording();
            ComboChanged?.Invoke(null);
            return;
        }
        if (HotkeyCombo.IsModifierKey((int)key) || key is Keys.LWin or Keys.RWin || key == Keys.None)
        {
            _partial = ModifierText(mods);
            Invalidate();
            return;
        }
        var combo = new HotkeyCombo((int)key, mods);
        if (!combo.IsValidGlobalHotkey)
        {
            Rejected?.Invoke($"{combo.DisplayString} can't be used: add Ctrl, Alt or Win (only F-keys and Print Screen work on their own).");
            _partial = null;
            Invalidate();
            return;
        }
        _combo = combo;
        StopRecording();
        ComboChanged?.Invoke(combo);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        g.Clear(Parent?.BackColor ?? Color.White);
        float s = DeviceDpi / 96f;
        var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
        Theme.FillRounded(g, _recording ? Color.FromArgb(20, Theme.Accent) : Color.FromArgb(246, 246, 246), r, 5 * s);
        Theme.StrokeRounded(g, _recording || Focused ? Theme.Accent : Theme.Border, _recording ? 1.6f * s : 1, r, 5 * s);
        string text;
        Color color;
        if (_recording)
        {
            text = string.IsNullOrEmpty(_partial) ? "Type a shortcut…" : _partial;
            color = Theme.Accent;
        }
        else if (_combo is { } c)
        {
            text = c.DisplayString;
            color = Theme.Text;
        }
        else
        {
            text = "Click to record";
            color = Theme.SecondaryText;
        }
        Theme.DrawText(g, text, Font, color, Rectangle.Inflate(ClientRectangle, -(int)(8 * s), 0), TextFormatFlags.HorizontalCenter);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) StopRecording();
        base.Dispose(disposing);
    }
}
