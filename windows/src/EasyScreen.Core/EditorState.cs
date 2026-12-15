namespace EasyScreen.Core;

public enum TextRecognitionState
{
    Idle,
    Running,
    Done,
}

/// <summary>
/// State for one editor: the screenshot's size, its annotations, the current tool / style,
/// the selection and undo history. Mirrors the Mac app's EditorModel.
/// </summary>
public sealed class EditorState
{
    private enum StyleProperty
    {
        Color, LineWidth, FontSize, FontName, TextBackground, TextBackgroundColor, TextBold, TextItalic,
        HighlighterColor, HighlighterWidth, ObfuscationStyle, ObfuscationStrength, StepSize,
    }

    public int PixelWidth { get; }
    public int PixelHeight { get; }
    public double Scale { get; }
    public DateTime CaptureDate { get; }

    /// <summary>Canvas size in points (image pixels ÷ scale).</summary>
    public SizeD CanvasSize => new(PixelWidth / Scale, PixelHeight / Scale);

    /// <summary>Raised after any change (annotations, selection, tool, style).</summary>
    public event Action? Changed;

    /// <summary>Raised when the remembered style for new annotations changed (save settings).</summary>
    public event Action? DefaultsChanged;

    /// <summary>The Edit Text tool needs the screenshot's text; the app runs OCR and calls <see cref="SetRecognizedLines"/>.</summary>
    public event Action? TextRecognitionRequested;

    /// <summary>Clock used to fold slider drags into one undo step (injectable for tests).</summary>
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    private readonly EditorDefaults _defaults;
    private IReadOnlyList<Annotation> _annotations;
    private readonly List<IReadOnlyList<Annotation>> _undo = [];
    private readonly List<IReadOnlyList<Annotation>> _redo = [];
    private Guid? _selectedId;
    private EditorTool _tool = EditorTool.Rectangle;
    private bool _syncingStyle;
    private string? _coalesceKey;
    private DateTime _coalesceDate = DateTime.MinValue;
    private int? _stepOverride;

    private Rgba _color, _textBackgroundColor, _highlighterColor;
    private double _lineWidth, _fontSize, _highlighterWidth, _obfuscationStrength, _stepSize;
    private string _fontName;
    private bool _textBackground, _textBold, _textItalic;
    private HighlighterMode _highlighterMode;
    private ObfuscationStyle _obfuscationStyle;

    public EditorState(int pixelWidth, int pixelHeight, double scale, DateTime captureDate, EditorDefaults? defaults = null,
                       IEnumerable<Annotation>? annotations = null)
    {
        PixelWidth = pixelWidth;
        PixelHeight = pixelHeight;
        Scale = scale > 0 ? scale : 1;
        CaptureDate = captureDate;
        _defaults = defaults ?? new EditorDefaults();
        _annotations = annotations?.ToArray() ?? [];

        _color = Rgba.FromHex(_defaults.Color) ?? Rgba.Red;
        _textBackgroundColor = Rgba.FromHex(_defaults.TextBackgroundColor) ?? Rgba.White;
        _highlighterColor = Rgba.FromHex(_defaults.HighlighterColor) ?? Rgba.Yellow;
        _lineWidth = _defaults.LineWidth;
        _fontSize = _defaults.FontSize;
        _fontName = string.IsNullOrWhiteSpace(_defaults.FontName) ? AnnotationFonts.System : _defaults.FontName;
        _textBackground = _defaults.TextBackground;
        _textBold = _defaults.TextBold;
        _textItalic = _defaults.TextItalic;
        _highlighterWidth = _defaults.HighlighterWidth;
        _highlighterMode = _defaults.HighlighterMode;
        _obfuscationStyle = _defaults.ObfuscationStyle;
        _obfuscationStrength = Math.Clamp(_defaults.ObfuscationStrength, Obfuscation.MinStrength, Obfuscation.MaxStrength);
        _stepSize = Math.Clamp(_defaults.StepSize, StepMarker.MinSize, StepMarker.MaxSize);
    }

