using System.Collections.Generic;
using ArTable.Core.Meshing;
using ArTable.Core.World;
using ArTable.Viewer.Rendering;
using UnityEngine;

namespace ArTable.Viewer
{
    /// <summary>
    /// The hotbar on the wrist menu: nine Minecraft-style slots with block icons; pinch one to select it.
    /// Its top left corner is at its transform; it is <see cref="WidthPixels"/> GUI pixels wide.
    /// </summary>
    public sealed class WristHotbar
    {
        public const int WidthPixels = Hotbar.Size * 18 + 6, HeightPixels = 24;

        private readonly RegionViewer _viewer;
        private readonly McGui _gui;
        private readonly IconBatch _icons = new IconBatch();
        private readonly IconMesher _iconMesher;
        private readonly Mesh _guiMesh, _iconMesh;
        private int _key = int.MinValue;

        public Transform Root { get; }
        public float Height => HeightPixels * _gui.PixelSize;
        public int Hovered { get; private set; } = -1;

        public WristHotbar(Transform parent, RegionViewer viewer, float width)
        {
            _viewer = viewer;
            _gui = new McGui(width / WidthPixels);
            _iconMesher = new IconMesher(viewer.Session.World);
            Root = new GameObject("Hotbar").transform;
            Root.SetParent(parent, false);
            _guiMesh = AddMesh("Slots");
            _iconMesh = AddMesh("Icons");
        }

        private Mesh AddMesh(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(Root, false);
            var mesh = new Mesh { name = name };
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _viewer.BlockMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return mesh;
        }

        /// <summary>The slot under the ray, or -1. Sets <see cref="Hovered"/>.</summary>
        public int HitTest(Ray ray, out float distance)
        {
            Hovered = -1;
            distance = 0;
            if (!Root.gameObject.activeInHierarchy || !_gui.Raycast(Root, ray, out Vector2 p, out distance)) return -1;
            if (p.y < 0 || p.y >= HeightPixels || p.x < 0 || p.x >= WidthPixels) return -1;
            int slot = Mathf.FloorToInt((p.x - 3) / 18f);
            Hovered = slot >= 0 && slot < Hotbar.Size ? slot : -1;
            return Hovered;
        }

        public void ClearHover() => Hovered = -1;

        /// <summary>Redraws if the hotbar, the hover or the textures changed.</summary>
        public void Refresh()
        {
            Hotbar hotbar = _viewer.Tool.Hotbar;
            int key = (((hotbar.Version * 397) ^ (Hovered + 1)) * 397 ^ _viewer.Session.World.Textures.Version) * 397 ^ (int)_viewer.Tool.Mode;
            if (key == _key) return;
            _key = key;

            _gui.Clear();
            _gui.Panel(0, 0, WidthPixels, HeightPixels, McGui.PanelFill, 0);
            for (int i = 0; i < Hotbar.Size; i++)
                _gui.Slot(3 + i * 18, 3, i == Hovered, 4);
            if (_viewer.Tool.Mode == EditTool.ToolMode.Place) _gui.SelectedFrame(3 + hotbar.Selected * 18, 3, 8);
            _gui.ToMesh(_guiMesh);

            _icons.Clear();
            var wanted = new List<string>();
            for (int i = 0; i < Hotbar.Size; i++)
            {
                string state = hotbar[i];
                if (state == null) continue;
                wanted.Add(state);
                Vector3 centre = _gui.Local(3 + i * 18 + 9, 12) + new Vector3(0f, 0f, -12 * _gui.PixelSize);
                _icons.Add(_iconMesher.Get(state), centre, 10 * _gui.PixelSize);
            }
            _icons.ToMesh(_iconMesh);
            _viewer.RequestTextures(wanted);
        }
    }
}
