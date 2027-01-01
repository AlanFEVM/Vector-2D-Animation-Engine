using System.Drawing.Drawing2D;

namespace VectorAnimationEngine;

internal static partial class McParticleCatalog
{
    internal sealed record Emitter(Profile Source, int Burst, float Size = 1, float Speed = 1,
        float Gravity = 1, string Pattern = "");

    private static readonly Dictionary<string, Emitter[]> Effects = new(StringComparer.Ordinal);
    internal static IReadOnlyList<(string Id, string Label, string Mode, int Frames)> Items { get; }

    static McParticleCatalog()
    {
        var items = new List<(string, string, string, int)>();
        foreach (var p in Profiles)
        {
            Effects.Add(p.Id, [new(p, p.Burst)]);
            items.Add((p.Id, p.Label, p.Mode, p.Frames));
        }
        Preset("death", "怪物死亡", new Emitter(Source("poof"), 26, 1.2f));
        Preset("landing", "落地扬尘", new(Source("gust"), 18, 1.3f),
            new(Source("dust_plume"), 14, 1.1f, 1, .6f), new(Source("poof"), 12, .9f));
        Preset("ball", "烟花 · 球状", new Emitter(Source("firework"), 34, .9f, 1.1f, .5f, "ball"));
        Preset("star", "烟花 · 星形", new Emitter(Source("firework"), 24, 1.1f, 1.8f, .3f, "star"));
        Preset("diamond", "烟花 · 菱形", new Emitter(Source("firework"), 20, .55f, 1.2f, .25f, "diamond"));
        Preset("burst", "烟花 · 爆裂", new(Source("firework"), 60, .6f, 1.6f, .3f, "burst"),
            new(Source("flash"), 1));
        Items = items.AsReadOnly();

        static Profile Source(string id) => Effects[id][0].Source;
        void Preset(string key, string label, params Emitter[] emitters)
        {
            var id = "preset_" + key;
            Effects.Add(id, emitters);
            items.Add((id, label, "preset", emitters.Max(e => e.Source.Frames)));
        }
    }

    internal static bool Contains(string id) => !string.IsNullOrEmpty(id) && Effects.ContainsKey(id);
    internal static IReadOnlyList<Emitter> Get(string id) => Effects[id];

    internal static Bitmap Thumbnail(string id, int size)
    {
        var effect = Get(id)[0];
        var p = effect.Source;
        using var icon = PixelArt(p, p.Frames / 3, 0, null, effect.Pattern);
        var image = new Bitmap(size, size);
        using var g = Graphics.FromImage(image);
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(icon, new Rectangle(0, 0, size, size));
        return image;
    }

    private static readonly int[] Palette = [0xff8375, 0x7be6ff, 0xffcf56, 0xb38bff, 0x93f069, 0xff72ce];

    private static int BaseColor(Profile p, int variant)
    {
        if (p.Id == "totem_of_undying") return variant == 0 ? 0xffdf46 : 0x67d963;
        if (p.Id == "damage_indicator") return 0x952936;
        if (p.RandomTint) return Palette[variant % Palette.Length];
        if (p.Color != 0xffffff) return p.Color;
        return p.Id switch
        {
            "heart" or "angry_villager" => 0xff4a59,
            "cherry_leaves" or "falling_spore_blossom" => 0xffaacb,
            "yellow_poplar_leaves" or "falling_nectar" => 0xffd24f,
            "orange_poplar_leaves" => 0xf59837,
            "red_poplar_leaves" => 0xd54333,
            "pale_oak_leaves" => 0xb2b9ae,
            "tinted_leaves" or "happy_villager" or "composter" or "sulfur_cube_goo" => 0x8cdf57,
            "flame" or "small_flame" or "explosion" => 0xff932d,
            "copper_fire_flame" or "sculk_charge" or "sculk_charge_pop" or "vibration" => 0x42dbc0,
            "soul_fire_flame" or "soul" or "sculk_soul" or "sonic_boom" => 0x6ee5ff,
            "note" or "effect" or "entity_effect" or "trial_omen" => 0xc98dff,
            "trial_spawner_detection" or "vault_connection" => 0xffae65,
            "trial_spawner_detection_ominous" or "raid_omen" or "trail" => 0x85e2ef,
            "egg_crack" or "scrape" => 0xffedc1,
            "reset_mob_growth" or "pause_mob_growth" => 0x8be4c2,
            "block_break" or "crit" => 0xc7976b,
            "wax_on" or "flash" => 0xffed91,
            _ when p.Id.Contains("lava") => 0xff652f,
            _ when p.Id.Contains("honey") => 0xffbb27,
            _ when p.Id.Contains("obsidian") => 0x994ada,
            _ when p.Id.Contains("water") || p.Id.Contains("bubble")
                || p.Id is "rain" or "splash" or "fishing" or "current_down" => 0x66b9ff,
            _ => 0xf1f3fc
        };
    }

