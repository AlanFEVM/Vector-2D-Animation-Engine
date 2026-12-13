using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed class StageTextBox : RichTextBox
{
    private const int SetFocusMessage = 0x0007;
    private const int KillFocusMessage = 0x0008;
    private const int SetFontMessage = 0x0030;
    private const int SetMargins = 0x00D3;
    private const int ScrollCaret = 0x00B7;
    private const int PasteMessage = 0x0302;
    private const int GetOleInterface = 0x043C;
    private const int RequestResize = 0x0441;
    private const int GetScrollPosition = 0x04DD;
    private const int SetScrollPosition = 0x04DE;
    private const int SetLanguageOptions = 0x0478;
    private const int GetLanguageOptions = 0x0479;
    private const int AutomaticFont = 0x0002;
    private const int SetParagraphFormat = 0x0447;
    private const int SetOptions = 0x044D;
    private const int AndOptions = 3;
    private const int AutoWordSelectionOption = 1;
    private const int SuspendUndo = -9999995;
    private const int ResumeUndo = -9999994;
    private IntPtr _caretBitmap;
    private TextObjectData? _presentedFormatting;
    private int _presentedRgb;
    private bool _caretRefreshQueued;
    private int _requestedContentHeight;
    private int _visualUpdateDepth;
    private ITextDocument? _visualUpdateDocument;
    private bool _applyingFormatting;

    internal void BeginVisualUpdate()
    {
        if (_visualUpdateDepth++ != 0 || !IsHandleCreated || !Visible) return;
        var document = GetTextDocument();
        if (document is null) return;
        // TOM freezes drawing while retaining WS_VISIBLE. WM_SETREDRAW removes
        // that style and exposes the parent surface during every resize update.
        if (document.Freeze(out _) >= 0) _visualUpdateDocument = document;
        else Marshal.ReleaseComObject(document);
    }

    internal void EndVisualUpdate()
    {
        if (--_visualUpdateDepth != 0 || _visualUpdateDocument is not { } document) return;
        _visualUpdateDocument = null;
        try { document.Unfreeze(out _); }
        finally { Marshal.ReleaseComObject(document); }
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // RichEdit's automatic font binding can replace the selected family on typing.
        // Use the document font for both new input and reopened text.
        var options = SendMessage(Handle, GetLanguageOptions, IntPtr.Zero, IntPtr.Zero);
        SendMessage(Handle, SetLanguageOptions, IntPtr.Zero,
            new IntPtr(options.ToInt64() & ~AutomaticFont));
        SendMessage(Handle, SetOptions, new IntPtr(AndOptions), new IntPtr(~AutoWordSelectionOption));
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == PasteMessage)
        {
            try
            {
                var content = Clipboard.GetText().Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                if (content.Length > 0 && TextLength - SelectionLength + content.Length <= MaxLength)
                    SelectedText = content;
            }
            catch (ExternalException exception)
            {
                AppLog.Error("Unable to paste into the text editor", exception);
            }
            return;
        }
        base.WndProc(ref message);
        if (message.Msg is 0x000F or 0x0317 or 0x0318) // WM_PAINT, WM_PRINT, WM_PRINTCLIENT
        {
            if (message.Msg == 0x000F)
            {
                using var graphics = CreateGraphics();
                DrawLayoutBorder(graphics);
            }
            else if (message.WParam != IntPtr.Zero)
            {
                using var graphics = Graphics.FromHdc(message.WParam);
                DrawLayoutBorder(graphics);
            }
        }
        if (message.Msg is SetFocusMessage or SetFontMessage && Focused)
            UseHighContrastCaret();
        else if (message.Msg == KillFocusMessage)
            ReleaseCaretBitmap();
        else if (message.Msg is 0x000F or 0x0005 or 0x0102 && Focused) // Paint, size or character input.
            FitCaretToFrame();
    }

    private void DrawLayoutBorder(Graphics graphics)
    {
        if (Parent is not DraftFrame frame || frame.Width < 1 || frame.Height < 1) return;
        // The native viewport can extend past the logical layout for the caret.
        // Draw inside the shared layout edge without adding text padding.
        using var pen = new Pen(Theme.Accent);
        graphics.DrawRectangle(pen, 0, 0, frame.ClientSize.Width - 1, frame.ClientSize.Height - 1);
    }

    internal void ResetTextFormatting() => _presentedFormatting = null;

    protected override void OnSelectionChanged(EventArgs e)
    {
        if (!_applyingFormatting) base.OnSelectionChanged(e);
    }

    internal void ApplyTextFormatting(TextObjectData data, Color color, Font? font = null)
    {
        var rgb = color.ToArgb() & 0xFFFFFF;
        if (font is null && _presentedRgb == rgb && _presentedFormatting is { } previous
            && previous.Alignment == data.Alignment
            && (previous.Content == data.Content || data.ColorRanges is null && data.ParagraphAlignments is null)
            && previous.ParagraphAlignments == data.ParagraphAlignments && previous.ColorRanges == data.ColorRanges)
            return;

        var start = SelectionStart;
        var length = SelectionLength;
        var document = GetTextDocument();
        // The draft owns formatting. Keep native undo entries for user text edits only.
        var undoSuspended = document?.Undo(SuspendUndo, IntPtr.Zero) >= 0;
        _applyingFormatting = true;
        try
        {
            if (font is not null) Font = font;
            SelectAll();
            if (font is not null) SelectionFont = font;
            // The Stage uses GDI+ font line metrics. RichEdit's automatic line spacing
            // also includes script fallback metrics and can be much taller for the same font.
            var paragraph = new ParagraphFormat
            {
                Size = Marshal.SizeOf<ParagraphFormat>(),
                Mask = 0x000001C0, // PFM_SPACEBEFORE | PFM_SPACEAFTER | PFM_LINESPACING
                LineSpacing = Math.Max(1, (int)MathF.Round(Font.GetHeight(DeviceDpi) * 1440f / DeviceDpi)),
                LineSpacingRule = 4 // Exact spacing in twips.
            };
            SendMessage(Handle, SetParagraphFormat, IntPtr.Zero, ref paragraph);
            SelectionColor = EditorTextColor(rgb);
            SelectionAlignment = ToHorizontalAlignment(data.Alignment);
            if (data.ColorRanges is { } colors)
            {
                foreach (var range in colors)
                {
                    Select(range.Start, range.Length);
                    SelectionColor = EditorTextColor(range.Rgb);
                }
            }
            if (data.ParagraphAlignments is { } paragraphs)
            {
                foreach (var (position, alignment) in paragraphs)
                {
                    Select(position, 0);
                    SelectionAlignment = ToHorizontalAlignment(alignment);
                }
            }
            _presentedFormatting = data;
            _presentedRgb = rgb;
        }
        finally
        {
            try
            {
                Select(start, length);
            }
            finally
            {
                _applyingFormatting = false;
                if (document is not null)
                {
                    if (undoSuspended) document.Undo(ResumeUndo, IntPtr.Zero);
                    Marshal.ReleaseComObject(document);
                }
            }
        }
    }

    private static Color EditorTextColor(int rgb) =>
        Theme.ReadableText(Color.White, Color.FromArgb(rgb | unchecked((int)0xFF000000)));

    private ITextDocument? GetTextDocument()
    {
        SendMessage(Handle, GetOleInterface, IntPtr.Zero, out var richEditOle);
        if (richEditOle == IntPtr.Zero) return null;
        try
        {
            var document = Marshal.GetUniqueObjectForIUnknown(richEditOle);
            if (document is ITextDocument textDocument) return textDocument;
            Marshal.ReleaseComObject(document);
            return null;
        }
        finally
        {
            Marshal.Release(richEditOle);
        }
    }

    [ComImport, Guid("8CC497C0-A1DF-11CE-8098-00AA0047BE5D")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface ITextDocument
    {
        // These unused slots keep Undo at its native TOM interface position.
        void GetName();
        void GetSelection();
        void GetStoryCount();
        void GetStoryRanges();
        void GetSaved();
        void SetSaved();
        void GetDefaultTabStop();
        void SetDefaultTabStop();
        void New();
        void Open();
        void Save();
        [PreserveSig]
        int Freeze(out int count);
        [PreserveSig]
        int Unfreeze(out int count);
        void BeginEditCollection();
        void EndEditCollection();

        [PreserveSig]
        int Undo(int count, IntPtr undone);
    }

    private static HorizontalAlignment ToHorizontalAlignment(TextHorizontalAlignment alignment) => alignment switch
    {
        TextHorizontalAlignment.Center => HorizontalAlignment.Center,
        TextHorizontalAlignment.Right => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left
    };

    internal int MinimumVisibleCaretHeight
    {
        get
        {
            if (!Focused) return 0;
            var caret = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
            return GetGUIThreadInfo(GetCurrentThreadId(), ref caret) && caret.Caret == Handle
                ? caret.CaretBounds.Bottom
                : 0;
        }
    }

    internal int OneLineHeight => (int)MathF.Ceiling(Font.GetHeight(DeviceDpi)) + LogicalToDeviceUnits(4);

    private void UseHighContrastCaret()
    {
        var caret = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(GetCurrentThreadId(), ref caret) || caret.Caret != Handle) return;
        var visibleSize = Parent?.ClientSize ?? ClientSize;
        var height = Math.Max(1, Math.Min(caret.CaretBounds.Bottom - caret.CaretBounds.Top,
            visibleSize.Height - caret.CaretBounds.Top));
        var width = Math.Max(2, SystemInformation.CaretWidth);

        // The default caret inverts the background, so it almost disappears on
        // mid-gray. Toggling only the high bit changes each channel by 128 on
        // any background and keeps the native caret's position and blink.
        using var mask = new Bitmap(width, height);
        using (var graphics = Graphics.FromImage(mask))
            graphics.Clear(Color.FromArgb(128, 128, 128));
        var bitmap = mask.GetHbitmap();
        if (!CreateCaret(Handle, bitmap, 0, 0))
        {
            DeleteObject(bitmap);
            return;
        }
        ReleaseCaretBitmap();
        _caretBitmap = bitmap;
        SetCaretPos(Math.Clamp(caret.CaretBounds.Left, 0, Math.Max(0, visibleSize.Width - width)),
            caret.CaretBounds.Top);
        if ((caret.Flags & 1) != 0) ShowCaret(Handle);
    }

    private void ReleaseCaretBitmap()
    {
        if (_caretBitmap == IntPtr.Zero) return;
        DeleteObject(_caretBitmap);
        _caretBitmap = IntPtr.Zero;
    }

    private void FitCaretToFrame()
    {
        var caret = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        var visibleSize = Parent?.ClientSize ?? ClientSize;
        if (GetGUIThreadInfo(GetCurrentThreadId(), ref caret) && caret.Caret == Handle
            && (caret.CaretBounds.Bottom > visibleSize.Height
                || caret.CaretBounds.Left + Math.Max(2, SystemInformation.CaretWidth) > visibleSize.Width))
            UseHighContrastCaret();
    }

    internal void AlignTextToLayout()
    {
        // A multiline EDIT otherwise adds font-dependent margins (which grow
        // with large fonts). The vector layout starts at the layout edge.
        SendMessage(Handle, SetMargins, new IntPtr(3), IntPtr.Zero);
    }

    internal int MeasureContentHeight()
    {
        // RichEdit measures wrapped lines and fallback fonts using the actual formatting width.
        _requestedContentHeight = 0;
        SendMessage(Handle, RequestResize, IntPtr.Zero, IntPtr.Zero);
        return Math.Max(OneLineHeight, _requestedContentHeight);
    }

    protected override void OnContentsResized(ContentsResizedEventArgs e)
    {
        _requestedContentHeight = e.NewRectangle.Height;
        // RichEdit can finish wrapping after TextChanged returns. Grow only its
        // internal viewport at that point, keeping the visible layout frame fixed.
        if (Parent is DraftFrame && Visible && _requestedContentHeight > Height)
        {
            Height = Math.Min(_requestedContentHeight, 32_000);
            RevealFirstLine();
        }
        base.OnContentsResized(e);
    }

    internal void RevealFirstLine()
    {
        var scrollPosition = Point.Empty;
        SendMessage(Handle, GetScrollPosition, IntPtr.Zero, ref scrollPosition);
        if (scrollPosition.Y == 0) return;
        scrollPosition.Y = 0;
        SendMessage(Handle, SetScrollPosition, IntPtr.Zero, ref scrollPosition);
    }

    internal void QueueCaretRefresh()
    {
        if (_caretRefreshQueued || !Focused) return;
        _caretRefreshQueued = true;
        // TextChanged can resize the editor inside RichEdit's input message.
        // Refresh the caret after RichEdit has finished wrapping and moving the insertion point.
        BeginInvoke((Action)(() =>
        {
            _caretRefreshQueued = false;
            if (Focused && SelectionLength == 0)
            {
                SendMessage(Handle, ScrollCaret, IntPtr.Zero, IntPtr.Zero);
                FitCaretToFrame();
            }
        }));
    }

    internal sealed class DraftFrame : Panel
    {
        internal DraftFrame()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            // A change to the clipping frame may leave the native viewport size unchanged.
            foreach (Control child in Controls) child.Invalidate();
        }
    }

    internal sealed class DraftHandle : Panel
    {
        internal void SynchronizeBounds() => UpdateBounds();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) ReleaseCaretBitmap();
    }

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern bool DeleteObject(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Explicit, Size = 188)]
    private struct ParagraphFormat
    {
        [FieldOffset(0)] public int Size;
        [FieldOffset(4)] public int Mask;
        [FieldOffset(164)] public int LineSpacing;
        [FieldOffset(170)] public byte LineSpacingRule;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public NativeRect CaretBounds;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool CreateCaret(IntPtr window, IntPtr bitmap, int width, int height);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool GetCaretPos(out Point point);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetCaretPos(int x, int y);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool ShowCaret(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, out IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref Point lParam);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, ref ParagraphFormat lParam);
}
