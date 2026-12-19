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
            if (!world.Region.HasValue || !world.ViewTouches(section)) return; // out of view: nothing to draw
            Region region = world.MeshFrame; // mesh coordinates are relative to the mesh origin
            BlockRegistry registry = world.Registry;
            BlockTextureStore textures = world.Textures;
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
                            _mask[iu + iv * S] = !textures.HasModel(registry, block) &&
                                FaceVisible(registry, block, neighbour, textures.HasModel(registry, neighbour)) ? block : 0;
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

                            int face = FaceIndex(axis, sign);
                            EmitQuad(output, region, world.Textures.Face(registry, key, face), registry[key].Kind == BlockKind.Transparent,
                                face, axis, u, v, sign, bx, by, bz, slice, iu, iv, w, h);

                            for (int dv = 0; dv < h; dv++)
                            for (int du = 0; du < w; du++)
                                _mask[iu + du + (iv + dv) * S] = 0;
                            iu += w;
                        }
                    }
                }
            }

            // blocks that are not plain cubes: their model's quads, one block at a time
            for (int y = 0; y < S; y++)
            for (int z = 0; z < S; z++)
            for (int x = 0; x < S; x++)
            {
                int id = _padded[Pad(x, y, z)];
                var quads = textures.Quads(registry, id);
                for (int q = 0; q < quads.Count; q++)
                {
                    ModelQuad quad = quads[q];
                    if (quad.Cull >= 0)
                    {
                        int n = _padded[Pad(x + FaceNormals[quad.Cull, 0], y + FaceNormals[quad.Cull, 1], z + FaceNormals[quad.Cull, 2])];
                        if (registry[n].IsOpaque && !textures.HasModel(registry, n)) continue;
                    }
                    EmitModelQuad(output, region, quad, bx + x, by + y, bz + z);
                }
            }        }

        private static void EmitModelQuad(MeshBuffers o, Region region, ModelQuad q, int wx, int wy, int wz)
        {
            var p = new float[12];
            for (int i = 0; i < 4; i++)
            {
                p[i * 3] = wx + q.Corners[i * 3] - region.OriginX;
                p[i * 3 + 1] = wy + q.Corners[i * 3 + 1] - region.OriginY;
                p[i * 3 + 2] = -(wz + q.Corners[i * 3 + 2] - region.OriginZ);
            }
            float nx = FaceNormals[q.Face, 0], ny = FaceNormals[q.Face, 1], nz = -FaceNormals[q.Face, 2];
            float ax = p[3] - p[0], ay = p[4] - p[1], az = p[5] - p[2];
            float cx = p[6] - p[0], cy = p[7] - p[1], cz = p[8] - p[2];
            float crossX = ay * cz - az * cy, crossY = az * cx - ax * cz, crossZ = ax * cy - ay * cx;
            float facing = crossX * nx + crossY * ny + crossZ * nz;
            if (crossX * crossX + crossY * crossY + crossZ * crossZ < 1e-10f)
            {
                // first three corners in a line (a thin box): try the other diagonal
                float dx = p[9] - p[0], dy = p[10] - p[1], dz = p[11] - p[2];
                crossX = dy * cz - dz * cy; crossY = dz * cx - dx * cz; crossZ = dx * cy - dy * cx;
                facing = -(crossX * nx + crossY * ny + crossZ * nz);
                if (crossX * crossX + crossY * crossY + crossZ * crossZ < 1e-10f) return; // no area
            }

            int axis = FaceNormals[q.Face, 0] != 0 ? 0 : FaceNormals[q.Face, 1] != 0 ? 1 : 2;
            int sign = FaceNormals[q.Face, 0] + FaceNormals[q.Face, 1] + FaceNormals[q.Face, 2];
            Rgb shaded = q.Color.Scale(Shade(axis, sign));
            int start = o.VertexCount;
            for (int i = 0; i < 4; i++)
            {
                o.Positions.Add(p[i * 3]);
                o.Positions.Add(p[i * 3 + 1]);
                o.Positions.Add(p[i * 3 + 2]);
                o.Normals.Add(nx);
                o.Normals.Add(ny);
                o.Normals.Add(nz);
                o.Colors.Add(shaded);
                o.Uvs.Add(q.Uvs[i * 2]);
                o.Uvs.Add(q.Uvs[i * 2 + 1]);
                o.Uvs.Add(q.Slice);
                o.Cutout.Add(true);
            }
            if (facing > 0)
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
        private bool RowMatches(int iu, int iv, int w, int key)
        {
            for (int k = 0; k < w; k++)
                if (_mask[iu + k + iv * S] != key) return false;
            return true;
        }

        /// <summary>Whether <paramref name="block"/> shows a face towards <paramref name="neighbour"/>.</summary>
        public static bool FaceVisible(BlockRegistry registry, int block, int neighbour) => FaceVisible(registry, block, neighbour, false);

        /// <summary>As above; a neighbour drawn from a model (slab, plant...) never hides the face.</summary>
        public static bool FaceVisible(BlockRegistry registry, int block, int neighbour, bool neighbourIsModel)
        {
            BlockInfo b = registry[block];
            if (!b.IsDrawn) return false;
            BlockInfo n = registry[neighbour];
            if (n.IsOpaque && !neighbourIsModel) return false;
            // water next to water (any level), glass next to glass: no face in between
            if (b.Kind == BlockKind.Transparent && n.Kind == BlockKind.Transparent && b.Name == n.Name) return false;
            return true;
        }

        /// <summary>Face index on the wire: 0 down, 1 up, 2 north, 3 south, 4 west, 5 east.</summary>
        public static int FaceIndex(int axis, int sign)
        {
            switch (axis)
            {
                case 0: return sign < 0 ? 4 : 5;
                case 1: return sign < 0 ? 0 : 1;
                default: return sign < 0 ? 2 : 3;
            }
        }

        // Minecraft directions (right-handed: +x east, +y up, +z south), indexed like FaceIndex
        private static readonly int[,] FaceNormals = { { 0, -1, 0 }, { 0, 1, 0 }, { 0, 0, -1 }, { 0, 0, 1 }, { -1, 0, 0 }, { 1, 0, 0 } };
        // which way the top of an unrotated texture points on each face (as in the game's models)
        private static readonly int[,] FaceUps = { { 0, 0, 1 }, { 0, 0, -1 }, { 0, 1, 0 }, { 0, 1, 0 }, { 0, 1, 0 }, { 0, 1, 0 } };

        /// <summary>
        /// Texture axes of a face in Minecraft coordinates after <paramref name="rotation"/> clockwise quarter turns:
        /// texture u runs along <paramref name="right"/>, v along <paramref name="up"/>.
        /// </summary>
        public static void TextureAxes(int face, int rotation, int[] up, int[] right)
        {
            int nx = FaceNormals[face, 0], ny = FaceNormals[face, 1], nz = FaceNormals[face, 2];
            int ux = FaceUps[face, 0], uy = FaceUps[face, 1], uz = FaceUps[face, 2];
            for (int i = 0; i < rotation; i++)
            {
                // a quarter turn clockwise (seen from outside): up becomes the old right, right = up x normal
                int rx = uy * nz - uz * ny, ry = uz * nx - ux * nz, rz = ux * ny - uy * nx;
                ux = rx; uy = ry; uz = rz;
            }
            up[0] = ux; up[1] = uy; up[2] = uz;
            right[0] = uy * nz - uz * ny;
            right[1] = uz * nx - ux * nz;
            right[2] = ux * ny - uy * nx;
        }

        private readonly int[] _up = new int[3], _right = new int[3];

        private void EmitQuad(MeshBuffers o, Region region, ResolvedFace look, bool cutout, int face, int axis, int u, int v, int sign,
            int bx, int by, int bz, int slice, int iu, int iv, int w, int h)
        {
            TextureAxes(face, look.Rotation, _up, _right);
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
            Rgb shaded = look.Color.Scale(Shade(axis, sign));
            for (int i = 0; i < 4; i++)
            {
                // texture coordinates in blocks, from Minecraft coordinates, so a merged quad repeats the texture
                p[axis] = plane;
                p[u] = iu + du[i];
                p[v] = iv + dv[i];
                float wx = bx + p[0], wy = by + p[1], wz = bz + p[2];
                o.Uvs.Add(wx * _right[0] + wy * _right[1] + wz * _right[2]);
                o.Uvs.Add(wx * _up[0] + wy * _up[1] + wz * _up[2]);
                o.Uvs.Add(look.Slice);
                o.Cutout.Add(cutout);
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
