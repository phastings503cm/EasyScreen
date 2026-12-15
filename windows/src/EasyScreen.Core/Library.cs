using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EasyScreen.Core;

public static class FileNaming
{
    /// <summary>"Screenshot 2026-10-12 at 09.41.07"</summary>
    public static string BaseFilename(string prefix, DateTime date)
    {
        var stamp = date.ToString("yyyy-MM-dd 'at' HH.mm.ss", CultureInfo.InvariantCulture);
        var clean = Sanitize((prefix ?? "").Trim());
        return clean.Length == 0 ? stamp : $"{clean} {stamp}";
    }

    /// <summary>A path in <paramref name="folder"/> that doesn't collide with an existing file: "name.png", "name (2).png", …</summary>
    public static string UniquePath(string folder, string baseName, string extension)
    {
        var candidate = Path.Combine(folder, $"{baseName}.{extension}");
        int counter = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, $"{baseName} ({counter}).{extension}");
            counter++;
        }
        return candidate;
    }

    public static string Sanitize(string name)
    {
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars()) { '/', ':', '\\', '?', '%', '*', '|', '"', '<', '>' };
        return string.Concat(name.Select(c => invalid.Contains(c) ? '-' : c));
    }
}

/// <summary>One screenshot in the library.</summary>
public sealed record ScreenshotItem(
    Guid Id,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    double Scale,
    int PixelWidth,
    int PixelHeight,
    string? ExportPath,
    int AnnotationCount);

