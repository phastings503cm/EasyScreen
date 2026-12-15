using System.Drawing.Drawing2D;
using System.Globalization;
using EasyScreen.Support;

namespace EasyScreen.Library;

/// <summary>Screenshots as thumbnails, newest first, grouped by day.</summary>
internal sealed class LibraryGrid : ScrollableControl
{
    private const int TileWidth = 228, ThumbHeight = 142, CaptionHeight = 40, Gap = 18, EdgePadding = 24, HeaderHeight = 40;

    private readonly List<(ScreenshotItem Item, Rectangle Bounds)> _tiles = [];
    private readonly List<(string Title, Rectangle Bounds)> _headers = [];
    private Guid? _hover;

    public LibraryGrid()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.WindowBackground;
        AutoScroll = true;
        App.Library.Changed += Rebuild;
        App.Library.ThumbnailChanged += OnThumbnailChanged;
    }

    private float S => DeviceDpi / 96f;

    /// <summary>Left click on a screenshot.</summary>
    public event Action<Guid>? ItemActivated;

    /// <summary>Right click on a screenshot.</summary>
    public event Action<Guid, Point>? ItemContextMenu;

    private void OnThumbnailChanged(Guid id)
    {
        App.Library.InvalidateThumbnail(id);
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Rebuild();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Rebuild();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Rebuild();
    }

    public static string DayTitle(DateTime date, DateTime today)
    {
        if (date.Date == today.Date) return "Today";
        if (date.Date == today.Date.AddDays(-1)) return "Yesterday";
        return date.Year == today.Year
            ? date.ToString("dddd, MMMM d", CultureInfo.CurrentCulture)
            : date.ToString("MMMM d, yyyy", CultureInfo.CurrentCulture);
    }

    public void Rebuild()
    {
        if (!IsHandleCreated) return;
        float s = S;
        _tiles.Clear();
        _headers.Clear();
        int padding = (int)(EdgePadding * s), gap = (int)(Gap * s);
        int available = Math.Max(1, ClientSize.Width - padding * 2);
        int columns = Math.Max(1, (available + gap) / ((int)(TileWidth * s) + gap));
        int tileW = (available - gap * (columns - 1)) / columns;
        int thumbH = (int)(tileW * ThumbHeight / (double)TileWidth);
        int tileH = thumbH + (int)(CaptionHeight * s);
        int y = padding / 2;
        var today = DateTime.Now;
        foreach (var group in App.Library.Items.GroupBy(i => i.CreatedAt.Date))
        {
            _headers.Add((DayTitle(group.Key, today), new Rectangle(padding, y, available, (int)(HeaderHeight * s))));
            y += (int)(HeaderHeight * s);
            int column = 0;
            foreach (var item in group)
            {
                if (column == columns)
                {
                    column = 0;
                    y += tileH + gap;
                }
                _tiles.Add((item, new Rectangle(padding + column * (tileW + gap), y, tileW, tileH)));
                column++;
            }
            y += tileH + gap;
        }
        AutoScrollMinSize = new Size(0, y + padding / 2);
        Invalidate();
    }

    private Point ScrollOffset => AutoScrollPosition;

    private Guid? ItemAt(Point client)
    {
        var p = new Point(client.X - ScrollOffset.X, client.Y - ScrollOffset.Y);
        foreach (var (item, bounds) in _tiles)
            if (bounds.Contains(p)) return item.Id;
        return null;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        Theme.HighQuality(g);
        float s = S;
        if (_tiles.Count == 0)
        {
            DrawEmptyState(g, s);
            return;
        }
        g.TranslateTransform(ScrollOffset.X, ScrollOffset.Y);
        var visible = new Rectangle(e.ClipRectangle.X - ScrollOffset.X, e.ClipRectangle.Y - ScrollOffset.Y, e.ClipRectangle.Width, e.ClipRectangle.Height);

        foreach (var (title, bounds) in _headers)
            if (bounds.IntersectsWith(visible))
                Theme.DrawText(g, title, Theme.UiFont(15 * s, FontStyle.Bold), Theme.Text, bounds);

        foreach (var (item, bounds) in _tiles)
        {
            if (!bounds.IntersectsWith(visible)) continue;
            DrawTile(g, item, bounds, s, item.Id == _hover);
        }
    }

    private void DrawTile(Graphics g, ScreenshotItem item, Rectangle bounds, float s, bool hover)
    {
        int thumbH = bounds.Height - (int)(CaptionHeight * s);
        var thumbRect = new Rectangle(bounds.X, bounds.Y, bounds.Width, thumbH);
        float radius = 8 * s;
        using (var shadow = Theme.RoundedRect(new RectangleF(thumbRect.X, thumbRect.Y + 1.5f * s, thumbRect.Width, thumbRect.Height), radius))
        using (var brush = new SolidBrush(Color.FromArgb(hover ? 40 : 22, 0, 0, 0)))
            g.FillPath(brush, shadow);
        using (var path = Theme.RoundedRect(thumbRect, radius))
        {
            using (var back = new SolidBrush(Color.White)) g.FillPath(back, path);
            var state = g.Save();
            g.SetClip(path);
            if (App.Library.Thumbnail(item.Id) is { } thumb)
            {
                // Aspect-fill: the top of the screenshot is usually the interesting part.
                double scale = Math.Max((double)thumbRect.Width / thumb.Width, (double)thumbRect.Height / thumb.Height);
                int w = (int)Math.Ceiling(thumb.Width * scale), h = (int)Math.Ceiling(thumb.Height * scale);
                int x = thumbRect.X + (thumbRect.Width - w) / 2;
                int y = thumb.Height * scale > thumbRect.Height * 1.6 ? thumbRect.Y : thumbRect.Y + (thumbRect.Height - h) / 2;
                g.DrawImage(thumb, new Rectangle(x, y, w, h));
            }
            else
            {
                using var placeholder = new SolidBrush(Color.FromArgb(236, 236, 238));
                g.FillRectangle(placeholder, thumbRect);
            }
            g.Restore(state);
            using var edge = new Pen(hover ? Theme.Accent : Color.FromArgb(30, 0, 0, 0), hover ? 2 * s : Math.Max(1, s));
            g.DrawPath(edge, path);
        }
        var captionTop = thumbRect.Bottom + (int)(6 * s);
        var time = item.CreatedAt.ToString("t", CultureInfo.CurrentCulture);
        Theme.DrawText(g, time, Theme.UiFont(13 * s, FontStyle.Bold), Theme.Text, new Rectangle(bounds.X + (int)(2 * s), captionTop, bounds.Width, (int)(17 * s)));
        string detail = $"{item.PixelWidth} × {item.PixelHeight}";
        if (item.AnnotationCount > 0) detail += item.AnnotationCount == 1 ? " · 1 annotation" : $" · {item.AnnotationCount} annotations";
        if (item.ExportPath is not null) detail += " · saved";
        Theme.DrawText(g, detail, Theme.UiFont(11.5f * s), Theme.SecondaryText, new Rectangle(bounds.X + (int)(2 * s), captionTop + (int)(17 * s), bounds.Width, (int)(15 * s)));
    }

    private void DrawEmptyState(Graphics g, float s)
    {
        var center = new Point(ClientSize.Width / 2, ClientSize.Height / 2);
        var icon = new RectangleF(center.X - 28 * s, center.Y - 80 * s, 56 * s, 56 * s);
        Editor.Icons.CaptureRegion(g, icon, Theme.SecondaryText, s * 2.6f);
        var title = new Rectangle(0, center.Y - 12 * (int)s, ClientSize.Width, (int)(26 * s));
        Theme.DrawText(g, "No screenshots yet", Theme.UiFont(18 * s, FontStyle.Bold), Theme.Text, title, TextFormatFlags.HorizontalCenter);
        string shortcut = App.Settings.GetHotkey(HotkeyAction.CaptureRegion)?.DisplayString ?? "Capture Region";
        var detail = new Rectangle(0, title.Bottom + (int)(6 * s), ClientSize.Width, (int)(20 * s));
        Theme.DrawText(g, $"Press {shortcut} to capture part of the screen. Captures appear here.", Theme.UiFont(13 * s), Theme.SecondaryText, detail, TextFormatFlags.HorizontalCenter);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var id = ItemAt(e.Location);
        if (id != _hover)
        {
            _hover = id;
            Cursor = id is null ? Cursors.Default : Cursors.Hand;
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

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        Focus();
        if (ItemAt(e.Location) is not { } id) return;
        if (e.Button == MouseButtons.Left) ItemActivated?.Invoke(id);
        else if (e.Button == MouseButtons.Right) ItemContextMenu?.Invoke(id, e.Location);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        Invalidate();
    }

    protected override void OnScroll(ScrollEventArgs se)
    {
        base.OnScroll(se);
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            App.Library.Changed -= Rebuild;
            App.Library.ThumbnailChanged -= OnThumbnailChanged;
        }
        base.Dispose(disposing);
    }
}
