import AppKit
import XCTest
@testable import EasyScreen

@MainActor
final class LibraryTests: XCTestCase {
    private var root: URL!

    override func setUp() {
        root = FileManager.default.temporaryDirectory.appendingPathComponent("EasyScreenLibraryTests-\(UUID().uuidString)")
    }

    override func tearDown() {
        try? FileManager.default.removeItem(at: root)
    }

    private func makeLibrary() -> ScreenshotLibrary {
        ScreenshotLibrary(root: root, trashesDeletedItems: false)
    }

    private func capture(at date: Date, width: Int = 120, height: Int = 80) -> CapturedImage {
        CapturedImage(image: FeatureImages.noise(width: width, height: height), scale: 2, date: date)
    }

    func testAddKeepsNewestFirstAndPersistsToDisk() throws {
        let library = makeLibrary()
        let now = Date()
        let older = library.add(capture(at: now.addingTimeInterval(-3600)), exportURL: nil)
        let newer = library.add(capture(at: now), exportURL: URL(fileURLWithPath: "/tmp/x.png"))
        let middle = library.add(capture(at: now.addingTimeInterval(-60)), exportURL: nil)
        XCTAssertEqual(library.items.map(\.id), [newer.id, middle.id, older.id])

        // The original is usable before the background write finishes…
        XCTAssertEqual(library.capture(for: newer)?.image.width, 120)

        // …and everything is on disk afterwards.
        library.flush()
        let reloaded = ScreenshotLibrary(root: root, trashesDeletedItems: false)
        XCTAssertEqual(reloaded.items.map(\.id), [newer.id, middle.id, older.id])
        let loaded = try XCTUnwrap(reloaded.capture(for: reloaded.items[0]))
        XCTAssertEqual(loaded.image.width, 120)
        XCTAssertEqual(loaded.scale, 2)
        XCTAssertEqual(reloaded.items[0].exportURL?.path, "/tmp/x.png")
    }

    func testEditsRoundTripEveryAnnotationKind() throws {
        let library = makeLibrary()
        let item = library.add(capture(at: Date()), exportURL: nil)
        let annotations: [Annotation] = [
            Annotation(kind: .rectangle(CGRect(x: 1, y: 2, width: 30, height: 20)), color: .red, lineWidth: 4),
            Annotation(kind: .ellipse(CGRect(x: 5, y: 5, width: 10, height: 10)), color: .blue, lineWidth: 2),
            Annotation(kind: .arrow(from: .zero, to: CGPoint(x: 40, y: 30)), color: .green, lineWidth: 3),
            Annotation(kind: .text(Annotation.TextBox(origin: CGPoint(x: 3, y: 4), string: "Hi\nthere", fontSize: 18,
                                                      hasBackground: true, backgroundColor: NSColor(hexString: "#FFFFFFFF")!, isBold: false,
                                                      replacing: CGRect(x: 3, y: 4, width: 20, height: 10))),
                       color: .black, lineWidth: 0),
            Annotation(kind: .obfuscate(Obfuscation(rect: CGRect(x: 10, y: 10, width: 20, height: 10), style: .blur, strength: 9)),
                       color: .red, lineWidth: 0),
            Annotation(kind: .highlight([CGPoint(x: 1, y: 1), CGPoint(x: 20, y: 3), CGPoint(x: 40, y: 2)]),
                       color: NSColor(hexString: "#FFCC00FF")!, lineWidth: 18),
        ]
        library.saveEdits(for: item.id, annotations: annotations, rendered: nil)
        XCTAssertEqual(library.items.first?.annotationCount, 6)
        library.flush()

        let reloaded = ScreenshotLibrary(root: root, trashesDeletedItems: false)
        let decoded = reloaded.annotations(for: try XCTUnwrap(reloaded.items.first))
        XCTAssertEqual(decoded.count, annotations.count)
        for (a, b) in zip(annotations, decoded) {
            XCTAssertEqual(a.id, b.id)
            XCTAssertEqual(a.kind, b.kind)
            XCTAssertEqual(a.lineWidth, b.lineWidth)
            XCTAssertEqual(a.color.hexString, b.color.hexString)
        }
    }

