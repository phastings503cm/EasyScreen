using System.Drawing.Drawing2D;
using EasyScreen.Support;

namespace EasyScreen.Editor;

/// <summary>A custom-drawn toolbar row: a list of <see cref="BarItem"/>s laid out left to right.</summary>
internal sealed class BarControl : Control
{
    private readonly List<BarItem> _items = [];
    private readonly ToolTip _toolTip = new() { InitialDelay = 450, ReshowDelay = 100, ShowAlways = true };
    private BarItem? _hover, _pressed;
    private string? _shownTip;
    private readonly int _logicalHeight;

    public BarControl(int logicalHeight, Color background)
    {
        _logicalHeight = logicalHeight;
        BackColor = background;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        // Clicking the bar never takes focus away from the canvas / text being typed.
        SetStyle(ControlStyles.Selectable, false);
        TabStop = false;
        Dock = DockStyle.Top;
        Height = logicalHeight;
    }

    public float UiScale => DeviceDpi / 96f;

    public bool DrawBottomBorder { get; set; } = true;

    /// <summary>True while an item (e.g. a slider) is being dragged; rebuilding then would lose the drag.</summary>
    public bool IsTracking => _pressed is not null;

    public IReadOnlyList<BarItem> Items => _items;

    public void SetItems(IEnumerable<BarItem> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _hover = null;
        _pressed = null;
        PerformLayoutItems();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Height = (int)Math.Round(_logicalHeight * UiScale);
        // Items set before the handle existed couldn't be measured, and at 100 %
        // scaling the height above doesn't change (so no OnResize follows): lay
        // them out now or the bar stays blank until the window is resized.
        PerformLayoutItems();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Height = (int)Math.Round(_logicalHeight * UiScale);
        PerformLayoutItems();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        PerformLayoutItems();
    }

    public void PerformLayoutItems()
    {
        if (!IsHandleCreated) return;
        float s = UiScale;
        using var g = CreateGraphics();
        int padding = (int)(10 * s), gap = (int)(4 * s);
        var visible = _items.Where(i => i.IsVisible).ToList();
        var widths = visible.Select(i => i.IsFlexible ? 0 : i.Measure(g, s)).ToList();
        int fixedTotal = widths.Sum() + gap * Math.Max(0, visible.Count - 1) + padding * 2;
        int flexCount = visible.Count(i => i.IsFlexible);
        int flex = flexCount > 0 ? Math.Max(0, (Width - fixedTotal) / flexCount) : 0;
        int x = padding;
        for (int i = 0; i < visible.Count; i++)
        {
            int w = visible[i].IsFlexible ? flex : widths[i];
            int h = visible[i].Height(s, Height);
            visible[i].Bounds = new Rectangle(x, (Height - h) / 2, w, h);
            x += w + gap;
        }
        foreach (var hidden in _items.Where(i => !i.IsVisible)) hidden.Bounds = Rectangle.Empty;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        float s = UiScale;
        if (DrawBottomBorder)
            using (var pen = new Pen(Theme.Border, 1))
                g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        foreach (var item in _items)
        {
            if (!item.IsVisible || item.Bounds.Width <= 0) continue;
            var state = new ItemState(item == _hover && item.IsEnabled, item == _pressed, item.IsEnabled);
            var clip = g.Save();
            g.SetClip(Rectangle.Inflate(item.Bounds, 2, 2));
            item.Paint(g, s, state);
            g.Restore(clip);
        }
    }

