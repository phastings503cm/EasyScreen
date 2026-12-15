using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using EasyScreen.Capture;
using EasyScreen.Editor;
using EasyScreen.Library;
using EasyScreen.Rendering;
using EasyScreen.Settings;
using EasyScreen.Support;

namespace EasyScreen.SelfTest;

/// <summary>
/// <c>EasyScreen.exe --self-test &lt;dir&gt;</c>: exercises the real app code on Windows without the tray,
/// hotkeys or dialogs, using temporary settings / library folders. Renders an annotated export,
/// the editor, library, settings and capture overlay to PNGs, captures the real screen once and
/// writes summary.txt. Exit code 0 = every check passed.
/// </summary>
internal static class SelfTestRunner
{
    private static readonly StringBuilder Summary = new();
    private static string _output = "";
    private static int _failures;

    public static int Run(string outputDir)
    {
        _output = Path.GetFullPath(outputDir);
        Directory.CreateDirectory(_output);
        var temp = Path.Combine(Path.GetTempPath(), "EasyScreen-SelfTest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Log($"EasyScreen {App.Version} self-test — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Log($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}), .NET {Environment.Version}");
            Log($"Output: {_output}");
            Log($"Screens: {string.Join("; ", Screen.AllScreens.Select(s => $"{s.DeviceName} {s.Bounds.Width}×{s.Bounds.Height} @ {ScreenCapture.ScaleFor(s) * 100:0}%"))}");
            Log("");

            App.Initialize(Path.Combine(temp, "settings.json"), Path.Combine(temp, "Library"), selfTest: true);
            App.Settings.SaveFolderPath = Path.Combine(temp, "Saved");
            App.Controller = new AppController();

            using var screenshot = SyntheticScreenshot();
            Save(screenshot.Bitmap, "original.png");

            var (document, libraryId) = BuildDocument(screenshot);
            using (document)
            {
                CheckExport(document, screenshot);
                CheckJson(document);
                CheckTextRecognition(screenshot);
                RenderEditorWindow(document);
                RenderMainWindow(libraryId);
            }
            RenderSettingsWindow();
            RenderCaptureOverlay(screenshot);
            CaptureRealScreen();
            CheckLibraryReload(libraryId);

            Log("");
            Log(_failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({_failures} check(s) failed)");
            WriteSummary();
            return _failures == 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            Log("");
            Log("RESULT: FAIL (exception)");
            Log(e.ToString());
            WriteSummary();
            Console.Error.WriteLine(e);
            return 1;
        }
        finally
        {
            try
            {
                App.Library?.Flush();
                if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
            }
            catch (Exception) { }
        }
    }

    // MARK: Logging

    private static void Log(string line)
    {
        Summary.AppendLine(line);
        Console.WriteLine(line);
    }

    private static void Check(bool condition, string description)
    {
        Log($"{(condition ? "PASS" : "FAIL")}  {description}");
        if (!condition) _failures++;
    }

    private static void WriteSummary()
    {
        try { File.WriteAllText(Path.Combine(_output, "summary.txt"), Summary.ToString()); }
        catch (Exception e) { Console.Error.WriteLine(e); }
    }

    private static void Save(Bitmap bitmap, string name)
    {
        var path = Path.Combine(_output, name);
        bitmap.Save(path, ImageFormat.Png);
        Log($"wrote {name} ({bitmap.Width}×{bitmap.Height})");
    }

