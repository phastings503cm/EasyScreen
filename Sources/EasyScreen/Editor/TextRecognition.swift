import AppKit
import Vision

/// A word found in the screenshot. Geometry is in image points, top-left origin.
struct RecognizedWord: Equatable {
    var rect: CGRect
    /// Character offsets into the owning line's `string`.
    var start: Int
    var end: Int
}

struct RecognizedLine: Equatable {
    var string: String
    var rect: CGRect
    var words: [RecognizedWord]

    /// The text covered by words `first...last` (including the original spacing between them).
    func text(from first: Int, to last: Int) -> String {
        guard words.indices.contains(first), words.indices.contains(last) else { return "" }
        let characters = Array(string)
        let lower = min(words[first].start, words[last].start)
        let upper = max(words[first].end, words[last].end)
        return String(characters[lower..<min(upper, characters.count)])
    }

    func rect(from first: Int, to last: Int) -> CGRect {
        let lower = min(first, last), upper = max(first, last)
        guard words.indices.contains(lower), words.indices.contains(upper) else { return .zero }
        return words[lower...upper].map(\.rect).reduce(words[lower].rect) { $0.union($1) }
    }
}

enum TextRecognitionState: Equatable {
    case idle, running, done
}

enum TextRecognizer {
    /// Finds text in `image` with Vision. Blocking: call off the main thread.
    ///
    /// Uses Vision's fast recognizer, which reads rendered screen text well and
    /// answers in milliseconds, and only tries the accurate model when the fast
    /// one finds nothing. (The accurate model needs the machine-learning
    /// runtime; where that is broken, its first attempt can stall for close to
    /// a minute before failing, so it must never be the first choice.)
    static func recognize(in image: CGImage, canvasSize: CGSize) -> [RecognizedLine] {
        for level in [VNRequestTextRecognitionLevel.fast, .accurate] {
            let lines = recognize(in: image, canvasSize: canvasSize, level: level)
            if !lines.isEmpty { return lines }
        }
        return []
    }

    static func recognize(in image: CGImage, canvasSize: CGSize, level: VNRequestTextRecognitionLevel) -> [RecognizedLine] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = level
        // Screenshots are mostly UI strings, code and names; "correcting"
        // them would change what's on screen.
        request.usesLanguageCorrection = false
        if level == .accurate { request.automaticallyDetectsLanguage = true }

        let handler = VNImageRequestHandler(cgImage: image, options: [:])
        do { try handler.perform([request]) } catch { return [] }

        func convert(_ normalized: CGRect) -> CGRect {
            CGRect(x: normalized.minX * canvasSize.width, y: (1 - normalized.maxY) * canvasSize.height,
                   width: normalized.width * canvasSize.width, height: normalized.height * canvasSize.height)
        }

        var lines: [RecognizedLine] = []
        for observation in request.results ?? [] {
            guard let candidate = observation.topCandidates(1).first else { continue }
            let string = candidate.string
            var words: [RecognizedWord] = []

            // Whitespace-separated tokens keep things like "file.swift:42" whole.
            var index = string.startIndex
            var offset = 0
            while index < string.endIndex {
                while index < string.endIndex, string[index].isWhitespace {
                    index = string.index(after: index); offset += 1
                }
                guard index < string.endIndex else { break }
                let tokenStart = index, startOffset = offset
                while index < string.endIndex, !string[index].isWhitespace {
                    index = string.index(after: index); offset += 1
                }
                if let box = try? candidate.boundingBox(for: tokenStart..<index) {
                    words.append(RecognizedWord(rect: convert(box.boundingBox), start: startOffset, end: offset))
                }
            }
            guard !words.isEmpty else { continue }
            lines.append(RecognizedLine(string: string, rect: convert(observation.boundingBox), words: words))
        }
        // Reading order: top to bottom, then left to right.
        return lines.sorted { ($0.rect.minY, $0.rect.minX) < ($1.rect.minY, $1.rect.minX) }
    }
}

