import AppKit
import XCTest
@testable import EasyScreen

/// Drives a real `EditorCanvasView` with synthetic mouse events.
@MainActor
final class CanvasHarness {
    let model: EditorModel
    let canvas: EditorCanvasView
    let window: NSWindow
    private var time: TimeInterval = 1

    init(size: CGSize = CGSize(width: 400, height: 300)) {
        model = FeatureImages.makeModel(TestImages.solid(width: Int(size.width), height: Int(size.height)), scale: 1)
        canvas = EditorCanvasView(model: model)
        window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless],
                          backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = canvas
    }

    private func event(_ type: NSEvent.EventType, at p: CGPoint, flags: NSEvent.ModifierFlags = [], clicks: Int = 1) -> NSEvent {
        time += 1
        let location = canvas.convert(p, to: nil)
        return NSEvent.mouseEvent(with: type, location: location, modifierFlags: flags, timestamp: time,
                                  windowNumber: window.windowNumber, context: nil, eventNumber: 0,
                                  clickCount: clicks, pressure: 1)!
    }

    func click(_ p: CGPoint) {
        canvas.mouseDown(with: event(.leftMouseDown, at: p))
        canvas.mouseUp(with: event(.leftMouseUp, at: p))
    }

    func drag(from a: CGPoint, to b: CGPoint, flags: NSEvent.ModifierFlags = []) {
        canvas.mouseDown(with: event(.leftMouseDown, at: a, flags: flags))
        let mid = CGPoint(x: (a.x + b.x) / 2, y: (a.y + b.y) / 2)
        canvas.mouseDragged(with: event(.leftMouseDragged, at: mid, flags: flags))
        canvas.mouseDragged(with: event(.leftMouseDragged, at: b, flags: flags))
        canvas.mouseUp(with: event(.leftMouseUp, at: b, flags: flags))
    }

    func key(_ characters: String, keyCode: UInt16 = 0) {
        let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: time,
                                     windowNumber: window.windowNumber, context: nil, characters: characters,
                                     charactersIgnoringModifiers: characters, isARepeat: false, keyCode: keyCode)!
        canvas.keyDown(with: event)
    }

    var steps: [StepMarker] { model.annotations.compactMap(\.stepMarker) }
}

@MainActor
final class NumberToolTests: XCTestCase {
    func testEachClickPlacesTheNextNumber() {
        let h = CanvasHarness()
        h.model.tool = .step
        h.click(CGPoint(x: 50, y: 50))
        h.click(CGPoint(x: 120, y: 50))
        h.click(CGPoint(x: 190, y: 50))
        XCTAssertEqual(h.steps.map(\.number), [1, 2, 3])
        XCTAssertEqual(h.steps.map(\.center), [CGPoint(x: 50, y: 50), CGPoint(x: 120, y: 50), CGPoint(x: 190, y: 50)])
        XCTAssertEqual(h.model.nextStepNumber, 4)

        // Each badge is its own undo step.
        h.model.undo()
        XCTAssertEqual(h.steps.map(\.number), [1, 2])
        XCTAssertEqual(h.model.nextStepNumber, 3)
    }

    func testClickingABadgeSelectsAndMovesItInsteadOfAddingOne() {
        let h = CanvasHarness()
        h.model.tool = .step
        h.click(CGPoint(x: 60, y: 60))
        h.click(CGPoint(x: 160, y: 60))
        h.drag(from: CGPoint(x: 62, y: 61), to: CGPoint(x: 92, y: 101))
        XCTAssertEqual(h.steps.count, 2)
        XCTAssertEqual(h.steps[0].center, CGPoint(x: 90, y: 100))
        XCTAssertEqual(h.model.selected?.stepMarker?.number, 1)
    }

    func testNumbersCanGoOnTopOfOtherAnnotations() {
        let h = CanvasHarness()
        h.model.add(Annotation(kind: .text(Annotation.TextBox(origin: CGPoint(x: 20, y: 20), string: "Click here", fontSize: 30,
                                                                hasBackground: true, backgroundColor: .white)),
                               color: .red, lineWidth: 0))
        h.model.tool = .step
        h.click(CGPoint(x: 40, y: 35))
        XCTAssertEqual(h.steps.map(\.number), [1])
    }

