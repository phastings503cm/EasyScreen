import AppKit
import Combine

/// State for one editor window: the screenshot, its annotations, the current
/// tool / style, and undo history.
final class EditorModel: ObservableObject {
    let image: CGImage
    let scale: CGFloat
    let captureDate: Date
    /// Source pixels + obfuscation cache, shared by the canvas and the exporter.
    let renderContext: AnnotationRenderContext
    /// The file this screenshot lives in (auto-saved or saved from the editor).
    @Published var fileURL: URL?

    /// Canvas size in points (image pixels ÷ scale).
    var canvasSize: CGSize {
        CGSize(width: CGFloat(image.width) / scale, height: CGFloat(image.height) / scale)
    }

    @Published private(set) var annotations: [Annotation] = []
    @Published var selectedID: UUID? {
        didSet { if selectedID != oldValue { syncStyleFromSelection() } }
    }
    @Published var tool: EditorTool = .rectangle {
        didSet {
            guard tool != oldValue else { return }
            if tool != .select { selectedID = nil }
            if tool == .editText { ensureTextRecognition() }
        }
    }

    // Style: changing any of these also restyles the selected annotation.
    @Published var color: NSColor { didSet { styleChanged(.color) } }
    @Published var lineWidth: CGFloat { didSet { styleChanged(.lineWidth) } }
    @Published var fontSize: CGFloat { didSet { styleChanged(.fontSize) } }
    @Published var textBackground: Bool { didSet { styleChanged(.textBackground) } }
    @Published var textBackgroundColor: NSColor {
        didSet { styleChanged(.textBackgroundColor) }
    }
    @Published var textBold: Bool { didSet { styleChanged(.textBold) } }
    @Published var textItalic: Bool { didSet { styleChanged(.textItalic) } }
    /// Font family for text and number badges (see `AnnotationFont`).
    @Published var fontName: String { didSet { styleChanged(.fontName) } }
    /// Diameter of new number badges.
    @Published var stepSize: CGFloat { didSet { styleChanged(.stepSize) } }
    @Published var highlighterMode: HighlighterMode {
        didSet { preferences.editorHighlighterMode = highlighterMode }
    }
    /// Set from the style bar to make the next badge use this number instead
    /// of continuing from the highest one.
    @Published var stepNumberOverride: Int?
    @Published var highlighterColor: NSColor { didSet { styleChanged(.highlighterColor) } }
    @Published var highlighterWidth: CGFloat { didSet { styleChanged(.highlighterWidth) } }
    @Published var obfuscationStyle: ObfuscationStyle { didSet { styleChanged(.obfuscationStyle) } }
    @Published var obfuscationStrength: CGFloat { didSet { styleChanged(.obfuscationStrength) } }

    /// Text found in the screenshot (for the Edit Text tool), computed on demand.
    @Published private(set) var recognizedLines: [RecognizedLine] = []
    @Published private(set) var textRecognitionState: TextRecognitionState = .idle

    @Published private(set) var canUndo = false
    @Published private(set) var canRedo = false

    /// Incremented on every edit; compared against `exportedChangeCount` to
    /// know whether the latest annotations were copied or saved somewhere.
    @Published private(set) var changeCount = 0
    var exportedChangeCount = 0
    var hasUnexportedChanges: Bool { !annotations.isEmpty && changeCount != exportedChangeCount }

    private var undoStack: [[Annotation]] = []
    private var redoStack: [[Annotation]] = []
    private var isSyncingStyle = false
    private var coalesceKey: String?
    private var coalesceDate = Date.distantPast
    private let preferences: Preferences

    init(capture: CapturedImage, annotations: [Annotation] = [], preferences: Preferences = .shared) {
        self.image = capture.image
        self.scale = capture.scale
        self.captureDate = capture.date
        self.renderContext = AnnotationRenderContext(image: capture.image, scale: capture.scale)
        self.preferences = preferences
        self.color = preferences.editorColor
        self.lineWidth = CGFloat(preferences.editorLineWidth)
        self.fontSize = CGFloat(preferences.editorFontSize)
        self.textBackground = preferences.editorTextBackground
        self.textBackgroundColor = preferences.editorTextBackgroundColor
        self.textBold = preferences.editorTextBold
        self.textItalic = preferences.editorTextItalic
        self.fontName = preferences.editorFontName
        self.stepSize = CGFloat(preferences.editorStepSize)
        self.highlighterMode = preferences.editorHighlighterMode
        self.highlighterColor = preferences.editorHighlighterColor
        self.highlighterWidth = CGFloat(preferences.editorHighlighterWidth)
        self.annotations = annotations
        self.obfuscationStyle = preferences.editorObfuscationStyle
        self.obfuscationStrength = CGFloat(preferences.editorObfuscationStrength)
    }

