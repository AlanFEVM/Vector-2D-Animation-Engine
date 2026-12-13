using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class MainForm
{
    private const int TextDraftHandleSize = 10;
    private const int MinimumTextDraftContentWidth = 12;
    private const int MaximumTextEditorDimension = 32_000;
    private readonly StageTextBox.DraftFrame _textDraftFrame = new() { Visible = false };
    private readonly List<(Panel Control, TextDraftEdge Edge)> _textDraftHandles = [];
    private Point? _textDraftDragStart;
    private bool _textDraftAwaitingInput;
    private float _textDraftMinimumHeight;
    private TextDraftResize? _textDraftResize;
    private readonly System.Windows.Forms.Timer _textDraftResizeTimer = new() { Interval = 16 };
    private Point? _textDraftPendingResizePointer;

    private int MinimumTextEditorWidth => _textEditor.LogicalToDeviceUnits(MinimumTextDraftContentWidth);

    [Flags]
    private enum TextDraftEdge
    {
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
        TopLeft = Top | Left,
        TopRight = Top | Right,
        BottomLeft = Bottom | Left,
        BottomRight = Bottom | Right
    }

    private sealed record TextDraftResize(
        Panel Handle, TextDraftEdge Edge, Point Pointer, PointF TopLeft, SizeF Size, float MinimumHeight);

    private bool CancelTextDraftDrag()
    {
        if (!_textDraftDragStart.HasValue) return false;
        _textDraftDragStart = null;
        _stage.ClearMarquee();
        _stage.Capture = false;
        return true;
    }

    private void FinishTextDraftDrag(Point end)
    {
        if (_textDraftDragStart is not { } start) return;
        CancelTextDraftDrag();
        if (DrawingToolsBlocked()) return;
        var width = Math.Abs(end.X - start.X);
        var height = Math.Abs(end.Y - start.Y);
        if (width < 4 && height < 4)
        {
            TryEditExistingTextAt(end);
            return;
        }

        var topLeft = new Point(Math.Min(start.X, end.X), Math.Min(start.Y, end.Y));
        BeginNewTextEdit(_stage.ScreenToWorld(topLeft), new SizeF(
            Math.Clamp(_stage.ScreenLengthToWorld(Math.Max(width, MinimumTextEditorWidth)),
                1f, TextGeometry.MaximumLayoutDimension),
            Math.Clamp(_stage.ScreenLengthToWorld(height), 1f, TextGeometry.MaximumLayoutDimension)));
    }

    private void HookTextDraftResize()
    {
        _textDraftResizeTimer.Tick += (_, _) =>
        {
            if (_textDraftPendingResizePointer is not { } pointer) return;
            _textDraftPendingResizePointer = null;
            ResizeTextDraft(pointer);
        };
        _stage.Controls.Add(_textDraftFrame);
        _textDraftFrame.Controls.Add(_textEditor);
        foreach (var edge in Enum.GetValues<TextDraftEdge>())
        {
            var handle = new StageTextBox.DraftHandle
            {
                Visible = false,
                TabStop = false,
                BorderStyle = BorderStyle.FixedSingle,
                Size = new Size(TextDraftHandleSize, TextDraftHandleSize),
                Cursor = _stage.SelectionArrowCursorFor(false, edge switch
                {
                    TextDraftEdge.Left or TextDraftEdge.Right
                        => StageControl.SelectionArrowCursorFeedback.ScaleHorizontal,
                    TextDraftEdge.TopLeft or TextDraftEdge.BottomRight
                        => StageControl.SelectionArrowCursorFeedback.ScaleDiagonalDown,
                    TextDraftEdge.TopRight or TextDraftEdge.BottomLeft
                        => StageControl.SelectionArrowCursorFeedback.ScaleDiagonalUp,
                    _ => StageControl.SelectionArrowCursorFeedback.ScaleVertical
                })
            };
            handle.MouseDown += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) BeginTextDraftResize(handle, edge, handle.PointToScreen(e.Location));
            };
            handle.MouseMove += (_, e) =>
            {
                if (ReferenceEquals(_textDraftResize?.Handle, handle))
                    QueueTextDraftResize(handle.PointToScreen(e.Location));
            };
            handle.MouseUp += (_, e) =>
            {
                if (e.Button != MouseButtons.Left || !ReferenceEquals(_textDraftResize?.Handle, handle)) return;
                _textDraftPendingResizePointer = null;
                ResizeTextDraft(handle.PointToScreen(e.Location));
                EndTextDraftResize();
                _textEditor.Focus();
            };
            handle.MouseCaptureChanged += (_, _) =>
            {
                if (!handle.Capture && ReferenceEquals(_textDraftResize?.Handle, handle)) EndTextDraftResize();
            };
            _textDraftHandles.Add((handle, edge));
            _stage.Controls.Add(handle);
        }
    }

    private float TextDraftHeight(TextObjectData data) => Math.Max(_textDraftMinimumHeight, data.LayoutSize.Height);

    private void UpdateTextEditorBounds()
    {
        _stage.SuspendLayout();
        _textDraftFrame.SuspendLayout();
        try { UpdateTextEditorBoundsCore(); }
        finally
        {
            _textDraftFrame.ResumeLayout(false);
            _stage.ResumeLayout(false);
        }
    }

    private void UpdateTextEditorBoundsCore()
    {
        if (!IsTextEditActive() || _textEditData is not { } data || !ReferenceEquals(_textEditScene, _scene)) return;

        var width = _stage.WorldLengthToScreen(data.LayoutSize.Width * _textEditScaleX);
        var targetHeight = _stage.WorldLengthToScreen(TextDraftHeight(data) * _textEditScaleY);
        PointF anchor;
        if (_textEditTopLeft is { } topLeft)
        {
            anchor = _stage.WorldToScreen(topLeft.X, topLeft.Y);
        }
        else
        {
            var center = _stage.WorldToScreen(_textEditCenter.X, _textEditCenter.Y);
            anchor = new PointF(center.X - width * 0.5f, center.Y - targetHeight * 0.5f);
        }

        var caretSpace = Math.Max(2, SystemInformation.CaretWidth) + 1;
        var layoutWidth = Math.Clamp((int)MathF.Round(width), 1, MaximumTextEditorDimension);
        var layoutHeight = Math.Clamp((int)MathF.Round(targetHeight), 1, MaximumTextEditorDimension);
        var editorWidth = layoutWidth + caretSpace;
        if (_textEditor.Width != editorWidth) _textEditor.Width = editorWidth;
        if (_textEditor.RightMargin != layoutWidth) _textEditor.RightMargin = layoutWidth;
        var contentHeight = _textEditor.MeasureContentHeight();
        // Keep native editing space inside a host clipped to the same logical bounds
        // as the Stage selection. Caret and line-metric allowances do not enlarge the frame.
        var minimumHeight = Math.Max(contentHeight, _textEditor.MinimumVisibleCaretHeight);
        var editorHeight = Math.Clamp(Math.Max(layoutHeight, minimumHeight), 1, MaximumTextEditorDimension);
        var position = new Point((int)MathF.Round(anchor.X), (int)MathF.Round(anchor.Y));
        _textDraftFrame.SetBounds(position.X, position.Y, layoutWidth, layoutHeight);
        _textEditor.SetBounds(0, 0, editorWidth, editorHeight);
        if (editorHeight >= contentHeight) _textEditor.RevealFirstLine();
        _textEditor.QueueCaretRefresh();
        if (_textDraftFrame.Visible) ShowTextDraftHandles(_textDraftFrame.Bounds);
    }

    private void ShowTextDraftHandles(Rectangle bounds)
    {
        var positions = new List<(Panel Handle, Point Location)>(_textDraftHandles.Count);
        foreach (var (handle, edge) in _textDraftHandles)
        {
            var x = (edge & TextDraftEdge.Left) != 0 ? bounds.Left
                : (edge & TextDraftEdge.Right) != 0 ? bounds.Right - 1 : bounds.Left + bounds.Width / 2;
            var y = (edge & TextDraftEdge.Top) != 0 ? bounds.Top
                : (edge & TextDraftEdge.Bottom) != 0 ? bounds.Bottom - 1 : bounds.Top + bounds.Height / 2;
            handle.BackColor = Theme.Accent;
            var location = new Point(x - TextDraftHandleSize / 2, y - TextDraftHandleSize / 2);
            if (handle.Location != location) positions.Add((handle, location));
            if (!handle.Visible)
            {
                handle.Visible = true;
                handle.BringToFront();
            }
        }
        if (positions.Count == 0) return;
        var batch = BeginDeferWindowPos(positions.Count);
        foreach (var (handle, location) in positions)
        {
            if (batch == IntPtr.Zero) break;
            batch = DeferWindowPos(batch, handle.Handle, IntPtr.Zero, location.X, location.Y,
                0, 0, 0x0001 | 0x0004 | 0x0010 | 0x0100);
        }
        if (batch != IntPtr.Zero && EndDeferWindowPos(batch))
        {
            // Keep managed hit testing and the next layout in sync with native moves.
            foreach (var (handle, _) in positions) ((StageTextBox.DraftHandle)handle).SynchronizeBounds();
            return;
        }
        foreach (var (handle, location) in positions) handle.Location = location;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr BeginDeferWindowPos(int count);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr window, IntPtr insertAfter,
        int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EndDeferWindowPos(IntPtr batch);

    private void BeginTextDraftResize(Panel handle, TextDraftEdge edge, Point pointer)
    {
        if (!IsTextEditActive() || _textEditTopLeft is not { } topLeft || _textEditData is not { } data) return;
        _textDraftResize = new TextDraftResize(handle, edge, pointer, topLeft,
            new SizeF(data.LayoutSize.Width, TextDraftHeight(data)), _textDraftMinimumHeight);
        handle.Capture = true;
        UpdateTextEditorBounds();
    }

    private void ResizeTextDraft(Point pointer)
    {
        if (_textDraftResize is not { } start || _textEditData is not { } data) return;
        var worldPerPixel = _stage.ScreenLengthToWorld(1);
        var dx = (pointer.X - start.Pointer.X) * worldPerPixel / _textEditScaleX;
        var dy = (pointer.Y - start.Pointer.Y) * worldPerPixel / _textEditScaleY;
        var left = (start.Edge & TextDraftEdge.Left) != 0;
        var top = (start.Edge & TextDraftEdge.Top) != 0;
        var resizeWidth = (start.Edge & (TextDraftEdge.Left | TextDraftEdge.Right)) != 0;
        var resizeHeight = (start.Edge & (TextDraftEdge.Top | TextDraftEdge.Bottom)) != 0;
        var width = start.Size.Width;
        if (resizeWidth)
        {
            var minimum = Math.Min(start.Size.Width, Math.Max(1f,
                MinimumTextEditorWidth * worldPerPixel / _textEditScaleX));
            width = Math.Clamp(start.Size.Width + (left ? -dx : dx),
                minimum, TextGeometry.MaximumLayoutDimension);
        }
        var minimumHeight = resizeHeight && dy != 0
            ? Math.Clamp(start.Size.Height + (top ? -dy : dy), 1f, TextGeometry.MaximumLayoutDimension)
            : start.MinimumHeight;
        if (width != data.LayoutSize.Width || minimumHeight != _textDraftMinimumHeight)
        {
            try
            {
                data = TextGeometry.NormalizeForAuthoring(data with
                {
                    LayoutSize = new SizeF(width, data.LayoutSize.Height),
                    MinimumLayoutHeight = minimumHeight
                });
            }
            catch (ArgumentException)
            {
                // The new width would wrap the content beyond the supported height.
                return;
            }
            _textEditData = data;
            _textDraftMinimumHeight = minimumHeight;
            if (resizeHeight && dy != 0) _textDraftAwaitingInput = false;
        }

        _textEditTopLeft = OffsetTextEditorWorld(start.TopLeft,
            left ? (start.Size.Width - width) * _textEditScaleX : 0,
            top ? (start.Size.Height - TextDraftHeight(data)) * _textEditScaleY : 0);
        UpdateTextEditorBounds();
    }

    private void QueueTextDraftResize(Point pointer)
    {
        if (_textDraftResize is null) return;
        _textDraftPendingResizePointer = pointer;
        if (!_textDraftResizeTimer.Enabled) _textDraftResizeTimer.Start();
    }

    private PointF OffsetTextEditorWorld(PointF origin, float horizontal, float vertical)
    {
        // The native editor stays screen-aligned when the canvas is rotated.
        var cos = MathF.Cos(_stage.CanvasRotation);
        var sin = MathF.Sin(_stage.CanvasRotation);
        return new PointF(
            origin.X + horizontal * cos + vertical * sin,
            origin.Y - horizontal * sin + vertical * cos);
    }

    private void EndTextDraftResize()
    {
        var resize = _textDraftResize;
        if (resize is not null && _textDraftPendingResizePointer is { } pointer) ResizeTextDraft(pointer);
        _textDraftPendingResizePointer = null;
        _textDraftResizeTimer.Stop();
        _textDraftResize = null;
        if (resize is not null) resize.Handle.Capture = false;
        if (resize is not null
            && (resize.Edge & (TextDraftEdge.Top | TextDraftEdge.Bottom)) != 0
            && _textEditData is { } data)
        {
            // Height is a drag preview. On release, use the content height at
            // the final wrapping width instead of persisting the empty space.
            _textEditData = TextGeometry.NormalizeForAuthoring(data with { MinimumLayoutHeight = 0 });
            _textDraftMinimumHeight = 0;
            UpdateTextEditorBounds();
        }
    }

    private void ClearTextDraftResize()
    {
        EndTextDraftResize();
        _textDraftAwaitingInput = false;
        _textDraftMinimumHeight = 0;
        _textDraftFrame.Visible = false;
        foreach (var (handle, _) in _textDraftHandles) handle.Visible = false;
    }
}
