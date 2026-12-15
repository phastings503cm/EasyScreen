import AppKit
import SwiftUI
import XCTest
@testable import EasyScreen

/// Renders the main UI surfaces to PNGs for visual review. Skipped unless
/// `EASYSCREEN_SNAPSHOT_DIR` is set:
///
///     EASYSCREEN_SNAPSHOT_DIR=/tmp/shots swift test --filter SnapshotRenderTests
@MainActor
final class SnapshotRenderTests: XCTestCase {
    private var outputDir: URL!

    override func setUpWithError() throws {
        guard let dir = ProcessInfo.processInfo.environment["EASYSCREEN_SNAPSHOT_DIR"] else {
            throw XCTSkip("Set EASYSCREEN_SNAPSHOT_DIR to render UI snapshots")
        }
        outputDir = URL(fileURLWithPath: dir, isDirectory: true)
        try FileManager.default.createDirectory(at: outputDir, withIntermediateDirectories: true)
    }

    func testRenderSelectionOverlay() throws {
        let screen = try XCTUnwrap(NSScreen.main)
        let size = screen.frame.size
        let scale = screen.backingScaleFactor
        let desktop = FakeDesktop.render(size: size, scale: scale)
        let snapshot = DisplaySnapshot(screen: screen, displayID: screen.displayID ?? 0, image: desktop)

        // One fake window so hover highlighting has something to find.
        let windowFrame = CGRect(x: screen.cgFrame.minX + size.width * 0.55, y: screen.cgFrame.minY + size.height * 0.2,
                                 width: size.width * 0.35, height: size.height * 0.5)
        let controller = SelectionOverlayController()

        // State 1: hovering a window (no drag yet).
        do {
            let (window, view) = makeOverlay(snapshot: snapshot,
                                             windows: [OnScreenWindow(frame: windowFrame, ownerName: "Fake")],
                                             controller: controller)
            let hover = CGPoint(x: windowFrame.midX - screen.cgFrame.minX, y: windowFrame.midY - screen.cgFrame.minY)
            view.updateMouse(global: NSPoint(x: screen.frame.minX + hover.x, y: screen.frame.maxY - hover.y))
            try saveLayerTree(view, name: "overlay-hover-window")
            window.close()
        }

        // State 2: dragging out a region.
        do {
            let (window, view) = makeOverlay(snapshot: snapshot, windows: [], controller: controller)
            let start = CGPoint(x: size.width * 0.15, y: size.height * 0.3)
            let end = CGPoint(x: size.width * 0.45, y: size.height * 0.62)
            view.mouseDown(with: mouseEvent(.leftMouseDown, at: start, in: window))
            view.mouseDragged(with: mouseEvent(.leftMouseDragged, at: end, in: window))
            try saveLayerTree(view, name: "overlay-dragging")
            window.close()
        }
    }

    func testRenderEditor() throws {
        let image = FakeDesktop.render(size: CGSize(width: 900, height: 560), scale: 2)
        let suite = "EasyScreenSnapshots-\(UUID().uuidString)"
        let controller = Self.makeEditorWindow(CapturedImage(image: image, scale: 2, date: Date()))
        defer { UserDefaults().removePersistentDomain(forName: suite) }
        let model = controller.model

        model.color = NSColor(hexString: "#FF3B30FF")!
        model.lineWidth = 5
        model.add(model.makeAnnotation(.ellipse(CGRect(x: 60, y: 70, width: 220, height: 120))))
        model.add(model.makeAnnotation(.rectangle(CGRect(x: 360, y: 60, width: 260, height: 160))))
        model.color = NSColor(hexString: "#007AFFFF")!
        model.add(model.makeAnnotation(.arrow(from: CGPoint(x: 700, y: 420), to: CGPoint(x: 520, y: 260))))
        model.color = NSColor(hexString: "#FF3B30FF")!
        model.add(model.makeAnnotation(.text(Annotation.TextBox(
            origin: CGPoint(x: 70, y: 260), string: "Label with background", fontSize: 24,
            hasBackground: true, backgroundColor: .white))))
        model.color = .white
        let plain = model.makeAnnotation(.text(Annotation.TextBox(
            origin: CGPoint(x: 70, y: 340), string: "Plain text, no background", fontSize: 24,
            hasBackground: false, backgroundColor: .white)))
        model.add(plain)
        model.tool = .select
        model.selectedID = model.annotations[1].id

        let window = try XCTUnwrap(controller.window)
        window.setContentSize(NSSize(width: 1000, height: 640))
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "editor")

