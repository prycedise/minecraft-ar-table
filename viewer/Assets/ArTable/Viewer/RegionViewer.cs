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
        [SerializeField] private int meshesPerFrameLimit = 24;
        [Tooltip("Milliseconds per frame spent rebuilding section meshes at most (at least one is rebuilt).")]
        [SerializeField] private float meshBudgetMs = 5f;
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
        private MobFigures _mobs;
        private readonly HashSet<string> _texturesRequested = new HashSet<string>();

        // area: dragging the miniature (in Look mode) and resizing it from the HUD
        // The server streams a buffer around what is shown (World.Region); the view (World.View) moves inside it
        // without waiting, and more is fetched (keeping what is loaded) when the view nears the buffer's edge.
        private const string AreaPrefKey = "artable.area"; // "<server url>|x,y,z,sx,sy,sz" of the view
        private const int EdgeMargin = 8;    // fetch more when the view comes this close to the loaded edge
        private Vector3 _rest;          // the part of a drag smaller than a block, shown as a smooth offset
        private bool _panning;
        private Vector3 _panStartHand, _smoothHand, _panStartRest;
        private Region _panStartView;
        private Region? _desiredView;   // a view waiting for its buffer (resize, reconnect)
        private Region? _bufferRequested;   // the last buffer asked for, so it is not asked again
        private float _bufferTimeout;   // when to stop waiting for that answer
        private string _bufferError;    // the error showing when it was asked
        private Region? _fitView;       // the view the table scale fits, to keep the footprint when it is resized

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

        /// <summary>True if the server lets this viewer move and resize its own area (it sent the password).</summary>
        public bool CanMoveArea => _session.RegionInfo?.Area != null;

        private const string LockHeightPrefKey = "artable.lockHeight";
        private bool? _lockHeight;

        /// <summary>When set, dragging the miniature moves it only sideways, never up or down. Remembered.</summary>
        public bool LockHeight
        {
            get => _lockHeight ??= PlayerPrefs.GetInt(LockHeightPrefKey, 0) == 1;
            set
            {
                _lockHeight = value;
                PlayerPrefs.SetInt(LockHeightPrefKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        private const string HeadStylePrefKey = "artable.headStyle";
        private string _headStyle;
        private bool _headSent = true;

        /// <summary>
        /// The floating head players in the game see over the table (one of <see cref="ProtocolCodec.HeadStyles"/>),
        /// or null for the server's default. Remembered, and sent on every connection.
        /// </summary>
        public string HeadStyle
        {
            get => _headStyle ??= PlayerPrefs.GetString(HeadStylePrefKey, "");
            set
            {
                _headStyle = value ?? "";
                PlayerPrefs.SetString(HeadStylePrefKey, _headStyle);
                PlayerPrefs.Save();
                _headSent = false;
            }
        }

        /// <summary>Switches the head to the next look: Steve, Alex, headset, camera, then round again.</summary>
        public void NextHeadStyle()
        {
            int i = Array.IndexOf(ProtocolCodec.HeadStyles, HeadStyle);
            HeadStyle = ProtocolCodec.HeadStyles[(i + 1) % ProtocolCodec.HeadStyles.Length];
        }

        private void SendHeadStyle()
        {
            if (!_headSent && _connection != null && _connection.State == ConnectionState.Open &&
                Send(ProtocolCodec.Head(HeadStyle.Length == 0 ? null : HeadStyle)))
                _headSent = true;
        }

        /// <summary>The part of the world shown on the table; null before the first region arrives.</summary>
        public Region? View => _session.World.View;

        /// <summary>Goes back to the server's default area and forgets the saved one.</summary>
        public void ResetArea()
        {
            _desiredView = null;
            _bufferRequested = null;
            PlayerPrefs.DeleteKey(AreaPrefKey);
            PlayerPrefs.Save();
            Send(ProtocolCodec.RegionRequest(null));
        }

        /// <summary>Grows or shrinks the view by (dx, dy, dz) blocks, within the server's limits.</summary>
        public void ResizeArea(int dx, int dy, int dz)
        {
            AreaInfo a = _session.RegionInfo?.Area;
            if (a == null || !View.HasValue) return;
            ChangeView(AreaControl.Resize(_desiredView ?? View.Value, dx, dy, dz, a.MaxWidth, a.MaxHeight));
        }

        /// <summary>Moves the view by (dx, dy, dz) blocks.</summary>
        public void MoveArea(int dx, int dy, int dz)
        {
            if (CanMoveArea && View.HasValue) ChangeView(AreaControl.Move(_desiredView ?? View.Value, dx, dy, dz));
        }

        /// <summary>Shows <paramref name="view"/>: at once as far as it is loaded, completely once its buffer arrives.</summary>
        private void ChangeView(Region view)
        {
            _session.World.SetView(view);
            _desiredView = AreaControl.Inside(view, _session.World.Region.Value) ? (Region?)null : view;
            SaveView(view);
        }

        private void SaveView(Region view)
        {
            PlayerPrefs.SetString(AreaPrefKey, serverUrl + "|" + AreaControl.Format(view));
            PlayerPrefs.Save();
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
            _mobs = new MobFigures(_content, blockMaterial, new IconMesher(_session.World));
            HotbarPrefs.Load(Tool.Hotbar);
            _session.Log += message => Debug.Log("[AR Table] " + message);
            _session.RegionReset += OnRegionReset;
            _session.RegionMoved += OnRegionMoved;
        }

        private void Update()
        {
            UpdateConnection();
            DrainMessages();
            _textures.Update(_session.World.Textures); // before meshing, so new slices exist
            RebuildDirtySections();
            ApplyPlacement();
            _players.Update(_session.Players, _session.World.MeshFrame, _session.World.View, Camera.main, Time.deltaTime,
                _session.EntityModels, _mobs);
            UpdatePan(); // after the figures move, so a followed player stays put in the middle
            _mobs.Update(_session.Mobs, _session.EntityModels, _session.World.Textures, _session.World.MeshFrame, _session.World.View, Time.deltaTime);
            SendHeadStyle();
            SendPose();
            UpdateEditing();
        }

        /// <summary>
        /// Look mode: pinching and dragging slides the world under the table like a map, in all three directions
        /// (lift the hand to see lower down). The view moves live inside the loaded buffer; part blocks slide the
        /// miniature smoothly. Then fetches more around the view when needed, and keeps the table footprint.
        /// </summary>
        private void UpdatePan()
        {
            WorldStore world = _session.World;
            if (!world.View.HasValue)
            {
                _panning = false;
                return;
            }
            bool canPan = Tool.Mode == EditTool.ToolMode.Look && CanMoveArea && _content.gameObject.activeSelf;
            if (canPan && _platform is IGrabSource grab && grab.TryGetGrab(out Vector3 hand))
            {
                if (!_panning)
                {
                    Follow(null, null); // grabbing the map takes over from following
                    _panning = true;
                    _panStartHand = hand;
                    _smoothHand = hand;
                    _panStartView = world.View.Value;
                    _panStartRest = _rest; // a drag started mid-settle carries on from where the miniature is
                    _desiredView = null;
                }
                // hand tracking trembles by a few millimetres: smooth it a little (about 50 ms)
                _smoothHand = Vector3.Lerp(_smoothHand, hand, 1f - Mathf.Exp(-Time.deltaTime / 0.05f));
                // this object's local space is block units turned with the table (Content is only shifted)
                Vector3 drag = transform.InverseTransformVector(_smoothHand - _panStartHand) + _panStartRest;
                if (LockHeight) drag.y = _panStartRest.y; // only sideways
                world.SetView(AreaControl.DragView(_panStartView, world.View.Value, world.Region.Value, drag.x, drag.y, drag.z,
                    out float rx, out float ry, out float rz));
                _rest = new Vector3(rx, ry, rz);
            }
            else
            {
                if (_panning)
                {
                    _panning = false;
                    SaveView(world.View.Value);
                }
                if (!FollowPlayer(world))
                    _rest = Vector3.MoveTowards(_rest, Vector3.zero, 4f * Time.deltaTime); // settle on whole blocks
            }

            EnsureBuffer();
            FitTable();
            _content.localPosition = ContentOffset(world) + _rest;
        }

        private string _followId, _followName;
        private bool _followSent = true;

        /// <summary>The name of the player the view follows, or null.</summary>
        public string FollowingName => _followId != null ? _followName : null;

        /// <summary>Follows a player (keeps them in the middle of the table), or stops with null.</summary>
        public void Follow(string playerId, string name)
        {
            if (playerId == _followId) return;
            if (_followId != null && playerId == null && View.HasValue) SaveView(View.Value);
            _followId = playerId;
            _followName = name;
            _followSent = false;
            if (playerId != null) _desiredView = null;
        }

        /// <summary>The id of the player the view follows, or null.</summary>
        public string FollowingId => _followId;

        /// <summary>Every player on the server: those in this dimension nearest the view first, then the rest.</summary>
        public List<ListedPlayer> FollowChoices()
        {
            Region? view = View;
            if (!view.HasValue || _session.RegionInfo == null) return new List<ListedPlayer>();
            Region v = view.Value;
            return AreaControl.FollowChoices(_session.PlayerList, _session.RegionInfo.Dimension,
                v.OriginX + v.SizeX / 2.0, v.OriginY + v.SizeY / 3.0, v.OriginZ + v.SizeZ / 2.0);
        }

        /// <summary>True if the player is in the dimension shown, so the view can follow them.</summary>
        public bool CanFollow(ListedPlayer p) => _session.RegionInfo != null && p.Dimension == _session.RegionInfo.Dimension;

        /// <summary>Follows a player from the list; one far away has their area loaded straight away.</summary>
        public void Follow(ListedPlayer p)
        {
            if (p == null || !CanFollow(p) || !CanMoveArea || !View.HasValue) return;
            Follow(p.Id, p.Name);
            if (!_players.TryGetPosition(p.Id, out _, out _, out _))
                _desiredView = AreaControl.FollowView(View.Value, p.X, p.Y, p.Z, LockHeight, out _, out _, out _);
        }

        /// <summary>Moves the view to keep the followed player in the middle. False when not following anyone visible.</summary>
        private bool FollowPlayer(WorldStore world)
        {
            if (!_followSent && _connection != null && _connection.State == ConnectionState.Open &&
                Send(ProtocolCodec.Follow(_followId)))
                _followSent = true;
            if (_followId == null || !CanMoveArea || !_players.TryGetPosition(_followId, out double x, out double y, out double z))
                return false;
            Region target = AreaControl.FollowView(world.View.Value, x, y, z, LockHeight, out float rx, out float ry, out float rz);
            world.SetView(target); // kept inside what is loaded
            Region shown = world.View.Value;
            _rest = new Vector3(shown.OriginX == target.OriginX ? rx : 0, ry, shown.OriginZ == target.OriginZ ? rz : 0);
            // beyond the loaded buffer (a teleport, or it is still coming): load around them, then show it
            _desiredView = AreaControl.Inside(target, world.Region.Value) ? (Region?)null : target;
            return true;
        }

        /// <summary>Puts the view's centre on the placement point (meshes are relative to the mesh origin).</summary>
        private static Vector3 ContentOffset(WorldStore world)
        {
            Region v = world.View.Value;
            var o = world.MeshOrigin;
            return new Vector3(-v.SizeX / 2f - (v.OriginX - o.X), -(v.OriginY - o.Y), v.SizeZ / 2f + (v.OriginZ - o.Z));
        }

        /// <summary>
        /// Asks for the buffer around the (wanted) view when the view nears the loaded edge or does not fit,
        /// one request at a time, keeping what is loaded.
        /// </summary>
        private void EnsureBuffer()
        {
            WorldStore world = _session.World;
            if (!CanMoveArea || !world.Region.HasValue) return;
            if (_bufferRequested.HasValue)
            {
                bool answered = world.Region.Value.Equals(_bufferRequested.Value);
                bool refused = _session.LastError != _bufferError;
                if (!answered && !refused && Time.unscaledTime < _bufferTimeout) return; // still waiting
                if (refused) _desiredView = null;
            }
            Region view = _desiredView ?? world.View.Value;
            Region need = AreaControl.BufferFor(view);
            if (need.Equals(world.Region.Value) || need.Equals(_bufferRequested)) return; // have it, or the server could not do better
            if (!AreaControl.NearEdge(view, world.Region.Value, EdgeMargin) && AreaControl.Inside(view, world.Region.Value)) return;
            if (Send(ProtocolCodec.RegionRequest(need, keep: true)))
            {
                _bufferRequested = need;
                _bufferTimeout = Time.unscaledTime + 3f;
                _bufferError = _session.LastError;
            }
        }

        /// <summary>A bigger or smaller view keeps its footprint on the table: the scale changes instead.</summary>
        private void FitTable()
        {
            Region view = _session.World.View.Value;
            if (_fitView is Region before && _platform is IScalablePlacement scalable)
            {
                float factor = AreaControl.FitScale(before, view);
                if (factor != 1f) scalable.ScaleBy(factor);
            }
            _fitView = view;
        }

        /// <summary>The area saved for this server, sent in the hello so a reconnect comes back to it.</summary>
        private Region? SavedArea()
        {
            string saved = PlayerPrefs.GetString(AreaPrefKey, "");
            int bar = saved.LastIndexOf('|');
            return bar > 0 && saved.Substring(0, bar) == serverUrl ? AreaControl.Parse(saved.Substring(bar + 1)) : null;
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
                if (!_session.World.View.Value.Contains(x, y, z) || Tool.Block == null) return;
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
            Region r = _session.World.MeshFrame;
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
            Region r = _session.World.MeshFrame;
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
            DevicePose pose = TableMapping.ToWorld(_session.World.MeshFrame, m.x, m.y, m.z, f.x, f.y, f.z, headSize);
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
            _followSent = _followId == null; // and who this viewer follows
            _headSent = HeadStyle.Length == 0; // and the head it wears
            // come back to the saved view: ask for its buffer, and show the view once it arrives
            _desiredView = string.IsNullOrEmpty(_token) ? null : SavedArea();
            _bufferRequested = null;
            Region? area = _desiredView.HasValue ? AreaControl.BufferFor(_desiredView.Value) : (Region?)null;
            _ = _connection.ConnectAsync(ViewerSession.HelloMessage("unity-" + _platform.DisplayName.ToLowerInvariant(), _token, area),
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
            _rest = Vector3.zero;
            _bufferRequested = null;
            ShowWantedView();
            RegionChanged?.Invoke();
        }

        /// <summary>The loaded region moved keeping what is still inside it: only the dropped sections go.</summary>
        private void OnRegionMoved(RegionInfo info, List<SectionPos> removed)
        {
            foreach (SectionPos pos in removed)
            {
                if (_sectionObjects.TryGetValue(pos, out MeshFilter mf) && mf != null)
                {
                    Destroy(mf.sharedMesh);
                    Destroy(mf.gameObject);
                }
                _sectionObjects.Remove(pos);
                if (_sectionTriangles.TryGetValue(pos, out int t)) _triangles -= t;
                _sectionTriangles.Remove(pos);
            }
            ShowWantedView();
            RegionChanged?.Invoke();
        }

        /// <summary>A view that was waiting for its buffer is shown as soon as the loaded region holds it.</summary>
        private void ShowWantedView()
        {
            if (_desiredView is Region wanted && !_panning)
            {
                _session.World.SetView(wanted); // moved inside what is loaded if the server could not load it all
                if (AreaControl.Inside(wanted, _session.World.Region.Value)) _desiredView = null;
            }
        }

        /// <summary>
        /// Rebuilds dirty section meshes within a time budget (at least one a frame), sections in view first,
        /// so dragging the view stays smooth while its edges catch up.
        /// </summary>
        private void RebuildDirtySections()
        {
            _stopwatch.Restart();
            int built = 0;
            while ((built == 0 || (_stopwatch.Elapsed.TotalMilliseconds < meshBudgetMs && built < meshesPerFrameLimit)) &&
                   _session.World.TryTakeDirty(out SectionPos pos))
            {
                built++;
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
