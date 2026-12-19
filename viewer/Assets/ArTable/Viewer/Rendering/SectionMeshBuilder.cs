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
        private readonly List<Vector3> _uvs = new List<Vector3>();

        public void Fill(MeshBuffers source, Mesh mesh)
        {
            _vertices.Clear();
            _normals.Clear();
            _colors.Clear();
            _uvs.Clear();
            int n = source.VertexCount;
            for (int i = 0; i < n; i++)
            {
                _vertices.Add(new Vector3(source.Positions[i * 3], source.Positions[i * 3 + 1], source.Positions[i * 3 + 2]));
                _normals.Add(new Vector3(source.Normals[i * 3], source.Normals[i * 3 + 1], source.Normals[i * 3 + 2]));
                var c = source.Colors[i];
                // alpha flags cut-out faces for the shader (glass); solid faces ignore texture alpha
                _colors.Add(new Color32(c.R, c.G, c.B, source.Cutout[i] ? (byte)255 : (byte)0));
                _uvs.Add(new Vector3(source.Uvs[i * 3], source.Uvs[i * 3 + 1], source.Uvs[i * 3 + 2]));
            }

            mesh.Clear();
            mesh.indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(_vertices);
            mesh.SetNormals(_normals);
            mesh.SetColors(_colors);
            mesh.SetUVs(0, _uvs);
            mesh.SetTriangles(source.Indices, 0, true);
        }
    }
}
