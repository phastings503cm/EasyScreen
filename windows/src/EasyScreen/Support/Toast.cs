using System.Media;
using EasyScreen.Native;

namespace EasyScreen.Support;

/// <summary>A small, non-interactive confirmation bubble ("Copied to clipboard") near the bottom of the screen.</summary>
internal sealed class Toast : Form
{
    private static Toast? _current;
    private readonly string _message;
    private readonly bool _warning;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    private DateTime _shownAt;
    private const double FadeIn = 0.15, Hold = 1.8, FadeOut = 0.3;

    private Toast(string message, bool warning, Screen screen)
    {
        _message = message;
        _warning = warning;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(32, 32, 32);
        ForeColor = Color.White;
        Opacity = 0;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;

        float scale = NativeMethods.DpiForPoint(screen.Bounds.Location + new Size(screen.Bounds.Width / 2, screen.Bounds.Height / 2)) / 96f;
        var font = Theme.UiFont(14 * scale, FontStyle.Bold);
        int textWidth = Theme.MeasureText(message, font);
        int width = (int)Math.Clamp(textWidth + 62 * scale, 180 * scale, 560 * scale);
        int height = (int)(42 * scale);
        var area = screen.WorkingArea;
        Bounds = new Rectangle(area.Left + (area.Width - width) / 2, area.Bottom - height - (int)(72 * scale), width, height);
        using (var path = Theme.RoundedRect(new RectangleF(0, 0, width, height), 12 * scale))
            Region = new Region(path);
        Font = font;
        _timer.Tick += (_, _) => Step();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST | NativeMethods.WS_EX_TRANSPARENT;
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        Theme.HighQuality(g);
        float scale = Height / 42f;
        var accent = _warning ? Color.FromArgb(255, 204, 0) : Color.FromArgb(52, 199, 89);
        var icon = new RectangleF(14 * scale, (Height - 18 * scale) / 2, 18 * scale, 18 * scale);
        using (var brush = new SolidBrush(accent)) g.FillEllipse(brush, icon);
        using (var pen = new Pen(Color.FromArgb(32, 32, 32), 2.2f * scale) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
        {
            if (_warning)
            {
                g.DrawLine(pen, icon.X + icon.Width / 2, icon.Y + 4 * scale, icon.X + icon.Width / 2, icon.Y + 10.5f * scale);
                g.DrawLine(pen, icon.X + icon.Width / 2, icon.Y + 13.5f * scale, icon.X + icon.Width / 2, icon.Y + 13.6f * scale);
            }
            else
            {
                g.DrawLines(pen, [
                    new PointF(icon.X + 4.5f * scale, icon.Y + 9.5f * scale),
                    new PointF(icon.X + 7.8f * scale, icon.Y + 12.6f * scale),
                    new PointF(icon.X + 13.5f * scale, icon.Y + 5.8f * scale),
                ]);
            }
        }
        var textBounds = Rectangle.FromLTRB((int)(42 * scale), 0, Width - (int)(14 * scale), Height);
        Theme.DrawText(g, _message, Font, Color.White, textBounds);
    }

    private void Step()
    {
        double t = (DateTime.Now - _shownAt).TotalSeconds;
        if (t < FadeIn) Opacity = 0.96 * t / FadeIn;
        else if (t < FadeIn + Hold) Opacity = 0.96;
        else if (t < FadeIn + Hold + FadeOut) Opacity = 0.96 * (1 - (t - FadeIn - Hold) / FadeOut);
        else
        {
            _timer.Stop();
            Close();
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        if (_current == this) _current = null;
        base.OnFormClosed(e);
    }

    /// <summary>Shows <paramref name="message"/> on <paramref name="screen"/> (default: the one under the mouse).</summary>
    public static void Show(string message, Screen? screen = null, bool warning = false)
    {
        if (App.IsSelfTest) return;
        _current?.Close();
        var toast = new Toast(message, warning, screen ?? Screen.FromPoint(Cursor.Position));
        _current = toast;
        toast._shownAt = DateTime.Now;
        toast.Show();
        toast._timer.Start();
    }
}

/// <summary>A short synthesized shutter click.</summary>
internal static class CaptureSound
{
    private static SoundPlayer? _player;

    public static void Play()
    {
        try
        {
            _player ??= CreatePlayer();
            _player.Play();
        }
        catch (Exception)
        {
            SystemSounds.Asterisk.Play();
        }
    }

    private static SoundPlayer CreatePlayer()
    {
        const int sampleRate = 22050;
        int samples = sampleRate * 160 / 1000;
        var pcm = new short[samples];
        var random = new Random(7);
        foreach (var (start, gain) in new[] { (0.0, 0.55), (0.065, 0.4) })
        {
            int offset = (int)(start * sampleRate);
            for (int i = 0; offset + i < samples; i++)
            {
                double t = (double)i / sampleRate;
                double envelope = Math.Exp(-t * 90) * gain;
                double noise = random.NextDouble() * 2 - 1;
                double tone = Math.Sin(2 * Math.PI * 2100 * t) * 0.35;
                pcm[offset + i] = (short)Math.Clamp(pcm[offset + i] + (noise + tone) * envelope * short.MaxValue * 0.6, short.MinValue, short.MaxValue);
            }
        }
        var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            int dataBytes = samples * 2;
            w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(sampleRate); w.Write(sampleRate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(dataBytes);
            foreach (var s in pcm) w.Write(s);
        }
        stream.Position = 0;
        var player = new SoundPlayer(stream);
        player.Load();
        return player;
    }
}
