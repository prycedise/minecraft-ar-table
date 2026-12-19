using System.Collections;
using System.Collections.Generic;
using ArTable.Viewer;
using ArTable.Viewer.Platform;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace ArTable.Platform.ARFoundation
{
    /// <summary>
    /// Phone AR (ARCore through AR Foundation): detect horizontal planes, tap one to anchor the
    /// miniature there, pinch to resize, twist with two fingers to turn it. "Move miniature" starts
    /// placing again. The miniature faces away from where you stood when you placed it, so you look
    /// at it from the south (Minecraft north is away from you).
    /// </summary>
    public sealed class ArFoundationPlatformLayer : MonoBehaviour, IPlatformLayer, IPlatformHud, IScalablePlacement
    {
        public void ScaleBy(float factor)
        {
            if (factor > 0f) unitsPerBlock = Mathf.Clamp(unitsPerBlock * factor, minUnitsPerBlock, maxUnitsPerBlock);
        }

        [SerializeField] private ARSession session;
        [SerializeField] private ARRaycastManager raycastManager;
        [SerializeField] private ARPlaneManager planeManager;
        [SerializeField] private ARAnchorManager anchorManager;
        [SerializeField] private Camera arCamera;

        [Tooltip("Metres per Minecraft block. 0.02 is 1:50 (a 32-block region is 64 cm wide).")]
        [SerializeField] private float unitsPerBlock = 0.02f;
        [SerializeField] private float minUnitsPerBlock = 0.004f;
        [SerializeField] private float maxUnitsPerBlock = 0.1f;

        private static readonly List<ARRaycastHit> Hits = new List<ARRaycastHit>();

        private ARAnchor _anchor;
        private float _yaw;
        private bool _placing = true;
        private bool _anchorPending;
        private bool _arReady;
        private string _startupProblem;
        private bool _selectRequested;
        private Vector2 _selectPosition;

        // two-finger gesture state
        private bool _gestureActive;
        private float _gestureStartDistance, _gestureStartAngle, _gestureStartScale, _gestureStartYaw;

        public string DisplayName => "Android";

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

        public bool TryGetSelectRay(out Ray ray)
        {
            ray = default;
            if (!_selectRequested || arCamera == null) return false;
            _selectRequested = false;
            ray = arCamera.ScreenPointToRay(_selectPosition);
            return true;
        }

        // ---- IPlatformHud ----

        public string Hint
        {
            get
            {
                if (_startupProblem != null) return _startupProblem;
                if (!_arReady) return "Starting AR...";
                if (!_placing) return null;
                return planeManager != null && planeManager.trackables.count > 0
                    ? "Tap the table to place the miniature"
                    : "Move the phone slowly to find the table";
            }
        }

        public string ActionLabel => !_arReady ? null : _placing ? (_anchor != null ? "Cancel" : null) : "Move miniature";

        public void OnAction()
        {
            if (_placing && _anchor != null) SetPlacing(false);
            else SetPlacing(true);
        }

        public string Controls => "Pinch: resize   Two-finger twist: turn   Move miniature: place it again";

        // ---- behaviour ----

        private void Start()
        {
            if (arCamera == null) arCamera = Camera.main;
            SetPlacing(true);
            StartCoroutine(StartAr());
        }

        /// <summary>
        /// The AR Session starts disabled. Ask for the camera first (so the Android dialog is not hidden
        /// behind ARCore's own screens), then check ARCore supports this phone, and only then start AR.
        /// Starting a session on an unsupported phone crashes inside Unity's ARCore plugin.
        /// </summary>
        private IEnumerator StartAr()
        {
            if (session == null)
            {
                _startupProblem = "No AR Session in the scene. Run AR Table > Set Up Android AR.";
                yield break;
            }
            session.enabled = false;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                bool answered = false;
                var callbacks = new PermissionCallbacks();
                callbacks.PermissionGranted += _ => answered = true;
                callbacks.PermissionDenied += _ => answered = true;
                Permission.RequestUserPermission(Permission.Camera, callbacks);
                float giveUp = Time.realtimeSinceStartup + 60f;
                while (!answered && Time.realtimeSinceStartup < giveUp) yield return null;
                if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
                {
                    _startupProblem = "AR needs the camera. Allow it in Settings > Apps > AR Table > Permissions, then reopen the app.";
                    yield break;
                }
            }
#endif

            // Enabling the session installs or updates ARCore if needed and checks the phone is supported
            // (AR Foundation 6.7 TryStartAsync). If that fails the session disables itself.
            ARSession.stateChanged += OnSessionStateChanged;
            session.enabled = true;
            _arReady = true;
        }

        private void LateUpdate()
        {
            if (_arReady && session != null && !session.enabled)
                StopAr("AR could not start on this phone. It may not support ARCore (see Google's list of supported devices).");
        }

        private void OnSessionStateChanged(ARSessionStateChangedEventArgs args)
        {
            // some phones only find out at session creation; stop before the ARCore plugin trips over it
            if (args.state == ARSessionState.Unsupported)
                StopAr("This phone does not support ARCore, so AR can't run on it (see Google's list of supported devices).");
        }

        private void StopAr(string problem)
        {
            if (session != null) session.enabled = false;
            _arReady = false;
            _startupProblem = problem;
            Debug.LogWarning("[AR Table] " + problem);
        }

        private void OnDestroy()
        {
            ARSession.stateChanged -= OnSessionStateChanged;
        }

        private void Update()
        {
            if (!_arReady) return;
            if (Input.touchCount == 2 && _anchor != null)
            {
                HandleTwoFingerGesture(Input.GetTouch(0), Input.GetTouch(1));
                return;
            }
            _gestureActive = false;

            if (Input.touchCount != 1) return;
            Touch touch = Input.GetTouch(0);
            if (touch.phase != TouchPhase.Began || ViewerHud.IsOverHud(touch.position)) return;

            if (_placing)
            {
                TryPlace(touch.position);
            }
            else
            {
                _selectRequested = true;
                _selectPosition = touch.position;
            }
        }

        private void TryPlace(Vector2 screenPosition)
        {
            if (_anchorPending || raycastManager == null ||
                !raycastManager.Raycast(screenPosition, Hits, TrackableType.PlaneWithinPolygon))
                return;
            foreach (ARRaycastHit hit in Hits)
            {
                if (!(hit.trackable is ARPlane plane) || plane.alignment != PlaneAlignment.HorizontalUp)
                    continue;
                Place(hit.pose);
                return;
            }
        }

        private async void Place(Pose hitPose)
        {
            if (anchorManager == null) return;
            _anchorPending = true;
            try
            {
                // ARCore keeps an anchor fixed to the real table as its map of the room improves
                var result = await anchorManager.TryAddAnchorAsync(new Pose(hitPose.position, Quaternion.identity));
                if (this == null) return; // destroyed while waiting
                if (!result.status.IsSuccess())
                {
                    Debug.LogWarning("[AR Table] Could not create an anchor: " + result.status);
                    return;
                }
                if (_anchor != null) anchorManager.TryRemoveAnchor(_anchor);
                _anchor = result.value;
                _anchor.name = "Miniature anchor";

                // face away from the user: Unity +Z (Minecraft north) points from the camera towards the anchor
                Vector3 away = hitPose.position - arCamera.transform.position;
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
            if (planeManager == null) return;
            planeManager.enabled = placing; // stop looking for planes once placed: saves battery and CPU
            foreach (ARPlane plane in planeManager.trackables)
                plane.gameObject.SetActive(placing);
        }

        private void HandleTwoFingerGesture(Touch a, Touch b)
        {
            Vector2 delta = b.position - a.position;
            float distance = delta.magnitude;
            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            if (!_gestureActive || a.phase == TouchPhase.Began || b.phase == TouchPhase.Began)
            {
                _gestureActive = true;
                _gestureStartDistance = Mathf.Max(distance, 1f);
                _gestureStartAngle = angle;
                _gestureStartScale = unitsPerBlock;
                _gestureStartYaw = _yaw;
                return;
            }
            unitsPerBlock = Mathf.Clamp(_gestureStartScale * distance / _gestureStartDistance, minUnitsPerBlock, maxUnitsPerBlock);
            // screen angles grow anticlockwise; turning the fingers anticlockwise turns the miniature anticlockwise seen from above
            _yaw = _gestureStartYaw - Mathf.DeltaAngle(_gestureStartAngle, angle);
        }
    }
}