/// Estimates the colors of a piece of text and the surface behind it.
enum ColorSampler {
    struct Result {
        var background: NSColor
        var text: NSColor
        /// Share of the region's pixels that are clearly "ink" (about half way
        /// to the text color or more). Heavier weights have a higher ratio.
        var inkRatio: CGFloat = 0
    }

    static func sample(image: CGImage, scale: CGFloat, rect: CGRect) -> Result {
        let imageBounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let inner = CGRect(x: rect.minX * scale, y: rect.minY * scale, width: rect.width * scale, height: rect.height * scale)
            .integral.intersection(imageBounds)
        let fallback = Result(background: .white, text: .black)
        guard !inner.isNull, inner.width >= 1, inner.height >= 1 else { return fallback }

        let margin: CGFloat = 4
        let outer = inner.insetBy(dx: -margin, dy: -margin).intersection(imageBounds)
        guard let crop = image.cropping(to: outer) else { return fallback }
        let w = crop.width, h = crop.height

        var bytes = [UInt8](repeating: 0, count: w * h * 4)
        let drawn: Bool = bytes.withUnsafeMutableBytes { raw in
            guard let ctx = CGContext(data: raw.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
            else { return false }
            ctx.draw(crop, in: CGRect(x: 0, y: 0, width: w, height: h))
            return true
        }
        guard drawn else { return fallback }

        // The text region in crop coordinates (memory is top-row-first).
        let innerInCrop = CGRect(x: inner.minX - outer.minX, y: inner.minY - outer.minY,
                                 width: inner.width, height: inner.height)

        // Background: the most common color just around the text.
        struct Bucket { var count = 0; var r = 0; var g = 0; var b = 0 }
        var buckets: [Int: Bucket] = [:]
        var all = Bucket()
        for y in 0..<h {
            for x in 0..<w {
                let o = (y * w + x) * 4
                let r = Int(bytes[o]), g = Int(bytes[o + 1]), b = Int(bytes[o + 2])
                all.count += 1; all.r += r; all.g += g; all.b += b
                if innerInCrop.contains(CGPoint(x: x, y: y)) { continue }
                let key = (r >> 3) << 10 | (g >> 3) << 5 | (b >> 3)
                var bucket = buckets[key, default: Bucket()]
                bucket.count += 1; bucket.r += r; bucket.g += g; bucket.b += b
                buckets[key] = bucket
            }
        }
        let dominant = buckets.values.max { $0.count < $1.count } ?? all
        guard dominant.count > 0 else { return fallback }
        let bg = (r: dominant.r / dominant.count, g: dominant.g / dominant.count, b: dominant.b / dominant.count)

        // Text: average of the pixels furthest from the background.
        func distance(_ r: Int, _ g: Int, _ b: Int) -> Int {
            (r - bg.r) * (r - bg.r) + (g - bg.g) * (g - bg.g) + (b - bg.b) * (b - bg.b)
        }
        var maxDistance = 0
        let x0 = Int(innerInCrop.minX), x1 = min(w, Int(innerInCrop.maxX))
        let y0 = Int(innerInCrop.minY), y1 = min(h, Int(innerInCrop.maxY))
        for y in y0..<y1 {
            for x in x0..<x1 {
                let o = (y * w + x) * 4
                maxDistance = max(maxDistance, distance(Int(bytes[o]), Int(bytes[o + 1]), Int(bytes[o + 2])))
            }
        }

        let background = NSColor(srgbRed: CGFloat(bg.r) / 255, green: CGFloat(bg.g) / 255, blue: CGFloat(bg.b) / 255, alpha: 1)
        // Nothing distinguishable from the background: pick a readable color.
        guard maxDistance > 40 * 40 else {
            return Result(background: background, text: background.perceivedBrightness > 0.5 ? .black : .white)
        }
        var sum = (r: 0, g: 0, b: 0), count = 0, ink = 0
        for y in y0..<y1 {
            for x in x0..<x1 {
                let o = (y * w + x) * 4
                let r = Int(bytes[o]), g = Int(bytes[o + 1]), b = Int(bytes[o + 2])
                let d = distance(r, g, b)
                if d * 10 >= maxDistance * 6 {
                    sum.r += r; sum.g += g; sum.b += b; count += 1
                }
                if d * 4 >= maxDistance { ink += 1 }
            }
        }
        let area = max(1, (x1 - x0) * (y1 - y0))
        let text = NSColor(srgbRed: CGFloat(sum.r / max(count, 1)) / 255, green: CGFloat(sum.g / max(count, 1)) / 255,
                           blue: CGFloat(sum.b / max(count, 1)) / 255, alpha: 1)
        return Result(background: background, text: text, inkRatio: CGFloat(ink) / CGFloat(area))
    }
}

enum TextEditFactory {
    /// A font size that makes `string` (set in the system font) about as wide as `rect`.
    static func estimatedFontSize(for string: String, in rect: CGRect, bold: Bool = false) -> CGFloat {
        let heightBased = rect.height * 0.9
        let reference: CGFloat = 20
        let width = (string as NSString).size(withAttributes: [.font: AnnotationRenderer.font(size: reference, bold: bold)]).width
        guard string.count >= 2, width > 0 else { return max(heightBased, 8) }
        let widthBased = reference * rect.width / width
        return min(max(widthBased, rect.height * 0.5), rect.height * 1.6).rounded()
    }

