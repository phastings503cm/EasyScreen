import AppKit

enum EditorTool: String, CaseIterable, Identifiable {
    case select, rectangle, ellipse, arrow, highlighter, text, step, obfuscate, editText

    var id: String { rawValue }

    var title: String {
        switch self {
        case .select: return "Select"
        case .rectangle: return "Rectangle"
        case .ellipse: return "Circle"
        case .arrow: return "Arrow"
        case .highlighter: return "Highlighter"
        case .text: return "Text"
        case .step: return "Number"
        case .obfuscate: return "Obfuscate"
        case .editText: return "Edit Text"
        }
    }

    var symbol: String {
        switch self {
        case .select: return "cursorarrow"
        case .rectangle: return "rectangle"
        case .ellipse: return "circle"
        case .arrow: return "arrow.up.right"
        case .highlighter: return "highlighter"
        case .text: return "textformat"
        case .step: return "1.circle"
        case .obfuscate: return "squareshape.split.3x3"
        case .editText: return "character.cursor.ibeam"
        }
    }

    var shortcut: Character {
        switch self {
        case .select: return "v"
        case .rectangle: return "r"
        case .ellipse: return "o"
        case .arrow: return "a"
        case .highlighter: return "h"
        case .text: return "t"
        case .step: return "n"
        case .obfuscate: return "b"
        case .editText: return "e"
        }
    }
}

/// How the highlighter draws: a freehand marker stroke, or a filled box.
enum HighlighterMode: String, CaseIterable, Identifiable {
    case pen, box

    var id: String { rawValue }

    var title: String {
        switch self {
        case .pen: return "Pen"
        case .box: return "Box"
        }
    }
}

/// A numbered badge ("step 1, step 2, …") placed with the Number tool. The
/// annotation's color is the badge fill.
struct StepMarker: Equatable {
    var center: CGPoint
    var number: Int
    /// Badge diameter in image points.
    var size: CGFloat
    var fontName: String = AnnotationFont.system

    static let sizeRange: ClosedRange<CGFloat> = 16...120
    static let defaultSize: CGFloat = 32
}

/// Font families offered for text and number badges. The first four are
/// variants of the system font; anything else is an installed family name.
enum AnnotationFont {
    static let system = "System"
    static let rounded = "Rounded"
    static let serif = "Serif"
    static let monospaced = "Monospaced"

    static let systemVariants = [system, rounded, serif, monospaced]
    /// Common families shown before the full list.
    static let featured = ["Helvetica Neue", "Avenir Next", "Futura", "Georgia", "Times New Roman", "Gill Sans",
                           "American Typewriter", "Menlo", "Marker Felt", "Chalkboard SE", "Noteworthy"]

    /// Featured families that are actually installed.
    static var availableFeatured: [String] {
        let installed = Set(NSFontManager.shared.availableFontFamilies)
        return featured.filter(installed.contains)
    }

    static var allFamilies: [String] {
        NSFontManager.shared.availableFontFamilies.filter { !$0.hasPrefix(".") }.sorted()
    }

    static func font(name: String, size: CGFloat, bold: Bool, italic: Bool = false) -> NSFont {
        let base: NSFont
        switch name {
        case system, rounded, serif, monospaced:
            let font = NSFont.systemFont(ofSize: size, weight: bold ? .bold : .regular)
            let design: NSFontDescriptor.SystemDesign
            switch name {
            case rounded: design = .rounded
            case serif: design = .serif
            case monospaced: design = .monospaced
            default: design = .default
            }
            if design != .default, let descriptor = font.fontDescriptor.withDesign(design),
               let designed = NSFont(descriptor: descriptor, size: size) {
                base = designed
            } else {
                base = font
            }
        default:
            let manager = NSFontManager.shared
            if let family = manager.font(withFamily: name, traits: bold ? .boldFontMask : [], weight: bold ? 9 : 5, size: size) {
                // Families without a bold face come back regular; ask for the trait explicitly.
                base = bold ? manager.convert(family, toHaveTrait: .boldFontMask) : family
            } else {
                base = NSFont.systemFont(ofSize: size, weight: bold ? .bold : .regular)
            }
        }
        guard italic else { return base }
        let italicFont = NSFontManager.shared.convert(base, toHaveTrait: .italicFontMask)
        // Families without an italic face keep the upright one; text drawing
        // slants it instead (see `obliqueness(for:italic:)`).
        return italicFont.fontDescriptor.symbolicTraits.contains(.italic) ? italicFont : base
    }

