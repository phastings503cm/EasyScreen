import AppKit
import SwiftUI

struct EditorToolbarActions {
    var undo: () -> Void
    var redo: () -> Void
    var copy: () -> Void
    var save: () -> Void
    var saveAs: () -> Void
    var revealInFinder: (() -> Void)?
    /// Back to the library grid (only when the editor is inside the main window).
    var showLibrary: (() -> Void)?
    /// Returns keyboard focus to the canvas after a toolbar click.
    var refocus: () -> Void
}

struct EditorToolbar: View {
    @ObservedObject var model: EditorModel
    var actions: EditorToolbarActions

    private var hasFile: Bool { model.fileURL != nil }

    private static let swatches: [NSColor] = [
        NSColor(srgbRed: 1.00, green: 0.23, blue: 0.19, alpha: 1), // red
        NSColor(srgbRed: 1.00, green: 0.80, blue: 0.00, alpha: 1), // yellow
        NSColor(srgbRed: 0.20, green: 0.78, blue: 0.35, alpha: 1), // green
        NSColor(srgbRed: 0.00, green: 0.48, blue: 1.00, alpha: 1), // blue
        NSColor(srgbRed: 0.69, green: 0.32, blue: 0.87, alpha: 1), // purple
        NSColor(srgbRed: 0.00, green: 0.00, blue: 0.00, alpha: 1), // black
        NSColor(srgbRed: 1.00, green: 1.00, blue: 1.00, alpha: 1), // white
    ]

    static let toolRowHeight: CGFloat = 46
    static let styleRowHeight: CGFloat = 38
    static let height: CGFloat = toolRowHeight + 1 + styleRowHeight

    var body: some View {
        VStack(spacing: 0) {
            toolRow
            Divider()
            styleRow
        }
        .controlSize(.regular)
    }

    private var toolRow: some View {
        HStack(spacing: 10) {
            if let showLibrary = actions.showLibrary {
                Button(action: showLibrary) {
                    Label("Library", systemImage: "chevron.left")
                }
                .help("Back to all screenshots (Esc)")
                divider
            }
            toolPicker
            Spacer(minLength: 6)
            historyButtons
            outputButtons
        }
        .padding(.horizontal, 12)
        .frame(height: Self.toolRowHeight)
    }

    /// Style controls for whatever is being drawn or is selected.
    private var styleRow: some View {
        HStack(spacing: 10) {
            Text(model.styleBarTitle)
                .font(.callout.weight(.semibold))
                .foregroundStyle(model.selected != nil ? Color.accentColor : Color.secondary)
                .lineLimit(1)
                .frame(minWidth: 112, alignment: .leading)
                .accessibilityIdentifier("styleBarTitle")
            divider
            if !model.showsObfuscationControls && !model.showsTextEditHint {
                colorRow
                divider
            }
            styleControls
            Spacer(minLength: 6)
            if model.selected != nil {
                Button(role: .destructive) {
                    model.deleteSelected()
                    actions.refocus()
                } label: {
                    Label("Delete", systemImage: "trash")
                }
                .buttonStyle(.borderless)
                .help("Delete the selected annotation (⌫)")
            }
        }
        .padding(.horizontal, 12)
        .frame(height: Self.styleRowHeight)
    }

    private var divider: some View {
        Divider().frame(height: 24)
    }

    private var toolPicker: some View {
        HStack(spacing: 2) {
            ForEach(EditorTool.allCases) { tool in
                Button {
                    model.tool = tool
                    actions.refocus()
                } label: {
                    Image(systemName: tool.symbol)
                        .font(.system(size: 14, weight: .medium))
                        .frame(width: 28, height: 26)
                        .contentShape(Rectangle())
                }
                .buttonStyle(ToolButtonStyle(isSelected: model.tool == tool))
                .help("\(tool.title) (\(String(tool.shortcut).uppercased()))")
                .accessibilityLabel(tool.title)
            }
        }
        .padding(3)
        .background(RoundedRectangle(cornerRadius: 8).fill(Color.primary.opacity(0.07)))
    }

    private var colorRow: some View {
        HStack(spacing: 5) {
            ForEach(Array(Self.swatches.enumerated()), id: \.offset) { _, swatch in
                let isSelected = swatch.hexString == model.activeColor.hexString
                Button {
                    model.activeColor = swatch
                    actions.refocus()
                } label: {
                    Circle()
                        .fill(Color(nsColor: swatch))
                        .overlay(Circle().strokeBorder(Color.primary.opacity(0.25), lineWidth: 1))
                        .frame(width: 16, height: 16)
                        .padding(2)
                        .overlay(Circle().strokeBorder(Color.accentColor, lineWidth: isSelected ? 2 : 0))
                }
                .buttonStyle(.plain)
                .help(swatch.hexString)
            }
            ColorPicker("", selection: Binding(
                get: { Color(nsColor: model.activeColor) },
                set: { model.activeColor = NSColor($0) }
            ), supportsOpacity: true)
            .labelsHidden()
            .help("Custom color")
        }
    }

