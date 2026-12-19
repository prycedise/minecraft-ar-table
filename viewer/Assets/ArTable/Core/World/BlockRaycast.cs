using System;

namespace ArTable.Core.World
{
    /// <summary>The block a ray hit, and the face it entered through (the normal points back at the ray).</summary>
    public readonly struct BlockHit
    {
        public readonly int X, Y, Z;
        public readonly int NormalX, NormalY, NormalZ;
        /// <summary>Distance from the ray origin to the face, in blocks.</summary>
        public readonly double Distance;

        public BlockHit(int x, int y, int z, int nx, int ny, int nz, double distance)
        {
            X = x; Y = y; Z = z;
            NormalX = nx; NormalY = ny; NormalZ = nz;
            Distance = distance;
        }

        /// <summary>Where a block placed against the hit face goes.</summary>
        public (int x, int y, int z) Adjacent => (X + NormalX, Y + NormalY, Z + NormalZ);

        public override string ToString() => $"{X} {Y} {Z} face ({NormalX},{NormalY},{NormalZ})";
    }

    /// <summary>
    /// Finds the first solid block along a ray through the region, in world block coordinates
    /// (voxel traversal after Amanatides and Woo). Air, fluids and undrawn decorations are passed through.
    /// </summary>
    public static class BlockRaycast
    {
        public static bool Cast(WorldStore world, double ox, double oy, double oz, double dx, double dy, double dz,
            double maxDistance, out BlockHit hit)
        {
            hit = default;
            if (!world.Region.HasValue) return false;
            Region r = world.Region.Value;
            double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 1e-12) return false;
            dx /= length; dy /= length; dz /= length;

            // clip to the region's box; the face we enter through is the normal if the first block is solid
            double tEnter = 0, tExit = maxDistance;
            int enterAxis = -1;
            if (!Slab(ox, dx, r.OriginX, r.OriginX + r.SizeX, 0, ref tEnter, ref tExit, ref enterAxis) ||
                !Slab(oy, dy, r.OriginY, r.OriginY + r.SizeY, 1, ref tEnter, ref tExit, ref enterAxis) ||
                !Slab(oz, dz, r.OriginZ, r.OriginZ + r.SizeZ, 2, ref tEnter, ref tExit, ref enterAxis))
                return false;

            double sx = ox + dx * tEnter, sy = oy + dy * tEnter, sz = oz + dz * tEnter;
            int x = Clamp((int)Math.Floor(sx), r.OriginX, r.OriginX + r.SizeX - 1);
            int y = Clamp((int)Math.Floor(sy), r.OriginY, r.OriginY + r.SizeY - 1);
            int z = Clamp((int)Math.Floor(sz), r.OriginZ, r.OriginZ + r.SizeZ - 1);
            int stepX = Math.Sign(dx), stepY = Math.Sign(dy), stepZ = Math.Sign(dz);
            double tMaxX = NextBoundary(sx, dx, x, tEnter), tMaxY = NextBoundary(sy, dy, y, tEnter), tMaxZ = NextBoundary(sz, dz, z, tEnter);
            double tDeltaX = dx != 0 ? Math.Abs(1 / dx) : double.PositiveInfinity;
            double tDeltaY = dy != 0 ? Math.Abs(1 / dy) : double.PositiveInfinity;
            double tDeltaZ = dz != 0 ? Math.Abs(1 / dz) : double.PositiveInfinity;

            int nx = enterAxis == 0 ? -stepX : 0, ny = enterAxis == 1 ? -stepY : 0, nz = enterAxis == 2 ? -stepZ : 0;
            double t = tEnter;
            while (t <= tExit)
            {
                if (IsTarget(world, world.GetBlock(x, y, z)))
                {
                    hit = new BlockHit(x, y, z, nx, ny, nz, t);
                    return true;
                }
                if (tMaxX < tMaxY && tMaxX < tMaxZ)
                {
                    x += stepX; t = tMaxX; tMaxX += tDeltaX; nx = -stepX; ny = 0; nz = 0;
                }
                else if (tMaxY < tMaxZ)
                {
                    y += stepY; t = tMaxY; tMaxY += tDeltaY; nx = 0; ny = -stepY; nz = 0;
                }
                else
                {
                    z += stepZ; t = tMaxZ; tMaxZ += tDeltaZ; nx = 0; ny = 0; nz = -stepZ;
                }
                if (!r.Contains(x, y, z)) return false;
            }
            return false;
        }

        /// <summary>Solid blocks you can see: drawn and not a fluid.</summary>
        public static bool IsTarget(WorldStore world, int id)
        {
            if (id == BlockRegistry.AirId) return false;
            BlockInfo info = world.Registry[id];
            return (info.IsDrawn || world.Textures.HasModel(world.Registry, id)) && !info.Name.EndsWith("water") && !info.Name.EndsWith("lava");
        }

        private static bool Slab(double o, double d, double min, double max, int axis, ref double tEnter, ref double tExit, ref int enterAxis)
        {
            if (Math.Abs(d) < 1e-12) return o >= min && o <= max;
            double t1 = (min - o) / d, t2 = (max - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            if (t1 > tEnter)
            {
                tEnter = t1;
                enterAxis = axis;
            }
            if (t2 < tExit) tExit = t2;
            return tEnter <= tExit;
        }

        private static double NextBoundary(double s, double d, int cell, double t0)
        {
            if (d > 0) return t0 + (cell + 1 - s) / d;
            if (d < 0) return t0 + (cell - s) / d;
            return double.PositiveInfinity;
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : v > max ? max : v;
    }
}
