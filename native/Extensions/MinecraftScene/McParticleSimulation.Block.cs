using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Emitter = VectorAnimationEngine.McParticleCatalog.Emitter;

namespace VectorAnimationEngine;

internal sealed partial class McParticleSimulation
{
    private readonly List<(Bitmap Piece, float X, float Y)> _fragments = [];
    private Bitmap? _face;

    private void PrepareBlock(Bitmap? source)
    {
        if (source is null)
        {
            _face = McParticleCatalog.Thumbnail("block_break", 16);
        }
        else
        {
            // Keep a private, bounded sampling image. The source belongs to the project or preview.
            var side = Math.Clamp(Math.Max(source.Width, source.Height), 16, 128);
            _face = new Bitmap(side, side);
            _textures.Add(("face", 0, 0), _face);
            using var g = Graphics.FromImage(_face);
            g.InterpolationMode = source.Width > side || source.Height > side
                ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(source, new Rectangle(0, 0, side, side), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
        }
        if (source is null) _textures.Add(("face", 0, 0), _face);

        // Choose among nonempty cuts, not uniformly among pixels. Sparse leaves and transparent
        // overlays must not consume any of the requested fragment count with invisible sprites.
        var width = _face.Width;
        var edge = width / 8;
        var cuts = new List<Rectangle>();
        for (var y = 0; y < width; y += edge)
        for (var x = 0; x < width; x += edge)
        {
            var cut = new Rectangle(Math.Min(x, width - edge), Math.Min(y, width - edge), edge, edge);
            if (HasColor(cut)) cuts.Add(cut);
        }
        var random = new Random(_settings.Seed);
        var count = Math.Min(cuts.Count, Math.Clamp(_settings.Count, 1, MaxLive));
        for (var i = 0; i < count; i++)
        {
            var index = random.Next(i, cuts.Count);
            (cuts[i], cuts[index]) = (cuts[index], cuts[i]);
            var rect = cuts[i];
            var piece = _face.Clone(rect, PixelFormat.Format32bppArgb);
            _textures.Add(("piece", i, 0), piece);
            if (_settings.TintArgb is int tint)
            {
                var color = Color.FromArgb(tint);
                for (var y = 0; y < piece.Height; y++)
                for (var x = 0; x < piece.Width; x++)
                {
                    var c = piece.GetPixel(x, y);
                    piece.SetPixel(x, y, Color.FromArgb(c.A, c.R * color.R / 255, c.G * color.G / 255, c.B * color.B / 255));
                }
            }
            _fragments.Add((piece, (rect.X + edge * .5f) / width - .5f, (rect.Y + edge * .5f) / width - .5f));
        }

        bool HasColor(Rectangle rect)
        {
            for (var y = rect.Top; y < rect.Bottom; y++)
            for (var x = rect.Left; x < rect.Right; x++)
                if (_face.GetPixel(x, y).A != 0) return true;
            return false;
        }
    }

    private void BreakBlock(Emitter emitter)
    {
        if (_fragments.Count == 0) return;
        var count = Math.Clamp(_settings.Count, 1, MaxLive);
        var duration = _settings.Duration * 20f / _fps;
        for (var i = 0; i < count; i++)
        {
            var (piece, x, y) = _fragments[i % _fragments.Count];
            _live.Add(new(emitter)
            {
                X = x * _settings.Spread, Y = y * _settings.Spread,
                Vx = (x * .22f + Sample((-.065f, .065f))) * _settings.Speed * _settings.Spread,
                Vy = (y * .1f + Sample(emitter.Source.Vy)) * _settings.Speed,
                Spin = Sample((-.24f, .24f)), Size = Sample((.085f, .175f)) * _settings.Size,
                Life = i == 0 ? duration : duration * Sample((.72f, 1)),
                Texture = piece
            });
        }
        if (_settings.Drop)
        {
            _live.Add(new(emitter)
            {
                Drop = true, Texture = _face, Size = .32f * _settings.Size,
                Vx = Sample((-.04f, .04f)) * _settings.Speed, Vy = -.13f * _settings.Speed,
                Life = duration
            });
        }
    }

    private IReadOnlyList<McSprite> CrackFrame(int age)
    {
        if (_face is null || !_settings.Cracks || _settings.Delay <= 0) return [];
        var stage = (int)Math.Ceiling(8d * (age + _settings.Delay + 1) / _settings.Delay);
        var key = ("cracks", stage, 0);
        if (!_textures.TryGetValue(key, out var texture))
        {
            texture = new Bitmap(24, 24);
            _textures.Add(key, texture);
            // Replaying the same branches with increasing length gives progressive, reversible cracks.
            var random = new Random(_settings.Seed);
            var rotation = random.NextSingle() * MathF.Tau;
            for (var branch = 0; branch < 7; branch++)
            {
                var theta = rotation + MathF.Tau * branch / 7;
                float x = 11.5f, y = 11.5f;
                for (var step = 0; step < 15; step++)
                {
                    var angle = theta + (random.NextSingle() - .5f) * 1.65f;
                    x += MathF.Cos(angle);
                    y += MathF.Sin(angle);
                    if (step + branch / 2 >= 2 * stage) continue;
                    SetCrackPixel((int)x + 1, (int)y, Color.FromArgb(110, Color.White));
                    SetCrackPixel((int)x, (int)y, Color.FromArgb(210, 22, 16, 13));
                }
            }
        }
        return [new McSprite(texture, 0, 0, 1, 1, 0, 1)];

        void SetCrackPixel(int x, int y, Color color)
        {
            if ((uint)x >= 24 || (uint)y >= 24) return;
            var alpha = _face.GetPixel(x * _face.Width / 24, y * _face.Height / 24).A;
            if (alpha > 0) texture.SetPixel(x, y, Color.FromArgb(color.A * alpha / 255, color));
        }
    }
}
