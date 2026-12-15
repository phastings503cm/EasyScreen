import AppKit
import Combine
import SwiftUI
import UniformTypeIdentifiers

/// The editor for one library screenshot: toolbar + zoomable canvas. Hosted
/// either inside the main EasyScreen window or in its own window.
///
/// Annotations are saved to the library automatically (shortly after each
/// change and whenever the editor goes away), so nothing is lost by leaving.
final class EditorViewController: NSViewController, NSMenuItemValidation {
    let model: EditorModel
    let itemID: UUID
    private let canvas: EditorCanvasView
    private let scrollView = NSScrollView()
    private var cancellables = Set<AnyCancellable>()
    private var persistedChangeCount = 0
    private let showLibrary: (() -> Void)?

    /// Called when the title (file name / size) changes.
    var onTitleChange: (() -> Void)?

    static let toolbarHeight: CGFloat = EditorToolbar.height

    init(item: ScreenshotItem, capture: CapturedImage, annotations: [Annotation], showLibrary: (() -> Void)?) {
        self.itemID = item.id
        self.model = EditorModel(capture: capture, annotations: annotations)
        self.model.fileURL = item.exportURL
        self.canvas = EditorCanvasView(model: model)
        self.showLibrary = showLibrary
        super.init(nibName: nil, bundle: nil)

        // Save edits to the library a moment after they stop.
        model.$changeCount
            .dropFirst()
            .debounce(for: .milliseconds(800), scheduler: RunLoop.main)
            .sink { [weak self] _ in self?.persist() }
            .store(in: &cancellables)
        model.$fileURL
            .dropFirst()
            .sink { [weak self] url in
                guard let self else { return }
                MainActor.assumeIsolated { ScreenshotLibrary.shared.setExportURL(url, for: self.itemID) }
                self.onTitleChange?()
            }
            .store(in: &cancellables)
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func loadView() {
        scrollView.contentView = CenteringClipView()
        scrollView.documentView = canvas
        scrollView.hasVerticalScroller = true
        scrollView.hasHorizontalScroller = true
        scrollView.autohidesScrollers = true
        scrollView.allowsMagnification = true
        scrollView.minMagnification = 0.05
        scrollView.maxMagnification = 16
        scrollView.drawsBackground = true
        scrollView.backgroundColor = .underPageBackgroundColor
        scrollView.borderType = .noBorder

        let actions = EditorToolbarActions(
            undo: { [weak self] in self?.canvas.undo(nil) },
            redo: { [weak self] in self?.canvas.redo(nil) },
            copy: { [weak self] in self?.copyImage() },
            save: { [weak self] in self?.save() },
            saveAs: { [weak self] in self?.saveAs() },
            revealInFinder: { [weak self] in self?.revealInFinder() },
            showLibrary: showLibrary,
            refocus: { [weak self] in
                guard let self, !self.canvas.isEditingText else { return }
                self.view.window?.makeFirstResponder(self.canvas)
            }
        )
        let toolbar = NSHostingView(rootView: EditorToolbar(model: model, actions: actions))
        let toolbarBackground = NSVisualEffectView()
        toolbarBackground.material = .titlebar
        toolbarBackground.blendingMode = .withinWindow
        let separator = NSBox()
        separator.boxType = .separator

        let content = NSView()
        for view in [toolbarBackground, toolbar, separator, scrollView] as [NSView] {
            view.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(view)
        }
        NSLayoutConstraint.activate([
            toolbarBackground.topAnchor.constraint(equalTo: content.topAnchor),
            toolbarBackground.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            toolbarBackground.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            toolbarBackground.heightAnchor.constraint(equalToConstant: Self.toolbarHeight),

            toolbar.topAnchor.constraint(equalTo: content.topAnchor),
            toolbar.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            toolbar.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            toolbar.heightAnchor.constraint(equalToConstant: Self.toolbarHeight),

            separator.topAnchor.constraint(equalTo: toolbar.bottomAnchor),
            separator.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            separator.trailingAnchor.constraint(equalTo: content.trailingAnchor),

            scrollView.topAnchor.constraint(equalTo: separator.bottomAnchor),
            scrollView.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            scrollView.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            scrollView.bottomAnchor.constraint(equalTo: content.bottomAnchor),
        ])
        view = content
    }

    var windowTitle: String {
        if let url = model.fileURL { return url.deletingPathExtension().lastPathComponent }
        return ImageOutput.baseFilename(prefix: Preferences.shared.filenamePrefix, date: model.captureDate)
    }

    var windowSubtitle: String { "\(model.image.width) × \(model.image.height)" }

    /// Shows the whole screenshot (never enlarged beyond 100%) and focuses the canvas.
    func fitAndFocus() {
        view.layoutSubtreeIfNeeded()
        let available = scrollView.contentView.frame.size
        let size = model.canvasSize
        if available.width > 10, available.height > 10 {
            scrollView.magnification = min(1, available.width / max(size.width, 1), available.height / max(size.height, 1))
        }
        view.window?.makeFirstResponder(canvas)
    }

    // MARK: Library

    /// Writes the current annotations (and a fresh thumbnail) to the library.
    func persist() {
        canvas.commitTextEditing()
        guard model.changeCount != persistedChangeCount else { return }
        persistedChangeCount = model.changeCount
        let rendered = model.annotations.isEmpty ? model.image : model.renderImage()
        MainActor.assumeIsolated {
            ScreenshotLibrary.shared.saveEdits(for: itemID, annotations: model.annotations, rendered: rendered)
        }
    }

    /// Esc with nothing selected: back to the library, or close this window.
    @objc func leaveEditor(_ sender: Any?) {
        if let showLibrary {
            showLibrary()
        } else {
            view.window?.performClose(sender)
        }
    }

    // MARK: Output

    @objc func copy(_ sender: Any?) {
        copyImage()
    }

    func copyImage() {
        canvas.commitTextEditing()
        guard let image = model.renderImage() else { return }
        ImageOutput.copyToClipboard(image, scale: model.scale)
        model.exportedChangeCount = model.changeCount
        ToastHUD.shared.show("Copied to clipboard", symbol: "doc.on.clipboard.fill", on: view.window?.screen)
    }

    @objc func saveDocument(_ sender: Any?) {
        save()
    }

    @objc func saveDocumentAs(_ sender: Any?) {
        saveAs()
    }

    /// Saves over the exported file, or into the screenshots folder when the
    /// screenshot hasn't been saved yet.
    func save() {
        canvas.commitTextEditing()
        guard let image = model.renderImage() else { return }
        let prefs = Preferences.shared
        do {
            if let url = model.fileURL {
                try ImageOutput.write(image, scale: model.scale, to: url, format: ImageOutput.format(for: url))
            } else {
                model.fileURL = try ImageOutput.save(image, scale: model.scale, to: prefs.saveFolderURL,
                                                     prefix: prefs.filenamePrefix, date: model.captureDate,
                                                     format: prefs.imageFormat)
            }
            model.exportedChangeCount = model.changeCount
            ToastHUD.shared.show("Saved \(model.fileURL?.lastPathComponent ?? "")",
                                 symbol: "square.and.arrow.down.fill", on: view.window?.screen)
        } catch {
            presentError(error)
        }
    }

    func saveAs() {
        canvas.commitTextEditing()
        guard let window = view.window else { return }
        let prefs = Preferences.shared
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.png, .jpeg]
        panel.canCreateDirectories = true
        panel.isExtensionHidden = false
        let currentURL = model.fileURL
        panel.directoryURL = currentURL?.deletingLastPathComponent() ?? prefs.saveFolderURL
        let baseName = currentURL?.deletingPathExtension().lastPathComponent
            ?? ImageOutput.baseFilename(prefix: prefs.filenamePrefix, date: model.captureDate)
        panel.nameFieldStringValue = "\(baseName).\(prefs.imageFormat.fileExtension)"

        panel.beginSheetModal(for: window) { [weak self] response in
            guard let self, response == .OK, let url = panel.url, let image = self.model.renderImage() else { return }
            do {
                try ImageOutput.write(image, scale: self.model.scale, to: url, format: ImageOutput.format(for: url))
                self.model.fileURL = url
                self.model.exportedChangeCount = self.model.changeCount
            } catch {
                self.presentError(error)
            }
        }
    }