    private BarItem? ItemAt(Point p) => _items.LastOrDefault(i => i.IsVisible && i.IsInteractive && i.Bounds.Contains(p));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressed is not null)
        {
            _pressed.OnDrag(e.Location, this);
            Invalidate();
            return;
        }
        var item = ItemAt(e.Location);
        if (item != _hover)
        {
            _hover = item;
            Cursor = item?.IsEnabled == true ? Cursors.Hand : Cursors.Default;
            var tip = item?.Tooltip;
            if (tip != _shownTip)
            {
                _shownTip = tip;
                _toolTip.SetToolTip(this, tip ?? "");
            }
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is not null)
        {
            _hover = null;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var item = ItemAt(e.Location);
        if (item is null || !item.IsEnabled) return;
        _pressed = item;
        Capture = true;
        item.OnPress(e.Location, this);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_pressed is not { } item) return;
        _pressed = null;
        Capture = false;
        bool inside = item.Bounds.Contains(e.Location);
        item.OnRelease(e.Location, inside, this);
        Invalidate();
        ReleasedAfterTracking?.Invoke();
    }

    /// <summary>Raised after a press / drag ends (the owner may rebuild items it deferred).</summary>
    public event Action? ReleasedAfterTracking;

    protected override void Dispose(bool disposing)
    {
        if (disposing) _toolTip.Dispose();
        base.Dispose(disposing);
    }
}

internal readonly record struct ItemState(bool Hover, bool Pressed, bool Enabled);

/// <summary>One element of a <see cref="BarControl"/>.</summary>
internal abstract class BarItem
{
    public Rectangle Bounds { get; set; }
    public string? Tooltip { get; init; }
    public Func<bool>? Visible { get; init; }
    public Func<bool>? Enabled { get; init; }
    public bool IsVisible => Visible?.Invoke() ?? true;
    public bool IsEnabled => Enabled?.Invoke() ?? true;
    public virtual bool IsInteractive => true;
    public virtual bool IsFlexible => false;

    public abstract int Measure(Graphics g, float s);
    public virtual int Height(float s, int barHeight) => (int)(30 * s);
    public abstract void Paint(Graphics g, float s, ItemState state);
    public virtual void OnPress(Point p, BarControl bar) { }
    public virtual void OnDrag(Point p, BarControl bar) { }
    public virtual void OnRelease(Point p, bool inside, BarControl bar) { }

    protected static void PaintBackground(Graphics g, Rectangle r, float s, ItemState state, bool selected = false)
    {
        if (selected) Theme.FillRounded(g, Color.FromArgb(40, Theme.Accent), r, 6 * s);
        if (state.Pressed) Theme.FillRounded(g, Theme.Pressed, r, 6 * s);
        else if (state.Hover) Theme.FillRounded(g, Theme.Hover, r, 6 * s);
    }
}

internal sealed class SpacerItem : BarItem
{
    public override bool IsInteractive => false;
    public override bool IsFlexible => true;
    public override int Measure(Graphics g, float s) => 0;
    public override void Paint(Graphics g, float s, ItemState state) { }
}

internal sealed class SeparatorItem : BarItem
{
    public override bool IsInteractive => false;
    public override int Measure(Graphics g, float s) => (int)(9 * s);
    public override void Paint(Graphics g, float s, ItemState state)
    {
        using var pen = new Pen(Theme.Border, Math.Max(1, s));
        float x = Bounds.X + Bounds.Width / 2f;
        g.DrawLine(pen, x, Bounds.Y + 4 * s, x, Bounds.Bottom - 4 * s);
    }
}

internal sealed class LabelItem(Func<string> text, bool bold = false, bool secondary = true, int minWidth = 0) : BarItem
{
    public override bool IsInteractive => false;
    private Font Font(float s) => Theme.UiFont(12.5f * s, bold ? FontStyle.Bold : FontStyle.Regular);
    public override int Measure(Graphics g, float s) => Math.Max((int)(minWidth * s), Theme.MeasureText(text(), Font(s)) + (int)(2 * s));
    public override void Paint(Graphics g, float s, ItemState state) =>
        Theme.DrawText(g, text(), Font(s), secondary ? Theme.SecondaryText : Theme.Text, Bounds);
}

