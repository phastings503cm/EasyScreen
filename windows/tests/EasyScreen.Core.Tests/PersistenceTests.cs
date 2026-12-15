namespace EasyScreen.Core.Tests;

public class AnnotationJsonTests
{
    private static List<Annotation> EveryKind() =>
    [
        Annotation.Create(new RectangleShape(new RectD(1, 2, 30, 20)), Rgba.Red, 4),
        Annotation.Create(new EllipseShape(new RectD(5, 5, 10, 10)), Rgba.Blue, 2),
        Annotation.Create(new ArrowShape(new PointD(0, 0), new PointD(40, 30.5)), Rgba.Green, 3),
        Annotation.Create(new TextShape(new TextBoxModel(new PointD(3, 4), "Hi\nthere \"quoted\"", 18, true, Rgba.White,
                                                          IsBold: false, IsItalic: true, FontName: "Georgia",
                                                          Replacing: new RectD(3, 4, 20, 10))), Rgba.Black, 0),
        Annotation.Create(new TextShape(new TextBoxModel(new PointD(9, 9), "plain", 24, false, Rgba.White)), Rgba.Purple, 0),
        Annotation.Create(new ObfuscateShape(new Obfuscation(new RectD(10, 10, 20, 10), ObfuscationStyle.Blur, 9)), Rgba.Red, 0),
        Annotation.Create(new ObfuscateShape(new Obfuscation(new RectD(10, 10, 20, 10), ObfuscationStyle.Redact, 12)), Rgba.Red, 0),
        Annotation.Create(new HighlightPenShape(new PointList([new(1, 1), new(20, 3), new(40, 2)])), Rgba.Yellow, 18),
        Annotation.Create(new HighlightBoxShape(new RectD(12, 14, 100, 22)), Rgba.Yellow, 0),
        Annotation.Create(new StepShape(new StepMarker(new PointD(50, 60), 12, 40, AnnotationFonts.Rounded)), Rgba.Blue, 0),
    ];

    [Fact]
    public void EveryKindRoundTrips()
    {
        var annotations = EveryKind();
        var json = AnnotationJson.Serialize(annotations);
        var decoded = AnnotationJson.Deserialize(json);
        Assert.Equal(annotations, decoded);
    }

    [Fact]
    public void ReadsTheMacSchemaWithoutNewFields()
    {
        const string mac = """
        [{"id":"3F2504E0-4F89-11D3-9A0C-0305E82C3301","type":"text","color":"#000000FF","lineWidth":0,
          "text":{"origin":[3,4],"string":"Hi","fontSize":18,"hasBackground":true,"backgroundColor":"#FFFFFFFF"}},
         {"id":"3F2504E0-4F89-11D3-9A0C-0305E82C3302","type":"rectangle","color":"#FF3B30FF","lineWidth":4,"rect":[[1,2],[30,20]]},
         {"id":"3F2504E0-4F89-11D3-9A0C-0305E82C3303","type":"somethingNew","color":"#FF3B30FF","lineWidth":4}]
        """;
        var decoded = AnnotationJson.Deserialize(mac);
        Assert.Equal(2, decoded.Count);
        var box = decoded[0].TextBox!;
        Assert.True(box.IsBold, "Mac default");
        Assert.False(box.IsItalic);
        Assert.Equal(AnnotationFonts.System, box.FontName);
        Assert.Null(box.Replacing);
        Assert.Equal(new RectD(1, 2, 30, 20), ((RectangleShape)decoded[1].Shape).Rect);
    }

    [Fact]
    public void UsesMacStyleKeys()
    {
        var json = AnnotationJson.Serialize(EveryKind());
        Assert.Contains("\"type\":\"highlightRect\"", json);
        Assert.Contains("\"type\":\"step\"", json);
        Assert.Contains("\"rect\":[[1,2],[30,20]]", json);
        Assert.Contains("\"color\":\"#FF3B30FF\"", json);
    }
}

public class SettingsTests
{
    private static string TempFile() => Path.Combine(Path.GetTempPath(), $"EasyScreenSettings-{Guid.NewGuid()}", "settings.json");

    [Fact]
    public void Defaults()
    {
        var s = SettingsStore.Load(TempFile());
        Assert.True(s.OpenEditor);
        Assert.True(s.CopyToClipboard);
        Assert.False(s.SaveToFolder);
        Assert.Equal(ImageFormatKind.Png, s.ImageFormat);
        Assert.Equal("Screenshot", s.FilenamePrefix);
        Assert.Equal(HotkeyCombo.DefaultRegion, s.GetHotkey(HotkeyAction.CaptureRegion));
        Assert.Null(s.GetHotkey(HotkeyAction.CaptureFullScreen));
        Assert.Equal(Rgba.Red.Hex, s.Editor.Color);
        Assert.Equal(StepMarker.DefaultSize, s.Editor.StepSize);
        Assert.Equal(HighlighterMode.Pen, s.Editor.HighlighterMode);
        Assert.EndsWith("EasyScreen", s.SaveFolderPath);
    }

