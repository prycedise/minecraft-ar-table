using System;
using System.Collections.Generic;
using ArTable.Core.World;

namespace ArTable.Core.Protocol
{
    /// <summary>
    /// One 16x16x16 section: a palette of block state strings and run-length encoded indices.
    /// Block order is x fastest, then z, then y. See docs/protocol.md.
    /// </summary>
    public sealed class SectionSnapshot
    {
        public const int Size = 16;
        public const int Volume = Size * Size * Size;

        public SectionPos Position { get; }
        public IReadOnlyList<string> Palette { get; }
        /// <summary>Flat [length, paletteIndex, length, paletteIndex, ...] pairs.</summary>
        public int[] Runs { get; }

        public SectionSnapshot(SectionPos position, IReadOnlyList<string> palette, int[] runs)
        {
            Position = position;
            Palette = palette;
            Runs = runs;
        }

        public static int LocalIndex(int lx, int ly, int lz) => (ly * Size + lz) * Size + lx;

        /// <summary>Expands the runs into 4096 palette indices, validating them.</summary>
        public int[] DecodeIndices()
        {
            if (Runs.Length % 2 != 0)
                throw new ProtocolException("indices must contain [length, paletteIndex] pairs");
            var output = new int[Volume];
            int pos = 0;
            for (int i = 0; i < Runs.Length; i += 2)
            {
                int length = Runs[i];
                int index = Runs[i + 1];
                if (length <= 0 || pos + length > Volume)
                    throw new ProtocolException($"bad run length {length} at block {pos}");
                if (index < 0 || index >= Palette.Count)
                    throw new ProtocolException($"palette index {index} out of range (palette size {Palette.Count})");
                for (int j = 0; j < length; j++) output[pos + j] = index;
                pos += length;
            }
            if (pos != Volume)
                throw new ProtocolException($"runs cover {pos} blocks, expected {Volume}");
            return output;
        }

        /// <summary>Encodes a section from a function of local coordinates. Used by tests and fakes.</summary>
        public static SectionSnapshot Encode(SectionPos position, Func<int, int, int, string> stateAtLocal)
        {
            var palette = new List<string>();
            var lookup = new Dictionary<string, int>();
            var runs = new List<int>();
            int current = -1, length = 0;
            for (int ly = 0; ly < Size; ly++)
            for (int lz = 0; lz < Size; lz++)
            for (int lx = 0; lx < Size; lx++)
            {
                string state = stateAtLocal(lx, ly, lz);
                if (!lookup.TryGetValue(state, out int index))
                {
                    index = palette.Count;
                    palette.Add(state);
                    lookup[state] = index;
                }
                if (index == current)
                {
                    length++;
                }
                else
                {
                    if (length > 0)
                    {
                        runs.Add(length);
                        runs.Add(current);
                    }
                    current = index;
                    length = 1;
                }
            }
            runs.Add(length);
            runs.Add(current);
            return new SectionSnapshot(position, palette, runs.ToArray());
        }
    }
}
