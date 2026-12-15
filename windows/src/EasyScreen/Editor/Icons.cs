using System.Drawing.Drawing2D;

namespace EasyScreen.Editor;

/// <summary>Toolbar icons drawn with GDI+ paths into a 20×20 (logical) box.</summary>
internal static class Icons
{
    private static Pen StrokePen(Color c, float s, float width = 1.6f) =>
        new(c, width * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };

    private static PointF P(RectangleF r, float x, float y) => new(r.X + r.Width * x, r.Y + r.Height * y);

    private static RectangleF R(RectangleF r, float x, float y, float w, float h) =>
        new(r.X + r.Width * x, r.Y + r.Height * y, r.Width * w, r.Height * h);

    public static void ForTool(EditorTool tool, Graphics g, RectangleF r, Color c, float s)
    {
        switch (tool)
        {
            case EditorTool.Select: Select(g, r, c, s); break;
            case EditorTool.Rectangle: Rectangle(g, r, c, s); break;
            case EditorTool.Ellipse: Ellipse(g, r, c, s); break;
            case EditorTool.Arrow: Arrow(g, r, c, s); break;
            case EditorTool.Highlighter: Highlighter(g, r, c, s); break;
            case EditorTool.Text: Text(g, r, c, s); break;
            case EditorTool.Step: Number(g, r, c, s); break;
            case EditorTool.Obfuscate: Obfuscate(g, r, c, s); break;
            case EditorTool.EditText: EditText(g, r, c, s); break;
        }
    }

