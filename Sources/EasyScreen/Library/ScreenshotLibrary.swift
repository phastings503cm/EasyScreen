import AppKit
import ImageIO

/// One screenshot in the library.
struct ScreenshotItem: Identifiable, Codable, Equatable, Hashable {
    let id: UUID
    var createdAt: Date
    /// Changes whenever the annotations do; drives thumbnail refreshes.
    var updatedAt: Date
    var scale: Double
    var pixelWidth: Int
    var pixelHeight: Int
    /// The exported file (auto-saved, saved from the editor, or the file an
    /// opened image came from). `Save` in the editor writes here.
    var exportPath: String?
    var annotationCount: Int

    var exportURL: URL? { exportPath.map { URL(fileURLWithPath: $0) } }
}

enum LibraryRetention: String, CaseIterable, Identifiable {
    case forever, threeMonths, oneMonth, oneWeek, oneDay

    var id: String { rawValue }

    var title: String {
        switch self {
        case .forever: return "Forever"
        case .threeMonths: return "3 months"
        case .oneMonth: return "1 month"
        case .oneWeek: return "1 week"
        case .oneDay: return "1 day"
        }
    }

    var maxAge: TimeInterval? {
        let day: TimeInterval = 24 * 60 * 60
        switch self {
        case .forever: return nil
        case .threeMonths: return 90 * day
        case .oneMonth: return 30 * day
        case .oneWeek: return 7 * day
        case .oneDay: return day
        }
    }
}

/// Every capture is kept here (independently of the after-capture actions)
/// with its original pixels, its annotations and a thumbnail:
///
///     <root>/<id>/original.png
///     <root>/<id>/annotations.json
///     <root>/<id>/thumbnail.jpg
///     <root>/<id>/item.json
///
/// Annotations stay editable: the original is never overwritten.
@MainActor
final class ScreenshotLibrary: ObservableObject {
    static let shared = ScreenshotLibrary(root: ScreenshotLibrary.defaultRoot)

    /// Newest first.
    @Published private(set) var items: [ScreenshotItem] = []
    let root: URL

    private let io = DispatchQueue(label: "EasyScreen.library", qos: .utility)
    /// Originals that may not be on disk yet.
    private var pendingImages: [UUID: CGImage] = [:]
    private let thumbnails = NSCache<NSString, NSImage>()