    func revealInFinder() {
        guard let url = model.fileURL else { return }
        NSWorkspace.shared.activateFileViewerSelecting([url])
    }

    @objc func revealInFinderAction(_ sender: Any?) {
        revealInFinder()
    }

    // MARK: Zoom

    @objc func zoomIn(_ sender: Any?) { setMagnification(scrollView.magnification * 1.25) }
    @objc func zoomOut(_ sender: Any?) { setMagnification(scrollView.magnification / 1.25) }
    @objc func zoomToActualSize(_ sender: Any?) { setMagnification(1) }

    @objc func zoomToFit(_ sender: Any?) {
        let visible = scrollView.contentView.frame.size
        let size = model.canvasSize
        setMagnification(min(visible.width / max(size.width, 1), visible.height / max(size.height, 1)))
    }

    private func setMagnification(_ value: CGFloat) {
        let clamped = min(max(value, scrollView.minMagnification), scrollView.maxMagnification)
        let center = NSPoint(x: scrollView.contentView.bounds.midX, y: scrollView.contentView.bounds.midY)
        scrollView.setMagnification(clamped, centeredAt: center)
    }

    func validateMenuItem(_ menuItem: NSMenuItem) -> Bool {
        if menuItem.action == #selector(revealInFinderAction(_:)) {
            return model.fileURL != nil
        }
        return true
    }
}