    [Fact]
    public void RoundTripIncludingClearedShortcutsAndEditorStyle()
    {
        var path = TempFile();
        var s = new AppSettings
        {
            SaveToFolder = true,
            ImageFormat = ImageFormatKind.Jpeg,
            FilenamePrefix = "Shot",
            LibraryRetention = LibraryRetention.OneWeek,
            EditorPresentation = EditorPresentation.SeparateWindows,
        };
        s.SetHotkey(HotkeyAction.CaptureRegion, null);
        s.SetHotkey(HotkeyAction.OpenSettings, new HotkeyCombo(0x7B, HotkeyModifiers.None)); // F12
        s.Editor.FontName = "Consolas";
        s.Editor.TextItalic = true;
        s.Editor.HighlighterMode = HighlighterMode.Box;
        SettingsStore.Save(s, path);

        var loaded = SettingsStore.Load(path);
        Assert.True(loaded.SaveToFolder);
        Assert.Equal(ImageFormatKind.Jpeg, loaded.ImageFormat);
        Assert.Equal("Shot", loaded.FilenamePrefix);
        Assert.Equal(LibraryRetention.OneWeek, loaded.LibraryRetention);
        Assert.Equal(EditorPresentation.SeparateWindows, loaded.EditorPresentation);
        Assert.Null(loaded.GetHotkey(HotkeyAction.CaptureRegion));
        Assert.Equal(new HotkeyCombo(0x7B, HotkeyModifiers.None), loaded.GetHotkey(HotkeyAction.OpenSettings));
        Assert.Equal("Consolas", loaded.Editor.FontName);
        Assert.True(loaded.Editor.TextItalic);
        Assert.Equal(HighlighterMode.Box, loaded.Editor.HighlighterMode);
        Assert.Contains("\"highlighterMode\": \"box\"", File.ReadAllText(path));
    }

    [Fact]
    public void CorruptFileFallsBackToDefaultsAndMissingActionsGetDefaults()
    {
        var path = TempFile();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");
        Assert.True(SettingsStore.Load(path).OpenEditor);

        File.WriteAllText(path, """{"hotkeys":{"openSettings":null}}""");
        var s = SettingsStore.Load(path);
        Assert.Equal(HotkeyCombo.DefaultRegion, s.GetHotkey(HotkeyAction.CaptureRegion));
    }

    [Fact]
    public void AssigningAComboMovesItFromTheOtherAction()
    {
        var s = new AppSettings();
        s.SetHotkey(HotkeyAction.CaptureFullScreen, HotkeyCombo.DefaultRegion);
        Assert.Null(s.GetHotkey(HotkeyAction.CaptureRegion));
        Assert.Equal(HotkeyCombo.DefaultRegion, s.GetHotkey(HotkeyAction.CaptureFullScreen));
        s.ResetHotkeys();
        Assert.Equal(HotkeyCombo.DefaultRegion, s.GetHotkey(HotkeyAction.CaptureRegion));
        Assert.Single(s.HotkeyBindings);
    }

    [Fact]
    public void NoActionsWarning()
    {
        var s = new AppSettings { OpenEditor = false, CopyToClipboard = false };
        Assert.True(s.HasNoActions);
    }
}

public class HotkeyTests
{
    [Fact]
    public void Formatting()
    {
        Assert.Equal("Ctrl+Shift+1", HotkeyCombo.DefaultRegion.DisplayString);
        Assert.Equal("Win+Ctrl+Alt+Shift+A", new HotkeyCombo('A', HotkeyModifiers.Win | HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift).DisplayString);
        Assert.Equal("Print Screen", new HotkeyCombo(HotkeyCombo.VkPrintScreen, HotkeyModifiers.None).DisplayString);
        Assert.Equal("Alt+F5", new HotkeyCombo(0x74, HotkeyModifiers.Alt).DisplayString);
        Assert.Equal("Ctrl+Num 7", new HotkeyCombo(0x67, HotkeyModifiers.Control).DisplayString);
    }

    [Fact]
    public void Validity()
    {
        Assert.True(HotkeyCombo.DefaultRegion.IsValidGlobalHotkey);
        Assert.False(new HotkeyCombo('1', HotkeyModifiers.Shift).IsValidGlobalHotkey, "Shift alone would swallow typing");
        Assert.False(new HotkeyCombo('1', HotkeyModifiers.None).IsValidGlobalHotkey);
        Assert.True(new HotkeyCombo(0x7B, HotkeyModifiers.None).IsValidGlobalHotkey, "F12");
        Assert.True(new HotkeyCombo(HotkeyCombo.VkPrintScreen, HotkeyModifiers.None).IsValidGlobalHotkey);
        Assert.False(new HotkeyCombo(0x11, HotkeyModifiers.Control).IsValidGlobalHotkey, "a modifier key alone");
    }
}

