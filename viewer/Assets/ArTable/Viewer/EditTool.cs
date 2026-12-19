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

        public ToolMode Mode { get; set; } = ToolMode.Look;

        /// <summary>Nine blocks to place, filled from the inventory; the selected one is placed.</summary>
        public Hotbar Hotbar { get; } = new Hotbar();

        /// <summary>The block Place puts down; null if the selected hotbar slot is empty.</summary>
        public string Block => Hotbar.SelectedState;
        public string BlockLabel => Block == null ? "(empty)" : Label(Block);

        public void NextMode() => Mode = (ToolMode)(((int)Mode + 1) % 3);
        public void NextBlock() => Hotbar.Select(Hotbar.Selected + 1);

        /// <summary>"minecraft:oak_log[axis=y]" -> "Oak log"</summary>
        public static string Label(string state)
        {
            string name = BlockRegistry.BlockName(state).Replace('_', ' ');
            return name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);
        }
    }
}
