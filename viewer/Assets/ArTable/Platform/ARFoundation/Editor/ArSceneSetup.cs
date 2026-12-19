using System.IO;
using ArTable.Platform.ARFoundation;
using ArTable.Viewer;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.ARCore;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARCore;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;

namespace ArTable.EditorTools
{
    /// <summary>
    /// Sets the project up for phone AR and creates the AR scene. Menu: AR Table > Set Up Android AR.
    /// Headless: Unity.exe -batchmode -quit -projectPath viewer -executeMethod ArTable.EditorTools.ArSceneSetup.SetUpAndroidAr
    /// Safe to run again: it rebuilds the scene and re-applies the settings.
    /// </summary>
    public static class ArSceneSetup
    {
        private const string ScenePath = "Assets/Scenes/ArViewer.unity";
        private const string PlaneMaterialPath = "Assets/ArTable/Platform/ARFoundation/PlaneOverlay.mat";
        private const string PlanePrefabPath = "Assets/ArTable/Platform/ARFoundation/ArPlane.prefab";
        private const string XrSettingsFolder = "Assets/XR";

        [MenuItem("AR Table/Set Up Android AR")]
        public static void SetUpAndroidAr()
        {
            ConfigurePlayerSettings();
            ConfigureXr();
            CreateScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[AR Table] Android AR set up. Scene: " + ScenePath);
        }

        // ---- Player settings (values follow the ARCore 6.7 project validation rules) ----

        private static void ConfigurePlayerSettings()
        {
            var android = NamedBuildTarget.Android;
            PlayerSettings.companyName = "MC AR Table";
            PlayerSettings.productName = "AR Table";
            PlayerSettings.SetApplicationIdentifier(android, "com.mcartable.viewer");
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            // ARCore with OpenGL ES 3 needs API 26 on Unity 6.5+ when AR is Required
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            // the viewer talks to the PC over a plain WebSocket (ws://) on the local network
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            // Active Input Handling must be "Both" (ProjectSettings.asset activeInputHandler: 2): AR Foundation's
            // camera tracking uses the Input System, the viewer's touch and mouse input the old Input class.
            // Unity has no public API for it, so it is set in the checked-in ProjectSettings.asset.
        }

        // ---- XR Plug-in Management: ARCore loader on Android, initialise on startup ----

        private static void ConfigureXr()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                Directory.CreateDirectory(XrSettingsFolder);
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, XrSettingsFolder + "/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

            XRGeneralSettings general = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            general.InitManagerOnStart = true;
            EditorUtility.SetDirty(general);

            // Android allows one XR provider at a time: turn off OpenXR (Meta Quest) if it was set up
            const string openXrLoader = "UnityEngine.XR.OpenXR.OpenXRLoader";
            if (XRPackageMetadataStore.IsLoaderAssigned(openXrLoader, BuildTargetGroup.Android))
                XRPackageMetadataStore.RemoveLoader(general.Manager, openXrLoader, BuildTargetGroup.Android);

            string loader = typeof(ARCoreLoader).FullName;
            if (!XRPackageMetadataStore.IsLoaderAssigned(loader, BuildTargetGroup.Android) &&
                !XRPackageMetadataStore.AssignLoader(general.Manager, loader, BuildTargetGroup.Android))
                throw new System.InvalidOperationException("Could not enable the ARCore loader for Android");

            ARCoreSettings arcore = ARCoreSettings.currentSettings;
            if (arcore == null)
            {
                Directory.CreateDirectory(XrSettingsFolder + "/Settings");
                arcore = ScriptableObject.CreateInstance<ARCoreSettings>();
                AssetDatabase.CreateAsset(arcore, XrSettingsFolder + "/Settings/ARCoreSettings.asset");
                ARCoreSettings.currentSettings = arcore;
            }
            arcore.requirement = ARCoreSettings.Requirement.Required;
            arcore.depth = ARCoreSettings.Requirement.Optional; // the default (Required) would block phones without depth
            EditorUtility.SetDirty(arcore);
        }