    var selected: Annotation? {
        guard let selectedID else { return nil }
        return annotations.first { $0.id == selectedID }
    }

    /// Which style controls are relevant right now.
    var showsTextControls: Bool {
        if let selected { return selected.isText }
        return tool == .text
    }

    /// The color swatches and width slider edit the highlighter's own style
    /// while it's in use, so it stays yellow even if boxes are red.
    var editsHighlighterStyle: Bool {
        if let selected { return selected.isHighlight }
        return tool == .highlighter
    }

    /// Number badge controls: a badge is selected, or the Number tool is active.
    var showsStepControls: Bool {
        if let selected { return selected.stepMarker != nil }
        return tool == .step
    }

    /// The Pen / Box switch is shown while the highlighter is the tool (also
    /// right after drawing a box, which stays selected for adjusting).
    var showsHighlighterModePicker: Bool {
        tool == .highlighter && (selected == nil || selected?.isHighlight == true)
    }

    /// Line thickness / marker width applies to shapes and pen strokes, not
    /// to highlight boxes.
    var showsLineWidthControl: Bool {
        if let selected {
            switch selected.kind {
            case .rectangle, .ellipse, .arrow, .highlight: return true
            default: return false
            }
        }
        switch tool {
        case .select, .rectangle, .ellipse, .arrow: return true
        case .highlighter: return highlighterMode == .pen
        default: return false
        }
    }

    /// Heading of the style bar: what the controls are editing right now.
    var styleBarTitle: String {
        if let selected { return "Selected \(selected.kindName)" }
        switch tool {
        case .select: return "Select"
        case .rectangle: return "New rectangle"
        case .ellipse: return "New circle"
        case .arrow: return "New arrow"
        case .highlighter: return highlighterMode == .box ? "New highlight box" : "New highlight"
        case .text: return "New text"
        case .step: return "New number"
        case .obfuscate: return "New obfuscation"
        case .editText: return "Edit text"
        }
    }

    var activeColor: NSColor {
        get { editsHighlighterStyle ? highlighterColor : color }
        set { if editsHighlighterStyle { highlighterColor = newValue } else { color = newValue } }
    }

    var activeLineWidth: CGFloat {
        get { editsHighlighterStyle ? highlighterWidth : lineWidth }
        set { if editsHighlighterStyle { highlighterWidth = newValue } else { lineWidth = newValue } }
    }

    var activeLineWidthRange: ClosedRange<Double> {
        editsHighlighterStyle ? 6...48 : 1...24
    }

    var showsObfuscationControls: Bool {
        if let selected { if case .obfuscate = selected.kind { return true } else { return false } }
        return tool == .obfuscate
    }

    /// Edit Text is active and nothing is selected: show help instead of style controls.
    var showsTextEditHint: Bool {
        selected == nil && tool == .editText
    }

    /// The selection replaces text that was in the screenshot.
    var selectionReplacesText: Bool {
        selected?.textBox?.replacing != nil
    }

    // MARK: Text recognition

    func ensureTextRecognition() {
        guard textRecognitionState == .idle else { return }
        textRecognitionState = .running
        let image = self.image, size = canvasSize
        DispatchQueue.global(qos: .userInitiated).async { [weak self] in
            let lines = TextRecognizer.recognize(in: image, canvasSize: size)
            DispatchQueue.main.async {
                guard let self else { return }
                self.recognizedLines = lines
                self.textRecognitionState = .done
            }
        }
    }

    // MARK: Mutation

    /// Records the given state as an undo step (call with the state *before*
    /// a change once the change is known to be real).
    func pushUndo(_ previous: [Annotation]) {
        guard previous != annotations else { return }
        undoStack.append(previous)
        if undoStack.count > 200 { undoStack.removeFirst() }
        redoStack.removeAll()
        coalesceKey = nil
        changeCount += 1
        updateUndoFlags()
    }

    /// Changes annotations without recording undo (used during drags; the
    /// caller records one undo step when the gesture ends).
    func setAnnotationsWithoutUndo(_ new: [Annotation]) {
        annotations = new
    }

    func add(_ annotation: Annotation, recordUndo: Bool = true) {
        let before = annotations
        annotations.append(annotation)
        if recordUndo { pushUndo(before) }
    }

    func update(_ id: UUID, recordUndo: Bool = false, _ mutate: (inout Annotation) -> Void) {
        guard let index = annotations.firstIndex(where: { $0.id == id }) else { return }
        let before = annotations
        var copy = annotations[index]
        mutate(&copy)
        guard copy != annotations[index] else { return }
        annotations[index] = copy
        if recordUndo { pushUndo(before) }
    }

    func remove(_ id: UUID, recordUndo: Bool = true) {
        let before = annotations
        annotations.removeAll { $0.id == id }
        if selectedID == id { selectedID = nil }
        if recordUndo { pushUndo(before) }
    }

