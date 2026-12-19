using System.Collections.Generic;
using ArTable.Core.World;

namespace ArTable.Core.Meshing
{
    /// <summary>
    /// Engine-neutral mesh data. Positions and normals are xyz triples in Unity's coordinate system
    /// (see <see cref="GreedyMesher"/>). Triangles are wound clockwise seen from the front, as Unity expects.
    /// </summary>
    public sealed class MeshBuffers
    {
        public readonly List<float> Positions = new List<float>();
        public readonly List<float> Normals = new List<float>();
        public readonly List<Rgb> Colors = new List<Rgb>();
        /// <summary>u, v (in blocks; the texture repeats every block) and texture slice, three floats per vertex.</summary>
        public readonly List<float> Uvs = new List<float>();
        /// <summary>Per vertex: whether see-through texels are cut out (glass) or drawn solid (leaves on a solid mesh).</summary>
        public readonly List<bool> Cutout = new List<bool>();
        public readonly List<int> Indices = new List<int>();

        public int VertexCount => Colors.Count;
        public int TriangleCount => Indices.Count / 3;
        public int QuadCount => Indices.Count / 6;

        public void Clear()
        {
            Positions.Clear();
            Normals.Clear();
            Colors.Clear();
            Uvs.Clear();
            Cutout.Clear();
            Indices.Clear();
        }
    }
}
