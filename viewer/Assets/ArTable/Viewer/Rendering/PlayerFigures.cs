using System.Collections.Generic;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using UnityEngine;

namespace ArTable.Viewer.Rendering
{
    /// <summary>
    /// Other players on the table, with their names above them. With a skin from the server they are drawn on
    /// the game's player model by <see cref="MobFigures"/>; otherwise each figure is a few boxes (head, body,
    /// arms, legs) in plain colours, drawn with the block material (slice 0 of the block textures is white).
    /// Lives under the region's Content transform, so positions are mesh space: block units from the region
    /// origin with Z negated.
    /// </summary>
    public sealed class PlayerFigures
    {
        /// <summary>Model pixel size in blocks: the 32 pixel tall figure comes out 1.8 blocks, a player's height.</summary>
        private const float Px = 1.8f / 32f;
        /// <summary>Height of the hips (top of the legs, bottom of the torso) in model pixels.</summary>
        private const float HipPx = 12f;
        private const int MaxFigures = 32;
        private const float LabelHeight = 0.55f; // blocks
        /// <summary>The game draws players at 15/16 of their model's size.</summary>
        private const float PlayerSkinScale = 0.9375f;

        private static readonly Color Skin = new Color(0.86f, 0.66f, 0.52f);
        private static readonly Color Hair = new Color(0.30f, 0.20f, 0.12f);
        private static readonly Color Trousers = new Color(0.24f, 0.26f, 0.52f);
        private static readonly Color Shoes = new Color(0.25f, 0.25f, 0.27f);
        private static readonly Color Eye = new Color(0.12f, 0.12f, 0.2f);

        private sealed class Figure
        {
            public Transform Root, Body, Head, LeftArm, RightArm, LeftLeg, RightLeg, Label;
            public TextMesh LabelText;
            public readonly FigureMotion Motion = new FigureMotion();
            public readonly List<Mesh> Meshes = new List<Mesh>();
            public bool Seen;
        }

        private readonly Transform _parent;
        private readonly Material _material;
        private readonly Dictionary<string, Figure> _figures = new Dictionary<string, Figure>();
        private readonly List<string> _gone = new List<string>();
        private Material _labelMaterial;

        public int Count => _figures.Count;

        /// <summary>A player's smoothed feet position in world coordinates, if they are on the list.</summary>
        public bool TryGetPosition(string id, out double x, out double y, out double z)
        {
            x = y = z = 0;
            if (id == null || !_figures.TryGetValue(id, out Figure f)) return false;
            x = f.Motion.X;
            y = f.Motion.Y;
            z = f.Motion.Z;
            return true;
        }

        public PlayerFigures(Transform parent, Material material)
        {
            _parent = parent;
            _material = material;
        }

        /// <summary>Moves the figures towards the latest positions. Call once per frame.</summary>
        /// <param name="frame">Mesh positions are world positions minus this region's origin (z negated).</param>
        /// <param name="view">The part of the world shown; players more than a block or two outside it are hidden.</param>
        /// <param name="models">Skinned models; a player whose look has arrived is drawn by <paramref name="skins"/>.</param>
        public void Update(IReadOnlyList<PlayerInfo> players, Region frame, Region? view, Camera camera, float dt,
            IReadOnlyDictionary<string, EntityModelInfo> models = null, MobFigures skins = null)
        {
            foreach (var f in _figures.Values) f.Seen = false;
            if (view.HasValue)
            {
                Region r = frame;
                Region v = view.Value;
                for (int i = 0; i < players.Count && i < MaxFigures; i++)
                {
                    PlayerInfo p = players[i];
                    if (string.IsNullOrEmpty(p.Id)) continue;
                    if (!_figures.TryGetValue(p.Id, out Figure f))
                    {
                        f = Create(p);
                        _figures[p.Id] = f;
                    }
                    f.Seen = true;
                    if (f.LabelText.text != p.Name) f.LabelText.text = p.Name;
                    f.Motion.Step(p, dt);
                    Pose(f, r, camera);
                    // the server sends players near the loaded buffer; show those at the shown area's edge or in it
                    bool near = f.Motion.X > v.OriginX - 2 && f.Motion.X < v.OriginX + v.SizeX + 2 &&
                                f.Motion.Y > v.OriginY - 3 && f.Motion.Y < v.OriginY + v.SizeY + 1 &&
                                f.Motion.Z > v.OriginZ - 2 && f.Motion.Z < v.OriginZ + v.SizeZ + 2;
                    if (f.Root.gameObject.activeSelf != near) f.Root.gameObject.SetActive(near);
                    // with their skin: the model is drawn with the mobs and only the name stays here
                    bool skinned = near && skins != null &&
                                   skins.Queue(p.Look, models, f.Root.localPosition, f.Motion, PlayerSkinScale);
                    if (f.Body.gameObject.activeSelf == skinned)
                    {
                        f.Body.gameObject.SetActive(!skinned);
                        f.LeftLeg.gameObject.SetActive(!skinned);
                        f.RightLeg.gameObject.SetActive(!skinned);
                    }
                }
            }
            _gone.Clear();
            foreach (var kv in _figures)
                if (!kv.Value.Seen) _gone.Add(kv.Key);
            foreach (string id in _gone)
            {
                Destroy(_figures[id]);
                _figures.Remove(id);
            }
        }

