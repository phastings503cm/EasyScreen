namespace EasyScreen.Core;

/// <summary>Keyboard modifiers held during a mouse gesture.</summary>
public readonly record struct InputModifiers(bool Shift = false, bool Alt = false);

/// <summary>
/// The editor canvas's mouse logic (draw, select, move, resize, place numbers, pick words),
/// independent of the UI toolkit. Points are image points. The UI forwards mouse events and
/// reacts to <see cref="EditTextRequested"/>, <see cref="TextEditingEnded"/> and <see cref="WordsPicked"/>.
/// </summary>
public sealed class CanvasInteraction
{
    private enum GestureKind
    {
        None,
        Creating,
        PlacingStep,
        Moving,
        Resizing,
        PickingWords,
        Highlighting,
    }

    private GestureKind _gesture = GestureKind.None;
    private Guid _gestureId;
    private PointD _gestureStart;
    private PointD _last;
    private bool _editOnClick;
    private ResizeHandle _handle;
    private Annotation? _original;
    private IReadOnlyList<Annotation> _gestureStartAnnotations = [];
    private IReadOnlyList<Annotation> _editStartAnnotations = [];

    public CanvasInteraction(EditorState state) => State = state;

    public EditorState State { get; }

    /// <summary>Device pixels per image point; grab distances are constant on screen.</summary>
    public double Magnification { get; set; } = 1;

    public Guid? EditingId { get; private set; }
    public bool IsEditingText => EditingId is not null;
    public bool IsGestureActive => _gesture != GestureKind.None;

    public WordRef? HoverWord { get; private set; }
    public WordRef? PickStart { get; private set; }
    public WordRef? PickCurrent { get; private set; }

    /// <summary>Show an inline editor for the text annotation (id, select all of its text).</summary>
    public event Action<Guid, bool>? EditTextRequested;

    /// <summary>Inline editing finished or was cancelled: remove the editor.</summary>
    public event Action? TextEditingEnded;

    /// <summary>Words were picked with Edit Text: (line, first word, last word). Call <see cref="BeginEditingNew"/> with the replacement.</summary>
    public event Action<int, int, int>? WordsPicked;

    /// <summary>Something only the canvas draws changed (word picking feedback).</summary>
    public event Action? RedrawRequested;

    private double Mag => Math.Max(Magnification, 0.01);

    // MARK: Hit testing

    public (Annotation Annotation, ResizeHandle Handle)? HandleHit(PointD p)
    {
        if (State.Selected is not { } selected) return null;
        double reach = 8 / Mag;
        foreach (var (handle, point) in AnnotationGeometry.Handles(selected))
            if (p.DistanceTo(point) <= reach) return (selected, handle);
        return null;
    }

    public Annotation? TopmostHit(PointD p, bool includeInterior, Func<Annotation, bool>? filter = null)
    {
        double tolerance = 5 / Mag;
        for (int i = State.Annotations.Count - 1; i >= 0; i--)
        {
            var a = State.Annotations[i];
            if (filter is not null && !filter(a)) continue;
            if (AnnotationGeometry.HitTest(a, p, tolerance, includeInterior)) return a;
        }
        return null;
    }

    public WordRef? WordAt(PointD p)
    {
        double slop = 2 / Mag;
        var lines = State.RecognizedLines;
        for (int li = 0; li < lines.Count; li++)
        {
            if (!lines[li].Rect.Inset(-slop - 2, -slop - 2).Contains(p)) continue;
            for (int wi = 0; wi < lines[li].Words.Count; wi++)
                if (lines[li].Words[wi].Rect.Inset(-slop, -slop).Contains(p)) return new WordRef(li, wi);
        }
        return null;
    }

    // MARK: Mouse

    /// <summary>Hover feedback for Edit Text. Returns true when a redraw is needed.</summary>
    public bool MouseMove(PointD p)
    {
        var word = State.Tool == EditorTool.EditText && !IsEditingText ? WordAt(p) : null;
        if (word == HoverWord) return false;
        HoverWord = word;
        return true;
    }

    public void MouseExit() => HoverWord = null;

