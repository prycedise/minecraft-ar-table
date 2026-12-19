using System;
using System.Collections.Generic;
using ArTable.Core.Protocol;
using ArTable.Core.World;

namespace ArTable.Core.Meshing
{
    /// <summary>
    /// Meshes one part of an entity model (its own boxes, not its children) for the table.
    /// <para>
    /// The game draws models through a flip of x and y; together with Unity's flipped z that is a flip of all
    /// three axes, which turns nothing (it commutes with every rotation) but moves every point to minus itself.
    /// So positions and pivots are negated here and rotations stay as the game has them: a part's transform is
    /// <c>T(-pivot) * Rz * Ry * Rx * scale</c>, and the model sits under <c>turn * T(0, lift, 0) * scale(1/16)</c>
    /// on the entity (see <see cref="EntityModelInfo"/>). Negating flips the winding, which is put right per face.
    /// </para>
    /// </summary>
    public static class EntityMesher
    {
        /// <summary>Appends <paramref name="part"/>'s faces to <paramref name="output"/>, in sixteenths of a block.</summary>
        public static void BuildPart(EntityPart part, BlockTextureStore textures, MeshBuffers output)
        {
            foreach (List<EntityFace> cube in part.Cubes)
                foreach (EntityFace face in cube)
                    AddFace(face, textures.SliceOf(face.Texture), output);
        }

        public static void AddFace(EntityFace face, int slice, MeshBuffers output)
        {
            float[] c = face.Corners;
            var p = new (float x, float y, float z)[4];
            for (int i = 0; i < 4; i++) p[i] = (-c[i * 5], -c[i * 5 + 1], -c[i * 5 + 2]);

            // the game's corner order is anticlockwise seen from outside, so its normal (right-hand rule) points
            // out; after negating, the outward direction is minus the old one while the cross product is unchanged
            var cross = Cross(Sub(p[1], p[0]), Sub(p[2], p[0]));
            if (Dot(cross, cross) < 1e-12f) cross = Cross(Sub(p[2], p[0]), Sub(p[3], p[0]));
            var outward = (x: -cross.x, y: -cross.y, z: -cross.z);
            float length = (float)Math.Sqrt(Dot(outward, outward));
            if (length < 1e-9f) return;
            outward = (outward.x / length, outward.y / length, outward.z / length);

            Rgb colour = Shade(outward);
            int start = output.VertexCount;
            for (int i = 0; i < 4; i++)
            {
                output.Positions.Add(p[i].x);
                output.Positions.Add(p[i].y);
                output.Positions.Add(p[i].z);
                output.Normals.Add(outward.x);
                output.Normals.Add(outward.y);
                output.Normals.Add(outward.z);
                output.Colors.Add(colour);
                output.Uvs.Add(c[i * 5 + 3]);
                output.Uvs.Add(1 - c[i * 5 + 4]); // texture rows go bottom-up in the array
                output.Uvs.Add(slice);
                output.Cutout.Add(true); // entity textures leave unused parts see-through
            }
            // Unity's front faces are clockwise seen from outside: their cross product points out
            if (Dot(Cross(Sub(p[1], p[0]), Sub(p[2], p[0])), outward) > 0)
            {
                output.Indices.Add(start); output.Indices.Add(start + 1); output.Indices.Add(start + 2);
                output.Indices.Add(start); output.Indices.Add(start + 2); output.Indices.Add(start + 3);
            }
            else
            {
                output.Indices.Add(start); output.Indices.Add(start + 2); output.Indices.Add(start + 1);
                output.Indices.Add(start); output.Indices.Add(start + 3); output.Indices.Add(start + 2);
            }
        }

        /// <summary>The blocks' light: top brightest, bottom darkest, sides in between.</summary>
        public static Rgb Shade((float x, float y, float z) n)
        {
            float ax = Math.Abs(n.x), ay = Math.Abs(n.y), az = Math.Abs(n.z);
            float light = ay >= ax && ay >= az ? (n.y > 0 ? 1f : 0.5f) : az >= ax ? 0.8f : 0.6f;
            byte v = (byte)Math.Round(255 * light);
            return new Rgb(v, v, v);
        }

        private static (float x, float y, float z) Sub((float x, float y, float z) a, (float x, float y, float z) b) =>
            (a.x - b.x, a.y - b.y, a.z - b.z);

        private static (float x, float y, float z) Cross((float x, float y, float z) a, (float x, float y, float z) b) =>
            (a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static float Dot((float x, float y, float z) a, (float x, float y, float z) b) =>
            a.x * b.x + a.y * b.y + a.z * b.z;

        /// <summary>
        /// How much a limb swings (radians, added to its x rotation) at walk phase and amount, by the game's part
        /// names: legs on one diagonal forward, the other back; arms opposite the legs. Zero for other parts.
        /// </summary>
        public static float LimbSwing(string part, double phase, float amount)
        {
            float swing = (float)Math.Sin(phase) * 0.7f * amount;
            switch (part)
            {
                case "right_hind_leg":
                case "left_front_leg":
                case "right_leg":
                case "left_arm":
                    return swing;
                case "left_hind_leg":
                case "right_front_leg":
                case "left_leg":
                case "right_arm":
                    return -swing;
                default:
                    return 0;
            }
        }
    }
}