    static var defaultRoot: URL {
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask).first
            ?? URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("Library/Application Support")
        let bundleID = Bundle.main.bundleIdentifier ?? "EasyScreen"
        return support.appendingPathComponent(bundleID, isDirectory: true).appendingPathComponent("Library", isDirectory: true)
    }

    /// User deletions go to the Trash; tests delete outright instead.
    private let trashesDeletedItems: Bool

    init(root: URL, trashesDeletedItems: Bool = true) {
        self.root = root
        self.trashesDeletedItems = trashesDeletedItems
        thumbnails.countLimit = 400
        reload()
    }

    // MARK: Paths

    func folder(for id: UUID) -> URL { root.appendingPathComponent(id.uuidString, isDirectory: true) }
    private func originalURL(_ id: UUID) -> URL { folder(for: id).appendingPathComponent("original.png") }
    private func annotationsURL(_ id: UUID) -> URL { folder(for: id).appendingPathComponent("annotations.json") }
    private func thumbnailURL(_ id: UUID) -> URL { folder(for: id).appendingPathComponent("thumbnail.jpg") }
    private func metadataURL(_ id: UUID) -> URL { folder(for: id).appendingPathComponent("item.json") }

    private static let encoder: JSONEncoder = {
        let e = JSONEncoder()
        e.dateEncodingStrategy = .iso8601
        return e
    }()

    private static let decoder: JSONDecoder = {
        let d = JSONDecoder()
        d.dateDecodingStrategy = .iso8601
        return d
    }()

    func item(withID id: UUID) -> ScreenshotItem? {
        items.first { $0.id == id }
    }

    // MARK: Loading

    func reload() {
        let fm = FileManager.default
        let folders = (try? fm.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)) ?? []
        items = folders.compactMap { folder in
            guard let data = try? Data(contentsOf: folder.appendingPathComponent("item.json")) else { return nil }
            return try? Self.decoder.decode(ScreenshotItem.self, from: data)
        }
        .sorted { $0.createdAt > $1.createdAt }
    }

    /// The screenshot's original pixels.
    func capture(for item: ScreenshotItem) -> CapturedImage? {
        if let image = pendingImages[item.id] {
            return CapturedImage(image: image, scale: CGFloat(item.scale), date: item.createdAt)
        }
        guard let source = CGImageSourceCreateWithURL(originalURL(item.id) as CFURL, nil),
              let image = CGImageSourceCreateImageAtIndex(source, 0, [kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
        else { return nil }
        return CapturedImage(image: image, scale: CGFloat(item.scale), date: item.createdAt)
    }

    func annotations(for item: ScreenshotItem) -> [Annotation] {
        guard let data = try? Data(contentsOf: annotationsURL(item.id)) else { return [] }
        return (try? Self.decoder.decode([Annotation].self, from: data)) ?? []
    }

    /// The annotated image, as it would be exported.
    func renderedImage(for item: ScreenshotItem) -> CapturedImage? {
        guard let capture = capture(for: item) else { return nil }
        let model = EditorModel(capture: capture, annotations: annotations(for: item))
        guard let image = model.renderImage() else { return nil }
        return CapturedImage(image: image, scale: capture.scale, date: capture.date)
    }

    // MARK: Adding

    /// Adds a capture. The item is available immediately; files are written in
    /// the background.
    @discardableResult
    func add(_ capture: CapturedImage, exportURL: URL?) -> ScreenshotItem {
        let item = ScreenshotItem(id: UUID(), createdAt: capture.date, updatedAt: Date(), scale: Double(capture.scale),
                               pixelWidth: capture.image.width, pixelHeight: capture.image.height,
                               exportPath: exportURL?.path, annotationCount: 0)
        pendingImages[item.id] = capture.image
        let thumbnail = Self.makeThumbnail(capture.image)
        if let thumbnail { thumbnails.setObject(NSImage(cgImage: thumbnail, size: .zero), forKey: cacheKey(item)) }

        items.insert(item, at: items.firstIndex { $0.createdAt <= item.createdAt } ?? items.count)

        let folder = folder(for: item.id), original = originalURL(item.id)
        let thumbURL = thumbnailURL(item.id), metaURL = metadataURL(item.id)
        let image = capture.image, scale = capture.scale
        let metadata = try? Self.encoder.encode(item)
        io.async { [weak self] in
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            if let png = ImageOutput.data(for: image, scale: scale, format: .png) {
                try? png.write(to: original, options: .atomic)
            }
            if let thumbnail, let jpeg = Self.jpegData(thumbnail) { try? jpeg.write(to: thumbURL, options: .atomic) }
            // item.json last: a folder without it is an unfinished write and is ignored.
            try? metadata?.write(to: metaURL, options: .atomic)
            DispatchQueue.main.async { self?.pendingImages[item.id] = nil }
        }
        return item
    }

    /// Copies an image file into the library; saving from the editor still
    /// writes back to the original file.
    func importImage(at url: URL) -> ScreenshotItem? {
        guard let capture = CapturedImage.load(from: url) else { return nil }
        return add(capture, exportURL: url)
    }

    // MARK: Updating

    /// Stores the annotations and refreshes the thumbnail from `rendered`.
    func saveEdits(for id: UUID, annotations: [Annotation], rendered: CGImage?) {
        guard let index = items.firstIndex(where: { $0.id == id }) else { return }
        var item = items[index]
        item.updatedAt = Date()
        item.annotationCount = annotations.count
        let thumbnail = rendered.flatMap { Self.makeThumbnail($0) }
        if let thumbnail { thumbnails.setObject(NSImage(cgImage: thumbnail, size: .zero), forKey: cacheKey(item)) }
        items[index] = item

        let annotationData = try? Self.encoder.encode(annotations)
        let metadata = try? Self.encoder.encode(item)
        let annURL = annotationsURL(id), thumbURL = thumbnailURL(id), metaURL = metadataURL(id), folder = folder(for: id)
        io.async {
            guard FileManager.default.fileExists(atPath: folder.path) else { return }
            try? annotationData?.write(to: annURL, options: .atomic)
            if let thumbnail, let jpeg = Self.jpegData(thumbnail) { try? jpeg.write(to: thumbURL, options: .atomic) }
            try? metadata?.write(to: metaURL, options: .atomic)
        }
    }

    func setExportURL(_ url: URL?, for id: UUID) {
        guard let index = items.firstIndex(where: { $0.id == id }), items[index].exportPath != url?.path else { return }
        items[index].exportPath = url?.path
        let metadata = try? Self.encoder.encode(items[index]), metaURL = metadataURL(id)
        io.async { try? metadata?.write(to: metaURL, options: .atomic) }
    }

    // MARK: Removing

    /// Moves screenshots to the Trash (exported copies are left alone).
    func moveToTrash(_ ids: [UUID]) {
        for id in ids {
            let folder = folder(for: id)
            let trash = trashesDeletedItems
            io.async {
                if trash {
                    try? FileManager.default.trashItem(at: folder, resultingItemURL: nil)
                } else {
                    try? FileManager.default.removeItem(at: folder)
                }
            }
            pendingImages[id] = nil
        }
        items.removeAll { ids.contains($0.id) }
    }

    /// Deletes screenshots older than the retention period, except `keeping`
    /// (e.g. the one open in the editor).
    func applyRetention(_ retention: LibraryRetention, keeping: Set<UUID> = [], now: Date = Date()) {
        guard let maxAge = retention.maxAge else { return }
        let expired = items.filter { now.timeIntervalSince($0.createdAt) > maxAge && !keeping.contains($0.id) }.map(\.id)
        guard !expired.isEmpty else { return }
        let folders = expired.map { folder(for: $0) }
        items.removeAll { expired.contains($0.id) }
        io.async { for folder in folders { try? FileManager.default.removeItem(at: folder) } }
    }

    func removeAll(keeping: Set<UUID> = []) {
        let ids = items.map(\.id).filter { !keeping.contains($0) }
        moveToTrash(ids)
    }

    /// Waits for background writes (used by tests and at quit).
    nonisolated func flush() {
        io.sync {}
    }

    // MARK: Thumbnails

    private func cacheKey(_ item: ScreenshotItem) -> NSString {
        "\(item.id.uuidString)-\(item.updatedAt.timeIntervalSince1970)" as NSString
    }

    func cachedThumbnail(for item: ScreenshotItem) -> NSImage? {
        thumbnails.object(forKey: cacheKey(item))
    }

    func loadThumbnail(for item: ScreenshotItem) async -> NSImage? {
        if let cached = cachedThumbnail(for: item) { return cached }
        let url = thumbnailURL(item.id)
        let image = await Task.detached(priority: .userInitiated) { NSImage(contentsOf: url) }.value
        if let image { thumbnails.setObject(image, forKey: cacheKey(item)) }
        return image
    }

    nonisolated static func makeThumbnail(_ image: CGImage, maxPixels: Int = 640) -> CGImage? {
        let scale = min(1, CGFloat(maxPixels) / CGFloat(max(image.width, image.height)))
        let width = max(1, Int(CGFloat(image.width) * scale)), height = max(1, Int(CGFloat(image.height) * scale))
        guard let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                  bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
        else { return nil }
        ctx.setFillColor(CGColor(gray: 1, alpha: 1))
        ctx.fill(CGRect(x: 0, y: 0, width: width, height: height))
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        return ctx.makeImage()
    }

    nonisolated private static func jpegData(_ image: CGImage) -> Data? {
        NSBitmapImageRep(cgImage: image).representation(using: .jpeg, properties: [.compressionFactor: 0.82])
    }
}