    public void MouseDown(PointD p, int clickCount = 1, InputModifiers modifiers = default)
    {
        if (IsEditingText)
        {
            // Clicking outside the text box finishes editing.
            CommitTextEditing();
            return;
        }

        _gestureStartAnnotations = State.Annotations;
        _gesture = GestureKind.None;

        if (HandleHit(p) is { } handleHit)
        {
            _gesture = GestureKind.Resizing;
            _gestureId = handleHit.Annotation.Id;
            _handle = handleHit.Handle;
            _original = handleHit.Annotation;
            return;
        }

        var tool = State.Tool;
        var hit = TopmostHit(p, includeInterior: tool is EditorTool.Select or EditorTool.Obfuscate);

        if (clickCount >= 2 && hit is { IsText: true })
        {
            State.SelectedId = hit.Id;
            BeginEditing(hit.Id);
            return;
        }

        switch (tool)
        {
            case EditorTool.Select:
                if (hit is not null) StartMoving(hit, p, editOnClick: false);
                else State.SelectedId = null;
                break;

            case EditorTool.Text:
                if (hit is not null) StartMoving(hit, p, editOnClick: hit.IsText);
                else BeginNewText(p);
                break;

            case EditorTool.Highlighter when State.HighlighterMode == HighlighterMode.Pen:
            {
                // Like a real pen: always starts a new stroke (use Select to move one).
                var stroke = State.MakeHighlight(p);
                State.Add(stroke, recordUndo: false);
                State.SelectedId = null;
                _gesture = GestureKind.Highlighting;
                _gestureId = stroke.Id;
                break;
            }

            case EditorTool.Step:
            {
                // Only badges block placing: numbering on top of anything else always works.
                var badge = TopmostHit(p, includeInterior: true, a => a.IsStep);
                if (badge is not null)
                {
                    StartMoving(badge, p, editOnClick: false);
                    break;
                }
                var step = State.MakeStep(p);
                State.Add(step, recordUndo: false);
                State.SelectedId = step.Id;
                _gesture = GestureKind.PlacingStep;
                _gestureId = step.Id;
                break;
            }

            case EditorTool.EditText:
                if (hit is not null)
                {
                    StartMoving(hit, p, editOnClick: hit.IsText);
                }
                else if (WordAt(p) is { } word)
                {
                    State.SelectedId = null;
                    PickStart = word;
                    PickCurrent = word;
                    _gesture = GestureKind.PickingWords;
                    RedrawRequested?.Invoke();
                }
                else
                {
                    State.SelectedId = null;
                }
                break;

            default: // Rectangle, Ellipse, Arrow, Obfuscate, Highlighter (Box)
                if (hit is not null)
                {
                    StartMoving(hit, p, editOnClick: false);
                    break;
                }
                var created = tool switch
                {
                    EditorTool.Rectangle => State.MakeAnnotation(new RectangleShape(new RectD(p.X, p.Y, 0, 0))),
                    EditorTool.Ellipse => State.MakeAnnotation(new EllipseShape(new RectD(p.X, p.Y, 0, 0))),
                    EditorTool.Obfuscate => State.MakeObfuscation(p),
                    EditorTool.Highlighter => State.MakeHighlightBox(p),
                    _ => State.MakeAnnotation(new ArrowShape(p, p)),
                };
                State.Add(created, recordUndo: false);
                State.SelectedId = created.Id;
                _gesture = GestureKind.Creating;
                _gestureId = created.Id;
                _gestureStart = p;
                break;
        }
    }

    private void StartMoving(Annotation hit, PointD p, bool editOnClick)
    {
        State.SelectedId = hit.Id;
        _gesture = GestureKind.Moving;
        _gestureId = hit.Id;
        _last = p;
        _editOnClick = editOnClick;
    }

    public void MouseDrag(PointD p, InputModifiers modifiers = default)
    {
        bool shift = modifiers.Shift;
        switch (_gesture)
        {
            case GestureKind.Highlighting:
                State.Update(_gestureId, a =>
                {
                    if (a.Shape is not HighlightPenShape pen || pen.Points.Count == 0) return a;
                    var first = pen.Points[0];
                    if (shift) return a with { Shape = new HighlightPenShape(new PointList([first, Geo.Snap45(first, p)])) };
                    var last = pen.Points[^1];
                    if (last.DistanceTo(p) < 1.5 / Mag) return a;
                    return a with { Shape = new HighlightPenShape(pen.Points.Append(p)) };
                });
                break;

            case GestureKind.PickingWords:
                if (WordAt(p) is { } word && word.Line == PickStart?.Line && word != PickCurrent)
                {
                    PickCurrent = word;
                    RedrawRequested?.Invoke();
                }
                break;

            case GestureKind.Creating:
                var start = _gestureStart;
                State.Update(_gestureId, a => a with
                {
                    Shape = a.Shape switch
                    {
                        ObfuscateShape o => new ObfuscateShape(o.Obfuscation with { Rect = Geo.RectFrom(start, p, shift) }),
                        RectangleShape => new RectangleShape(Geo.RectFrom(start, p, shift)),
                        EllipseShape => new EllipseShape(Geo.RectFrom(start, p, shift)),
                        HighlightBoxShape => new HighlightBoxShape(Geo.RectFrom(start, p, shift)),
                        ArrowShape => new ArrowShape(start, shift ? Geo.Snap45(start, p) : p),
                        var other => other,
                    },
                });
                break;

            case GestureKind.PlacingStep:
                // Dragging right after the click positions the new badge.
                State.Update(_gestureId, a => a.Shape is StepShape s ? a with { Shape = new StepShape(s.Marker with { Center = p }) } : a);
                break;

            case GestureKind.Moving:
                double dx = p.X - _last.X, dy = p.Y - _last.Y;
                State.Update(_gestureId, a => AnnotationGeometry.Offset(a, dx, dy));
                _last = p;
                break;

            case GestureKind.Resizing when _original is not null:
                var original = _original;
                var handle = _handle;
                State.Update(_gestureId, _ => AnnotationGeometry.Resize(original, handle, p, shift));
                break;
        }
    }

