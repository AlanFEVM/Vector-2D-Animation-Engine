using Emitter = VectorAnimationEngine.McParticleCatalog.Emitter;

namespace VectorAnimationEngine;

internal readonly record struct McSprite(Bitmap Texture, float X, float Y, float Width, float Height,
    float Angle, float Alpha);

internal sealed partial class McParticleSimulation : IDisposable
{
    private sealed class Particle(Emitter emitter)
    {
        internal readonly Emitter Emitter = emitter;
        internal float X, Y, Vx, Vy, StartX, StartY, Size, Age, Life, Angle, Spin, Phase;
        internal int Variant;
        internal Bitmap? Texture;
        internal bool Drop;
    }

    private const int MaxLive = 512;
    private readonly McParticleSettings _settings;
    private readonly IReadOnlyList<Emitter> _emitters;
    private readonly Func<int, float, float, bool>? _solid;
    private readonly float _fps;
    private readonly List<Particle> _live = [];
    private readonly Dictionary<(string Id, int Frame, int Variant), Bitmap> _textures = [];
    private Random _random;
    private int _age = -1;
    private bool _disposed;

    internal McParticleSimulation(McParticleSettings settings, Bitmap? blockTexture, float fps,
        Func<int, float, float, bool>? solid = null)
    {
        _settings = settings;
        _emitters = McParticleCatalog.Get(settings.Id);
        _fps = float.IsFinite(fps) && fps > 0 ? fps : 24;
        _solid = settings.Collision ? solid : null;
        _random = new(settings.Seed);
        if (settings.Id == "block_break")
        {
            try { PrepareBlock(blockTexture); }
            catch { Dispose(); throw; }
        }
    }

    // Sequential playback advances in place. Seeking backwards replays from the seed, never from
    // wall time. Texture creation uses no simulation randomness, including on a skipped frame.
    internal IReadOnlyList<McSprite> Frame(int age)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (age >= _settings.Duration || age < -_settings.Delay) return [];
        if (age < 0) return CrackFrame(age);
        if (age < _age)
        {
            _live.Clear();
            _random = new(_settings.Seed);
            _age = -1;
        }
        while (_age < age)
        {
            _age++;
            for (var i = _live.Count - 1; i >= 0; i--)
            {
                var particle = _live[i];
                particle.Age += 20f / _fps;
                if (particle.Age >= particle.Life) _live.RemoveAt(i);
                else Move(particle);
            }
            foreach (var emitter in _emitters) Emit(emitter);
        }

