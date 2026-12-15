using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using EasyScreen.Rendering;
using EasyScreen.Support;

namespace EasyScreen.Editor;

/// <summary>
/// Shows the screenshot with its annotations at the current zoom and turns mouse input into
/// <see cref="CanvasInteraction"/> calls. Text is typed into an inline text box on top.
/// </summary>
internal sealed class EditorCanvas : ScrollableControl
{
    private const int MarginLogical = 28;
    private readonly EditorDocument _doc;
    private readonly InlineTextBox _textBox;
    private readonly ContextMenuStrip _contextMenu = new();

    private Bitmap? _prefix, _composite, _display;
    private IReadOnlyList<Annotation> _prefixList = [];
    private IReadOnlyList<Annotation>? _compositeList;
    private Guid? _compositeEditing;
    private double _displayZoom = -1;
    private bool _displayStale = true;

    private double _zoom = 1;
    private bool _fit = true;
    private bool _mouseDown;
    private bool _suppressTextSync;

    public EditorCanvas(EditorDocument doc)
    {
        _doc = doc;
        Interaction = new CanvasInteraction(doc.State);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                 ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.UnderPage;
        AutoScroll = true;
        TabStop = true;

        _textBox = new InlineTextBox { Visible = false };
        _textBox.TextChanged += (_, _) =>
        {
            if (_suppressTextSync) return;
            Interaction.UpdateEditingText(_textBox.Text.Replace("\r\n", "\n"));
        };
        _textBox.Finished += () =>
        {
            Interaction.CommitTextEditing();
            Focus();
        };
        Controls.Add(_textBox);

        Interaction.EditTextRequested += (id, selectAll) => ShowTextEditor(id, selectAll);
        Interaction.TextEditingEnded += HideTextEditor;
        Interaction.RedrawRequested += Invalidate;
        doc.State.Changed += OnStateChanged;
    }

    public CanvasInteraction Interaction { get; }
    public EditorState State => _doc.State;

    private float UiScale => DeviceDpi / 96f;

    /// <summary>Zoom where 1 = one point per device-independent pixel ("actual size").</summary>
    public double Zoom => _zoom;

    private double PixelsPerPoint => _zoom * UiScale;

    // MARK: Layout & zoom

    private Size ContentSize
    {
        get
        {
            int margin = (int)(MarginLogical * UiScale);
            var canvas = State.CanvasSize;
            return new Size((int)Math.Ceiling(canvas.Width * PixelsPerPoint) + margin * 2,
                            (int)Math.Ceiling(canvas.Height * PixelsPerPoint) + margin * 2);
        }
    }

    /// <summary>Top-left of the image in client coordinates.</summary>
    private PointF ImageOrigin
    {
        get
        {
            int margin = (int)(MarginLogical * UiScale);
            var content = ContentSize;
            float x = content.Width < ClientSize.Width ? (ClientSize.Width - content.Width) / 2f : AutoScrollPosition.X;
            float y = content.Height < ClientSize.Height ? (ClientSize.Height - content.Height) / 2f : AutoScrollPosition.Y;
            return new PointF(x + margin, y + margin);
        }
    }

    public PointD ToCanvas(Point client)
    {
        var o = ImageOrigin;
        return new PointD((client.X - o.X) / PixelsPerPoint, (client.Y - o.Y) / PixelsPerPoint);
    }

    public PointF ToClient(PointD p)
    {
        var o = ImageOrigin;
        return new PointF((float)(o.X + p.X * PixelsPerPoint), (float)(o.Y + p.Y * PixelsPerPoint));
    }

    private RectangleF ToClient(RectD r)
    {
        var a = ToClient(new PointD(r.MinX, r.MinY));
        var b = ToClient(new PointD(r.MaxX, r.MaxY));
        return RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
    }

    private double FitZoom()
    {
        int margin = (int)(MarginLogical * UiScale);
        var canvas = State.CanvasSize;
        if (canvas.Width <= 0 || canvas.Height <= 0 || ClientSize.Width <= 0) return 1;
        double zx = (ClientSize.Width - margin * 2) / (canvas.Width * UiScale);
        double zy = (ClientSize.Height - margin * 2) / (canvas.Height * UiScale);
        return Math.Clamp(Math.Min(1, Math.Min(zx, zy)), 0.05, 1);
    }

    public void ZoomToFit()
    {
        _fit = true;
        ApplyZoom(FitZoom(), null);
    }

