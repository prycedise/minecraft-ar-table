using System;
using System.Collections.Generic;
using System.Diagnostics;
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

        [Header("Platform")]
        [Tooltip("A component implementing IPlatformLayer. Uses one on this GameObject if empty.")]
        [SerializeField] private MonoBehaviour platformLayer;

        private readonly ViewerSession _session = new ViewerSession();
        private readonly GreedyMesher _mesher = new GreedyMesher();
        private readonly MeshBuffers _buffers = new MeshBuffers();
        private readonly SectionMeshBuilder _meshBuilder = new SectionMeshBuilder();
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

        public ViewerSession Session => _session;
        public Transform Content => _content;
        public IPlatformLayer Platform => _platform;
        /// <summary>One-line connection state for display.</summary>
        public string Status => _status;
        public int MeshCount => _sectionObjects.Count;
        public int TriangleCount => _triangles;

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
            _session.Log += message => Debug.Log("[AR Table] " + message);
            _session.RegionReset += OnRegionReset;
        }

        private void Update()
        {
            UpdateConnection();
            DrainMessages();
            RebuildDirtySections();
            ApplyPlacement();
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
            _ = _connection.ConnectAsync(ViewerSession.HelloMessage("unity-" + _platform.DisplayName.ToLowerInvariant()),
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
            foreach (var mf in _sectionObjects.Values)
                if (mf != null) Destroy(mf.sharedMesh);
        }
    }
}
