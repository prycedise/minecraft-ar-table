using System.Collections.Generic;

namespace ArTable.Core.World
{
    /// <summary>
    /// Placeholder look for blocks until a texture atlas exists: one flat colour per block plus a
    /// render kind. Exact names first, then keyword rules, then a stable colour from the name's hash.
    /// </summary>
    public static class BlockAppearance
    {
        private static readonly HashSet<string> EmptyBlocks = new HashSet<string>
        {
            "air", "cave_air", "void_air", "light", "barrier", "structure_void",
        };

        private static readonly HashSet<string> TransparentBlocks = new HashSet<string>
        {
            "water", "ice", "frosted_ice", "slime_block", "honey_block", "bubble_column",
        };

        private static readonly HashSet<string> DecorationBlocks = new HashSet<string>
        {
            "short_grass", "tall_grass", "fern", "large_fern", "dead_bush", "seagrass", "tall_seagrass",
            "kelp", "kelp_plant", "dandelion", "poppy", "blue_orchid", "allium", "azure_bluet", "oxeye_daisy",
            "cornflower", "lily_of_the_valley", "wither_rose", "torchflower", "sunflower", "lilac", "rose_bush",
            "peony", "pitcher_plant", "sugar_cane", "vine", "glow_lichen", "sweet_berry_bush", "cobweb",
            "brown_mushroom", "red_mushroom", "lever", "tripwire", "tripwire_hook", "redstone_wire", "ladder",
            "snow", "pink_petals", "wildflowers", "leaf_litter", "bush", "firefly_bush", "short_dry_grass",
            "tall_dry_grass", "hanging_roots", "spore_blossom", "cave_vines", "cave_vines_plant",
            "twisting_vines", "twisting_vines_plant", "weeping_vines", "weeping_vines_plant", "nether_sprouts",
            "crimson_roots", "warped_roots", "crimson_fungus", "warped_fungus", "lily_pad", "big_dripleaf_stem",
            "small_dripleaf", "fire", "soul_fire", "wheat", "carrots", "potatoes", "beetroots", "nether_wart",
            "melon_stem", "pumpkin_stem", "attached_melon_stem", "attached_pumpkin_stem", "end_rod",
            "lightning_rod", "chain", "iron_bars", "string", "scaffolding", "pointed_dripstone",
        };

        private static readonly string[] DecorationSuffixes =
        {
            "_tulip", "_sapling", "_torch", "torch", "_button", "_pressure_plate", "rail", "_sign", "_banner",
            "_carpet", "_coral", "_coral_fan", "_candle", "candle", "_propagule", "_head", "_skull",
            "_door", "_trapdoor", "_pane", "_flower_pot", "flower_pot", "_amethyst_bud", "_cluster",
        };

        private static readonly Dictionary<string, int> Colors = new Dictionary<string, int>
        {
            ["stone"] = 0x7d7d7d, ["cobblestone"] = 0x7a7a7a, ["mossy_cobblestone"] = 0x6e7a5e,
            ["granite"] = 0x9a6b56, ["diorite"] = 0xbdbdbd, ["andesite"] = 0x888888, ["deepslate"] = 0x4d4d50,
            ["cobbled_deepslate"] = 0x4a4a4d, ["tuff"] = 0x6c6d66, ["calcite"] = 0xdfe0dc, ["bedrock"] = 0x555555,
            ["grass_block"] = 0x5d9b3c, ["dirt"] = 0x866043, ["coarse_dirt"] = 0x77553b, ["rooted_dirt"] = 0x90684d,
            ["podzol"] = 0x5b3f1d, ["mycelium"] = 0x6f6265, ["mud"] = 0x3c393d, ["clay"] = 0xa0a6b3,
            ["dirt_path"] = 0x947a41, ["farmland"] = 0x6e4a2d, ["gravel"] = 0x837f7e,
            ["sand"] = 0xdbcfa3, ["red_sand"] = 0xbe6621, ["sandstone"] = 0xd8cb9b, ["red_sandstone"] = 0xb5621f,
            ["snow_block"] = 0xf5fbfb, ["powder_snow"] = 0xf8fdfd, ["ice"] = 0x91b7fd, ["packed_ice"] = 0x8db4fa,
            ["blue_ice"] = 0x74a8fd, ["water"] = 0x3f76e4, ["lava"] = 0xd25a12, ["obsidian"] = 0x0f0b19,
            ["netherrack"] = 0x6f3534, ["soul_sand"] = 0x513e32, ["soul_soil"] = 0x4b3a2f, ["glowstone"] = 0xaa8654,
            ["end_stone"] = 0xdbde9e, ["magma_block"] = 0x8e3f1f, ["basalt"] = 0x4c4b50, ["blackstone"] = 0x2a2328,
            ["coal_ore"] = 0x6a6a6a, ["iron_ore"] = 0x88817a, ["copper_ore"] = 0x7c7d71, ["gold_ore"] = 0x918b6f,
            ["redstone_ore"] = 0x8c6d6d, ["lapis_ore"] = 0x6a7590, ["diamond_ore"] = 0x7a9091, ["emerald_ore"] = 0x6c8873,
            ["iron_block"] = 0xdcdcdc, ["gold_block"] = 0xf6d03d, ["diamond_block"] = 0x62ede4,
            ["emerald_block"] = 0x2acb57, ["redstone_block"] = 0xaf1805, ["lapis_block"] = 0x1e43a0,
            ["coal_block"] = 0x101010, ["copper_block"] = 0xc06c50, ["glass"] = 0xc0dce4, ["bricks"] = 0x966153,
            ["stone_bricks"] = 0x7a7a7a, ["bookshelf"] = 0x75603b, ["crafting_table"] = 0x7a5532,
            ["furnace"] = 0x6e6e6e, ["chest"] = 0xa2722f, ["tnt"] = 0xc23a26, ["pumpkin"] = 0xc6761b,
            ["melon"] = 0x6f9324, ["hay_block"] = 0xa68b0c, ["cactus"] = 0x5a8a2c, ["bamboo"] = 0x5f8a2a,
            ["moss_block"] = 0x596e2d, ["sponge"] = 0xc3c04a, ["terracotta"] = 0x985e43,
        };

