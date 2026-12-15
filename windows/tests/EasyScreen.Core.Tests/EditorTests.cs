namespace EasyScreen.Core.Tests;

internal static class Make
{
    public static EditorState State(int width = 400, int height = 300, double scale = 1, EditorDefaults? defaults = null) =>
        new(width, height, scale, new DateTime(2026, 12, 15, 9, 41, 7), defaults ?? new EditorDefaults());

    /// <summary>A clock the test advances by hand.</summary>
    public sealed class ManualClock
    {
        public DateTime Now { get; set; } = new(2026, 1, 1);
        public void Advance(double seconds) => Now = Now.AddSeconds(seconds);
    }
}

public class GeometryTests
{
    [Fact]
    public void RectangleHitTestingStrokeVersusInterior()
    {
        var a = Annotation.Create(new RectangleShape(new RectD(10, 10, 100, 60)), Rgba.Red, 4);
        Assert.True(AnnotationGeometry.HitTest(a, new PointD(10, 40), 3, false));
        Assert.False(AnnotationGeometry.HitTest(a, new PointD(60, 40), 3, false));
        Assert.True(AnnotationGeometry.HitTest(a, new PointD(60, 40), 3, true));
        Assert.False(AnnotationGeometry.HitTest(a, new PointD(200, 40), 3, true));
    }

    [Fact]
    public void EllipseAndArrowHitTesting()
    {
        var e = Annotation.Create(new EllipseShape(new RectD(0, 0, 100, 50)), Rgba.Red, 4);
        Assert.True(AnnotationGeometry.HitTest(e, new PointD(50, 0), 3, false));
        Assert.False(AnnotationGeometry.HitTest(e, new PointD(50, 25), 3, false));
        Assert.True(AnnotationGeometry.HitTest(e, new PointD(50, 25), 3, true));

        var arrow = Annotation.Create(new ArrowShape(new PointD(0, 0), new PointD(100, 0)), Rgba.Red, 4);
        Assert.True(AnnotationGeometry.HitTest(arrow, new PointD(50, 4), 3, false));
        Assert.False(AnnotationGeometry.HitTest(arrow, new PointD(50, 30), 3, false));
    }

    [Fact]
    public void HighlightBoundsHitAndMove()
    {
        var pen = Annotation.Create(new HighlightPenShape(new PointList([new(0, 0), new(100, 0)])), Rgba.Yellow, 20);
        Assert.True(AnnotationGeometry.HitTest(pen, new PointD(50, 8), 2, false));
        Assert.False(AnnotationGeometry.HitTest(pen, new PointD(50, 30), 2, false));
        Assert.Equal(new RectD(-10, -10, 120, 20), AnnotationGeometry.Bounds(pen));
        Assert.Equal(new RectD(-5, -5, 120, 20), AnnotationGeometry.Bounds(AnnotationGeometry.Offset(pen, 5, 5)));
    }

    [Fact]
    public void HighlightBoxBehavesLikeARectangle()
    {
        var box = Annotation.Create(new HighlightBoxShape(new RectD(20, 20, 80, 30)), Rgba.Yellow, 0);
        Assert.Equal(new RectD(20, 20, 80, 30), AnnotationGeometry.Bounds(box));
        Assert.True(AnnotationGeometry.HitTest(box, new PointD(20, 30), 3, false), "edge");
        Assert.False(AnnotationGeometry.HitTest(box, new PointD(60, 35), 3, false), "interior only with Select");
        Assert.True(AnnotationGeometry.HitTest(box, new PointD(60, 35), 3, true));
        Assert.Equal(4, AnnotationGeometry.Handles(box).Count);

        var resized = AnnotationGeometry.Resize(box, ResizeHandle.CornerAt(3), new PointD(150, 90), shift: false);
        Assert.Equal(new RectD(20, 20, 130, 70), ((HighlightBoxShape)resized.Shape).Rect);
        var square = AnnotationGeometry.Resize(box, ResizeHandle.CornerAt(3), new PointD(150, 60), shift: true);
        Assert.Equal(new RectD(20, 20, 130, 130), ((HighlightBoxShape)square.Shape).Rect);
        Assert.True(AnnotationGeometry.IsDegenerate(box with { Shape = new HighlightBoxShape(new RectD(0, 0, 50, 1)) }));
    }