    func testDraggingAfterTheClickPositionsTheNewBadge() {
        let h = CanvasHarness()
        h.model.tool = .step
        h.drag(from: CGPoint(x: 50, y: 50), to: CGPoint(x: 200, y: 150))
        XCTAssertEqual(h.steps.map(\.center), [CGPoint(x: 200, y: 150)])
    }

    func testOverrideAndRenumber() {
        let h = CanvasHarness()
        h.model.tool = .step
        h.model.setNextStepNumber(10)
        XCTAssertEqual(h.model.nextStepNumber, 10)
        h.click(CGPoint(x: 40, y: 40))
        h.click(CGPoint(x: 100, y: 40))
        XCTAssertEqual(h.steps.map(\.number), [10, 11])

        // Deleting the highest number lets numbering continue from what's left.
        h.model.deleteSelected()
        XCTAssertEqual(h.model.nextStepNumber, 11)

        h.click(CGPoint(x: 160, y: 40))
        h.click(CGPoint(x: 220, y: 40))
        h.model.renumberSteps()
        XCTAssertEqual(h.steps.map(\.number), [1, 2, 3])
        h.model.undo()
        XCTAssertEqual(h.steps.map(\.number), [10, 11, 12])
    }

    func testEditingTheSelectedBadge() {
        let h = CanvasHarness()
        h.model.tool = .step
        h.model.color = .red
        h.click(CGPoint(x: 80, y: 80))
        let id = h.model.annotations[0].id
        XCTAssertEqual(h.model.selectedID, id)
        XCTAssertTrue(h.model.showsStepControls)

        h.model.color = .blue
        h.model.stepSize = 60
        h.model.fontName = AnnotationFont.rounded
        h.model.setSelectedStepNumber(7)
        h.model.setSelectedStepNumber(8) // a burst of clicks is one undo step
        let marker = h.steps[0]
        XCTAssertEqual(h.model.annotations[0].color, .blue)
        XCTAssertEqual(marker.size, 60)
        XCTAssertEqual(marker.fontName, AnnotationFont.rounded)
        XCTAssertEqual(marker.number, 8)
        h.model.undo()
        XCTAssertEqual(h.steps[0].number, 1)
        XCTAssertEqual(h.steps[0].fontName, AnnotationFont.rounded)
    }

    func testCornerHandleResizesBadgeAroundItsCentre() {
        let h = CanvasHarness()
        h.model.tool = .step
        h.model.stepSize = 32
        h.click(CGPoint(x: 100, y: 100))
        h.model.tool = .select
        h.model.selectedID = h.model.annotations[0].id
        // Bottom-right handle of the 32 pt badge is at (116, 116).
        h.drag(from: CGPoint(x: 116, y: 116), to: CGPoint(x: 130, y: 130))
        XCTAssertEqual(h.steps[0].size, 60)
        XCTAssertEqual(h.steps[0].center, CGPoint(x: 100, y: 100))
        XCTAssertEqual(h.model.stepSize, 60, "style bar follows the resize")
    }

    func testBadgeGeometry() {
        let single = StepMarker(center: CGPoint(x: 50, y: 50), number: 3, size: 30)
        let frame = AnnotationRenderer.stepFrame(for: single)
        XCTAssertEqual(frame, CGRect(x: 35, y: 35, width: 30, height: 30))
        let wide = AnnotationRenderer.stepFrame(for: StepMarker(center: CGPoint(x: 50, y: 50), number: 128, size: 30))
        XCTAssertGreaterThan(wide.width, 30, "three digits widen into a pill")
        XCTAssertEqual(wide.midX, 50, accuracy: 0.5)

        let a = Annotation(kind: .step(single), color: .red, lineWidth: 0)
        XCTAssertTrue(a.hitTest(CGPoint(x: 50, y: 50), tolerance: 1, includeInterior: false))
        XCTAssertTrue(a.hitTest(CGPoint(x: 63, y: 50), tolerance: 1, includeInterior: false))
        XCTAssertFalse(a.hitTest(CGPoint(x: 64, y: 64), tolerance: 1, includeInterior: false), "outside the circle's corner")
        XCTAssertEqual(a.offsetBy(dx: 5, dy: -5).stepMarker?.center, CGPoint(x: 55, y: 45))
    }

