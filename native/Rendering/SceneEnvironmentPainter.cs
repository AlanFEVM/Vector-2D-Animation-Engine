using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace VectorAnimationEngine;

// The caller owns the target and its clip. All positions are derived from the sampled frame,
// including precipitation and flashes, so scrubbing and out-of-order export are repeatable.
internal static class SceneEnvironmentPainter
{
    // Preserve the original 16:9 composition at every resolution.
    private const float ReferenceWidth = 1200f;
    private const float ReferenceHeight = 675f;
    internal static SurfaceEffect? SurfaceEffect { get; set; }

    internal static SizeF ReferenceSize(SizeF bounds)
    {
        var shortEdge = Math.Min(bounds.Width, bounds.Height);
        var longEdge = Math.Max(bounds.Width, bounds.Height);
        var scale = Math.Max(shortEdge, longEdge / 8f) / ReferenceHeight;
        return new(bounds.Width / scale, bounds.Height / scale);
    }

    internal static void Draw(Graphics graphics, RectangleF bounds, SceneEnvironmentSettings settings,
        double minutes, double seconds, PointF cameraOffset, BitmapImageRaster? moonTexture = null,
        SurfaceProjection? surface = null, bool cloudsOnly = false)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var state = graphics.Save();
        try
        {
            // Anchor detail to the short edge. Bound the cloud grid for strip canvases up to 32768 x 1.
            var size = ReferenceSize(bounds.Size);
            var width = size.Width;
            var height = size.Height;
            var scale = bounds.Width / width;
            graphics.TranslateTransform(bounds.Left, bounds.Top);
            graphics.ScaleTransform(scale, scale);
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.CompositingMode = CompositingMode.SourceOver;
            var horizon = height * settings.Horizon / 100f;
            var angle = (float)((minutes - 360) * Math.Tau / 1440);
            var altitude = MathF.Sin(angle);
            var daylight = Smooth(-0.23f, 0.25f, altitude);
            var twilight = settings.Glow ? 1 - Smooth(0, 0.29f, Math.Abs(altitude)) : 0;
            var sky = Mix(0x08112c, 0x71a4fa, daylight);
            var fog = Mix(0x263552, 0xc7e2ff, daylight);
            var clouds = Mix(0x495771, 0xf6faff, daylight);
            switch (settings.Dimension)
            {
                case EnvironmentDimension.Nether:
                    DrawGradient(graphics, width, height, horizon, Color.FromArgb(43, 8, 19), Color.FromArgb(179, 57, 30));
                    return;
                case EnvironmentDimension.End:
                    DrawGradient(graphics, width, height, horizon, Color.FromArgb(17, 10, 31), Color.FromArgb(65, 40, 78));
                    if (settings.Stars) DrawStars(graphics, width, height, 1, 0);
                    return;
            }

            var overcast = settings.Weather switch
            {
                EnvironmentWeather.Clear => 0f,
                EnvironmentWeather.Thunder => 0.86f,
                _ => 0.58f
            };
            var grey = Mix(0x13192a, 0x657384, daylight);
            sky = Blend(sky, grey, overcast);
            fog = Blend(Blend(fog, Color.FromArgb(255, 155, 96), twilight), grey, overcast);
            clouds = Blend(Blend(clouds, Color.FromArgb(255, 204, 159), twilight), grey, overcast);
            if (!cloudsOnly)
            {
                DrawGradient(graphics, width, height, horizon, sky, fog);
                if (settings.Stars) DrawStars(graphics, width, height, (1 - daylight) * (1 - overcast), angle);
                DrawCelestial(graphics, width, height, horizon, angle, settings, twilight, 1 - overcast, moonTexture);
            }
            if (settings.Clouds && settings.CloudOpacity > 0)
                DrawClouds(graphics, width, height, settings, clouds, seconds, cameraOffset);
            if (!cloudsOnly && settings.Weather != EnvironmentWeather.Clear)
                DrawWeather(graphics, width, height, settings.Weather, seconds, surface);
        }
        finally
        {
            graphics.Restore(state);
        }
    }

    private static float Smooth(float start, float end, float value)
    {
        var t = Math.Clamp((value - start) / (end - start), 0, 1);
        return t * t * (3 - 2 * t);
    }

    private static Color Mix(int a, int b, float amount) => Blend(Color.FromArgb(a), Color.FromArgb(b), amount);

    private static Color Blend(Color a, Color b, float amount) => Color.FromArgb(
        (int)MathF.Round(a.R + (b.R - a.R) * amount), (int)MathF.Round(a.G + (b.G - a.G) * amount),
        (int)MathF.Round(a.B + (b.B - a.B) * amount));

    private static void DrawGradient(Graphics g, float width, float height, float horizon, Color sky, Color fog)
    {
        var bottom = Blend(fog, Color.Black, 0.22f);
        using var gradient = new LinearGradientBrush(PointF.Empty, new PointF(0, height), sky, bottom);
        if (horizon <= 0) gradient.LinearColors = [fog, bottom];
        else if (horizon >= height) gradient.LinearColors = [sky, fog];
        else gradient.InterpolationColors = new ColorBlend { Colors = [sky, fog, bottom], Positions = [0, horizon / height, 1] };
        g.FillRectangle(gradient, 0, 0, width, height);
    }

    private static int ParticleCount(int referenceCount, float width, float height) =>
        (int)MathF.Round(referenceCount * (width * height / (ReferenceWidth * ReferenceHeight)));

    private static void DrawStars(Graphics g, float width, float height, float strength, float angle)
    {
        if (strength <= 0) return;
        using var star = new SolidBrush(Color.FromArgb((int)(210 * strength), 227, 239, 255));
        var count = ParticleCount(290, width, height);
        for (var i = 0; i < count; i++)
        {
            var x = Fraction(RandomUnit(i, 1) + angle / Math.Tau) * width;
            var y = RandomUnit(i, 2) * height;
            var size = 1 + 2 * RandomUnit(i, 3);
            g.FillRectangle(star, x, y, size, size);
        }
    }

    private static void DrawCelestial(Graphics g, float width, float height, float horizon, float angle,
        SceneEnvironmentSettings settings, float twilight, float visibility, BitmapImageRaster? moonTexture)
    {
        var orbitX = width * MathF.Cos(angle) * 0.39f;
        var orbitY = Math.Max(height * 0.1f, horizon * 0.74f) * MathF.Sin(angle);
        var center = width / 2;
        var unit = Math.Min(width, height);
        if (twilight > 0)
            Halo(g, center + orbitX, horizon, unit * 0.72f, Color.FromArgb((int)(215 * visibility * twilight), 255, 114, 52));
        var sunAlpha = Smooth(-0.15f, 0.04f, MathF.Sin(angle)) * visibility;
        if (settings.Sun && sunAlpha > 0)
        {
            var size = unit * 0.00087f * settings.SunSize;
            var x = center + orbitX;
            var y = horizon - orbitY;
            Halo(g, x, y, size * 2.3f, Color.FromArgb((int)(225 * sunAlpha), 255, 243, 186));
            using var sun = new SolidBrush(Color.FromArgb((int)(255 * sunAlpha), 255, 255, 242));
            g.FillRectangle(sun, x - size / 2, y - size / 2, size, size);
        }
        var moonAlpha = (1 - Smooth(-0.04f, 0.15f, MathF.Sin(angle))) * visibility;
        if (!settings.Moon || moonAlpha <= 0) return;
        var moonSize = unit * 0.00072f * settings.MoonSize;
        var moonX = center - orbitX;
        var moonY = horizon + orbitY;
        if (moonTexture is not null)
            DrawMoonTexture(g, moonTexture, moonX, moonY, moonSize, moonAlpha);
        else if (settings.MoonPhase != 4)
            DrawMoon(g, moonX, moonY, moonSize, settings.MoonPhase, moonAlpha);
    }

    private static void DrawMoonTexture(Graphics graphics, BitmapImageRaster texture, float x, float y,
        float size, float opacity)
    {
        // The moon occupies the central quarter of the tile. The surrounding pixels contain its glow.
        var radius = size * 2;
        var state = graphics.Save();
        try
        {
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            using var lease = texture.AcquireBitmap();
            using var attributes = new ImageAttributes();
            attributes.SetColorMatrix(new ColorMatrix { Matrix33 = opacity });
            graphics.DrawImage(lease.Bitmap, [new PointF(x - radius, y - radius), new PointF(x + radius, y - radius),
                new PointF(x - radius, y + radius)], new RectangleF(0, 0, texture.PixelWidth, texture.PixelHeight),
                GraphicsUnit.Pixel, attributes);
        }
        finally { graphics.Restore(state); }
    }

    // The same surface stays in place as the illuminated part of the square changes.
    private static readonly string[] MoonSurface =
    [
        "0000011000",
        "0110000001",
        "0122000111",
        "0011000121",
        "0000000010",
        "1000011000",
        "1100122100",
        "0000122101",
        "0010011001",
        "1100000011"
    ];

    private static void DrawMoon(Graphics g, float centerX, float centerY, float size, int phase, float opacity)
    {
        var alpha = (int)(255 * opacity);
        using var light = new SolidBrush(Color.FromArgb(alpha, 246, 250, 255));
        using var grey = new SolidBrush(Color.FromArgb(alpha, 207, 220, 237));
        using var dark = new SolidBrush(Color.FromArgb(alpha, 160, 180, 205));
        var distanceFromFull = Math.Min(phase, 8 - phase);
        var glow = (int)(70 * opacity * (4 - distanceFromFull) / 4);
        Halo(g, centerX, centerY, size * 1.9f, Color.FromArgb(glow, 145, 180, 255));

        var side = MoonSurface.Length;
        var pixel = size / side;
        var left = centerX - size / 2;
        var top = centerY - size / 2;
        ReadOnlySpan<int> crescent = [4, 3, 2, 2, 1, 1, 2, 2, 3, 4];
        for (var row = 0; row < side; row++)
        {
            var lit = distanceFromFull switch
            {
                0 => side,
                1 => side - crescent[row],
                2 => side / 2,
                _ => crescent[row]
            };
            var start = phase > 4 ? side - lit : 0;
            for (var col = start; col < start + lit; col++)
            {
                var brush = MoonSurface[row][col] switch { '1' => grey, '2' => dark, _ => light };
                g.FillRectangle(brush, left + col * pixel, top + row * pixel, pixel, pixel);
            }
        }
    }

    private static void Halo(Graphics g, float x, float y, float radius, Color color)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(x - radius, y - radius, radius * 2, radius * 2);
        using var glow = new PathGradientBrush(path)
        {
            CenterColor = color,
            SurroundColors = [Color.FromArgb(0, color)]
        };
        g.FillPath(glow, path);
    }

    // An original periodic field of large patches with smaller ragged edges. The sample at each
    // coordinate is independent of the viewport, render order and previously displayed frame.
    private static readonly bool[,] CloudField = CreateCloudField();

    private static bool[,] CreateCloudField()
    {
        var cells = new bool[128, 128];
        for (var y = 0; y < 128; y++)
        for (var x = 0; x < 128; x++)
        {
            var density = RandomUnit(x / 4, y / 4) * 0.49f
                + RandomUnit(50 + (x + 1) % 128 / 2, (y + 1) % 128 / 2) * 0.36f
                + RandomUnit(x, 100 + y) * 0.15f;
            cells[x, y] = density > 0.61f;
        }
        return cells;
    }

    private static bool HasCloud(int x, int z) => CloudField[x & 127, z & 127];

    private static void DrawClouds(Graphics g, float width, float height, SceneEnvironmentSettings settings,
        Color color, double seconds, PointF cameraOffset)
    {
        var cell = 0.36f * settings.CloudSize;
        var pitch = settings.Pitch * MathF.PI / 180;
        var yaw = settings.Yaw * MathF.PI / 180;
        var (sin, cos) = MathF.SinCos(yaw);
        var depth = MathF.Sin(pitch);
        var lift = cell * 0.0032f * settings.CloudThickness * MathF.Cos(pitch);
        var parallax = settings.Parallax / 100d;
        var offsetX = -cameraOffset.X * parallax * width / cell;
        var offsetZ = -cameraOffset.Y * parallax * height / (cell * Math.Max(depth, 0.1f));
        var driftX = (cos * offsetX + sin * offsetZ + seconds * settings.CloudSpeed / 20) % 128;
        var driftZ = (-sin * offsetX + cos * offsetZ) % 128;
        var originX = width / 2;
        var originY = height * settings.CloudHeight / 100;
        var halfWidth = width / (2 * cell) + 2;
        var halfDepth = 0.54f * height / cell + 2;
        var xRadius = (int)MathF.Ceiling(Math.Abs(cos) * halfWidth + Math.Abs(sin) * halfDepth);
        var zRadius = (int)MathF.Ceiling(Math.Abs(sin) * halfWidth + Math.Abs(cos) * halfDepth);
        var xNear = sin > 0 ? -1 : 1;
        var zNear = cos > 0 ? -1 : 1;
        var xVector = new PointF(cell * cos, cell * sin * depth);
        var zVector = new PointF(-cell * sin, cell * cos * depth);
        var face = new PointF[4];
        using var brush = new SolidBrush(color);
        var bottom = Blend(color, Color.FromArgb(51, 63, 97), 0.2f);
        var side = Blend(color, Color.FromArgb(51, 63, 97), 0.09f);
        // Traverse far to near. Draw only exposed side walls, then the underside of each cell.
        for (var j = -zRadius; j <= zRadius; j++)
        {
            var z = j * zNear - (int)Math.Floor(driftZ);
            var v = (float)(z + driftZ);
            for (var i = -xRadius; i <= xRadius; i++)
            {
                var x = i * xNear - (int)Math.Floor(driftX);
                if (!HasCloud(x, z)) continue;
                var u = (float)(x + driftX);
                var horizontal = u * cos - v * sin;
                var distance = u * sin + v * cos;
                if (Math.Abs(horizontal) > halfWidth || Math.Abs(distance) > halfDepth) continue;
                var px = originX + horizontal * cell;
                var py = originY + distance * cell * depth;
                if (py < -2 * cell || py > height + 2 * cell + lift) continue;
                var fade = 1 - Smooth(0.64f, 1, Math.Abs(distance) / halfDepth);
                var alpha = (int)(settings.CloudOpacity * 2.55f * fade);
                if (alpha == 0) continue;
                if (lift > 0 && sin != 0 && !HasCloud(x + xNear, z))
                {
                    var edge = xNear > 0 ? xVector : PointF.Empty;
                    Quad(px + edge.X, py + edge.Y, zVector, new PointF(0, -lift), side, alpha);
                }
                if (lift > 0 && cos != 0 && !HasCloud(x, z + zNear))
                {
                    var edge = zNear > 0 ? zVector : PointF.Empty;
                    Quad(px + edge.X, py + edge.Y, xVector, new PointF(0, -lift), color, alpha);
                }
                if (depth > 0) Quad(px, py, xVector, zVector, bottom, alpha);
            }
        }

        void Quad(float x, float y, PointF a, PointF b, Color tint, int alpha)
        {
            face[0] = new PointF(x, y);
            face[1] = new PointF(x + a.X, y + a.Y);
            face[2] = new PointF(x + a.X + b.X, y + a.Y + b.Y);
            face[3] = new PointF(x + b.X, y + b.Y);
            brush.Color = Color.FromArgb(alpha, tint);
            g.FillPolygon(brush, face);
        }
    }

    private static void DrawWeather(Graphics g, float width, float height, EnvironmentWeather weather, double seconds,
        SurfaceProjection? surface)
    {
        if (SurfaceEffect is { } effect && (surface is null || !effect.UsesTextures))
        {
            try
            {
                effect.Draw(g, new(weather == EnvironmentWeather.Snow ? 2 : 1, width, height, seconds), surface?.Heights);
            }
            catch (Exception error)
            {
                SurfaceEffect = null;
                AppLog.Error("Surface effect stopped", error);
            }
        }
        if (weather != EnvironmentWeather.Thunder) return;
        var elapsed = (seconds + 2) % 7;
        if (elapsed > 0.28 || elapsed is > 0.1 and < 0.17) return;
        var strike = (int)((seconds + 2) / 7);
        using var flash = new SolidBrush(Color.FromArgb(elapsed < 0.1 ? 160 : 88, Color.White));
        g.FillRectangle(flash, 0, 0, width, height);
        using var bolt = new Pen(Color.White, 3);
        var spread = Math.Min(width, ReferenceWidth) * 0.06f;
        var start = new PointF((0.2f + RandomUnit(strike, 50) * 0.6f) * width, 0);
        for (var i = 1; i <= 14; i++)
        {
            var next = new PointF(start.X + (RandomUnit(strike, 50 + i) - 0.5f) * spread, i * height * 0.056f);
            g.DrawLine(bolt, start, next);
            start = next;
        }
    }

    private static float Fraction(double value) => (float)(value - Math.Floor(value));

    private static float RandomUnit(int x, int y)
    {
        var hash = unchecked((uint)x * 0x9e3779b9u + (uint)y * 0x85ebca6bu + 0x2c1b3c6du);
        hash ^= hash >> 16;
        hash = unchecked(hash * 0x7feb352du);
        hash ^= hash >> 15;
        return (hash >> 8) / 16777216f;
    }
}