    [Fact]
    public void SquareConstraintSnapAndSelectionFromCentre()
    {
        Assert.Equal(new RectD(0, 0, 50, 50), Geo.RectFrom(new PointD(0, 0), new PointD(50, 20), square: true));
        Assert.Equal(new RectD(-50, -50, 50, 50), Geo.RectFrom(new PointD(0, 0), new PointD(-50, -20), square: true));
        var snapped = Geo.Snap45(new PointD(0, 0), new PointD(100, 10));
        Assert.Equal(0, snapped.Y, 6);
        Assert.Equal(new RectD(40, 40, 20, 40), Geo.SelectionRect(new PointD(50, 60), new PointD(60, 80), false, fromCenter: true));
    }

    [Fact]
    public void ResizingRectanglesAndArrows()
    {
        var rect = Annotation.Create(new RectangleShape(new RectD(10, 10, 40, 40)), Rgba.Red, 4);
        var moved = AnnotationGeometry.Resize(rect, ResizeHandle.CornerAt(0), new PointD(0, 5), false);
        Assert.Equal(new RectD(0, 5, 50, 45), ((RectangleShape)moved.Shape).Rect);

        var arrow = Annotation.Create(new ArrowShape(new PointD(0, 0), new PointD(10, 0)), Rgba.Red, 4);
        var end = AnnotationGeometry.Resize(arrow, ResizeHandle.End, new PointD(30, 40), false);
        Assert.Equal(new PointD(30, 40), ((ArrowShape)end.Shape).To);
        Assert.Equal(2, AnnotationGeometry.Handles(arrow).Count);
    }

    [Fact]
    public void TextFrameGrowsWithPaddingAndCornerHandleScalesTheFont()
    {
        var box = new TextBoxModel(new PointD(10, 10), "Hello", 20, true, Rgba.White);
        var frame = AnnotationGeometry.TextFrame(box);
        var pad = AnnotationGeometry.TextPadding(20);
        Assert.Equal(AnnotationGeometry.TextSize(box).Width + pad.Width * 2, frame.Width);

        var text = Annotation.Create(new TextShape(box), Rgba.Black, 0);
        Assert.Equal(4, AnnotationGeometry.Handles(text).Count);

        // Drag the bottom-right corner to double the frame: the font doubles, top-left stays.
        var bottomRight = new PointD(frame.MaxX + frame.Width, frame.MaxY + frame.Height);
        var bigger = AnnotationGeometry.Resize(text, ResizeHandle.CornerAt(3), bottomRight, false).TextBox!;
        Assert.Equal(40, bigger.FontSize);
        Assert.Equal(box.Origin, bigger.Origin);

        // Drag the top-left corner inwards: the bottom-right corner stays put.
        var smaller = AnnotationGeometry.Resize(text, ResizeHandle.CornerAt(0), new PointD(frame.MidX, frame.MidY), false).TextBox!;
        Assert.Equal(10, smaller.FontSize);
        var smallerFrame = AnnotationGeometry.TextFrame(smaller);
        Assert.Equal(frame.MaxX, smallerFrame.MaxX, 6);
        Assert.Equal(frame.MaxY, smallerFrame.MaxY, 6);
    }

    [Fact]
    public void StepFrameIsACircleThatWidensForLongNumbers()
    {
        var one = new StepMarker(new PointD(50, 50), 1, 32);
        Assert.Equal(new RectD(34, 34, 32, 32), AnnotationGeometry.StepFrame(one));
        var hundred = one with { Number = 128 };
        var pill = AnnotationGeometry.StepFrame(hundred);
        Assert.True(pill.Width > 32);
        Assert.Equal(32, pill.Height);
        Assert.Equal(50, pill.MidX, 6);

        var a = Annotation.Create(new StepShape(one), Rgba.Red, 0);
        Assert.True(AnnotationGeometry.HitTest(a, new PointD(50, 50), 2, false), "badges are solid");
        var resized = AnnotationGeometry.Resize(a, ResizeHandle.CornerAt(3), new PointD(80, 80), false).Step!;
        Assert.Equal(60, resized.Size);
        Assert.Equal(one.Center, resized.Center);
        Assert.Equal(StepMarker.MaxSize, AnnotationGeometry.ResizeStep(one, new PointD(1000, 1000)).Size);
        Assert.Equal(StepMarker.MinSize, AnnotationGeometry.ResizeStep(one, new PointD(50, 51)).Size);
    }

