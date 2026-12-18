using UnityEngine;

namespace ArTable.Viewer.Platform
{
    /// <summary>Desktop camera that orbits the region. Right-drag orbits, middle-drag pans, scroll zooms, F reframes.</summary>
    [RequireComponent(typeof(Camera))]
    public sealed class OrbitCamera : MonoBehaviour
    {
        [SerializeField] private RegionViewer viewer;
        [SerializeField] private float orbitSpeed = 4f;
        [SerializeField] private float zoomSpeed = 0.15f;
        [SerializeField] private float yaw = 35f;
        [SerializeField] private float pitch = 35f;

        private Vector3 _target;
        private float _distance = 60f;

        private void OnEnable()
        {
            if (viewer == null) viewer = FindAnyObjectByType<RegionViewer>();
            if (viewer != null) viewer.RegionChanged += Frame;
        }

        private void OnDisable()
        {
            if (viewer != null) viewer.RegionChanged -= Frame;
        }

        private void Start() => Frame();

        /// <summary>Points the camera at the region and backs off until it fits.</summary>
        public void Frame()
        {
            if (viewer == null) return;
            Bounds b = viewer.WorldBounds;
            _target = b.center;
            float radius = b.extents.magnitude;
            float fov = GetComponent<Camera>().fieldOfView * Mathf.Deg2Rad;
            _distance = Mathf.Max(radius / Mathf.Sin(fov / 2f), 1f);
        }

        private void LateUpdate()
        {
            if (DesktopInput.FramePressed) Frame();

            Vector2 delta = DesktopInput.MouseDelta;
            if (DesktopInput.RightHeld)
            {
                yaw += delta.x * orbitSpeed;
                pitch = Mathf.Clamp(pitch - delta.y * orbitSpeed, -89f, 89f);
            }
            if (DesktopInput.MiddleHeld)
            {
                float panScale = _distance * 0.02f;
                _target -= (transform.right * delta.x + transform.up * delta.y) * panScale;
            }
            float scroll = DesktopInput.Scroll;
            if (Mathf.Abs(scroll) > 0.01f)
                _distance = Mathf.Clamp(_distance * (1f - scroll * zoomSpeed), 0.5f, 5000f);

            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.SetPositionAndRotation(_target - rotation * Vector3.forward * _distance, rotation);
        }
    }
}