    /// Slant to apply when italic was asked for but the font has no italic face.
    static func obliqueness(for font: NSFont, italic: Bool) -> CGFloat? {
        guard italic, !font.fontDescriptor.symbolicTraits.contains(.italic) else { return nil }
        return 0.2
    }

    /// Name for the toolbar, shortened with an ellipsis past `maxLength`.
    static func displayName(_ name: String, maxLength: Int = .max) -> String {
        let display = name == system ? "System Font" : name
        guard display.count > maxLength, maxLength > 1 else { return display }
        return String(display.prefix(maxLength - 1)) + "…"
    }
}

/// A single mark drawn on top of the screenshot. Geometry is in image points
/// (pixels ÷ scale), with the origin at the top-left.
struct Annotation: Identifiable, Equatable {
    struct TextBox: Equatable {
        /// Top-left of the text box (including background padding).
        var origin: CGPoint
        var string: String
        var fontSize: CGFloat
        var hasBackground: Bool
        var backgroundColor: NSColor
        var isBold: Bool = true
        var isItalic: Bool = false
        var fontName: String = AnnotationFont.system
        /// Set when this text replaces text that is already in the screenshot:
        /// that region is covered with `backgroundColor` and the new text is
        /// drawn on top. Moving the text leaves the cover where it is.
        var replacing: CGRect? = nil
    }

    enum Kind: Equatable {
        case rectangle(CGRect)
        case ellipse(CGRect)
        case arrow(from: CGPoint, to: CGPoint)
        case text(TextBox)
        case obfuscate(Obfuscation)
        /// Freehand highlighter stroke; `lineWidth` is the marker width.
        case highlight([CGPoint])
        /// Highlighter box: a filled rectangle tinted like the marker.
        case highlightRect(CGRect)
        /// Numbered badge.
        case step(StepMarker)
    }

    let id: UUID
    var kind: Kind
    var color: NSColor
    var lineWidth: CGFloat

    init(id: UUID = UUID(), kind: Kind, color: NSColor, lineWidth: CGFloat) {
        self.id = id
        self.kind = kind
        self.color = color
        self.lineWidth = lineWidth
    }

    var isText: Bool {
        if case .text = kind { return true }
        return false
    }

    /// Either kind of highlighter mark (they share the highlighter's style).
    var isHighlight: Bool {
        switch kind {
        case .highlight, .highlightRect: return true
        default: return false
        }
    }

    var isPenHighlight: Bool {
        if case .highlight = kind { return true }
        return false
    }

    var stepMarker: StepMarker? {
        if case .step(let marker) = kind { return marker }
        return nil
    }

    /// What this is called in the style bar ("Selected arrow").
    var kindName: String {
        switch kind {
        case .rectangle: return "rectangle"
        case .ellipse: return "circle"
        case .arrow: return "arrow"
        case .text(let box): return box.replacing != nil ? "text edit" : "text"
        case .obfuscate: return "obfuscation"
        case .highlight: return "highlight"
        case .highlightRect: return "highlight box"
        case .step: return "number"
        }
    }

    var textBox: TextBox? {
        if case .text(let box) = kind { return box }
        return nil
    }

    /// Bounding box used for selection outlines and hit testing.
    var bounds: CGRect {
        switch kind {
        case .rectangle(let r), .ellipse(let r):
            return r.standardized.insetBy(dx: -lineWidth / 2, dy: -lineWidth / 2)
        case .arrow(let a, let b):
            let head = AnnotationRenderer.arrowHeadLength(lineWidth: lineWidth)
            return CGRect(x: min(a.x, b.x), y: min(a.y, b.y), width: abs(a.x - b.x), height: abs(a.y - b.y))
                .insetBy(dx: -head / 2, dy: -head / 2)
        case .text(let box):
            return AnnotationRenderer.textFrame(for: box)
        case .obfuscate(let o):
            return o.rect.standardized
        case .highlight(let points):
            guard let first = points.first else { return .zero }
            return points.dropFirst().reduce(CGRect(origin: first, size: .zero)) { $0.union(CGRect(origin: $1, size: .zero)) }
                .insetBy(dx: -lineWidth / 2, dy: -lineWidth / 2)
        case .highlightRect(let r):
            return r.standardized
        case .step(let marker):
            return AnnotationRenderer.stepFrame(for: marker)
        }
    }

