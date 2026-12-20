using System.Collections.Generic;
using ArTable.Core.Meshing;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace ArTable.Viewer.Rendering
{
    /// <summary>
    /// Animals, monsters, dropped items and vehicles on the table. Every one goes into a single mesh rebuilt
    /// each frame (one draw call, whatever the number): models from <c>entity_models</c> with the game's
    /// textures, heads turned and legs walking by part name; dropped blocks as small spinning blocks, other
    /// items as flat spinning pictures; anything without a model as a box the size of its hitbox. Lives under
    /// the region's Content transform, so positions are mesh space.
    /// </summary>
    public sealed class MobFigures
    {
        private const float ItemSize = 0.25f;      // blocks, like a dropped block in the game
        private const float FlatItemSize = 0.5f;

        private sealed class Node
        {
            public EntityPart Part;
            public int Parent;
            public MeshBuffers Mesh;
        }

        private sealed class Mob
        {
            public readonly FigureMotion Motion = new FigureMotion();
            public MobInfo Info;
            public bool Seen;
            public float Spin;
        }

        private readonly MeshFilter _filter;
        private readonly Mesh _mesh;
        private readonly IconMesher _icons;
        private readonly Dictionary<string, Mob> _mobs = new Dictionary<string, Mob>();
        private readonly Dictionary<string, List<Node>> _looks = new Dictionary<string, List<Node>>();
        private readonly List<string> _gone = new List<string>();
        private readonly List<Vector3> _vertices = new List<Vector3>();
        private readonly List<Color32> _colors = new List<Color32>();
        private readonly List<Vector3> _uvs = new List<Vector3>();
        private readonly List<int> _indices = new List<int>();
        private readonly List<Matrix4x4> _matrices = new List<Matrix4x4>();
        private readonly MeshBuffers _box = new MeshBuffers();
        private readonly Dictionary<string, MeshBuffers> _flatItems = new Dictionary<string, MeshBuffers>();

        /// <summary>A model drawn this frame for someone else (players with skins), queued before <see cref="Update"/>.</summary>
        private struct Queued
        {
            public string Look;
            public Vector3 Position;
            public FigureMotion Motion;
            public float Scale;
        }

        private readonly List<Queued> _queued = new List<Queued>();

        public int Count { get; private set; }

        /// <summary>
        /// Draws <paramref name="look"/> in the next <see cref="Update"/> at a mesh-space position, posed from
        /// <paramref name="motion"/> (crouching too). False if that model has not arrived.
        /// </summary>
        public bool Queue(string look, IReadOnlyDictionary<string, EntityModelInfo> models, Vector3 position, FigureMotion motion, float scale)
        {
            if (look == null || models == null || !models.ContainsKey(look)) return false;
            _queued.Add(new Queued { Look = look, Position = position, Motion = motion, Scale = scale });
            return true;
        }

        public MobFigures(Transform parent, Material material, IconMesher icons)
        {
            _icons = icons;
            var go = new GameObject("Mobs");
            go.transform.SetParent(parent, false);
            _filter = go.AddComponent<MeshFilter>();
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _mesh = new Mesh { name = "Mobs" };
            _mesh.MarkDynamic();
            _filter.sharedMesh = _mesh;
            UnitBox(_box);
        }

        /// <summary>Moves every figure towards its latest state and rebuilds the mesh. Call once per frame.</summary>
        public void Update(IReadOnlyList<MobInfo> mobs, IReadOnlyDictionary<string, EntityModelInfo> models,
            BlockTextureStore textures, Region frame, Region? view, float dt)
        {
            foreach (var m in _mobs.Values) m.Seen = false;
            _vertices.Clear();
            _colors.Clear();
            _uvs.Clear();
            _indices.Clear();
            Count = 0;
            if (view.HasValue)
            {
                Region v = view.Value;
                foreach (MobInfo info in mobs)
                {
                    if (string.IsNullOrEmpty(info.Id)) continue;
                    if (!_mobs.TryGetValue(info.Id, out Mob mob))
                    {
                        mob = new Mob { Spin = Random.Range(0f, 360f) };
                        _mobs[info.Id] = mob;
                    }
                    mob.Seen = true;
                    mob.Info = info;
                    mob.Motion.Step(info, dt);
                    mob.Spin = (mob.Spin + dt * 60f) % 360f;
                    FigureMotion m = mob.Motion;
                    if (m.X < v.OriginX - 1 || m.X > v.OriginX + v.SizeX + 1 || m.Y < v.OriginY - 2 || m.Y > v.OriginY + v.SizeY + 1 ||
                        m.Z < v.OriginZ - 1 || m.Z > v.OriginZ + v.SizeZ + 1)
                        continue;
                    var (x, y, z) = TableMapping.ToMesh(frame, m.X, m.Y, m.Z);
                    Draw(mob, new Vector3(x, y, z), models, textures);
                    Count++;
                }
            }
            foreach (Queued q in _queued)
                if (models.TryGetValue(q.Look, out EntityModelInfo model))
                    DrawModel(q.Look, model, q.Position, q.Motion, q.Scale, textures);
            _queued.Clear();
            _gone.Clear();
            foreach (var kv in _mobs)
                if (!kv.Value.Seen) _gone.Add(kv.Key);
            foreach (string id in _gone) _mobs.Remove(id);

            _mesh.Clear();
            _mesh.indexFormat = _vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetUVs(0, _uvs);
            _mesh.SetTriangles(_indices, 0, true);
        }

        private void Draw(Mob mob, Vector3 position, IReadOnlyDictionary<string, EntityModelInfo> models, BlockTextureStore textures)
        {
            MobInfo info = mob.Info;
            FigureMotion m = mob.Motion;
            float bob = Mathf.Sin(mob.Spin * Mathf.Deg2Rad * 2f) * 0.05f;
            if (info.Block != null && _icons != null)
            {
                MeshBuffers icon = _icons.Get(info.Block);
                Append(icon, Matrix4x4.TRS(position + new Vector3(0, ItemSize / 2 + 0.1f + bob, 0),
                    Quaternion.Euler(0, mob.Spin, 0), Vector3.one * ItemSize));
                return;
            }
            if (info.Item != null)
            {
                Append(FlatItem(info.Item, textures), Matrix4x4.TRS(position + new Vector3(0, FlatItemSize / 2 + 0.05f + bob, 0),
                    Quaternion.Euler(0, mob.Spin, 0), Vector3.one * FlatItemSize));
                return;
            }
            if (info.Look != null && models.TryGetValue(info.Look, out EntityModelInfo model))
            {
                DrawModel(info.Look, model, position, m, info.Scale, textures);
                return;
            }
            // no model (a dedicated server, or not worked out yet): a box the size of its hitbox
            float w = Mathf.Max(0.1f, info.Width), h = Mathf.Max(0.1f, info.Height);
            Append(_box, Matrix4x4.TRS(position, Turn(m), new Vector3(w, h, w)), TypeColour(info.Type));
        }

        /// <summary>The game turns entities by 180 - yaw; with mesh space's flipped z that is yaw - 180 here.</summary>
        private static Quaternion Turn(FigureMotion m) => Quaternion.AngleAxis(m.Yaw - 180f, Vector3.up);

        /// <summary>
        /// A model posed by part name: head turned, limbs walking, and crouching like the game's humanoids (body
        /// leaning forward, head, arms and legs moved to match, the whole figure 2 pixels lower).
        /// </summary>
        private void DrawModel(string look, EntityModelInfo model, Vector3 position, FigureMotion m, float scale, BlockTextureStore textures)
        {
            List<Node> nodes = Nodes(look, model, textures);
            scale = Mathf.Max(0.01f, scale);
            float crouch = m.Crouch;
            Vector3 offset = new Vector3(model.Offset[0], model.Offset[1] - crouch * 2f / 16f * scale, -model.Offset[2]);
            Matrix4x4 root = Matrix4x4.TRS(position + offset, Turn(m), Vector3.one * scale)
                             * Matrix4x4.Rotate(Quaternion.AngleAxis(model.Turn, Vector3.up))
                             * Matrix4x4.Translate(new Vector3(0, model.Lift, 0))
                             * Matrix4x4.Scale(Vector3.one / 16f);
            float headYaw = Mathf.DeltaAngle(m.Yaw, m.HeadYaw) * Mathf.Deg2Rad;
            float pitch = Mathf.Clamp(m.Pitch, -90f, 90f) * Mathf.Deg2Rad;
            _matrices.Clear();
            foreach (Node node in nodes)
            {
                EntityPart p = node.Part;
                float rx = p.Rotation[0], ry = p.Rotation[1], rz = p.Rotation[2];
                float px = p.Pivot[0], py = p.Pivot[1], pz = p.Pivot[2];
                if (p.Name == "head")
                {
                    rx += pitch;
                    ry += Mathf.Clamp(headYaw, -1.4f, 1.4f);
                }
                rx += EntityMesher.LimbSwing(p.Name, m.WalkPhase, m.WalkAmount);
                if (crouch > 0.001f && node.Parent == 0) HumanoidCrouch(p.Name, crouch, ref rx, ref py, ref pz);
                Quaternion q = Quaternion.AngleAxis(rz * Mathf.Rad2Deg, Vector3.forward)
                               * Quaternion.AngleAxis(ry * Mathf.Rad2Deg, Vector3.up)
                               * Quaternion.AngleAxis(rx * Mathf.Rad2Deg, Vector3.right);
                Matrix4x4 local = Matrix4x4.TRS(new Vector3(-px, -py, -pz), q, new Vector3(p.Scale[0], p.Scale[1], p.Scale[2]));
                Matrix4x4 world = (node.Parent < 0 ? root : _matrices[node.Parent]) * local;
                _matrices.Add(world);
                Append(node.Mesh, world);
            }
        }

        /// <summary>The game's crouching pose for a humanoid's top-level parts, in its model space (y down).</summary>
        private static void HumanoidCrouch(string part, float amount, ref float rx, ref float py, ref float pz)
        {
            switch (part)
            {
                case "body":
                    rx += 0.5f * amount;
                    py += 3.2f * amount;
                    break;
                case "head":
                    py += 4.2f * amount;
                    break;
                case "left_arm":
                case "right_arm":
                    rx += 0.4f * amount;
                    py += 3.2f * amount;
                    break;
                case "left_leg":
                case "right_leg":
                    py += 0.2f * amount;
                    pz += 4f * amount;
                    break;
            }
        }

        /// <summary>The model's parts in order, parents first, each meshed once per look.</summary>
        private List<Node> Nodes(string key, EntityModelInfo model, BlockTextureStore textures)
        {
            if (_looks.TryGetValue(key, out List<Node> nodes)) return nodes;
            nodes = new List<Node>();
            void Add(EntityPart part, int parent)
            {
                var mesh = new MeshBuffers();
                EntityMesher.BuildPart(part, textures, mesh);
                nodes.Add(new Node { Part = part, Parent = parent, Mesh = mesh });
                int index = nodes.Count - 1;
                foreach (EntityPart child in part.Children) Add(child, index);
            }
            Add(model.Root, -1);
            _looks[key] = nodes;
            return nodes;
        }

        private MeshBuffers FlatItem(string texture, BlockTextureStore textures)
        {
            int slice = textures.SliceOf(texture);
            if (_flatItems.TryGetValue(texture, out MeshBuffers cached) && cached.Uvs.Count > 2 && (int)cached.Uvs[2] == slice)
                return cached;
            var mesh = new MeshBuffers();
            // both sides, a unit square standing upright and centred
            float[] front = { -0.5f, -0.5f, 0, 0, 0, 0.5f, -0.5f, 0, 1, 0, 0.5f, 0.5f, 0, 1, 1, -0.5f, 0.5f, 0, 0, 1 };
            for (int side = 0; side < 2; side++)
            {
                int start = mesh.VertexCount;
                for (int i = 0; i < 4; i++)
                {
                    mesh.Positions.Add(front[i * 5]); mesh.Positions.Add(front[i * 5 + 1]); mesh.Positions.Add(front[i * 5 + 2]);
                    mesh.Normals.Add(0); mesh.Normals.Add(0); mesh.Normals.Add(side == 0 ? -1 : 1);
                    mesh.Colors.Add(new Rgb(255, 255, 255));
                    // seen from behind the picture is mirrored, as in the game
                    mesh.Uvs.Add(front[i * 5 + 3]); mesh.Uvs.Add(front[i * 5 + 4]); mesh.Uvs.Add(slice);
                    mesh.Cutout.Add(true);
                }
                if (side == 0)
                {
                    mesh.Indices.Add(start); mesh.Indices.Add(start + 3); mesh.Indices.Add(start + 2);
                    mesh.Indices.Add(start); mesh.Indices.Add(start + 2); mesh.Indices.Add(start + 1);
                }
                else
                {
                    mesh.Indices.Add(start); mesh.Indices.Add(start + 1); mesh.Indices.Add(start + 2);
                    mesh.Indices.Add(start); mesh.Indices.Add(start + 2); mesh.Indices.Add(start + 3);
                }
            }
            _flatItems[texture] = mesh;
            return mesh;
        }

        private void Append(MeshBuffers source, Matrix4x4 matrix, Color32? tint = null)
        {
            if (source == null || source.VertexCount == 0) return;
            int start = _vertices.Count;
            if (start + source.VertexCount > 400000) return; // a runaway number of mobs: skip the rest
            for (int i = 0; i < source.VertexCount; i++)
            {
                _vertices.Add(matrix.MultiplyPoint3x4(new Vector3(source.Positions[i * 3], source.Positions[i * 3 + 1], source.Positions[i * 3 + 2])));
                Rgb c = source.Colors[i];
                if (tint.HasValue)
                {
                    Color32 t = tint.Value;
                    _colors.Add(new Color32((byte)(c.R * t.r / 255), (byte)(c.G * t.g / 255), (byte)(c.B * t.b / 255), 0));
                }
                else
                {
                    // alpha flags cut-out texels for the shader, as for blocks
                    _colors.Add(new Color32(c.R, c.G, c.B, source.Cutout[i] ? (byte)255 : (byte)0));
                }
                _uvs.Add(new Vector3(source.Uvs[i * 3], source.Uvs[i * 3 + 1], source.Uvs[i * 3 + 2]));
            }
            foreach (int index in source.Indices) _indices.Add(start + index);
        }

        /// <summary>A box from (-0.5, 0, -0.5) to (0.5, 1, 0.5), white (slice 0), shaded like the blocks.</summary>
        private static void UnitBox(MeshBuffers mesh)
        {
            // EntityMesher takes the game's space (it negates) with corners anticlockwise seen from outside. Each
            // face below is listed a->b->c->d with (b-a)x(c-a) pointing out in Unity space; negated, the game's
            // outward direction is the other way, so the corners go in as a, d, c, b.
            void Face(float[] c) => EntityMesher.AddFace(new EntityFace { Corners = c }, 0, mesh);
            float[] Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) => new[]
            {
                -a.x, -a.y, -a.z, 0, 0, -d.x, -d.y, -d.z, 0, 1, -c.x, -c.y, -c.z, 1, 1, -b.x, -b.y, -b.z, 1, 0,
            };
            Vector3 p000 = new Vector3(-0.5f, 0, -0.5f), p100 = new Vector3(0.5f, 0, -0.5f), p010 = new Vector3(-0.5f, 1, -0.5f),
                p110 = new Vector3(0.5f, 1, -0.5f), p001 = new Vector3(-0.5f, 0, 0.5f), p101 = new Vector3(0.5f, 0, 0.5f),
                p011 = new Vector3(-0.5f, 1, 0.5f), p111 = new Vector3(0.5f, 1, 0.5f);
            Face(Quad(p000, p100, p101, p001)); // down: (b-a)x(c-a) = x cross z = -y
            Face(Quad(p010, p011, p111, p110)); // up: z cross x = +y
            Face(Quad(p000, p010, p110, p100)); // -z: y cross x = -z
            Face(Quad(p001, p101, p111, p011)); // +z: x cross y = +z
            Face(Quad(p000, p001, p011, p010)); // -x: z cross y = -x
            Face(Quad(p100, p110, p111, p101)); // +x: y cross z = +x
        }

        private static Color32 TypeColour(string type)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char ch in type ?? "") h = (h ^ ch) * 16777619;
                Color c = Color.HSVToRGB((h % 360) / 360f, 0.45f, 0.8f);
                return c;
            }
        }

        public void Clear()
        {
            _mobs.Clear();
            _looks.Clear();
            _flatItems.Clear();
            if (_mesh != null) Object.Destroy(_mesh);
            if (_filter != null) Object.Destroy(_filter.gameObject);
        }
    }
}