    public void MouseUp(PointD p)
    {
        var gesture = _gesture;
        _gesture = GestureKind.None;
        switch (gesture)
        {
            case GestureKind.PickingWords:
                FinishPickingWords();
                break;

            case GestureKind.Highlighting:
            case GestureKind.Creating:
                if (State.Find(_gestureId) is { } created && AnnotationGeometry.IsDegenerate(created))
                    State.Remove(_gestureId, recordUndo: false);
                else
                    State.PushUndo(_gestureStartAnnotations);
                break;

            case GestureKind.PlacingStep:
                State.PushUndo(_gestureStartAnnotations);
                break;

            case GestureKind.Moving:
                if (!State.Annotations.SequenceEqual(_gestureStartAnnotations))
                    State.PushUndo(_gestureStartAnnotations);
                else if (_editOnClick)
                    BeginEditing(_gestureId);
                break;

            case GestureKind.Resizing:
                State.PushUndo(_gestureStartAnnotations);
                // The font size / badge size in the style bar follows the resize.
                State.RefreshStyleFromSelection();
                _original = null;
                break;
        }
    }

    /// <summary>Right-click or Esc during a gesture: put things back.</summary>
    public void CancelGesture()
    {
        if (_gesture == GestureKind.None) return;
        _gesture = GestureKind.None;
        PickStart = PickCurrent = null;
        State.SetAnnotationsWithoutUndo(_gestureStartAnnotations);
    }

    private void FinishPickingWords()
    {
        var start = PickStart;
        var end = PickCurrent;
        PickStart = PickCurrent = null;
        RedrawRequested?.Invoke();
        if (start is not { } s || end is not { } e || s.Line < 0 || s.Line >= State.RecognizedLines.Count) return;
        WordsPicked?.Invoke(s.Line, s.Word, e.Word);
    }

    // MARK: Text editing

    /// <summary>Creates an empty text box centred vertically on <paramref name="p"/> and starts typing.</summary>
    public void BeginNewText(PointD p)
    {
        var box = State.MakeTextBox(PointD.Zero);
        double lineHeight = TextMetrics.Measurer.LineHeight(box.FontName, box.FontSize, box.IsBold, box.IsItalic);
        var pad = AnnotationGeometry.TextPadding(box.FontSize);
        box = box with { Origin = new PointD(p.X - pad.Width, p.Y - lineHeight / 2 - pad.Height) };
        BeginEditingNew(State.MakeAnnotation(new TextShape(box)), selectAll: false);
    }

    /// <summary>Adds <paramref name="annotation"/> (a text box) and starts typing into it.</summary>
    public void BeginEditingNew(Annotation annotation, bool selectAll)
    {
        if (IsEditingText) CommitTextEditing();
        _editStartAnnotations = State.Annotations;
        State.Add(annotation, recordUndo: false);
        State.SelectedId = annotation.Id;
        EditingId = annotation.Id;
        EditTextRequested?.Invoke(annotation.Id, selectAll);
    }

    public void BeginEditing(Guid id)
    {
        if (IsEditingText || State.Find(id) is not { IsText: true }) return;
        _editStartAnnotations = State.Annotations;
        State.SelectedId = id;
        EditingId = id;
        EditTextRequested?.Invoke(id, false);
    }

    public void UpdateEditingText(string text)
    {
        if (EditingId is not { } id) return;
        State.Update(id, a => a.Shape is TextShape t ? a with { Shape = new TextShape(t.Box with { Text = text }) } : a);
    }

    /// <summary>Finishes editing: empty text boxes are removed, everything else becomes a single undo step.</summary>
    public void CommitTextEditing()
    {
        if (EditingId is not { } id) return;
        EditingId = null;
        // Blank replacement text is kept: it erases the original.
        if (State.Find(id)?.TextBox is { Replacing: null } box && string.IsNullOrWhiteSpace(box.Text))
            State.Remove(id, recordUndo: false);
        State.PushUndo(_editStartAnnotations);
        _editStartAnnotations = [];
        TextEditingEnded?.Invoke();
    }

    /// <summary>The annotation vanished (e.g. undo) while editing: drop the editor.</summary>
    public void CancelTextEditing()
    {
        if (EditingId is null) return;
        EditingId = null;
        _editStartAnnotations = [];
        TextEditingEnded?.Invoke();
    }
}