    func testRenderedImageIncludesAnnotations() throws {
        let library = makeLibrary()
        let item = library.add(CapturedImage(image: TestImages.solid(width: 100, height: 60), scale: 2, date: Date()), exportURL: nil)
        library.saveEdits(for: item.id, annotations: [
            Annotation(kind: .obfuscate(Obfuscation(rect: CGRect(x: 0, y: 0, width: 50, height: 30), style: .redact, strength: 10)),
                       color: .red, lineWidth: 0),
        ], rendered: nil)
        library.flush()
        let rendered = try XCTUnwrap(library.renderedImage(for: try XCTUnwrap(library.items.first)))
        let pixels = FeatureImages.pixels(rendered.image)
        XCTAssertLessThan(pixels[0], 30, "redaction drawn")
    }

    func testExportURLAndThumbnailUpdates() async throws {
        let library = makeLibrary()
        let item = library.add(capture(at: Date()), exportURL: nil)
        let thumb = await library.loadThumbnail(for: item)
        XCTAssertNotNil(thumb)
        library.setExportURL(URL(fileURLWithPath: "/tmp/saved.png"), for: item.id)
        XCTAssertEqual(library.items.first?.exportPath, "/tmp/saved.png")
        let before = try XCTUnwrap(library.items.first).updatedAt
        library.saveEdits(for: item.id, annotations: [], rendered: TestImages.solid(width: 50, height: 50))
        XCTAssertGreaterThan(try XCTUnwrap(library.items.first).updatedAt, before)
        let refreshed = await library.loadThumbnail(for: try XCTUnwrap(library.items.first))
        XCTAssertNotNil(refreshed)
    }

    func testDeleteAndRetention() {
        let library = makeLibrary()
        let now = Date()
        let old = library.add(capture(at: now.addingTimeInterval(-10 * 24 * 3600)), exportURL: nil)
        let oldButOpen = library.add(capture(at: now.addingTimeInterval(-9 * 24 * 3600)), exportURL: nil)
        let recent = library.add(capture(at: now.addingTimeInterval(-3600)), exportURL: nil)
        library.flush()

        library.applyRetention(.forever, now: now)
        XCTAssertEqual(library.items.count, 3)

        library.applyRetention(.oneWeek, keeping: [oldButOpen.id], now: now)
        XCTAssertEqual(Set(library.items.map(\.id)), [oldButOpen.id, recent.id])
        library.flush()
        XCTAssertFalse(FileManager.default.fileExists(atPath: library.folder(for: old.id).path))

        library.moveToTrash([recent.id])
        library.flush()
        XCTAssertEqual(library.items.map(\.id), [oldButOpen.id])
        XCTAssertEqual(ScreenshotLibrary(root: root, trashesDeletedItems: false).items.map(\.id), [oldButOpen.id])
    }

    func testIgnoresUnfinishedFolders() throws {
        try FileManager.default.createDirectory(at: root.appendingPathComponent("garbage"), withIntermediateDirectories: true)
        XCTAssertTrue(makeLibrary().items.isEmpty)
    }
}

final class HighlighterTests: XCTestCase {
    func testMultiplyKeepsDarkTextDarkAndTintsLightAreas() throws {
        // Left half white, right half black.
        let width = 100, height = 40
        let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(CGColor(gray: 1, alpha: 1)); ctx.fill(CGRect(x: 0, y: 0, width: 50, height: 40))
        ctx.setFillColor(CGColor(gray: 0, alpha: 1)); ctx.fill(CGRect(x: 50, y: 0, width: 50, height: 40))
        let model = FeatureImages.makeModel(ctx.makeImage()!, scale: 1)
        let yellow = NSColor(srgbRed: 1, green: 0.8, blue: 0, alpha: 1)
        model.add(Annotation(kind: .highlight([CGPoint(x: 5, y: 20), CGPoint(x: 95, y: 20)]), color: yellow, lineWidth: 16))
        let pixels = FeatureImages.pixels(try XCTUnwrap(model.renderImage()))

        let onWhite = (20 * width + 25) * 4
        XCTAssertGreaterThan(pixels[onWhite], 200)          // red channel stays high
        XCTAssertLessThan(pixels[onWhite + 2], 80)          // blue pulled down → yellow tint
        let onBlack = (20 * width + 75) * 4
        XCTAssertLessThan(Int(pixels[onBlack]) + Int(pixels[onBlack + 1]) + Int(pixels[onBlack + 2]), 15, "black stays black")
        let outside = (2 * width + 25) * 4
        XCTAssertEqual(pixels[outside + 2], 255, "untouched outside the stroke")
    }