        // The flattened export.
        let rendered = try XCTUnwrap(model.renderImage())
        let data = try XCTUnwrap(ImageOutput.data(for: rendered, scale: 2, format: .png))
        try data.write(to: outputDir.appendingPathComponent("editor-export.png"))

        // Text tool selected → toolbar shows text controls.
        model.selectedID = plain.id
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "editor-text-selected")
        model.exportedChangeCount = model.changeCount
        window.close()
    }

    func testRenderEditorFeatures() throws {
        let size = CGSize(width: 760, height: 380), scale: CGFloat = 2
        let image = Self.invoiceScreenshot(size: size, scale: scale)
        let controller = Self.makeEditorWindow(CapturedImage(image: image, scale: scale, date: Date()))
        let model = controller.model
        let window = try XCTUnwrap(controller.window)
        window.setContentSize(NSSize(width: 1040, height: 520))

        // Find text with the real recognizer.
        let lines = TextRecognizer.recognize(in: image, canvasSize: size)
        try XCTSkipIf(lines.isEmpty, "Vision text recognition produced nothing in this environment")
        func find(_ text: String) throws -> (line: RecognizedLine, index: Int) {
            for line in lines {
                let words = line.string.split(separator: " ", omittingEmptySubsequences: true).map(String.init)
                if let i = words.firstIndex(where: { $0.contains(text) }) { return (line, i) }
            }
            throw XCTSkip("recognizer did not find \(text)")
        }

        // 1. Obfuscations: pixelate the email, blur the name, redact the card number.
        let email = try find("example.com"), card = try find("4242"), name = try find("Jane")
        func obfuscate(_ r: CGRect, _ style: ObfuscationStyle, _ strength: CGFloat) {
            model.add(Annotation(kind: .obfuscate(Obfuscation(rect: r.insetBy(dx: -4, dy: -3), style: style, strength: strength)),
                                 color: .red, lineWidth: 0))
        }
        let cardRect = card.line.rect(from: card.index, to: card.line.words.count - 1)
        obfuscate(email.line.rect(from: email.index, to: email.index), .pixelate, 9)
        obfuscate(name.line.rect(from: name.index, to: name.index + 1), .blur, 10)
        obfuscate(cardRect, .redact, 10)

        // 2. Text edits: change the invoice number and the status word.
        let number = try find("4821"), status = try find("PAID")
        for (hit, replacement) in [(number, "5190"), (status, "OVERDUE")] {
            var edit = TextEditFactory.makeTextEdit(string: hit.line.text(from: hit.index, to: hit.index),
                                                    rect: hit.line.rect(from: hit.index, to: hit.index),
                                                    image: image, scale: scale)
            if case .text(var box) = edit.kind { box.string = replacement; edit.kind = .text(box) }
            model.add(edit)
        }

        // The flattened export.
        let rendered = try XCTUnwrap(model.renderImage())
        let data = try XCTUnwrap(ImageOutput.data(for: rendered, scale: scale, format: .png))
        try data.write(to: outputDir.appendingPathComponent("features-export.png"))

        // Toolbar states.
        model.selectedID = nil
        model.tool = .obfuscate
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "features-tool-obfuscate")

        model.tool = .select
        model.selectedID = model.annotations.last?.id // the "OVERDUE" edit
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "features-tool-text-edit-selected")

        model.selectedID = nil
        model.tool = .editText
        let finished = expectation(description: "recognition")
        let timer = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { t in
            if model.textRecognitionState == .done { t.invalidate(); finished.fulfill() }
        }
        wait(for: [finished], timeout: 20)
        timer.invalidate()
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "features-tool-edit-text")
        model.exportedChangeCount = model.changeCount
        window.close()
    }

    func testRenderNumbersFontsAndHighlightBox() throws {
        let size = CGSize(width: 760, height: 380), scale: CGFloat = 2
        let image = Self.invoiceScreenshot(size: size, scale: scale)
        let controller = Self.makeEditorWindow(CapturedImage(image: image, scale: scale, date: Date()))
        let model = controller.model
        let window = try XCTUnwrap(controller.window)
        window.setContentSize(NSSize(width: 1040, height: 560))

        // Highlight boxes over two lines.
        model.highlighterColor = NSColor(srgbRed: 1, green: 0.8, blue: 0, alpha: 1)
        model.add(Annotation(kind: .highlightRect(CGRect(x: 50, y: 130, width: 215, height: 34)),
                             color: model.highlighterColor, lineWidth: 0))
        model.add(Annotation(kind: .highlightRect(CGRect(x: 50, y: 220, width: 330, height: 34)),
                             color: NSColor(srgbRed: 0.45, green: 0.95, blue: 0.55, alpha: 1), lineWidth: 0))

        // Numbered steps, placed the way clicks would place them.
        model.color = NSColor(hexString: "#FF3B30FF")!
        model.stepSize = 34
        model.fontName = AnnotationFont.system
        for point in [CGPoint(x: 290, y: 147), CGPoint(x: 400, y: 192), CGPoint(x: 410, y: 237)] {
            model.add(model.makeStep(at: point))
        }
        model.setNextStepNumber(12)
        model.color = NSColor(hexString: "#007AFFFF")!
        model.stepSize = 44
        model.fontName = AnnotationFont.rounded
        model.add(model.makeStep(at: CGPoint(x: 660, y: 310)))

        // Text in a different font, italic.
        model.color = NSColor(hexString: "#AF52DEFF")!
        let text = Annotation(kind: .text(Annotation.TextBox(origin: CGPoint(x: 470, y: 130), string: "Check these first",
                                                             fontSize: 26, hasBackground: false, backgroundColor: .white,
                                                             isBold: true, isItalic: true, fontName: "Georgia")),
                              color: model.color, lineWidth: 0)
        model.add(text)

        let rendered = try XCTUnwrap(model.renderImage())
        let data = try XCTUnwrap(ImageOutput.data(for: rendered, scale: scale, format: .png))
        try data.write(to: outputDir.appendingPathComponent("numbers-export.png"))

        model.selectedID = nil
        model.tool = .step
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "numbers-tool")

        model.tool = .select
        model.selectedID = model.annotations.first { $0.stepMarker?.number == 12 }?.id
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "numbers-selected")

        model.selectedID = text.id
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "text-selected-font")

        model.selectedID = nil
        model.tool = .highlighter
        model.highlighterMode = .box
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "highlighter-box-tool")

        model.selectedID = model.annotations[0].id
        window.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(window.contentView), name: "highlight-box-selected")
        model.exportedChangeCount = model.changeCount
        window.close()
    }

    /// A made-up invoice with sensitive-looking details.
    static func invoiceScreenshot(size: CGSize, scale: CGFloat) -> CGImage {
        let ctx = CGContext(data: nil, width: Int(size.width * scale), height: Int(size.height * scale),
                            bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.scaleBy(x: scale, y: scale)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
        NSColor(srgbRed: 0.93, green: 0.94, blue: 0.97, alpha: 1).setFill()
        CGRect(origin: .zero, size: size).fill()
        NSColor.white.setFill()
        NSBezierPath(roundedRect: CGRect(x: 30, y: 30, width: size.width - 60, height: size.height - 60), xRadius: 12, yRadius: 12).fill()
        NSColor(srgbRed: 0.12, green: 0.2, blue: 0.45, alpha: 1).setFill()
        NSBezierPath(roundedRect: CGRect(x: 30, y: size.height - 100, width: size.width - 60, height: 70), xRadius: 12, yRadius: 12).fill()

        func draw(_ text: String, at point: CGPoint, size fontSize: CGFloat, weight: NSFont.Weight = .regular, color: NSColor) {
            (text as NSString).draw(at: point, withAttributes: [.font: NSFont.systemFont(ofSize: fontSize, weight: weight),
                                                                .foregroundColor: color])
        }
        draw("Invoice 4821", at: CGPoint(x: 56, y: size.height - 78), size: 28, weight: .semibold, color: .white)
        draw("Status: PAID", at: CGPoint(x: size.width - 230, y: size.height - 74), size: 22, weight: .bold,
             color: NSColor(srgbRed: 0.6, green: 1, blue: 0.7, alpha: 1))
        let dark = NSColor(white: 0.12, alpha: 1)
        draw("Customer: Jane Doe", at: CGPoint(x: 56, y: size.height - 160), size: 22, color: dark)
        draw("Email: jane.doe@example.com", at: CGPoint(x: 56, y: size.height - 205), size: 22, color: dark)
        draw("Card: 4242 4242 4242 4242", at: CGPoint(x: 56, y: size.height - 250), size: 22, color: dark)
        draw("Thank you for your business.", at: CGPoint(x: 56, y: size.height - 310), size: 17,
             color: NSColor(white: 0.4, alpha: 1))
        NSGraphicsContext.restoreGraphicsState()
        return ctx.makeImage()!
    }

    func testRenderLibraryAndHighlighter() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent("EasyScreenSnapshotLibrary-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: root) }
        let library = ScreenshotLibrary(root: root, trashesDeletedItems: false)
        // Anchor at 4 PM today so "Today" and "Yesterday" group predictably.
        let now = Calendar.current.startOfDay(for: Date()).addingTimeInterval(16 * 3600)
        let day: TimeInterval = 24 * 3600

        // A few screenshots across two days.
        let invoice = Self.invoiceScreenshot(size: CGSize(width: 760, height: 380), scale: 2)
        let shots: [(CGImage, TimeInterval)] = [
            (FakeDesktop.render(size: CGSize(width: 900, height: 560), scale: 2), -day - 3000),
            (FeatureImages.text("Build succeeded in 41.2s", fontSize: 30, size: CGSize(width: 620, height: 160), scale: 2), -day - 600),
            (FakeDesktop.render(size: CGSize(width: 500, height: 700), scale: 2), -7200),
            (FeatureImages.text("Meeting moved to 3:30 PM", fontSize: 28, size: CGSize(width: 700, height: 200), scale: 2), -5400),
            (FakeDesktop.render(size: CGSize(width: 1200, height: 500), scale: 2), -1800),
            (invoice, -60),
        ]
        var items: [ScreenshotItem] = []
        for (image, offset) in shots {
            items.append(library.add(CapturedImage(image: image, scale: 2, date: now.addingTimeInterval(offset)), exportURL: nil))
        }

        // Annotate the newest one (highlighter + box), as the editor would.
        let newest = try XCTUnwrap(items.last)
        let model = EditorModel(capture: CapturedImage(image: invoice, scale: 2, date: now))
        model.add(model.makeHighlight(at: CGPoint(x: 52, y: 147)))
        if let id = model.annotations.last?.id {
            model.update(id) { $0.kind = .highlight([CGPoint(x: 52, y: 147), CGPoint(x: 150, y: 148), CGPoint(x: 252, y: 147)]) }
        }
        let mark = Annotation(kind: .highlight([CGPoint(x: 52, y: 237), CGPoint(x: 160, y: 238), CGPoint(x: 330, y: 237)]),
                              color: NSColor(srgbRed: 0.4, green: 0.95, blue: 0.5, alpha: 1), lineWidth: 26)
        model.add(mark)
        model.color = NSColor(hexString: "#FF3B30FF")!
        model.lineWidth = 4
        model.add(model.makeAnnotation(.rectangle(CGRect(x: 520, y: 20, width: 200, height: 52))))
        library.saveEdits(for: newest.id, annotations: model.annotations, rendered: model.renderImage())
        library.flush()

        // The grid.
        let actions = LibraryActions(open: { _ in }, openInNewWindow: { _ in }, copy: { _ in }, revealExport: { _ in },
                                     moveToTrash: { _ in }, captureRegion: {}, openImage: {})
        let hosting = NSHostingView(rootView: LibraryView(library: library, actions: actions))
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1180, height: 820), styleMask: [.titled],
                              backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        // Ordered in (far off-screen) so SwiftUI completes its layout passes.
        window.setFrameOrigin(NSPoint(x: -30_000, y: -30_000))
        window.orderFrontRegardless()
        hosting.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(1.0)) // thumbnails load asynchronously
        hosting.layoutSubtreeIfNeeded()
        try save(hosting, name: "library-grid")
        window.close()

        // The editor as it appears inside the main window, highlighter selected.
        let item = try XCTUnwrap(library.items.first)
        let editor = EditorViewController(item: item, capture: try XCTUnwrap(library.capture(for: item)),
                                          annotations: library.annotations(for: item), showLibrary: {})
        let editorWindow = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1180, height: 640),
                                    styleMask: [.titled, .resizable], backing: .buffered, defer: false)
        editorWindow.isReleasedWhenClosed = false
        editorWindow.contentViewController = editor
        editorWindow.setContentSize(NSSize(width: 1180, height: 640))
        editor.model.tool = .highlighter
        editor.model.highlighterMode = .pen
        editor.fitAndFocus()
        editorWindow.contentView?.layoutSubtreeIfNeeded()
        try save(try XCTUnwrap(editorWindow.contentView), name: "library-editor-highlighter")
        editorWindow.close()
    }

    func testRenderSettings() throws {
        let suite = "EasyScreenSnapshots-\(UUID().uuidString)"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let prefs = Preferences(defaults: defaults)
        prefs.saveToFolder = true

        let hosting = NSHostingView(rootView: SettingsView(prefs: prefs, hotkeys: .shared).frame(height: 1100))
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 520, height: 1100), styleMask: [.titled],
                              backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = hosting
        hosting.layoutSubtreeIfNeeded()
        RunLoop.main.run(until: Date().addingTimeInterval(0.3))
        try save(hosting, name: "settings")
        window.close()
    }

    // MARK: Helpers

    static func makeItem(for capture: CapturedImage) -> ScreenshotItem {
        ScreenshotItem(id: UUID(), createdAt: capture.date, updatedAt: Date(), scale: Double(capture.scale),
                    pixelWidth: capture.image.width, pixelHeight: capture.image.height, exportPath: nil, annotationCount: 0)
    }

    static func makeEditorWindow(_ capture: CapturedImage) -> EditorWindowController {
        EditorWindowController(editor: EditorViewController(item: makeItem(for: capture), capture: capture,
                                                            annotations: [], showLibrary: nil))
    }

    private func makeOverlay(snapshot: DisplaySnapshot, windows: [OnScreenWindow],
                             controller: SelectionOverlayController) -> (NSWindow, OverlayView) {
        let size = snapshot.screen.frame.size
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless],
                              backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        let view = OverlayView(snapshot: snapshot, windows: windows, controller: controller)
        view.frame = NSRect(origin: .zero, size: size)
        window.contentView = view
        return (window, view)
    }

    private func mouseEvent(_ type: NSEvent.EventType, at point: CGPoint, in window: NSWindow) -> NSEvent {
        // `point` is in the flipped view's coordinates; windows are bottom-up.
        let location = NSPoint(x: point.x, y: window.frame.height - point.y)
        return NSEvent.mouseEvent(with: type, location: location, modifierFlags: [], timestamp: 0,
                                  windowNumber: window.windowNumber, context: nil, eventNumber: 0,
                                  clickCount: 1, pressure: 1)!
    }

    /// Renders the Core Animation tree (needed for layer-only content).
    private func saveLayerTree(_ view: NSView, name: String) throws {
        // Core Animation only builds the tree for windows that are ordered in;
        // park the window far off-screen so nothing flashes for the user.
        if let window = view.window {
            window.setFrameOrigin(NSPoint(x: -30_000, y: -30_000))
            window.orderFrontRegardless()
        }
        view.layoutSubtreeIfNeeded()
        view.displayIfNeeded()
        CATransaction.flush()
        RunLoop.main.run(until: Date().addingTimeInterval(0.2))
        let layer = try XCTUnwrap(view.layer)
        let scale: CGFloat = 2
        let width = Int(view.bounds.width * scale), height = Int(view.bounds.height * scale)
        let ctx = try XCTUnwrap(CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                          space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                          bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue
                                              | CGBitmapInfo.byteOrder32Little.rawValue))
        // The tree is geometry-flipped; mirror it into this y-up context.
        ctx.translateBy(x: 0, y: CGFloat(height))
        ctx.scaleBy(x: scale, y: -scale)
        layer.render(in: ctx)
        let image = try XCTUnwrap(ctx.makeImage())
        let data = try XCTUnwrap(NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]))
        try data.write(to: outputDir.appendingPathComponent("\(name).png"))
    }

    private func save(_ view: NSView, name: String) throws {
        let rep = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: rep)
        let data = try XCTUnwrap(rep.representation(using: .png, properties: [:]))
        try data.write(to: outputDir.appendingPathComponent("\(name).png"))
    }
}

