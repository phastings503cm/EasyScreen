using EasyScreen.Rendering;
using EasyScreen.Support;

namespace EasyScreen.Library;

/// <summary>
/// The app's view of the screenshot library: adds captures, loads originals / thumbnails,
/// saves edits and applies the retention setting without touching screenshots open in an editor.
/// </summary>
internal sealed class LibraryService
{
    private readonly Dictionary<Guid, Bitmap> _thumbnails = new();
    private readonly HashSet<Guid> _open = new();
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    public LibraryService(string root, bool useRecycleBin)
    {
        Store = new LibraryStore(root, useRecycleBin ? RecycleFolder : null);
        Store.Changed += () => Changed?.Invoke();
    }

    public LibraryStore Store { get; }
    public IReadOnlyList<ScreenshotItem> Items => Store.Items;

    /// <summary>Raised on the UI thread when items are added, removed or edited.</summary>
    public event Action? Changed;

    /// <summary>Raised when a thumbnail file was (re)written and should be reloaded.</summary>
    public event Action<Guid>? ThumbnailChanged;

    private static void RecycleFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(folder, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                                                                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (Exception) { /* left for the next retention pass */ }
        }
    }

    /// <summary>Stores a new capture (original pixels + thumbnail). The pixels are copied, so the caller keeps its bitmap.</summary>
    public ScreenshotItem Add(CapturedImage image, string? exportPath)
    {
        var copy = ImageIO.CloneArgb(image.Bitmap);
        double scale = image.Scale;
        ScreenshotItem? item = null;
        item = Store.Add(image.Date, scale, image.Width, image.Height, exportPath,
                         () => ImageIO.Encode(copy, scale, ImageFormatKind.Png),
                         () =>
                         {
                             using var thumb = ImageIO.MakeThumbnail(copy);
                             return ImageIO.EncodeJpeg(thumb, 82);
                         },
                         () =>
                         {
                             copy.Dispose();
                             // Posted, so it runs after Add has returned and `item` is set.
                             Post(() =>
                             {
                                 if (item is { } added) ThumbnailChanged?.Invoke(added.Id);
                             });
                         });
        return item;
    }

    public CapturedImage? LoadOriginal(Guid id)
    {
        Store.Flush();
        var item = Store.Item(id);
        if (item is null) return null;
        var bitmap = ImageIO.LoadBitmap(Store.OriginalPath(id));
        if (bitmap is null) return null;
        var argb = ImageIO.CloneArgb(bitmap);
        bitmap.Dispose();
        return new CapturedImage(argb, item.Scale, item.CreatedAt);
    }

    public IReadOnlyList<Annotation> LoadAnnotations(Guid id) => Store.LoadAnnotations(id);

    /// <summary>Saves annotations and re-renders the thumbnail from <paramref name="rendered"/> (taken over by this call).</summary>
    public void SaveEdits(Guid id, IReadOnlyList<Annotation> annotations, Bitmap? rendered)
    {
        Store.SaveEdits(id, annotations, rendered is null ? null : () =>
        {
            try
            {
                using var thumb = ImageIO.MakeThumbnail(rendered);
                return ImageIO.EncodeJpeg(thumb, 82);
            }
            finally
            {
                rendered.Dispose();
                Post(() => ThumbnailChanged?.Invoke(id));
            }
        });
    }

    public void SetExportPath(Guid id, string? path) => Store.SetExportPath(id, path);

    /// <summary>Cached thumbnail, or null while it is still being written.</summary>
    public Bitmap? Thumbnail(Guid id)
    {
        if (_thumbnails.TryGetValue(id, out var cached)) return cached;
        var path = Store.ThumbnailPath(id);
        if (!File.Exists(path)) return null;
        var bitmap = ImageIO.LoadBitmap(path);
        if (bitmap is not null) _thumbnails[id] = bitmap;
        return bitmap;
    }

    public void InvalidateThumbnail(Guid id)
    {
        if (_thumbnails.Remove(id, out var old)) old.Dispose();
    }

    public void Delete(IEnumerable<Guid> ids)
    {
        var list = ids.Where(id => !_open.Contains(id)).ToList();
        foreach (var id in list) InvalidateThumbnail(id);
        Store.Delete(list);
    }

    /// <summary>Marks a screenshot as open in an editor (retention and "delete" leave it alone).</summary>
    public void SetOpen(Guid id, bool open)
    {
        if (open) _open.Add(id);
        else _open.Remove(id);
    }

    public bool IsOpen(Guid id) => _open.Contains(id);

    public void ApplyRetention()
    {
        var expired = Store.ApplyRetention(App.Settings.LibraryRetention, _open);
        foreach (var id in expired) InvalidateThumbnail(id);
    }

    public void Flush() => Store.Flush();

    private void Post(Action action)
    {
        if (_ui is null) action();
        else _ui.Post(_ => action(), null);
    }
}