    func testBadgeRendersFillAndContrastingNumber() throws {
        let model = FeatureImages.makeModel(TestImages.solid(width: 120, height: 120), scale: 1)
        let blue = NSColor(srgbRed: 0, green: 0.3, blue: 1, alpha: 1)
        model.add(Annotation(kind: .step(StepMarker(center: CGPoint(x: 60, y: 60), number: 1, size: 80)), color: blue, lineWidth: 0))
        let pixels = FeatureImages.pixels(try XCTUnwrap(model.renderImage()))
        func rgb(_ x: Int, _ y: Int) -> (Int, Int, Int) {
            let i = (y * 120 + x) * 4
            return (Int(pixels[i]), Int(pixels[i + 1]), Int(pixels[i + 2]))
        }
        let fill = rgb(40, 60) // left of the digit, inside the badge
        XCTAssertLessThan(fill.0, 30)
        XCTAssertGreaterThan(fill.2, 220)
        // Some white digit pixels in the middle.
        var white = 0
        for y in 45..<75 { for x in 52..<68 where rgb(x, y).0 > 230 && rgb(x, y).2 > 230 { white += 1 } }
        XCTAssertGreaterThan(white, 20)
        XCTAssertEqual(AnnotationRenderer.stepTextColor(on: .white).perceivedBrightness, 0.1, accuracy: 0.05)
    }

    func testShortcutSelectsNumberTool() {
        let h = CanvasHarness()
        h.key("n")
        XCTAssertEqual(h.model.tool, .step)
    }
}

@MainActor
final class HighlightBoxTests: XCTestCase {
    func testBoxModeDragsOutAHighlightRectangle() {
        let h = CanvasHarness()
        h.model.tool = .highlighter
        h.model.highlighterMode = .box
        h.model.highlighterColor = .yellow
        h.drag(from: CGPoint(x: 20, y: 30), to: CGPoint(x: 220, y: 70))
        XCTAssertEqual(h.model.annotations.count, 1)
        XCTAssertEqual(h.model.annotations[0].kind, .highlightRect(CGRect(x: 20, y: 30, width: 200, height: 40)))
        XCTAssertEqual(h.model.annotations[0].color, .yellow)
        XCTAssertTrue(h.model.annotations[0].isHighlight)

        // Shift makes it square.
        h.drag(from: CGPoint(x: 20, y: 100), to: CGPoint(x: 80, y: 130), flags: .shift)
        XCTAssertEqual(h.model.annotations[1].kind, .highlightRect(CGRect(x: 20, y: 100, width: 60, height: 60)))

        // A click without a drag adds nothing.
        h.click(CGPoint(x: 300, y: 250))
        XCTAssertEqual(h.model.annotations.count, 2)
    }

    func testPressingHAgainSwitchesBetweenPenAndBox() {
        let h = CanvasHarness()
        h.model.highlighterMode = .pen
        h.key("h")
        XCTAssertEqual(h.model.tool, .highlighter)
        XCTAssertEqual(h.model.highlighterMode, .pen)
        h.key("h")
        XCTAssertEqual(h.model.highlighterMode, .box)
        XCTAssertTrue(h.model.showsHighlighterModePicker)
        XCTAssertFalse(h.model.showsLineWidthControl, "boxes have no marker width")
        h.key("h")
        XCTAssertEqual(h.model.highlighterMode, .pen)
        XCTAssertTrue(h.model.showsLineWidthControl)
    }

    func testBoxCanBeResizedAndRecolored() {
        let h = CanvasHarness()
        h.model.tool = .highlighter
        h.model.highlighterMode = .box
        h.drag(from: CGPoint(x: 20, y: 20), to: CGPoint(x: 120, y: 60))
        h.model.tool = .select
        h.model.selectedID = h.model.annotations[0].id
        h.drag(from: CGPoint(x: 120, y: 60), to: CGPoint(x: 180, y: 90))
        XCTAssertEqual(h.model.annotations[0].kind, .highlightRect(CGRect(x: 20, y: 20, width: 160, height: 70)))
        h.model.activeColor = .green
        XCTAssertEqual(h.model.annotations[0].color, .green)
        h.model.color = .red // the pen color doesn't recolor highlights
        XCTAssertEqual(h.model.annotations[0].color, .green)
    }

