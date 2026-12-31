using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace VectorAnimationEngine;

internal sealed partial class TimelineStrip
{
    // The ruler highlight, hover exclusion and frame chip depend on the destination
    // frame. Keep the exact painted rectangle, never a stretched or scrolled copy.
    // Everything except a playhead move / pulse invalidates these small surfaces.
    private readonly record struct StripKey(int Frame, Rectangle Bounds, long Revision,
        int FirstFrame, int FirstTrack, int Dpi, int ActiveTrack, int HoverTrack, int HoverFrame);

    private const int PlayheadPixelBudget = 1024 * 1024;
    private sealed class PlayheadStrip(StripKey key, BufferedGraphicsContext context,
        BufferedGraphics surface, bool viewport) : IDisposable
    {
        internal StripKey Key { get; } = key;
        internal BufferedGraphics Surface { get; } = surface;
        internal bool Viewport { get; } = viewport;
        internal BufferedGraphics? Composite { get; private set; }
        private BufferedGraphicsContext? _markerContext;
        internal int Area => Key.Bounds.Width * Key.Bounds.Height;
        internal int Pixels => Area * (Composite is null ? 1 : 2);
        internal float LastPulse = float.NaN;
        private IntPtr _sourceDc;

        // Only the private, immutable memory buffer can stay acquired across
        // paints. Release it before the next GDI+ operation or eviction.
        internal void EndRead()
        {
            if (_sourceDc == IntPtr.Zero) return;
            Composite!.Graphics.ReleaseHdc(_sourceDc);
            _sourceDc = IntPtr.Zero;
        }

        internal void CopyTo(IntPtr destination)
        {
            if (_sourceDc == IntPtr.Zero) _sourceDc = Composite!.Graphics.GetHdc();
            var bounds = Key.Bounds;
            const uint sourceCopy = 0x00CC0020;
            if (BitBlt(destination, bounds.X, bounds.Y, bounds.Width, bounds.Height, _sourceDc, 0, 0, sourceCopy)) return;
            EndRead();
            Composite!.Render(destination);
        }

        [DllImport("gdi32.dll")]
        private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height,
            IntPtr source, int sourceX, int sourceY, uint operation);

        internal void CreateComposite(IntPtr dc, Rectangle clip)
        {
            _markerContext = new BufferedGraphicsContext { MaximumBuffer = Key.Bounds.Size };
            try
            {
                Composite = _markerContext.Allocate(dc, Key.Bounds);
                Composite.Graphics.SetClip(clip);
                Composite.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            }
            catch
            {
                DropComposite();
                throw;
            }
        }

        internal void DropComposite()
        {
            EndRead();
            Composite?.Dispose();
            Composite = null;
            _markerContext?.Dispose();
            _markerContext = null;
            LastPulse = float.NaN;
        }