/// <summary>A button with an icon and/or text; optionally shows a checked (selected) state.</summary>
internal sealed class ButtonItem : BarItem
{
    public Action<Graphics, RectangleF, Color, float>? Icon { get; init; }
    public Func<string>? Text { get; init; }
    public FontStyle TextStyle { get; init; } = FontStyle.Regular;
    public string? TextFamily { get; init; }
    public Func<bool>? Checked { get; init; }
    public Action? Click { get; init; }
    public bool Accent { get; init; }
    public bool Danger { get; init; }
    public int MinWidth { get; init; }

    private Font Font(float s) => Theme.UiFont(13 * s, Accent ? FontStyle.Bold | TextStyle : TextStyle, TextFamily ?? "Segoe UI");

    public override int Measure(Graphics g, float s)
    {
        int w = (int)(8 * s);
        if (Icon is not null) w += (int)(20 * s);
        if (Text?.Invoke() is { Length: > 0 } text) w += Theme.MeasureText(text, Font(s)) + (int)((Icon is null ? 6 : 10) * s);
        else w += (int)(6 * s);
        return Math.Max(w, (int)(MinWidth * s));
    }

    public override void Paint(Graphics g, float s, ItemState state)
    {
        bool isChecked = Checked?.Invoke() ?? false;
        var r = Bounds;
        Color fg;
        if (Accent)
        {
            var fill = state.Enabled ? Theme.Accent : Color.FromArgb(120, Theme.Accent);
            if (state.Pressed) fill = ControlPaint.Dark(fill, 0.1f);
            else if (state.Hover) fill = ControlPaint.Light(fill, 0.15f);
            Theme.FillRounded(g, fill, r, 6 * s);
            fg = Color.White;
        }
        else
        {
            PaintBackground(g, r, s, state, isChecked);
            fg = !state.Enabled ? Theme.DisabledText : Danger ? Theme.Danger : isChecked ? Theme.Accent : Theme.Text;
        }
        string? text = Text?.Invoke();
        float x = r.X + 4 * s;
        if (Icon is not null)
        {
            float iconLeft = string.IsNullOrEmpty(text) ? r.X + (r.Width - 20 * s) / 2 : x + 2 * s;
            var iconRect = new RectangleF(iconLeft, r.Y + (r.Height - 20 * s) / 2, 20 * s, 20 * s);
            Icon(g, iconRect, fg, s);
            x = iconRect.Right + 4 * s;
        }
        if (!string.IsNullOrEmpty(text))
        {
            var textRect = Icon is null ? r : Rectangle.FromLTRB((int)x, r.Y, r.Right - (int)(4 * s), r.Bottom);
            Theme.DrawText(g, text, Font(s), fg, textRect, Icon is null ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
        }
    }

    public override void OnRelease(Point p, bool inside, BarControl bar)
    {
        if (inside) Click?.Invoke();
    }
}

/// <summary>A colour swatch (circle) that is ringed when selected.</summary>
internal sealed class SwatchItem(Func<Rgba> color, Func<bool> selected, Action click) : BarItem
{
    public override int Measure(Graphics g, float s) => (int)(24 * s);
    public override int Height(float s, int barHeight) => (int)(24 * s);

    public override void Paint(Graphics g, float s, ItemState state)
    {
        var r = new RectangleF(Bounds.X + 3 * s, Bounds.Y + 3 * s, Bounds.Width - 6 * s, Bounds.Height - 6 * s);
        if (selected())
        {
            using var ring = new Pen(Theme.Accent, 2 * s);
            g.DrawEllipse(ring, RectangleF.Inflate(r, 2.5f * s, 2.5f * s));
        }
        else if (state.Hover)
        {
            using var ring = new Pen(Theme.Border, 1.5f * s);
            g.DrawEllipse(ring, RectangleF.Inflate(r, 2.5f * s, 2.5f * s));
        }
        using (var brush = new SolidBrush(Theme.ToColor(color())))
            g.FillEllipse(brush, r);
        using var edge = new Pen(Color.FromArgb(50, 0, 0, 0), Math.Max(1, s));
        g.DrawEllipse(edge, r);
    }

