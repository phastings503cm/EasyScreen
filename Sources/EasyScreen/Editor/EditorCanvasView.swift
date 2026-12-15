import AppKit
import Carbon.HIToolbox
import Combine

/// The drawing surface: shows the screenshot and lets the user draw, select,
/// move, resize and type annotations. Coordinates are image points with a
/// top-left origin; the enclosing scroll view handles zoom.
final class EditorCanvasView: NSView, NSTextViewDelegate, NSMenuItemValidation {
    let model: EditorModel
    private let baseImage: NSImage
    private var cancellables = Set<AnyCancellable>()

    private enum Handle: Equatable {
        case corner(Int) // 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right
        case arrowStart
        case arrowEnd
    }

    private enum Gesture {
        case none
        case creating(id: UUID, start: CGPoint)
        case moving(id: UUID, last: CGPoint, editOnClick: Bool)
        case resizing(id: UUID, handle: Handle, original: Annotation)
        case pickingWords
        case highlighting(id: UUID)
    }

    /// A word found by text recognition: (line index, word index).
    private struct WordRef: Equatable {
        var line: Int
        var word: Int
    }

    private var gesture: Gesture = .none
    private var hoverWord: WordRef?
    private var pickStart: WordRef?
    private var pickCurrent: WordRef?
    private var gestureStartAnnotations: [Annotation] = []

    // Inline text editing.
    private var textView: NSTextView?
    private var editingID: UUID?
    private var editStartAnnotations: [Annotation] = []
    private var appliedTextStyle: String?
    private var textUndoManager = UndoManager()
    /// The click that ended text editing shouldn't also start a new shape.
    private var swallowedMouseDownTimestamp: TimeInterval?

    var isEditingText: Bool { editingID != nil }