    // All masks are drawn on a small integer grid. Frames and colour variants are shared across
    // particles; each simulation owns its atlas so preview and project creation can dispose separately.
    internal static Bitmap PixelArt(Profile p, int frame, int variant, int? tint, string pattern = "")
    {
        var rgb = tint is int c ? Color.FromArgb(c) : Color.FromArgb(BaseColor(p, variant));
        var t = (float)frame / Math.Max(1, p.Frames - 1);
        var angle = t * MathF.Tau;
        var bitmap = new Bitmap(13, 13);
        for (var y = -6; y <= 6; y++)
        for (var x = -6; x <= 6; x++)
        {
            var a = Math.Abs(x);
            var b = Math.Abs(y);
            var r = MathF.Sqrt(x * x + y * y);
            var noise = ((x * 53 + y * 31 + x * y * 7 + frame * 9) & 31) / 31f;
            var shade = 1f - (x + y) * .035f;
            var visible = pattern switch
            {
                "star" => a + b < 3 || a * b == 0 || a == b && a <= 4,
                "ball" => r is > 4 and <= 5.5f || r < 2,
                "diamond" => a + b is 5 or 6,
                "burst" => r < 3 || noise > .82f,
                _ => p.Id switch
                {
                    "block_break" => a is > 0 and < 6 && b is > 0 and < 6 && a + b <= 9,
                    "damage_indicator" or "heart" => y switch
                    {
                        -5 => a is 2 or 3,
                        -4 => a is >= 1 and <= 4,
                        -3 or -2 or -1 => a <= 5,
                        _ => y >= 0 && a + y <= 5
                    },
                    "note" => (x + 2) * (x + 2) + (y - 3) * (y - 3) <= 6
                        || x is 0 or 1 && y is >= -5 and <= 3 || x is >= 2 and <= 5 && y is -5 or -4,
                    "pause_mob_growth" => a is 2 or 3 && b < 5,
                    "reset_mob_growth" => r is > 3 and <= 5 && (x <= 1 || y >= 0)
                        || y is >= -5 and <= -2 && x is >= -1 and <= 2,
                    "happy_villager" or "composter" => a <= 1 && b <= 5 || b <= 1 && a <= 5,
                    "electric_spark" => a <= 4 && Math.Abs(x + y * .5f) <= 1.5f || b == 0 && a <= 3,
                    "wax_on" or "wax_off" or "scrape" => a + b < 5 && (x + y is 0 or 1 || x - y is 0 or 1),
                    "trial_spawner_detection" or "trial_spawner_detection_ominous" =>
                        a + b == 6 - frame || a + b <= 1 || b == 0 && a > 4,
                    "raid_omen" or "trial_omen" or "ominous_spawning" =>
                        a + b is 4 or 5 || a == 0 && b < 3 || b == 0 && a == 6,
                    "splash" or "spit" or "dolphin" => b <= 5 && a <= 4 &&
                        (Math.Abs(y - x * x * .25f - 2 + t * 5) <= 1 || x == 0 && y is -5 or -4),
                    "flash" => r <= 4 || a <= 1 || b <= 1,
                    "egg_crack" => a + b < 6 && y < x + 1 && x < 3,
                    "totem_of_undying" or "crit" or "enchanted_hit" =>
                        a + b < 7 && (Math.Abs(a - b) <= 1 || a + b <= 3 - t),
                    "sculk_charge" or "sculk_charge_pop" =>
                        Math.Abs(x - MathF.Round(3 * MathF.Sin(.45f * y + angle))) <= 1 && b <= 5,
                    "smoke" or "cloud" or "poof" or "large_smoke" or "white_smoke" or "explosion"
                        or "campfire_signal_smoke" or "campfire_cosy_smoke" or "dust_plume" or "noxious_gas"
                        or "geyser_plume" or "geyser_poof" or "sneeze" or "dragon_breath" =>
                        r < 3.2f + 2.5f * t + noise && noise > .6f * t,
                    "flame" or "small_flame" or "copper_fire_flame" or "soul_fire_flame" or "lava"
                        or "soul" or "sculk_soul" => x * x + (y - 2) * (y - 2) <= 15
                        || y < 1 && Math.Abs(x - MathF.Round(1.3f * MathF.Sin(y + angle))) < 3 + .42f * y,
                    "bubble" or "bubble_pop" or "bubble_column_up" or "sulfur_bubbles" or "fishing" =>
                        r is > 3.5f and < 5.5f && noise >= t * .65f || x == -2 && y is -2 or -1,
                    "gust" or "small_gust" or "sonic_boom" or "shriek" or "sweep_attack" or "vibration" =>
                        Math.Abs(r - (2 + 3.5f * t)) < 1 && (p.Id == "sonic_boom" || y > -3),
                    "portal" or "reverse_portal" or "effect" or "entity_effect" or "instant_effect"
                        or "ambient_entity_effect" or "witch" or "nautilus" =>
                        MathF.Cos(MathF.Atan2(y, x) + angle - r * 1.2f) > .42f && r <= 5.5f,
                    "snowflake" => a == 0 || b == 0 || a == b && a < 5 || a + b == 5 && a * b <= 4,
                    "angry_villager" => a + b is 4 or 5 && a * b > 0 || y is 4 or 5 && a <= 2,
                    "enchant" => a <= 4 && b <= 4 && ((a * 3 + y + frame) & 3) == 1 || x == 0 && b <= 4,
                    "rain" => a <= 1 && b < 6 - t * 3,
                    _ when p.Id.Contains("leaves") => b <= 5 && Math.Abs(x + y / 2) + b / 2 < 4 - t,
                    _ when p.Mode is "rain" or "fountain" => x * x + (y - 2) * (y - 2) <= 11
                        || y <= 0 && a < 3 + .45f * y,
                    _ when p.Id.Contains("ash") || p.Id.Contains("spore") || p.Id.Contains("dust")
                        || p.Id.Contains("ink") => r < 3 + noise * 2 && noise > .2f + t * .4f,
                    _ => a * b <= 2 && r <= 5 + MathF.Cos(angle) || r < 2.6f
                }
            };
            if (!visible) continue;
            if (p.Id is "portal" or "reverse_portal") shade *= 1 - .16f * variant;
            if (p.Id.Contains("flame") || p.Id.Contains("soul")) shade += r < 2.5f ? .8f : .03f;
            if (p.Id is "smoke" or "explosion" or "poof") shade *= .7f + .3f * noise;
            int Scale(byte part) => Math.Clamp((int)(part * shade + Math.Max(0, shade - 1) * 90), 0, 255);
            var color = rgb;
            if (p.Id == "dust_color_transition")
            {
                var end = Color.FromArgb(Palette[(variant + 2) % Palette.Length]);
                byte Fade(byte part, byte next) => (byte)(part + (next - part) * t);
                color = Color.FromArgb(Fade(rgb.R, end.R), Fade(rgb.G, end.G), Fade(rgb.B, end.B));
            }
            bitmap.SetPixel(x + 6, y + 6, Color.FromArgb(Scale(color.R), Scale(color.G), Scale(color.B)));
        }
        return bitmap;
    }
}