/// <summary>
/// Every capture is kept here (independently of the after-capture actions) with its original
/// pixels, its annotations and a thumbnail:
/// <code>
///   root/ID/original.png
///   root/ID/annotations.json
///   root/ID/thumbnail.jpg
///   root/ID/item.json      (written last; a folder without it is an unfinished write)
/// </code>
/// Annotations stay editable: the original is never overwritten. Writes happen on a background queue.
/// </summary>
public sealed class LibraryStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly SerialQueue _io = new();
    private readonly Action<string> _deleteFolder;
    private List<ScreenshotItem> _items = [];

    /// <param name="deleteFolder">How deleted screenshots go away (the app uses the Recycle Bin; tests delete outright).</param>
    public LibraryStore(string root, Action<string>? deleteFolder = null)
    {
        Root = root;
        _deleteFolder = deleteFolder ?? (path => { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); });
        Reload();
    }

    public string Root { get; }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<ScreenshotItem> Items => _items;

    /// <summary>Raised on the calling thread after items are added, edited or removed.</summary>
    public event Action? Changed;

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EasyScreen", "Library");

    public string FolderFor(Guid id) => Path.Combine(Root, id.ToString("D").ToUpperInvariant());
    public string OriginalPath(Guid id) => Path.Combine(FolderFor(id), "original.png");
    public string AnnotationsPath(Guid id) => Path.Combine(FolderFor(id), "annotations.json");
    public string ThumbnailPath(Guid id) => Path.Combine(FolderFor(id), "thumbnail.jpg");
    public string MetadataPath(Guid id) => Path.Combine(FolderFor(id), "item.json");

    public ScreenshotItem? Item(Guid id) => _items.FirstOrDefault(i => i.Id == id);

    public void Reload()
    {
        var items = new List<ScreenshotItem>();
        if (Directory.Exists(Root))
        {
            foreach (var folder in Directory.EnumerateDirectories(Root))
            {
                var meta = Path.Combine(folder, "item.json");
                if (!File.Exists(meta)) continue;
                try
                {
                    if (JsonSerializer.Deserialize<ScreenshotItem>(File.ReadAllText(meta), Json) is { } item) items.Add(item);
                }
                catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
                {
                    // Damaged entry: ignore it.
                }
            }
        }
        _items = items.OrderByDescending(i => i.CreatedAt).ToList();
        Changed?.Invoke();
    }

    /// <summary>
    /// Adds a capture. The item is available immediately; <paramref name="encodeOriginal"/> and
    /// <paramref name="encodeThumbnail"/> run on the background queue.
    /// </summary>
    public ScreenshotItem Add(DateTime createdAt, double scale, int pixelWidth, int pixelHeight, string? exportPath,
                              Func<byte[]> encodeOriginal, Func<byte[]?>? encodeThumbnail, Action? written = null)
    {
        var now = DateTime.Now;
        var item = new ScreenshotItem(Guid.NewGuid(), createdAt, now, scale, pixelWidth, pixelHeight, exportPath, 0);
        int index = _items.FindIndex(i => i.CreatedAt <= item.CreatedAt);
        _items.Insert(index < 0 ? _items.Count : index, item);

        string folder = FolderFor(item.Id), original = OriginalPath(item.Id), thumb = ThumbnailPath(item.Id), meta = MetadataPath(item.Id);
        var metadata = JsonSerializer.Serialize(item, Json);
        _io.Enqueue(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                WriteAtomic(original, encodeOriginal());
                if (encodeThumbnail?.Invoke() is { } jpeg) WriteAtomic(thumb, jpeg);
                // item.json last: a folder without it is an unfinished write and is ignored.
                WriteAtomic(meta, System.Text.Encoding.UTF8.GetBytes(metadata));
            }
            finally
            {
                written?.Invoke();
            }
        });
        Changed?.Invoke();
        return item;
    }

    public IReadOnlyList<Annotation> LoadAnnotations(Guid id)
    {
        try
        {
            var path = AnnotationsPath(id);
            return File.Exists(path) ? AnnotationJson.Deserialize(File.ReadAllText(path)) : [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Stores the annotations and (optionally) a fresh thumbnail.</summary>
    public void SaveEdits(Guid id, IReadOnlyList<Annotation> annotations, Func<byte[]?>? encodeThumbnail)
    {
        int index = _items.FindIndex(i => i.Id == id);
        if (index < 0) return;
        var item = _items[index] with { UpdatedAt = DateTime.Now, AnnotationCount = annotations.Count };
        _items[index] = item;

        var json = AnnotationJson.Serialize(annotations);
        var metadata = JsonSerializer.Serialize(item, Json);
        string folder = FolderFor(id), annPath = AnnotationsPath(id), thumb = ThumbnailPath(id), meta = MetadataPath(id);
        _io.Enqueue(() =>
        {
            if (!Directory.Exists(folder)) return;
            WriteAtomic(annPath, System.Text.Encoding.UTF8.GetBytes(json));
            if (encodeThumbnail?.Invoke() is { } jpeg) WriteAtomic(thumb, jpeg);
            WriteAtomic(meta, System.Text.Encoding.UTF8.GetBytes(metadata));
        });
        Changed?.Invoke();
    }

    public void SetExportPath(Guid id, string? path)
    {
        int index = _items.FindIndex(i => i.Id == id);
        if (index < 0 || _items[index].ExportPath == path) return;
        var item = _items[index] with { ExportPath = path };
        _items[index] = item;
        var metadata = JsonSerializer.Serialize(item, Json);
        var meta = MetadataPath(id);
        var folder = FolderFor(id);
        _io.Enqueue(() =>
        {
            if (Directory.Exists(folder)) WriteAtomic(meta, System.Text.Encoding.UTF8.GetBytes(metadata));
        });
        Changed?.Invoke();
    }

    /// <summary>Deletes screenshots (exported copies are left alone).</summary>
    public void Delete(IEnumerable<Guid> ids)
    {
        var set = ids.ToHashSet();
        if (set.Count == 0) return;
        foreach (var id in set)
        {
            var folder = FolderFor(id);
            _io.Enqueue(() => _deleteFolder(folder));
        }
        _items.RemoveAll(i => set.Contains(i.Id));
        Changed?.Invoke();
    }

    /// <summary>Deletes screenshots older than the retention period, except <paramref name="keeping"/> (e.g. ones open in an editor).</summary>
    public IReadOnlyList<Guid> ApplyRetention(LibraryRetention retention, ISet<Guid>? keeping = null, DateTime? now = null)
    {
        if (retention.MaxAge() is not { } maxAge) return [];
        var reference = now ?? DateTime.Now;
        var expired = _items.Where(i => reference - i.CreatedAt > maxAge && !(keeping?.Contains(i.Id) ?? false)).Select(i => i.Id).ToList();
        if (expired.Count == 0) return expired;
        var folders = expired.Select(FolderFor).ToList();
        _items.RemoveAll(i => expired.Contains(i.Id));
        // Expired screenshots are removed outright, not recycled.
        _io.Enqueue(() =>
        {
            foreach (var folder in folders)
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        });
        Changed?.Invoke();
        return expired;
    }

    public void RemoveAll(ISet<Guid>? keeping = null) =>
        Delete(_items.Select(i => i.Id).Where(id => !(keeping?.Contains(id) ?? false)).ToList());

    /// <summary>Waits for background writes (tests and quitting).</summary>
    public void Flush() => _io.Flush();

    private static void WriteAtomic(string path, byte[] data)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Runs actions one at a time, in order, off the calling thread. Exceptions are swallowed.</summary>
public sealed class SerialQueue
{
    private readonly object _lock = new();
    private Task _tail = Task.CompletedTask;

    public void Enqueue(Action action)
    {
        lock (_lock)
        {
            _tail = _tail.ContinueWith(_ =>
            {
                try { action(); }
                catch (Exception) { /* best effort: a failed write must not stop later ones */ }
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }

    public void Flush()
    {
        Task tail;
        lock (_lock) tail = _tail;
        tail.Wait();
    }
}
