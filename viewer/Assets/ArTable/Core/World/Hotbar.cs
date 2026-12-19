using System;

namespace ArTable.Core.World
{
    /// <summary>
    /// Nine block slots like the game's hotbar, one of them selected. The inventory fills the selected slot;
    /// the selected block is what Place puts down. Saved as one line of text.
    /// </summary>
    public sealed class Hotbar
    {
        public const int Size = 9;

        public static readonly string[] Defaults =
        {
            "minecraft:stone",
            "minecraft:oak_planks",
            "minecraft:cobblestone",
            "minecraft:bricks",
            "minecraft:glass",
            "minecraft:oak_log[axis=y]",
            "minecraft:dirt",
            "minecraft:grass_block[snowy=false]",
            "minecraft:white_wool",
        };

        private readonly string[] _slots = (string[])Defaults.Clone();
        private int _selected;

        /// <summary>Slot contents; null is an empty slot.</summary>
        public string this[int slot] => _slots[slot];

        public int Selected
        {
            get => _selected;
            set => _selected = ((value % Size) + Size) % Size;
        }

        /// <summary>The block Place uses; null if the selected slot is empty.</summary>
        public string SelectedState => _slots[_selected];

        /// <summary>Goes up on every change, so views know when to redraw.</summary>
        public int Version { get; private set; }

        public void Set(int slot, string state)
        {
            if (slot < 0 || slot >= Size) throw new ArgumentOutOfRangeException(nameof(slot));
            _slots[slot] = string.IsNullOrEmpty(state) ? null : state;
            Version++;
        }

        public void Select(int slot)
        {
            Selected = slot;
            Version++;
        }

        /// <summary>
        /// Puts a block in the selected slot, as picking from the creative inventory does. If the block is
        /// already in another slot, that slot is selected instead, so the hotbar does not fill with copies.
        /// </summary>
        public void Pick(string state)
        {
            int existing = Array.IndexOf(_slots, state);
            if (existing >= 0) Select(existing);
            else Set(_selected, state);
        }

        /// <summary>"selected|state|state|..." with empty slots as empty text.</summary>
        public string Save() => _selected + "|" + string.Join("|", Array.ConvertAll(_slots, s => s ?? ""));

        /// <summary>Restores what <see cref="Save"/> wrote. Returns false (and changes nothing) if the text is not a hotbar.</summary>
        public bool Load(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split('|');
            if (parts.Length != Size + 1 || !int.TryParse(parts[0], out int selected)) return false;
            for (int i = 0; i < Size; i++) _slots[i] = parts[i + 1].Length == 0 ? null : parts[i + 1];
            Selected = selected;
            Version++;
            return true;
        }
    }
}