        var sprites = new List<McSprite>(_live.Count);
        foreach (var particle in _live)
        {
            var profile = particle.Emitter.Source;
            var t = particle.Age / particle.Life;
            var size = particle.Size;
            if (profile.Id == "reverse_portal") size *= 1 - t * 1.5f;
            if (size <= 0) continue;
            var alpha = particle.Drop ? 1 : Opacity(profile.Curve, t);
            if (profile.Mode != "burst")
                alpha *= Math.Clamp((_settings.Duration - age) / Math.Max(1f, Math.Min(_fps * .15f, _settings.Duration / 4f)), 0, 1);
            if (alpha <= 0) continue;
            var texture = particle.Texture;
            if (texture is null)
            {
                var frame = Math.Min(profile.Frames - 1, (int)(profile.Frames * t));
                var key = (profile.Id, frame, particle.Variant);
                if (!_textures.TryGetValue(key, out texture))
                {
                    texture = McParticleCatalog.PixelArt(profile, frame, particle.Variant, _settings.TintArgb);
                    _textures.Add(key, texture);
                }
            }
            var y = particle.Y;
            if (particle.Drop) y -= .04f * (1 + MathF.Sin(particle.Age * .6f));
            sprites.Add(new(texture, particle.X, y, size, size * texture.Height / texture.Width, particle.Angle, alpha));
        }
        return sprites;
    }

    private static float Opacity((float Time, float Alpha)[] curve, float t)
    {
        for (var i = 1; i < curve.Length; i++)
        {
            var a = curve[i - 1];
            var b = curve[i];
            if (t <= b.Time) return a.Alpha + (b.Alpha - a.Alpha) * ((t - a.Time) / (b.Time - a.Time));
        }
        return curve[^1].Alpha;
    }

    private float Sample((float Min, float Max) interval) =>
        interval.Min + (interval.Max - interval.Min) * _random.NextSingle();

    private void Emit(Emitter emitter)
    {
        var p = emitter.Source;
        if (p.Id == "block_break")
        {
            if (_age == 0) BreakBlock(emitter);
            return;
        }

        int count;
        if (p.Mode == "burst")
        {
            if (_age > 0) return;
            count = Math.Clamp((int)MathF.Round(emitter.Burst * _settings.Rate), 1, MaxLive);
        }
        else
        {
            // Difference of cumulative counts avoids drift at fractional frame rates.
            var perFrame = (double)p.Rate * _settings.Rate / _fps;
            count = (int)(Math.Ceiling((_age + 1) * perFrame) - Math.Ceiling(_age * perFrame));
        }
        for (var i = 0; i < count && _live.Count < MaxLive; i++)
        {
            var a = _random.NextSingle() * MathF.Tau;
            var radius = MathF.Sqrt(_random.NextSingle()) * p.Spread * _settings.Spread;
            var particle = new Particle(emitter)
            {
                X = MathF.Cos(a) * radius, Y = MathF.Sin(a) * radius,
                Vx = Sample(p.Vx), Vy = Sample(p.Vy),
                Size = Sample(p.Size) * _settings.Size * emitter.Size,
                Life = Sample(p.Life),
                Angle = Sample((-p.Rotation, p.Rotation)) * MathF.PI / 180,
                Spin = p.Sway > 0 ? Sample((-.1f, .1f)) : 0,
                Phase = a,
                Variant = _settings.TintArgb.HasValue ? 0 : p.RandomTint ? _random.Next(6)
                    : p.Id is "portal" or "reverse_portal" or "totem_of_undying" ? _random.Next(4) : 0
            };
            // Sample the middle of the first frame for fade-ins so one-frame effects are visible.
            particle.Age = Math.Min(10f / _fps, particle.Life * .1f);
            if (p.Mode == "rain")
            {
                particle.X = Sample((-12, 12)) * p.Spread * _settings.Spread;
                particle.Y = Sample((-1.5f, -.6f)) * _settings.Spread;
            }
            if (p.Mode == "fountain") particle.Vy = -Math.Max(.07f, Math.Abs(particle.Vy) * 1.5f);
            if (p.Id == "firework")
            {
                var theta = MathF.Tau * i / count;
                var speed = emitter.Pattern switch
                {
                    "diamond" => .14f / (Math.Abs(MathF.Sin(theta)) + Math.Abs(MathF.Cos(theta))),
                    "star" => .06f + .07f * MathF.Pow(Math.Abs(MathF.Cos(theta * 4)), 2),
                    "ball" => .14f,
                    _ => Sample((.04f, .17f))
                };
                particle.X = particle.Y = 0;
                particle.Vx = MathF.Cos(theta) * speed * _settings.Spread;
                particle.Vy = MathF.Sin(theta) * speed * _settings.Spread;
            }
            particle.Vx *= _settings.Speed * emitter.Speed;
            particle.Vy *= _settings.Speed * emitter.Speed;
            if (p.Id == "portal")
            {
                var distance = Sample((.5f, 2)) * _settings.Spread;
                particle.Vx = MathF.Cos(a) * distance;
                particle.Vy = MathF.Sin(a) * distance;
            }
            if (p.Id is "portal" or "reverse_portal")
            {
                particle.StartX = particle.X;
                particle.StartY = particle.Y;
                PositionPortal(particle);
            }
            _live.Add(particle);
        }
    }

    private static void PositionPortal(Particle particle)
    {
        var t = particle.Age / particle.Life;
        var k = 1 + t - 2 * t * t;
        particle.X = particle.StartX + particle.Vx * k;
        particle.Y = particle.StartY + particle.Vy * k - (1 - t);
    }

    private void Move(Particle p)
    {
        var profile = p.Emitter.Source;
        if (profile.Id is "portal" or "reverse_portal")
        {
            PositionPortal(p);
            return;
        }

        var gravity = profile.Id switch
        {
            "block_break" => .05f,
            "firework" => .008f,
            _ => profile.Gravity * .25f
        } * _settings.Gravity * p.Emitter.Gravity;
        var ticks = 20 / _fps;
        var distance = (Math.Max(Math.Abs(p.Vx), Math.Abs(p.Vy)) + Math.Abs(gravity * ticks)) * ticks;
        var steps = (int)Math.Clamp(MathF.Ceiling(Math.Max(ticks, distance * 6)), 1, 128);
        var dt = ticks / steps;
        var drag = MathF.Pow(profile.Drag, dt);
        var sway = MathF.Sin(p.Age * .12f + p.Phase) * profile.Sway * .014f;
        var half = p.Size * .5f;
        for (var i = 0; i < steps; i++)
        {
            p.Angle += p.Spin * dt;
            p.Vx *= drag;
            p.Vy = p.Vy * drag + gravity * dt;
            var dx = (p.Vx + sway) * dt;
            var dy = p.Vy * dt;
            if (_solid is not null && dx != 0 && _solid(_age, p.X + dx + Math.Sign(dx) * half, p.Y))
                p.Vx *= -.35f;
            else p.X += dx;
            if (_solid is not null && dy != 0 && _solid(_age, p.X, p.Y + dy + Math.Sign(dy) * half))
            {
                p.Vy = Math.Abs(p.Vy) < .07f ? 0 : -.42f * p.Vy;
                p.Vx *= .68f;
                p.Spin *= .45f;
            }
            else p.Y += dy;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var texture in _textures.Values) texture.Dispose();
        _live.Clear();
        _textures.Clear();
        _fragments.Clear();
    }
}