    func testMultiplyKeepsDarkTextDark() throws {
        let width = 100, height = 40
        let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                            space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.setFillColor(CGColor(gray: 1, alpha: 1)); ctx.fill(CGRect(x: 0, y: 0, width: 50, height: 40))
        ctx.setFillColor(CGColor(gray: 0, alpha: 1)); ctx.fill(CGRect(x: 50, y: 0, width: 50, height: 40))
        let model = FeatureImages.makeModel(ctx.makeImage()!, scale: 1)
        model.add(Annotation(kind: .highlightRect(CGRect(x: 10, y: 10, width: 80, height: 20)),
                             color: NSColor(srgbRed: 1, green: 0.8, blue: 0, alpha: 1), lineWidth: 0))
        let pixels = FeatureImages.pixels(try XCTUnwrap(model.renderImage()))
        let onWhite = (20 * width + 25) * 4
        XCTAssertGreaterThan(pixels[onWhite], 200)
        XCTAssertLessThan(pixels[onWhite + 2], 80)
        let onBlack = (20 * width + 75) * 4
        XCTAssertLessThan(Int(pixels[onBlack]) + Int(pixels[onBlack + 1]) + Int(pixels[onBlack + 2]), 15)
        XCTAssertEqual(pixels[(5 * width + 25) * 4 + 2], 255, "untouched outside the box")
    }
}

@MainActor
final class EditingExistingItemsTests: XCTestCase {
    private func addText(_ h: CanvasHarness, fontSize: CGFloat = 20) -> UUID {
        let annotation = Annotation(kind: .text(Annotation.TextBox(origin: CGPoint(x: 40, y: 40), string: "Hello", fontSize: fontSize,
                                                                    hasBackground: true, backgroundColor: .white)),
                                    color: .red, lineWidth: 0)
        h.model.add(annotation)
        return annotation.id
    }

    func testSelectingTextShowsItsStyleAndEditsApplyToIt() throws {
        let h = CanvasHarness()
        h.model.fontName = AnnotationFont.system
        h.model.textItalic = false
        let id = addText(h, fontSize: 20)
        h.model.tool = .select
        h.model.selectedID = id
        XCTAssertEqual(h.model.fontSize, 20)
        XCTAssertEqual(h.model.styleBarTitle, "Selected text")

        let undoDepthBefore = h.model.canUndo
        h.model.fontName = "Georgia"
        h.model.textItalic = true
        h.model.textBold = false
        h.model.fontSize = 36
        let box = try XCTUnwrap(h.model.selected?.textBox)
        XCTAssertEqual(box.fontName, "Georgia")
        XCTAssertTrue(box.isItalic)
        XCTAssertFalse(box.isBold)
        XCTAssertEqual(box.fontSize, 36)
        XCTAssertTrue(undoDepthBefore)

        let font = AnnotationRenderer.font(for: box)
        let attributes = AnnotationRenderer.textAttributes(for: box, color: .red)
        XCTAssertTrue(font.fontDescriptor.symbolicTraits.contains(.italic) || attributes[.obliqueness] != nil)
        if NSFontManager.shared.availableFontFamilies.contains("Georgia") {
            XCTAssertEqual(font.familyName, "Georgia")
        }

        // Selecting something else and back restores its style in the bar.
        h.model.selectedID = nil
        h.model.fontSize = 12
        h.model.selectedID = id
        XCTAssertEqual(h.model.fontSize, 36)
        XCTAssertEqual(h.model.fontName, "Georgia")
        XCTAssertTrue(h.model.textItalic)
    }

