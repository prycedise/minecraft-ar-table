using System.Collections.Generic;
using ArTable.Core.Meshing;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArTable.Viewer.Rendering
{
    /// <summary>Copies engine-neutral <see cref="MeshBuffers"/> into a Unity <see cref="Mesh"/>. Reuses its lists.</summary>
    public sealed class SectionMeshBuilder
    {
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Vector3> _normals = new List<Vector3>();
        private readonly List<Color32> _colors = new List<Color32>();

        public void Fill(MeshBuffers source, Mesh mesh)
        {
            _vertices.Clear();
            _normals.Clear();
            _colors.Clear();
            int n = source.VertexCount;
            for (int i = 0; i < n; i++)
            {
                _vertices.Add(new Vector3(source.Positions[i * 3], source.Positions[i * 3 + 1], source.Positions[i * 3 + 2]));
                _normals.Add(new Vector3(source.Normals[i * 3], source.Normals[i * 3 + 1], source.Normals[i * 3 + 2]));
                var c = source.Colors[i];
                _colors.Add(new Color32(c.R, c.G, c.B, 255));
            }

            mesh.Clear();
            mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(_vertices);
            mesh.SetNormals(_normals);
            mesh.SetColors(_colors);
            mesh.SetTriangles(source.Indices, 0, true);
        }
    }
}