        // ---- Scene ----

        private static void CreateScene()
        {
            Material blocks = SceneSetup.GetOrCreateBlockMaterial();
            GameObject planePrefab = GetOrCreatePlanePrefab();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var sessionObject = new GameObject("AR Session", typeof(ARSession), typeof(ARInputManager));
            var session = sessionObject.GetComponent<ARSession>();
            session.enabled = false; // ArFoundationPlatformLayer starts it after the camera and support checks

            // XR Origin (Mobile AR), built the same way as AR Foundation's GameObject > XR menu item
            var originObject = new GameObject("XR Origin", typeof(XROrigin));
            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(originObject.transform, false);
            var cameraObject = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener),
                typeof(ARCameraManager), typeof(ARCameraBackground), typeof(TrackedPoseDriver)) { tag = "MainCamera" };
            cameraObject.transform.SetParent(offset.transform, false);
            var camera = cameraObject.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 20f;
            var poseDriver = cameraObject.GetComponent<TrackedPoseDriver>();
            var position = new InputAction("Position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            position.AddBinding("<HandheldARInputDevice>/devicePosition");
            var rotation = new InputAction("Rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            rotation.AddBinding("<HandheldARInputDevice>/deviceRotation");
            poseDriver.positionInput = new InputActionProperty(position);
            poseDriver.rotationInput = new InputActionProperty(rotation);

            var origin = originObject.GetComponent<XROrigin>();
            origin.CameraFloorOffsetObject = offset;
            origin.Camera = camera;

            var planeManager = originObject.AddComponent<ARPlaneManager>();
            planeManager.planePrefab = planePrefab;
            planeManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            var raycastManager = originObject.AddComponent<ARRaycastManager>();
            var anchorManager = originObject.AddComponent<ARAnchorManager>();

            // the miniature: RegionViewer with the AR platform layer and the HUD
            var viewerObject = new GameObject("AR Table");
            var platform = viewerObject.AddComponent<ArFoundationPlatformLayer>();
            var platformSo = new SerializedObject(platform);
            platformSo.FindProperty("session").objectReferenceValue = session;
            platformSo.FindProperty("raycastManager").objectReferenceValue = raycastManager;
            platformSo.FindProperty("planeManager").objectReferenceValue = planeManager;
            platformSo.FindProperty("anchorManager").objectReferenceValue = anchorManager;
            platformSo.FindProperty("arCamera").objectReferenceValue = camera;
            platformSo.ApplyModifiedPropertiesWithoutUndo();

            var viewer = viewerObject.AddComponent<RegionViewer>();
            var viewerSo = new SerializedObject(viewer);
            viewerSo.FindProperty("blockMaterial").objectReferenceValue = blocks;
            viewerSo.FindProperty("platformLayer").objectReferenceValue = platform;
            viewerSo.ApplyModifiedPropertiesWithoutUndo();
            viewerObject.AddComponent<ViewerHud>();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            SceneSetup.AddSceneToBuild(ScenePath);
        }

        private static GameObject GetOrCreatePlanePrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PlanePrefabPath);
            if (existing != null) return existing;

            var material = AssetDatabase.LoadAssetAtPath<Material>(PlaneMaterialPath);
            if (material == null)
            {
                Shader shader = Shader.Find("ArTable/PlaneOverlay");
                if (shader == null)
                    throw new System.InvalidOperationException("Shader ArTable/PlaneOverlay not found; did the project import fully?");
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, PlaneMaterialPath);
            }

            var go = new GameObject("AR Plane", typeof(ARPlane), typeof(ARPlaneMeshVisualizer),
                typeof(MeshFilter), typeof(MeshRenderer));
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, PlanePrefabPath);
            Object.DestroyImmediate(go);
            return prefab;
        }
    }
}
