using ArTable.Core.World;

namespace ArTable.Core.Meshing
{
    /// <summary>
    /// Builds one mesh per 16x16x16 section with greedy meshing: faces hidden by an opaque neighbour
    /// are skipped, and adjacent visible faces of the same block state are merged into rectangles.
    /// <para>
    /// Coordinates: Minecraft is right-handed (+X east, +Y up, +Z south); Unity is left-handed. Output
    /// positions are relative to the region origin with Z negated:
    /// <c>unity = (x - originX, y - originY, -(z - originZ))</c>, so Minecraft north is Unity forward (+Z)
    /// and nothing is mirrored. This is the only place the conversion happens.
    /// </para>
    /// Reuse one instance per thread; it keeps scratch buffers.
    /// </summary>
    public sealed class GreedyMesher
    {
        private const int S = 16;
        private const int P = S + 2; // padded with one block of neighbours on each side

        private readonly int[] _padded = new int[P * P * P];
        private readonly int[] _mask = new int[S * S];

        /// <summary>Brightness per face direction, baked into vertex colours (Minecraft-like flat shading).</summary>
        public static float Shade(int axis, int sign)
        {
            switch (axis)
            {
                case 1: return sign > 0 ? 1.0f : 0.5f; // top, bottom
                case 2: return 0.8f;                   // north/south
                default: return 0.6f;                  // east/west
            }
        }

        private static int Pad(int x, int y, int z) => (x + 1) + (z + 1) * P + (y + 1) * P * P;

        public void Build(WorldStore world, SectionPos section, MeshBuffers output)
        {
            output.Clear();
            if (!world.Region.HasValue) return;
            Region region = world.Region.Value;
            BlockRegistry registry = world.Registry;
            int bx = section.X * S, by = section.Y * S, bz = section.Z * S;

            bool any = false;
            for (int y = -1; y <= S; y++)
            for (int z = -1; z <= S; z++)
            for (int x = -1; x <= S; x++)
            {
                int id = world.GetBlock(bx + x, by + y, bz + z);
                _padded[Pad(x, y, z)] = id;
                if (id != BlockRegistry.AirId && x >= 0 && x < S && y >= 0 && y < S && z >= 0 && z < S)
                    any = true;
            }
            if (!any) return;

            var c = new int[3];
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    for (int slice = 0; slice < S; slice++)
                    {
                        // 1. mask of visible faces in this slice
                        for (int iv = 0; iv < S; iv++)
                        for (int iu = 0; iu < S; iu++)
                        {
                            c[axis] = slice;
                            c[u] = iu;
                            c[v] = iv;
                            int block = _padded[Pad(c[0], c[1], c[2])];
                            c[axis] += sign;
                            int neighbour = _padded[Pad(c[0], c[1], c[2])];
                            _mask[iu + iv * S] = FaceVisible(registry, block, neighbour) ? block : 0;
                        }

                        // 2. merge equal neighbours into rectangles
                        for (int iv = 0; iv < S; iv++)
                        for (int iu = 0; iu < S; )
                        {
                            int key = _mask[iu + iv * S];
                            if (key == 0)
                            {
                                iu++;
                                continue;
                            }
                            int w = 1;
                            while (iu + w < S && _mask[iu + w + iv * S] == key) w++;
                            int h = 1;
                            while (iv + h < S && RowMatches(iu, iv + h, w, key)) h++;

                            EmitQuad(output, region, registry[key].Color, axis, u, v, sign,
                                bx, by, bz, slice, iu, iv, w, h);

                            for (int dv = 0; dv < h; dv++)
                            for (int du = 0; du < w; du++)
                                _mask[iu + du + (iv + dv) * S] = 0;
                            iu += w;
                        }
                    }
                }
            }
        }

        private bool RowMatches(int iu, int iv, int w, int key)
        {
            for (int k = 0; k < w; k++)
                if (_mask[iu + k + iv * S] != key) return false;
            return true;
        }

        /// <summary>Whether <paramref name="block"/> shows a face towards <paramref name="neighbour"/>.</summary>
        public static bool FaceVisible(BlockRegistry registry, int block, int neighbour)
        {
            BlockInfo b = registry[block];
            if (!b.IsDrawn) return false;
            BlockInfo n = registry[neighbour];
            if (n.IsOpaque) return false;
            // water next to water (any level), glass next to glass: no face in between
            if (b.Kind == BlockKind.Transparent && n.Kind == BlockKind.Transparent && b.Name == n.Name) return false;
            return true;
        }

        private static void EmitQuad(MeshBuffers o, Region region, Rgb color, int axis, int u, int v, int sign,
            int bx, int by, int bz, int slice, int iu, int iv, int w, int h)
        {
            int plane = slice + (sign > 0 ? 1 : 0);
            var corners = new float[4 * 3];
            var p = new int[3];
            int[] du = { 0, w, w, 0 };
            int[] dv = { 0, 0, h, h };
            for (int i = 0; i < 4; i++)
            {
                p[axis] = plane;
                p[u] = iu + du[i];
                p[v] = iv + dv[i];
                // Minecraft world -> Unity region-local
                corners[i * 3 + 0] = bx + p[0] - region.OriginX;
                corners[i * 3 + 1] = by + p[1] - region.OriginY;
                corners[i * 3 + 2] = -(bz + p[2] - region.OriginZ);
            }

            float nx = axis == 0 ? sign : 0, ny = axis == 1 ? sign : 0, nz = axis == 2 ? -sign : 0;

            // Unity front faces are clockwise: cross(p1 - p0, p2 - p0) points along the normal.
            float ax = corners[3] - corners[0], ay = corners[4] - corners[1], az = corners[5] - corners[2];
            float cx = corners[6] - corners[0], cy = corners[7] - corners[1], cz = corners[8] - corners[2];
            float crossX = ay * cz - az * cy, crossY = az * cx - ax * cz, crossZ = ax * cy - ay * cx;
            bool forward = crossX * nx + crossY * ny + crossZ * nz > 0;

            int start = o.VertexCount;
            Rgb shaded = color.Scale(Shade(axis, sign));
            for (int i = 0; i < 4; i++)
            {
                o.Positions.Add(corners[i * 3]);
                o.Positions.Add(corners[i * 3 + 1]);
                o.Positions.Add(corners[i * 3 + 2]);
                o.Normals.Add(nx);
                o.Normals.Add(ny);
                o.Normals.Add(nz);
                o.Colors.Add(shaded);
            }
            if (forward)
            {
                o.Indices.Add(start); o.Indices.Add(start + 1); o.Indices.Add(start + 2);
                o.Indices.Add(start); o.Indices.Add(start + 2); o.Indices.Add(start + 3);
            }
            else
            {
                o.Indices.Add(start); o.Indices.Add(start + 2); o.Indices.Add(start + 1);
                o.Indices.Add(start); o.Indices.Add(start + 3); o.Indices.Add(start + 2);
            }
        }
    }
}