    [Fact]
    public void StepColoursContrastWithTheFill()
    {
        Assert.Equal(Rgba.White, StepStyle.TextColor(Rgba.Red));
        Assert.NotEqual(Rgba.White, StepStyle.TextColor(Rgba.Yellow));
        Assert.NotEqual(Rgba.White, StepStyle.TextColor(Rgba.White));
    }
}

public class EditorStateTests
{
    [Fact]
    public void CanvasSizeUsesScale()
    {
        var state = Make.State(400, 300, scale: 2);
        Assert.Equal(new SizeD(200, 150), state.CanvasSize);
    }

    [Fact]
    public void UndoRedo()
    {
        var state = Make.State();
        var a = state.MakeAnnotation(new RectangleShape(new RectD(0, 0, 10, 10)));
        state.Add(a);
        Assert.True(state.CanUndo);
        state.Undo();
        Assert.Empty(state.Annotations);
        Assert.True(state.CanRedo);
        state.Redo();
        Assert.Single(state.Annotations);
        state.Remove(a.Id);
        Assert.Empty(state.Annotations);
        state.Undo();
        Assert.Equal(a, state.Annotations.Single());
    }

    [Fact]
    public void StyleChangesApplyToTheSelectionAsOneUndoStepPerDrag()
    {
        var clock = new Make.ManualClock();
        var state = Make.State();
        state.Clock = () => clock.Now;
        var a = state.MakeAnnotation(new RectangleShape(new RectD(0, 0, 10, 10)));
        state.Add(a);
        state.Tool = EditorTool.Select;
        state.SelectedId = a.Id;
        for (int w = 5; w <= 15; w++)
        {
            state.LineWidth = w;
            clock.Advance(0.05);
        }
        Assert.Equal(15, state.Selected!.LineWidth);
        state.Undo();
        Assert.Equal(4, state.Annotations.Single().LineWidth);

        // A pause starts a new undo step.
        state.Redo();
        clock.Advance(5);
        state.LineWidth = 20;
        state.Undo();
        Assert.Equal(15, state.Annotations.Single().LineWidth);
    }

    [Fact]
    public void ExistingTextGetsFontSizeBoldItalicAndBackgroundEdits()
    {
        var clock = new Make.ManualClock();
        var state = Make.State();
        state.Clock = () => clock.Now;
        var text = state.MakeAnnotation(new TextShape(state.MakeTextBox(new PointD(5, 5)) with { Text = "Hi" }));
        state.Add(text);
        state.Tool = EditorTool.Select;
        state.SelectedId = text.Id;
        Assert.True(state.ShowsTextControls);
        Assert.Equal("Selected text", state.StyleBarTitle);

        // A burst of font size changes (slider drag) is one undo step.
        for (int size = 25; size <= 60; size += 5)
        {
            state.FontSize = size;
            clock.Advance(0.1);
        }
        Assert.Equal(60, state.Selected!.TextBox!.FontSize);
        state.Undo();
        Assert.Equal(24, state.Annotations.Single().TextBox!.FontSize);
        state.Redo();

        clock.Advance(3);
        state.FontName = "Georgia";
        state.TextItalic = true;
        state.TextBold = false;
        state.TextBackground = false;
        state.Color = Rgba.Blue;
        var box = state.Selected!.TextBox!;
        Assert.Equal("Georgia", box.FontName);
        Assert.True(box.IsItalic);
        Assert.False(box.IsBold);
        Assert.False(box.HasBackground);
        Assert.Equal(Rgba.Blue, state.Selected!.Color);
        Assert.Equal(60, box.FontSize);

        // Selecting something else and back mirrors the text's own style in the style bar.
        state.SelectedId = null;
        state.FontName = AnnotationFonts.System;
        state.FontSize = 18;
        state.SelectedId = text.Id;
        Assert.Equal("Georgia", state.FontName);
        Assert.Equal(60, state.FontSize);
        Assert.True(state.TextItalic);
    }