    private static void Pump(int milliseconds = 150)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        do
        {
            Application.DoEvents();
            Thread.Sleep(10);
        } while (DateTime.UtcNow < until);
    }

    /// <summary>True when every visible item of <paramref name="bar"/> has been given room to paint in.</summary>
    private static bool LaidOut(BarControl bar)
    {
        var items = bar.Items.Where(i => i.IsVisible).ToList();
        return items.Count > 0 && items.All(i => i.IsFlexible || i.Bounds.Width > 0);
    }

    private static Bitmap Snapshot(Control control)
    {
        Pump();
        control.Refresh();
        Pump(50);
        var bitmap = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height), PixelFormat.Format32bppArgb);
        control.DrawToBitmap(bitmap, new Rectangle(Point.Empty, control.Size));
        return bitmap;
    }

    /// <summary>Shows a window invisibly (fully transparent) so it lays out and paints like the real thing.</summary>
    private static void ShowHidden(Form form)
    {
        form.ShowInTaskbar = false;
        form.Opacity = 0;
        form.Show();
        Pump();
    }

    // MARK: Fixtures

    private static readonly RectD EmailRect = new(380, 170, 190, 18);
    private static readonly RectD CardRect = new(380, 206, 170, 18);
    private static readonly RectD InvoiceRect = new(60, 112, 150, 22);
    private static readonly RectD HighlightLine = new(250, 300, 260, 20);
    private static readonly RectD BoxLine = new(250, 336, 300, 22);
    private static readonly RectD AvatarRect = new(640, 104, 72, 72);

    /// <summary>An app-like screenshot at 150% (scale 1.5) so points and pixels differ.</summary>
    private static CapturedImage SyntheticScreenshot()
    {
        const double scale = 1.5;
        var bitmap = new Bitmap(1200, 780, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(236, 239, 244));
            g.ScaleTransform((float)scale, (float)scale);
            // Window.
            g.FillRectangle(Brushes.White, 20, 20, 760, 480);
            using (var title = new SolidBrush(Color.FromArgb(243, 243, 243))) g.FillRectangle(title, 20, 20, 760, 36);
            using (var font = new Font("Segoe UI", 13, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("Billing — Contoso Portal", font, Brushes.Black, 34, 29);
            using (var sidebar = new SolidBrush(Color.FromArgb(248, 249, 251))) g.FillRectangle(sidebar, 20, 56, 180, 444);
            using (var font = new Font("Segoe UI", 13, GraphicsUnit.Pixel))
            {
                foreach (var (text, y) in new[] { ("Overview", 80), ("Invoices", 110), ("Payment methods", 140), ("Team", 170) })
                    g.DrawString(text, font, Brushes.DimGray, 40, y);
            }
            using (var bold = new Font("Segoe UI", 17, FontStyle.Bold, GraphicsUnit.Pixel))
                g.DrawString("Invoice #1042", bold, Brushes.Black, (float)InvoiceRect.X + 158, (float)InvoiceRect.Y - 2);
            using (var font = new Font("Segoe UI", 13, GraphicsUnit.Pixel))
            {
                g.DrawString("Email: dana.lee@example.com", font, Brushes.Black, (float)EmailRect.X - 140, (float)EmailRect.Y);
                g.DrawString("Card: 4242 4242 4242 4242", font, Brushes.Black, (float)CardRect.X - 140, (float)CardRect.Y);
                g.DrawString("The renewal date moved to the first of next month.", font, Brushes.Black, (float)HighlightLine.X, (float)HighlightLine.Y + 2);
                g.DrawString("Please confirm the billing address before paying.", font, Brushes.Black, (float)BoxLine.X, (float)BoxLine.Y + 3);
            }
            // The "Invoice" label that Edit Text replaces.
            using (var font = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel))
                g.DrawString("Invoice", font, Brushes.Black, (float)InvoiceRect.X, (float)InvoiceRect.Y);
            using (var avatar = new LinearGradientBrush(AnnotationRenderer.ToRectF(AvatarRect), Color.MediumPurple, Color.Orange, 45f))
                g.FillEllipse(avatar, AnnotationRenderer.ToRectF(AvatarRect));
            // Pay button.
            using (var path = Theme.RoundedRect(new RectangleF(600, 430, 150, 40), 8))
            using (var blue = new SolidBrush(Color.FromArgb(0, 103, 192)))
                g.FillPath(blue, path);
            using (var font = new Font("Segoe UI", 14, FontStyle.Bold, GraphicsUnit.Pixel)) g.DrawString("Pay now", font, Brushes.White, 645, 440);
        }
        return new CapturedImage(bitmap, scale, new DateTime(2026, 12, 15, 9, 41, 7));
    }

    private static (EditorDocument Document, Guid LibraryId) BuildDocument(CapturedImage screenshot)
    {
        // A few older screenshots so the library has days to group.
        for (int i = 0; i < 3; i++)
        {
            using var older = screenshot.Clone();
            var item = App.Library.Add(new CapturedImage(ImageIO.CloneArgb(older.Bitmap), older.Scale, DateTime.Now.AddDays(-i - 1).AddHours(-i)), null);
            Check(item is not null, $"library add #{i + 1}");
        }
        var added = App.Library.Add(screenshot, null);
        var document = new EditorDocument(screenshot.Clone(), [], added.Id, null, App.Settings.Editor);
        var state = document.State;
        var interaction = new CanvasInteraction(state);

        state.Tool = EditorTool.Rectangle;
        state.Color = Rgba.Red;
        state.LineWidth = 4;
        state.Add(state.MakeAnnotation(new RectangleShape(new RectD(592, 422, 166, 56))));
        state.Add(state.MakeAnnotation(new EllipseShape(new RectD(AvatarRect.X - 70, AvatarRect.Y - 8, 50, 50))) with { Color = Rgba.Green });
        state.Add(state.MakeAnnotation(new ArrowShape(new PointD(520, 400), new PointD(596, 444))) with { Color = Rgba.Red, LineWidth = 5 });

        // Highlighter: a pen stroke and a box, both multiply-blended.
        state.Tool = EditorTool.Highlighter;
        state.HighlighterMode = HighlighterMode.Pen;
        interaction.MouseDown(new PointD(HighlightLine.X, HighlightLine.MidY));
        for (int x = 20; x <= 260; x += 20) interaction.MouseDrag(new PointD(HighlightLine.X + x, HighlightLine.MidY + Math.Sin(x / 30.0)));
        interaction.MouseUp(new PointD(HighlightLine.MaxX, HighlightLine.MidY));
        state.HandleToolShortcut('h');
        Check(state.HighlighterMode == HighlighterMode.Box, "pressing H again switches the highlighter to Box");
        interaction.MouseDown(new PointD(BoxLine.X - 4, BoxLine.Y));
        interaction.MouseDrag(new PointD(BoxLine.MaxX, BoxLine.MaxY));
        interaction.MouseUp(new PointD(BoxLine.MaxX, BoxLine.MaxY));
        Check(state.Annotations.Count(a => a.Shape is HighlightBoxShape) == 1, "dragging with the box highlighter adds one highlight box");

        // Text: default label, a non-default font in italics without background, and an Edit Text replacement.
        state.Tool = EditorTool.Text;
        state.Add(state.MakeAnnotation(new TextShape(state.MakeTextBox(new PointD(250, 390)) with { Text = "Click “Pay now”" })));
        var styled = new TextBoxModel(new PointD(250, 440), "Looks great!", 28, false, Rgba.White, IsBold: false, IsItalic: true, FontName: "Georgia");
        state.Add(Annotation.Create(new TextShape(styled), Rgba.Purple, 0));
        var edit = TextEditFactory.MakeTextEdit("Receipt", InvoiceRect with { Width = 64 }, document.Renderer.OriginalPixels, document.Image.Scale,
                                                (t, r, c) => TextRecognizer.LooksBold(t, r, c, document.Image.Scale));
        state.Add(edit);

        // Obfuscations.
        state.Add(Annotation.Create(new ObfuscateShape(new Obfuscation(EmailRect.Inset(-4, -3), ObfuscationStyle.Pixelate, 8)), Rgba.Black, 0));
        state.Add(Annotation.Create(new ObfuscateShape(new Obfuscation(AvatarRect.Inset(-4, -4), ObfuscationStyle.Blur, 10)), Rgba.Black, 0));
        state.Add(Annotation.Create(new ObfuscateShape(new Obfuscation(CardRect.Inset(-4, -3), ObfuscationStyle.Redact, 12)), Rgba.Black, 0));

        // Number badges: three clicks count up, then an override for a two-digit one in another font.
        state.Tool = EditorTool.Step;
        state.Color = Rgba.Blue;
        foreach (var p in new[] { new PointD(230, 120), new PointD(230, 180), new PointD(230, 216) })
        {
            interaction.MouseDown(p);
            interaction.MouseUp(p);
        }
        state.SetNextStepNumber(12);
        state.FontName = AnnotationFonts.Rounded;
        state.StepSize = 44;
        interaction.MouseDown(new PointD(560, 300));
        interaction.MouseDrag(new PointD(560, 270));
        interaction.MouseUp(new PointD(560, 270));
        var numbers = state.Annotations.Where(a => a.IsStep).Select(a => a.Step!.Number).ToList();
        Check(numbers.SequenceEqual([1, 2, 3, 12]), $"number badges count up per click and honour the override (got {string.Join(", ", numbers)})");
        Check(state.NextStepNumber == 13, "after 12 the next number is 13");
        state.FontName = AnnotationFonts.System;

        // Edit an existing text box: a burst of size changes (a slider drag) is one undo step.
        var label = state.Annotations.First(a => a.TextBox?.Text.StartsWith("Click", StringComparison.Ordinal) == true);
        state.Tool = EditorTool.Select;
        state.SelectedId = label.Id;
        double originalSize = label.TextBox!.FontSize;
        for (int size = 25; size <= 30; size++) state.FontSize = size;
        Check(state.Selected?.TextBox?.FontSize == 30, "changing the size applies to the selected text");
        state.Undo();
        Check(state.Find(label.Id)?.TextBox?.FontSize == originalSize, "a burst of size changes on the selected text undoes in one step");
        state.Redo();
        state.SelectedId = null;
        document.SavedVersion = -1;
        return (document, added.Id);
    }

    // MARK: Checks

    private static void CheckExport(EditorDocument document, CapturedImage original)
    {
        using var export = document.RenderExport();
        Save(export, "export.png");
        Check(export.Size == original.Bitmap.Size, "export keeps the full pixel size");
        double s = original.Scale;
        Color Px(Bitmap b, double x, double y) => b.GetPixel((int)(x * s), (int)(y * s));

        // Highlight box: white background is tinted yellow (blue drops), multiply keeps it light.
        var boxPoint = (x: BoxLine.MaxX - 6, y: BoxLine.Y + 1); // above the glyphs: plain white
        var before = Px(original.Bitmap, boxPoint.x, boxPoint.y);
        var after = Px(export, boxPoint.x, boxPoint.y);
        Check(after.B < before.B - 60 && after.R > 200, $"highlight box multiplies the colour (before {before}, after {after})");

        // Redaction is a solid block.
        var redact = Px(export, CardRect.MidX, CardRect.MidY);
        Check(redact.R < 40 && redact.G < 40 && redact.B < 40, $"solid obfuscation covers the card number ({redact})");

        // Pixelation changes the email pixels.
        int changed = 0;
        for (double x = EmailRect.X; x < EmailRect.MaxX; x += 3)
            if (Px(export, x, EmailRect.MidY) != Px(original.Bitmap, x, EmailRect.MidY)) changed++;
        Check(changed > 10, $"pixelation changes the email address ({changed} samples differ)");

        // Number badge: the fill colour is drawn (sample off-centre to miss the digit).
        var badge = document.State.Annotations.First(a => a.Step?.Number == 1).Step!;
        var fill = Px(export, badge.Center.X + badge.Size * 0.32, badge.Center.Y);
        Check(fill.B > 180 && fill.R < 80, $"badge 1 is filled with its colour ({fill})");
    }

    private static void CheckJson(EditorDocument document)
    {
        var annotations = document.State.Annotations;
        var json = AnnotationJson.Serialize(annotations);
        var decoded = AnnotationJson.Deserialize(json);
        Check(decoded.SequenceEqual(annotations), $"annotations JSON round-trips ({annotations.Count} annotations, kinds: {string.Join(", ", annotations.Select(a => a.KindName).Distinct())})");
        File.WriteAllText(Path.Combine(_output, "annotations.json"), json);
        Log("wrote annotations.json");
    }

    private static void CheckTextRecognition(CapturedImage screenshot)
    {
        using var copy = ImageIO.CloneArgb(screenshot.Bitmap);
        double scale = screenshot.Scale;
        var lines = Task.Run(() => TextRecognizer.RecognizeAsync(copy, scale)).GetAwaiter().GetResult();
        var text = string.Join(" | ", lines.Select(l => l.Text));
        Log($"INFO  OCR found {lines.Count} line(s){(lines.Count > 0 ? ": " + (text.Length > 160 ? text[..160] + "…" : text) : " (no OCR language installed?)")}");
    }

    // MARK: Windows

    private static void RenderEditorWindow(EditorDocument document)
    {
        // The editor in its own window, with a badge selected (its number / size / font controls showing).
        var window = new EditorWindow(document);
        try
        {
            ShowHidden(window);
            Check(LaidOut(window.View.Toolbar), "the editor window's toolbar lays out its buttons");
            var state = document.State;
            state.Tool = EditorTool.Select;
            state.SelectedId = state.Annotations.First(a => a.Step?.Number == 2).Id;
            using (var shot = Snapshot(window)) Save(shot, "editor-number-selected.png");

            state.SelectedId = state.Annotations.First(a => a.TextBox?.FontName == "Georgia").Id;
            Check(state.ShowsTextControls && state.FontName == "Georgia" && state.TextItalic, "selecting text shows its own font, size and style");
            using (var shot = Snapshot(window)) Save(shot, "editor-text-selected.png");

            state.SelectedId = null;
            state.Tool = EditorTool.Highlighter;
            Check(state.ShowsHighlighterModePicker, "the highlighter shows the Pen / Box switch");
            using (var shot = Snapshot(window)) Save(shot, "editor-highlighter.png");

            // Typing into a new text box uses the inline editor.
            state.Tool = EditorTool.Text;
            window.View.Canvas.Interaction.BeginNewText(new PointD(420, 250));
            var inline = window.View.Canvas.InlineEditor;
            Check(inline.Visible, "starting a text box shows the inline text editor");
            inline.Text = "Typing…";
            using (var shot = Snapshot(window)) Save(shot, "editor-typing.png");
            window.View.Canvas.Interaction.CommitTextEditing();
            Check(state.Annotations.Any(a => a.TextBox?.Text == "Typing…"), "typed text becomes a text annotation");
            state.Undo();

            window.View.SaveToLibrary();
            App.Library.Flush();
            Check(App.Library.LoadAnnotations(document.LibraryId!.Value).Count == state.Annotations.Count, "editor autosaves annotations to the library");
            var saved = window.View.Save();
            Check(saved is not null && File.Exists(saved), $"Save writes the image to the save folder ({Path.GetFileName(saved)})");
        }
        finally
        {
            // Closing saves to the library and disposes the document (the caller's Dispose is then a no-op).
            window.Close();
            window.Dispose();
        }
    }

    private static void RenderMainWindow(Guid libraryId)
    {
        App.Library.Flush();
        Pump(300);
        var main = new MainWindow();
        try
        {
            ShowHidden(main);
            main.Grid.Rebuild();
            Pump(300);
            Check(LaidOut(main.Header), "the library header lays out its buttons");
            using (var shot = Snapshot(main)) Save(shot, "library-window.png");
            Check(App.Library.Items.Count >= 4, $"library lists the screenshots ({App.Library.Items.Count})");

            var document = EditorDocument.FromLibrary(App.Library.Items.Last().Id);
            Check(document is not null, "a library screenshot opens in the editor");
            if (document is not null)
            {
                main.ShowEditor(document);
                using var shot = Snapshot(main);
                Save(shot, "main-window-editor.png");
                main.ShowLibrary();
            }
        }
        finally
        {
            main.Close();
            main.Dispose();
        }
    }

    private static void RenderSettingsWindow()
    {
        var settings = new SettingsWindow();
        try
        {
            ShowHidden(settings);
            using var shot = Snapshot(settings);
            Save(shot, "settings-window.png");
        }
        finally
        {
            settings.Close();
            settings.Dispose();
        }
    }

    private static void RenderCaptureOverlay(CapturedImage screenshot)
    {
        var screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var bounds = screen.Bounds;
        // The synthetic screenshot stands in for the frozen monitor.
        var frozen = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(frozen))
        {
            g.Clear(Color.FromArgb(30, 60, 90));
            g.DrawImage(screenshot.Bitmap, new Rectangle(40, 40, Math.Min(screenshot.Width, bounds.Width - 80), Math.Min(screenshot.Height, bounds.Height - 80)));
        }
        var snapshot = new MonitorSnapshot
        {
            Screen = screen,
            Bounds = bounds,
            Image = frozen,
            Scale = ScreenCapture.ScaleFor(screen),
            Windows = [new Rectangle(40, 40, Math.Min(screenshot.Width, bounds.Width - 80), Math.Min(screenshot.Height, bounds.Height - 80))],
        };
        var overlay = new CaptureOverlay(snapshot, session: null);
        try
        {
            overlay.ShowInTaskbar = false;
            overlay.Opacity = 0;
            overlay.Show();
            Pump();
            overlay.SimulateSelection(new Point(bounds.Width / 4, bounds.Height / 4), new Point(bounds.Width / 2, bounds.Height / 2 + 40));
            using var shot = Snapshot(overlay);
            Save(shot, "capture-overlay.png");
            Check(shot.GetPixel(10, bounds.Height / 2) != frozen.GetPixel(10, bounds.Height / 2), "the overlay dims the frozen screen");
        }
        finally
        {
            overlay.Hide();
            overlay.Dispose();
            snapshot.Dispose();
        }

        // The crop the overlay hands back.
        using var crop = ScreenCapture.Crop(screenshot.Bitmap, new Rectangle(100, 80, 300, 200));
        Check(crop.Width == 300 && crop.Height == 200, "cropping a selection keeps its pixel size");
    }

    private static void CaptureRealScreen()
    {
        try
        {
            var screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
            using var image = ScreenCapture.CaptureScreen(screen);
            Save(image.Bitmap, "real-screen.png");
            Check(image.Width == screen.Bounds.Width && image.Height == screen.Bounds.Height, $"captured the real screen ({image.Width}×{image.Height} @ {image.Scale * 100:0}%)");
            var windows = ScreenCapture.VisibleWindows();
            Log($"INFO  {windows.Count} capturable window(s) on screen");
            bool copied = ClipboardOutput.CopyImage(image.Bitmap, image.Scale);
            Log($"INFO  clipboard copy {(copied ? "succeeded" : "was refused (clipboard busy or unavailable)")}");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            Check(false, $"capturing the real screen threw {e.GetType().Name}: {e.Message}");
        }
    }

    private static void CheckLibraryReload(Guid libraryId)
    {
        App.Library.Flush();
        var reloaded = new LibraryStore(App.Library.Store.Root);
        Check(reloaded.Items.Count == App.Library.Items.Count, $"library reloads from disk ({reloaded.Items.Count} items)");
        Check(reloaded.LoadAnnotations(libraryId).Count > 10, "edited annotations reload from disk");
        Check(File.Exists(reloaded.ThumbnailPath(libraryId)), "thumbnails are written");
    }
}
