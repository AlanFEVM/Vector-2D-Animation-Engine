using System.Text.Json;

namespace VectorAnimationEngine;

internal static class MinecraftLightMaterials
{
    internal const string Torch = "minecraft:torch";
    internal const int TorchEmission = 14;

    // Color values retained from the legacy section importer.
    private static readonly IReadOnlyDictionary<string, uint> GrassBiomeColors = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["plains"] = 0xff91bd59, ["sunflower_plains"] = 0xff91bd59, ["beach"] = 0xff91bd59,
        ["savanna"] = 0xffbfb755, ["savanna_plateau"] = 0xffbfb755, ["windswept_savanna"] = 0xffbfb755, ["desert"] = 0xffbfb755,
        ["jungle"] = 0xff59c93c, ["sparse_jungle"] = 0xff64c73f, ["bamboo_jungle"] = 0xff59c93c,
        ["forest"] = 0xff79c05a, ["flower_forest"] = 0xff79c05a, ["birch_forest"] = 0xff88bb67,
        ["old_growth_birch_forest"] = 0xff88bb67, ["dark_forest"] = 0xff507a32,
        ["taiga"] = 0xff86b783, ["old_growth_pine_taiga"] = 0xff86b87f, ["old_growth_spruce_taiga"] = 0xff8ab689,
        ["snowy_plains"] = 0xff80b497, ["ice_spikes"] = 0xff80b497, ["snowy_taiga"] = 0xff80b497,
        ["snowy_slopes"] = 0xff80b497, ["frozen_ocean"] = 0xff80b497, ["frozen_peaks"] = 0xff80b497,
        ["frozen_river"] = 0xff80b497, ["jagged_peaks"] = 0xff80b497,
        ["snowy_beach"] = 0xff83b593, ["river"] = 0xff71a74d, ["swamp"] = 0xff6a7039,
        ["mangrove_swamp"] = 0xff6a7039, ["badlands"] = 0xff90814d, ["wooded_badlands"] = 0xff9e814d,
        ["eroded_badlands"] = 0xff90814d, ["meadow"] = 0xff83bb6d, ["cherry_grove"] = 0xff7bbd65,
        ["grove"] = 0xff80b497, ["windswept_hills"] = 0xff8ab689, ["stony_shore"] = 0xff8ab689,
        ["stony_peaks"] = 0xff9abe4b, ["windswept_forest"] = 0xff8ab689, ["windswept_gravelly_hills"] = 0xff8ab689,
        ["lush_caves"] = 0xff298c4c, ["dripstone_caves"] = 0xff91bd59, ["deep_dark"] = 0xff91bd59,
        ["sulfur_caves"] = 0xffaba64f, ["mushroom_fields"] = 0xff55c93f, ["pale_garden"] = 0xff778272,
        ["ocean"] = 0xff8eb971, ["cold_ocean"] = 0xff8eb971, ["lukewarm_ocean"] = 0xff8eb971,
        ["warm_ocean"] = 0xff8eb971, ["deep_ocean"] = 0xff8eb971, ["deep_cold_ocean"] = 0xff8eb971,
        ["deep_lukewarm_ocean"] = 0xff8eb971, ["deep_frozen_ocean"] = 0xff8eb971,
        ["nether_wastes"] = 0xffbfb755, ["basalt_deltas"] = 0xffbfb755, ["crimson_forest"] = 0xffbfb755,
        ["soul_sand_valley"] = 0xffbfb755, ["warped_forest"] = 0xffbfb755, ["the_end"] = 0xff8eb971,
        ["end_barrens"] = 0xff8eb971, ["end_highlands"] = 0xff8eb971, ["end_midlands"] = 0xff8eb971,
        ["small_end_islands"] = 0xff8eb971, ["the_void"] = 0xff8eb971
    };

    private static readonly IReadOnlyDictionary<string, uint> FoliageBiomeColors = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["plains"] = 0xff77ab2f, ["sunflower_plains"] = 0xff77ab2f, ["savanna"] = 0xffaea42a,
        ["savanna_plateau"] = 0xffaea42a, ["windswept_savanna"] = 0xffaea42a,
        ["jungle"] = 0xff30bb0b, ["sparse_jungle"] = 0xff30bb0b, ["bamboo_jungle"] = 0xff30bb0b,
        ["forest"] = 0xff59ae30, ["flower_forest"] = 0xff59ae30, ["birch_forest"] = 0xff6a9c39,
        ["old_growth_birch_forest"] = 0xff6a9c39, ["dark_forest"] = 0xff3a6a1f,
        ["taiga"] = 0xff68a464, ["old_growth_pine_taiga"] = 0xff68a464, ["old_growth_spruce_taiga"] = 0xff6da36b,
        ["snowy_plains"] = 0xff60c17a, ["ice_spikes"] = 0xff60c17a, ["snowy_taiga"] = 0xff60c17a,
        ["frozen_ocean"] = 0xff60a17b, ["frozen_peaks"] = 0xff60a17b, ["frozen_river"] = 0xff60a17b,
        ["jagged_peaks"] = 0xff60a17b, ["swamp"] = 0xff6a7039, ["mangrove_swamp"] = 0xff6a7039,
        ["river"] = 0xff71a74d, ["badlands"] = 0xff9e814d, ["wooded_badlands"] = 0xff9e814d,
        ["meadow"] = 0xff83bb6d, ["cherry_grove"] = 0xff7bbd65, ["grove"] = 0xff60a17b,
        ["snowy_slopes"] = 0xff60a17b, ["stony_shore"] = 0xff6da36b, ["stony_peaks"] = 0xff82ac1e,
        ["windswept_forest"] = 0xff6da36b, ["windswept_gravelly_hills"] = 0xff6da36b,
        ["lush_caves"] = 0xff298c4c, ["dripstone_caves"] = 0xff77ab2f, ["deep_dark"] = 0xff77ab2f,
        ["sulfur_caves"] = 0xff77ab2f, ["mushroom_fields"] = 0xff2bbb0f, ["pale_garden"] = 0xff778272,
        ["ocean"] = 0xff71a74d, ["cold_ocean"] = 0xff71a74d, ["lukewarm_ocean"] = 0xff71a74d,
        ["warm_ocean"] = 0xff71a74d, ["deep_ocean"] = 0xff71a74d, ["deep_cold_ocean"] = 0xff71a74d,
        ["deep_lukewarm_ocean"] = 0xff71a74d, ["deep_frozen_ocean"] = 0xff71a74d,
        ["nether_wastes"] = 0xffaea42a, ["basalt_deltas"] = 0xffaea42a, ["crimson_forest"] = 0xffaea42a,
        ["soul_sand_valley"] = 0xffaea42a, ["warped_forest"] = 0xffaea42a, ["the_end"] = 0xff71a74d,
        ["end_barrens"] = 0xff71a74d, ["end_highlands"] = 0xff71a74d, ["end_midlands"] = 0xff71a74d,
        ["small_end_islands"] = 0xff71a74d, ["the_void"] = 0xff71a74d
    };

    private const uint DefaultDryFoliageColor = 0xffa37546;

    // Java Edition 26.3 biome effects or the dry_foliage.png sample at each biome's
    // base temperature and rainfall. The section export carries biome IDs.
    private static readonly IReadOnlyDictionary<string, uint> DryFoliageBiomeColors = new Dictionary<string, uint>(StringComparer.Ordinal)
    {
        ["badlands"] = 0xffa38046, ["basalt_deltas"] = 0xffa38046, ["crimson_forest"] = 0xffa38046,
        ["desert"] = 0xffa38046, ["eroded_badlands"] = 0xffa38046, ["nether_wastes"] = 0xffa38046,
        ["savanna"] = 0xffa38046, ["savanna_plateau"] = 0xffa38046, ["soul_sand_valley"] = 0xffa38046,
        ["warped_forest"] = 0xffa38046, ["windswept_savanna"] = 0xffa38046, ["wooded_badlands"] = 0xffa38046,
        ["bamboo_jungle"] = 0xffa36346, ["jungle"] = 0xffa36346,
        ["birch_forest"] = 0xffa37246, ["old_growth_birch_forest"] = 0xffa37246,
        ["cherry_grove"] = 0xffa17148, ["meadow"] = 0xffa17148,
        ["cold_ocean"] = 0xffa17448, ["deep_cold_ocean"] = 0xffa17448, ["deep_frozen_ocean"] = 0xffa17448,
        ["deep_lukewarm_ocean"] = 0xffa17448, ["deep_ocean"] = 0xffa17448, ["end_barrens"] = 0xffa17448,
        ["end_highlands"] = 0xffa17448, ["end_midlands"] = 0xffa17448, ["lukewarm_ocean"] = 0xffa17448,
        ["lush_caves"] = 0xffa17448, ["ocean"] = 0xffa17448, ["river"] = 0xffa17448,
        ["small_end_islands"] = 0xffa17448, ["the_end"] = 0xffa17448, ["the_void"] = 0xffa17448,
        ["warm_ocean"] = 0xffa17448,
        ["dappled_forest"] = 0xff8c3a04,
        ["dark_forest"] = 0xff7b5334, ["mangrove_swamp"] = 0xff7b5334, ["swamp"] = 0xff7b5334,
        ["flower_forest"] = 0xffa36d46, ["forest"] = 0xffa36d46,
        ["frozen_ocean"] = 0xff8f7a5a, ["frozen_peaks"] = 0xff8f7a5a, ["frozen_river"] = 0xff8f7a5a,
        ["grove"] = 0xff8f7a5a, ["ice_spikes"] = 0xff8f7a5a, ["jagged_peaks"] = 0xff8f7a5a,
        ["snowy_plains"] = 0xff8f7a5a, ["snowy_slopes"] = 0xff8f7a5a, ["snowy_taiga"] = 0xff8f7a5a,
        ["mushroom_fields"] = 0xffa36246,
        ["old_growth_pine_taiga"] = 0xff9c754d,
        ["old_growth_spruce_taiga"] = 0xff9a764f, ["taiga"] = 0xff9a764f,
        ["pale_garden"] = 0xffa0a69c,
        ["snowy_beach"] = 0xff917958,
        ["sparse_jungle"] = 0xffa36646,
        ["stony_peaks"] = 0xffa37946,
        ["stony_shore"] = 0xff967753, ["windswept_forest"] = 0xff967753, ["windswept_gravelly_hills"] = 0xff967753,
        ["windswept_hills"] = 0xff967753
    };

    internal static int? ReadBiomeTint(string id, string textureSuffix, JsonElement block)
    {
        var name = VanillaBlockName(id);
        var biome = block.TryGetProperty("biome", out var biomeElement) && biomeElement.ValueKind == JsonValueKind.String
            ? VanillaBlockName(biomeElement.GetString() ?? "") : "";
        if (name == "leaf_litter") return unchecked((int)DryFoliageBiomeColors.GetValueOrDefault(biome, DefaultDryFoliageColor));
        if (string.IsNullOrWhiteSpace(biome)) return null;

        uint rgb = name switch
        {
            "grass_block" when textureSuffix == "_snow" => 0,
            "grass_block" or "grass_block_side" or "grass_block_top"
                or "grass" or "short_grass" or "tall_grass" or "fern" or "large_fern" or "sugar_cane" or "bush"
                => GrassBiomeColors.GetValueOrDefault(biome, 0xff91bd59u),
            "birch_leaves" => 0xff80a755,
            "spruce_leaves" => 0xff619961,
            "oak_leaves" or "dark_oak_leaves" or "jungle_leaves" or "acacia_leaves" or "azalea_leaves"
                or "flowering_azalea_leaves" or "vine" or "lily_pad" or "small_dripleaf" or "big_dripleaf"
                or "big_dripleaf_stem" or "pitcher_crop" or "mangrove_propagule"
                => FoliageBiomeColors.GetValueOrDefault(biome, 0xff48b518u),
            _ => 0
        };
        return rgb == 0 ? null : unchecked((int)rgb);
    }

    internal static string VanillaBlockName(string id) => id.StartsWith("minecraft:", StringComparison.Ordinal) ? id[10..] : id;

    // Source strength is a property of the block state, not the light measured at its face.
    internal static (int Emission, int Filter, string Suffix) Read(string id, JsonElement block)
    {
        if (!id.StartsWith("minecraft:", StringComparison.Ordinal)) return (0, 0, "");
        var name = id[10..];
        if (name.StartsWith("waxed_", StringComparison.Ordinal) && name.Contains("copper", StringComparison.Ordinal))
            name = name[6..];
        var wet = HasState("waterlogged", "true");
        var lit = HasState("lit", "true") && !wet;
        var suffix = name switch
        {
            "redstone_lamp" when lit => "_on",
            "redstone_torch" or "redstone_wall_torch" when HasState("lit", "false") => "_off",
            "furnace" or "blast_furnace" or "smoker" => lit ? "_front_on" : "_front",
            "campfire" or "soul_campfire" => lit ? "_log_lit" : "_log",
            "cave_vines" or "cave_vines_plant" when HasState("berries", "true") => "_lit",
            "copper_bulb" or "exposed_copper_bulb" or "weathered_copper_bulb" or "oxidized_copper_bulb" =>
                (lit ? "_lit" : "") + (HasState("powered", "true") ? "_powered" : ""),
            "respawn_anchor" => "_side" + Count("charges", 0, 4, 0),
            "vault" => (State("vault_state") switch
            {
                "active" or "unlocking" => "_front_on",
                "ejecting" => "_front_ejecting",
                _ => "_front_off"
            }) + (HasState("ominous", "true") ? "_ominous" : ""),
            "trial_spawner" => (State("trial_spawner_state") is "active" or "waiting_for_reward_ejection" or "ejecting_reward"
                ? "_side_active" : "_side_inactive") + (HasState("ominous", "true") ? "_ominous" : ""),
            "fire" or "soul_fire" => "_0",
            _ when lit && (name == "candle" || name.EndsWith("_candle", StringComparison.Ordinal)) => "_lit",
            _ => ""
        };
        // A catalog entry already names the state texture. JSON supplies the state separately.
        var emission = name switch
        {
            "light" => Count("level", 0, 15, 15),
            "redstone_ore" or "deepslate_redstone_ore" => lit ? 9 : 0,
            "trial_spawner" => State("trial_spawner_state") switch
            {
                "waiting_for_players" => 4,
                "active" or "waiting_for_reward_ejection" or "ejecting_reward" => 8,
                _ => 0
            },
            "sea_pickle" => HasState("waterlogged", "false") ? 0 : 3 * Count("pickles", 1, 4) + 3,
            "sculk_sensor" or "calibrated_sculk_sensor" => HasState("sculk_sensor_phase", "active") ? 1 : 0,
            _ when name == "candle_cake" || name.EndsWith("_candle_cake", StringComparison.Ordinal) => lit ? 3 : 0,
            _ when name == "candle" || name.EndsWith("_candle", StringComparison.Ordinal) => lit ? 3 * Count("candles", 1, 4) : 0,
            _ => TextureEmission(name + suffix)
        };
        return (emission, wet || name is "water" or "ice" || name.EndsWith("_leaves", StringComparison.Ordinal) ? 1 : 0, suffix);

        int Count(string key, int min, int max, int fallback = 1) =>
            int.TryParse(State(key), out var value) ? Math.Clamp(value, min, max) : Math.Max(min, fallback);
        bool HasState(string key, string expected) => State(key) == expected;
        string? State(string key)
        {
            if (block.ValueKind != JsonValueKind.Object || !block.TryGetProperty("props", out var props)
                || props.ValueKind != JsonValueKind.Object
                || !props.TryGetProperty(key, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => value.GetRawText(),
                _ => null
            };
        }
    }

    private static int TextureEmission(string name) => name switch
    {
        "torch" or "wall_torch" or "copper_torch" or "copper_wall_torch" or "火把" or "铜火把" => TorchEmission,
        "redstone_torch" or "redstone_wall_torch" or "红石火把" or "红石_torch" => 7,
        "redstone_lamp_on" or "红石灯_点亮" or "红石灯_on" or "红石_lamp_on" => 15,
        "furnace_front_on" or "blast_furnace_front_on" or "smoker_front_on" or "熔炉_front_on" or "高炉_front_on"
            or "烟熏炉_front_on" or "熔炉_正面_点亮" or "烟熏炉_正面_点亮" or "高炉_正面开启" => 13,
        "campfire_log_lit" or "campfire_fire" or "营火_原木点燃" or "营火_火焰" or "营火_fire" or "营火_log_lit" => 15,
        "soul_torch" or "soul_wall_torch" or "soul_lantern" or "soul_fire_0" or "soul_fire_1" or "soul_campfire_log_lit"
            or "soul_campfire_fire" or "灵魂火把" or "灵魂灯笼" or "灵魂火_0" or "灵魂火_1" or "灵魂营火_原木_点亮"
            or "灵魂营火_火焰" or "灵魂营火_fire" or "灵魂营火_log_lit" => 10,
        "glowstone" or "sea_lantern" or "lantern" or "shroomlight" or "jack_o_lantern" or "lava" or "lava_still" or "lava_flow"
            or "fire_0" or "fire_1" or "beacon" or "end_portal" or "end_gateway" or "conduit" or "荧石" or "海晶灯"
            or "灯笼" or "菌光体" or "南瓜灯" or "熔岩_still" or "熔岩_flow" or "岩浆_静止" or "岩浆_流动"
            or "火_0" or "火_1" or "信标" or "潮涌核心" => 15,
        "ochre_froglight" or "verdant_froglight" or "pearlescent_froglight" or "ochre_froglight_side" or "ochre_froglight_top"
            or "verdant_froglight_side" or "verdant_froglight_top" or "pearlescent_froglight_side" or "pearlescent_froglight_top" => 15,
        "copper_lantern" or "exposed_copper_lantern" or "weathered_copper_lantern" or "oxidized_copper_lantern"
            or "铜灯笼" or "斑驳的铜灯笼" or "风化的铜灯笼" or "锈蚀的铜灯笼" or "氧化的铜灯笼" => 15,
        "赭黄蛙明灯_侧面" or "赭黄蛙明灯_顶部" or "赭黄蛙明灯_side" or "赭黄蛙明灯_top"
            or "青翠蛙明灯_侧面" or "青翠蛙明灯_顶部" or "青翠蛙明灯_side" or "青翠蛙明灯_top"
            or "珠光蛙明灯_侧面" or "珠光蛙明灯_顶部" or "珠光蛙明灯_side" or "珠光蛙明灯_top" => 15,
        "copper_bulb_lit" or "copper_bulb_lit_powered" or "铜灯_点亮" or "铜灯_点亮充能"
            or "铜灯_lit" or "铜灯_lit_powered" or "铜灯泡_lit" or "铜灯泡_lit_powered" => 15,
        "exposed_copper_bulb_lit" or "exposed_copper_bulb_lit_powered" or "斑驳的铜灯_点亮" or "斑驳的铜灯_点亮充能"
            or "斑驳的铜灯_lit" or "斑驳的铜灯_lit_powered" => 12,
        "weathered_copper_bulb_lit" or "weathered_copper_bulb_lit_powered" or "风化的铜灯_点亮" or "风化的铜灯_点亮充能"
            or "锈蚀的铜灯_lit" or "锈蚀的铜灯_lit_powered" => 8,
        "oxidized_copper_bulb_lit" or "oxidized_copper_bulb_lit_powered" or "氧化的铜灯_点亮" or "氧化的铜灯_点亮充能"
            or "氧化的铜灯_lit" or "氧化的铜灯_lit_powered" => 4,
        "end_rod" or "末地烛" or "cave_vines_lit" or "cave_vines_plant_lit" or "洞穴藤蔓_发光" or "洞穴藤蔓植株_发光"
            or "洞穴藤蔓_lit" or "洞穴藤蔓_plant_lit" or "洞穴藤蔓植株_lit" => 14,
        "nether_portal" or "下界传送门" => 11,
        "crying_obsidian" or "哭泣的黑曜石" => 10,
        "glow_lichen" or "发光地衣" => 7,
        "sea_pickle" or "海泡菜" => 6,
        "firefly_bush" or "firefly_bush_emissive" or "萤火虫灌木" or "萤火虫灌木丛" or "萤火虫灌木_发光" or "萤火虫灌木_emissive" => 2,
        "sculk_catalyst" or "sculk_catalyst_side" or "sculk_catalyst_top" or "sculk_catalyst_bottom"
            or "sculk_catalyst_side_bloom" or "sculk_catalyst_top_bloom" => 6,
        _ when name.StartsWith("幽匿催发体_", StringComparison.Ordinal) => 6,
        _ when name.StartsWith("末地传送门框架_", StringComparison.Ordinal) => 1,
        _ when name.StartsWith("宝库_", StringComparison.Ordinal) && (name.Contains("_off") || name.Contains("_关闭")) => 6,
        _ when name.StartsWith("宝库_", StringComparison.Ordinal) && (name.Contains("_on") || name.Contains("_开启")
            || name.Contains("_ejecting") || name.Contains("_喷出")) => 12,
        _ when name.StartsWith("试炼刷怪笼_", StringComparison.Ordinal) && (name.Contains("_active") || name.Contains("_激活")
            || name.Contains("_ejecting_reward") || name.Contains("_喷出奖励")) => 8,
        "end_portal_frame" or "end_portal_frame_side" or "end_portal_frame_top" or "end_portal_frame_eye"
            or "sculk_sensor_tendril_active" => 1,
        "vault_front_off" or "vault_front_off_ominous" or "vault_side_off" or "vault_side_off_ominous" => 6,
        "vault_front_on" or "vault_front_on_ominous" or "vault_side_on" or "vault_side_on_ominous"
            or "vault_front_ejecting" or "vault_front_ejecting_ominous" or "vault_top_ejecting" or "vault_top_ejecting_ominous" => 12,
        "trial_spawner_side_active" or "trial_spawner_side_active_ominous" or "trial_spawner_top_active"
            or "trial_spawner_top_active_ominous" or "trial_spawner_top_ejecting_reward" or "trial_spawner_top_ejecting_reward_ominous" => 8,
        "amethyst_cluster" or "紫水晶簇" => 5,
        "large_amethyst_bud" or "大型紫水晶芽" => 4,
        "medium_amethyst_bud" or "中型紫水晶芽" => 2,
        "small_amethyst_bud" or "小型紫水晶芽" or "brewing_stand" or "brewing_stand_base" or "brown_mushroom"
            or "dragon_egg" or "酿造台" or "酿造台_底座" or "酿造台_base" or "棕色蘑菇" or "龙蛋" => 1,
        "magma" or "magma_block" or "岩浆块" => 3,
        "respawn_anchor_side1" or "重生锚_侧面1" or "重生锚_side1" => 3,
        "respawn_anchor_side2" or "重生锚_侧面2" or "重生锚_side2" => 7,
        "respawn_anchor_side3" or "重生锚_侧面3" or "重生锚_side3" => 11,
        "respawn_anchor_side4" or "respawn_anchor_top" or "重生锚_侧面4" or "重生锚_side4" or "重生锚_顶部" or "重生锚_top" => 15,
        "candle_lit" or "蜡烛_点亮" or "蜡烛_lit" => 3,
        _ when name.EndsWith("_candle_lit", StringComparison.Ordinal) || name.EndsWith("蜡烛_点亮", StringComparison.Ordinal)
            || name.EndsWith("蜡烛_lit", StringComparison.Ordinal) => 3,
        _ => 0
    };
}
