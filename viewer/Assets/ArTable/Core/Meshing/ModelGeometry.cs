using System;
using System.Collections.Generic;
using ArTable.Core.Protocol;
using ArTable.Core.World;

namespace ArTable.Core.Meshing
{
    /// <summary>
    /// One textured quad of a block model, in block space (0-1, Minecraft axes: +x east, +y up, +z south).
    /// Corners go top-left, bottom-left, bottom-right, top-right as seen from the front.
    /// </summary>
    public sealed class ModelQuad
    {
        public readonly float[] Corners = new float[12];
        public readonly float[] Uvs = new float[8]; // Unity texture space: v up
        public int Slice;
        public Rgb Color;
        /// <summary>Which way the face points after the blockstate rotation (0 down ... 5 east).</summary>
        public int Face;
        /// <summary>Skip the quad when the neighbour this way is opaque; -1 never.</summary>
        public int Cull = -1;
    }

    /// <summary>Turns model boxes into quads the way the game bakes them (default uvs, face/element/blockstate rotation).</summary>
    public static class ModelGeometry
    {
        private static readonly int[,] Normals = { { 0, -1, 0 }, { 0, 1, 0 }, { 0, 0, -1 }, { 0, 0, 1 }, { -1, 0, 0 }, { 1, 0, 0 } };
        private static readonly int[] CornerU = { -1, -1, 1, 1 };
        private static readonly int[] CornerV = { 1, -1, -1, 1 };

        public static List<ModelQuad> Build(List<ModelElement> elements, Func<string, int> slice)
        {
            var quads = new List<ModelQuad>();
            var up = new int[3];
            var right = new int[3];
            foreach (ModelElement e in elements)
            {
                for (int f = 0; f < 6; f++)
                {
                    ModelFace face = e.Faces[f];
                    if (face == null) continue;
                    var q = new ModelQuad
                    {
                        Slice = slice(face.Texture),
                        Color = face.Tint ?? new Rgb(255, 255, 255),
                        Face = RotateFace(f, e.X, e.Y),
                        Cull = face.Cull >= 0 ? RotateFace(face.Cull, e.X, e.Y) : -1,
                    };
                    GreedyMesher.TextureAxes(f, 0, up, right);
                    for (int i = 0; i < 4; i++)
                    {
                        for (int a = 0; a < 3; a++)
                        {
                            float min = e.From[a] / 16f, max = e.To[a] / 16f;
                            int n = Normals[f, a];
                            bool high = n != 0 ? n > 0
                                : right[a] != 0 ? CornerU[i] * right[a] > 0
                                : CornerV[i] * up[a] > 0;
                            q.Corners[i * 3 + a] = high ? max : min;
                        }
                        // the game's uv rect: top-left (u1, v1), bottom-left (u1, v2), bottom-right (u2, v2), top-right (u2, v1);
                        // a face rotation turns the texture clockwise, so each corner takes the uv of the next one
                        int src = (i + face.Rotation) % 4;
                        float u = src < 2 ? face.Uv[0] : face.Uv[2];
                        float v = src == 0 || src == 3 ? face.Uv[1] : face.Uv[3];
                        q.Uvs[i * 2] = u / 16f;
                        q.Uvs[i * 2 + 1] = 1f - v / 16f;
                    }
                    if (e.Angle != 0) RotateElement(q.Corners, e);
                    if (e.X != 0 || e.Y != 0) RotateBlock(q.Corners, e.X, e.Y);
                    quads.Add(q);
                }
            }
            return quads;
        }

        /// <summary>The element's own rotation about an axis through its origin, optionally stretched back to full size.</summary>
        private static void RotateElement(float[] c, ModelElement e)
        {
            double rad = e.Angle * Math.PI / 180.0;
            float cos = (float)Math.Cos(rad), sin = (float)Math.Sin(rad);
            float scale = e.Rescale ? 1f / Math.Abs(cos) : 1f;
            float ox = e.Origin[0] / 16f, oy = e.Origin[1] / 16f, oz = e.Origin[2] / 16f;
            for (int i = 0; i < 4; i++)
            {
                float x = c[i * 3] - ox, y = c[i * 3 + 1] - oy, z = c[i * 3 + 2] - oz;
                float nx = x, ny = y, nz = z;
                switch (e.Axis)
                {
                    case 0: ny = y * cos - z * sin; nz = y * sin + z * cos; ny *= scale; nz *= scale; break;
                    case 1: nx = x * cos + z * sin; nz = -x * sin + z * cos; nx *= scale; nz *= scale; break;
                    default: nx = x * cos - y * sin; ny = x * sin + y * cos; nx *= scale; ny *= scale; break;
                }
                c[i * 3] = nx + ox;
                c[i * 3 + 1] = ny + oy;
                c[i * 3 + 2] = nz + oz;
            }
        }

        /// <summary>The blockstate's x then y rotation (multiples of 90) about the block centre, as the game does it.</summary>
        private static void RotateBlock(float[] c, int xDegrees, int yDegrees)
        {
            for (int i = 0; i < 4; i++)
            {
                float x = c[i * 3] - 0.5f, y = c[i * 3 + 1] - 0.5f, z = c[i * 3 + 2] - 0.5f;
                for (int k = 0; k < Turns(xDegrees); k++)
                {
                    float ny = z, nz = -y; // up -> north
                    y = ny;
                    z = nz;
                }
                for (int k = 0; k < Turns(yDegrees); k++)
                {
                    float nx = -z, nz = x; // north -> east
                    x = nx;
                    z = nz;
                }
                c[i * 3] = x + 0.5f;
                c[i * 3 + 1] = y + 0.5f;
                c[i * 3 + 2] = z + 0.5f;
            }
        }

        public static int RotateFace(int face, int xDegrees, int yDegrees)
        {
            int x = Normals[face, 0], y = Normals[face, 1], z = Normals[face, 2];
            for (int k = 0; k < Turns(xDegrees); k++)
            {
                int ny = z, nz = -y;
                y = ny;
                z = nz;
            }
            for (int k = 0; k < Turns(yDegrees); k++)
            {
                int nx = -z, nz = x;
                x = nx;
                z = nz;
            }
            for (int f = 0; f < 6; f++)
                if (Normals[f, 0] == x && Normals[f, 1] == y && Normals[f, 2] == z) return f;
            return face;
        }

        private static int Turns(int degrees) => ((degrees / 90) % 4 + 4) % 4;
    }
}