    func testDraggingATextCornerScalesTheFont() throws {
        let h = CanvasHarness()
        let id = addText(h, fontSize: 20)
        h.model.tool = .select
        h.model.selectedID = id
        let frame = AnnotationRenderer.textFrame(for: try XCTUnwrap(h.model.selected?.textBox))
        // Drag the bottom-right corner to double the frame's diagonal.
        h.drag(from: CGPoint(x: frame.maxX, y: frame.maxY),
               to: CGPoint(x: frame.minX + frame.width * 2, y: frame.minY + frame.height * 2))
        let box = try XCTUnwrap(h.model.selected?.textBox)
        XCTAssertEqual(box.fontSize, 40)
        XCTAssertEqual(box.origin, CGPoint(x: 40, y: 40), "top-left corner stays put")
        XCTAssertEqual(h.model.fontSize, 40, "style bar follows the resize")
        h.model.undo()
        XCTAssertEqual(h.model.annotations[0].textBox?.fontSize, 20)
    }

    func testShapesKeepEditableLineWidthAndColor() {
        let h = CanvasHarness()
        h.model.tool = .rectangle
        h.drag(from: CGPoint(x: 20, y: 20), to: CGPoint(x: 120, y: 80))
        let id = h.model.annotations[0].id
        h.model.tool = .select
        h.model.selectedID = nil
        h.click(CGPoint(x: 70, y: 50)) // interior click selects with the Select tool
        XCTAssertEqual(h.model.selectedID, id)
        XCTAssertTrue(h.model.showsLineWidthControl)
        h.model.lineWidth = 12
        h.model.color = .purple
        XCTAssertEqual(h.model.annotations[0].lineWidth, 12)
        XCTAssertEqual(h.model.annotations[0].color, .purple)
        XCTAssertEqual(h.model.styleBarTitle, "Selected rectangle")
    }

    func testNewKindsAndFontsRoundTripThroughJSON() throws {
        let annotations = [
            Annotation(kind: .step(StepMarker(center: CGPoint(x: 10, y: 20), number: 4, size: 44, fontName: "Georgia")),
                       color: NSColor(hexString: "#007AFFFF")!, lineWidth: 0),
            Annotation(kind: .highlightRect(CGRect(x: 1, y: 2, width: 30, height: 10)),
                       color: NSColor(hexString: "#FFCC00FF")!, lineWidth: 0),
            Annotation(kind: .text(Annotation.TextBox(origin: .zero, string: "x", fontSize: 18, hasBackground: false,
                                                      backgroundColor: NSColor(hexString: "#FFFFFFFF")!, isBold: false,
                                                      isItalic: true, fontName: AnnotationFont.monospaced)),
                       color: NSColor(hexString: "#000000FF")!, lineWidth: 0),
        ]
        let data = try JSONEncoder().encode(annotations)
        let decoded = try JSONDecoder().decode([Annotation].self, from: data)
        XCTAssertEqual(decoded.map(\.kind), annotations.map(\.kind))
    }

    func testOlderTextWithoutFontFieldsStillLoads() throws {
        let json = """
        [{"id":"\(UUID().uuidString)","type":"text","color":"#FF0000FF","lineWidth":0,
          "text":{"origin":[1,2],"string":"Hi","fontSize":20,"hasBackground":true,"backgroundColor":"#FFFFFFFF"}}]
        """
        let decoded = try JSONDecoder().decode([Annotation].self, from: Data(json.utf8))
        let box = try XCTUnwrap(decoded.first?.textBox)
        XCTAssertEqual(box.fontName, AnnotationFont.system)
        XCTAssertFalse(box.isItalic)
        XCTAssertTrue(box.isBold)
    }

    func testFontsResolve() {
        for name in AnnotationFont.systemVariants + AnnotationFont.availableFeatured + ["No Such Font Family"] {
            let font = AnnotationFont.font(name: name, size: 20, bold: true, italic: true)
            XCTAssertEqual(font.pointSize, 20, name)
            // Italic either comes from the face or from a synthetic slant.
            XCTAssertTrue(font.fontDescriptor.symbolicTraits.contains(.italic)
                          || AnnotationFont.obliqueness(for: font, italic: true) != nil, name)
        }
        let mono = AnnotationFont.font(name: AnnotationFont.monospaced, size: 14, bold: false)
        XCTAssertTrue(mono.isFixedPitch || mono.fontDescriptor.symbolicTraits.contains(.monoSpace))
    }
}