    [Fact]
    public void ReplacementTextKeepsItsCover()
    {
        var state = Make.State();
        var box = new TextBoxModel(new PointD(0, 0), "x", 12, true, Rgba.White, Replacing: new RectD(0, 0, 10, 10));
        var a = state.MakeAnnotation(new TextShape(box));
        state.Add(a);
        state.Tool = EditorTool.Select;
        state.SelectedId = a.Id;
        Assert.True(state.SelectionReplacesText);
        state.TextBackground = false;
        Assert.True(state.Selected!.TextBox!.HasBackground);
    }

    [Fact]
    public void HighlighterHasItsOwnStyleAndModes()
    {
        var state = Make.State();
        state.Color = Rgba.Red;
        state.LineWidth = 4;
        state.Tool = EditorTool.Highlighter;
        Assert.True(state.EditsHighlighterStyle);
        Assert.True(state.ShowsHighlighterModePicker);
        state.ActiveColor = Rgba.Green;
        state.ActiveLineWidth = 30;
        Assert.Equal(Rgba.Red, state.Color);
        Assert.Equal(4, state.LineWidth);
        Assert.Equal((6.0, 48.0), state.ActiveLineWidthRange);

        Assert.Equal(HighlighterMode.Pen, state.HighlighterMode);
        Assert.True(state.ShowsLineWidth);
        Assert.True(state.HandleToolShortcut('h'), "H again toggles Pen / Box");
        Assert.Equal(HighlighterMode.Box, state.HighlighterMode);
        Assert.False(state.ShowsLineWidth, "boxes have no width");
        Assert.Equal("New highlight box", state.StyleBarTitle);

        var box = state.MakeHighlightBox(new PointD(1, 1));
        Assert.Equal(Rgba.Green, box.Color);
        state.Add(box);
        state.SelectedId = box.Id;
        Assert.True(state.ShowsHighlighterModePicker, "the Pen/Box switch stays while a fresh box is selected");
        state.Color = Rgba.Blue; // pen colour doesn't recolour a highlight
        Assert.Equal(Rgba.Green, state.Selected!.Color);
        state.HighlighterColor = Rgba.Purple;
        Assert.Equal(Rgba.Purple, state.Selected!.Color);

        state.Tool = EditorTool.Rectangle;
        Assert.Equal(Rgba.Blue, state.ActiveColor);
        Assert.Equal((1.0, 24.0), state.ActiveLineWidthRange);
    }

    [Fact]
    public void ModePickerOnlyShowsForTheHighlighterToolWithNoOtherSelection()
    {
        var state = Make.State();
        var rect = state.MakeAnnotation(new RectangleShape(new RectD(0, 0, 20, 20)));
        var box = state.MakeHighlightBox(new PointD(5, 5));
        state.Add(rect);
        state.Add(box);

        state.Tool = EditorTool.Select;
        state.SelectedId = box.Id;
        Assert.False(state.ShowsHighlighterModePicker, "Select tool: a selected highlight shows its colour, not the mode switch");

        state.Tool = EditorTool.Highlighter;
        Assert.True(state.ShowsHighlighterModePicker);
        state.SelectedId = rect.Id;
        Assert.False(state.ShowsHighlighterModePicker, "another kind selected");
        state.SelectedId = box.Id;
        Assert.True(state.ShowsHighlighterModePicker);
    }

    [Fact]
    public void DefaultsArePersistedForNewAnnotations()
    {
        var defaults = new EditorDefaults();
        int saves = 0;
        var state = Make.State(defaults: defaults);
        state.DefaultsChanged += () => saves++;
        state.FontName = "Consolas";
        state.StepSize = 48;
        state.HighlighterMode = HighlighterMode.Box;
        Assert.Equal("Consolas", defaults.FontName);
        Assert.Equal(48, defaults.StepSize);
        Assert.Equal(HighlighterMode.Box, defaults.HighlighterMode);
        Assert.Equal(3, saves);
        var again = Make.State(defaults: defaults);
        Assert.Equal("Consolas", again.FontName);
        Assert.Equal(HighlighterMode.Box, again.HighlighterMode);
    }

