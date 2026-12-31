using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class TimelineStrip
{
    private bool _workbenchDock;
    private Control? _rightDock;
    private int _resizeStartHeight;
    private int _resizeStartScreenY;
    private int _resizeMaximumHeight;
    private int? _pendingDockHeight;
    private bool _dockLayoutQueued;
    private Bitmap? _resizeHeaderImage;
    private Control[] _resizeHeaderControls = [];
    private ResizePreviewWindow? _resizePreview;
    private bool _applyingDockBounds;
    private Region? _resizePreviewClip;
    private Region? _regionBeforeResize;

    private int DockInset => _workbenchDock ? Theme.WorkbenchGap : 0;
    private Rectangle DockContentBounds => GetDockContentBounds(ClientSize);

    private Rectangle GetDockContentBounds(Size size)
    {
        var inset = DockInset;
        // The inspector owns the shared seam while open, including during its slide animation.
        var rightInset = _rightDock is { Visible: true } dock ? Math.Max(0, inset - dock.Width) : inset;
        return new Rectangle(inset, inset, Math.Max(0, size.Width - inset - rightInset), Math.Max(0, size.Height - inset * 2));
    }

    internal int ContentHeight => DockContentBounds.Height;
    internal bool HeightResizeActive => _draggingHeightResize;
    internal Func<bool>? CanStartHeightResize { get; set; }
    internal Func<int>? MaximumContentHeight { get; set; }
    internal event EventHandler? HeightResizeStarted;
    internal event Action? HeightResizeApplied;
    internal event Action<bool>? HeightResizeCompleted;

    internal void DockToWorkbench(Control? rightDock = null)
    {
        _workbenchDock = true;
        _rightDock = rightDock;
        Dock = DockStyle.Bottom;
        SetDockMinimumSize(MinimumSize);
    }

    internal void SetContentHeight(int height)
    {
        var dockHeight = Math.Max(0, height) + DockInset * 2;
        if (Height == dockHeight) return;
        if (_draggingHeightResize)
        {
            // Deliver one native move/size so the bottom stays fixed even between layout messages.
            _applyingDockBounds = true;
            try { SetBounds(Left, Bottom - dockHeight, Width, dockHeight); }
            finally { _applyingDockBounds = false; }
        }
        else Height = dockHeight;
    }

    internal void SetDockMinimumSize(Size contentMinimum) =>
        MinimumSize = new Size(contentMinimum.Width, contentMinimum.Height == 0 ? 0 : contentMinimum.Height + DockInset * 2);

    internal void BeginHeightResize(int screenY)
    {
        if (!_workbenchDock || HeightResizeActive || !IsHandleCreated || !Visible || ContentHeight == 0
            || CanStartHeightResize?.Invoke() == false) return;
        _resizeStartHeight = ContentHeight;
        _resizeStartScreenY = screenY;
        _resizeMaximumHeight = Math.Max(MinimumDockContentHeight,
            MaximumContentHeight?.Invoke() ?? (Parent?.ClientSize.Height ?? 720) - DockInset * 2 - 148);
        BeginHeightResizeLayout();
        Capture = true;
        Cursor = Cursors.SizeNS;
        HeightResizeStarted?.Invoke(this, EventArgs.Empty);
        BeginResizePreview();
        if (_resizePreview is null) Invalidate(DockGripBounds);
    }

    private int MinimumDockContentHeight => Math.Max(0, MinimumSize.Height - DockInset * 2);

    internal void UpdateHeightResize(int screenY)
    {
        if (!HeightResizeActive) return;
        _pendingDockHeight = Math.Clamp(_resizeStartHeight - (screenY - _resizeStartScreenY),
            MinimumDockContentHeight, _resizeMaximumHeight);
        if (_dockLayoutQueued) return;
        _dockLayoutQueued = true;
        BeginInvoke(() =>
        {
            _dockLayoutQueued = false;
            ApplyPendingHeight();
        });
    }

    private bool ApplyPendingHeight()
    {
        if (_pendingDockHeight is not { } height) return false;
        _pendingDockHeight = null;
        if (height == ContentHeight) return false;
        var previewFailed = _resizePreview is not null && !PresentResizePreview(height);
        SetContentHeight(height);
        if (previewFailed) ReleaseResizePreview();
        HeightResizeApplied?.Invoke();
        if (_resizePreview is null) Update();
        return true;
    }

    internal bool EndHeightResize(bool canceled)
    {
        if (!HeightResizeActive) return false;
        if (canceled) _pendingDockHeight = _resizeStartHeight;
        ApplyPendingHeight();
        _draggingHeightResize = false;
        Cursor = BlackArrowCursor;
        ReleaseResizePreview();
        if (Capture) Capture = false;
        Invalidate(DockGripBounds);
        HeightResizeCompleted?.Invoke(!canceled && ContentHeight != _resizeStartHeight);
        return true;
    }

    private void BeginResizePreview()
    {
        // The live audio viewport is bottom-aligned and resizes independently of the pinned header.
        if (_showAudio && _sceneDefinition is not null && !_shotFilterActive) return;
        if (FindForm() is not { IsHandleCreated: true } owner || ClientSize.Width <= 0) return;
        if (!TryCaptureResizeHeader()) return;
        var previewHeight = Math.Max(ClientSize.Height, _resizeMaximumHeight + DockInset * 2);
        _resizePreview = new ResizePreviewWindow(owner.Handle, new Size(ClientSize.Width, previewHeight));
        if (!PresentResizePreview(ContentHeight))
        {
            ReleaseResizePreview();
            return;
        }

        // Preserve capture and docking while the preview supplies all visible timeline pixels.
        _regionBeforeResize = Region?.Clone();
        _resizePreviewClip = new Region(Rectangle.Empty);
        Region = _resizePreviewClip;
        // The clipped header controls do not move relative to one another.
        // Lay them out once when the live window becomes visible again.
        SuspendLayout();
    }

    protected override void OnInvalidated(InvalidateEventArgs e)
    {
        if (!_invalidatingPlayhead) ClearPlayheadStrips();
        // ResizeRedraw invalidates the entire hidden control on every SetBounds. Only
        // independent changes (playhead, selection, edits, etc.) affect retained pixels.
        if (!_applyingDockBounds && _resizePreview is { } preview)
            preview.DirtyTop = Math.Min(preview.DirtyTop, e.InvalidRect.Top);
        base.OnInvalidated(e);
    }

    private bool PresentResizePreview(int contentHeight)
    {
        var preview = _resizePreview!;
        var size = new Size(ClientSize.Width, contentHeight + DockInset * 2);
        var bottom = PointToScreen(new Point(0, ClientSize.Height));
        var screenBounds = new Rectangle(new Point(bottom.X, bottom.Y - size.Height), size);
        var layout = CreateLayout(GetDockContentBounds(size));
        var previousFirstTrack = _firstVisibleTrack;
        ClampResizeTrackScroll(layout);

        // The DIB moves with the top edge. Repaint from the earlier scrollbar position
        // through the bottom, including the antialiased end of the playhead.
        var scrollEdge = Math.Max(0, layout.ScrollTop - 2);
        var top = Math.Min(preview.DirtyTop, scrollEdge);
        if (previousFirstTrack != _firstVisibleTrack || MotionParentingColumnWidth != 0 || VisibleTrackCount() == 0)
            top = Math.Min(top, layout.RowTop - 1);
        preview.DirtyTop = scrollEdge;
        var paintBounds = Rectangle.FromLTRB(0, Math.Max(0, top), size.Width, size.Height);
        return preview.Present(screenBounds, paintBounds, this);
    }

    private bool TryCaptureResizeHeader()
    {
        // The header's child windows are copied into the same frame as the freshly drawn grid.
        var controls = Controls.Cast<Control>().Where(control => control.Visible && control.IsHandleCreated
            && control.Width > 0 && control.Height > 0).ToArray();
        if (controls.Length == 0) return true;
        var bitmap = new Bitmap(ClientSize.Width, controls.Max(control => control.Bottom));
        try
        {
            using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Theme.Panel);
            foreach (var control in controls) control.DrawToBitmap(bitmap, control.Bounds);
        }
        catch (Exception exception) when (exception is ArgumentException or ExternalException)
        {
            bitmap.Dispose();
            return false;
        }

        _resizeHeaderImage = bitmap;
        _resizeHeaderControls = controls;
        return true;
    }

    private bool IsHeaderControlDrawn(Control control) =>
        _resizeHeaderImage is null ? control.Visible : Array.IndexOf(_resizeHeaderControls, control) >= 0;

    private void PaintResizeHeader(Graphics graphics)
    {
        if (_resizeHeaderImage is not { } image) return;
        foreach (var control in _resizeHeaderControls)
        {
            var bounds = Rectangle.Intersect(control.Bounds, new Rectangle(Point.Empty, image.Size));
            if (bounds.Width > 0 && bounds.Height > 0 && graphics.IsVisible(bounds))
                graphics.DrawImage(image, bounds, bounds, GraphicsUnit.Pixel);
        }
    }

    private void ReleaseResizePreview()
    {
        var preview = _resizePreview;
        if (preview is null) return;
        _resizePreview = null;
        _resizeHeaderImage?.Dispose();
        _resizeHeaderImage = null;
        _resizeHeaderControls = [];
        try
        {
            if (_resizePreviewClip is null) return;
            ResumeLayout(performLayout: false);
            Region = _regionBeforeResize;
            _resizePreviewClip = null;
            _regionBeforeResize = null;
            if (Disposing || IsDisposed || !IsHandleCreated || !Visible) return;
            _headerLayoutKey = null;
            LayoutHeaderControls(CreateLayout(), IsOnionSkinControlsAvailable());
            Invalidate(invalidateChildren: true);
            Update();
            foreach (Control control in Controls)
            {
                if (control.Visible) control.Update();
            }
        }
        finally
        {
            preview.Dispose();
        }
    }

    // Include the empty strip above the tabs so tightening the inset keeps the grip easy to hit.
    private Rectangle DockGripBounds => _workbenchDock
        ? new Rectangle(0, 0, ClientSize.Width, Math.Min(ScaleTimelineMetric(7), TabGroupTop + ScaleTimelineMetric(3)))
        : Rectangle.Empty;

    private bool IsOverDockGrip(Point location) => DockGripBounds.Contains(location);

    private void DrawDockFrame(Graphics graphics, Rectangle bounds, Rectangle content)
    {
        if (!_workbenchDock) return;
        using var surround = new SolidBrush(Theme.App);
        var state = graphics.Save();
        graphics.ExcludeClip(content);
        FillAlignedRectangle(graphics, surround, bounds);
        graphics.Restore(state);
        if (content.Width == 0 || content.Height == 0) return;
        if (!graphics.IsVisible(new Rectangle(0, 0, bounds.Width, content.Top))) return;

        var scale = DeviceDpi / 96f;
        var diameter = Math.Min(2 * scale, DockInset);
        var color = SystemInformation.HighContrast ? SystemColors.ControlText
            : HeightResizeActive ? Theme.Accent : Theme.ControlOutline;
        using var dots = new SolidBrush(color);
        for (var index = -1; index <= 1; index++)
        {
            graphics.FillEllipse(dots, bounds.Width / 2f + index * 5 * scale - diameter / 2f,
                (DockInset - diameter) / 2f, diameter, diameter);
        }
    }

    private sealed class ResizePreviewWindow : NativeWindow, IDisposable
    {
        private const int Popup = unchecked((int)0x80000000);
        private const int LayeredToolWindow = 0x080800A0; // NoActivate, Layered, ToolWindow, Transparent
        private const uint Opaque = 4;
        private const int ShowWithoutActivation = 4;
        private readonly Size _capacity;
        private readonly IntPtr _dc;
        private readonly IntPtr _dib;
        private readonly IntPtr _originalBitmap;
        private readonly Graphics? _graphics;
        private bool _shown;
        internal int DirtyTop { get; set; }

        internal ResizePreviewWindow(IntPtr owner, Size capacity)
        {
            _capacity = capacity;
            _dc = CreateCompatibleDC(IntPtr.Zero);
            if (_dc == IntPtr.Zero) return;
            var info = new BitmapInfoHeader
            {
                Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = capacity.Width, Height = -capacity.Height,
                Planes = 1, BitCount = 32
            };
            _dib = CreateDIBSection(_dc, ref info, 0, out _, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero) return;
            _originalBitmap = SelectObject(_dc, _dib);
            if (_originalBitmap == IntPtr.Zero || _originalBitmap == new IntPtr(-1)) return;

            try
            {
                // TextRenderer can use this DC directly instead of copying an image-backed
                // Graphics into a temporary GDI surface for every label.
                _graphics = Graphics.FromHdc(_dc);
                CreateHandle(new CreateParams
                {
                    Parent = owner, Style = Popup, ExStyle = LayeredToolWindow, Width = 1, Height = 1
                });
            }
            catch (Exception exception) when (exception is ArgumentException or ExternalException or System.ComponentModel.Win32Exception)
            {
                // The normal dock remains available if Windows cannot create the preview.
            }
        }

        internal bool Present(Rectangle screenBounds, Rectangle paintBounds, TimelineStrip timeline)
        {
            if (Handle == IntPtr.Zero || _graphics is null
                || screenBounds.Width != _capacity.Width || screenBounds.Height > _capacity.Height) return false;

            _graphics.SetClip(paintBounds);
            timeline.PaintTimeline(_graphics, paintBounds, new Rectangle(Point.Empty, screenBounds.Size), preview: true);
            _graphics.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
            var destination = screenBounds.Location;
            var size = screenBounds.Size;
            var source = Point.Empty;
            if (!UpdateLayeredWindow(Handle, IntPtr.Zero, ref destination, ref size, _dc, ref source, 0, IntPtr.Zero, Opaque))
                return false;
            if (!_shown)
            {
                ShowWindow(Handle, ShowWithoutActivation);
                _shown = true;
            }
            return true;
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
            _graphics?.Dispose();
            if (_originalBitmap != IntPtr.Zero && _originalBitmap != new IntPtr(-1)) SelectObject(_dc, _originalBitmap);
            if (_dib != IntPtr.Zero) DeleteObject(_dib);
            if (_dc != IntPtr.Zero) DeleteDC(_dc);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            internal uint Size;
            internal int Width;
            internal int Height;
            internal ushort Planes;
            internal ushort BitCount;
            internal uint Compression;
            internal uint ImageSize;
            internal int XPelsPerMeter;
            internal int YPelsPerMeter;
            internal uint ColorsUsed;
            internal uint ColorsImportant;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr dc);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage,
            out IntPtr pixels, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr dc, IntPtr value);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr value);

        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        [DllImport("user32.dll")]
        private static extern bool UpdateLayeredWindow(IntPtr window, IntPtr destinationDc, ref Point destination,
            ref Size size, IntPtr sourceDc, ref Point source, int colorKey, IntPtr blend, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);
    }
}