/// Keeps the image centred when it's smaller than the window.
final class CenteringClipView: NSClipView {
    override func constrainBoundsRect(_ proposedBounds: NSRect) -> NSRect {
        var rect = super.constrainBoundsRect(proposedBounds)
        guard let documentView else { return rect }
        let docFrame = documentView.frame
        if rect.width > docFrame.width {
            rect.origin.x = (docFrame.width - rect.width) / 2
        }
        if rect.height > docFrame.height {
            rect.origin.y = (docFrame.height - rect.height) / 2
        }
        return rect
    }
}

final class EditorWindow: NSWindow {
    // Esc with nothing selected closes the editor, like Quick Look.
    override func cancelOperation(_ sender: Any?) {
        performClose(sender)
    }
}

/// A standalone editor window (used when "Open screenshots in" is set to
/// separate windows, or via "Open in New Window").
final class EditorWindowController: NSWindowController, NSWindowDelegate {
    let editor: EditorViewController
    var onClose: ((EditorWindowController) -> Void)?

    var model: EditorModel { editor.model }

    init(editor: EditorViewController) {
        self.editor = editor
        let window = EditorWindow(contentRect: NSRect(x: 0, y: 0, width: 1000, height: 640),
                                  styleMask: [.titled, .closable, .miniaturizable, .resizable],
                                  backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.tabbingMode = .disallowed
        window.minSize = NSSize(width: 1000, height: 360)
        super.init(window: window)
        window.delegate = self
        // As the content view controller it's in the responder chain for menu actions.
        window.contentViewController = editor
        editor.onTitleChange = { [weak self] in self?.updateTitle() }
        updateTitle()
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    private func updateTitle() {
        guard let window else { return }
        window.title = editor.windowTitle
        window.subtitle = editor.windowSubtitle
        window.representedURL = editor.model.fileURL
    }

    /// Sizes the window to fit the screenshot on `screen` and brings it forward.
    func present(on screen: NSScreen?) {
        guard let window else { return }
        let target = screen ?? NSScreen.main ?? NSScreen.screens.first
        let visible = target?.visibleFrame ?? NSRect(x: 0, y: 0, width: 1440, height: 900)
        let titlebar: CGFloat = 52
        let canvasSize = editor.model.canvasSize
        let maxWidth = visible.width * 0.9
        let maxHeight = visible.height * 0.9 - EditorViewController.toolbarHeight - titlebar
        let fit = min(1, maxWidth / max(canvasSize.width, 1), maxHeight / max(canvasSize.height, 1))
        let contentWidth = max(window.minSize.width, canvasSize.width * fit + 2)
        let contentHeight = max(window.minSize.height - titlebar, canvasSize.height * fit + EditorViewController.toolbarHeight + 2)
        let frame = window.frameRect(forContentRect: NSRect(x: 0, y: 0, width: contentWidth, height: contentHeight))
        window.setFrame(NSRect(origin: NSPoint(x: visible.midX - frame.width / 2, y: visible.midY - frame.height / 2),
                               size: frame.size), display: false)
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        editor.fitAndFocus()
    }

    func windowWillClose(_ notification: Notification) {
        editor.persist()
        onClose?(self)
    }
}

/// Keeps track of standalone editor windows.
@MainActor
final class EditorManager {
    static let shared = EditorManager()
    private(set) var controllers: [EditorWindowController] = []
    var onWindowsChanged: (() -> Void)?

    var openItemIDs: Set<UUID> { Set(controllers.map(\.editor.itemID)) }

    func open(_ item: ScreenshotItem, capture: CapturedImage? = nil, on screen: NSScreen? = nil) {
        // Already open: bring that window forward instead of a second copy.
        if let existing = controllers.first(where: { $0.editor.itemID == item.id }) {
            NSApp.activate(ignoringOtherApps: true)
            existing.window?.makeKeyAndOrderFront(nil)
            return
        }
        let library = ScreenshotLibrary.shared
        guard let capture = capture ?? library.capture(for: item) else { return }
        let editor = EditorViewController(item: item, capture: capture, annotations: library.annotations(for: item),
                                          showLibrary: nil)
        let controller = EditorWindowController(editor: editor)
        controller.onClose = { [weak self] closed in
            guard let self else { return }
            self.controllers.removeAll { $0 === closed }
            self.onWindowsChanged?()
        }
        controllers.append(controller)
        onWindowsChanged?()
        controller.present(on: screen)
    }

    func persistAll() {
        controllers.forEach { $0.editor.persist() }
    }
}
