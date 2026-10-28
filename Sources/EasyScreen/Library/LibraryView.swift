import AppKit
import SwiftUI

struct LibraryActions {
    var open: (ScreenshotItem) -> Void
    var openInNewWindow: (ScreenshotItem) -> Void
    var copy: (ScreenshotItem) -> Void
    var revealExport: (ScreenshotItem) -> Void
    var moveToTrash: ([ScreenshotItem]) -> Void
    var captureRegion: () -> Void
    var openImage: () -> Void
}

/// The grid of every screenshot, newest first, grouped by day.
struct LibraryView: View {
    @ObservedObject var library: ScreenshotLibrary
    var actions: LibraryActions

    private struct DaySection: Identifiable {
        let day: Date
        let items: [ScreenshotItem]
        var id: Date { day }
    }

    private var sections: [DaySection] {
        let calendar = Calendar.current
        var result: [DaySection] = []
        for item in library.items {
            let day = calendar.startOfDay(for: item.createdAt)
            if let last = result.last, last.day == day {
                result[result.count - 1] = DaySection(day: day, items: last.items + [item])
            } else {
                result.append(DaySection(day: day, items: [item]))
            }
        }
        return result
    }

    var body: some View {
        VStack(spacing: 0) {
            header
            Divider()
            if library.items.isEmpty {
                emptyState
            } else {
                grid
            }
        }
        .frame(minWidth: 520, minHeight: 360)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    private var header: some View {
        HStack(spacing: 10) {
            Text("Screenshots").font(.title2.weight(.semibold))
            Text("\(library.items.count)")
                .font(.callout.monospacedDigit())
                .foregroundStyle(.secondary)
            Spacer()
            Button(action: actions.openImage) {
                Label("Open Image…", systemImage: "photo.badge.plus")
            }
            .help("Annotate an image file")
            Button(action: actions.captureRegion) {
                Label("Capture", systemImage: "camera.viewfinder")
            }
            .buttonStyle(.borderedProminent)
            .help("Capture a region of the screen")
        }
        .padding(.horizontal, 20)
        .frame(height: 50)
        .background(.bar)
    }

    private static let cellMinWidth: CGFloat = 230
    private static let spacing: CGFloat = 18
    private static let padding: CGFloat = 20

    /// As many equal columns as fit the window (measured, so it tracks resizing).
    private func columns(for width: CGFloat) -> [GridItem] {
        let usable = max(width - Self.padding * 2, Self.cellMinWidth)
        let count = max(1, Int((usable + Self.spacing) / (Self.cellMinWidth + Self.spacing)))
        return Array(repeating: GridItem(.flexible(), spacing: Self.spacing, alignment: .top), count: count)
    }

    private var grid: some View {
        GeometryReader { geometry in
            ScrollView {
                gridContent(columns: columns(for: geometry.size.width))
            }
        }
    }

    private func gridContent(columns: [GridItem]) -> some View {
        LazyVGrid(columns: columns, alignment: .leading, spacing: Self.spacing, pinnedViews: [.sectionHeaders]) {
                ForEach(sections) { section in
                    Section {
                        ForEach(section.items) { item in
                            LibraryCell(item: item, library: library, actions: actions)
                        }
                    } header: {
                        Text(Self.dayTitle(section.day))
                            .font(.headline)
                            .frame(maxWidth: .infinity, alignment: .leading)
                            .padding(.vertical, 6)
                            .background(Color(nsColor: .windowBackgroundColor).opacity(0.95))
                    }
                }
            }
            .padding(Self.padding)
    }

    private var emptyState: some View {
        VStack(spacing: 14) {
            Image(systemName: "photo.on.rectangle.angled")
                .font(.system(size: 54, weight: .light))
                .foregroundStyle(.secondary)
            Text("No screenshots yet").font(.title3.weight(.semibold))
            let shortcut = Preferences.shared.hotkey(for: .captureRegion)?.displayString
            Text(shortcut.map { "Press \($0) to capture a region." } ?? "Use the menu bar icon to capture a region.")
                .foregroundStyle(.secondary)
            Button("Capture Region", action: actions.captureRegion)
                .buttonStyle(.borderedProminent)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    static func dayTitle(_ day: Date) -> String {
        let calendar = Calendar.current
        if calendar.isDateInToday(day) { return "Today" }
        if calendar.isDateInYesterday(day) { return "Yesterday" }
        let formatter = DateFormatter()
        formatter.dateStyle = .full
        formatter.timeStyle = .none
        return formatter.string(from: day)
    }
}

private struct LibraryCell: View {
    let item: ScreenshotItem
    @ObservedObject var library: ScreenshotLibrary
    let actions: LibraryActions

    @State private var thumbnail: NSImage?
    @State private var hovering = false

    private static let timeFormatter: DateFormatter = {
        let f = DateFormatter()
        f.dateStyle = .none
        f.timeStyle = .short
        return f
    }()

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            ZStack {
                RoundedRectangle(cornerRadius: 10)
                    .fill(Color(nsColor: .underPageBackgroundColor))
                if let thumbnail {
                    Image(nsImage: thumbnail)
                        .resizable()
                        .interpolation(.high)
                        .aspectRatio(contentMode: .fit)
                        .padding(8)
                        .shadow(color: .black.opacity(0.18), radius: 3, y: 1)
                } else {
                    ProgressView().controlSize(.small)
                }
            }
            .aspectRatio(16 / 10, contentMode: .fit)
            .overlay(
                RoundedRectangle(cornerRadius: 10)
                    .strokeBorder(hovering ? Color.accentColor : Color.primary.opacity(0.1), lineWidth: hovering ? 2 : 1)
            )
            .overlay(alignment: .topTrailing) { badges.padding(8) }

            HStack(spacing: 6) {
                Text(Self.timeFormatter.string(from: item.createdAt))
                    .font(.callout.weight(.medium))
                Text("\(item.pixelWidth) × \(item.pixelHeight)")
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(.secondary)
                Spacer(minLength: 0)
            }
            .lineLimit(1)
        }
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .onTapGesture { actions.open(item) }
        .help("Click to edit")
        .contextMenu {
            Button("Open") { actions.open(item) }
            Button("Open in New Window") { actions.openInNewWindow(item) }
            Divider()
            Button("Copy") { actions.copy(item) }
            if item.exportURL != nil {
                Button("Show in Finder") { actions.revealExport(item) }
            }
            Divider()
            Button("Move to Trash", role: .destructive) { actions.moveToTrash([item]) }
        }
        .task(id: item.updatedAt) {
            thumbnail = await library.loadThumbnail(for: item)
        }
    }

    @ViewBuilder
    private var badges: some View {
        HStack(spacing: 4) {
            if item.annotationCount > 0 {
                badge("pencil.tip", help: "Has annotations")
            }
            if item.exportURL != nil {
                badge("folder.fill", help: "Saved to a file")
            }
        }
    }

    private func badge(_ symbol: String, help: String) -> some View {
        Image(systemName: symbol)
            .font(.system(size: 10, weight: .bold))
            .foregroundStyle(.white)
            .frame(width: 20, height: 20)
            .background(Circle().fill(Color.black.opacity(0.55)))
            .help(help)
    }
}