    func offsetBy(dx: CGFloat, dy: CGFloat) -> Annotation {
        var copy = self
        switch kind {
        case .rectangle(let r): copy.kind = .rectangle(r.offsetBy(dx: dx, dy: dy))
        case .ellipse(let r): copy.kind = .ellipse(r.offsetBy(dx: dx, dy: dy))
        case .arrow(let a, let b):
            copy.kind = .arrow(from: CGPoint(x: a.x + dx, y: a.y + dy), to: CGPoint(x: b.x + dx, y: b.y + dy))
        case .text(var box):
            box.origin = CGPoint(x: box.origin.x + dx, y: box.origin.y + dy)
            copy.kind = .text(box)
        case .obfuscate(var o):
            o.rect = o.rect.offsetBy(dx: dx, dy: dy)
            copy.kind = .obfuscate(o)
        case .highlight(let points):
            copy.kind = .highlight(points.map { CGPoint(x: $0.x + dx, y: $0.y + dy) })
        case .highlightRect(let r):
            copy.kind = .highlightRect(r.offsetBy(dx: dx, dy: dy))
        case .step(var marker):
            marker.center = CGPoint(x: marker.center.x + dx, y: marker.center.y + dy)
            copy.kind = .step(marker)
        }
        return copy
    }

    // MARK: Hit testing

    private static func rectangleHit(_ r: CGRect, _ p: CGPoint, reach: CGFloat, includeInterior: Bool) -> Bool {
        let outer = r.insetBy(dx: -reach, dy: -reach)
        if includeInterior { return outer.contains(p) }
        let inner = r.insetBy(dx: reach, dy: reach)
        return outer.contains(p) && (inner.isEmpty || !inner.contains(p))
    }

    /// - Parameters:
    ///   - tolerance: grab distance in image points.
    ///   - includeInterior: when true, clicking inside a rectangle / circle hits it.
    func hitTest(_ p: CGPoint, tolerance: CGFloat, includeInterior: Bool) -> Bool {
        let reach = tolerance + lineWidth / 2
        switch kind {
        case .rectangle(let raw):
            return Self.rectangleHit(raw.standardized, p, reach: reach, includeInterior: includeInterior)
        case .obfuscate(let o):
            return Self.rectangleHit(o.rect.standardized, p, reach: reach, includeInterior: includeInterior)
        case .highlightRect(let raw):
            return Self.rectangleHit(raw.standardized, p, reach: tolerance, includeInterior: includeInterior)
        case .step(let marker):
            let frame = AnnotationRenderer.stepFrame(for: marker)
            let radius = frame.height / 2
            // Distance to the pill's centre line.
            let a = CGPoint(x: frame.minX + radius, y: frame.midY), b = CGPoint(x: frame.maxX - radius, y: frame.midY)
            return Geometry.distance(from: p, toSegment: a, b) <= radius + tolerance
        case .ellipse(let raw):
            let r = raw.standardized
            let rx = max(r.width / 2, 0.5), ry = max(r.height / 2, 0.5)
            let nx = (p.x - r.midX) / rx, ny = (p.y - r.midY) / ry
            let d = sqrt(nx * nx + ny * ny)
            if includeInterior, d <= 1 { return true }
            return abs(d - 1) * min(rx, ry) <= reach
        case .arrow(let a, let b):
            return Geometry.distance(from: p, toSegment: a, b) <= reach + 2
        case .highlight(let points):
            guard let first = points.first else { return false }
            if points.count == 1 { return hypot(p.x - first.x, p.y - first.y) <= reach }
            return zip(points, points.dropFirst()).contains { Geometry.distance(from: p, toSegment: $0, $1) <= reach }
        case .text(let box):
            return AnnotationRenderer.textFrame(for: box).insetBy(dx: -tolerance / 2, dy: -tolerance / 2).contains(p)
        }
    }
}

enum Geometry {
    static func distance(from p: CGPoint, toSegment a: CGPoint, _ b: CGPoint) -> CGFloat {
        let dx = b.x - a.x, dy = b.y - a.y
        let lengthSquared = dx * dx + dy * dy
        guard lengthSquared > 0 else { return hypot(p.x - a.x, p.y - a.y) }
        let t = max(0, min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / lengthSquared))
        return hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy))
    }

    static func rect(from a: CGPoint, to b: CGPoint, square: Bool) -> CGRect {
        var dx = b.x - a.x, dy = b.y - a.y
        if square {
            let side = max(abs(dx), abs(dy))
            dx = dx < 0 ? -side : side
            dy = dy < 0 ? -side : side
        }
        return CGRect(x: min(a.x, a.x + dx), y: min(a.y, a.y + dy), width: abs(dx), height: abs(dy))
    }

    /// Snaps the direction from `a` to `b` to the nearest 45°.
    static func snap45(from a: CGPoint, to b: CGPoint) -> CGPoint {
        let dx = b.x - a.x, dy = b.y - a.y
        let length = hypot(dx, dy)
        let angle = (atan2(dy, dx) / (.pi / 4)).rounded() * (.pi / 4)
        return CGPoint(x: a.x + cos(angle) * length, y: a.y + sin(angle) * length)
    }
}