    public override void OnRelease(Point p, bool inside, BarControl bar)
    {
        if (inside) click();
    }
}

/// <summary>The "custom colour" wheel: shows the current colour inside a rainbow ring.</summary>
internal sealed class ColorWheelItem(Func<Rgba> current, Func<bool> isCustom, Action click) : BarItem
{
    public override int Measure(Graphics g, float s) => (int)(24 * s);
    public override int Height(float s, int barHeight) => (int)(24 * s);

    public override void Paint(Graphics g, float s, ItemState state)
    {
        var r = new RectangleF(Bounds.X + 2 * s, Bounds.Y + 2 * s, Bounds.Width - 4 * s, Bounds.Height - 4 * s);
        if (isCustom())
        {
            using var ring = new Pen(Theme.Accent, 2 * s);
            g.DrawEllipse(ring, RectangleF.Inflate(r, 1.5f * s, 1.5f * s));
        }
        Color[] colors = [Color.Red, Color.Orange, Color.Yellow, Color.LimeGreen, Color.DeepSkyBlue, Color.Blue, Color.MediumPurple, Color.Magenta];
        for (int i = 0; i < colors.Length; i++)
        {
            using var brush = new SolidBrush(colors[i]);
            g.FillPie(brush, r.X, r.Y, r.Width, r.Height, i * 45 - 90, 46);
        }
        var inner = RectangleF.Inflate(r, -4 * s, -4 * s);
        using (var white = new SolidBrush(Color.White)) g.FillEllipse(white, RectangleF.Inflate(inner, 1 * s, 1 * s));
        using (var brush = new SolidBrush(Theme.ToColor(current()))) g.FillEllipse(brush, inner);
    }

    public override void OnRelease(Point p, bool inside, BarControl bar)
    {
        if (inside) click();
    }
}

/// <summary>A horizontal slider with a value label after it.</summary>
internal sealed class SliderItem : BarItem
{
    public required Func<double> Value { get; init; }
    public required Action<double> SetValue { get; init; }
    public required Func<(double Min, double Max)> Range { get; init; }
    public Func<double, string>? Format { get; init; }
    public string? Caption { get; init; }
    public double Step { get; init; } = 1;
    public int TrackWidth { get; init; } = 96;

    private Font Font(float s) => Theme.UiFont(12.5f * s);

    private int CaptionWidth(float s) => Caption is null ? 0 : Theme.MeasureText(Caption, Font(s)) + (int)(6 * s);
    private int ValueWidth(float s) => Format is null ? 0 : (int)(40 * s);

    public override int Measure(Graphics g, float s) => CaptionWidth(s) + (int)(TrackWidth * s) + ValueWidth(s) + (int)(8 * s);

    private RectangleF Track(float s) =>
        new(Bounds.X + CaptionWidth(s) + 8 * s, Bounds.Y + Bounds.Height / 2f - 2 * s, TrackWidth * s - 16 * s, 4 * s);

    public override void Paint(Graphics g, float s, ItemState state)
    {
        if (Caption is not null)
            Theme.DrawText(g, Caption, Font(s), Theme.SecondaryText, new Rectangle(Bounds.X, Bounds.Y, CaptionWidth(s), Bounds.Height));
        var track = Track(s);
        var (min, max) = Range();
        double fraction = max > min ? Math.Clamp((Value() - min) / (max - min), 0, 1) : 0;
        Theme.FillRounded(g, Color.FromArgb(40, 0, 0, 0), track, 2 * s);
        var filled = track with { Width = (float)(track.Width * fraction) };
        Theme.FillRounded(g, state.Enabled ? Theme.Accent : Theme.DisabledText, filled, 2 * s);
        float knob = 15 * s;
        var knobRect = new RectangleF(track.X + filled.Width - knob / 2, track.Y + track.Height / 2 - knob / 2, knob, knob);
        using (var shadow = new SolidBrush(Color.FromArgb(state.Pressed ? 60 : 36, 0, 0, 0)))
            g.FillEllipse(shadow, knobRect with { Y = knobRect.Y + 1 * s });
        using (var white = new SolidBrush(Color.White)) g.FillEllipse(white, knobRect);
        using (var edge = new Pen(Color.FromArgb(state.Hover ? 90 : 50, 0, 0, 0), Math.Max(1, s))) g.DrawEllipse(edge, knobRect);
        if (Format is not null)
        {
            var valueRect = new Rectangle(Bounds.Right - ValueWidth(s), Bounds.Y, ValueWidth(s), Bounds.Height);
            Theme.DrawText(g, Format(Value()), Font(s), Theme.Text, valueRect);
        }
    }

