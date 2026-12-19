using System.Collections.Generic;

namespace ArTable.Core.World
{
    public enum BlockKind : byte
    {
        /// <summary>Not drawn and hides nothing (air).</summary>
        Empty,
        /// <summary>Full cube that hides the faces of neighbours.</summary>
        Opaque,
        /// <summary>Drawn as a cube but does not hide neighbours (water, glass). Same-type faces between two of them are skipped.</summary>
        Transparent,
        /// <summary>Small non-cube blocks (flowers, grass, torches). Not drawn yet and hides nothing.</summary>
        Decoration,
    }

    /// <summary>RGB colour with 8 bits per channel.</summary>
    public readonly struct Rgb
    {
        public readonly byte R, G, B;

        public Rgb(byte r, byte g, byte b)
        {
            R = r;
            G = g;
            B = b;
        }

        public static Rgb Hex(int rgb) => new Rgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        public Rgb Scale(float f)
        {
            return new Rgb(Clamp(R * f), Clamp(G * f), Clamp(B * f));
        }

        private static byte Clamp(float v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v + 0.5f);

        public override string ToString() => $"#{R:x2}{G:x2}{B:x2}";
    }

    public sealed class BlockInfo
    {
        public readonly int Id;
        /// <summary>Full state string as sent by the server, e.g. minecraft:oak_log[axis=y].</summary>
        public readonly string State;
        /// <summary>Block name without namespace or properties, e.g. oak_log.</summary>
        public readonly string Name;
        public readonly BlockKind Kind;
        public readonly Rgb Color;

        public BlockInfo(int id, string state, string name, BlockKind kind, Rgb color)
        {
            Id = id;
            State = state;
            Name = name;
            Kind = kind;
            Color = color;
        }

        public bool IsOpaque => Kind == BlockKind.Opaque;
        public bool IsDrawn => Kind == BlockKind.Opaque || Kind == BlockKind.Transparent;
    }

    /// <summary>
    /// Interns block state strings to small integer ids. Id 0 is always air.
    /// Not thread-safe: use from one thread.
    /// </summary>
    public sealed class BlockRegistry
    {
        public const int AirId = 0;
        public const string Air = "minecraft:air";

        private readonly List<BlockInfo> _blocks = new List<BlockInfo>();
        private readonly Dictionary<string, int> _ids = new Dictionary<string, int>();

        public BlockRegistry()
        {
            GetOrAdd(Air);
        }

        public int Count => _blocks.Count;

        public BlockInfo this[int id] => _blocks[id];

        /// <summary>The id of a state already in the registry, without adding it.</summary>
        public bool TryGetId(string state, out int id) => _ids.TryGetValue(state, out id);

        public int GetOrAdd(string state)
        {
            if (_ids.TryGetValue(state, out int id))
                return id;
            id = _blocks.Count;
            string name = BlockName(state);
            _blocks.Add(new BlockInfo(id, state, name, BlockAppearance.Kind(name), BlockAppearance.Color(name)));
            _ids[state] = id;
            return id;
        }

        /// <summary>"minecraft:oak_log[axis=y]" becomes "oak_log".</summary>
        public static string BlockName(string state)
        {
            int start = state.IndexOf(':') + 1;
            int end = state.IndexOf('[');
            if (end < 0) end = state.Length;
            if (start > end) start = 0;
            return state.Substring(start, end - start);
        }
    }
}
