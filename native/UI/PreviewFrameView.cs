using System.Drawing.Imaging;
using Vortice.Direct2D1;
using Vortice.DXGI;
using D2DPixelFormat = Vortice.DCommon.PixelFormat;
using D2DAlpha = Vortice.DCommon.AlphaMode;
using SizeI = Vortice.Mathematics.SizeI;

namespace VectorAnimationEngine;

// The player owns the source frame. Keep one reusable GPU upload for zooming
// large images, including repaints while paused and full-screen changes.
internal sealed class PreviewFrameView : Control
{
    private ID2D1Factory1? _factory;
    private StageGpuDevice? _device;
    private ID2D1Bitmap? _upload;
    private bool _hardwareFailed;
    private bool _dirty;
    private Bitmap? _image;

    internal PreviewFrameView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
        TabStop = false;
        BackColor = Color.Black;
    }

    internal Bitmap? Image
    {
        get => _image;
        set
        {
            if (_image?.Size != value?.Size)
            {
                _upload?.Dispose();
                _upload = null;
            }
            _image = value;
            _dirty = true;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_image is { } frame && Width > 0 && Height > 0)
        {
            var scale = Math.Min((float)Width / frame.Width, (float)Height / frame.Height);
            var w = Math.Max(1, (int)(frame.Width * scale));
            var h = Math.Max(1, (int)(frame.Height * scale));
            var destination = new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);
            if (!TryPresent(frame, destination))
            {
                e.Graphics.Clear(BackColor);
                e.Graphics.DrawImage(frame, destination);
            }
        }
        else e.Graphics.Clear(BackColor);
        base.OnPaint(e);
    }

    private bool TryPresent(Bitmap frame, Rectangle destination)
    {
        if (_hardwareFailed) return false;
        try
        {
            if (_device is null)
            {
                _factory ??= D2D1.D2D1CreateFactory<ID2D1Factory1>(FactoryType.SingleThreaded, DebugLevel.None);
                _device = StageGpuDevice.TryCreate(Handle, ClientSize, _factory);
                if (_device is null)
                {
                    _hardwareFailed = true;
                    return false;
                }
            }
            else _device.Resize(ClientSize);
            var context = _device.Context;
            if (_dirty || _upload is null)
            {
                // Cached frames already own a pinned PArgb buffer. GDI+ may make
                // a full staging copy if asked to lock a caller-owned bitmap.
                var buffer = frame.Tag as PreviewFrameCache.FrameBuffer;
                var data = buffer is null ? frame.LockBits(new Rectangle(Point.Empty, frame.Size),
                    ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb) : null;
                try
                {
                    var pitch = checked((uint)(data?.Stride ?? frame.Width * 4));
                    var source = data?.Scan0 ?? buffer!.Address;
                    if (_upload is null)
                        _upload = context.CreateBitmap(new SizeI(frame.Width, frame.Height), source, pitch,
                            new BitmapProperties(new D2DPixelFormat(Format.B8G8R8A8_UNorm, D2DAlpha.Premultiplied), 96, 96));
                    else _upload.CopyFromMemory(source, pitch).CheckError();
                    _dirty = false;
                }
                finally { if (data is not null) frame.UnlockBits(data); }
            }
            var black = new Vortice.Mathematics.Color(0, 0, 0, 255);
            context.BeginDraw();
            context.Clear(in black);
            context.DrawBitmap(_upload, new Vortice.RawRectF(destination.Left, destination.Top,
                destination.Right, destination.Bottom), 1, destination.Width < frame.Width
                ? InterpolationMode.HighQualityCubic : InterpolationMode.Linear, null, null);
            context.EndDraw().CheckError();
            _device.Present();
            return true;
        }
        catch (Exception ex)
        {
            ReleaseTarget();
            _hardwareFailed = true;
            // A window previously bound to a flip-model swap chain needs a
            // fresh handle before it can reliably display GDI+ output again.
            BeginInvoke((Action)(() => { if (!IsDisposed && IsHandleCreated) RecreateHandle(); }));
            AppLog.Warn($"V2D Player using GDI+ presentation: {ex.Message}");
            return false;
        }
    }

    private void ReleaseTarget()
    {
        _upload?.Dispose();
        _upload = null;
        _device?.Dispose();
        _device = null;
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        ReleaseTarget();
        _factory?.Dispose();
        _factory = null;
        base.OnHandleDestroyed(e);
    }
}
