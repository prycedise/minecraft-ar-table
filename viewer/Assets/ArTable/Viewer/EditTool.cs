using ArTable.Core.World;

namespace ArTable.Viewer
{
    /// <summary>What a select does to the block it points at: nothing, break it, or place the chosen block against it.</summary>
    public sealed class EditTool
    {
        public enum ToolMode
        {
            Look,
            Break,
            Place,
        }

        /// <summary>Blocks offered for placing. Plain full cubes, so they show up in the miniature.</summary>
        public static readonly string[] Blocks =
        {
            "minecraft:stone",
            "minecraft:oak_planks",
            "minecraft:cobblestone",
            "minecraft:bricks",
            "minecraft:glass",
            "minecraft:oak_log[axis=y]",
            "minecraft:dirt",
            "minecraft:grass_block[snowy=false]",
            "minecraft:sand",
            "minecraft:white_wool",
            "minecraft:red_wool",
            "minecraft:gold_block",
        };

        public ToolMode Mode { get; set; } = ToolMode.Look;
        public int BlockIndex { get; private set; }
        public string Block => Blocks[BlockIndex];
        public string BlockLabel => Label(Block);

        public void NextMode() => Mode = (ToolMode)(((int)Mode + 1) % 3);
        public void NextBlock() => BlockIndex = (BlockIndex + 1) % Blocks.Length;

        /// <summary>"minecraft:oak_log[axis=y]" -> "Oak log"</summary>
        public static string Label(string state)
        {
            string name = BlockRegistry.BlockName(state).Replace('_', ' ');
            return name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);
        }
    }
}
