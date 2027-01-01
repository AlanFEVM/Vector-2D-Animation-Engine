using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

// Keep the preview on the same integer-frame simulation used by the document.
internal sealed class McParticlePreview : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private readonly Stopwatch _clock = new();
    private McParticleSimulation? _simulation;
    private Bitmap? _source;
    private McParticleSettings _settings = new();
    private float _fps;
    private int _age;

    internal McParticlePreview()
    {
        DoubleBuffered = ResizeRedraw = true;
        TabStop = false;
        AccessibleRole = AccessibleRole.Graphic;
        _timer.Tick += (_, _) =>
        {
            var age = Age();
            if (_age == age) return;
            _age = age;
            Invalidate();
        };
    }

    internal void SetSource(Bitmap? source)
    {
        _simulation?.Dispose();
        _simulation = null;
        _source?.Dispose();
        _source = source?.Clone() as Bitmap;
    }

    internal void Render(McParticleSettings settings, float fps)
    {
        _settings = settings;
        _fps = float.IsFinite(fps) && fps > 0 ? fps : 24;
        _simulation?.Dispose();
        _simulation = null;
        Restart();
    }

    private void Restart()
    {
        _clock.Restart();
        _age = Age();
        _timer.Enabled = Visible && IsHandleCreated;
        Invalidate();
    }

    private int Age()
    {
        var lead = _settings.Id == "block_break" ? Math.Max(1, (int)(_fps * .4f)) : 0;
        var length = lead + _settings.Delay + _settings.Duration + (int)(_fps * .35f);
        return (int)(_clock.Elapsed.TotalSeconds * _fps % length) - lead - _settings.Delay;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _fps > 0) Restart();
        else _timer.Stop();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (_fps > 0 && Visible) Restart();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        _timer.Stop();
        base.OnHandleDestroyed(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Field);
        if (_fps <= 0 || Width < 4 || Height < 4 || !McParticleCatalog.Contains(_settings.Id)) return;
        _simulation ??= new(_settings, _source, _fps, (_, _, y) => y >= 1.65f);
        var unit = Math.Min(Width / 5f, Height / 4f);
        var center = new PointF(Width / 2f, Height * .48f);
        if (_settings.Collision)
        {
            using var pen = new Pen(Theme.BorderHover);
            var floor = center.Y + 1.65f * unit;
            g.DrawLine(pen, 0, floor, Width, floor);
        }
        if (_age < 0 && _source is not null && _settings.Id == "block_break")
        {
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(_source, center.X - unit / 2, center.Y - unit / 2, unit, unit);
        }
        if (_age >= -_settings.Delay && _age < _settings.Duration)
            DrawSprites(g, _simulation.Frame(_age), center, unit);
    }

    internal static void DrawSprites(Graphics g, IReadOnlyList<McSprite> sprites, PointF center, float unit)
    {
        var saved = g.Save();
        using var origin = g.Transform;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using var attributes = new ImageAttributes();
        var matrix = new ColorMatrix();
        foreach (var sprite in sprites)
        {
            if (sprite.Alpha <= 0) continue;
            var bitmap = sprite.Texture;
            var width = Math.Max(1, (int)Math.Round(sprite.Width * unit));
            var height = Math.Max(1, (int)Math.Round(sprite.Height * unit));
            g.TranslateTransform(center.X + sprite.X * unit - width * .5f, center.Y + sprite.Y * unit - height * .5f);
            if (sprite.Angle != 0)
            {
                g.TranslateTransform(width * .5f, height * .5f);
                g.RotateTransform(sprite.Angle * 180f / MathF.PI);
                g.TranslateTransform(-width * .5f, -height * .5f);
            }
            if (sprite.Alpha < 1)
            {
                matrix.Matrix33 = sprite.Alpha;
                attributes.SetColorMatrix(matrix);
            }
            g.DrawImage(bitmap, new Rectangle(0, 0, width, height), 0, 0, bitmap.Width, bitmap.Height,
                GraphicsUnit.Pixel, sprite.Alpha < 1 ? attributes : null);
            g.Transform = origin;
        }
        g.Restore(saved);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _simulation?.Dispose();
            _source?.Dispose();
        }
        base.Dispose(disposing);
    }
}
