using System.Collections.Generic;
using ArTable.Core.Meshing;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using ArTable.Viewer.Rendering;
using UnityEngine;

namespace ArTable.Viewer
{
    /// <summary>
    /// The creative inventory for headsets: a Minecraft-style panel floating in front of the user with the
    /// server's block tabs, a 9x5 grid that scrolls, a scroll bar and the hotbar. Pinch a block to put it in
    /// the selected hotbar slot; pinch a hotbar slot to select it; pinch a tab to switch. The panel stays
    /// where it opened. Icons are real block meshes; their textures are asked for a page at a time.
    /// <para>Layout in GUI pixels follows the game's creative screen: 195 x 136, tabs above and below.</para>
    /// </summary>
    public sealed class InventoryPanel : MonoBehaviour
    {
        private const float Px = 0.002f; // metres per GUI pixel: the panel is 39 cm wide
        private const int Width = 195, Height = 136;
        private const int Columns = 9, Rows = 5;
        private const int GridX = 8, GridY = 17, HotbarY = 111;
        private const int TrackX = 174, TrackW = 14, TrackH = 108, ThumbH = 15;
        private const int TabW = 26, TabH = 28, TabPitch = 27, TabsPerRow = 7;
        private const int CloseX = 180, CloseY = 4, CloseSize = 11;

        private RegionViewer _viewer;
        private Material _textMaterial;
        private McGui _gui;
        private readonly IconBatch _icons = new IconBatch();
        private IconMesher _iconMesher;
        private Mesh _guiMesh, _iconMesh;
        private TextMesh _title, _tooltip;
        private Transform _tooltipBack;
        private Mesh _tooltipMesh;
        private McGui _tooltipGui;

        private int _tab, _scrollRow;
        private Hover _hover;
        private int _guiKey = int.MinValue, _iconKey = int.MinValue;

        private enum Area { None, Grid, Hotbar, Tab, Track, Close, Panel }

        private struct Hover
        {
            public Area Area;
            public int Index;
            public override int GetHashCode() => (int)Area * 1000 + Index;
        }

        public bool IsOpen => gameObject.activeSelf;

        public static InventoryPanel Create(RegionViewer viewer, Material textMaterial)
        {
            var go = new GameObject("Inventory");
            var panel = go.AddComponent<InventoryPanel>();
            panel._viewer = viewer;
            panel._textMaterial = textMaterial;
            panel.Build();
            go.SetActive(false);
            return panel;
        }

        private void Build()
        {
            _gui = new McGui(Px);
            _tooltipGui = new McGui(Px);
            _iconMesher = new IconMesher(_viewer.Session.World);
            _guiMesh = AddMeshChild("Panel", out _);
            _iconMesh = AddMeshChild("Icons", out _);
            _tooltipMesh = AddMeshChild("Tooltip", out Transform tooltipBack);
            _tooltipBack = tooltipBack;
            _title = CreateText(transform, McGui.TitleText);
            _title.transform.localPosition = _gui.Local(8, 4, 20); // in front of the panel's layers
            _tooltip = CreateText(_tooltipBack, Color.white);
        }

        private Mesh AddMeshChild(string name, out Transform child)
        {
            var go = new GameObject(name);
            child = go.transform;
            child.SetParent(transform, false);
            var mesh = new Mesh { name = name };
            mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _viewer.BlockMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return mesh;
        }

        private TextMesh CreateText(Transform parent, Color color)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMesh>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = 48;
            text.characterSize = 9 * Px * 10f / 48f; // about a 9 pixel line, like the game's font
            text.anchor = TextAnchor.UpperLeft;
            text.alignment = TextAlignment.Left;
            text.color = color;
            var material = _textMaterial != null ? new Material(_textMaterial) : new Material(Shader.Find("ArTable/WorldText"));
            material.mainTexture = text.font.material.mainTexture;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
            return text;
        }