    public static void Select(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.5f);
        g.DrawPolygon(pen, [P(r, 0.3f, 0.12f), P(r, 0.3f, 0.8f), P(r, 0.45f, 0.65f), P(r, 0.57f, 0.9f), P(r, 0.67f, 0.85f), P(r, 0.55f, 0.6f), P(r, 0.76f, 0.6f)]);
    }

    public static void Rectangle(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s);
        using var path = Support.Theme.RoundedRect(R(r, 0.15f, 0.22f, 0.7f, 0.56f), 2 * s);
        g.DrawPath(pen, path);
    }

    public static void Ellipse(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s);
        g.DrawEllipse(pen, R(r, 0.15f, 0.2f, 0.7f, 0.6f));
    }

    public static void Arrow(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.7f);
        g.DrawLine(pen, P(r, 0.2f, 0.8f), P(r, 0.78f, 0.22f));
        g.DrawLines(pen, [P(r, 0.45f, 0.22f), P(r, 0.78f, 0.22f), P(r, 0.78f, 0.55f)]);
    }

    public static void Highlighter(Graphics g, RectangleF r, Color c, float s)
    {
        using (var mark = new SolidBrush(Color.FromArgb(110, 255, 204, 0)))
            g.FillRectangle(mark, R(r, 0.1f, 0.78f, 0.8f, 0.14f));
        using var pen = StrokePen(c, s, 1.5f);
        var state = g.Save();
        var center = P(r, 0.56f, 0.42f);
        g.TranslateTransform(center.X, center.Y);
        g.RotateTransform(45);
        float w = r.Width * 0.26f, h = r.Height * 0.5f;
        g.DrawRectangle(pen, -w / 2, -h / 2, w, h * 0.72f);
        g.DrawPolygon(pen, [new PointF(-w / 2, h * 0.22f), new PointF(w / 2, h * 0.22f), new PointF(w * 0.18f, h * 0.52f), new PointF(-w * 0.18f, h * 0.52f)]);
        g.Restore(state);
    }

    public static void Text(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.9f);
        g.DrawLine(pen, P(r, 0.22f, 0.2f), P(r, 0.78f, 0.2f));
        g.DrawLine(pen, P(r, 0.5f, 0.2f), P(r, 0.5f, 0.82f));
    }

    public static void Number(Graphics g, RectangleF r, Color c, float s)
    {
        using (var pen = StrokePen(c, s, 1.5f)) g.DrawEllipse(pen, R(r, 0.1f, 0.1f, 0.8f, 0.8f));
        using var path = new GraphicsPath();
        path.AddString("1", new FontFamily("Segoe UI"), (int)FontStyle.Bold, r.Height * 0.52f, PointF.Empty, StringFormat.GenericTypographic);
        var b = path.GetBounds();
        using var m = new Matrix();
        m.Translate(r.X + r.Width / 2 - (b.X + b.Width / 2), r.Y + r.Height / 2 - (b.Y + b.Height / 2));
        path.Transform(m);
        using var brush = new SolidBrush(c);
        g.FillPath(brush, path);
    }

    public static void Obfuscate(Graphics g, RectangleF r, Color c, float s)
    {
        var area = R(r, 0.15f, 0.15f, 0.7f, 0.7f);
        float cell = area.Width / 3;
        using var solid = new SolidBrush(c);
        using var faint = new SolidBrush(Color.FromArgb(90, c));
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 3; x++)
                g.FillRectangle((x + y) % 2 == 0 ? solid : faint, area.X + x * cell, area.Y + y * cell, cell - 0.6f * s, cell - 0.6f * s);
    }

    public static void EditText(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.6f);
        g.DrawLine(pen, P(r, 0.12f, 0.24f), P(r, 0.56f, 0.24f));
        g.DrawLine(pen, P(r, 0.34f, 0.24f), P(r, 0.34f, 0.8f));
        using var beam = StrokePen(c, s, 1.3f);
        g.DrawLine(beam, P(r, 0.78f, 0.18f), P(r, 0.78f, 0.84f));
        g.DrawLine(beam, P(r, 0.68f, 0.18f), P(r, 0.88f, 0.18f));
        g.DrawLine(beam, P(r, 0.68f, 0.84f), P(r, 0.88f, 0.84f));
    }

    public static void Undo(Graphics g, RectangleF r, Color c, float s) => UndoArrow(g, r, c, s, mirror: false);
    public static void Redo(Graphics g, RectangleF r, Color c, float s) => UndoArrow(g, r, c, s, mirror: true);

    private static void UndoArrow(Graphics g, RectangleF r, Color c, float s, bool mirror)
    {
        var state = g.Save();
        if (mirror)
        {
            g.TranslateTransform(r.X * 2 + r.Width, 0);
            g.ScaleTransform(-1, 1);
        }
        using var pen = StrokePen(c, s, 1.6f);
        using var path = new GraphicsPath();
        path.AddLine(P(r, 0.22f, 0.42f), P(r, 0.62f, 0.42f));
        path.AddArc(R(r, 0.45f, 0.42f, 0.36f, 0.36f), 270, 180);
        path.AddLine(P(r, 0.63f, 0.78f), P(r, 0.4f, 0.78f));
        g.DrawPath(pen, path);
        g.DrawLines(pen, [P(r, 0.38f, 0.26f), P(r, 0.22f, 0.42f), P(r, 0.38f, 0.58f)]);
        g.Restore(state);
    }

    public static void Copy(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.5f);
        using (var back = Support.Theme.RoundedRect(R(r, 0.18f, 0.14f, 0.46f, 0.52f), 2 * s)) g.DrawPath(pen, back);
        using (var fill = new SolidBrush(Color.White))
        using (var front = Support.Theme.RoundedRect(R(r, 0.36f, 0.34f, 0.46f, 0.52f), 2 * s))
        {
            g.FillPath(fill, front);
            g.DrawPath(pen, front);
        }
    }

    public static void Save(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.7f);
        g.DrawLine(pen, P(r, 0.5f, 0.14f), P(r, 0.5f, 0.6f));
        g.DrawLines(pen, [P(r, 0.32f, 0.44f), P(r, 0.5f, 0.62f), P(r, 0.68f, 0.44f)]);
        g.DrawLines(pen, [P(r, 0.18f, 0.62f), P(r, 0.18f, 0.84f), P(r, 0.82f, 0.84f), P(r, 0.82f, 0.62f)]);
    }

    public static void More(Graphics g, RectangleF r, Color c, float s)
    {
        using var brush = new SolidBrush(c);
        float d = 3.2f * s;
        foreach (var x in new[] { 0.25f, 0.5f, 0.75f })
        {
            var p = P(r, x, 0.5f);
            g.FillEllipse(brush, p.X - d / 2, p.Y - d / 2, d, d);
        }
    }

    public static void Back(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.8f);
        g.DrawLines(pen, [P(r, 0.62f, 0.2f), P(r, 0.32f, 0.5f), P(r, 0.62f, 0.8f)]);
    }

    public static void Trash(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.5f);
        g.DrawLine(pen, P(r, 0.18f, 0.26f), P(r, 0.82f, 0.26f));
        g.DrawLines(pen, [P(r, 0.4f, 0.26f), P(r, 0.4f, 0.14f), P(r, 0.6f, 0.14f), P(r, 0.6f, 0.26f)]);
        g.DrawLines(pen, [P(r, 0.26f, 0.26f), P(r, 0.3f, 0.86f), P(r, 0.7f, 0.86f), P(r, 0.74f, 0.26f)]);
    }

    public static void Gear(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.5f);
        var center = P(r, 0.5f, 0.5f);
        for (int i = 0; i < 8; i++)
        {
            double a = i * Math.PI / 4;
            g.DrawLine(pen, center.X + (float)Math.Cos(a) * r.Width * 0.28f, center.Y + (float)Math.Sin(a) * r.Height * 0.28f,
                       center.X + (float)Math.Cos(a) * r.Width * 0.4f, center.Y + (float)Math.Sin(a) * r.Height * 0.4f);
        }
        g.DrawEllipse(pen, R(r, 0.24f, 0.24f, 0.52f, 0.52f));
        g.DrawEllipse(pen, R(r, 0.4f, 0.4f, 0.2f, 0.2f));
    }

    public static void CaptureRegion(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.5f);
        pen.DashPattern = [2.2f, 1.8f];
        g.DrawRectangle(pen, r.X + r.Width * 0.14f, r.Y + r.Height * 0.2f, r.Width * 0.72f, r.Height * 0.6f);
        using var solid = StrokePen(c, s, 1.6f);
        g.DrawLines(solid, [P(r, 0.08f, 0.3f), P(r, 0.08f, 0.14f), P(r, 0.24f, 0.14f)]);
        g.DrawLines(solid, [P(r, 0.76f, 0.86f), P(r, 0.92f, 0.86f), P(r, 0.92f, 0.7f)]);
    }

    public static void OpenImage(Graphics g, RectangleF r, Color c, float s)
    {
        using var pen = StrokePen(c, s, 1.5f);
        using (var frame = Support.Theme.RoundedRect(R(r, 0.12f, 0.2f, 0.76f, 0.6f), 2 * s)) g.DrawPath(pen, frame);
        g.DrawLines(pen, [P(r, 0.16f, 0.74f), P(r, 0.4f, 0.48f), P(r, 0.56f, 0.64f), P(r, 0.66f, 0.54f), P(r, 0.84f, 0.74f)]);
        using var brush = new SolidBrush(c);
        var sun = P(r, 0.66f, 0.36f);
        g.FillEllipse(brush, sun.X - 1.8f * s, sun.Y - 1.8f * s, 3.6f * s, 3.6f * s);
    }
}