    func deleteSelected() {
        guard let selectedID else { return }
        remove(selectedID)
    }

    func bringToFront(_ id: UUID) {
        guard let index = annotations.firstIndex(where: { $0.id == id }), index != annotations.count - 1 else { return }
        var copy = annotations
        let item = copy.remove(at: index)
        copy.append(item)
        annotations = copy
    }

    func undo() {
        guard let previous = undoStack.popLast() else { return }
        redoStack.append(annotations)
        annotations = previous
        afterHistoryJump()
    }

    func redo() {
        guard let next = redoStack.popLast() else { return }
        undoStack.append(annotations)
        annotations = next
        afterHistoryJump()
    }

    private func afterHistoryJump() {
        if let selectedID, !annotations.contains(where: { $0.id == selectedID }) {
            self.selectedID = nil
        }
        coalesceKey = nil
        changeCount += 1
        updateUndoFlags()
    }

    private func updateUndoFlags() {
        canUndo = !undoStack.isEmpty
        canRedo = !redoStack.isEmpty
    }

    // MARK: Style

    private enum StyleProperty: String {
        case color, lineWidth, fontSize, textBackground, textBackgroundColor, textBold, textItalic, fontName
        case highlighterColor, highlighterWidth
        case obfuscationStyle, obfuscationStrength
        case stepSize
    }

    private func styleChanged(_ property: StyleProperty) {
        guard !isSyncingStyle else { return }
        persistStyle()
        guard let selected else { return }

        var updated = selected
        switch property {
        case .color:
            switch selected.kind {
            case .obfuscate, .highlight, .highlightRect: return
            default: updated.color = color
            }
        case .lineWidth:
            switch selected.kind {
            case .rectangle, .ellipse, .arrow: updated.lineWidth = lineWidth
            default: return
            }
        case .highlighterColor:
            guard selected.isHighlight else { return }
            updated.color = highlighterColor
        case .highlighterWidth:
            guard selected.isPenHighlight else { return }
            updated.lineWidth = highlighterWidth
        case .stepSize:
            guard var marker = selected.stepMarker else { return }
            marker.size = stepSize
            updated.kind = .step(marker)
        case .fontName where selected.stepMarker != nil:
            guard var marker = selected.stepMarker else { return }
            marker.fontName = fontName
            updated.kind = .step(marker)
        case .fontSize, .textBackground, .textBackgroundColor, .textBold, .textItalic, .fontName:
            guard var box = selected.textBox else { return }
            box.fontSize = fontSize
            box.isBold = textBold
            box.isItalic = textItalic
            box.fontName = fontName
            box.backgroundColor = textBackgroundColor
            // Replacement text always keeps its cover; only labels toggle.
            if box.replacing == nil { box.hasBackground = textBackground }
            updated.kind = .text(box)
        case .obfuscationStyle, .obfuscationStrength:
            guard case .obfuscate(var o) = selected.kind else { return }
            o.style = obfuscationStyle
            o.strength = obfuscationStrength
            updated.kind = .obfuscate(o)
        }
        replaceSelected(with: updated, coalescing: property.rawValue)
    }

    /// Swaps in a restyled copy of the selected annotation. Repeated changes
    /// of the same property (slider drags) fold into one undo step.
    private func replaceSelected(with updated: Annotation, coalescing property: String) {
        guard let selected, updated != selected, let index = annotations.firstIndex(where: { $0.id == selected.id })
        else { return }
        let before = annotations
        annotations[index] = updated
        let now = Date()
        let key = "\(property)-\(selected.id)"
        let coalescing = coalesceKey == key && now.timeIntervalSince(coalesceDate) < 1.5
        if !coalescing {
            pushUndo(before)
            coalesceKey = key
        } else {
            changeCount += 1
        }
        coalesceDate = now
    }

    private func persistStyle() {
        preferences.editorColor = color
        preferences.editorLineWidth = Double(lineWidth)
        preferences.editorFontSize = Double(fontSize)
        preferences.editorTextBackground = textBackground
        preferences.editorTextBackgroundColor = textBackgroundColor
        preferences.editorTextBold = textBold
        preferences.editorTextItalic = textItalic
        preferences.editorFontName = fontName
        preferences.editorStepSize = Double(stepSize)
        preferences.editorHighlighterColor = highlighterColor
        preferences.editorHighlighterWidth = Double(highlighterWidth)
        preferences.editorObfuscationStyle = obfuscationStyle
        preferences.editorObfuscationStrength = Double(obfuscationStrength)
    }

    /// Re-reads the selection's style after it changed on the canvas (for
    /// example a text box resized by its handles).
    func refreshStyleFromSelection() {
        syncStyleFromSelection()
    }