    @ViewBuilder
    private var styleControls: some View {
        if model.showsObfuscationControls {
            obfuscationControls
        } else if model.showsTextEditHint {
            textEditHint
        } else if model.showsStepControls {
            stepControls
        } else if model.showsTextControls {
            HStack(spacing: 6) {
                fontMenu
                Image(systemName: "textformat.size").foregroundStyle(.secondary)
                Slider(value: Binding(get: { Double(model.fontSize) }, set: { model.fontSize = CGFloat($0.rounded()) }),
                       in: 6...200)
                    .frame(width: 90)
                    .help("Font size (or drag a corner of the selected text)")
                Text("\(Int(model.fontSize))")
                    .monospacedDigit()
                    .frame(width: 26, alignment: .leading)
                    .foregroundStyle(.secondary)
                Toggle(isOn: $model.textBold) {
                    Image(systemName: "bold")
                }
                .toggleStyle(.button)
                .help("Bold")
                Toggle(isOn: $model.textItalic) {
                    Image(systemName: "italic")
                }
                .toggleStyle(.button)
                .help("Italic")
                if model.selectionReplacesText {
                    ColorPicker("", selection: Binding(
                        get: { Color(nsColor: model.textBackgroundColor) },
                        set: { model.textBackgroundColor = NSColor($0) }
                    ), supportsOpacity: false)
                    .labelsHidden()
                    .help("Color painted over the original text")
                } else {
                    Toggle(isOn: $model.textBackground) {
                        Label("Background", systemImage: model.textBackground ? "character.textbox" : "character")
                    }
                    .toggleStyle(.button)
                    .labelStyle(.titleAndIcon)
                    .help("Draw the text on a solid label, or as plain outlined text")
                    ColorPicker("", selection: Binding(
                        get: { Color(nsColor: model.textBackgroundColor) },
                        set: { model.textBackgroundColor = NSColor($0) }
                    ), supportsOpacity: true)
                    .labelsHidden()
                    .disabled(!model.textBackground)
                    .help("Label background color")
                }
            }
        } else {
            HStack(spacing: 10) {
                if model.showsHighlighterModePicker {
                    Picker("", selection: $model.highlighterMode) {
                        ForEach(HighlighterMode.allCases) { mode in
                            Label(mode.title, systemImage: mode == .pen ? "highlighter" : "rectangle.fill")
                                .tag(mode)
                        }
                    }
                    .pickerStyle(.segmented)
                    .labelsHidden()
                    .fixedSize()
                    .help("Pen draws a freehand stroke; Box highlights a rectangle (press H to switch)")
                }
                if model.showsLineWidthControl {
                    HStack(spacing: 6) {
                        Image(systemName: model.editsHighlighterStyle ? "highlighter" : "lineweight").foregroundStyle(.secondary)
                        Slider(value: Binding(get: { Double(model.activeLineWidth) },
                                              set: { model.activeLineWidth = CGFloat($0.rounded()) }),
                               in: model.activeLineWidthRange)
                            .frame(width: 100)
                        Text("\(Int(model.activeLineWidth))")
                            .monospacedDigit()
                            .frame(width: 22, alignment: .leading)
                            .foregroundStyle(.secondary)
                    }
                    .help(model.editsHighlighterStyle ? "Highlighter width (hold Shift for a straight line)" : "Line thickness")
                } else if model.editsHighlighterStyle {
                    Text("Drag to highlight an area · Shift for a square").foregroundStyle(.secondary).lineLimit(1)
                }
            }
        }
    }

    /// Font family menu shared by text and number badges.
    private var fontMenu: some View {
        Menu {
            Picker("System", selection: $model.fontName) {
                ForEach(AnnotationFont.systemVariants, id: \.self) { name in
                    Text(AnnotationFont.displayName(name)).tag(name)
                }
            }
            .pickerStyle(.inline)
            Picker("Popular", selection: $model.fontName) {
                ForEach(AnnotationFont.availableFeatured, id: \.self) { name in
                    Text(name).tag(name)
                }
            }
            .pickerStyle(.inline)
            Menu("All Fonts") {
                Picker("All Fonts", selection: $model.fontName) {
                    ForEach(AnnotationFont.allFamilies, id: \.self) { name in
                        Text(name).tag(name)
                    }
                }
                .pickerStyle(.inline)
                .labelsHidden()
            }
        } label: {
            Text(AnnotationFont.displayName(model.fontName, maxLength: 18))
                .lineLimit(1)
        }
        .menuStyle(.borderlessButton)
        .fixedSize()
        .help("Font: \(AnnotationFont.displayName(model.fontName))")
    }