public class FileNamingTests
{
    [Fact]
    public void FilenameFormat()
    {
        var date = new DateTime(2026, 10, 12, 9, 41, 7);
        Assert.Equal("Screenshot 2026-10-12 at 09.41.07", FileNaming.BaseFilename("Screenshot", date));
        Assert.Equal("2026-10-12 at 09.41.07", FileNaming.BaseFilename("  ", date));
        Assert.Equal("a-b-c 2026-10-12 at 09.41.07", FileNaming.BaseFilename("a/b:c", date));
    }

    [Fact]
    public void UniquePathAvoidsCollisions()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"EasyScreenNames-{Guid.NewGuid()}");
        Directory.CreateDirectory(folder);
        try
        {
            var first = FileNaming.UniquePath(folder, "Shot", "png");
            Assert.Equal(Path.Combine(folder, "Shot.png"), first);
            File.WriteAllText(first, "");
            var second = FileNaming.UniquePath(folder, "Shot", "png");
            Assert.Equal(Path.Combine(folder, "Shot (2).png"), second);
            File.WriteAllText(second, "");
            Assert.Equal(Path.Combine(folder, "Shot (3).png"), FileNaming.UniquePath(folder, "Shot", "png"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void FormatForPath()
    {
        Assert.Equal(ImageFormatKind.Jpeg, SettingsEnums.FormatForPath(@"C:\a\b.JPEG"));
        Assert.Equal(ImageFormatKind.Png, SettingsEnums.FormatForPath("b.png"));
    }
}

public class LibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"EasyScreenLibrary-{Guid.NewGuid()}");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private static readonly byte[] FakePng = [0x89, 0x50, 0x4E, 0x47];

    private ScreenshotItem Add(LibraryStore store, DateTime created, string? export = null) =>
        store.Add(created, 2, 120, 80, export, () => FakePng, () => [1, 2, 3]);

    [Fact]
    public void AddKeepsNewestFirstAndPersists()
    {
        var store = new LibraryStore(_root);
        var now = DateTime.Now;
        var older = Add(store, now.AddHours(-1));
        var newer = Add(store, now, @"C:\x.png");
        var middle = Add(store, now.AddMinutes(-1));
        Assert.Equal([newer.Id, middle.Id, older.Id], store.Items.Select(i => i.Id));
        store.Flush();

        var reloaded = new LibraryStore(_root);
        Assert.Equal([newer.Id, middle.Id, older.Id], reloaded.Items.Select(i => i.Id));
        Assert.Equal(@"C:\x.png", reloaded.Items[0].ExportPath);
        Assert.Equal(2, reloaded.Items[0].Scale);
        Assert.Equal(FakePng, File.ReadAllBytes(reloaded.OriginalPath(newer.Id)));
        Assert.True(File.Exists(reloaded.ThumbnailPath(newer.Id)));
    }

    [Fact]
    public void EditsRoundTrip()
    {
        var store = new LibraryStore(_root);
        var item = Add(store, DateTime.Now);
        var annotations = new[]
        {
            Annotation.Create(new StepShape(new StepMarker(new PointD(10, 10), 1, 32)), Rgba.Red, 0),
            Annotation.Create(new HighlightBoxShape(new RectD(1, 1, 50, 10)), Rgba.Yellow, 0),
        };
        store.SaveEdits(item.Id, annotations, null);
        Assert.Equal(2, store.Items[0].AnnotationCount);
        store.SetExportPath(item.Id, @"C:\saved.png");
        store.Flush();
        var reloaded = new LibraryStore(_root);
        Assert.Equal(annotations, reloaded.LoadAnnotations(item.Id));
        Assert.Equal(@"C:\saved.png", reloaded.Items[0].ExportPath);
        Assert.Equal(2, reloaded.Items[0].AnnotationCount);
    }

    [Fact]
    public void DeleteAndRetentionKeepOpenItems()
    {
        var store = new LibraryStore(_root);
        var now = DateTime.Now;
        var old = Add(store, now.AddDays(-10));
        var oldButOpen = Add(store, now.AddDays(-9));
        var recent = Add(store, now.AddHours(-1));
        store.Flush();

        Assert.Empty(store.ApplyRetention(LibraryRetention.Forever, now: now));
        Assert.Equal(3, store.Items.Count);

        var expired = store.ApplyRetention(LibraryRetention.OneWeek, new HashSet<Guid> { oldButOpen.Id }, now);
        Assert.Equal([old.Id], expired);
        store.Flush();
        Assert.False(Directory.Exists(store.FolderFor(old.Id)));

        store.Delete([recent.Id]);
        store.Flush();
        Assert.Equal([oldButOpen.Id], store.Items.Select(i => i.Id));
        Assert.Equal([oldButOpen.Id], new LibraryStore(_root).Items.Select(i => i.Id));
    }

    [Fact]
    public void IgnoresUnfinishedFolders()
    {
        Directory.CreateDirectory(Path.Combine(_root, "garbage"));
        Assert.Empty(new LibraryStore(_root).Items);
    }
}
