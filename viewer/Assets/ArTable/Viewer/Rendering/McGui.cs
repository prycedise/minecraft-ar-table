using System.Collections.Generic;
using ArTable.Core.Meshing;
using UnityEngine;

namespace ArTable.Viewer.Rendering
{
    /// <summary>
    /// Draws Minecraft-style inventory panels from flat coloured quads: grey bevelled panels, sunken slots,
    /// raised buttons. Coordinates are GUI pixels (x right, y down, origin at the top left), turned into
    /// metres with <see cref="PixelSize"/>; the result faces -Z (the viewer looks along +Z, like the HUD).
    /// Drawn with the block material, whose texture slice 0 is white, so there is no extra material.
    /// Later layers sit slightly closer to the viewer, so a bevel can be drawn over a fill.
    /// </summary>
    public sealed class McGui
    {
        public static readonly Color PanelFill = Hex(0xC6C6C6);
        public static readonly Color Light = Hex(0xFFFFFF);
        public static readonly Color Shadow = Hex(0x555555);
        public static readonly Color Outline = Hex(0x000000);
        public static readonly Color SlotFill = Hex(0x8B8B8B);
        public static readonly Color SlotDark = Hex(0x373737);
        public static readonly Color SlotHover = Hex(0xC5C5C5);
        public static readonly Color TabIdle = Hex(0xA6A6A6);
        public static readonly Color TitleText = Hex(0x404040);
        public static readonly Color TooltipFill = new Color(0.06f, 0.0f, 0.06f);
        public static readonly Color TooltipEdge = new Color(0.31f, 0.0f, 0.62f);

        /// <summary>Gap between layers in metres; plenty for the depth buffer at arm's length.</summary>
        public const float LayerStep = 0.0004f;

        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Color32> _colors = new List<Color32>();
        private readonly List<int> _triangles = new List<int>();
        private readonly List<Vector3> _uvs = new List<Vector3>();

        /// <summary>Metres per GUI pixel.</summary>
        public float PixelSize { get; }

        public McGui(float pixelSize)
        {
            PixelSize = pixelSize;
        }

