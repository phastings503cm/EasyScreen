using EasyScreen.Rendering;
using EasyScreen.Support;

namespace EasyScreen.Editor;

/// <summary>One screenshot being edited: its original pixels, annotations (state) and where it lives.</summary>
internal sealed class EditorDocument : IDisposable
{
    public EditorDocument(CapturedImage image, IReadOnlyList<Annotation> annotations, Guid? libraryId, string? exportPath, EditorDefaults defaults)
    {
        Image = image;
        LibraryId = libraryId;
        ExportPath = exportPath;
        State = new EditorState(image.Width, image.Height, image.Scale, image.Date, defaults, annotations);
        Renderer = new AnnotationRenderer(image.Bitmap, image.Scale);
        if (libraryId is { } id) App.Library.SetOpen(id, true);
    }

    public CapturedImage Image { get; }
    public EditorState State { get; }
    public AnnotationRenderer Renderer { get; }
    public Guid? LibraryId { get; }
    public string? ExportPath { get; set; }

    /// <summary>Annotations version that was last written to the library.</summary>
    public int SavedVersion { get; set; }

    public string Title
    {
        get
        {
            if (ExportPath is { } path) return Path.GetFileName(path);
            return FileNaming.BaseFilename(App.Settings.FilenamePrefix, Image.Date);
        }
    }

    /// <summary>The finished image (full resolution, every annotation applied).</summary>
    public Bitmap RenderExport() => Renderer.Render(State.Annotations);

    /// <summary>Opens a library screenshot for editing.</summary>
    public static EditorDocument? FromLibrary(Guid id)
    {
        var item = App.Library.Store.Item(id);
        var image = App.Library.LoadOriginal(id);
        if (item is null || image is null) return null;
        var doc = new EditorDocument(image, App.Library.LoadAnnotations(id), id, item.ExportPath, App.Settings.Editor);
        doc.SavedVersion = doc.State.AnnotationsVersion;
        return doc;
    }

    public void Dispose()
    {
        if (LibraryId is { } id) App.Library.SetOpen(id, false);
        Renderer.Dispose();
        Image.Dispose();
    }
}
