using System.Drawing.Drawing2D;
using EasyScreen.Editor;
using EasyScreen.Native;
using EasyScreen.Support;

namespace EasyScreen.Capture;

/// <summary>
/// Runs an interactive capture: every monitor is frozen, dimmed, outlined and labelled
/// ("Screenshot mode"). Drag to select (Shift = square, Alt = from the centre, Space moves the
/// selection), click a window to take it, click the desktop or press Enter for the whole screen,
/// Esc or right-click to cancel.
/// </summary>
internal sealed class CaptureSession
{
    private readonly List<CaptureOverlay> _overlays = [];
    private readonly List<MonitorSnapshot> _snapshots;
    private readonly Action<CapturedImage?> _completion;
    private bool _finished;

    private CaptureSession(List<MonitorSnapshot> snapshots, Action<CapturedImage?> completion)
    {
        _snapshots = snapshots;
        _completion = completion;
    }

    public static bool IsRunning { get; private set; }

    public static void Begin(Action<CapturedImage?> completion)
    {
        if (IsRunning)
        {
            completion(null);
            return;
        }
        IsRunning = true;
        var session = new CaptureSession(ScreenCapture.SnapshotAll(), completion);
        session.Show();
    }

    private void Show()
    {
        var cursor = Cursor.Position;
        foreach (var snapshot in _snapshots)
        {
            var overlay = new CaptureOverlay(snapshot, this);
            _overlays.Add(overlay);
            overlay.Show();
        }
        var active = _overlays.FirstOrDefault(o => o.Snapshot.Bounds.Contains(cursor)) ?? _overlays.FirstOrDefault();
        if (active is not null)
        {
            active.Activate();
            NativeMethods.SetForegroundWindow(active.Handle);
            active.Focus();
        }
    }

    public void Finish(MonitorSnapshot snapshot, Rectangle rect)
    {
        if (_finished) return;
        var image = new CapturedImage(ScreenCapture.Crop(snapshot.Image, rect), snapshot.Scale, DateTime.Now);
        End(image);
    }

    public void Cancel() => End(null);

    private void End(CapturedImage? image)
    {
        if (_finished) return;
        _finished = true;
        foreach (var overlay in _overlays) overlay.Close();
        foreach (var snapshot in _snapshots) snapshot.Dispose();
        IsRunning = false;
        _completion(image);
    }

    /// <summary>Lets the other monitors drop their crosshair when the mouse moves to a new one.</summary>
    public void MouseEntered(CaptureOverlay overlay)
    {
        foreach (var other in _overlays)
            if (other != overlay) other.ClearMouse();
    }
}

/// <summary>The overlay on one monitor.</summary>
internal sealed class CaptureOverlay : Form
{
    private const string BannerTitle = "Screenshot mode";
    private const string BannerDetail = "Drag to select · Click a window · ⏎ full screen · Esc to cancel";

    private readonly CaptureSession? _session;
    private readonly Bitmap _dimmed;
    private IntPtr _frozenBitmap, _dimmedBitmap, _frozenDc, _dimmedDc, _oldFrozen, _oldDimmed;

    private Point? _dragStart, _dragCurrent, _mouse, _moveAnchor;
    private bool _dragging, _spaceHeld;

    public CaptureOverlay(MonitorSnapshot snapshot, CaptureSession? session)
    {
        Snapshot = snapshot;
        _session = session;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        TopMost = true;
        KeyPreview = true;
        Bounds = snapshot.Bounds;
        Cursor = Cursors.Cross;
        BackColor = Color.Black;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque, true);

