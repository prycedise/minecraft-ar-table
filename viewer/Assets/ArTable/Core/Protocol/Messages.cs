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

    /// <summary>
    /// The device's pose in Minecraft world coordinates. Yaw and pitch are Minecraft angles in degrees:
    /// yaw 0 faces +Z (south), 90 faces -X (west); pitch +90 looks straight down.
    /// </summary>
    public readonly struct DevicePose
    {
        public readonly double X, Y, Z;
        public readonly float Yaw, Pitch;
        /// <summary>The user's head size in blocks at the current scale; 0 means not sent.</summary>
        public readonly double HeadSize;

        public DevicePose(double x, double y, double z, float yaw, float pitch, double headSize = 0)
        {
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Pitch = pitch;
            HeadSize = headSize;
        }

        public override string ToString() => $"({X:0.##}, {Y:0.##}, {Z:0.##}) yaw {Yaw:0.#} pitch {Pitch:0.#}";
    }

    public sealed class BlockUpdate
    {
        public List<BlockChange> Blocks = new List<BlockChange>();
    }
}
