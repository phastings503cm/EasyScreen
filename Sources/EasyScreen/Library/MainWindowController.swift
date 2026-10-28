import AppKit
import SwiftUI

/// The main EasyScreen window: the library grid, or the editor for one
/// screenshot with a back button to the grid. New captures open here, so ten
/// screenshots don't mean ten editor windows.
@MainActor
final class MainWindowController: NSWindowController, NSWindowDelegate {
    static let shared = MainWindowController()

    var onVisibilityChanged: (() -> Void)?
    private(set) var editor: EditorViewController?
    private let root = RootContainerViewController()
    private lazy var libraryController: NSHostingController<LibraryView> = {
        let controller = NSHostingController(rootView: LibraryView(library: .shared, actions: libraryActions))
        controller.sizingOptions = [] // the window decides its size, not the grid
        return controller
    }()

    private init() {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 1180, height: 780),
                              styleMask: [.titled, .closable, .miniaturizable, .resizable],
                              backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.tabbingMode = .disallowed
        window.minSize = NSSize(width: 1000, height: 480)
        window.title = "EasyScreen"
        super.init(window: window)
        window.delegate = self
        window.contentViewController = root
        window.setContentSize(NSSize(width: 1180, height: 780))
        window.center()
        window.setFrameAutosaveName("EasyScreenMainWindow")
        showLibraryContent()
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    var isVisible: Bool { window?.isVisible ?? false }
    var openItemID: UUID? { editor?.itemID }

    private var libraryActions: LibraryActions {
        LibraryActions(
            open: { [weak self] item in self?.showEditor(for: item) },
            openInNewWindow: { item in EditorManager.shared.open(item) },
            copy: { item in
                guard let rendered = ScreenshotLibrary.shared.renderedImage(for: item) else { return }
                ImageOutput.copyToClipboard(rendered.image, scale: rendered.scale)
                ToastHUD.shared.show("Copied to clipboard", symbol: "doc.on.clipboard.fill")
            },
            revealExport: { item in
                guard let url = item.exportURL else { return }
                NSWorkspace.shared.activateFileViewerSelecting([url])
            },
            moveToTrash: { [weak self] items in
                let ids = items.map(\.id)
                if let open = self?.editor?.itemID, ids.contains(open) { self?.showLibrary() }
                ScreenshotLibrary.shared.moveToTrash(ids)
            },
            captureRegion: { CaptureCoordinator.shared.captureRegion(delay: 0.2) },
            openImage: { (NSApp.delegate as? AppDelegate)?.openImage(nil) }
        )
    }

    // MARK: Showing

    /// Brings the window forward showing the library grid.
    func showLibraryWindow() {
        showLibrary()
        bringForward()
    }

    /// Back from the editor to the grid (edits are saved to the library).
    func showLibrary() {
        if let editor {
            editor.persist()
            self.editor = nil
        }
        showLibraryContent()
    }

    private func showLibraryContent() {
        root.show(libraryController)
        window?.title = "EasyScreen"
        window?.subtitle = ""
        window?.representedURL = nil
    }

    /// Opens `item` in the editor inside this window.
    func showEditor(for item: ScreenshotItem, capture: CapturedImage? = nil) {
        if editor?.itemID == item.id {
            bringForward()
            return
        }
        // Standalone window already showing it: use that one.
        if EditorManager.shared.openItemIDs.contains(item.id) {
            EditorManager.shared.open(item)
            return
        }
        let library = ScreenshotLibrary.shared
        guard let capture = capture ?? library.capture(for: item) else { return }
        editor?.persist()

        let editor = EditorViewController(item: item, capture: capture, annotations: library.annotations(for: item),
                                          showLibrary: { [weak self] in self?.showLibrary() })
        editor.onTitleChange = { [weak self] in self?.updateEditorTitle() }
        self.editor = editor
        root.show(editor)
        updateEditorTitle()
        bringForward()
        editor.fitAndFocus()
    }

    private func updateEditorTitle() {
        guard let editor, let window else { return }
        window.title = editor.windowTitle
        window.subtitle = editor.windowSubtitle
        window.representedURL = editor.model.fileURL
    }

    private func bringForward() {
        guard let window else { return }
        let wasVisible = window.isVisible
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
        if !wasVisible { onVisibilityChanged?() }
    }

    // MARK: Window

    func windowWillClose(_ notification: Notification) {
        // Closing returns to the grid next time, with edits saved.
        showLibrary()
        DispatchQueue.main.async { self.onVisibilityChanged?() }
    }

    func persistOpenEditor() {
        editor?.persist()
    }
}

/// Hosts one child view controller at a time, filling the window, without
/// resizing the window when the child changes.
final class RootContainerViewController: NSViewController {
    private var current: NSViewController?

    override func loadView() {
        view = NSView(frame: NSRect(x: 0, y: 0, width: 1180, height: 780))
    }

    func show(_ child: NSViewController) {
        guard child !== current else { return }
        if let current {
            current.view.removeFromSuperview()
            current.removeFromParent()
        }
        addChild(child)
        let childView = child.view
        childView.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(childView)
        NSLayoutConstraint.activate([
            childView.topAnchor.constraint(equalTo: view.topAnchor),
            childView.bottomAnchor.constraint(equalTo: view.bottomAnchor),
            childView.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            childView.trailingAnchor.constraint(equalTo: view.trailingAnchor),
        ])
        current = child
    }
}