    [Fact]
    public void UnexportedChangesTracking()
    {
        var state = Make.State();
        Assert.False(state.HasUnexportedChanges);
        state.Add(state.MakeAnnotation(new RectangleShape(new RectD(0, 0, 10, 10))));
        Assert.True(state.HasUnexportedChanges);
        state.ExportedChangeCount = state.ChangeCount;
        Assert.False(state.HasUnexportedChanges);
    }
}

public class StepNumberTests
{
    [Fact]
    public void EachClickIncrementsTheNumber()
    {
        var state = Make.State();
        state.Tool = EditorTool.Step;
        var interaction = new CanvasInteraction(state);
        for (int i = 0; i < 4; i++)
        {
            interaction.MouseDown(new PointD(20 + i * 60, 50));
            interaction.MouseUp(new PointD(20 + i * 60, 50));
        }
        Assert.Equal([1, 2, 3, 4], state.Annotations.Select(a => a.Step!.Number));
        Assert.Equal(5, state.NextStepNumber);

        // One undo step per badge.
        state.Undo();
        Assert.Equal(3, state.Annotations.Count);
        Assert.Equal(4, state.NextStepNumber);
    }

    [Fact]
    public void ClickingAnExistingBadgeSelectsItInsteadOfAddingOne()
    {
        var state = Make.State();
        state.Tool = EditorTool.Step;
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(50, 50));
        interaction.MouseUp(new PointD(50, 50));
        var first = state.Annotations.Single();

        state.SelectedId = null;
        interaction.MouseDown(new PointD(52, 52));
        interaction.MouseDrag(new PointD(102, 62));
        interaction.MouseUp(new PointD(102, 62));
        Assert.Single(state.Annotations);
        Assert.Equal(first.Id, state.SelectedId);
        Assert.Equal(new PointD(100, 60), state.Annotations[0].Step!.Center);
    }

    [Fact]
    public void OtherAnnotationsDontBlockPlacingNumbers()
    {
        var state = Make.State();
        state.Add(state.MakeAnnotation(new TextShape(new TextBoxModel(new PointD(0, 0), "Label", 30, true, Rgba.White))));
        state.Tool = EditorTool.Step;
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(20, 20));
        interaction.MouseUp(new PointD(20, 20));
        Assert.Equal(2, state.Annotations.Count);
        Assert.Equal(1, state.Annotations[1].Step!.Number);
    }

    [Fact]
    public void DraggingRightAfterTheClickPositionsTheNewBadge()
    {
        var state = Make.State();
        state.Tool = EditorTool.Step;
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(10, 10));
        interaction.MouseDrag(new PointD(70, 90));
        interaction.MouseUp(new PointD(70, 90));
        Assert.Equal(new PointD(70, 90), state.Annotations.Single().Step!.Center);
        state.Undo();
        Assert.Empty(state.Annotations);
    }

    [Fact]
    public void OverrideIsUsedOnceThenNumberingContinuesFromTheHighest()
    {
        var state = Make.State();
        state.Add(state.MakeStep(new PointD(10, 10)));
        state.Add(state.MakeStep(new PointD(60, 10)));
        Assert.Equal(3, state.NextStepNumber);
        state.SetNextStepNumber(10);
        Assert.Equal(10, state.NextStepNumber);
        state.Add(state.MakeStep(new PointD(110, 10)));
        Assert.Equal(10, state.Annotations[^1].Step!.Number);
        Assert.Equal(11, state.NextStepNumber);

        state.SetNextStepNumber(1); // duplicates are allowed
        state.Add(state.MakeStep(new PointD(160, 10)));
        Assert.Equal(1, state.Annotations[^1].Step!.Number);
        Assert.Equal(11, state.NextStepNumber);

        state.SetNextStepNumber(11);
        Assert.False(state.HasStepOverride, "max + 1 is no override");
        state.SetNextStepNumber(5000);
        Assert.Equal(999, state.NextStepNumber);
        state.SetNextStepNumber(-3);
        Assert.Equal(1, state.NextStepNumber);
    }

    [Fact]
    public void SelectedBadgeNumberSizeFontAndColourAreEditable()
    {
        var clock = new Make.ManualClock();
        var state = Make.State();
        state.Clock = () => clock.Now;
        var step = state.MakeStep(new PointD(50, 50));
        state.Add(step);
        state.Tool = EditorTool.Select;
        state.SelectedId = step.Id;
        Assert.True(state.ShowsStepControls);
        Assert.Equal("Selected number", state.StyleBarTitle);

        state.SetSelectedStepNumber(2);
        state.SetSelectedStepNumber(3);
        Assert.Equal(3, state.Selected!.Step!.Number);
        state.Undo();
        Assert.Equal(1, state.Annotations.Single().Step!.Number);
        state.Redo();
        state.SetSelectedStepNumber(0);
        Assert.Equal(1, state.Selected!.Step!.Number);

        clock.Advance(5);
        state.StepSize = 64;
        state.FontName = "Georgia";
        state.Color = Rgba.Blue;
        var marker = state.Selected!.Step!;
        Assert.Equal(64, marker.Size);
        Assert.Equal("Georgia", marker.FontName);
        Assert.Equal(Rgba.Blue, state.Selected!.Color);
    }

    [Fact]
    public void RenumberCountsUpInCreationOrder()
    {
        var state = Make.State();
        foreach (var n in new[] { 7, 2, 9 })
        {
            state.SetNextStepNumber(n);
            state.Add(state.MakeStep(new PointD(n * 10, 10)));
        }
        state.Add(state.MakeAnnotation(new RectangleShape(new RectD(0, 0, 20, 20))));
        state.RenumberSteps();
        Assert.Equal([1, 2, 3], state.Annotations.Where(a => a.IsStep).Select(a => a.Step!.Number));
        state.Undo();
        Assert.Equal([7, 2, 9], state.Annotations.Where(a => a.IsStep).Select(a => a.Step!.Number));
    }
}