    // MARK: Annotations & selection

    public IReadOnlyList<Annotation> Annotations => _annotations;

    /// <summary>Incremented whenever the annotations change (drives re-rendering).</summary>
    public int AnnotationsVersion { get; private set; }

    public Guid? SelectedId
    {
        get => _selectedId;
        set
        {
            if (_selectedId == value) return;
            _selectedId = value;
            SyncStyleFromSelection();
            RaiseChanged();
        }
    }

    public Annotation? Selected => _selectedId is { } id ? Find(id) : null;

    public Annotation? Find(Guid id)
    {
        foreach (var a in _annotations)
            if (a.Id == id) return a;
        return null;
    }

    public EditorTool Tool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            _tool = value;
            if (value != EditorTool.Select) SelectedId = null;
            if (value == EditorTool.EditText) EnsureTextRecognition();
            RaiseChanged();
        }
    }

    /// <summary>Handles a tool's single-key shortcut. Pressing H again switches the highlighter between Pen and Box.</summary>
    public bool HandleToolShortcut(char key)
    {
        if (EditorTools.ForShortcut(key) is not { } tool) return false;
        if (tool == EditorTool.Highlighter && Tool == EditorTool.Highlighter)
            HighlighterMode = HighlighterMode == HighlighterMode.Pen ? HighlighterMode.Box : HighlighterMode.Pen;
        else
            Tool = tool;
        return true;
    }

    // MARK: History

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Incremented on every edit; compared with <see cref="ExportedChangeCount"/> to know whether the latest edits were copied or saved.</summary>
    public int ChangeCount { get; private set; }
    public int ExportedChangeCount { get; set; }
    public bool HasUnexportedChanges => _annotations.Count > 0 && ChangeCount != ExportedChangeCount;

    /// <summary>Records <paramref name="previous"/> as an undo step (call once a change is known to be real).</summary>
    public void PushUndo(IReadOnlyList<Annotation> previous)
    {
        if (previous.SequenceEqual(_annotations)) return;
        _undo.Add(previous);
        if (_undo.Count > 200) _undo.RemoveAt(0);
        _redo.Clear();
        _coalesceKey = null;
        ChangeCount++;
        RaiseChanged();
    }

    private void SetAnnotations(IReadOnlyList<Annotation> annotations)
    {
        _annotations = annotations;
        AnnotationsVersion++;
    }

    /// <summary>Changes annotations without recording undo (used during drags; the caller records one step when the gesture ends).</summary>
    public void SetAnnotationsWithoutUndo(IReadOnlyList<Annotation> annotations)
    {
        SetAnnotations(annotations.ToArray());
        RaiseChanged();
    }

    public void Add(Annotation annotation, bool recordUndo = true)
    {
        var before = _annotations;
        SetAnnotations([.. _annotations, annotation]);
        if (recordUndo) PushUndo(before);
        else RaiseChanged();
    }

    public void Update(Guid id, Func<Annotation, Annotation> mutate, bool recordUndo = false)
    {
        int index = IndexOf(id);
        if (index < 0) return;
        var before = _annotations;
        var updated = mutate(before[index]);
        if (updated == before[index]) return;
        var copy = before.ToArray();
        copy[index] = updated;
        SetAnnotations(copy);
        if (recordUndo) PushUndo(before);
        else RaiseChanged();
    }

    public void Remove(Guid id, bool recordUndo = true)
    {
        var before = _annotations;
        SetAnnotations(before.Where(a => a.Id != id).ToArray());
        if (_selectedId == id) _selectedId = null;
        if (recordUndo) PushUndo(before);
        else RaiseChanged();
    }

    public void DeleteSelected()
    {
        if (_selectedId is { } id) Remove(id);
    }

    public void BringToFront(Guid id)
    {
        int index = IndexOf(id);
        if (index < 0 || index == _annotations.Count - 1) return;
        var copy = _annotations.ToList();
        var item = copy[index];
        copy.RemoveAt(index);
        copy.Add(item);
        SetAnnotations(copy);
        RaiseChanged();
    }

    public void Nudge(double dx, double dy)
    {
        if (_selectedId is not { } id) return;
        var before = _annotations;
        Update(id, a => AnnotationGeometry.Offset(a, dx, dy));
        PushUndo(before);
    }

    public void Undo()
    {
        if (_undo.Count == 0) return;
        var previous = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(_annotations);
        SetAnnotations(previous);
        AfterHistoryJump();
    }

    public void Redo()
    {
        if (_redo.Count == 0) return;
        var next = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(_annotations);
        SetAnnotations(next);
        AfterHistoryJump();
    }

    private void AfterHistoryJump()
    {
        if (_selectedId is { } id && Find(id) is null) _selectedId = null;
        _coalesceKey = null;
        ChangeCount++;
        SyncStyleFromSelection();
        RaiseChanged();
    }

    private int IndexOf(Guid id)
    {
        for (int i = 0; i < _annotations.Count; i++)
            if (_annotations[i].Id == id) return i;
        return -1;
    }

    private void RaiseChanged() => Changed?.Invoke();

    // MARK: Style (changing any of these also restyles the selected annotation)

    public Rgba Color { get => _color; set { if (_color == value) return; _color = value; StyleChanged(StyleProperty.Color); } }
    public double LineWidth { get => _lineWidth; set { if (_lineWidth == value) return; _lineWidth = value; StyleChanged(StyleProperty.LineWidth); } }
    public double FontSize { get => _fontSize; set { if (_fontSize == value) return; _fontSize = value; StyleChanged(StyleProperty.FontSize); } }
    public string FontName { get => _fontName; set { if (_fontName == value) return; _fontName = value; StyleChanged(StyleProperty.FontName); } }
    public bool TextBackground { get => _textBackground; set { if (_textBackground == value) return; _textBackground = value; StyleChanged(StyleProperty.TextBackground); } }
    public Rgba TextBackgroundColor { get => _textBackgroundColor; set { if (_textBackgroundColor == value) return; _textBackgroundColor = value; StyleChanged(StyleProperty.TextBackgroundColor); } }
    public bool TextBold { get => _textBold; set { if (_textBold == value) return; _textBold = value; StyleChanged(StyleProperty.TextBold); } }
    public bool TextItalic { get => _textItalic; set { if (_textItalic == value) return; _textItalic = value; StyleChanged(StyleProperty.TextItalic); } }
    public Rgba HighlighterColor { get => _highlighterColor; set { if (_highlighterColor == value) return; _highlighterColor = value; StyleChanged(StyleProperty.HighlighterColor); } }
    public double HighlighterWidth { get => _highlighterWidth; set { if (_highlighterWidth == value) return; _highlighterWidth = value; StyleChanged(StyleProperty.HighlighterWidth); } }
    public ObfuscationStyle ObfuscationStyle { get => _obfuscationStyle; set { if (_obfuscationStyle == value) return; _obfuscationStyle = value; StyleChanged(StyleProperty.ObfuscationStyle); } }
    public double ObfuscationStrength { get => _obfuscationStrength; set { if (_obfuscationStrength == value) return; _obfuscationStrength = value; StyleChanged(StyleProperty.ObfuscationStrength); } }
    public double StepSize { get => _stepSize; set { if (_stepSize == value) return; _stepSize = value; StyleChanged(StyleProperty.StepSize); } }

    /// <summary>Pen (freehand) or Box (drag a block). Only affects new highlights.</summary>
    public HighlighterMode HighlighterMode
    {
        get => _highlighterMode;
        set
        {
            if (_highlighterMode == value) return;
            _highlighterMode = value;
            PersistDefaults();
            RaiseChanged();
        }
    }

    // MARK: Which controls the style bar shows

    public bool ShowsTextControls => Selected is { } s ? s.IsText : Tool == EditorTool.Text;
    public bool ShowsStepControls => Selected is { } s ? s.IsStep : Tool == EditorTool.Step;
    public bool ShowsObfuscationControls => Selected is { } s ? s.IsObfuscation : Tool == EditorTool.Obfuscate;

    /// <summary>The swatches and width slider edit the highlighter's own style while it's in use, so it stays yellow even if boxes are red.</summary>
    public bool EditsHighlighterStyle => Selected is { } s ? s.IsHighlight : Tool == EditorTool.Highlighter;

    /// <summary>The Pen | Box switch: shown while the highlighter tool is active (a freshly drawn box stays selected).</summary>
    public bool ShowsHighlighterModePicker => Tool == EditorTool.Highlighter && (Selected is null || Selected.IsHighlight);

    /// <summary>Edit Text is active and nothing is selected: show help instead of style controls.</summary>
    public bool ShowsTextEditHint => Selected is null && Tool == EditorTool.EditText;

    public bool ShowsColorRow => !ShowsObfuscationControls && !ShowsTextEditHint;

    public bool ShowsLineWidth => Selected is { } s
        ? s.Shape is RectangleShape or EllipseShape or ArrowShape or HighlightPenShape
        : Tool switch
        {
            EditorTool.Select or EditorTool.Rectangle or EditorTool.Ellipse or EditorTool.Arrow => true,
            EditorTool.Highlighter => HighlighterMode == HighlighterMode.Pen,
            _ => false,
        };

    /// <summary>The selection replaces text that was in the screenshot.</summary>
    public bool SelectionReplacesText => Selected?.TextBox?.Replacing is not null;

    public Rgba ActiveColor
    {
        get => EditsHighlighterStyle ? HighlighterColor : Color;
        set { if (EditsHighlighterStyle) HighlighterColor = value; else Color = value; }
    }

    public double ActiveLineWidth
    {
        get => EditsHighlighterStyle ? HighlighterWidth : LineWidth;
        set { if (EditsHighlighterStyle) HighlighterWidth = value; else LineWidth = value; }
    }

    public (double Min, double Max) ActiveLineWidthRange => EditsHighlighterStyle ? (6, 48) : (1, 24);

    /// <summary>Names what the style bar edits: "New rectangle", "Selected text", …</summary>
    public string StyleBarTitle
    {
        get
        {
            if (Selected is { } s) return "Selected " + s.KindName;
            return Tool switch
            {
                EditorTool.Select => "Nothing selected",
                EditorTool.Rectangle => "New rectangle",
                EditorTool.Ellipse => "New circle",
                EditorTool.Arrow => "New arrow",
                EditorTool.Highlighter => HighlighterMode == HighlighterMode.Pen ? "New highlight" : "New highlight box",
                EditorTool.Text => "New text",
                EditorTool.Step => "New number",
                EditorTool.Obfuscate => "New obfuscation",
                EditorTool.EditText => "Edit text",
                _ => "",
            };
        }
    }

    private void StyleChanged(StyleProperty property)
    {
        if (_syncingStyle) return;
        PersistDefaults();
        if (Selected is not { } selected)
        {
            RaiseChanged();
            return;
        }

        var updated = selected;
        switch (property)
        {
            case StyleProperty.Color:
                if (selected.Shape is not (ObfuscateShape or HighlightPenShape or HighlightBoxShape))
                    updated = selected with { Color = _color };
                break;
            case StyleProperty.LineWidth:
                if (selected.Shape is RectangleShape or EllipseShape or ArrowShape)
                    updated = selected with { LineWidth = _lineWidth };
                break;
            case StyleProperty.HighlighterColor:
                if (selected.IsHighlight) updated = selected with { Color = _highlighterColor };
                break;
            case StyleProperty.HighlighterWidth:
                if (selected.Shape is HighlightPenShape) updated = selected with { LineWidth = _highlighterWidth };
                break;
            case StyleProperty.FontName when selected.Shape is StepShape step:
                updated = selected with { Shape = new StepShape(step.Marker with { FontName = _fontName }) };
                break;
            case StyleProperty.StepSize when selected.Shape is StepShape step:
                updated = selected with { Shape = new StepShape(step.Marker with { Size = _stepSize }) };
                break;
            case StyleProperty.FontSize or StyleProperty.FontName or StyleProperty.TextBackground
                or StyleProperty.TextBackgroundColor or StyleProperty.TextBold or StyleProperty.TextItalic:
                if (selected.Shape is TextShape text)
                {
                    var box = text.Box with
                    {
                        FontSize = _fontSize,
                        FontName = _fontName,
                        IsBold = _textBold,
                        IsItalic = _textItalic,
                        BackgroundColor = _textBackgroundColor,
                        // Replacement text always keeps its cover; only labels toggle.
                        HasBackground = text.Box.Replacing is null ? _textBackground : text.Box.HasBackground,
                    };
                    updated = selected with { Shape = new TextShape(box) };
                }
                break;
            case StyleProperty.ObfuscationStyle or StyleProperty.ObfuscationStrength:
                if (selected.Shape is ObfuscateShape o)
                    updated = selected with { Shape = new ObfuscateShape(o.Obfuscation with { Style = _obfuscationStyle, Strength = _obfuscationStrength }) };
                break;
        }

        if (updated == selected)
        {
            RaiseChanged();
            return;
        }
        ApplyCoalesced(property.ToString(), selected.Id, updated);
    }

    /// <summary>Replaces an annotation, folding rapid changes of the same property (slider drags) into one undo step.</summary>
    private void ApplyCoalesced(string property, Guid id, Annotation updated)
    {
        int index = IndexOf(id);
        if (index < 0) return;
        var before = _annotations;
        var copy = before.ToArray();
        copy[index] = updated;
        SetAnnotations(copy);

        var now = Clock();
        var key = $"{property}-{id}";
        bool coalescing = _coalesceKey == key && (now - _coalesceDate).TotalSeconds < 1.5;
        if (!coalescing)
        {
            PushUndo(before);
            _coalesceKey = key;
        }
        else
        {
            ChangeCount++;
            RaiseChanged();
        }
        _coalesceDate = now;
    }

    private void PersistDefaults()
    {
        _defaults.Color = _color.Hex;
        _defaults.LineWidth = _lineWidth;
        _defaults.FontSize = _fontSize;
        _defaults.FontName = _fontName;
        _defaults.TextBackground = _textBackground;
        _defaults.TextBackgroundColor = _textBackgroundColor.Hex;
        _defaults.TextBold = _textBold;
        _defaults.TextItalic = _textItalic;
        _defaults.HighlighterColor = _highlighterColor.Hex;
        _defaults.HighlighterWidth = _highlighterWidth;
        _defaults.HighlighterMode = _highlighterMode;
        _defaults.ObfuscationStyle = _obfuscationStyle;
        _defaults.ObfuscationStrength = _obfuscationStrength;
        _defaults.StepSize = _stepSize;
        DefaultsChanged?.Invoke();
    }

    /// <summary>Mirrors the selected annotation's style in the style bar (also call after a resize gesture).</summary>
    public void RefreshStyleFromSelection()
    {
        SyncStyleFromSelection();
        RaiseChanged();
    }

    private void SyncStyleFromSelection()
    {
        if (Selected is not { } selected) return;
        _syncingStyle = true;
        try
        {
            switch (selected.Shape)
            {
                case TextShape text:
                    _color = selected.Color;
                    _fontSize = text.Box.FontSize;
                    _fontName = text.Box.FontName;
                    _textBold = text.Box.IsBold;
                    _textItalic = text.Box.IsItalic;
                    if (text.Box.Replacing is null) _textBackground = text.Box.HasBackground;
                    _textBackgroundColor = text.Box.BackgroundColor;
                    break;
                case StepShape step:
                    _color = selected.Color;
                    _stepSize = step.Marker.Size;
                    _fontName = step.Marker.FontName;
                    break;
                case HighlightPenShape:
                    _highlighterColor = selected.Color;
                    _highlighterWidth = selected.LineWidth;
                    break;
                case HighlightBoxShape:
                    _highlighterColor = selected.Color;
                    break;
                case ObfuscateShape o:
                    _obfuscationStyle = o.Obfuscation.Style;
                    _obfuscationStrength = o.Obfuscation.Strength;
                    break;
                default:
                    _color = selected.Color;
                    _lineWidth = selected.LineWidth;
                    break;
            }
        }
        finally
        {
            _syncingStyle = false;
        }
    }

    // MARK: Number badges

    public int MaxStepNumber => _annotations.Select(a => a.Step?.Number ?? 0).DefaultIfEmpty(0).Max();

    /// <summary>The number the next click drops: an override from the style bar, else the highest number + 1.</summary>
    public int NextStepNumber => _stepOverride ?? MaxStepNumber + 1;

    public bool HasStepOverride => _stepOverride is not null;

    /// <summary>Overrides the next number (used once, then numbering continues from the highest again).</summary>
    public void SetNextStepNumber(int number)
    {
        int clamped = ClampStepNumber(number);
        _stepOverride = clamped == MaxStepNumber + 1 ? null : clamped;
        RaiseChanged();
    }

    public static int ClampStepNumber(int number) => Math.Clamp(number, 1, 999);

    /// <summary>Changes the selected badge's number (one undo step per burst of clicks).</summary>
    public void SetSelectedStepNumber(int number)
    {
        if (Selected is not { Shape: StepShape step } selected) return;
        number = ClampStepNumber(number);
        if (step.Marker.Number == number) return;
        ApplyCoalesced("stepNumber", selected.Id, selected with { Shape = new StepShape(step.Marker with { Number = number }) });
    }

    /// <summary>Renumbers every badge 1…n in the order they were added.</summary>
    public void RenumberSteps()
    {
        var before = _annotations;
        int n = 0;
        var copy = before.Select(a => a.Shape is StepShape s ? a with { Shape = new StepShape(s.Marker with { Number = ++n }) } : a).ToArray();
        _stepOverride = null;
        SetAnnotations(copy);
        PushUndo(before);
        RaiseChanged();
    }

    // MARK: Factories (new annotations use the current style)

    public Annotation MakeAnnotation(Shape shape) => Annotation.Create(shape, _color, _lineWidth);

    public Annotation MakeHighlight(PointD point) =>
        Annotation.Create(new HighlightPenShape(new PointList([point])), _highlighterColor, _highlighterWidth);

    public Annotation MakeHighlightBox(PointD origin) =>
        Annotation.Create(new HighlightBoxShape(new RectD(origin.X, origin.Y, 0, 0)), _highlighterColor, 0);

    public Annotation MakeObfuscation(PointD origin) =>
        Annotation.Create(new ObfuscateShape(new Obfuscation(new RectD(origin.X, origin.Y, 0, 0), _obfuscationStyle, _obfuscationStrength)), _color, 0);

    public TextBoxModel MakeTextBox(PointD origin) =>
        new(origin, "", _fontSize, _textBackground, _textBackgroundColor, _textBold, _textItalic, _fontName);

    /// <summary>A badge with the next number at <paramref name="center"/>; consumes any number override.</summary>
    public Annotation MakeStep(PointD center)
    {
        int number = NextStepNumber;
        _stepOverride = null;
        return Annotation.Create(new StepShape(new StepMarker(center, number, _stepSize, _fontName)), _color, 0);
    }

    // MARK: Text recognition (Edit Text)

    public IReadOnlyList<RecognizedLine> RecognizedLines { get; private set; } = [];
    public TextRecognitionState TextRecognitionState { get; private set; } = TextRecognitionState.Idle;

    public void EnsureTextRecognition()
    {
        if (TextRecognitionState != TextRecognitionState.Idle) return;
        TextRecognitionState = TextRecognitionState.Running;
        TextRecognitionRequested?.Invoke();
    }

    public void SetRecognizedLines(IReadOnlyList<RecognizedLine> lines)
    {
        RecognizedLines = lines;
        TextRecognitionState = TextRecognitionState.Done;
        RaiseChanged();
    }
}
