using System.Collections.Generic;
using ArTable.Core.World;

namespace ArTable.Core.Protocol
{
    public sealed class ServerHello
    {
        public int Protocol;
        public string Server;
        public string Minecraft;
    }

    public sealed class RegionInfo
    {
        public string Dimension;
        public Region Region;
        public string PaletteVersion;
        public int SectionCount;
    }

    public readonly struct BlockChange
    {
        public readonly int X, Y, Z;
        public readonly string State;

        public BlockChange(int x, int y, int z, string state)
        {
            X = x;
            Y = y;
            Z = z;
            State = state;
        }

        public override string ToString() => $"{X} {Y} {Z} -> {State}";
    }

    public sealed class BlockUpdate
    {
        public List<BlockChange> Blocks = new List<BlockChange>();
    }
}