        private static void Pose(Figure f, Region r, Camera camera)
        {
            FigureMotion m = f.Motion;
            var (x, y, z) = TableMapping.ToMesh(r, m.X, m.Y, m.Z);
            f.Root.localPosition = new Vector3(x, y, z);
            f.Root.localRotation = Quaternion.Euler(0f, TableMapping.MeshYaw(m.Yaw), 0f);

            // crouching: lean the body forward and drop the hips, like the game does
            float crouch = m.Crouch;
            f.Body.localPosition = new Vector3(0f, (HipPx - 3f * crouch) * Px, 0f); // hips stay on top of the legs
            f.Body.localRotation = Quaternion.Euler(28f * crouch, 0f, 0f);
            float headTurn = Mathf.DeltaAngle(m.Yaw, m.HeadYaw);
            f.Head.localRotation = Quaternion.Euler(Mathf.Clamp(m.Pitch, -90f, 90f), Mathf.Clamp(headTurn, -75f, 75f), 0f);

            float swing = Mathf.Sin((float)m.WalkPhase) * 40f * m.WalkAmount;
            f.LeftLeg.localRotation = Quaternion.Euler(swing, 0f, 0f);
            f.RightLeg.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            f.LeftArm.localRotation = Quaternion.Euler(-swing, 0f, 0f);
            f.RightArm.localRotation = Quaternion.Euler(swing, 0f, 0f);

            // the name faces the viewer; TextMesh reads correctly with its +Z pointing away from the eyes
            if (camera != null)
            {
                Vector3 away = f.Label.position - camera.transform.position;
                if (away.sqrMagnitude > 1e-8f) f.Label.rotation = Quaternion.LookRotation(away, camera.transform.up);
            }
        }

        private Figure Create(PlayerInfo p)
        {
            var f = new Figure();
            f.Root = new GameObject("Player " + p.Name).transform;
            f.Root.SetParent(_parent, false);
            Color shirt = ShirtColour(p.Id);

            // pivots: hips at 12 px, shoulders at 22 px, neck at 24 px; boxes are in pixels relative to the pivot
            f.Body = Pivot(f.Root, "Body", 0, HipPx);
            // Boxes never overlap: at table scale a thin overlay (shoes over trousers) is a fraction of a
            // millimetre off and z-fights, so each colour is its own box stacked against the next.
            // The legs are 3.9 px wide so their inner faces do not touch either.
            f.LeftLeg = Part(f, f.Root, "Left leg", -2, 12, new[] { Box(-1.95f, -10, -2, 1.95f, 0, 2, Trousers), Box(-1.95f, -12, -2, 1.95f, -10, 2, Shoes) });
            f.RightLeg = Part(f, f.Root, "Right leg", 2, 12, new[] { Box(-1.95f, -10, -2, 1.95f, 0, 2, Trousers), Box(-1.95f, -12, -2, 1.95f, -10, 2, Shoes) });
            Part(f, f.Body, "Torso", 0, 0, new[] { Box(-4, 0, -2, 4, 12, 2, shirt) });
            f.LeftArm = Part(f, f.Body, "Left arm", -6, 10, new[] { Box(-2, -4, -2, 2, 2, 2, shirt), Box(-2, -10, -2, 2, -4, 2, Skin) });
            f.RightArm = Part(f, f.Body, "Right arm", 6, 10, new[] { Box(-2, -4, -2, 2, 2, 2, shirt), Box(-2, -10, -2, 2, -4, 2, Skin) });
            f.Head = Part(f, f.Body, "Head", 0, 12, new[]
            {
                Box(-4, 6, -4, 4, 8, 4, Hair),     // hair on top
                Box(-4, 0, -2, 4, 6, 4, Skin),     // face half
                Box(-4, 3, -4, 4, 6, -2, Hair),    // hair at the back (-Z)
                Box(-4, 0, -4, 4, 3, -2, Skin),    // neck at the back
                Box(-3, 3, 4, -1, 4, 4.6f, Eye),   // eyes stand out from the front (+Z) enough not to fight
                Box(1, 3, 4, 3, 4, 4.6f, Eye),
            });

            var label = new GameObject("Name");
            f.Label = label.transform;
            f.Label.SetParent(f.Root, false);
            f.Label.localPosition = new Vector3(0f, 32 * Px + 0.45f, 0f);
            f.LabelText = label.AddComponent<TextMesh>();
            f.LabelText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            f.LabelText.fontSize = 48;
            f.LabelText.characterSize = LabelHeight * 10f / 48f; // line height is about fontSize * characterSize / 10
            f.LabelText.anchor = TextAnchor.LowerCenter;
            f.LabelText.alignment = TextAlignment.Center;
            f.LabelText.color = Color.white;
            f.LabelText.text = p.Name;
            label.GetComponent<MeshRenderer>().sharedMaterial = LabelMaterial(f.LabelText.font);
            return f;
        }