public class InteractionTests
{
    [Fact]
    public void BoxHighlighterDragsOutABlockAndShiftMakesASquare()
    {
        var state = Make.State();
        state.Tool = EditorTool.Highlighter;
        state.HighlighterMode = HighlighterMode.Box;
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(10, 10));
        interaction.MouseDrag(new PointD(110, 40));
        interaction.MouseUp(new PointD(110, 40));
        var box = state.Annotations.Single();
        Assert.Equal(new RectD(10, 10, 100, 30), ((HighlightBoxShape)box.Shape).Rect);
        Assert.Equal(state.HighlighterColor, box.Color);
        Assert.Equal(box.Id, state.SelectedId);

        state.SelectedId = null;
        interaction.MouseDown(new PointD(200, 100));
        interaction.MouseDrag(new PointD(260, 120), new InputModifiers(Shift: true));
        interaction.MouseUp(new PointD(260, 120));
        Assert.Equal(new RectD(200, 100, 60, 60), ((HighlightBoxShape)state.Annotations[1].Shape).Rect);

        // A click without a drag doesn't leave an empty box behind.
        state.SelectedId = null;
        interaction.MouseDown(new PointD(300, 250));
        interaction.MouseUp(new PointD(300, 250));
        Assert.Equal(2, state.Annotations.Count);
    }

    [Fact]
    public void PenHighlighterAlwaysStartsANewStroke()
    {
        var state = Make.State();
        state.Tool = EditorTool.Highlighter;
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(10, 10));
        interaction.MouseDrag(new PointD(50, 12));
        interaction.MouseDrag(new PointD(90, 10));
        interaction.MouseUp(new PointD(90, 10));
        interaction.MouseDown(new PointD(50, 11));
        interaction.MouseDrag(new PointD(80, 40), new InputModifiers(Shift: true));
        interaction.MouseUp(new PointD(80, 40));
        Assert.Equal(2, state.Annotations.Count);
        Assert.Equal(2, ((HighlightPenShape)state.Annotations[1].Shape).Points.Count);
    }

    [Fact]
    public void DrawingSelectingMovingAndResizingARectangle()
    {
        var state = Make.State();
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(10, 10));
        interaction.MouseDrag(new PointD(60, 40));
        interaction.MouseUp(new PointD(60, 40));
        var rect = state.Annotations.Single();
        Assert.Equal(rect.Id, state.SelectedId);

        // Grab the bottom-right handle.
        interaction.MouseDown(new PointD(60, 40));
        interaction.MouseDrag(new PointD(100, 100));
        interaction.MouseUp(new PointD(100, 100));
        Assert.Equal(new RectD(10, 10, 90, 90), ((RectangleShape)state.Annotations[0].Shape).Rect);

        state.Tool = EditorTool.Select;
        state.SelectedId = rect.Id;
        interaction.MouseDown(new PointD(50, 50));
        interaction.MouseDrag(new PointD(60, 55));
        interaction.MouseUp(new PointD(60, 55));
        Assert.Equal(new RectD(20, 15, 90, 90), ((RectangleShape)state.Annotations[0].Shape).Rect);
        state.Undo();
        state.Undo();
        Assert.Equal(new RectD(10, 10, 50, 30), ((RectangleShape)state.Annotations[0].Shape).Rect);
    }

    [Fact]
    public void ResizingTextUpdatesTheFontSizeInTheStyleBar()
    {
        var state = Make.State();
        var text = state.MakeAnnotation(new TextShape(new TextBoxModel(new PointD(10, 10), "Hello", 20, true, Rgba.White)));
        state.Add(text);
        state.Tool = EditorTool.Select;
        state.SelectedId = text.Id;
        var frame = AnnotationGeometry.TextFrame(text.TextBox!);
        var interaction = new CanvasInteraction(state);
        interaction.MouseDown(new PointD(frame.MaxX, frame.MaxY));
        interaction.MouseDrag(new PointD(frame.MaxX + frame.Width / 2, frame.MaxY + frame.Height / 2));
        interaction.MouseUp(new PointD(frame.MaxX + frame.Width / 2, frame.MaxY + frame.Height / 2));
        Assert.Equal(30, state.Selected!.TextBox!.FontSize);
        Assert.Equal(30, state.FontSize);
    }

    [Fact]
    public void TypingNewTextIsOneUndoStepAndEmptyTextIsDropped()
    {
        var state = Make.State();
        state.Tool = EditorTool.Text;
        var interaction = new CanvasInteraction(state);
        Guid? requested = null;
        interaction.EditTextRequested += (id, _) => requested = id;
        interaction.MouseDown(new PointD(40, 40));
        Assert.NotNull(requested);
        interaction.UpdateEditingText("H");
        interaction.UpdateEditingText("Hi");
        interaction.CommitTextEditing();
        Assert.Equal("Hi", state.Annotations.Single().TextBox!.Text);
        state.Undo();
        Assert.Empty(state.Annotations);

        interaction.MouseDown(new PointD(40, 40));
        interaction.CommitTextEditing();
        Assert.Empty(state.Annotations);
    }

    [Fact]
    public void PickingWordsReportsTheRange()
    {
        var state = Make.State();
        state.Tool = EditorTool.EditText;
        state.SetRecognizedLines([RecognizedLine.FromWords([("Invoice", new RectD(10, 10, 50, 12)), ("#1042", new RectD(65, 10, 40, 12))])]);
        var interaction = new CanvasInteraction(state);
        (int, int, int)? picked = null;
        interaction.WordsPicked += (l, a, b) => picked = (l, a, b);
        interaction.MouseDown(new PointD(20, 15));
        interaction.MouseDrag(new PointD(80, 15));
        interaction.MouseUp(new PointD(80, 15));
        Assert.Equal((0, 0, 1), picked);
        Assert.Equal("Invoice #1042", state.RecognizedLines[0].TextFrom(0, 1));
        Assert.Equal(new RectD(10, 10, 95, 12), state.RecognizedLines[0].RectFrom(0, 1));
    }
}