        public void Dispose()
        {
            DropComposite();
            Surface.Dispose();
            context.Dispose();
        }
    }

    private readonly List<PlayheadStrip> _playheadStrips = [];
    private int _playheadStripPixels;
    private bool _invalidatingPlayhead;
    private int _lastPulseFrame = -1;
    private int _nextPreparedTransition;
    internal long PlayheadStripHits { get; private set; }

    private void ClearPlayheadStrips()
    {
        if (_playheadStrips is not { Count: > 0 }) return;
        foreach (var strip in _playheadStrips) strip.Dispose();
        _playheadStrips.Clear();
        _playheadStripPixels = 0;
        _lastPulseFrame = -1;
        _nextPreparedTransition = 0;
    }

    private bool TryPaintPlayheadStrip(IDeviceContext window, IDeviceContext target, Rectangle dirty)
    {
        // Long seeks can dirty a wide strip or the whole horizontal viewport.
        // Keep the same pixel limits regardless of how far the playhead moved.
        if ((long)dirty.Width * dirty.Height > 262144
            || dirty.Top < HeaderHeight - 2 || _postMode || _showAudio || _shotFilterActive
            || _draggingHeightResize || _draggingLayer || _draggingGutterSplitter || _hoveringGutterSplitter
            || _draggingFrameTransform || _draggingFrameSelection || HasFrameSelection
            || _commandFeedback is not null || _layerFeedbackTargets.Length != 0
            || _gridAudioDrop.Covers(dirty.Top, dirty.Bottom) || MotionTrackRangeVisible
            || SystemInformation.HighContrast || MotionParentingColumnWidth != 0) return false;
        var layout = CreateLayout();
        bool viewport = dirty == Rectangle.FromLTRB(layout.TrackLeft, HeaderHeight, Width, Height);
        if (!dirty.IntersectsWith(layout.RulerBounds) || !dirty.IntersectsWith(layout.GridBounds)) return false;
        if ((viewport || dirty.Width > 192) && (_isPlaying || _draggingHorizontalScroll || _horizontalScrollHovered
            || _draggingPlayhead || _sceneDefinition is { Lights.Count: > 0 })) return false;
        if (!viewport && (dirty.Width * dirty.Height > 131072 || dirty.Left < layout.TrackLeft
            || dirty.Right > layout.TrackRight || dirty.Bottom != layout.RowBottom)) return false;
        // A running timer already checks animation settings on every tick.
        if (!_editingHighlightTimer.Enabled) UpdateEditingHighlightAnimation();
        var key = new StripKey(CurrentFrame, dirty, _timeline.Revision, _firstVisibleFrame,
            _firstVisibleTrack, DeviceDpi, GetActiveTrackIndex(), _hoverTrack, _hoverFrame);
        for (int i = _playheadStrips.Count - 1; i >= 0; i--)
        {
            var strip = _playheadStrips[i];
            if (strip.Key != key) continue;
            if (i != _playheadStrips.Count - 1)
            {
                _playheadStrips.RemoveAt(i);
                _playheadStrips.Add(strip);
            }
            PlayheadStripHits++;
            // Only a repeated viewport can borrow spare space for its pulse.
            // A new background takes priority over these optional copies.
            if (viewport && strip.Composite is null && _playheadStripPixels + strip.Area <= PlayheadPixelBudget)
            {
                var clip = Rectangle.Intersect(dirty, DockContentBounds);
                clip.Height = layout.RowBottom - clip.Top;
                var dc = window.GetHdc();
                try { strip.CreateComposite(dc, clip); }
                finally { window.ReleaseHdc(); }
                _playheadStripPixels += strip.Area;
            }
            Present(strip);
            if (!viewport && window is PaintEventArgs && dirty.Top == HeaderHeight && _editingHighlightTimer.Enabled)
                PrepareAdjacentPlayheadStrip(window, layout, key);
            return true;
        }

        // Each frame can have a narrow pulse and a wider seek rectangle.
        // Keep both for eight frames within the same 4 MiB pixel budget.
        var pixels = (viewport ? 1 : 2) * dirty.Width * dirty.Height;
        if (_playheadStripPixels + pixels > PlayheadPixelBudget)
        {
            foreach (var strip in _playheadStrips)
            {
                if (!strip.Viewport || strip.Composite is null) continue;
                strip.DropComposite();
                _playheadStripPixels -= strip.Area;
                if (_playheadStripPixels + pixels <= PlayheadPixelBudget) break;
            }
        }
        while (_playheadStrips.Count >= 16 || _playheadStripPixels + pixels > PlayheadPixelBudget)
        {
            _playheadStripPixels -= _playheadStrips[0].Pixels;
            _playheadStrips[0].Dispose();
            _playheadStrips.RemoveAt(0);
        }
        Present(CreatePlayheadStrip(window, key, viewport));
        return true;

        void Present(PlayheadStrip strip)
        {
            using var navigationTrace = NavigationTrace.Measure("PresentPlayhead");
            if (strip.Composite is null)
            {
                // Use the ordinary window back buffer for a scroll. Clip the
                // pulse to the content above the already painted scrollbar.
                var windowDc = window.GetHdc();
                BufferedGraphics buffer;
                try { buffer = BufferedGraphicsManager.Current.Allocate(windowDc, dirty); }
                finally { window.ReleaseHdc(); }
                using (buffer)
                {
                    strip.Surface.Render(buffer.Graphics);
                    var clip = Rectangle.Intersect(dirty, DockContentBounds);
                    clip.Height = layout.RowBottom - clip.Top;
                    buffer.Graphics.SetClip(clip);
                    buffer.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    DrawPlayheadMarker(buffer.Graphics, layout, drawLabel: false);
                    var destination = target.GetHdc();
                    try { buffer.Render(destination); }
                    finally { target.ReleaseHdc(); }
                }
                return;
            }
            // Reuse the exact pulse, including fractional pen widths. Always
            // render to this paint's DC, never to the original allocation DC.
            var pulse = EditingHighlightPulse;
            if (strip.LastPulse != pulse)
            {
                strip.EndRead();
                strip.Surface.Render(strip.Composite.Graphics);
                DrawPlayheadMarker(strip.Composite.Graphics, layout, drawLabel: false);
                strip.LastPulse = pulse;
            }
            var dc = target.GetHdc();
            try { strip.CopyTo(dc); }
            finally { target.ReleaseHdc(); }
        }
    }

    // Short, stationary timelines already repaint the animated marker. Prepare
    // at most one exact adjacent seek background after a repeated pulse. Do
    // not advance the editor's frame, post messages or evict demand entries.
    private void PrepareAdjacentPlayheadStrip(IDeviceContext window, TimelineLayout layout, StripKey pulse)
    {
        var count = _knownFrameCount;
        if (count is < 2 or > 8 || StartFrame != 0 || EndFrame != count - 1
            || _firstVisibleFrame != 0 || _nextPreparedTransition >= (count <= 5 ? 2 * count : count)
            || _playheadStrips.Count >= 16 || _isPlaying || IsScrubbingPlayhead
            || _sceneDefinition is { Lights.Count: > 0 } // Visibility is evaluated at the real playhead.
            || pulse.HoverTrack >= 0 || pulse.HoverFrame >= 0 || MouseButtons != MouseButtons.None
            || count > VisibleFrameCapacity(layout) || TryGetOnionSkinRange(out _, out _, out var enabled) && enabled)
            return;
        if (_lastPulseFrame != pulse.Frame)
        {
            _lastPulseFrame = pulse.Frame;
            return;
        }

        // Separate strip keys for forward/backward moves and narrow pulses.
        // A reverse set fits alongside the other two sets up to five frames.
        var step = _nextPreparedTransition++;
        var frame = step % count;
        var from = (frame + (step < count ? count - 1 : 1)) % count;
        var area = CursorTimeArea(layout);
        if (!CursorTimeBoundsInArea(area, pulse.Frame).IsEmpty || !CursorTimeBoundsInArea(area, frame).IsEmpty
            || !CursorTimeBoundsInArea(area, from).IsEmpty) return;
        var previous = RulerFrameBounds(layout, from);
        var next = RulerFrameBounds(layout, frame);
        if (!previous.IntersectsWith(next)) return;
        var dirty = Rectangle.Union(previous, next);
        dirty.Height = layout.RowBottom - dirty.Top;
        var pixels = (long)dirty.Width * dirty.Height;
        if (dirty.Width > 192 || pixels > 131072 || _playheadStripPixels + 2 * pixels > PlayheadPixelBudget
            || dirty.Top < HeaderHeight - 2 || dirty.Left < layout.TrackLeft || dirty.Right > layout.TrackRight
            || _gridAudioDrop.Covers(dirty.Top, dirty.Bottom)) return;
        var key = pulse with { Frame = frame, Bounds = dirty };
        foreach (var strip in _playheadStrips)
            if (strip.Key == key) return;
        CreatePlayheadStrip(window, key);
    }

    private PlayheadStrip CreatePlayheadStrip(IDeviceContext window, StripKey key, bool viewport = false)
    {
        var dirty = key.Bounds;
        var context = new BufferedGraphicsContext { MaximumBuffer = dirty.Size };
        PlayheadStrip? strip = null;
        try
        {
            // BufferedGraphics.Render copies into the destination DC's local
            // coordinates. Match the translated window buffer pixel for pixel.
            var dc = window.GetHdc();
            try
            {
                strip = new PlayheadStrip(key, context, context.Allocate(dc, new Rectangle(Point.Empty, dirty.Size)), viewport);
                if (!viewport) strip.CreateComposite(dc, dirty);
            }
            finally { window.ReleaseHdc(); }
            var graphics = strip.Surface.Graphics;
            graphics.TranslateTransform(-dirty.X, -dirty.Y);
            graphics.SetClip(dirty);
            PaintTimelineLayers(graphics, dirty, ClientRectangle, preview: false, retainedFrame: key.Frame);
            _playheadStrips.Add(strip);
            _playheadStripPixels += strip.Pixels;
            return strip;
        }
        catch
        {
            if (strip is null) context.Dispose();
            else strip.Dispose();
            throw;
        }
    }
}