        // keyword -> colour, checked in order against the block name
        private static readonly (string keyword, int color)[] Keywords =
        {
            ("water", 0x3f76e4), ("lava", 0xd25a12),
            // more specific names first: "dark_oak_leaves" also contains "oak_leaves"
            ("dark_oak_leaves", 0x3d6b1f), ("pale_oak_leaves", 0x9fa58f), ("oak_leaves", 0x4c7a2a),
            ("birch_leaves", 0x6b8f3e), ("spruce_leaves", 0x3d5e3d), ("jungle_leaves", 0x3c8c1e),
            ("acacia_leaves", 0x5a8a23), ("mangrove_leaves", 0x4f7f23), ("cherry_leaves", 0xe8b4c8),
            ("azalea_leaves", 0x5f7d2c), ("leaves", 0x4c7a2a),
            ("birch_log", 0xd8d7d2), ("birch_wood", 0xd8d7d2), ("birch", 0xc5b37b),
            ("spruce_log", 0x3b2a17), ("spruce", 0x735531), ("dark_oak_log", 0x3c2e1a), ("dark_oak", 0x4a321a),
            ("jungle_log", 0x55441b), ("jungle", 0xa07350), ("acacia_log", 0x676157), ("acacia", 0xa85a32),
            ("mangrove_log", 0x544429), ("mangrove", 0x763531), ("cherry_log", 0x351b1f), ("cherry", 0xe2b2a6),
            ("pale_oak", 0xe3d9d6), ("crimson", 0x6a3449), ("warped", 0x2b6963), ("bamboo", 0xc4af52),
            ("oak_log", 0x6d5532), ("oak_wood", 0x6d5532), ("oak", 0xa2834f), ("_log", 0x6d5532), ("planks", 0xa2834f),
            ("white_", 0xe9ecec), ("orange_", 0xf07613), ("magenta_", 0xbd44b3), ("light_blue_", 0x3aafd9),
            ("yellow_", 0xf8c527), ("lime_", 0x70b919), ("pink_", 0xed8dac), ("light_gray_", 0x8e8e86),
            ("gray_", 0x3e4447), ("cyan_", 0x158991), ("purple_", 0x792aac), ("blue_", 0x35399d),
            ("brown_", 0x724728), ("green_", 0x546d1b), ("red_", 0xa12722), ("black_", 0x141519),
            ("copper", 0xc06c50), ("deepslate", 0x4d4d50), ("blackstone", 0x2a2328), ("nether_brick", 0x2c1519),
            ("quartz", 0xebe5de), ("prismarine", 0x5fa696), ("purpur", 0xa97ea9), ("end_stone", 0xdbde9e),
            ("sandstone", 0xd8cb9b), ("brick", 0x966153), ("stone", 0x7d7d7d), ("cobble", 0x7a7a7a),
            ("glass", 0xc0dce4), ("ore", 0x7d7d7d), ("sculk", 0x0d1e24), ("amethyst", 0x8562bf),
            ("dripstone", 0x86634f), ("mushroom", 0xa58c6d), ("coral", 0xc7559b), ("concrete", 0x808080),
        };

        public static BlockKind Kind(string name)
        {
            if (EmptyBlocks.Contains(name)) return BlockKind.Empty;
            if (TransparentBlocks.Contains(name)) return BlockKind.Transparent;
            if (name.Contains("glass") && !name.EndsWith("_pane")) return BlockKind.Transparent;
            if (DecorationBlocks.Contains(name)) return BlockKind.Decoration;
            foreach (string suffix in DecorationSuffixes)
                if (name.EndsWith(suffix)) return BlockKind.Decoration;
            return BlockKind.Opaque;
        }

        public static Rgb Color(string name)
        {
            if (Colors.TryGetValue(name, out int exact)) return Rgb.Hex(exact);
            foreach (var (keyword, color) in Keywords)
                if (name.Contains(keyword)) return Rgb.Hex(color);
            return HashColor(name);
        }

        /// <summary>Muted colour derived from a stable (FNV-1a) hash so unknown blocks are distinguishable.</summary>
        private static Rgb HashColor(string name)
        {
            uint h = 2166136261;
            foreach (char c in name)
            {
                h ^= c;
                h *= 16777619;
            }
            return new Rgb((byte)(90 + h % 120), (byte)(90 + (h >> 8) % 120), (byte)(90 + (h >> 16) % 120));
        }
    }
}