/// A stand-in "desktop" so snapshots have something to look at.
enum FakeDesktop {
    static func render(size: CGSize, scale: CGFloat) -> CGImage {
        let width = Int(size.width * scale), height = Int(size.height * scale)
        let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)!
        ctx.scaleBy(x: scale, y: scale)
        let nsContext = NSGraphicsContext(cgContext: ctx, flipped: false)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = nsContext

        NSGradient(colors: [NSColor(srgbRed: 0.16, green: 0.35, blue: 0.62, alpha: 1),
                            NSColor(srgbRed: 0.55, green: 0.32, blue: 0.62, alpha: 1)])!
            .draw(in: CGRect(origin: .zero, size: size), angle: 35)

        func fakeWindow(_ rect: CGRect, title: String) {
            NSColor.white.setFill()
            NSBezierPath(roundedRect: rect, xRadius: 10, yRadius: 10).fill()
            NSColor(white: 0.93, alpha: 1).setFill()
            NSBezierPath(rect: CGRect(x: rect.minX, y: rect.maxY - 28, width: rect.width, height: 28)).fill()
            for (i, color) in [NSColor.systemRed, .systemYellow, .systemGreen].enumerated() {
                color.setFill()
                NSBezierPath(ovalIn: CGRect(x: rect.minX + 10 + CGFloat(i) * 18, y: rect.maxY - 20, width: 12, height: 12)).fill()
            }
            (title as NSString).draw(at: CGPoint(x: rect.minX + 70, y: rect.maxY - 22),
                                     withAttributes: [.font: NSFont.systemFont(ofSize: 13, weight: .semibold)])
            for line in 0..<8 {
                let y = rect.maxY - 60 - CGFloat(line) * 24
                guard y > rect.minY + 10 else { break }
                NSColor(white: 0.82, alpha: 1).setFill()
                NSBezierPath(roundedRect: CGRect(x: rect.minX + 20, y: y, width: rect.width * (line % 3 == 0 ? 0.5 : 0.8), height: 10),
                             xRadius: 5, yRadius: 5).fill()
            }
        }
        fakeWindow(CGRect(x: size.width * 0.05, y: size.height * 0.2, width: size.width * 0.45, height: size.height * 0.6),
                   title: "Notes")
        fakeWindow(CGRect(x: size.width * 0.55, y: size.height * 0.3, width: size.width * 0.35, height: size.height * 0.5),
                   title: "Fake")
        NSGraphicsContext.restoreGraphicsState()
        return ctx.makeImage()!
    }
}