        /// <summary>Opens the panel in front of the camera, facing it, or closes it.</summary>
        public void Toggle()
        {
            if (IsOpen)
            {
                gameObject.SetActive(false);
                return;
            }
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 forward = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
                if (forward.sqrMagnitude < 1e-4f) forward = cam.transform.up;
                forward.Normalize();
                // centre the panel 0.5 m ahead, a little below the eyes, tilted to face them
                Vector3 centre = cam.transform.position + forward * 0.5f - Vector3.up * 0.12f;
                Quaternion facing = Quaternion.LookRotation(centre - cam.transform.position, Vector3.up);
                Vector3 topLeft = centre + facing * new Vector3(-Width / 2f * Px, Height / 2f * Px, 0f);
                transform.SetPositionAndRotation(topLeft, facing);
            }
            _guiKey = _iconKey = int.MinValue;
            gameObject.SetActive(true);
        }

        /// <summary>
        /// Called with the pointer ray each frame while open. Returns true if the ray is on the panel; then
        /// <paramref name="pressed"/> acts on what it points at and the platform should not use the press.
        /// </summary>
        public bool Point(Ray ray, bool pressed, out float distance)
        {
            _hover = default;
            distance = 0;
            if (!IsOpen || !_gui.Raycast(transform, ray, out Vector2 p, out distance)) return false;
            _hover = HitTest(p);
            if (_hover.Area == Area.None) return false;
            if (pressed) Press(_hover);
            return true;
        }

        private IReadOnlyList<CatalogTab> Tabs => _viewer.Session.Catalog;
        private List<CatalogEntry> TabBlocks => _tab < Tabs.Count ? Tabs[_tab].Blocks : null;
        private int MaxScroll => TabBlocks == null ? 0 : Mathf.Max(0, (TabBlocks.Count + Columns - 1) / Columns - Rows);

        private static void TabRect(int index, out int x, out int y)
        {
            x = (index % TabsPerRow) * TabPitch;
            y = index < TabsPerRow ? -TabH + 2 : Height - 2;
        }

        private Hover HitTest(Vector2 p)
        {
            float x = p.x, y = p.y;
            for (int i = 0; i < Tabs.Count; i++)
            {
                TabRect(i, out int tx, out int ty);
                if (x >= tx && x < tx + TabW && y >= ty && y < ty + TabH) return new Hover { Area = Area.Tab, Index = i };
            }
            if (x < 0 || x >= Width || y < 0 || y >= Height) return default;
            if (x >= CloseX && x < CloseX + CloseSize && y >= CloseY && y < CloseY + CloseSize) return new Hover { Area = Area.Close };
            int col = Mathf.FloorToInt((x - GridX) / 18f);
            if (col >= 0 && col < Columns)
            {
                int row = Mathf.FloorToInt((y - GridY) / 18f);
                if (row >= 0 && row < Rows) return new Hover { Area = Area.Grid, Index = row * Columns + col };
                if (y >= HotbarY && y < HotbarY + 18) return new Hover { Area = Area.Hotbar, Index = col };
            }
            if (x >= TrackX && x < TrackX + TrackW && y >= GridY && y < GridY + TrackH)
                return new Hover { Area = Area.Track, Index = y < ThumbY() + ThumbH / 2f ? -1 : 1 };
            return new Hover { Area = Area.Panel };
        }

        private float ThumbY()
        {
            int max = MaxScroll;
            return GridY + 1 + (max == 0 ? 0 : (TrackH - 2 - ThumbH) * _scrollRow / (float)max);
        }

        private string GridState(int index)
        {
            var blocks = TabBlocks;
            int i = (_scrollRow * Columns) + index;
            return blocks != null && i < blocks.Count ? blocks[i].State : null;
        }

        private void Press(Hover h)
        {
            Hotbar hotbar = _viewer.Tool.Hotbar;
            switch (h.Area)
            {
                case Area.Grid:
                    string state = GridState(h.Index);
                    if (state == null) return;
                    hotbar.Pick(state);
                    _viewer.Tool.Mode = EditTool.ToolMode.Place;
                    HotbarPrefs.Save(hotbar);
                    break;
                case Area.Hotbar:
                    hotbar.Select(h.Index);
                    _viewer.Tool.Mode = EditTool.ToolMode.Place;
                    HotbarPrefs.Save(hotbar);
                    break;
                case Area.Tab:
                    _tab = h.Index;
                    _scrollRow = 0;
                    break;
                case Area.Track:
                    _scrollRow = Mathf.Clamp(_scrollRow + h.Index * (Rows - 1), 0, MaxScroll);
                    break;
                case Area.Close:
                    gameObject.SetActive(false);
                    break;
            }
        }

        private void LateUpdate()
        {
            if (_tab >= Tabs.Count) _tab = 0;
            _scrollRow = Mathf.Clamp(_scrollRow, 0, MaxScroll);
            var session = _viewer.Session;
            Hotbar hotbar = _viewer.Tool.Hotbar;

            int iconKey = Hash(_tab, _scrollRow, hotbar.Version, session.CatalogVersion, session.World.Textures.Version);
            if (iconKey != _iconKey)
            {
                _iconKey = iconKey;
                RebuildIcons(hotbar);
            }
            int guiKey = Hash(iconKey, _hover.GetHashCode(), Tabs.Count, 0, 0);
            if (guiKey != _guiKey)
            {
                _guiKey = guiKey;
                RebuildGui(hotbar);
            }
            UpdateTooltip(hotbar);
        }

        private static int Hash(int a, int b, int c, int d, int e)
        {
            unchecked { return ((((a * 397) ^ b) * 397 ^ c) * 397 ^ d) * 397 ^ e; }
        }

        private void RebuildGui(Hotbar hotbar)
        {
            _gui.Clear();
            // tabs first: the chosen one is drawn joined to the panel, the others sit behind it
            for (int i = 0; i < Tabs.Count; i++)
            {
                TabRect(i, out int x, out int y);
                bool chosen = i == _tab;
                bool hovered = _hover.Area == Area.Tab && _hover.Index == i;
                _gui.Panel(x, y, TabW, TabH, chosen ? McGui.PanelFill : hovered ? McGui.SlotHover : McGui.TabIdle, chosen ? 10 : 0);
            }
            _gui.Panel(0, 0, Width, Height, McGui.PanelFill, 4);
            for (int i = 0; i < Tabs.Count; i++)
            {
                if (i != _tab) continue;
                // cover the panel's edge where the chosen tab meets it
                TabRect(i, out int x, out int y);
                if (y < 0) _gui.Rect(x + 3, 0, TabW - 6, 4, McGui.PanelFill, 14);
                else _gui.Rect(x + 3, Height - 4, TabW - 6, 4, McGui.PanelFill, 14);
            }
            for (int i = 0; i < Columns * Rows; i++)
                _gui.Slot(GridX + (i % Columns) * 18, GridY + (i / Columns) * 18, _hover.Area == Area.Grid && _hover.Index == i, 8);
            for (int i = 0; i < Hotbar.Size; i++)
                _gui.Slot(GridX + i * 18, HotbarY, _hover.Area == Area.Hotbar && _hover.Index == i, 8);
            _gui.SelectedFrame(GridX + hotbar.Selected * 18, HotbarY, 12);

            // scroll bar: a sunken track with a raised thumb
            _gui.Rect(TrackX, GridY, TrackW, TrackH, McGui.Light, 8);
            _gui.Rect(TrackX, GridY, TrackW - 1, TrackH - 1, McGui.SlotDark, 9);
            _gui.Rect(TrackX + 1, GridY + 1, TrackW - 2, TrackH - 2, McGui.SlotFill, 10);
            bool canScroll = MaxScroll > 0;
            _gui.Panel(TrackX + 1, ThumbY(), TrackW - 2, ThumbH, canScroll ? McGui.PanelFill : McGui.TabIdle, 11);

            // close button: a small raised square with an X
            bool closeHover = _hover.Area == Area.Close;
            _gui.Panel(CloseX, CloseY, CloseSize, CloseSize, closeHover ? McGui.SlotHover : McGui.PanelFill, 8);
            for (int k = 0; k < 5; k++)
            {
                _gui.Rect(CloseX + 3 + k, CloseY + 3 + k, 1, 1, McGui.TitleText, 13);
                _gui.Rect(CloseX + 7 - k, CloseY + 3 + k, 1, 1, McGui.TitleText, 13);
            }
            _gui.ToMesh(_guiMesh);

            _title.text = Tabs.Count == 0 ? "Waiting for the server's block list..." : Tabs[_tab].Name;
        }

        private void RebuildIcons(Hotbar hotbar)
        {
            _icons.Clear();
            var wanted = new List<string>();
            float size = 10 * Px;
            for (int i = 0; i < Columns * Rows; i++)
                AddIcon(GridState(i), GridX + (i % Columns) * 18 + 9, GridY + (i / Columns) * 18 + 9, size, wanted);
            for (int i = 0; i < Hotbar.Size; i++)
                AddIcon(hotbar[i], GridX + i * 18 + 9, HotbarY + 9, size, wanted);
            for (int i = 0; i < Tabs.Count; i++)
            {
                if (Tabs[i].Blocks.Count == 0) continue;
                TabRect(i, out int x, out int y);
                AddIcon(Tabs[i].Blocks[0].State, x + TabW / 2f, y + TabH / 2f + (y < 0 ? 1 : -1), size, wanted);
            }
            _icons.ToMesh(_iconMesh);
            RequestTextures(wanted);
        }

        private void AddIcon(string state, float x, float y, float size, List<string> wanted)
        {
            if (state == null) return;
            if (!_viewer.Session.World.Textures.Has(state)) wanted.Add(state);
            Vector3 centre = _gui.Local(x, y) + new Vector3(0f, 0f, -0.012f); // in front of the slot
            _icons.Add(_iconMesher.Get(state), centre, size);
        }

        private void RequestTextures(List<string> states) => _viewer.RequestTextures(states);

        private void UpdateTooltip(Hotbar hotbar)
        {
            string name = null;
            float x = 0, y = 0;
            switch (_hover.Area)
            {
                case Area.Grid:
                    var blocks = TabBlocks;
                    int i = _scrollRow * Columns + _hover.Index;
                    if (blocks != null && i < blocks.Count) name = blocks[i].Name;
                    x = GridX + (_hover.Index % Columns) * 18 + 14;
                    y = GridY + (_hover.Index / Columns) * 18 - 6;
                    break;
                case Area.Hotbar:
                    if (hotbar[_hover.Index] != null) name = NameOf(hotbar[_hover.Index]);
                    x = GridX + _hover.Index * 18 + 14;
                    y = HotbarY - 6;
                    break;
                case Area.Tab:
                    name = Tabs[_hover.Index].Name;
                    TabRect(_hover.Index, out int tx, out int ty);
                    x = tx + TabW - 2;
                    y = ty + (ty < 0 ? -8 : TabH);
                    break;
                case Area.Close:
                    name = "Close";
                    x = CloseX - 30;
                    y = CloseY + CloseSize + 2;
                    break;
            }
            if (name == null)
            {
                _tooltipBack.gameObject.SetActive(false);
                return;
            }
            _tooltipBack.gameObject.SetActive(true);
            if (_tooltip.text != name)
            {
                _tooltip.text = name;
                float w = Mathf.Max(20, name.Length * 5.2f + 8); // the font is about 5 pixels a letter at this size
                _tooltipGui.Clear();
                _tooltipGui.Rect(0, 0, w, 15, McGui.TooltipEdge, 0);
                _tooltipGui.Rect(1, 1, w - 2, 13, McGui.TooltipFill, 1);
                _tooltipGui.ToMesh(_tooltipMesh);
                _tooltip.transform.localPosition = _tooltipGui.Local(4, 2, 3);
            }
            // well in front of everything else on the panel
            _tooltipBack.localPosition = _gui.Local(x, y) + new Vector3(0f, 0f, -0.025f);
        }

        /// <summary>The catalog's display name for a state, or one made from its id.</summary>
        private string NameOf(string state)
        {
            foreach (var tab in Tabs)
                foreach (var e in tab.Blocks)
                    if (e.State == state) return e.Name;
            return EditTool.Label(state);
        }

        private void OnDestroy()
        {
            if (_guiMesh != null) Destroy(_guiMesh);
            if (_iconMesh != null) Destroy(_iconMesh);
            if (_tooltipMesh != null) Destroy(_tooltipMesh);
        }
    }

    /// <summary>Keeps the hotbar between sessions.</summary>
    public static class HotbarPrefs
    {
        private const string Key = "artable.hotbar";

        public static void Load(Hotbar hotbar) => hotbar.Load(PlayerPrefs.GetString(Key, ""));

        public static void Save(Hotbar hotbar)
        {
            PlayerPrefs.SetString(Key, hotbar.Save());
            PlayerPrefs.Save();
        }
    }
}