    public void ZoomToActualSize() => SetZoom(1, null);

    public void ZoomBy(double factor, Point? anchor = null) => SetZoom(_zoom * factor, anchor);

    public void SetZoom(double zoom, Point? anchor)
    {
        _fit = false;
        ApplyZoom(Math.Clamp(zoom, 0.05, 8), anchor);
    }

    private void ApplyZoom(double zoom, Point? anchor)
    {
        var anchorClient = anchor ?? new Point(ClientSize.Width / 2, ClientSize.Height / 2);
        var anchorCanvas = ToCanvas(anchorClient);
        _zoom = zoom;
        Interaction.Magnification = _zoom;
        AutoScrollMinSize = ContentSize;
        // Keep the point under the mouse (or the centre) where it was.
        var content = ContentSize;
        int margin = (int)(MarginLogical * UiScale);
        int sx = (int)(anchorCanvas.X * PixelsPerPoint + margin - anchorClient.X);
        int sy = (int)(anchorCanvas.Y * PixelsPerPoint + margin - anchorClient.Y);
        AutoScrollPosition = new Point(Math.Clamp(sx, 0, Math.Max(0, content.Width - ClientSize.Width)),
                                       Math.Clamp(sy, 0, Math.Max(0, content.Height - ClientSize.Height)));
        _displayStale = true;
        ZoomChanged?.Invoke();
        LayoutTextEditor();
        Invalidate();
    }