    init(model: EditorModel) {
        self.model = model
        self.baseImage = NSImage(cgImage: model.image, size: model.canvasSize)
        super.init(frame: CGRect(origin: .zero, size: model.canvasSize))

        model.objectWillChange
            .receive(on: RunLoop.main)
            .sink { [weak self] _ in
                guard let self else { return }
                self.needsDisplay = true
                self.syncTextViewWithModel()
            }
            .store(in: &cancellables)
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private var magnification: CGFloat {
        max(enclosingScrollView?.magnification ?? 1, 0.01)
    }

    override func resetCursorRects() {
        let cursor: NSCursor
        switch model.tool {
        case .text, .editText: cursor = .iBeam
        case .select: cursor = .arrow
        default: cursor = .crosshair
        }
        addCursorRect(visibleRect, cursor: cursor)
    }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        window?.acceptsMouseMovedEvents = true
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        addTrackingArea(NSTrackingArea(rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeInKeyWindow, .inVisibleRect],
                                       owner: self, userInfo: nil))
    }

    override func mouseMoved(with event: NSEvent) {
        let ref = model.tool == .editText && !isEditingText ? word(at: point(for: event)) : nil
        if ref != hoverWord {
            hoverWord = ref
            needsDisplay = true
        }
    }

    override func mouseExited(with event: NSEvent) {
        if hoverWord != nil {
            hoverWord = nil
            needsDisplay = true
        }
    }

    private func word(at p: CGPoint) -> WordRef? {
        let slop = 2 / magnification
        for (lineIndex, line) in model.recognizedLines.enumerated() {
            guard line.rect.insetBy(dx: -slop - 2, dy: -slop - 2).contains(p) else { continue }
            for (wordIndex, word) in line.words.enumerated() where word.rect.insetBy(dx: -slop, dy: -slop).contains(p) {
                return WordRef(line: lineIndex, word: wordIndex)
            }
        }
        return nil
    }

    // MARK: Drawing

    override func draw(_ dirtyRect: NSRect) {
        NSGraphicsContext.current?.imageInterpolation = magnification >= 2 ? .none : .high
        baseImage.draw(in: bounds, from: .zero, operation: .copy, fraction: 1, respectFlipped: true, hints: nil)

        for annotation in model.annotations {
            if annotation.id == editingID {
                // The live text view draws the text; the cover under it still belongs to the canvas.
                if let box = annotation.textBox, box.replacing != nil { AnnotationRenderer.drawReplacementCover(box) }
                continue
            }
            AnnotationRenderer.draw(annotation, context: model.renderContext)
        }

        if model.tool == .editText, !isEditingText { drawRecognizedText() }

        if let editingID, let textView, model.annotations.contains(where: { $0.id == editingID }) {
            drawDashedOutline(textView.frame.insetBy(dx: -2 / magnification, dy: -2 / magnification))
        } else if let selected = model.selected {
            drawSelectionDecorations(for: selected)
        }
    }

    /// Outlines the words the Edit Text tool can pick (never part of the exported image).
    private func drawRecognizedText() {
        let unit = 1 / magnification
        let accent = NSColor.controlAccentColor

        accent.withAlphaComponent(0.4).setStroke()
        for line in model.recognizedLines {
            for word in line.words {
                let path = NSBezierPath(roundedRect: word.rect.insetBy(dx: -1, dy: -1), xRadius: 2, yRadius: 2)
                path.lineWidth = unit
                path.stroke()
            }
        }

        func highlight(_ rect: CGRect, fill: CGFloat) {
            let path = NSBezierPath(roundedRect: rect.insetBy(dx: -1.5, dy: -1.5), xRadius: 2, yRadius: 2)
            accent.withAlphaComponent(fill).setFill()
            path.fill()
            path.lineWidth = 1.5 * unit
            accent.setStroke()
            path.stroke()
        }
        if let start = pickStart, let current = pickCurrent, model.recognizedLines.indices.contains(start.line) {
            highlight(model.recognizedLines[start.line].rect(from: start.word, to: current.word), fill: 0.25)
        } else if let hover = hoverWord, model.recognizedLines.indices.contains(hover.line),
                  model.recognizedLines[hover.line].words.indices.contains(hover.word) {
            highlight(model.recognizedLines[hover.line].words[hover.word].rect, fill: 0.18)
        }
    }

    private func drawDashedOutline(_ rect: CGRect) {
        let unit = 1 / magnification
        let path = NSBezierPath(rect: rect)
        path.lineWidth = unit
        NSColor.white.withAlphaComponent(0.9).setStroke()
        path.stroke()
        path.setLineDash([4 * unit, 3 * unit], count: 2, phase: 0)
        NSColor.controlAccentColor.setStroke()
        path.stroke()
    }

    private func drawSelectionDecorations(for annotation: Annotation) {
        switch annotation.kind {
        case .text, .ellipse, .obfuscate, .highlight, .highlightRect, .step:
            drawDashedOutline(annotation.bounds)
        default:
            break
        }
        let size = 9 / magnification
        for (_, point) in handles(for: annotation) {
            let rect = CGRect(x: point.x - size / 2, y: point.y - size / 2, width: size, height: size)
            let path = NSBezierPath(ovalIn: rect)
            path.lineWidth = 1.5 / magnification
            NSColor.white.setFill()
            path.fill()
            NSColor.controlAccentColor.setStroke()
            path.stroke()
        }
    }

    private func handles(for annotation: Annotation) -> [(Handle, CGPoint)] {
        switch annotation.kind {
        case .rectangle(let raw), .ellipse(let raw):
            return Self.cornerHandles(raw)
        case .obfuscate(let o):
            return Self.cornerHandles(o.rect)
        case .highlightRect(let r):
            return Self.cornerHandles(r)
        case .arrow(let a, let b):
            return [(.arrowStart, a), (.arrowEnd, b)]
        case .text(let box):
            // Dragging a corner scales the text.
            return Self.cornerHandles(AnnotationRenderer.textFrame(for: box))
        case .step(let marker):
            return Self.cornerHandles(AnnotationRenderer.stepFrame(for: marker))
        case .highlight:
            return []
        }
    }

    private static func cornerHandles(_ raw: CGRect) -> [(Handle, CGPoint)] {
        let r = raw.standardized
        return [(.corner(0), CGPoint(x: r.minX, y: r.minY)), (.corner(1), CGPoint(x: r.maxX, y: r.minY)),
                (.corner(2), CGPoint(x: r.minX, y: r.maxY)), (.corner(3), CGPoint(x: r.maxX, y: r.maxY))]
    }

    private func handleHit(_ p: CGPoint) -> (Annotation, Handle)? {
        guard let selected = model.selected else { return nil }
        let reach = 8 / magnification
        for (handle, point) in handles(for: selected) where hypot(p.x - point.x, p.y - point.y) <= reach {
            return (selected, handle)
        }
        return nil
    }

    private func topmostHit(_ p: CGPoint, includeInterior: Bool) -> Annotation? {
        let tolerance = 5 / magnification
        return model.annotations.reversed().first { $0.hitTest(p, tolerance: tolerance, includeInterior: includeInterior) }
    }

    // MARK: Mouse

    private func point(for event: NSEvent) -> CGPoint {
        convert(event.locationInWindow, from: nil)
    }

    override func mouseDown(with event: NSEvent) {
        if isEditingText {
            // Clicking outside the text box finishes editing.
            commitTextEditing()
            window?.makeFirstResponder(self)
            return
        }
        if let swallowed = swallowedMouseDownTimestamp, swallowed == event.timestamp {
            swallowedMouseDownTimestamp = nil
            return
        }
        window?.makeFirstResponder(self)

        let p = point(for: event)
        gestureStartAnnotations = model.annotations
        gesture = .none

        if let (annotation, handle) = handleHit(p) {
            gesture = .resizing(id: annotation.id, handle: handle, original: annotation)
            return
        }

        let hit = topmostHit(p, includeInterior: model.tool == .select || model.tool == .obfuscate)

        if event.clickCount >= 2, let hit, hit.isText {
            model.selectedID = hit.id
            beginEditing(hit.id)
            return
        }

        switch model.tool {
        case .select:
            if let hit {
                model.selectedID = hit.id
                gesture = .moving(id: hit.id, last: p, editOnClick: false)
            } else {
                model.selectedID = nil
            }

        case .text:
            if let hit {
                model.selectedID = hit.id
                gesture = .moving(id: hit.id, last: p, editOnClick: hit.isText)
            } else {
                beginNewText(at: p)
            }

        case .highlighter where model.highlighterMode == .box:
            if let hit {
                model.selectedID = hit.id
                gesture = .moving(id: hit.id, last: p, editOnClick: false)
            } else {
                let annotation = model.makeHighlightRect(at: p)
                model.add(annotation, recordUndo: false)
                model.selectedID = annotation.id
                gesture = .creating(id: annotation.id, start: p)
            }

        case .highlighter:
            // Like a real pen: always starts a new stroke (use Select to move one).
            let annotation = model.makeHighlight(at: p)
            model.add(annotation, recordUndo: false)
            model.selectedID = nil
            gesture = .highlighting(id: annotation.id)

        case .step:
            // Only badges block a click here, so numbers can go anywhere
            // (inside boxes, on top of text, …). Each click adds the next number.
            let tolerance = 3 / magnification
            if let badge = model.annotations.reversed().first(where: {
                $0.stepMarker != nil && $0.hitTest(p, tolerance: tolerance, includeInterior: true)
            }) {
                model.selectedID = badge.id
                gesture = .moving(id: badge.id, last: p, editOnClick: false)
            } else {
                let annotation = model.makeStep(at: p)
                model.add(annotation, recordUndo: false)
                model.selectedID = annotation.id
                gesture = .creating(id: annotation.id, start: p)
            }

        case .editText:
            if let hit {
                model.selectedID = hit.id
                gesture = .moving(id: hit.id, last: p, editOnClick: hit.isText)
            } else if let ref = word(at: p) {
                model.selectedID = nil
                pickStart = ref
                pickCurrent = ref
                gesture = .pickingWords
                needsDisplay = true
            } else {
                model.selectedID = nil
            }

        case .rectangle, .ellipse, .arrow, .obfuscate:
            if let hit {
                model.selectedID = hit.id
                gesture = .moving(id: hit.id, last: p, editOnClick: false)
            } else {
                let annotation: Annotation
                switch model.tool {
                case .rectangle: annotation = model.makeAnnotation(.rectangle(CGRect(origin: p, size: .zero)))
                case .ellipse: annotation = model.makeAnnotation(.ellipse(CGRect(origin: p, size: .zero)))
                case .obfuscate: annotation = model.makeObfuscation(at: p)
                default: annotation = model.makeAnnotation(.arrow(from: p, to: p))
                }
                model.add(annotation, recordUndo: false)
                model.selectedID = annotation.id
                gesture = .creating(id: annotation.id, start: p)
            }
        }
    }

    override func mouseDragged(with event: NSEvent) {
        let p = point(for: event)
        let shift = event.modifierFlags.contains(.shift)
        autoscroll(with: event)

        switch gesture {
        case .none:
            break

        case .highlighting(let id):
            model.update(id) { annotation in
                guard case .highlight(var points) = annotation.kind, let first = points.first else { return }
                if shift {
                    // Shift: straight stroke, snapped to 45°.
                    points = [first, Geometry.snap45(from: first, to: p)]
                } else if let last = points.last, hypot(p.x - last.x, p.y - last.y) >= 1.5 / magnification {
                    points.append(p)
                } else {
                    return
                }
                annotation.kind = .highlight(points)
            }

        case .pickingWords:
            if let ref = word(at: p), ref.line == pickStart?.line, ref != pickCurrent {
                pickCurrent = ref
                needsDisplay = true
            }

        case .creating(let id, let start):
            model.update(id) { annotation in
                switch annotation.kind {
                case .obfuscate(var o):
                    o.rect = Geometry.rect(from: start, to: p, square: shift)
                    annotation.kind = .obfuscate(o)
                case .rectangle: annotation.kind = .rectangle(Geometry.rect(from: start, to: p, square: shift))
                case .ellipse: annotation.kind = .ellipse(Geometry.rect(from: start, to: p, square: shift))
                case .arrow: annotation.kind = .arrow(from: start, to: shift ? Geometry.snap45(from: start, to: p) : p)
                case .highlightRect: annotation.kind = .highlightRect(Geometry.rect(from: start, to: p, square: shift))
                case .step(var marker):
                    // Drag after clicking to position the new badge.
                    marker.center = p
                    annotation.kind = .step(marker)
                case .text, .highlight: break
                }
            }

        case .moving(let id, let last, let editOnClick):
            model.update(id) { $0 = $0.offsetBy(dx: p.x - last.x, dy: p.y - last.y) }
            gesture = .moving(id: id, last: p, editOnClick: editOnClick)

        case .resizing(let id, let handle, let original):
            model.update(id) { annotation in
                switch (original.kind, handle) {
                case (.obfuscate(var o), .corner(let index)):
                    o.rect = Self.resized(o.rect, corner: index, to: p, square: shift)
                    annotation.kind = .obfuscate(o)
                case (.rectangle(let raw), .corner(let index)), (.ellipse(let raw), .corner(let index)):
                    let rect = Self.resized(raw, corner: index, to: p, square: shift)
                    if case .rectangle = original.kind {
                        annotation.kind = .rectangle(rect)
                    } else {
                        annotation.kind = .ellipse(rect)
                    }
                case (.highlightRect(let raw), .corner(let index)):
                    annotation.kind = .highlightRect(Self.resized(raw, corner: index, to: p, square: shift))
                case (.step(var marker), .corner):
                    // Corners resize the badge around its centre.
                    let half = max(abs(p.x - marker.center.x), abs(p.y - marker.center.y))
                    marker.size = min(max((half * 2).rounded(), StepMarker.sizeRange.lowerBound), StepMarker.sizeRange.upperBound)
                    annotation.kind = .step(marker)
                case (.text(var box), .corner(let index)):
                    box = Self.scaled(box, corner: index, to: p)
                    annotation.kind = .text(box)
                case (.arrow(_, let b), .arrowStart):
                    annotation.kind = .arrow(from: shift ? Geometry.snap45(from: b, to: p) : p, to: b)
                case (.arrow(let a, _), .arrowEnd):
                    annotation.kind = .arrow(from: a, to: shift ? Geometry.snap45(from: a, to: p) : p)
                default:
                    break
                }
            }
        }
    }

    /// `box` with its font scaled so the dragged corner follows `p`; the
    /// opposite corner of the text frame stays put.
    private static func scaled(_ box: Annotation.TextBox, corner index: Int, to p: CGPoint) -> Annotation.TextBox {
        let frame = AnnotationRenderer.textFrame(for: box)
        let corners = [CGPoint(x: frame.minX, y: frame.minY), CGPoint(x: frame.maxX, y: frame.minY),
                       CGPoint(x: frame.minX, y: frame.maxY), CGPoint(x: frame.maxX, y: frame.maxY)]
        let anchor = corners[3 - index], dragged = corners[index]
        // Project the pointer onto the frame's diagonal to get a uniform scale.
        let dx = dragged.x - anchor.x, dy = dragged.y - anchor.y
        let lengthSquared = max(dx * dx + dy * dy, 1)
        let factor = ((p.x - anchor.x) * dx + (p.y - anchor.y) * dy) / lengthSquared
        var scaled = box
        scaled.fontSize = min(max((box.fontSize * factor).rounded(), 6), 200)
        let size = AnnotationRenderer.textFrame(for: scaled).size
        scaled.origin = CGPoint(x: index % 2 == 1 ? anchor.x : anchor.x - size.width,
                                y: index >= 2 ? anchor.y : anchor.y - size.height)
        return scaled
    }

    /// `raw` with the given corner dragged to `p` (the opposite corner stays put).
    private static func resized(_ raw: CGRect, corner index: Int, to p: CGPoint, square: Bool) -> CGRect {
        let r = raw.standardized
        let corners = [CGPoint(x: r.minX, y: r.minY), CGPoint(x: r.maxX, y: r.minY),
                       CGPoint(x: r.minX, y: r.maxY), CGPoint(x: r.maxX, y: r.maxY)]
        return Geometry.rect(from: corners[3 - index], to: p, square: square)
    }

    override func mouseUp(with event: NSEvent) {
        defer {
            gesture = .none
            window?.invalidateCursorRects(for: self)
        }
        switch gesture {
        case .none:
            break

        case .pickingWords:
            finishPickingWords()

        case .highlighting(let id):
            if let annotation = model.annotations.first(where: { $0.id == id }), isDegenerate(annotation) {
                model.remove(id, recordUndo: false)
            } else {
                model.pushUndo(gestureStartAnnotations)
            }

        case .creating(let id, _):
            if let annotation = model.annotations.first(where: { $0.id == id }), isDegenerate(annotation) {
                model.remove(id, recordUndo: false)
            } else {
                model.pushUndo(gestureStartAnnotations)
            }

        case .moving(let id, _, let editOnClick):
            if model.annotations != gestureStartAnnotations {
                model.pushUndo(gestureStartAnnotations)
            } else if editOnClick {
                beginEditing(id)
            }

        case .resizing:
            model.pushUndo(gestureStartAnnotations)
            // Text and badge sizes changed on the canvas; mirror them in the style bar.
            model.refreshStyleFromSelection()
        }
    }

    private func isDegenerate(_ annotation: Annotation) -> Bool {
        switch annotation.kind {
        case .rectangle(let r), .ellipse(let r):
            return r.width < 3 && r.height < 3
        case .arrow(let a, let b):
            return hypot(b.x - a.x, b.y - a.y) < 4
        case .text(let box):
            return box.string.isEmpty
        case .obfuscate(let o):
            return o.rect.width < 4 || o.rect.height < 4
        case .highlight(let points):
            guard let first = points.first else { return true }
            return points.allSatisfy { hypot($0.x - first.x, $0.y - first.y) < 2 }
        case .highlightRect(let r):
            return r.width < 3 || r.height < 3
        case .step:
            return false
        }
    }

    /// Turns the picked words into an editable replacement and starts typing.
    private func finishPickingWords() {
        defer {
            pickStart = nil
            pickCurrent = nil
            needsDisplay = true
        }
        guard let start = pickStart, let end = pickCurrent, model.recognizedLines.indices.contains(start.line) else { return }
        let line = model.recognizedLines[start.line]
        let annotation = TextEditFactory.makeTextEdit(string: line.text(from: start.word, to: end.word),
                                                      rect: line.rect(from: start.word, to: end.word),
                                                      image: model.image, scale: model.scale)
        editStartAnnotations = model.annotations
        model.add(annotation, recordUndo: false)
        model.selectedID = annotation.id
        startTextView(for: annotation.id, selectAll: true)
    }

    // MARK: Keyboard

    override func keyDown(with event: NSEvent) {
        let modifiers = event.modifierFlags.intersection([.command, .control, .option])
        if modifiers.isEmpty, let char = event.charactersIgnoringModifiers?.lowercased().first,
           let tool = EditorTool.allCases.first(where: { $0.shortcut == char }) {
            if tool == .highlighter, model.tool == .highlighter {
                // H again switches between the pen and the box.
                model.highlighterMode = model.highlighterMode == .pen ? .box : .pen
            }
            model.tool = tool
            window?.invalidateCursorRects(for: self)
            return
        }

        let step: CGFloat = event.modifierFlags.contains(.shift) ? 10 : 1
        switch Int(event.keyCode) {
        case kVK_Delete, kVK_ForwardDelete:
            model.deleteSelected()
        case kVK_Escape:
            if model.selectedID != nil {
                model.selectedID = nil
            } else {
                // Back to the library, or close a standalone editor window.
                NSApp.sendAction(#selector(EditorViewController.leaveEditor(_:)), to: nil, from: self)
            }
        case kVK_Return, kVK_ANSI_KeypadEnter:
            if let selected = model.selected, selected.isText { beginEditing(selected.id) }
        case kVK_LeftArrow: nudge(dx: -step, dy: 0)
        case kVK_RightArrow: nudge(dx: step, dy: 0)
        case kVK_UpArrow: nudge(dx: 0, dy: -step)
        case kVK_DownArrow: nudge(dx: 0, dy: step)
        default:
            super.keyDown(with: event)
        }
    }

    private func nudge(dx: CGFloat, dy: CGFloat) {
        guard let id = model.selectedID else { return }
        let before = model.annotations
        model.update(id) { $0 = $0.offsetBy(dx: dx, dy: dy) }
        model.pushUndo(before)
    }

    // MARK: Menu actions (responder chain)

    @objc func delete(_ sender: Any?) {
        model.deleteSelected()
    }

    @objc func undo(_ sender: Any?) {
        if isEditingText {
            textUndoManager.undo()
        } else {
            model.undo()
        }
    }

    @objc func redo(_ sender: Any?) {
        if isEditingText {
            textUndoManager.redo()
        } else {
            model.redo()
        }
    }

    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        switch menuItem.action {
        case #selector(undo(_:)):
            return isEditingText ? textUndoManager.canUndo : model.canUndo
        case #selector(redo(_:)):
            return isEditingText ? textUndoManager.canRedo : model.canRedo
        case #selector(delete(_:)):
            return model.selectedID != nil
        default:
            return true
        }
    }

    // MARK: Text editing

    private func beginNewText(at p: CGPoint) {
        let font = AnnotationFont.font(name: model.fontName, size: model.fontSize, bold: model.textBold, italic: model.textItalic)
        let lineHeight = NSLayoutManager().defaultLineHeight(for: font)
        let pad = AnnotationRenderer.textPadding(fontSize: model.fontSize)
        let origin = CGPoint(x: p.x - pad.width, y: p.y - lineHeight / 2 - pad.height)
        let annotation = model.makeAnnotation(.text(model.makeTextBox(at: origin)))
        editStartAnnotations = model.annotations
        model.add(annotation, recordUndo: false)
        model.selectedID = annotation.id
        startTextView(for: annotation.id)
    }

    func beginEditing(_ id: UUID) {
        guard !isEditingText, model.annotations.first(where: { $0.id == id })?.isText == true else { return }
        editStartAnnotations = model.annotations
        model.selectedID = id
        startTextView(for: id)
    }

    private func startTextView(for id: UUID, selectAll: Bool = false) {
        guard let annotation = model.annotations.first(where: { $0.id == id }), let box = annotation.textBox else { return }
        editingID = id
        appliedTextStyle = nil
        textUndoManager = UndoManager()

        let tv = NSTextView(frame: AnnotationRenderer.textFrame(for: box))
        tv.isRichText = false
        tv.importsGraphics = false
        tv.allowsUndo = true
        tv.isAutomaticQuoteSubstitutionEnabled = false
        tv.isAutomaticDashSubstitutionEnabled = false
        tv.isAutomaticSpellingCorrectionEnabled = false
        tv.isContinuousSpellCheckingEnabled = false
        tv.isHorizontallyResizable = true
        tv.isVerticallyResizable = true
        tv.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        tv.textContainer?.widthTracksTextView = false
        tv.textContainer?.heightTracksTextView = false
        tv.textContainer?.containerSize = NSSize(width: CGFloat.greatestFiniteMagnitude,
                                                 height: CGFloat.greatestFiniteMagnitude)
        tv.textContainer?.lineFragmentPadding = 0
        tv.focusRingType = .none
        tv.wantsLayer = true
        tv.layer?.masksToBounds = true
        tv.string = box.string
        tv.delegate = self
        addSubview(tv)
        textView = tv
        syncTextViewWithModel()
        window?.makeFirstResponder(tv)
        tv.setSelectedRange(NSRange(location: (tv.string as NSString).length, length: 0))
        if selectAll { tv.selectAll(nil) }
        needsDisplay = true
    }

    /// Keeps the live text view's style and size in step with the model (the
    /// toolbar can change font size / colors while typing).
    private func syncTextViewWithModel() {
        guard let editingID, let tv = textView else { return }
        guard let annotation = model.annotations.first(where: { $0.id == editingID }),
              let box = annotation.textBox
        else {
            // Annotation vanished (e.g. undo) – drop the editor.
            cancelTextEditing()
            return
        }

        let style = "\(annotation.color.hexString)|\(box.fontSize)|\(box.hasBackground)|\(box.backgroundColor.hexString)|"
            + "\(box.isBold)|\(box.isItalic)|\(box.fontName)"
        if style != appliedTextStyle {
            appliedTextStyle = style
            let attributes = AnnotationRenderer.textAttributes(for: box, color: annotation.color)
            let pad = AnnotationRenderer.textPadding(fontSize: box.fontSize)
            tv.font = AnnotationRenderer.font(for: box)
            tv.textColor = annotation.color
            tv.insertionPointColor = annotation.color
            tv.typingAttributes = attributes
            if let storage = tv.textStorage, storage.length > 0 {
                storage.setAttributes(attributes, range: NSRange(location: 0, length: storage.length))
            }
            tv.textContainerInset = NSSize(width: pad.width, height: pad.height)
            // Replacement text sits on a cover the canvas already paints.
            let drawsLabel = box.hasBackground && box.replacing == nil
            tv.drawsBackground = drawsLabel
            tv.backgroundColor = drawsLabel ? box.backgroundColor : .clear
            tv.layer?.cornerRadius = drawsLabel ? AnnotationRenderer.cornerRadius(fontSize: box.fontSize) : 0
        }

        var frame = AnnotationRenderer.textFrame(for: box)
        frame.size.width += max(4, box.fontSize * 0.3) // room for the caret
        if tv.frame != frame {
            tv.frame = frame
            tv.minSize = frame.size
        }
    }

    func textDidChange(_ notification: Notification) {
        guard let editingID, let tv = textView else { return }
        let string = tv.string
        model.update(editingID) { annotation in
            guard var box = annotation.textBox else { return }
            box.string = string
            annotation.kind = .text(box)
        }
    }

    func textDidEndEditing(_ notification: Notification) {
        if let event = NSApp.currentEvent, event.type == .leftMouseDown, event.window === window {
            swallowedMouseDownTimestamp = event.timestamp
        }
        commitTextEditing()
    }

    func textView(_ textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        switch selector {
        case #selector(NSResponder.insertNewline(_:)):
            if NSApp.currentEvent?.modifierFlags.contains(.shift) == true {
                textView.insertText("\n", replacementRange: textView.selectedRange())
            } else {
                commitTextEditing()
                window?.makeFirstResponder(self)
            }
            return true
        case #selector(NSResponder.cancelOperation(_:)):
            commitTextEditing()
            window?.makeFirstResponder(self)
            return true
        default:
            return false
        }
    }

    func undoManager(for view: NSTextView) -> UndoManager? {
        textUndoManager
    }

    /// Finishes editing: empty text boxes are removed, everything else becomes
    /// a single undo step.
    func commitTextEditing() {
        guard let id = editingID else { return }
        editingID = nil
        tearDownTextView()
        // Blank replacement text is kept: it erases the original.
        if let box = model.annotations.first(where: { $0.id == id })?.textBox, box.replacing == nil,
           box.string.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            model.remove(id, recordUndo: false)
        }
        model.pushUndo(editStartAnnotations)
        editStartAnnotations = []
        needsDisplay = true
    }

    private func cancelTextEditing() {
        guard editingID != nil else { return }
        editingID = nil
        tearDownTextView()
        editStartAnnotations = []
        needsDisplay = true
    }

    private func tearDownTextView() {
        guard let tv = textView else { return }
        textView = nil
        tv.delegate = nil
        let wasFirstResponder = window?.firstResponder === tv
        tv.removeFromSuperview()
        if wasFirstResponder { window?.makeFirstResponder(self) }
    }
}