/// Draws annotations into the current (flipped) `NSGraphicsContext`. Used both
/// by the on-screen canvas and when rendering the final image.
enum AnnotationRenderer {
    static func font(size: CGFloat, bold: Bool = true) -> NSFont {
        .systemFont(ofSize: size, weight: bold ? .bold : .regular)
    }

    static func font(for box: Annotation.TextBox) -> NSFont {
        AnnotationFont.font(name: box.fontName, size: box.fontSize, bold: box.isBold, italic: box.isItalic)
    }

    static func textPadding(fontSize: CGFloat) -> CGSize {
        CGSize(width: (fontSize * 0.4).rounded(), height: (fontSize * 0.2).rounded())
    }

    static func cornerRadius(fontSize: CGFloat) -> CGFloat {
        (fontSize * 0.3).rounded()
    }

    static func arrowHeadLength(lineWidth: CGFloat) -> CGFloat {
        max(lineWidth * 3.6, 14)
    }

    static func textAttributes(fontSize: CGFloat, color: NSColor, bold: Bool = true) -> [NSAttributedString.Key: Any] {
        [.font: font(size: fontSize, bold: bold), .foregroundColor: color]
    }

    static func textAttributes(for box: Annotation.TextBox, color: NSColor) -> [NSAttributedString.Key: Any] {
        let font = font(for: box)
        var attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: color]
        if let slant = AnnotationFont.obliqueness(for: font, italic: box.isItalic) { attributes[.obliqueness] = slant }
        return attributes
    }

    /// Size of the text itself (without padding). Empty strings still get one
    /// line's height so the caret has somewhere to live.
    static func textSize(for box: Annotation.TextBox) -> CGSize {
        let measured = box.string.isEmpty ? "W" : box.string
        // A trailing newline doesn't count towards the bounding rect; pad it.
        let string = measured.hasSuffix("\n") ? measured + " " : measured
        let attributed = NSAttributedString(string: string, attributes: textAttributes(for: box, color: .black))
        let rect = attributed.boundingRect(with: CGSize(width: 100_000, height: 100_000),
                                           options: [.usesLineFragmentOrigin, .usesFontLeading])
        let width = box.string.isEmpty ? box.fontSize * 0.5 : ceil(rect.width)
        return CGSize(width: width, height: ceil(rect.height))
    }

    static func textFrame(for box: Annotation.TextBox) -> CGRect {
        let size = textSize(for: box)
        let pad = textPadding(fontSize: box.fontSize)
        return CGRect(x: box.origin.x, y: box.origin.y,
                      width: size.width + pad.width * 2, height: size.height + pad.height * 2)
    }

    static func shapeShadow() -> NSShadow {
        let shadow = NSShadow()
        shadow.shadowBlurRadius = 3
        shadow.shadowOffset = .zero
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.35)
        return shadow
    }

    static func draw(_ annotation: Annotation, context: AnnotationRenderContext) {
        NSGraphicsContext.saveGraphicsState()
        defer { NSGraphicsContext.restoreGraphicsState() }

        switch annotation.kind {
        case .rectangle(let raw):
            shapeShadow().set()
            let r = raw.standardized
            let path = NSBezierPath(roundedRect: r, xRadius: min(annotation.lineWidth, r.width / 2),
                                    yRadius: min(annotation.lineWidth, r.height / 2))
            path.lineWidth = annotation.lineWidth
            path.lineJoinStyle = .round
            annotation.color.setStroke()
            path.stroke()

        case .ellipse(let raw):
            shapeShadow().set()
            let path = NSBezierPath(ovalIn: raw.standardized)
            path.lineWidth = annotation.lineWidth
            annotation.color.setStroke()
            path.stroke()

        case .arrow(let a, let b):
            shapeShadow().set()
            drawArrow(from: a, to: b, lineWidth: annotation.lineWidth, color: annotation.color)

        case .text(let box):
            drawText(box, color: annotation.color)

        case .obfuscate(let obfuscation):
            drawObfuscation(obfuscation, context: context)

        case .highlight(let points):
            drawHighlight(points, width: annotation.lineWidth, color: annotation.color)

        case .highlightRect(let r):
            drawHighlightRect(r.standardized, color: annotation.color)

        case .step(let marker):
            drawStep(marker, color: annotation.color)
        }
    }

    /// The badge outline: a circle, widened into a pill for long numbers.
    static func stepFrame(for marker: StepMarker) -> CGRect {
        let size = marker.size
        let textWidth = (String(marker.number) as NSString).size(withAttributes: [.font: stepFont(for: marker)]).width
        let width = max(size, ceil(textWidth + size * 0.5))
        return CGRect(x: marker.center.x - width / 2, y: marker.center.y - size / 2, width: width, height: size)
    }

    static func stepFont(for marker: StepMarker) -> NSFont {
        AnnotationFont.font(name: marker.fontName, size: marker.size * 0.56, bold: true)
    }

    /// Number color on a badge: white on dark fills, near-black on light ones.
    static func stepTextColor(on fill: NSColor) -> NSColor {
        fill.perceivedBrightness > 0.72 ? NSColor(white: 0.1, alpha: 1) : .white
    }

    static func drawStep(_ marker: StepMarker, color: NSColor) {
        let frame = stepFrame(for: marker)
        let radius = frame.height / 2
        let ring = max(1.5, marker.size * 0.07)
        let badge = NSBezierPath(roundedRect: frame, xRadius: radius, yRadius: radius)

        NSGraphicsContext.saveGraphicsState()
        shapeShadow().set()
        color.withAlphaComponent(1).setFill()
        badge.fill()
        NSGraphicsContext.restoreGraphicsState()

        // A contrasting ring keeps the badge visible on any background.
        let inset = frame.insetBy(dx: ring / 2, dy: ring / 2)
        let ringPath = NSBezierPath(roundedRect: inset, xRadius: inset.height / 2, yRadius: inset.height / 2)
        ringPath.lineWidth = ring
        (color.perceivedBrightness > 0.72 ? NSColor(white: 0.15, alpha: 0.85) : NSColor(white: 1, alpha: 0.95)).setStroke()
        ringPath.stroke()

        let font = stepFont(for: marker)
        let string = NSAttributedString(string: String(marker.number),
                                        attributes: [.font: font, .foregroundColor: stepTextColor(on: color)])
        let size = string.size()
        // Centre the digits optically: baseline at middle + half the cap height.
        let baseline = frame.midY + font.capHeight / 2
        string.draw(with: CGRect(x: frame.midX - size.width / 2, y: baseline, width: size.width, height: 0),
                    options: [])
    }

    /// A highlighter box: the color multiplied into the screenshot, so text
    /// underneath stays readable.
    static func drawHighlightRect(_ rect: CGRect, color: NSColor) {
        guard let ctx = NSGraphicsContext.current?.cgContext, rect.width > 0, rect.height > 0 else { return }
        ctx.saveGState()
        ctx.setBlendMode(.multiply)
        ctx.setFillColor(color.withAlphaComponent(min(color.alphaComponent, 0.9)).cgColor)
        let radius = min(2, rect.width / 2, rect.height / 2)
        ctx.addPath(CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil))
        ctx.fillPath()
        ctx.restoreGState()
    }

    /// A smoothed curve through the recorded points.
    static func highlightPath(_ points: [CGPoint]) -> CGPath {
        let path = CGMutablePath()
        guard let first = points.first else { return path }
        path.move(to: first)
        guard points.count > 2 else {
            path.addLine(to: points.last ?? first)
            return path
        }
        for i in 1..<(points.count - 1) {
            let mid = CGPoint(x: (points[i].x + points[i + 1].x) / 2, y: (points[i].y + points[i + 1].y) / 2)
            path.addQuadCurve(to: mid, control: points[i])
        }
        path.addLine(to: points[points.count - 1])
        return path
    }

    /// Multiplies the marker color into the screenshot, like a real
    /// highlighter: light backgrounds take the tint, dark text stays dark and
    /// readable. One stroke call per mark, so overlapping parts of the same
    /// stroke don't get darker.
    static func drawHighlight(_ points: [CGPoint], width: CGFloat, color: NSColor) {
        guard let ctx = NSGraphicsContext.current?.cgContext, !points.isEmpty else { return }
        ctx.saveGState()
        ctx.setBlendMode(.multiply)
        ctx.setStrokeColor(color.withAlphaComponent(min(color.alphaComponent, 0.9)).cgColor)
        ctx.setLineWidth(width)
        ctx.setLineCap(.round)
        ctx.setLineJoin(.round)
        ctx.addPath(highlightPath(points))
        ctx.strokePath()
        ctx.restoreGState()
    }

    static func drawArrow(from a: CGPoint, to b: CGPoint, lineWidth: CGFloat, color: NSColor) {
        let length = hypot(b.x - a.x, b.y - a.y)
        guard length > 0.5 else { return }
        let ux = (b.x - a.x) / length, uy = (b.y - a.y) / length
        let headLength = min(arrowHeadLength(lineWidth: lineWidth), length)
        let headHalfWidth = headLength * 0.45
        let base = CGPoint(x: b.x - ux * headLength, y: b.y - uy * headLength)

        let path = NSBezierPath()
        path.move(to: a)
        // Stop the shaft inside the head so the round cap doesn't poke out.
        path.line(to: CGPoint(x: base.x + ux * headLength * 0.3, y: base.y + uy * headLength * 0.3))
        path.lineWidth = lineWidth
        path.lineCapStyle = .round
        color.setStroke()

        let head = NSBezierPath()
        head.move(to: b)
        head.line(to: CGPoint(x: base.x - uy * headHalfWidth, y: base.y + ux * headHalfWidth))
        head.line(to: CGPoint(x: base.x + uy * headHalfWidth, y: base.y - ux * headHalfWidth))
        head.close()
        head.lineJoinStyle = .round
        head.lineWidth = max(1, lineWidth * 0.5)
        color.setFill()

        // One transparency layer so the shadow is cast once for shaft + head.
        if let ctx = NSGraphicsContext.current?.cgContext {
            ctx.beginTransparencyLayer(auxiliaryInfo: nil)
            path.stroke()
            head.fill()
            head.stroke()
            ctx.endTransparencyLayer()
        } else {
            path.stroke()
            head.fill()
        }
    }

    /// The area painted over the original pixels when text replaces existing
    /// text: the original region (with a little slack for antialiasing) plus
    /// wherever the new text lands.
    static func replacementCover(for box: Annotation.TextBox) -> CGRect? {
        guard let original = box.replacing else { return nil }
        let pad = textPadding(fontSize: box.fontSize)
        let textRect = textFrame(for: box).insetBy(dx: pad.width, dy: pad.height)
        return original.insetBy(dx: -2, dy: -1.5).union(textRect)
    }

    static func drawReplacementCover(_ box: Annotation.TextBox) {
        guard let cover = replacementCover(for: box) else { return }
        box.backgroundColor.setFill()
        cover.fill()
    }

    static func drawText(_ box: Annotation.TextBox, color: NSColor) {
        let frame = textFrame(for: box)
        let pad = textPadding(fontSize: box.fontSize)

        let textRect = frame.insetBy(dx: pad.width, dy: pad.height)
        let options: NSString.DrawingOptions = [.usesLineFragmentOrigin, .usesFontLeading]

        if box.replacing != nil {
            drawReplacementCover(box)
        } else if box.hasBackground {
            NSGraphicsContext.saveGraphicsState()
            shapeShadow().set()
            let radius = cornerRadius(fontSize: box.fontSize)
            box.backgroundColor.setFill()
            NSBezierPath(roundedRect: frame, xRadius: radius, yRadius: radius).fill()
            NSGraphicsContext.restoreGraphicsState()
        } else {
            // Without a label, a contrasting outline keeps text legible on
            // any background. Stroke first, then fill on top, so only the
            // outer half of the stroke shows.
            var outline = textAttributes(for: box, color: color)
            outline[.strokeColor] = outlineColor(for: color)
            outline[.strokeWidth] = 16 // percent of the font size
            NSAttributedString(string: box.string, attributes: outline).draw(with: textRect, options: options)
        }

        let attributed = NSAttributedString(string: box.string, attributes: textAttributes(for: box, color: color))
        attributed.draw(with: textRect, options: options)
    }

    static func outlineColor(for color: NSColor) -> NSColor {
        color.perceivedBrightness > 0.6
            ? NSColor(white: 0.08, alpha: 0.9)
            : NSColor(white: 1, alpha: 0.95)
    }
}

extension NSColor {
    /// Rough perceived brightness (0…1) used to pick contrasting decorations.
    var perceivedBrightness: CGFloat {
        guard let c = usingColorSpace(.sRGB) else { return 0.5 }
        return 0.299 * c.redComponent + 0.587 * c.greenComponent + 0.114 * c.blueComponent
    }
}
