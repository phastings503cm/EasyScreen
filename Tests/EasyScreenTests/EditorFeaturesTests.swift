import AppKit
import XCTest
@testable import EasyScreen

enum FeatureImages {
    /// Deterministic noisy gradient so any change to a region is detectable.
    static func noise(width: Int, height: Int) -> CGImage {
        var bytes = [UInt8](repeating: 255, count: width * height * 4)
        var seed: UInt32 = 12345
        for i in 0..<(width * height) {
            seed = seed &* 1664525 &+ 1013904223
            bytes[i * 4] = UInt8(truncatingIfNeeded: seed >> 24)
            bytes[i * 4 + 1] = UInt8(truncatingIfNeeded: seed >> 16)
            bytes[i * 4 + 2] = UInt8(truncatingIfNeeded: seed >> 8)
        }
        return bytes.withUnsafeMutableBytes { raw in
            CGContext(data: raw.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                      space: CGColorSpace(name: CGColorSpace.sRGB)!,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!.makeImage()!
        }
    }

    /// White canvas with one line of system-font text, drawn at `scale`.
    static func text(_ string: String, fontSize: CGFloat, size: CGSize, scale: CGFloat,
                     textColor: NSColor = .black, background: NSColor = .white) -> CGImage {
        let ctx = CGContext(data: nil, width: Int(size.width * scale), height: Int(size.height * scale),
                            bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
        ctx.scaleBy(x: scale, y: scale)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
        background.setFill()
        CGRect(origin: .zero, size: size).fill()
        (string as NSString).draw(at: CGPoint(x: 40, y: size.height / 2 - fontSize / 2),
                                  withAttributes: [.font: NSFont.systemFont(ofSize: fontSize), .foregroundColor: textColor])
        NSGraphicsContext.restoreGraphicsState()
        return ctx.makeImage()!
    }

    static func pixels(_ image: CGImage) -> [UInt8] {
        var bytes = [UInt8](repeating: 0, count: image.width * image.height * 4)
        bytes.withUnsafeMutableBytes { raw in
            CGContext(data: raw.baseAddress, width: image.width, height: image.height, bitsPerComponent: 8,
                      bytesPerRow: image.width * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
                .draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        }
        return bytes
    }

    static func makeModel(_ image: CGImage, scale: CGFloat) -> EditorModel {
        let suite = "EasyScreenTests-\(UUID().uuidString)"
        let prefs = Preferences(defaults: UserDefaults(suiteName: suite)!)
        return EditorModel(capture: CapturedImage(image: image, scale: scale, date: Date()), preferences: prefs)
    }
}

final class ObfuscationTests: XCTestCase {
    private let region = CGRect(x: 20, y: 10, width: 40, height: 30) // image points; scale 2 → 80×60 px

    private func renderedPixels(style: ObfuscationStyle, strength: CGFloat) throws -> (original: [UInt8], rendered: [UInt8], width: Int) {
        let image = FeatureImages.noise(width: 200, height: 120)
        let model = FeatureImages.makeModel(image, scale: 2)
        model.add(Annotation(kind: .obfuscate(Obfuscation(rect: region, style: style, strength: strength)),
                             color: .red, lineWidth: 0))
        let rendered = try XCTUnwrap(model.renderImage())
        XCTAssertEqual(rendered.width, 200)
        XCTAssertEqual(rendered.height, 120)
        return (FeatureImages.pixels(image), FeatureImages.pixels(rendered), 200)
    }

    private func isInside(_ x: Int, _ y: Int) -> Bool {
        x >= 40 && x < 120 && y >= 20 && y < 80
    }

    func testPixelateChangesOnlyTheRegionAndMakesUniformBlocks() throws {
        let (original, rendered, width) = try renderedPixels(style: .pixelate, strength: 5) // 10 px blocks at 2x
        var changedInside = 0
        for y in 0..<120 {
            for x in 0..<200 {
                let o = (y * width + x) * 4
                let same = original[o] == rendered[o] && original[o + 1] == rendered[o + 1] && original[o + 2] == rendered[o + 2]
                if isInside(x, y) {
                    if !same { changedInside += 1 }
                } else {
                    XCTAssertTrue(same, "pixel outside the region changed at \(x),\(y)")
                }
            }
        }
        XCTAssertGreaterThan(changedInside, 80 * 60 * 9 / 10, "noise should be replaced almost everywhere")

        // Every pixel in the first 10×10 block shares one color.
        let first = (20 * width + 40) * 4
        for dy in 0..<10 {
            for dx in 0..<10 {
                let o = ((20 + dy) * width + 40 + dx) * 4
                XCTAssertEqual(rendered[o], rendered[first])
                XCTAssertEqual(rendered[o + 1], rendered[first + 1])
                XCTAssertEqual(rendered[o + 2], rendered[first + 2])
            }
        }
    }

    func testBlurChangesOnlyTheRegion() throws {
        let (original, rendered, width) = try renderedPixels(style: .blur, strength: 8)
        var changedInside = 0
        for y in 0..<120 {
            for x in 0..<200 {
                let o = (y * width + x) * 4
                let same = original[o] == rendered[o] && original[o + 1] == rendered[o + 1] && original[o + 2] == rendered[o + 2]
                if isInside(x, y) { if !same { changedInside += 1 } } else { XCTAssertTrue(same) }
            }
        }
        XCTAssertGreaterThan(changedInside, 80 * 60 * 9 / 10)
        // Blurred noise is far smoother than the noise it came from.
        func roughness(_ p: [UInt8]) -> Double {
            var total = 0.0
            for y in 20..<80 { for x in 40..<119 {
                let a = (y * width + x) * 4
                total += abs(Double(p[a]) - Double(p[a + 4]))
            } }
            return total
        }
        XCTAssertLessThan(roughness(rendered), roughness(original) / 4)
    }

    func testSolidRedactionIsOpaqueDarkAndLeaksNothing() throws {
        let (original, rendered, width) = try renderedPixels(style: .redact, strength: 10)
        for y in 20..<80 {
            for x in 40..<120 {
                let o = (y * width + x) * 4
                XCTAssertLessThan(rendered[o], 30)
                XCTAssertEqual(rendered[o], rendered[o + 1])
            }
        }
        let outside = (5 * width + 5) * 4
        XCTAssertEqual(original[outside], rendered[outside])
    }

    func testObfuscateIsNotUndoneByLaterAnnotationsAndCountsAsAnEdit() throws {
        let model = FeatureImages.makeModel(FeatureImages.noise(width: 200, height: 120), scale: 2)
        model.add(Annotation(kind: .obfuscate(Obfuscation(rect: region, style: .pixelate, strength: 10)), color: .red, lineWidth: 0))
        model.add(model.makeAnnotation(.rectangle(CGRect(x: 80, y: 40, width: 10, height: 10))))
        XCTAssertTrue(model.hasUnexportedChanges)
        model.undo()
        XCTAssertEqual(model.annotations.count, 1)
    }

    func testHitTestMoveAndHandles() {
        let a = Annotation(kind: .obfuscate(Obfuscation(rect: region, style: .blur, strength: 10)), color: .red, lineWidth: 0)
        XCTAssertTrue(a.hitTest(CGPoint(x: 40, y: 25), tolerance: 3, includeInterior: true))
        XCTAssertFalse(a.hitTest(CGPoint(x: 40, y: 25), tolerance: 3, includeInterior: false), "interior only counts for the select/obfuscate tools")
        XCTAssertTrue(a.hitTest(CGPoint(x: 20, y: 25), tolerance: 3, includeInterior: false), "edges always hit")
        let moved = a.offsetBy(dx: 5, dy: -5)
        XCTAssertEqual(moved.bounds, region.offsetBy(dx: 5, dy: -5))
    }

    func testStrengthAndStyleApplyToSelection() {
        let model = FeatureImages.makeModel(FeatureImages.noise(width: 200, height: 120), scale: 2)
        let a = Annotation(kind: .obfuscate(Obfuscation(rect: region, style: .pixelate, strength: 10)), color: .red, lineWidth: 0)
        model.add(a)
        model.selectedID = a.id
        model.obfuscationStyle = .blur
        model.obfuscationStrength = 22
        guard case .obfuscate(let o) = model.selected?.kind else { return XCTFail("expected obfuscate") }
        XCTAssertEqual(o.style, .blur)
        XCTAssertEqual(o.strength, 22)
        XCTAssertTrue(model.showsObfuscationControls)
        let colorBefore = model.selected?.color
        model.color = .blue
        XCTAssertEqual(model.selected?.color, colorBefore, "color doesn't apply to obfuscation")
    }
}

final class TextEditTests: XCTestCase {
    private let size = CGSize(width: 520, height: 120)

    func testRecognizesWordsAndEstimatesFontSize() throws {
        let image = FeatureImages.text("Hello Wonderful World", fontSize: 28, size: size, scale: 2)
        let lines = TextRecognizer.recognize(in: image, canvasSize: size)
        try XCTSkipIf(lines.isEmpty, "Vision text recognition produced nothing in this environment")

        let line = try XCTUnwrap(lines.first)
        XCTAssertEqual(line.string.lowercased(), "hello wonderful world")
        XCTAssertEqual(line.words.count, 3)
        XCTAssertEqual(line.text(from: 1, to: 2).lowercased(), "wonderful world")

        let word = try XCTUnwrap(line.words.last)
        XCTAssertTrue(word.rect.minX > line.words[0].rect.maxX, "words are ordered left to right")
        let estimated = TextEditFactory.estimatedFontSize(for: line.text(from: 2, to: 2), in: word.rect)
        XCTAssertEqual(estimated, 28, accuracy: 28 * 0.25)
    }

    func testSamplesBackgroundAndTextColors() throws {
        let image = FeatureImages.text("Sample", fontSize: 28, size: size, scale: 2,
                                       textColor: NSColor(srgbRed: 0.9, green: 0.1, blue: 0.1, alpha: 1),
                                       background: NSColor(srgbRed: 0.1, green: 0.2, blue: 0.4, alpha: 1))
        let rect = CGRect(x: 38, y: 40, width: 110, height: 36)
        let colors = ColorSampler.sample(image: image, scale: 2, rect: rect)
        let bg = try XCTUnwrap(colors.background.usingColorSpace(.sRGB))
        XCTAssertEqual(bg.redComponent, 0.1, accuracy: 0.03)
        XCTAssertEqual(bg.blueComponent, 0.4, accuracy: 0.03)
        let fg = try XCTUnwrap(colors.text.usingColorSpace(.sRGB))
        XCTAssertGreaterThan(fg.redComponent, 0.6)
        XCTAssertLessThan(fg.blueComponent, 0.45)
    }

    func testReplacingAWordCoversTheOriginalAndDrawsTheNewText() throws {
        let image = FeatureImages.text("Hello Wonderful World", fontSize: 28, size: size, scale: 2)
        let lines = TextRecognizer.recognize(in: image, canvasSize: size)
        try XCTSkipIf(lines.isEmpty, "Vision text recognition produced nothing in this environment")
        let line = try XCTUnwrap(lines.first)
        let target = line.rect(from: 2, to: 2) // "World"

        var edit = TextEditFactory.makeTextEdit(string: "World", rect: target, image: image, scale: 2)
        guard case .text(var box) = edit.kind else { return XCTFail("expected text") }
        XCTAssertEqual(box.replacing, target)
        XCTAssertFalse(box.isBold, "regular source text should stay regular")
        XCTAssertEqual(box.backgroundColor.perceivedBrightness, 1, accuracy: 0.05)
        XCTAssertLessThan(edit.color.perceivedBrightness, 0.3)

        // Replace "World" with a much shorter word: the tail of the old word must be gone.
        box.string = "Hi"
        edit.kind = .text(box)
        let model = FeatureImages.makeModel(image, scale: 2)
        model.add(edit)
        let rendered = FeatureImages.pixels(try XCTUnwrap(model.renderImage()))
        let original = FeatureImages.pixels(image)

        func darkPixels(_ p: [UInt8], in rect: CGRect) -> Int {
            var n = 0
            for y in Int(rect.minY * 2)..<Int(rect.maxY * 2) {
                for x in Int(rect.minX * 2)..<Int(rect.maxX * 2) where p[(y * image.width + x) * 4] < 110 { n += 1 }
            }
            return n
        }
        let tail = CGRect(x: target.maxX - target.width * 0.3, y: target.minY, width: target.width * 0.3, height: target.height)
        XCTAssertGreaterThan(darkPixels(original, in: tail), 20, "test setup: the original has ink there")
        XCTAssertEqual(darkPixels(rendered, in: tail), 0, "the old text must be fully covered")

        // Text before the edit is untouched.
        let before = CGRect(x: 0, y: 0, width: line.words[1].rect.maxX, height: size.height)
        XCTAssertEqual(darkPixels(original, in: before), darkPixels(rendered, in: before))
        // And there is new ink where the replacement was drawn.
        XCTAssertGreaterThan(darkPixels(rendered, in: CGRect(x: target.minX, y: target.minY, width: target.width * 0.3, height: target.height)), 10)
    }

    func testDetectsBoldVersusRegularSourceText() throws {
        for (bold, expected) in [(true, true), (false, false)] {
            let ctx = CGContext(data: nil, width: Int(size.width * 2), height: Int(size.height * 2), bitsPerComponent: 8,
                                bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
            ctx.scaleBy(x: 2, y: 2)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
            NSColor.white.setFill(); CGRect(origin: .zero, size: size).fill()
            ("Quarterly PAID" as NSString).draw(at: CGPoint(x: 40, y: 40),
                withAttributes: [.font: NSFont.systemFont(ofSize: 28, weight: bold ? .bold : .regular), .foregroundColor: NSColor.black])
            NSGraphicsContext.restoreGraphicsState()
            let image = ctx.makeImage()!
            let lines = TextRecognizer.recognize(in: image, canvasSize: size)
            try XCTSkipIf(lines.isEmpty, "Vision text recognition produced nothing in this environment")
            let line = try XCTUnwrap(lines.first)
            let rect = line.rect(from: 0, to: line.words.count - 1)
            let edit = TextEditFactory.makeTextEdit(string: line.string, rect: rect, image: image, scale: 2)
            XCTAssertEqual(edit.textBox?.isBold, expected, bold ? "bold text should be detected as bold" : "regular text should stay regular")
        }
    }

    func testMovingReplacementTextLeavesTheCoverInPlace() {
        let rect = CGRect(x: 40, y: 40, width: 60, height: 20)
        let box = Annotation.TextBox(origin: CGPoint(x: 30, y: 35), string: "x", fontSize: 18, hasBackground: true,
                                     backgroundColor: .white, isBold: false, replacing: rect)
        let moved = Annotation(kind: .text(box), color: .black, lineWidth: 0).offsetBy(dx: 100, dy: 50)
        XCTAssertEqual(moved.textBox?.replacing, rect)
        XCTAssertEqual(moved.textBox?.origin, CGPoint(x: 130, y: 85))
    }

    func testBlankReplacementErasesText() throws {
        let image = FeatureImages.text("Erase me", fontSize: 28, size: size, scale: 2)
        let rect = CGRect(x: 36, y: 40, width: 120, height: 40)
        var edit = TextEditFactory.makeTextEdit(string: "Erase me", rect: rect, image: image, scale: 2)
        guard case .text(var box) = edit.kind else { return XCTFail() }
        box.string = ""
        edit.kind = .text(box)
        let model = FeatureImages.makeModel(image, scale: 2)
        model.add(edit)
        let rendered = FeatureImages.pixels(try XCTUnwrap(model.renderImage()))
        var dark = 0
        for y in 80..<160 { for x in 72..<240 where rendered[(y * image.width + x) * 4] < 110 { dark += 1 } }
        XCTAssertEqual(dark, 0)
    }

    func testBoldAndStylePropagateFromSelection() {
        let model = FeatureImages.makeModel(FeatureImages.noise(width: 200, height: 120), scale: 2)
        let box = Annotation.TextBox(origin: CGPoint(x: 10, y: 10), string: "Hi", fontSize: 20, hasBackground: true,
                                     backgroundColor: .white, isBold: false, replacing: CGRect(x: 10, y: 10, width: 30, height: 20))
        let a = Annotation(kind: .text(box), color: .black, lineWidth: 0)
        model.add(a)
        model.selectedID = a.id
        XCTAssertFalse(model.textBold)
        XCTAssertTrue(model.selectionReplacesText)
        model.textBold = true
        XCTAssertEqual(model.selected?.textBox?.isBold, true)
        model.textBackground = false
        XCTAssertEqual(model.selected?.textBox?.hasBackground, true, "replacement text keeps its cover")
    }

    func testModelRecognizesTextInTheBackground() throws {
        let image = FeatureImages.text("Background scan", fontSize: 28, size: size, scale: 2)
        let model = FeatureImages.makeModel(image, scale: 2)
        XCTAssertEqual(model.textRecognitionState, .idle)
        model.tool = .editText
        XCTAssertEqual(model.textRecognitionState, .running)
        let done = expectation(description: "recognition finished")
        let timer = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { timer in
            if model.textRecognitionState == .done { timer.invalidate(); done.fulfill() }
        }
        wait(for: [done], timeout: 30)
        timer.invalidate()
        try XCTSkipIf(model.recognizedLines.isEmpty, "Vision text recognition produced nothing in this environment")
        XCTAssertEqual(model.recognizedLines.count, 1)
    }
}