    private void Track(Point p, float s)
    {
        var track = Track(s);
        var (min, max) = Range();
        double fraction = Math.Clamp((p.X - track.X) / Math.Max(1, track.Width), 0, 1);
        double value = min + fraction * (max - min);
        if (Step > 0) value = Math.Round(value / Step) * Step;
        value = Math.Clamp(value, min, max);
        if (value != Value()) SetValue(value);
    }

    public override void OnPress(Point p, BarControl bar) => Track(p, bar.UiScale);
    public override void OnDrag(Point p, BarControl bar) => Track(p, bar.UiScale);
}

/// <summary>A segmented control (one of several options).</summary>
internal sealed class SegmentedItem(IReadOnlyList<string> options, Func<int> selected, Action<int> select) : BarItem
{
    private int _pressedIndex = -1;
    private Font Font(float s) => Theme.UiFont(12.5f * s);
    private int SegmentWidth(float s) => options.Max(o => Theme.MeasureText(o, Font(s))) + (int)(20 * s);
    public override int Measure(Graphics g, float s) => SegmentWidth(s) * options.Count + (int)(4 * s);
    public override int Height(float s, int barHeight) => (int)(28 * s);

    public override void Paint(Graphics g, float s, ItemState state)
    {
        Theme.FillRounded(g, Color.FromArgb(22, 0, 0, 0), Bounds, 7 * s);
        int w = SegmentWidth(s);
        int current = selected();
        for (int i = 0; i < options.Count; i++)
        {
            var r = new RectangleF(Bounds.X + 2 * s + i * w, Bounds.Y + 2 * s, w, Bounds.Height - 4 * s);
            if (i == current)
            {
                Theme.FillRounded(g, Color.FromArgb(30, 0, 0, 0), r with { Y = r.Y + 0.8f * s }, 5.5f * s);
                Theme.FillRounded(g, Color.White, r, 5.5f * s);
            }
            Theme.DrawText(g, options[i], Theme.UiFont(12.5f * s, i == current ? FontStyle.Bold : FontStyle.Regular),
                           state.Enabled ? Theme.Text : Theme.DisabledText, Rectangle.Round(r), TextFormatFlags.HorizontalCenter);
        }
    }

    private int IndexAt(Point p, float s) => Math.Clamp((int)((p.X - Bounds.X - 2 * s) / SegmentWidth(s)), 0, options.Count - 1);

    public override void OnPress(Point p, BarControl bar) => _pressedIndex = IndexAt(p, bar.UiScale);

    public override void OnRelease(Point p, bool inside, BarControl bar)
    {
        if (inside && IndexAt(p, bar.UiScale) == _pressedIndex) select(_pressedIndex);
        _pressedIndex = -1;
    }
}

/// <summary>"Caption  [−] value [+]".</summary>
internal sealed class StepperItem(string caption, Func<int> value, Action<int> change) : BarItem
{
    private int _pressedSide;
    private Font Font(float s) => Theme.UiFont(12.5f * s);
    private int CaptionWidth(float s) => Theme.MeasureText(caption, Font(s)) + (int)(6 * s);
    public override int Measure(Graphics g, float s) => CaptionWidth(s) + (int)(92 * s);
    public override int Height(float s, int barHeight) => (int)(28 * s);

