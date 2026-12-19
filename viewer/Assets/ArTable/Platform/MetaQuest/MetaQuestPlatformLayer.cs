using System.Collections;
using System.Collections.Generic;
using ArTable.Viewer;
using ArTable.Viewer.Platform;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace ArTable.Platform.MetaQuest
{
    /// <summary>
    /// Meta Quest mixed reality through OpenXR and AR Foundation: passthrough, the tables from the
    /// headset's Space Setup, and the right hand or controller as a laser pointer. Hands and controllers
    /// both work: a pinch is the trigger. Point at the table and pinch to place the miniature there (or
    /// touch the table and pinch, if Space Setup has no table). Pinch with both hands and pull apart or
    /// together to resize, twist to turn. With controllers the thumbstick also turns and resizes, B places again.
    /// </summary>
    public sealed class MetaQuestPlatformLayer : MonoBehaviour, IPlatformLayer, IPlatformHud, IPointerSource,
        IScalablePlacement, IGrabSource
    {
        private const string ScenePermission = "com.oculus.permission.USE_SCENE";

        [SerializeField] private ARPlaneManager planeManager;
        [SerializeField] private ARAnchorManager anchorManager;
        [SerializeField] private Camera headCamera;
        [Tooltip("Follows the right controller's aim pose; its forward is the laser direction.")]
        [SerializeField] private Transform rightController;
        [Tooltip("Follows the left hand or controller; used for two-hand turning and resizing.")]
        [SerializeField] private Transform leftController;
        [SerializeField] private LineRenderer laser;
        [SerializeField] private Transform reticle;
        [SerializeField] private WorldSpaceHud hud;

        [Tooltip("Metres per Minecraft block. 0.02 is 1:50 (a 32-block region is 64 cm wide).")]
        [SerializeField] private float unitsPerBlock = 0.02f;
        [SerializeField] private float minUnitsPerBlock = 0.004f;
        [SerializeField] private float maxUnitsPerBlock = 0.1f;
        [SerializeField] private float turnDegreesPerSecond = 90f;
        [SerializeField] private float laserLength = 3f;


        private InputAction _trigger, _leftTrigger, _replace, _stick;
        private bool _twoHand;
        private float _twoHandStartDistance, _twoHandStartAngle, _twoHandStartScale, _twoHandStartYaw;
        private ARAnchor _anchor;
        private float _yaw;
        private bool _placing = true;
        private bool _anchorPending;
        private bool _haveScenePermission;
        private bool _selectRequested;
        private Ray _selectRay;
        private bool _pointerFree;  // the laser is aiming at the world, not the HUD
        private Ray _pointerRay;
        private bool _pressArmed;   // the right pinch started on the world; it selects when released
        private bool _grabbing;     // ... and is still held
        private Vector3 _grabHand;

        public string DisplayName => "Quest";

        public void ScaleBy(float factor)
        {
            if (factor > 0f) unitsPerBlock = Mathf.Clamp(unitsPerBlock * factor, minUnitsPerBlock, maxUnitsPerBlock);
        }

        public bool TryGetGrab(out Vector3 handPosition)
        {
            handPosition = _grabHand;
            return _grabbing;
        }

        // ---- IPlatformLayer ----

        public bool TryGetPlacement(out Pose pose, out float scale)
        {
            scale = unitsPerBlock;
            if (_anchor == null)
            {
                pose = default;
                return false;
            }
            pose = new Pose(_anchor.transform.position, Quaternion.Euler(0f, _yaw, 0f));
            return true;
        }

        public bool TryGetPointerRay(out Ray ray)
        {
            ray = _pointerRay;
            return _pointerFree;
        }

        public bool TryGetSelectRay(out Ray ray)
        {
            ray = _selectRay;
            if (!_selectRequested) return false;
            _selectRequested = false;
            return true;
        }

        // ---- IPlatformHud ----

        public string Hint
        {
            get
            {
                if (!_placing) return null;
                if (!_haveScenePermission)
                    return "Touch the table with your right hand and pinch. " +
                           "(Allow spatial data to aim at the table from a distance.)";
                return HasTable()
                    ? "Point your right hand at the table and pinch to place the miniature"
                    : "No table in Space Setup: touch the table with your right hand and pinch";
            }
        }

        public string ActionLabel => _placing ? (_anchor != null ? "Cancel" : null) : "Move miniature";

        public void OnAction()
        {
            if (_placing && _anchor != null) SetPlacing(false);
            else SetPlacing(true);
        }

        public string Controls => _placing
            ? "Pinch (or trigger): place the miniature."
            : "Pinch and let go: use the tool on a block. Look tool: pinch and drag to move the area. " +
              "Pinch with both hands: pull apart to grow, twist to turn.";

        // ---- behaviour ----

        private void OnEnable()
        {
            // a hand's "aim activate" (the pinch made while pointing) stands in for the trigger
            _trigger = new InputAction("Trigger", InputActionType.Button, "<XRController>{RightHand}/{TriggerButton}");
            _trigger.AddBinding("<HandInteraction>{RightHand}/pointerActivated");
            _leftTrigger = new InputAction("Left trigger", InputActionType.Button, "<XRController>{LeftHand}/{TriggerButton}");
            _leftTrigger.AddBinding("<HandInteraction>{LeftHand}/pointerActivated");
            _leftTrigger.Enable();
            _replace = new InputAction("Move", InputActionType.Button, "<XRController>{RightHand}/{SecondaryButton}");
            _stick = new InputAction("Stick", InputActionType.Value, "<XRController>{RightHand}/{Primary2DAxis}");
            _trigger.Enable();
            _replace.Enable();
            _stick.Enable();
        }

        private void OnSessionState(ARSessionStateChangedEventArgs args)
        {
            Debug.Log($"[AR Table] AR session state: {args.state}");
            LogPassthrough();
        }

        /// <summary>For the log: is the passthrough (camera) subsystem there and running, and is the clear colour transparent.</summary>
        private void LogPassthrough()
        {
            var cameraManager = headCamera != null ? headCamera.GetComponent<ARCameraManager>() : null;
            var subsystem = cameraManager != null ? cameraManager.subsystem : null;
            Debug.Log($"[AR Table] Passthrough: camera manager {(cameraManager == null ? "missing" : cameraManager.enabled ? "enabled" : "disabled")}, " +
                      $"subsystem {(subsystem == null ? "none" : subsystem.running ? "running" : "stopped")}, " +
                      $"clear {headCamera?.clearFlags} alpha {headCamera?.backgroundColor.a}, HDR {headCamera?.allowHDR}");
        }

        private void OnDisable()
        {
            ARSession.stateChanged -= OnSessionState;
            _trigger?.Dispose();
            _leftTrigger?.Dispose();
            _replace?.Dispose();
            _stick?.Dispose();
        }

        private void Start()
        {
            if (headCamera == null) headCamera = Camera.main;
            ARSession.stateChanged += OnSessionState;
            LogPassthrough();
            if (planeManager != null) planeManager.enabled = false; // needs the scene permission first
            SetPlacing(true);
            StartCoroutine(RequestScenePermission());
        }

        /// <summary>Tables come from Space Setup, which Horizon OS only shares after the user allows "spatial data".</summary>
        private IEnumerator RequestScenePermission()
        {
            yield return null; // let the XR session come up first
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(ScenePermission))
            {
                bool answered = false;
                var callbacks = new PermissionCallbacks();
                callbacks.PermissionGranted += _ => answered = true;
                callbacks.PermissionDenied += _ => answered = true;
                Permission.RequestUserPermission(ScenePermission, callbacks);
                float giveUp = Time.realtimeSinceStartup + 120f;
                while (!answered && Time.realtimeSinceStartup < giveUp) yield return null;
            }
            _haveScenePermission = Permission.HasUserAuthorizedPermission(ScenePermission);
#else
            _haveScenePermission = true;
#endif
            if (_haveScenePermission && planeManager != null)
            {
                planeManager.enabled = true;
                SetPlacing(_placing); // show or hide the planes to match
            }
        }

        private void Update()
        {
            if (rightController == null) return;
            var ray = new Ray(rightController.position, rightController.forward);
            bool pressed = _trigger.WasPressedThisFrame();
            float laserEnd = laserLength;
            bool showReticle = false;
            Vector3 reticlePoint = default;
            _pointerFree = false;
            _pointerRay = ray;
            _grabbing = false;

            if (HandleTwoHands())
            {
                pressed = false;
                _pressArmed = false; // a two-hand resize is not a select
            }
            else if (hud != null && hud.Point(ray, pressed, out float hudDistance))
            {
                laserEnd = hudDistance;
                pressed = false; // the HUD used it
                _pressArmed = false;
            }
            else if (_placing)
            {
                if (TryHitTable(ray, out Pose hitPose))
                {
                    laserEnd = Vector3.Distance(ray.origin, hitPose.position);
                    showReticle = true;
                    reticlePoint = hitPose.position;
                }
                if (pressed)
                    Place(showReticle ? reticlePoint : rightController.position);
            }
            else
            {
                // select on release, so starting a two-hand gesture with the right hand does not edit a block
                _pointerFree = _anchor != null;
                if (pressed) _pressArmed = true;
                _grabbing = _pressArmed && _anchor != null && _trigger.IsPressed();
                _grabHand = rightController.position;
                if (_pressArmed && _trigger.WasReleasedThisFrame())
                {
                    _pressArmed = false;
                    _selectRequested = true;
                    _selectRay = ray;
                }
                Vector2 stick = _stick.ReadValue<Vector2>();
                if (_anchor != null && stick.sqrMagnitude > 0.04f)
                {
                    if (Mathf.Abs(stick.x) > Mathf.Abs(stick.y))
                        _yaw += stick.x * turnDegreesPerSecond * Time.deltaTime;
                    else
                        unitsPerBlock = Mathf.Clamp(unitsPerBlock * Mathf.Pow(2f, stick.y * Time.deltaTime),
                            minUnitsPerBlock, maxUnitsPerBlock);
                }
            }

            if (_replace.WasPressedThisFrame()) SetPlacing(true);

            if (laser != null)
            {
                laser.SetPosition(0, ray.origin);
                laser.SetPosition(1, ray.GetPoint(laserEnd));
            }
            if (reticle != null)
            {
                reticle.gameObject.SetActive(showReticle);
                if (showReticle) reticle.position = reticlePoint + Vector3.up * 0.002f;
            }
        }

        /// <summary>Both hands pinching: the distance between them scales the miniature, turning the pair turns it.</summary>
        private bool HandleTwoHands()
        {
            bool both = _anchor != null && !_placing && leftController != null &&
                        _trigger.IsPressed() && _leftTrigger.IsPressed();
            if (!both)
            {
                _twoHand = false;
                return false;
            }
            Vector3 between = rightController.position - leftController.position;
            float distance = Mathf.Max(between.magnitude, 0.01f);
            float angle = Mathf.Atan2(between.x, between.z) * Mathf.Rad2Deg;
            if (!_twoHand)
            {
                _twoHand = true;
                _twoHandStartDistance = distance;
                _twoHandStartAngle = angle;
                _twoHandStartScale = unitsPerBlock;
                _twoHandStartYaw = _yaw;
                return true;
            }
            unitsPerBlock = Mathf.Clamp(_twoHandStartScale * distance / _twoHandStartDistance, minUnitsPerBlock, maxUnitsPerBlock);
            _yaw = _twoHandStartYaw + Mathf.DeltaAngle(_twoHandStartAngle, angle);
            return true;
        }

        private bool TryHitTable(Ray ray, out Pose pose)
        {
            // Quest 2 has no environment raycast (XR_META_environment_raycast), so AR Foundation's
            // raycasts return nothing there. Intersect the ray with the Space Setup planes directly instead.
            pose = default;
            if (!_haveScenePermission || planeManager == null || !planeManager.enabled) return false;
            float bestDistance = float.MaxValue;
            bool bestIsTable = false, found = false;
            foreach (ARPlane plane in planeManager.trackables)
            {
                if (plane.alignment != PlaneAlignment.HorizontalUp) continue;
                Transform t = plane.transform;
                Vector3 normal = t.up;
                float facing = Vector3.Dot(ray.direction, normal);
                if (facing > -1e-4f) continue; // must point down onto the top face
                float distance = Vector3.Dot(t.position - ray.origin, normal) / facing;
                if (distance < 0f || distance > laserLength) continue;
                Vector3 point = ray.GetPoint(distance);
                Vector3 local = t.InverseTransformPoint(point);
                _boundary.Clear();
                foreach (Vector2 p in plane.boundary) _boundary.Add(p);
                if (!Polygon2D.Contains(new Vector2(local.x, local.z), _boundary)) continue;
                bool isTable = (plane.classifications & PlaneClassifications.Table) != 0;
                // tables win over other surfaces (floor under the table); otherwise the nearest
                if (found && (bestIsTable && !isTable || bestIsTable == isTable && distance >= bestDistance)) continue;
                found = true;
                bestIsTable = isTable;
                bestDistance = distance;
                pose = new Pose(point, Quaternion.LookRotation(Vector3.ProjectOnPlane(ray.direction, normal), normal));
            }
            return found;
        }

        private readonly List<Vector2> _boundary = new List<Vector2>();

        private bool HasTable()
        {
            if (planeManager == null || !planeManager.enabled) return false;
            foreach (ARPlane plane in planeManager.trackables)
                if ((plane.classifications & PlaneClassifications.Table) != 0) return true;
            return false;
        }

        private async void Place(Vector3 position)
        {
            if (anchorManager == null || _anchorPending) return;
            _anchorPending = true;
            try
            {
                var result = await anchorManager.TryAddAnchorAsync(new Pose(position, Quaternion.identity));
                if (this == null) return;
                if (!result.status.IsSuccess())
                {
                    Debug.LogWarning("[AR Table] Could not create an anchor: " + result.status);
                    return;
                }
                if (_anchor != null) anchorManager.TryRemoveAnchor(_anchor);
                _anchor = result.value;
                _anchor.name = "Miniature anchor";

                // face away from the user: Unity +Z (Minecraft north) points from the head towards the anchor
                Vector3 away = position - headCamera.transform.position;
                away.y = 0f;
                _yaw = away.sqrMagnitude > 1e-6f ? Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg : 0f;
                SetPlacing(false);
            }
            finally
            {
                _anchorPending = false;
            }
        }

        private void SetPlacing(bool placing)
        {
            _placing = placing;
            if (planeManager == null || !planeManager.enabled) return;
            foreach (ARPlane plane in planeManager.trackables)
                plane.gameObject.SetActive(placing && plane.alignment == PlaneAlignment.HorizontalUp);
        }
    }
}