        private Material LabelMaterial(Font font)
        {
            if (_labelMaterial != null) return _labelMaterial;
            Shader shader = Shader.Find("ArTable/WorldText"); // has the stereo macros the headset needs
            _labelMaterial = shader != null ? new Material(shader) : new Material(font.material);
            _labelMaterial.name = "Player names";
            _labelMaterial.mainTexture = font.material.mainTexture;
            return _labelMaterial;
        }

        private static Transform Pivot(Transform parent, string name, float xPx, float yPx)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = new Vector3(xPx * Px, yPx * Px, 0f);
            return t;
        }

        private Transform Part(Figure f, Transform parent, string name, float xPx, float yPx, (Vector3 min, Vector3 max, Color c)[] boxes)
        {
            Transform t = Pivot(parent, name, xPx, yPx);
            Mesh mesh = BoxMesh(boxes);
            mesh.name = name;
            f.Meshes.Add(mesh);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = t.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return t;
        }

        private static (Vector3, Vector3, Color) Box(float x0, float y0, float z0, float x1, float y1, float z1, Color c) =>
            (new Vector3(x0, y0, z0) * Px, new Vector3(x1, y1, z1) * Px, c);

        /// <summary>
        /// One mesh of boxes with flat colours and the same per-face shading as the blocks (top bright, bottom
        /// dark). UV slice 0 is the white texture; alpha 0 means not cut out.
        /// </summary>
        private static Mesh BoxMesh((Vector3 min, Vector3 max, Color c)[] boxes)
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            foreach (var (a, b, c) in boxes)
            {
                // corners listed clockwise seen from outside, which is Unity's front face
                Face(vertices, colors, triangles, c * 0.5f, new Vector3(a.x, a.y, a.z), new Vector3(b.x, a.y, a.z), new Vector3(b.x, a.y, b.z), new Vector3(a.x, a.y, b.z)); // down
                Face(vertices, colors, triangles, c, new Vector3(a.x, b.y, a.z), new Vector3(a.x, b.y, b.z), new Vector3(b.x, b.y, b.z), new Vector3(b.x, b.y, a.z));        // up
                Face(vertices, colors, triangles, c * 0.8f, new Vector3(a.x, a.y, b.z), new Vector3(b.x, a.y, b.z), new Vector3(b.x, b.y, b.z), new Vector3(a.x, b.y, b.z)); // +Z
                Face(vertices, colors, triangles, c * 0.8f, new Vector3(b.x, a.y, a.z), new Vector3(a.x, a.y, a.z), new Vector3(a.x, b.y, a.z), new Vector3(b.x, b.y, a.z)); // -Z
                Face(vertices, colors, triangles, c * 0.6f, new Vector3(a.x, a.y, a.z), new Vector3(a.x, a.y, b.z), new Vector3(a.x, b.y, b.z), new Vector3(a.x, b.y, a.z)); // -X
                Face(vertices, colors, triangles, c * 0.6f, new Vector3(b.x, a.y, b.z), new Vector3(b.x, a.y, a.z), new Vector3(b.x, b.y, a.z), new Vector3(b.x, b.y, b.z)); // +X
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, new List<Vector3>(new Vector3[vertices.Count]));
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void Face(List<Vector3> v, List<Color> c, List<int> t, Color color, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            int i = v.Count;
            v.Add(p0); v.Add(p1); v.Add(p2); v.Add(p3);
            color.a = 0f;
            c.Add(color); c.Add(color); c.Add(color); c.Add(color);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }

        /// <summary>A bright shirt colour that stays the same for a player (from their id).</summary>
        private static Color ShirtColour(string id)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in id) h = (h ^ ch) * 16777619;
                return Color.HSVToRGB((h % 360) / 360f, 0.55f, 0.85f);
            }
        }

        private static void Destroy(Figure f)
        {
            foreach (Mesh m in f.Meshes) Object.Destroy(m);
            if (f.Root != null) Object.Destroy(f.Root.gameObject);
        }

        /// <summary>Removes every figure, e.g. when the viewer is destroyed.</summary>
        public void Clear()
        {
            foreach (var f in _figures.Values) Destroy(f);
            _figures.Clear();
            if (_labelMaterial != null) Object.Destroy(_labelMaterial);
            _labelMaterial = null;
        }
    }
}