    private var stepControls: some View {
        HStack(spacing: 8) {
            fontMenu
            Image(systemName: "circle.circle").foregroundStyle(.secondary)
            Slider(value: Binding(get: { Double(model.stepSize) }, set: { model.stepSize = CGFloat($0.rounded()) }),
                   in: Double(StepMarker.sizeRange.lowerBound)...Double(StepMarker.sizeRange.upperBound))
                .frame(width: 90)
                .help("Badge size (or drag a corner of the selected badge)")
            Text("\(Int(model.stepSize))")
                .monospacedDigit()
                .frame(width: 26, alignment: .leading)
                .foregroundStyle(.secondary)
            Divider().frame(height: 18)
            if let marker = model.selected?.stepMarker {
                Stepper(value: Binding(get: { marker.number }, set: { model.setSelectedStepNumber($0) }), in: 1...999) {
                    Text("Number \(marker.number)").monospacedDigit()
                }
                .help("Change this badge's number")
            } else {
                Stepper(value: Binding(get: { model.nextStepNumber }, set: { model.setNextStepNumber($0) }), in: 1...999) {
                    Text("Next: \(model.nextStepNumber)").monospacedDigit()
                }
                .help("The number the next click places; each click counts up from there")
            }
            Button {
                model.renumberSteps()
                actions.refocus()
            } label: {
                Label("Renumber", systemImage: "list.number")
            }
            .disabled(model.stepCount == 0)
            .help("Number all badges 1, 2, 3… in the order they were placed")
        }
    }

    private var obfuscationControls: some View {
        HStack(spacing: 8) {
            Picker("", selection: $model.obfuscationStyle) {
                ForEach(ObfuscationStyle.allCases) { Text($0.title).tag($0) }
            }
            .pickerStyle(.segmented)
            .labelsHidden()
            .frame(width: 200)
            .help("How the selected area is hidden")
            if model.obfuscationStyle != .redact {
                Image(systemName: "dial.medium").foregroundStyle(.secondary)
                Slider(value: Binding(get: { Double(model.obfuscationStrength) },
                                      set: { model.obfuscationStrength = CGFloat($0.rounded()) }),
                       in: Double(Obfuscation.strengthRange.lowerBound)...Double(Obfuscation.strengthRange.upperBound))
                    .frame(width: 90)
                Text("\(Int(model.obfuscationStrength))")
                    .monospacedDigit()
                    .frame(width: 22, alignment: .leading)
                    .foregroundStyle(.secondary)
            }
        }
        .help("Higher values hide more, and are harder to recover")
    }

    @ViewBuilder
    private var textEditHint: some View {
        HStack(spacing: 6) {
            switch model.textRecognitionState {
            case .idle, .running:
                ProgressView().controlSize(.small)
                Text("Finding text…").foregroundStyle(.secondary)
            case .done where model.recognizedLines.isEmpty:
                Image(systemName: "text.magnifyingglass").foregroundStyle(.secondary)
                Text("No text found in this screenshot").foregroundStyle(.secondary)
            case .done:
                Text("Click a word to change it, or drag across several").foregroundStyle(.secondary)
            }
        }
        .lineLimit(1)
    }

    private var historyButtons: some View {
        HStack(spacing: 2) {
            Button(action: actions.undo) {
                Image(systemName: "arrow.uturn.backward").frame(width: 22)
            }
            .disabled(!model.canUndo)
            .help("Undo (⌘Z)")
            Button(action: actions.redo) {
                Image(systemName: "arrow.uturn.forward").frame(width: 22)
            }
            .disabled(!model.canRedo)
            .help("Redo (⇧⌘Z)")
        }
        .buttonStyle(.borderless)
    }

    private var outputButtons: some View {
        HStack(spacing: 6) {
            Button(action: actions.copy) {
                Label("Copy", systemImage: "doc.on.doc")
            }
            .help("Copy the annotated image to the clipboard (⌘C)")

            Button(action: actions.save) {
                Label("Save", systemImage: "square.and.arrow.down")
            }
            .buttonStyle(.borderedProminent)
            .help(hasFile ? "Save over the captured file (⌘S)" : "Save to your screenshots folder (⌘S)")

            Menu {
                Button("Save As…", action: actions.saveAs)
                if let reveal = actions.revealInFinder {
                    Button("Show in Finder", action: reveal).disabled(!hasFile)
                }
            } label: {
                Image(systemName: "ellipsis.circle")
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help("More")
        }
    }
}

private struct ToolButtonStyle: ButtonStyle {
    var isSelected: Bool

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .foregroundStyle(isSelected ? Color.white : Color.primary)
            .background(
                RoundedRectangle(cornerRadius: 6)
                    .fill(isSelected ? Color.accentColor : Color.primary.opacity(configuration.isPressed ? 0.12 : 0))
            )
    }
}