    private RectangleF Box(float s) => new(Bounds.X + CaptionWidth(s), Bounds.Y, 92 * s, Bounds.Height);

    public override void Paint(Graphics g, float s, ItemState state)
    {
        Theme.DrawText(g, caption, Font(s), Theme.SecondaryText, new Rectangle(Bounds.X, Bounds.Y, CaptionWidth(s), Bounds.Height));
        var box = Box(s);
        Theme.FillRounded(g, Color.FromArgb(22, 0, 0, 0), box, 7 * s);
        float side = 28 * s;
        var minus = new RectangleF(box.X, box.Y, side, box.Height);
        var plus = new RectangleF(box.Right - side, box.Y, side, box.Height);
        if (state.Pressed && _pressedSide != 0) Theme.FillRounded(g, Theme.Pressed, _pressedSide < 0 ? minus : plus, 7 * s);
        using (var pen = new Pen(Theme.Text, 1.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            float cy = box.Y + box.Height / 2;
            g.DrawLine(pen, minus.X + side / 2 - 5 * s, cy, minus.X + side / 2 + 5 * s, cy);
            g.DrawLine(pen, plus.X + side / 2 - 5 * s, cy, plus.X + side / 2 + 5 * s, cy);
            g.DrawLine(pen, plus.X + side / 2, cy - 5 * s, plus.X + side / 2, cy + 5 * s);
        }
        Theme.DrawText(g, value().ToString(System.Globalization.CultureInfo.CurrentCulture), Theme.UiFont(13 * s, FontStyle.Bold),
                       Theme.Text, Rectangle.Round(new RectangleF(minus.Right, box.Y, box.Width - side * 2, box.Height)), TextFormatFlags.HorizontalCenter);
    }

    public override void OnPress(Point p, BarControl bar)
    {
        var box = Box(bar.UiScale);
        float side = 28 * bar.UiScale;
        _pressedSide = p.X < box.X + side ? -1 : p.X > box.Right - side ? 1 : 0;
    }

    public override void OnRelease(Point p, bool inside, BarControl bar)
    {
        if (inside && _pressedSide != 0) change(_pressedSide);
        _pressedSide = 0;
    }
}

/// <summary>A button showing a value with a ▾ that opens a menu below it.</summary>
internal sealed class DropdownItem(Func<string> text, Func<ContextMenuStrip> menu, int minWidth = 0) : BarItem
{
    public Func<string?>? FontFamilyForText { get; init; }

    private Font Font(float s) => Theme.UiFont(13 * s);

    public override int Measure(Graphics g, float s) =>
        Math.Max((int)(minWidth * s), Theme.MeasureText(text(), Font(s)) + (int)(34 * s));

    public override void Paint(Graphics g, float s, ItemState state)
    {
        Theme.FillRounded(g, Color.FromArgb(state.Pressed ? 34 : state.Hover ? 26 : 16, 0, 0, 0), Bounds, 6 * s);
        var textRect = Rectangle.FromLTRB(Bounds.X + (int)(10 * s), Bounds.Y, Bounds.Right - (int)(22 * s), Bounds.Bottom);
        Theme.DrawText(g, text(), Font(s), state.Enabled ? Theme.Text : Theme.DisabledText, textRect);
        float cx = Bounds.Right - 13 * s, cy = Bounds.Y + Bounds.Height / 2f;
        using var pen = new Pen(Theme.SecondaryText, 1.5f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.DrawLines(pen, [new PointF(cx - 4 * s, cy - 2 * s), new PointF(cx, cy + 2 * s), new PointF(cx + 4 * s, cy - 2 * s)]);
    }

    public override void OnRelease(Point p, bool inside, BarControl bar)
    {
        if (!inside) return;
        var strip = menu();
        strip.Show(bar, new Point(Bounds.X, Bounds.Bottom + 2));
    }
}
