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
        public readonly List<int> Indices = new List<int>();

        public int VertexCount => Colors.Count;
        public int TriangleCount => Indices.Count / 3;
        public int QuadCount => Indices.Count / 6;

        public void Clear()
        {
            Positions.Clear();
            Normals.Clear();
            Colors.Clear();
            Indices.Clear();
        }
    }
}
