using System.Diagnostics;
using System.Drawing.Imaging;
using EasyScreen.Native;
using EasyScreen.Support;

namespace EasyScreen.Capture;

/// <summary>A frozen copy of one monitor (physical pixels) plus the windows that were on it.</summary>
internal sealed class MonitorSnapshot : IDisposable
{
    public required Screen Screen { get; init; }
    public required Rectangle Bounds { get; init; }
    public required Bitmap Image { get; init; }
    public required double Scale { get; init; }

    /// <summary>Visible top-level windows, front to back, in this monitor's pixel coordinates.</summary>
    public IReadOnlyList<Rectangle> Windows { get; init; } = [];

    public void Dispose() => Image.Dispose();
}

/// <summary>Screen and window capture with GDI.</summary>
internal static class ScreenCapture
{
    public static double ScaleFor(Screen screen)
    {
        var b = screen.Bounds;
        return NativeMethods.DpiForPoint(new Point(b.X + b.Width / 2, b.Y + b.Height / 2)) / 96.0;
    }

    /// <summary>Copies the pixels of <paramref name="bounds"/> (virtual-screen coordinates).</summary>
    public static Bitmap CaptureRect(Rectangle bounds)
    {
        int width = Math.Max(1, bounds.Width), height = Math.Max(1, bounds.Height);
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            // BitBlt straight from the screen DC. Graphics.CopyFromScreen can't be
            // used: it rejects SRCCOPY | CAPTUREBLT, and CAPTUREBLT is what
            // includes layered (translucent / tooltip) windows in the capture.
            bool copied = false;
            IntPtr destination = g.GetHdc();
            IntPtr screen = NativeMethods.GetDC(IntPtr.Zero);
            try
            {
                if (screen != IntPtr.Zero)
                {
                    copied = NativeMethods.BitBlt(destination, 0, 0, width, height, screen, bounds.X, bounds.Y,
                                                  NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT);
                }
            }
            finally
            {
                if (screen != IntPtr.Zero) NativeMethods.ReleaseDC(IntPtr.Zero, screen);
                g.ReleaseHdc(destination);
            }
            // Secure desktop (UAC prompt, lock screen): nothing can be captured.
            if (!copied) g.Clear(Color.Black);
        }
        // Screen pixels are opaque; make sure alpha is too (GDI leaves it 0).
        return ForceOpaque(bitmap);
    }

    private static Bitmap ForceOpaque(Bitmap bitmap)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            unsafe
            {
                for (int y = 0; y < bitmap.Height; y++)
                {
                    byte* row = (byte*)data.Scan0 + y * data.Stride;
                    for (int x = 0; x < bitmap.Width; x++) row[x * 4 + 3] = 255;
                }
            }
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
        return bitmap;
    }

    public static CapturedImage CaptureScreen(Screen screen) =>
        new(CaptureRect(screen.Bounds), ScaleFor(screen), DateTime.Now);

    /// <summary>Freezes every monitor (before any overlay appears) and lists the windows on each.</summary>
    public static List<MonitorSnapshot> SnapshotAll()
    {
        var windows = VisibleWindows();
        var snapshots = new List<MonitorSnapshot>();
        foreach (var screen in Screen.AllScreens)
        {
            var bounds = screen.Bounds;
            var local = windows
                .Select(w => Rectangle.Intersect(w, bounds))
                .Where(w => w.Width >= 8 && w.Height >= 8)
                .Select(w => w with { X = w.X - bounds.X, Y = w.Y - bounds.Y })
                .ToList();
            snapshots.Add(new MonitorSnapshot
            {
                Screen = screen,
                Bounds = bounds,
                Image = CaptureRect(bounds),
                Scale = ScaleFor(screen),
                Windows = local,
            });
        }
        return snapshots;
    }

    /// <summary>Top-level windows a click can capture, front to back (virtual-screen coordinates).</summary>
    public static List<Rectangle> VisibleWindows()
    {
        var result = new List<Rectangle>();
        uint ownProcess = (uint)Environment.ProcessId;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return true;
                if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;
                long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((ex & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (ex & NativeMethods.WS_EX_APPWINDOW) == 0) return true;
                if ((ex & NativeMethods.WS_EX_TRANSPARENT) != 0 && (ex & NativeMethods.WS_EX_LAYERED) != 0) return true;

                string cls = NativeMethods.ClassName(hwnd);
                if (cls is "Progman" or "WorkerW") return true; // the desktop: a click there takes the whole screen
                bool taskbar = cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
                if (!taskbar && NativeMethods.GetWindowTextLength(hwnd) == 0) return true;

                NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == ownProcess && (ex & NativeMethods.WS_EX_TOPMOST) != 0) return true; // our own overlays / toasts

                Rectangle rect;
                if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out NativeMethods.RECT frame,
                                                        System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0)
                    rect = frame.ToRectangle();
                else if (NativeMethods.GetWindowRect(hwnd, out var wr))
                    rect = wr.ToRectangle();
                else
                    return true;
                if (rect.Width < 40 || rect.Height < 24) return true;
                result.Add(rect);
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                Debug.WriteLine(e);
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>Copies a part of a frozen snapshot.</summary>
    public static Bitmap Crop(Bitmap source, Rectangle rect)
    {
        rect.Intersect(new Rectangle(0, 0, source.Width, source.Height));
        var crop = new Bitmap(Math.Max(1, rect.Width), Math.Max(1, rect.Height), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(crop);
        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
        g.DrawImage(source, new Rectangle(0, 0, rect.Width, rect.Height), rect, GraphicsUnit.Pixel);
        return crop;
    }
}
