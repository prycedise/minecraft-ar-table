using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using ArTable.Core.Meshing;
using ArTable.Core.Net;
using ArTable.Core.Protocol;
using ArTable.Core.World;
using ArTable.Viewer.Platform;
using ArTable.Viewer.Rendering;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ArTable.Viewer
{
    /// <summary>
    /// Connects to the mod, keeps the streamed region in a <see cref="WorldStore"/> and turns dirty
    /// sections into meshes. Placement comes from an <see cref="IPlatformLayer"/>.
    /// <para>Hierarchy: this object (placement pose and scale) > "Content" (centres the region) > one child per section.</para>
    /// </summary>
    public sealed class RegionViewer : MonoBehaviour
    {
        [Header("Connection")]
        [SerializeField] private string serverUrl = "ws://localhost:8765";
        [SerializeField] private float reconnectSeconds = 3f;

        [Header("Rendering")]
        [SerializeField] private Material blockMaterial;
        [Tooltip("Section meshes rebuilt per frame at most, to keep frame times steady.")]
        [SerializeField] private int maxMeshesPerFrame = 8;
        [Tooltip("Milliseconds per frame spent handling network messages at most.")]
        [SerializeField] private float messageBudgetMs = 4f;

        [Header("Pose")]
        [Tooltip("The device whose pose is sent to the server for the floating head. Uses the main camera if empty.")]
        [SerializeField] private Transform head;
        [SerializeField] private float poseRateHz = 20f;
        [Tooltip("Real head width in metres; sent as a head size in blocks at the current table scale.")]
        [SerializeField] private float headWidthMetres = 0.2f;

        [Header("Editing")]
        [Tooltip("How far the pointer reaches into the miniature, in metres.")]
        [SerializeField] private float editReachMetres = 3f;

        [Header("Platform")]
        [Tooltip("A component implementing IPlatformLayer. Uses one on this GameObject if empty.")]
        [SerializeField] private MonoBehaviour platformLayer;

        private readonly ViewerSession _session = new ViewerSession();
        private readonly GreedyMesher _mesher = new GreedyMesher();
        private readonly MeshBuffers _buffers = new MeshBuffers();
        private readonly SectionMeshBuilder _meshBuilder = new SectionMeshBuilder();
        private readonly BlockTextureArray _textures = new BlockTextureArray();
        private readonly Dictionary<SectionPos, MeshFilter> _sectionObjects = new Dictionary<SectionPos, MeshFilter>();
        private readonly Dictionary<SectionPos, int> _sectionTriangles = new Dictionary<SectionPos, int>();
        private readonly Stopwatch _stopwatch = new Stopwatch();

        [NonSerialized] private bool _initialized;
        private IPlatformLayer _platform;
        private Transform _content;
        private WebSocketConnection _connection;
        private float _nextConnectTime;
        private string _status = "starting";
        private int _triangles;
        private float _nextPoseTime;
        private Task _poseSend = Task.CompletedTask;
        private string _token = "";
        private Transform _highlight;
        private Material _highlightMaterial;
        private BlockHit? _target;
        private PlayerFigures _players;
        private readonly HashSet<string> _texturesRequested = new HashSet<string>();

        public ViewerSession Session => _session;
        public Transform Content => _content;
        public IPlatformLayer Platform => _platform;
        /// <summary>One-line connection state for display.</summary>
        public string Status => _status;
        public int MeshCount => _sectionObjects.Count;
        public int TriangleCount => _triangles;
        /// <summary>Other players shown on the table.</summary>
        public int PlayerCount => _players?.Count ?? 0;
        /// <summary>The last pose sent to the server, for display; null before the first one.</summary>
        public DevicePose? LastPose { get; private set; }

        /// <summary>WebSocket address of the mod. Setting a new one drops the connection and reconnects at once.</summary>
        public string ServerUrl
        {
            get => serverUrl;
            set
            {
                value = value?.Trim();
                if (string.IsNullOrEmpty(value) || value == serverUrl) return;
                serverUrl = value;
                _connection?.Dispose();
                _connection = null;
                _nextConnectTime = 0f;
            }
        }

        /// <summary>The block-editing tool the HUD controls.</summary>
        public EditTool Tool { get; } = new EditTool();

        /// <summary>The block the pointer is on, if any.</summary>
        public BlockHit? Target => _target;

        /// <summary>Viewer password sent in the hello (viewerToken in the mod's config). Changing it reconnects.</summary>
        public string Token
        {
            get => _token;
            set
            {
                value = value?.Trim() ?? "";
                if (value == _token) return;
                _token = value;
                _connection?.Dispose();
                _connection = null;
                _nextConnectTime = 0f;
            }
        }

        /// <summary>Sends a text frame to the server if connected (e.g. a textures_request). Returns false if not connected.</summary>
        public bool Send(string message)
        {
            if (_connection == null || _connection.State != ConnectionState.Open) return false;
            _ = _connection.SendAsync(message);
            return true;
        }

        /// <summary>
        /// Asks the server for the textures of block states it has not described yet (inventory icons). Each
        /// state is asked for once per connection; the server sends only what this viewer is missing.
        /// </summary>
        public void RequestTextures(IEnumerable<string> states)
        {
            var ask = new List<string>();
            foreach (string s in states)
                if (!string.IsNullOrEmpty(s) && !_session.World.Textures.Has(s) && !_texturesRequested.Contains(s)) ask.Add(s);
            for (int start = 0; start < ask.Count; start += ProtocolCodec.MaxTextureRequest)
            {
                var part = ask.GetRange(start, Math.Min(ProtocolCodec.MaxTextureRequest, ask.Count - start));
                if (!Send(ProtocolCodec.TexturesRequest(part))) return;
                foreach (string s in part) _texturesRequested.Add(s);
            }
        }

        /// <summary>The material the miniature is drawn with (also used for inventory icons and figures).</summary>
        public Material BlockMaterial => blockMaterial;

        /// <summary>Raised when a new region arrives (position or size may have changed).</summary>
        public event Action RegionChanged;

        /// <summary>World-space bounds of the region as currently placed.</summary>
        public Bounds WorldBounds
        {
            get
            {
                if (!_session.World.Region.HasValue) return new Bounds(transform.position, Vector3.one);
                Region r = _session.World.Region.Value;
                Vector3 size = new Vector3(r.SizeX, r.SizeY, r.SizeZ) * transform.lossyScale.x;
                return new Bounds(transform.position + transform.rotation * new Vector3(0, size.y / 2, 0), size);
            }
        }

        private void OnEnable()
        {
            EnsureInitialized();
        }

        /// <summary>
        /// Unity calls OnDisable when Play mode stops, when the object is disabled, and before scripts
        /// are reloaded during Play mode (which skips OnDestroy). Closing here sends the server a proper
        /// close in all three cases. Update reconnects if the component is enabled again.
        /// </summary>
        private void OnDisable()
        {
            _connection?.Dispose();
            _connection = null;
            _nextConnectTime = 0f;
        }

        /// <summary>
        /// One-time setup. Runs from OnEnable rather than Awake so it also runs after a script reload
        /// during Play mode, which recreates non-serialized fields but does not call Awake again.
        /// </summary>
        private void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            // Keep receiving and rebuilding while another window (usually Minecraft) has focus.
            // Without this the editor and desktop builds pause until the viewer window is focused again.
            Application.runInBackground = true;

            _platform = platformLayer as IPlatformLayer ?? GetComponent<IPlatformLayer>();
            if (_platform == null)
            {
                Debug.LogWarning("RegionViewer: no IPlatformLayer found, adding DesktopPlatformLayer");
                _platform = gameObject.AddComponent<DesktopPlatformLayer>();
            }
            // scenes made before the HUD had its own component get one here
            if (Application.isPlaying && FindAnyObjectByType<ViewerHud>() == null && FindAnyObjectByType<WorldSpaceHud>() == null)
                gameObject.AddComponent<ViewerHud>();
            if (blockMaterial == null)
            {
                Shader shader = Shader.Find("ArTable/VertexColor");
                blockMaterial = new Material(shader) { name = "Blocks (runtime)" };
            }
            _content = transform.Find("Content");
            if (_content == null)
            {
                _content = new GameObject("Content").transform;
                _content.SetParent(transform, false);
            }
            else
            {
                // left over from before a script reload; the region will be streamed again
                foreach (Transform child in _content)
                    Destroy(child.gameObject);
            }
            _players = new PlayerFigures(_content, blockMaterial);
            HotbarPrefs.Load(Tool.Hotbar);
            _session.Log += message => Debug.Log("[AR Table] " + message);
            _session.RegionReset += OnRegionReset;
        }

        private void Update()
        {
            UpdateConnection();
            DrainMessages();
            _textures.Update(_session.World.Textures); // before meshing, so new slices exist
            RebuildDirtySections();
            ApplyPlacement();
            _players.Update(_session.Players, _session.World.Region, Camera.main, Time.deltaTime);
            SendPose();
            UpdateEditing();
        }

        /// <summary>
        /// Highlights the block under the pointer and sends a break or place when the platform reports a select.
        /// Red: will be broken. Green: a block goes on that face. White: just looking.
        /// </summary>
        private void UpdateEditing()
        {
            _target = null;
            bool live = _session.SnapshotComplete && _content.gameObject.activeSelf;
            bool selected = _platform.TryGetSelectRay(out Ray selectRay); // always consume it
            Ray ray = selectRay;
            bool aiming = live && (selected || (_platform is IPointerSource pointer && pointer.TryGetPointerRay(out ray)));
            double[] origin = null, direction = null;
            if (aiming && CastBlock(ray, out BlockHit hit, out origin, out direction)) _target = hit;
            ShowHighlight();

            if (!selected || _target == null || Tool.Mode == EditTool.ToolMode.Look ||
                _connection == null || _connection.State != ConnectionState.Open)
                return;
            BlockHit t = _target.Value;
            string message;
            if (Tool.Mode == EditTool.ToolMode.Break)
            {
                message = ProtocolCodec.EditMessage(ProtocolCodec.Break, t.X, t.Y, t.Z);
            }
            else
            {
                var (x, y, z) = t.Adjacent;
                if (!_session.RegionInfo.Region.Contains(x, y, z) || Tool.Block == null) return;
                // aim like a player's click, so the server orients stairs, logs, slabs... as the game would
                double length = Math.Sqrt(direction[0] * direction[0] + direction[1] * direction[1] + direction[2] * direction[2]);
                double k = length > 0 ? t.Distance / length : 0;
                TableMapping.Look(direction[0], direction[1], direction[2], out float yaw, out float pitch);
                message = ProtocolCodec.PlaceMessage(x, y, z, Tool.Block, ProtocolCodec.FaceName(t.NormalX, t.NormalY, t.NormalZ),
                    origin[0] + direction[0] * k, origin[1] + direction[1] * k, origin[2] + direction[2] * k, yaw, pitch);
            }
            _ = _connection.SendAsync(message);
        }

        /// <summary>
        /// Casts a Unity world-space ray into the region's blocks. Also returns the ray in Minecraft world
        /// coordinates (origin, and a direction one metre of pointer long).
        /// </summary>
        private bool CastBlock(Ray ray, out BlockHit hit, out double[] origin, out double[] direction)
        {
            // Content's local space is the mesher's block space; two points keep the scale in the direction
            Vector3 m0 = _content.InverseTransformPoint(ray.origin);
            Vector3 d = _content.InverseTransformPoint(ray.origin + ray.direction) - m0;
            Region r = _session.RegionInfo.Region;
            // mesh -> world: z is negated (see GreedyMesher)
            origin = new double[] { r.OriginX + m0.x, r.OriginY + m0.y, r.OriginZ - m0.z };
            direction = new double[] { d.x, d.y, -d.z };
            return BlockRaycast.Cast(_session.World, origin[0], origin[1], origin[2],
                direction[0], direction[1], direction[2], editReachMetres * d.magnitude, out hit);
        }

        private void ShowHighlight()
        {
            if (_target == null)
            {
                if (_highlight != null) _highlight.gameObject.SetActive(false);
                return;
            }
            if (_highlight == null)
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube.name = "Block highlight";
                Destroy(cube.GetComponent<Collider>());
                Shader shader = Shader.Find("ArTable/PlaneOverlay") ?? Shader.Find("ArTable/VertexColor");
                _highlightMaterial = new Material(shader) { name = "Block highlight" };
                var cubeRenderer = cube.GetComponent<MeshRenderer>();
                cubeRenderer.sharedMaterial = _highlightMaterial;
                cubeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _highlight = cube.transform;
                _highlight.SetParent(_content, false);
            }
            BlockHit t = _target.Value;
            Region r = _session.RegionInfo.Region;
            int bx = t.X, by = t.Y, bz = t.Z;
            Color color = new Color(1f, 1f, 1f, 0.25f);
            if (Tool.Mode == EditTool.ToolMode.Break) color = new Color(1f, 0.2f, 0.2f, 0.45f);
            else if (Tool.Mode == EditTool.ToolMode.Place)
            {
                (bx, by, bz) = t.Adjacent;
                color = new Color(0.3f, 1f, 0.4f, 0.45f);
            }
            _highlight.gameObject.SetActive(true);
            // block (x, y, z) spans mesh x-ox..+1, y-oy..+1, -(z-oz)-1..-(z-oz)
            _highlight.localPosition = new Vector3(bx - r.OriginX + 0.5f, by - r.OriginY + 0.5f, -(bz - r.OriginZ) - 0.5f);
            _highlight.localScale = Vector3.one * 1.04f;
            _highlightMaterial.SetColor("_Color", color);
        }

        /// <summary>
        /// Sends where the device is, in world coordinates, so the server can show the floating head.
        /// Only while the miniature is placed. Skips a beat rather than queueing if the last send is still going.
        /// </summary>
        private void SendPose()
        {
            if (_connection == null || _connection.State != ConnectionState.Open || !_session.SnapshotComplete ||
                !_content.gameObject.activeSelf || Time.unscaledTime < _nextPoseTime || !_poseSend.IsCompleted)
                return;
            Transform device = head != null ? head : Camera.main != null ? Camera.main.transform : null;
            if (device == null) return;
            _nextPoseTime = Time.unscaledTime + 1f / Mathf.Max(1f, poseRateHz);

            // Content's local space is the mesher's block space, so this undoes the table anchor and scale
            Vector3 m = _content.InverseTransformPoint(device.position);
            Vector3 f = _content.InverseTransformDirection(device.forward);
            float metresPerBlock = _content.lossyScale.x;
            double headSize = metresPerBlock > 1e-6f ? headWidthMetres / metresPerBlock : 0;
            DevicePose pose = TableMapping.ToWorld(_session.RegionInfo.Region, m.x, m.y, m.z, f.x, f.y, f.z, headSize);
            LastPose = pose;
            _poseSend = _connection.SendAsync(ProtocolCodec.PoseMessage(pose));
        }

        private void UpdateConnection()
        {
            if (_connection != null)
            {
                switch (_connection.State)
                {
                    case ConnectionState.Connecting:
                        _status = "connecting to " + serverUrl;
                        return;
                    case ConnectionState.Open:
                        _status = _session.SnapshotComplete ? "live" : "loading region";
                        return;
                    default:
                        string error = _connection.Error ?? "disconnected";
                        Debug.Log($"[AR Table] Connection to {serverUrl} ended: {error}");
                        _status = $"{error}; retrying in {reconnectSeconds:0} s";
                        _connection.Dispose();
                        _connection = null;
                        _nextConnectTime = Time.unscaledTime + reconnectSeconds;
                        return;
                }
            }
            if (Time.unscaledTime < _nextConnectTime) return;

            Uri uri;
            try
            {
                uri = new Uri(serverUrl);
            }
            catch (UriFormatException)
            {
                _status = "invalid server URL: " + serverUrl;
                _nextConnectTime = Time.unscaledTime + reconnectSeconds;
                return;
            }
            _connection = new WebSocketConnection(uri);
            _texturesRequested.Clear(); // a new connection: the server has forgotten what it sent
            _ = _connection.ConnectAsync(ViewerSession.HelloMessage("unity-" + _platform.DisplayName.ToLowerInvariant(), _token),
                TimeSpan.FromSeconds(5));
        }

        private void DrainMessages()
        {
            if (_connection == null) return;
            _stopwatch.Restart();
            while (_stopwatch.Elapsed.TotalMilliseconds < messageBudgetMs && _connection.Incoming.TryDequeue(out string text))
                _session.Handle(text);
        }

        private void OnRegionReset(RegionInfo info, List<SectionPos> removed)
        {
            foreach (var mf in _sectionObjects.Values)
            {
                if (mf == null) continue;
                Destroy(mf.sharedMesh);
                Destroy(mf.gameObject);
            }
            _sectionObjects.Clear();
            _sectionTriangles.Clear();
            _triangles = 0;
            // Mesh coordinates start at the region's minimum corner with Z negated (see GreedyMesher),
            // so the region spans x 0..sx and z -sz..0. Centre it on the placement point.
            Region r = info.Region;
            _content.localPosition = new Vector3(-r.SizeX / 2f, 0f, r.SizeZ / 2f);
            RegionChanged?.Invoke();
        }

        private void RebuildDirtySections()
        {
            foreach (SectionPos pos in _session.World.TakeDirty(maxMeshesPerFrame))
            {
                _mesher.Build(_session.World, pos, _buffers);
                _sectionObjects.TryGetValue(pos, out MeshFilter filter);
                if (_sectionTriangles.TryGetValue(pos, out int previous)) _triangles -= previous;
                _sectionTriangles[pos] = _buffers.TriangleCount;

                if (_buffers.VertexCount == 0)
                {
                    if (filter != null) filter.gameObject.SetActive(false);
                    continue;
                }
                if (filter == null)
                {
                    filter = CreateSectionObject(pos);
                    _sectionObjects[pos] = filter;
                }
                filter.gameObject.SetActive(true);
                _meshBuilder.Fill(_buffers, filter.sharedMesh);
                _triangles += _buffers.TriangleCount;
            }
        }

        private MeshFilter CreateSectionObject(SectionPos pos)
        {
            var go = new GameObject($"Section {pos}");
            go.transform.SetParent(_content, false);
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = new Mesh { name = $"Section {pos}" };
            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = blockMaterial;
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            return filter;
        }

        private void ApplyPlacement()
        {
            if (_platform.TryGetPlacement(out Pose pose, out float unitsPerBlock))
            {
                _content.gameObject.SetActive(true);
                transform.SetPositionAndRotation(pose.position, pose.rotation);
                transform.localScale = Vector3.one * unitsPerBlock;
            }
            else
            {
                _content.gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            // the connection was already closed in OnDisable, which Unity calls first
            _textures.Dispose();
            _players?.Clear();
            foreach (var mf in _sectionObjects.Values)
                if (mf != null) Destroy(mf.sharedMesh);
        }
    }
}