    func testOverlappingStrokeDoesNotDarkenItself() throws {
        let model = FeatureImages.makeModel(FeatureImages.text("", fontSize: 10, size: CGSize(width: 60, height: 60), scale: 1), scale: 1)
        // A stroke that goes right then doubles back: x≈30…40 is covered twice, x=15 once.
        model.add(Annotation(kind: .highlight([CGPoint(x: 10, y: 30), CGPoint(x: 50, y: 30), CGPoint(x: 30, y: 30)]),
                             color: NSColor(srgbRed: 1, green: 0.8, blue: 0.4, alpha: 1), lineWidth: 14))
        let pixels = FeatureImages.pixels(try XCTUnwrap(model.renderImage()))
        let a = (30 * 60 + 15) * 4, b = (30 * 60 + 35) * 4
        XCTAssertEqual(Int(pixels[a + 2]), Int(pixels[b + 2]), accuracy: 3)
    }

    func testHitTestingBoundsAndMove() {
        let a = Annotation(kind: .highlight([CGPoint(x: 0, y: 0), CGPoint(x: 100, y: 0)]), color: .yellow, lineWidth: 20)
        XCTAssertTrue(a.hitTest(CGPoint(x: 50, y: 8), tolerance: 2, includeInterior: false))
        XCTAssertFalse(a.hitTest(CGPoint(x: 50, y: 30), tolerance: 2, includeInterior: false))
        XCTAssertEqual(a.bounds, CGRect(x: -10, y: -10, width: 120, height: 20))
        XCTAssertEqual(a.offsetBy(dx: 5, dy: 5).bounds, CGRect(x: -5, y: -5, width: 120, height: 20))
    }

    func testHighlighterHasItsOwnStyle() {
        let model = FeatureImages.makeModel(TestImages.solid(width: 60, height: 60), scale: 1)
        model.color = .red
        model.lineWidth = 4
        model.tool = .highlighter
        XCTAssertTrue(model.editsHighlighterStyle)
        model.activeColor = .green
        model.activeLineWidth = 30
        XCTAssertEqual(model.color, .red, "pen color untouched")
        XCTAssertEqual(model.lineWidth, 4)
        model.tool = .rectangle
        XCTAssertEqual(model.activeColor, .red)
        XCTAssertEqual(model.activeLineWidthRange, 1...24)

        let mark = model.makeHighlight(at: .zero)
        XCTAssertEqual(mark.lineWidth, 30)
        XCTAssertEqual(mark.color, .green)
        model.add(mark)
        model.tool = .select
        model.selectedID = mark.id
        model.activeLineWidth = 12
        XCTAssertEqual(model.selected?.lineWidth, 12)
        model.color = .blue // pen color changes don't recolor a highlight
        XCTAssertEqual(model.selected?.color, .green)
    }
}

@MainActor
final class MainWindowTests: XCTestCase {
    func testMainWindowBuildsAndSwitchesBetweenGridAndEditorWithoutShowing() throws {
        let main = MainWindowController.shared
        XCTAssertFalse(main.isVisible)
        let window = try XCTUnwrap(main.window)
        XCTAssertGreaterThanOrEqual(window.minSize.width, 1000)
        XCTAssertNil(main.openItemID)
        main.showLibrary()
        XCTAssertEqual(window.title, "EasyScreen")
        XCTAssertFalse(main.isVisible, "switching views must not show the window by itself")
    }
}
