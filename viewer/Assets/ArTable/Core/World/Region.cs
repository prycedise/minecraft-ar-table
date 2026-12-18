using System;
using System.Collections.Generic;

namespace ArTable.Core.World
{
    /// <summary>Section coordinates: block coordinate divided by 16, rounded down.</summary>
    public readonly struct SectionPos : IEquatable<SectionPos>
    {
        public readonly int X, Y, Z;

        public SectionPos(int x, int y, int z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public static SectionPos FromBlock(int x, int y, int z)
        {
            return new SectionPos(x >> 4, y >> 4, z >> 4);
        }

        public bool Equals(SectionPos other) => X == other.X && Y == other.Y && Z == other.Z;
        public override bool Equals(object obj) => obj is SectionPos other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public override string ToString() => $"[{X}, {Y}, {Z}]";
    }

    /// <summary>Axis-aligned box of blocks in world coordinates. Origin is the minimum corner (inclusive).</summary>
    public readonly struct Region : IEquatable<Region>
    {
        public readonly int OriginX, OriginY, OriginZ;
        public readonly int SizeX, SizeY, SizeZ;

        public Region(int originX, int originY, int originZ, int sizeX, int sizeY, int sizeZ)
        {
            if (sizeX <= 0 || sizeY <= 0 || sizeZ <= 0)
                throw new ArgumentException($"Region size must be positive, got {sizeX}x{sizeY}x{sizeZ}");
            OriginX = originX;
            OriginY = originY;
            OriginZ = originZ;
            SizeX = sizeX;
            SizeY = sizeY;
            SizeZ = sizeZ;
        }

        public int MaxX => OriginX + SizeX - 1;
        public int MaxY => OriginY + SizeY - 1;
        public int MaxZ => OriginZ + SizeZ - 1;
        public long Volume => (long)SizeX * SizeY * SizeZ;

        public bool Contains(int x, int y, int z)
        {
            return x >= OriginX && x <= MaxX && y >= OriginY && y <= MaxY && z >= OriginZ && z <= MaxZ;
        }

        /// <summary>Every section the region touches, same order as the mod sends them.</summary>
        public List<SectionPos> Sections()
        {
            var list = new List<SectionPos>();
            for (int sy = OriginY >> 4; sy <= MaxY >> 4; sy++)
            for (int sz = OriginZ >> 4; sz <= MaxZ >> 4; sz++)
            for (int sx = OriginX >> 4; sx <= MaxX >> 4; sx++)
                list.Add(new SectionPos(sx, sy, sz));
            return list;
        }

        public bool Equals(Region o) =>
            OriginX == o.OriginX && OriginY == o.OriginY && OriginZ == o.OriginZ &&
            SizeX == o.SizeX && SizeY == o.SizeY && SizeZ == o.SizeZ;

        public override bool Equals(object obj) => obj is Region other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(OriginX, OriginY, OriginZ, SizeX, SizeY, SizeZ);
        public override string ToString() => $"({OriginX}, {OriginY}, {OriginZ})..({MaxX}, {MaxY}, {MaxZ}) {SizeX}x{SizeY}x{SizeZ}";
    }
}