        _dimmed = new Bitmap(snapshot.Image);
        using (var g = Graphics.FromImage(_dimmed))
        using (var dim = new SolidBrush(Color.FromArgb((int)Math.Round(0.42 * 255), 0, 0, 0)))
            g.FillRectangle(dim, 0, 0, _dimmed.Width, _dimmed.Height);
    }

    public MonitorSnapshot Snapshot { get; }

    /// <summary>UI scale of this monitor (its DPI ÷ 96).</summary>
    private float S => (float)Snapshot.Scale;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_TOPMOST;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        try
        {
            _frozenDc = NativeMethods.CreateCompatibleDC(screenDc);
            _dimmedDc = NativeMethods.CreateCompatibleDC(screenDc);
        }
        finally
        {
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
        _frozenBitmap = Snapshot.Image.GetHbitmap();
        _dimmedBitmap = _dimmed.GetHbitmap();
        _oldFrozen = NativeMethods.SelectObject(_frozenDc, _frozenBitmap);
        _oldDimmed = NativeMethods.SelectObject(_dimmedDc, _dimmedBitmap);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // A window created on one monitor and moved to another may have been resized for its DPI.
        Bounds = Snapshot.Bounds;
        NativeMethods.SetWindowPos(Handle, NativeMethods.HWND_TOPMOST, Snapshot.Bounds.X, Snapshot.Bounds.Y,
                                   Snapshot.Bounds.Width, Snapshot.Bounds.Height, NativeMethods.SWP_SHOWWINDOW);
        var local = PointToClient(Cursor.Position);
        if (ClientRectangle.Contains(local)) _mouse = local;
        Invalidate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        // The overlay always covers its monitor exactly; never let Windows rescale it.
        e.Cancel = true;
        Bounds = Snapshot.Bounds;
    }

    // MARK: Geometry

    private Rectangle? Selection
    {
        get
        {
            if (_dragStart is not { } start || _dragCurrent is not { } current) return null;
            var r = Geo.SelectionRect(new PointD(start.X, start.Y), new PointD(current.X, current.Y),
                                      square: (ModifierKeys & Keys.Shift) != 0, fromCenter: (ModifierKeys & Keys.Alt) != 0);
            var rect = Rectangle.FromLTRB((int)Math.Round(r.MinX), (int)Math.Round(r.MinY), (int)Math.Round(r.MaxX), (int)Math.Round(r.MaxY));
            rect.Intersect(ClientRectangle);
            return rect;
        }
    }

    private Rectangle? HoveredWindow =>
        _dragging || _mouse is not { } m ? null : Snapshot.Windows.Cast<Rectangle?>().FirstOrDefault(w => w!.Value.Contains(m));

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, ClientSize.Width), Math.Clamp(p.Y, 0, ClientSize.Height));

    // MARK: Mouse

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Right)
        {
            if (_dragging)
            {
                _dragging = false;
                _dragStart = _dragCurrent = null;
                Invalidate();
            }
            else
            {
                _session?.Cancel();
            }
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        var p = Clamp(e.Location);
        _dragStart = _dragCurrent = p;
        _dragging = true;
        _mouse = p;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = Clamp(e.Location);
        if (_mouse is null) _session?.MouseEntered(this);
        if (_dragging && _spaceHeld && _moveAnchor is { } anchor && _dragStart is { } start && _dragCurrent is { } current)
        {
            // Space + drag moves the whole selection.
            var rect = Rectangle.FromLTRB(Math.Min(start.X, current.X), Math.Min(start.Y, current.Y), Math.Max(start.X, current.X), Math.Max(start.Y, current.Y));
            int dx = Math.Clamp(p.X - anchor.X, -rect.Left, ClientSize.Width - rect.Right);
            int dy = Math.Clamp(p.Y - anchor.Y, -rect.Top, ClientSize.Height - rect.Bottom);
            _dragStart = new Point(start.X + dx, start.Y + dy);
            _dragCurrent = new Point(current.X + dx, current.Y + dy);
            _moveAnchor = p;
        }
        else if (_dragging)
        {
            _dragCurrent = p;
        }
        _mouse = p;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_dragging || _dragStart is not { } start) return;
        var end = Clamp(e.Location);
        if (!_spaceHeld) _dragCurrent = end;
        _dragging = false;
        Capture = false;
        double distance = Math.Sqrt(Math.Pow(end.X - start.X, 2) + Math.Pow(end.Y - start.Y, 2));
        if (distance < 4 * S)
        {
            // A click takes the window under the cursor, or the whole screen on the desktop.
            var window = Snapshot.Windows.Cast<Rectangle?>().FirstOrDefault(w => w!.Value.Contains(start));
            _session?.Finish(Snapshot, window ?? ClientRectangle);
            return;
        }
        if (Selection is { Width: >= 2, Height: >= 2 } selection)
        {
            _session?.Finish(Snapshot, selection);
            return;
        }
        _dragStart = _dragCurrent = null;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging) ClearMouse();
    }

    public void ClearMouse()
    {
        if (_mouse is null || _dragging) return;
        _mouse = null;
        Invalidate();
    }

    // MARK: Keyboard

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData & Keys.KeyCode)
        {
            case Keys.Escape:
                _session?.Cancel();
                return true;
            case Keys.Enter:
                if (Selection is { Width: >= 2, Height: >= 2 } selection)
                {
                    _dragging = false;
                    _session?.Finish(Snapshot, selection);
                }
                else
                {
                    _session?.Finish(Snapshot, ClientRectangle);
                }
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Space && !_spaceHeld)
        {
            _spaceHeld = true;
            _moveAnchor = _mouse ?? _dragCurrent;
        }
        if (e.KeyCode is Keys.ShiftKey or Keys.Menu) Invalidate();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode == Keys.Space)
        {
            _spaceHeld = false;
            _moveAnchor = null;
        }
        if (e.KeyCode is Keys.ShiftKey or Keys.Menu) Invalidate();
    }

    // MARK: Drawing

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var clip = e.ClipRectangle;
        var selection = Selection is { Width: > 0, Height: > 0 } s ? s : (Rectangle?)null;
        var hovered = selection is null ? HoveredWindow : null;

        // Frozen screen, dimmed except for the selection (or the window under the mouse).
        var hdc = g.GetHdc();
        try
        {
            NativeMethods.BitBlt(hdc, clip.X, clip.Y, clip.Width, clip.Height, _dimmedDc, clip.X, clip.Y, NativeMethods.SRCCOPY);
            if ((selection ?? hovered) is { } hole)
            {
                var r = Rectangle.Intersect(hole, clip);
                if (r.Width > 0 && r.Height > 0)
                    NativeMethods.BitBlt(hdc, r.X, r.Y, r.Width, r.Height, _frozenDc, r.X, r.Y, NativeMethods.SRCCOPY);
            }
        }
        finally
        {
            g.ReleaseHdc(hdc);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var accent = Theme.Accent;

        if (hovered is { } window)
        {
            using var fill = new SolidBrush(Color.FromArgb(28, accent));
            g.FillRectangle(fill, window);
            using var pen = new Pen(accent, 2 * S);
            g.DrawRectangle(pen, RectangleF.Inflate(window, -1 * S, -1 * S).ToRect());
        }

        if (selection is { } sel)
        {
            g.SmoothingMode = SmoothingMode.None;
            using (var dark = new Pen(Color.FromArgb(150, 0, 0, 0), 1))
                g.DrawRectangle(dark, Rectangle.Inflate(sel, 1, 1) with { Width = sel.Width + 1, Height = sel.Height + 1 });
            using (var dashed = new Pen(Color.White, 1) { DashPattern = [4, 3] })
                g.DrawRectangle(dashed, sel.X, sel.Y, sel.Width - 1, sel.Height - 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float h = 7 * S;
            using var white = new SolidBrush(Color.White);
            using var border = new Pen(accent, Math.Max(1, S));
            foreach (var c in new[] { new PointF(sel.Left, sel.Top), new PointF(sel.Right, sel.Top), new PointF(sel.Left, sel.Bottom), new PointF(sel.Right, sel.Bottom) })
            {
                var r = new RectangleF(c.X - h / 2, c.Y - h / 2, h, h);
                Theme.FillRounded(g, Color.White, r, 3.5f * S / 2);
                using var path = Theme.RoundedRect(r, 3.5f * S / 2);
                g.DrawPath(border, path);
            }
            DrawSizePill(g, sel);
        }

        if (!_dragging && _mouse is { } m)
        {
            g.SmoothingMode = SmoothingMode.None;
            using var dark = new Pen(Color.FromArgb(110, 0, 0, 0), 1);
            using var light = new Pen(Color.FromArgb(200, 255, 255, 255), 1) { DashPattern = [3, 3] };
            g.DrawLine(dark, 0, m.Y, ClientSize.Width, m.Y);
            g.DrawLine(dark, m.X, 0, m.X, ClientSize.Height);
            g.DrawLine(light, 0, m.Y, ClientSize.Width, m.Y);
            g.DrawLine(light, m.X, 0, m.X, ClientSize.Height);
            g.SmoothingMode = SmoothingMode.AntiAlias;
        }

        // Accent border around the whole monitor.
        using (var border = new Pen(Color.FromArgb(217, accent), 4 * S))
            g.DrawRectangle(border, 2 * S, 2 * S, ClientSize.Width - 4 * S, ClientSize.Height - 4 * S);

        DrawBanner(g, selection);
        if (App.Settings.ShowMagnifier && _mouse is { } mouse) DrawLoupe(g, mouse);
    }

    private void DrawSizePill(Graphics g, Rectangle sel)
    {
        string text = $"{sel.Width} × {sel.Height}";
        var font = Theme.UiFont(12 * S, FontStyle.Bold);
        int w = Theme.MeasureText(text, font) + (int)(18 * S), h = (int)(22 * S);
        int x = sel.Right - w, y = sel.Bottom + (int)(8 * S);
        if (y + h > ClientSize.Height - 8 * S) y = sel.Bottom - h - (int)(8 * S);
        x = Math.Clamp(x, (int)(8 * S), Math.Max((int)(8 * S), ClientSize.Width - w - (int)(8 * S)));
        DrawPill(g, new Rectangle(x, y, w, h), text, font);
    }

    private static void DrawPill(Graphics g, Rectangle r, string text, Font font)
    {
        Theme.FillRounded(g, Color.FromArgb(191, 0, 0, 0), r, r.Height / 2f);
        Theme.DrawText(g, text, font, Color.White, r, TextFormatFlags.HorizontalCenter);
    }

    private void DrawBanner(Graphics g, Rectangle? selection)
    {
        var titleFont = Theme.UiFont(15 * S, FontStyle.Bold);
        var detailFont = Theme.UiFont(12.5f * S);
        float padH = 16 * S, padV = 10 * S, icon = 26 * S, gap = 12 * S;
        int titleH = TextRenderer.MeasureText(BannerTitle, titleFont).Height;
        int detailH = TextRenderer.MeasureText(BannerDetail, detailFont).Height;
        float textW = Math.Max(Theme.MeasureText(BannerTitle, titleFont), Theme.MeasureText(BannerDetail, detailFont));
        float w = padH * 2 + icon + gap + textW, h = padV * 2 + titleH + detailH;
        var r = new RectangleF((ClientSize.Width - w) / 2, 26 * S, w, h);
        // Step out of the way of the mouse / selection.
        var avoid = RectangleF.Inflate(r, 40 * S, 40 * S);
        if ((_mouse is { } m && avoid.Contains(m)) || (selection is { } s && avoid.IntersectsWith(s)))
            r.Y = ClientSize.Height - h - 40 * S;

        using (var path = Theme.RoundedRect(r, 14 * S))
        {
            using var fill = new SolidBrush(Color.FromArgb(204, 0, 0, 0));
            g.FillPath(fill, path);
            using var stroke = new Pen(Color.FromArgb(230, Theme.Accent), 1.5f * S);
            g.DrawPath(stroke, path);
        }
        var iconRect = new RectangleF(r.X + padH, r.Y + (h - icon) / 2, icon, icon);
        Icons.CaptureRegion(g, iconRect, ControlPaint.Light(Theme.Accent, 0.4f), S * 1.3f);
        float tx = iconRect.Right + gap;
        TextRenderer.DrawText(g, BannerTitle, titleFont, new Point((int)tx, (int)(r.Y + padV)), Color.White, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, BannerDetail, detailFont, new Point((int)tx, (int)(r.Y + padV + titleH + 2 * S)), Color.FromArgb(220, 255, 255, 255), TextFormatFlags.NoPadding);
    }

    private void DrawLoupe(Graphics g, Point mouse)
    {
        float diameter = 128 * S;
        int samplePixels = Math.Max(8, (int)Math.Round(16 * S));
        float zoom = diameter / samplePixels;
        float labelH = 22 * S;
        // Below-right of the cursor, flipped near the edges.
        float x = mouse.X + 24 * S, y = mouse.Y + 24 * S;
        if (x + diameter > ClientSize.Width - 8 * S) x = mouse.X - 24 * S - diameter;
        if (y + diameter + labelH + 6 * S > ClientSize.Height - 8 * S) y = mouse.Y - 24 * S - diameter - labelH - 6 * S;
        var loupe = new RectangleF(x, y, diameter, diameter);

        var state = g.Save();
        using (var clipPath = new GraphicsPath())
        {
            clipPath.AddEllipse(loupe);
            g.SetClip(clipPath);
        }
        g.Clear(Color.Black);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        var src = new Rectangle(mouse.X - samplePixels / 2, mouse.Y - samplePixels / 2, samplePixels, samplePixels);
        g.DrawImage(Snapshot.Image, loupe, src, GraphicsUnit.Pixel);
        var center = new RectangleF(loupe.X + (mouse.X - src.X) * zoom, loupe.Y + (mouse.Y - src.Y) * zoom, zoom, zoom);
        using (var marker = new Pen(Theme.Accent, 1.5f * S)) g.DrawRectangle(marker, center.X, center.Y, center.Width, center.Height);
        g.Restore(state);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var ring = new Pen(Color.White, 3 * S)) g.DrawEllipse(ring, loupe);
        using (var edge = new Pen(Color.FromArgb(90, 0, 0, 0), Math.Max(1, S))) g.DrawEllipse(edge, RectangleF.Inflate(loupe, 1.5f * S, 1.5f * S));

        string coords = $"{mouse.X}, {mouse.Y}";
        var font = Theme.UiFont(12 * S, FontStyle.Bold);
        int w = Theme.MeasureText(coords, font) + (int)(18 * S);
        DrawPill(g, new Rectangle((int)(loupe.X + (diameter - w) / 2), (int)(loupe.Bottom + 6 * S), w, (int)labelH), coords, font);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (_frozenDc != IntPtr.Zero)
        {
            NativeMethods.SelectObject(_frozenDc, _oldFrozen);
            NativeMethods.SelectObject(_dimmedDc, _oldDimmed);
            NativeMethods.DeleteObject(_frozenBitmap);
            NativeMethods.DeleteObject(_dimmedBitmap);
            NativeMethods.DeleteDC(_frozenDc);
            NativeMethods.DeleteDC(_dimmedDc);
            _frozenDc = _dimmedDc = IntPtr.Zero;
        }
        _dimmed.Dispose();
        base.OnFormClosed(e);
    }

    /// <summary>Self-test: pretend the user is part-way through dragging a selection.</summary>
    internal void SimulateSelection(Point start, Point current)
    {
        _dragStart = start;
        _dragCurrent = current;
        _dragging = true;
        _mouse = current;
    }
}

internal static class RectangleFExtensions
{
    public static Rectangle ToRect(this RectangleF r) => Rectangle.Round(r);
}