    public event Action? ZoomChanged;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (_fit && IsHandleCreated) ApplyZoom(FitZoom(), null);
        else LayoutTextEditor();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyZoom(_fit ? FitZoom() : _zoom, null);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ApplyZoom(_fit ? FitZoom() : _zoom, null);
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        LayoutTextEditor();
        Invalidate();
    }

    // MARK: Rendering

    private void OnStateChanged()
    {
        if (Interaction.EditingId is { } id && State.Find(id) is null)
            Interaction.CancelTextEditing();
        LayoutTextEditor();
        Invalidate();
    }

    /// <summary>The image with every annotation, at full resolution. Unchanged leading annotations are cached.</summary>
    private Bitmap Composite()
    {
        var list = State.Annotations;
        var editing = Interaction.EditingId;
        if (_composite is not null && ReferenceEquals(list, _compositeList) && editing == _compositeEditing) return _composite;

        var renderer = _doc.Renderer;
        int p = 0;
        while (p < list.Count && p < _prefixList.Count && ReferenceEquals(list[p], _prefixList[p]) && list[p].Id != editing) p++;
        if (_prefix is null || p < _prefixList.Count)
        {
            _prefix?.Dispose();
            var head = list.Take(p).ToList();
            _prefix = renderer.Render(head);
            _prefixList = head;
        }
        // Grow the cached prefix to "everything but the last annotation" when those didn't change
        // since the last frame (e.g. a shape was added), so drawing the newest one stays cheap.
        int target = list.Count - 1;
        var previous = _compositeList;
        if (target > p && previous is not null && previous.Count >= target &&
            Enumerable.Range(p, target - p).All(k => ReferenceEquals(previous[k], list[k]) && list[k].Id != editing))
        {
            var head = list.Take(target).ToList();
            renderer.Draw(_prefix, head, p, null);
            _prefixList = head;
            p = target;
        }

        _composite ??= new Bitmap(_prefix.Width, _prefix.Height, PixelFormat.Format32bppArgb);
        CopyPixels(_prefix, _composite);
        renderer.Draw(_composite, list, p, editing);
        _compositeList = list;
        _compositeEditing = editing;
        _displayStale = true;
        return _composite;
    }

    private static void CopyPixels(Bitmap source, Bitmap target)
    {
        var rect = new Rectangle(0, 0, source.Width, source.Height);
        var src = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var dst = target.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                long bytes = (long)src.Stride * source.Height;
                Buffer.MemoryCopy((void*)src.Scan0, (void*)dst.Scan0, bytes, bytes);
            }
        }
        finally
        {
            source.UnlockBits(src);
            target.UnlockBits(dst);
        }
    }

    /// <summary>The composite scaled to the current zoom (cached; only rebuilt when either changes).</summary>
    private Bitmap? DisplayBitmap(Bitmap composite, Size size)
    {
        if (size.Width <= 0 || size.Height <= 0) return null;
        if (_display is not null && !_displayStale && _displayZoom == PixelsPerPoint && _display.Size == size) return _display;
        if (_display is null || _display.Size != size)
        {
            _display?.Dispose();
            _display = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
        }
        using (var g = Graphics.FromImage(_display))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = size.Width < composite.Width ? InterpolationMode.HighQualityBilinear : InterpolationMode.Bilinear;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attributes = new ImageAttributes();
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(composite, new Rectangle(Point.Empty, size), 0, 0, composite.Width, composite.Height, GraphicsUnit.Pixel, attributes);
        }
        _displayZoom = PixelsPerPoint;
        _displayStale = false;
        return _display;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var composite = Composite();
        var origin = ImageOrigin;
        var canvas = State.CanvasSize;
        var size = new Size((int)Math.Round(canvas.Width * PixelsPerPoint), (int)Math.Round(canvas.Height * PixelsPerPoint));
        var imageRect = new Rectangle((int)Math.Round(origin.X), (int)Math.Round(origin.Y), size.Width, size.Height);

        // Page shadow.
        for (int i = 3; i >= 1; i--)
            using (var shadow = new SolidBrush(Color.FromArgb(10 * (4 - i), 0, 0, 0)))
                g.FillRectangle(shadow, Rectangle.Inflate(imageRect with { Y = imageRect.Y + 1 }, i, i));

        // Explicit source/destination rectangles: DrawImageUnscaled would rescale by the bitmap's DPI.
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingMode = CompositingMode.SourceCopy;
        var visible = Rectangle.Intersect(imageRect, e.ClipRectangle);
        if (visible.Width > 0 && visible.Height > 0)
        {
            var source = new Rectangle(visible.X - imageRect.X, visible.Y - imageRect.Y, visible.Width, visible.Height);
            if (size == composite.Size)
                g.DrawImage(composite, visible, source, GraphicsUnit.Pixel);
            else if (DisplayBitmap(composite, size) is { } display)
                g.DrawImage(display, visible, source, GraphicsUnit.Pixel);
        }
        g.CompositingMode = CompositingMode.SourceOver;
        g.PixelOffsetMode = PixelOffsetMode.Default;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        DrawTextOverlays(g);
        DrawSelection(g);
    }

    private void DrawTextOverlays(Graphics g)
    {
        if (State.Tool != EditorTool.EditText || Interaction.IsEditingText) return;
        float s = UiScale;
        if (Interaction.PickStart is { } start && Interaction.PickCurrent is { } current && start.Line < State.RecognizedLines.Count)
        {
            var rect = ToClient(State.RecognizedLines[start.Line].RectFrom(start.Word, current.Word));
            using var brush = new SolidBrush(Color.FromArgb(70, Theme.Accent));
            using var pen = new Pen(Theme.Accent, 1.5f * s);
            var r = RectangleF.Inflate(rect, 2 * s, 2 * s);
            g.FillRectangle(brush, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            return;
        }
        // Faint outlines show what can be edited; the word under the mouse is highlighted.
        using (var faint = new Pen(Color.FromArgb(70, Theme.Accent), Math.Max(1, s)))
            foreach (var line in State.RecognizedLines)
                foreach (var word in line.Words)
                {
                    var r = RectangleF.Inflate(ToClient(word.Rect), 1.5f * s, 1.5f * s);
                    g.DrawRectangle(faint, r.X, r.Y, r.Width, r.Height);
                }
        if (Interaction.HoverWord is { } hover && hover.Line < State.RecognizedLines.Count)
        {
            var r = RectangleF.Inflate(ToClient(State.RecognizedLines[hover.Line].Words[hover.Word].Rect), 2 * s, 2 * s);
            using var brush = new SolidBrush(Color.FromArgb(60, Theme.Accent));
            using var pen = new Pen(Theme.Accent, 1.5f * s);
            g.FillRectangle(brush, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }
    }

    private void DrawSelection(Graphics g)
    {
        if (State.Selected is not { } selected) return;
        float s = UiScale;
        if (selected.Shape is not ArrowShape)
        {
            var bounds = selected.Shape switch
            {
                TextShape t => AnnotationGeometry.TextFrame(t.Box),
                StepShape st => AnnotationGeometry.StepFrame(st.Marker),
                HighlightPenShape => AnnotationGeometry.Bounds(selected),
                _ => AnnotationGeometry.Bounds(selected),
            };
            var r = RectangleF.Inflate(ToClient(bounds), 3 * s, 3 * s);
            using var pen = new Pen(Theme.Accent, 1.2f * s) { DashPattern = [4, 3] };
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
        }
        if (Interaction.IsEditingText) return;
        float radius = 5 * s;
        using var fill = new SolidBrush(Color.White);
        using var border = new Pen(Theme.Accent, 1.6f * s);
        foreach (var (_, point) in AnnotationGeometry.Handles(selected))
        {
            var c = ToClient(point);
            var r = new RectangleF(c.X - radius, c.Y - radius, radius * 2, radius * 2);
            g.FillEllipse(fill, r);
            g.DrawEllipse(border, r);
        }
    }

    // MARK: Mouse

    private static InputModifiers Modifiers() =>
        new((ModifierKeys & Keys.Shift) != 0, (ModifierKeys & Keys.Alt) != 0);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var p = ToCanvas(e.Location);
        if (e.Button == MouseButtons.Right)
        {
            if (Interaction.IsGestureActive)
            {
                Interaction.CancelGesture();
                _mouseDown = false;
                Capture = false;
                return;
            }
            ShowContextMenu(e.Location, p);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        bool wasEditing = Interaction.IsEditingText;
        Interaction.MouseDown(p, e.Clicks, Modifiers());
        // A click that only finished typing doesn't start a gesture.
        _mouseDown = !wasEditing;
        Capture = _mouseDown;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = ToCanvas(e.Location);
        if (_mouseDown && (e.Button & MouseButtons.Left) != 0)
        {
            Interaction.MouseDrag(p, Modifiers());
            AutoScrollNear(e.Location);
            return;
        }
        if (Interaction.MouseMove(p)) Invalidate();
        UpdateCursor(p);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_mouseDown || e.Button != MouseButtons.Left) return;
        _mouseDown = false;
        Capture = false;
        Interaction.MouseUp(ToCanvas(e.Location));
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Interaction.MouseExit();
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _mouseDown)
        {
            _mouseDown = false;
            Interaction.CancelGesture();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if ((ModifierKeys & Keys.Control) != 0)
        {
            ZoomBy(e.Delta > 0 ? 1.15 : 1 / 1.15, e.Location);
            return;
        }
        if ((ModifierKeys & Keys.Shift) != 0 && HorizontalScroll.Visible)
        {
            var pos = AutoScrollPosition;
            AutoScrollPosition = new Point(-pos.X - e.Delta, -pos.Y);
            LayoutTextEditor();
            Invalidate();
            return;
        }
        base.OnMouseWheel(e);
        LayoutTextEditor();
        Invalidate();
    }

    private void AutoScrollNear(Point client)
    {
        int edge = (int)(16 * UiScale);
        int dx = client.X < edge ? -20 : client.X > ClientSize.Width - edge ? 20 : 0;
        int dy = client.Y < edge ? -20 : client.Y > ClientSize.Height - edge ? 20 : 0;
        if (dx == 0 && dy == 0) return;
        var pos = AutoScrollPosition;
        AutoScrollPosition = new Point(-pos.X + dx, -pos.Y + dy);
        Invalidate();
    }

    private void UpdateCursor(PointD p)
    {
        if (Interaction.HandleHit(p) is { } hit)
        {
            Cursor = hit.Handle.Kind == HandleKind.Corner
                ? (hit.Handle.Corner is 0 or 3 ? Cursors.SizeNWSE : Cursors.SizeNESW)
                : Cursors.SizeAll;
            return;
        }
        switch (State.Tool)
        {
            case EditorTool.Select:
                Cursor = Interaction.TopmostHit(p, includeInterior: true) is not null ? Cursors.SizeAll : Cursors.Default;
                break;
            case EditorTool.Text:
                Cursor = Interaction.TopmostHit(p, false, a => a.IsText) is not null ? Cursors.SizeAll : Cursors.IBeam;
                break;
            case EditorTool.EditText:
                Cursor = Interaction.HoverWord is not null ? Cursors.IBeam : Cursors.Default;
                break;
            case EditorTool.Step:
                Cursor = Interaction.TopmostHit(p, true, a => a.IsStep) is not null ? Cursors.SizeAll : Cursors.Cross;
                break;
            default:
                Cursor = Cursors.Cross;
                break;
        }
    }

    private void ShowContextMenu(Point client, PointD p)
    {
        var hit = Interaction.TopmostHit(p, includeInterior: true);
        if (hit is null) return;
        State.SelectedId = hit.Id;
        _contextMenu.Items.Clear();
        if (hit.IsText)
            _contextMenu.Items.Add("Edit Text", null, (_, _) => Interaction.BeginEditing(hit.Id));
        _contextMenu.Items.Add("Bring to Front", null, (_, _) => State.BringToFront(hit.Id));
        _contextMenu.Items.Add(new ToolStripSeparator());
        _contextMenu.Items.Add("Delete", null, (_, _) => State.Remove(hit.Id));
        _contextMenu.Show(this, client);
    }

    // MARK: Inline text editing

    public bool IsEditingText => Interaction.IsEditingText;

    /// <summary>The text box shown while typing into a text annotation (the self-test types into it).</summary>
    internal TextBox InlineEditor => _textBox;

    private void ShowTextEditor(Guid id, bool selectAll)
    {
        if (State.Find(id)?.TextBox is not { } box) return;
        _suppressTextSync = true;
        _textBox.Text = box.Text.Replace("\n", "\r\n");
        _suppressTextSync = false;
        _textBox.Visible = true;
        LayoutTextEditor();
        _textBox.Focus();
        if (selectAll) _textBox.SelectAll();
        else _textBox.Select(_textBox.TextLength, 0);
        Invalidate();
    }

    private void HideTextEditor()
    {
        if (!_textBox.Visible) return;
        bool hadFocus = _textBox.Focused;
        _textBox.Visible = false;
        if (hadFocus) Focus();
        Invalidate();
    }

    public void CommitTextEditing()
    {
        if (Interaction.IsEditingText) Interaction.CommitTextEditing();
    }

    private void LayoutTextEditor()
    {
        if (!_textBox.Visible || Interaction.EditingId is not { } id || State.Find(id) is not { } annotation || annotation.TextBox is not { } box)
            return;
        double ppp = PixelsPerPoint;
        var font = FontResolver.Create(box.FontName, (float)Math.Max(1, box.FontSize * ppp), box.IsBold, box.IsItalic);
        if (_textBox.Font.Name != font.Name || Math.Abs(_textBox.Font.Size - font.Size) > 0.01 || _textBox.Font.Style != font.Style)
        {
            var old = _textBox.Font;
            _textBox.Font = font;
            if (!ReferenceEquals(old, Font)) old.Dispose();
        }
        else
        {
            font.Dispose();
        }
        var color = Theme.ToColor(annotation.Color with { A = 255 });
        var background = box.HasBackground
            ? Theme.ToColor(box.BackgroundColor with { A = 255 })
            : Theme.ToColor(TextStyle.OutlineColor(annotation.Color) with { A = 255 });
        if (_textBox.ForeColor != color) _textBox.ForeColor = color;
        if (_textBox.BackColor != background) _textBox.BackColor = background;

        var rect = ToClient(AnnotationGeometry.TextRect(box));
        var measured = TextRenderer.MeasureText(_textBox.Text.Length == 0 ? " " : _textBox.Text + " ", _textBox.Font, Size.Empty, TextFormatFlags.NoPadding);
        int width = (int)Math.Ceiling(Math.Max(rect.Width, measured.Width) + _textBox.Font.Size);
        int height = (int)Math.Ceiling(Math.Max(rect.Height, measured.Height) + 2);
        var bounds = new Rectangle((int)Math.Floor(rect.X) - 1, (int)Math.Floor(rect.Y) - 1, width, height);
        if (_textBox.Bounds != bounds) _textBox.Bounds = bounds;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _doc.State.Changed -= OnStateChanged;
            _prefix?.Dispose();
            _composite?.Dispose();
            _display?.Dispose();
            _contextMenu.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>The text box used to type into a text annotation: Enter finishes, Shift+Enter adds a line, Esc finishes.</summary>
internal sealed class InlineTextBox : TextBox
{
    public InlineTextBox()
    {
        Multiline = true;
        AcceptsReturn = true;
        AcceptsTab = false;
        WordWrap = false;
        BorderStyle = BorderStyle.None;
        ScrollBars = ScrollBars.None;
    }

    public event Action? Finished;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        switch (keyData)
        {
            case Keys.Enter:
            case Keys.Escape:
                Finished?.Invoke();
                return true;
            case Keys.Shift | Keys.Enter:
                SelectedText = "\r\n";
                return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