    /// Mirrors the selected annotation's style in the toolbar.
    private func syncStyleFromSelection() {
        guard let selected else { return }
        isSyncingStyle = true
        defer { isSyncingStyle = false }
        if let box = selected.textBox {
            color = selected.color
            fontSize = box.fontSize
            textBold = box.isBold
            textItalic = box.isItalic
            fontName = box.fontName
            if box.replacing == nil { textBackground = box.hasBackground }
            textBackgroundColor = box.backgroundColor
        } else if let marker = selected.stepMarker {
            color = selected.color
            stepSize = marker.size
            fontName = marker.fontName
        } else if selected.isHighlight {
            highlighterColor = selected.color
            if selected.isPenHighlight { highlighterWidth = selected.lineWidth }
        } else if case .obfuscate(let o) = selected.kind {
            obfuscationStyle = o.style
            obfuscationStrength = o.strength
        } else {
            color = selected.color
            lineWidth = selected.lineWidth
        }
    }

    /// Builds a new annotation using the current style.
    func makeAnnotation(_ kind: Annotation.Kind) -> Annotation {
        Annotation(kind: kind, color: color, lineWidth: lineWidth)
    }

    func makeHighlight(at point: CGPoint) -> Annotation {
        Annotation(kind: .highlight([point]), color: highlighterColor, lineWidth: highlighterWidth)
    }

    func makeObfuscation(at origin: CGPoint) -> Annotation {
        Annotation(kind: .obfuscate(Obfuscation(rect: CGRect(origin: origin, size: .zero), style: obfuscationStyle,
                                                strength: obfuscationStrength)),
                   color: color, lineWidth: 0)
    }

    func makeHighlightRect(at origin: CGPoint) -> Annotation {
        Annotation(kind: .highlightRect(CGRect(origin: origin, size: .zero)), color: highlighterColor, lineWidth: 0)
    }

    func makeTextBox(at origin: CGPoint) -> Annotation.TextBox {
        Annotation.TextBox(origin: origin, string: "", fontSize: fontSize, hasBackground: textBackground,
                           backgroundColor: textBackgroundColor, isBold: textBold, isItalic: textItalic,
                           fontName: fontName)
    }

    // MARK: Number badges

    private var highestStepNumber: Int {
        annotations.compactMap { $0.stepMarker?.number }.max() ?? 0
    }

    /// The number the next click with the Number tool places.
    var nextStepNumber: Int {
        stepNumberOverride ?? highestStepNumber + 1
    }

    /// A badge with the next number; numbering then continues from there.
    func makeStep(at center: CGPoint) -> Annotation {
        let marker = StepMarker(center: center, number: nextStepNumber, size: stepSize, fontName: fontName)
        stepNumberOverride = nil
        return Annotation(kind: .step(marker), color: color, lineWidth: 0)
    }

    func setNextStepNumber(_ number: Int) {
        let clamped = max(1, min(number, 999))
        stepNumberOverride = clamped == highestStepNumber + 1 ? nil : clamped
    }

    /// Changes the selected badge's number (one undo step per burst of clicks).
    func setSelectedStepNumber(_ number: Int) {
        guard let selected, var marker = selected.stepMarker else { return }
        marker.number = max(1, min(number, 999))
        var updated = selected
        updated.kind = .step(marker)
        replaceSelected(with: updated, coalescing: "stepNumber")
    }

    var stepCount: Int {
        annotations.filter { $0.stepMarker != nil }.count
    }

    /// Numbers every badge 1…n in the order they were placed.
    func renumberSteps() {
        let before = annotations
        var number = 0
        annotations = annotations.map { annotation in
            guard var marker = annotation.stepMarker else { return annotation }
            number += 1
            marker.number = number
            var copy = annotation
            copy.kind = .step(marker)
            return copy
        }
        stepNumberOverride = nil
        pushUndo(before)
    }

    // MARK: Rendering

    /// Flattens the screenshot and annotations into a full-resolution image.
    func renderImage() -> CGImage? {
        guard !annotations.isEmpty else { return image }
        let width = image.width, height = image.height
        let bitmapInfo = CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue
        let preferredSpace = image.colorSpace.flatMap { $0.model == .rgb ? $0 : nil }
        let srgb = CGColorSpace(name: CGColorSpace.sRGB)!
        guard let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: preferredSpace ?? srgb, bitmapInfo: bitmapInfo)
            ?? CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                         space: srgb, bitmapInfo: bitmapInfo)
        else { return nil }

        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))

        // Switch to flipped, point-based coordinates to match the canvas.
        ctx.translateBy(x: 0, y: CGFloat(height))
        ctx.scaleBy(x: scale, y: -scale)
        let nsContext = NSGraphicsContext(cgContext: ctx, flipped: true)
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = nsContext
        for annotation in annotations {
            AnnotationRenderer.draw(annotation, context: renderContext)
        }
        NSGraphicsContext.restoreGraphicsState()
        return ctx.makeImage()
    }
}