        public static Color Hex(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        /// <summary>Local position of a GUI point, <paramref name="layer"/> steps towards the viewer.</summary>
        public Vector3 Local(float x, float y, float layer = 0) => new Vector3(x * PixelSize, -y * PixelSize, -layer * LayerStep);

        public void Clear()
        {
            _vertices.Clear();
            _colors.Clear();
            _triangles.Clear();
            _uvs.Clear();
        }

        public void Rect(float x, float y, float w, float h, Color color, int layer)
        {
            if (w <= 0 || h <= 0) return;
            int i = _vertices.Count;
            _vertices.Add(Local(x, y, layer));
            _vertices.Add(Local(x + w, y, layer));
            _vertices.Add(Local(x + w, y + h, layer));
            _vertices.Add(Local(x, y + h, layer));
            var c = (Color32)color;
            c.a = 0; // solid: not cut out
            for (int k = 0; k < 4; k++)
            {
                _colors.Add(c);
                _uvs.Add(Vector3.zero);
            }
            // clockwise seen from -Z, Unity's front face
            _triangles.Add(i); _triangles.Add(i + 1); _triangles.Add(i + 2);
            _triangles.Add(i); _triangles.Add(i + 2); _triangles.Add(i + 3);
        }

        /// <summary>A raised panel: black outline, white top-left edge, dark bottom-right edge, grey fill.</summary>
        public void Panel(float x, float y, float w, float h, Color fill, int layer = 0)
        {
            Rect(x, y, w, h, Outline, layer);
            Rect(x + 1, y + 1, w - 2, h - 2, Shadow, layer + 1);
            Rect(x + 1, y + 1, w - 4, h - 4, Light, layer + 2);
            Rect(x + 3, y + 3, w - 6, h - 6, fill, layer + 3);
        }

        /// <summary>A sunken 18x18 slot: dark top-left edge, white bottom-right edge, grey inside.</summary>
        public void Slot(float x, float y, bool hovered, int layer = 4)
        {
            Rect(x, y, 18, 18, Light, layer);
            Rect(x, y, 17, 17, SlotDark, layer + 1);
            Rect(x + 1, y + 1, 16, 16, hovered ? SlotHover : SlotFill, layer + 2);
        }

        /// <summary>The thick white frame around the selected hotbar slot.</summary>
        public void SelectedFrame(float x, float y, int layer = 8)
        {
            Rect(x - 2, y - 2, 22, 2, Light, layer);
            Rect(x - 2, y + 18, 22, 2, Light, layer);
            Rect(x - 2, y, 2, 18, Light, layer);
            Rect(x + 18, y, 2, 18, Light, layer);
        }

        public void ToMesh(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(_vertices);
            mesh.SetColors(_colors);
            mesh.SetUVs(0, _uvs);
            mesh.SetTriangles(_triangles, 0);
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// Intersects a ray with the GUI's plane (local z = 0) and returns the point in GUI pixels and the
        /// distance in metres. False if the plane is behind the ray, edge-on or further than <paramref name="maxDistance"/>.
        /// </summary>
        public bool Raycast(Transform t, Ray ray, out Vector2 pixel, out float distance, float maxDistance = 5f)
        {
            pixel = default;
            distance = 0;
            Vector3 o = t.InverseTransformPoint(ray.origin);
            Vector3 d = t.InverseTransformDirection(ray.direction);
            if (Mathf.Abs(d.z) < 1e-6f) return false;
            float k = -o.z / d.z;
            if (k <= 0) return false;
            Vector3 p = o + d * k;
            distance = Vector3.Distance(ray.origin, t.TransformPoint(p));
            if (distance > maxDistance) return false;
            pixel = new Vector2(p.x / PixelSize, -p.y / PixelSize);
            return true;
        }
    }

    /// <summary>
    /// Block icons for a set of slots, combined into one mesh: each block turned like the game shows it in
    /// the inventory (top and two sides, the front on the left) and floated just in front of its slot.
    /// </summary>
    public sealed class IconBatch
    {
        /// <summary>Turn of an inventory block: a quarter-and-a-half round, then tipped back so the top shows.</summary>
        private static readonly Quaternion Turn = Quaternion.AngleAxis(-30f, Vector3.right) * Quaternion.AngleAxis(225f, Vector3.up);

        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Color32> _colors = new List<Color32>();
        private readonly List<Vector3> _uvs = new List<Vector3>();
        private readonly List<int> _triangles = new List<int>();

        public void Clear()
        {
            _vertices.Clear();
            _colors.Clear();
            _uvs.Clear();
            _triangles.Clear();
        }

        /// <summary>Adds an icon centred on <paramref name="centre"/> (local metres), <paramref name="size"/> metres across a block edge.</summary>
        public void Add(MeshBuffers icon, Vector3 centre, float size)
        {
            int start = _vertices.Count;
            for (int i = 0; i < icon.VertexCount; i++)
            {
                var p = new Vector3(icon.Positions[i * 3], icon.Positions[i * 3 + 1], icon.Positions[i * 3 + 2]);
                _vertices.Add(centre + Turn * p * size);
                var c = icon.Colors[i];
                _colors.Add(new Color32(c.R, c.G, c.B, icon.Cutout[i] ? (byte)255 : (byte)0));
                _uvs.Add(new Vector3(icon.Uvs[i * 3], icon.Uvs[i * 3 + 1], icon.Uvs[i * 3 + 2]));
            }
            foreach (int index in icon.Indices) _triangles.Add(start + index);
        }

        public void ToMesh(Mesh mesh)
        {
            mesh.Clear();
            mesh.indexFormat = _vertices.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(_vertices);
            mesh.SetColors(_colors);
            mesh.SetUVs(0, _uvs);
            mesh.SetTriangles(_triangles, 0);
            mesh.RecalculateBounds();
        }
    }
}