    /// Guesses whether `string` is set in a bold weight by rendering it both
    /// ways at the size that fits `rect` and seeing which one has an ink density
    /// closer to the original's.
    static func looksBold(string: String, rect: CGRect, original: ColorSampler.Result, scale: CGFloat) -> Bool {
        guard string.count >= 2, original.inkRatio > 0 else { return false }
        let margin: CGFloat = 8
        let size = CGSize(width: rect.width + margin * 2, height: rect.height + margin * 2)

        func ratio(bold: Bool) -> CGFloat? {
            let fontSize = estimatedFontSize(for: string, in: rect, bold: bold)
            guard let ctx = CGContext(data: nil, width: Int((size.width * scale).rounded(.up)),
                                      height: Int((size.height * scale).rounded(.up)), bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                      bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
            else { return nil }
            ctx.scaleBy(x: scale, y: scale)
            NSGraphicsContext.saveGraphicsState()
            NSGraphicsContext.current = NSGraphicsContext(cgContext: ctx, flipped: false)
            original.background.setFill()
            CGRect(origin: .zero, size: size).fill()
            let attributes = AnnotationRenderer.textAttributes(fontSize: fontSize, color: original.text, bold: bold)
            let textSize = (string as NSString).size(withAttributes: attributes)
            (string as NSString).draw(at: CGPoint(x: margin, y: size.height / 2 - textSize.height / 2), withAttributes: attributes)
            NSGraphicsContext.restoreGraphicsState()
            guard let image = ctx.makeImage() else { return nil }
            return ColorSampler.sample(image: image, scale: scale,
                                       rect: CGRect(x: margin, y: margin, width: rect.width, height: rect.height)).inkRatio
        }
        guard let regular = ratio(bold: false), let bold = ratio(bold: true) else { return false }
        return abs(bold - original.inkRatio) < abs(regular - original.inkRatio)
    }

    /// Builds a "replace this text" annotation: the original is covered with the
    /// sampled background and the (initially identical) text is drawn on top.
    static func makeTextEdit(string: String, rect: CGRect, image: CGImage, scale: CGFloat) -> Annotation {
        let colors = ColorSampler.sample(image: image, scale: scale, rect: rect)
        let bold = looksBold(string: string, rect: rect, original: colors, scale: scale)
        var box = Annotation.TextBox(origin: .zero, string: string,
                                     fontSize: estimatedFontSize(for: string, in: rect, bold: bold),
                                     hasBackground: true, backgroundColor: colors.background,
                                     isBold: bold, replacing: rect)
        let frame = AnnotationRenderer.textFrame(for: box)
        let pad = AnnotationRenderer.textPadding(fontSize: box.fontSize)
        box.origin = CGPoint(x: rect.minX - pad.width, y: rect.midY - frame.height / 2)
        return Annotation(kind: .text(box), color: colors.text, lineWidth: 0)
    }
}
