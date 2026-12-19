using System.IO;
using ArTable.Platform.MetaQuest;
using ArTable.Viewer;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.Meta;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace ArTable.EditorTools
{
    /// <summary>
    /// Sets the project up for Meta Quest mixed reality and creates the Quest scene. Menu: AR Table > Set Up Meta Quest.
    /// Headless: Unity.exe -batchmode -quit -projectPath viewer -buildTarget Android -executeMethod ArTable.EditorTools.QuestSetup.SetUpMetaQuest
    /// Android allows one XR provider at a time, so this turns ARCore off; AR Table > Set Up Android AR turns it back on.
    /// </summary>
    public static class QuestSetup
    {
        private const string ScenePath = "Assets/Scenes/QuestViewer.unity";
        private const string Folder = "Assets/ArTable/Platform/MetaQuest";
        private const string PlanePrefabPath = "Assets/ArTable/Platform/ARFoundation/ArPlane.prefab";
        private const string PlaneMaterialPath = "Assets/ArTable/Platform/ARFoundation/PlaneOverlay.mat";
        private const string OpenXRLoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";
        private const string ARCoreLoaderType = "UnityEngine.XR.ARCore.ARCoreLoader";

        [MenuItem("AR Table/Set Up Meta Quest")]
        public static void SetUpMetaQuest()
        {
            ConfigurePlayerSettings();
            ConfigureXr();
            CreateScene();
            AssetDatabase.SaveAssets();
            Debug.Log("[AR Table] Meta Quest set up. Scene: " + ScenePath);
        }

        private static void ConfigurePlayerSettings()
        {
            var android = NamedBuildTarget.Android;
            PlayerSettings.companyName = "MC AR Table";
            PlayerSettings.productName = "AR Table";
            PlayerSettings.SetApplicationIdentifier(android, "com.mcartable.viewer");
            PlayerSettings.SetScriptingBackend(android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel32; // Horizon OS is Android 12L or newer
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan }); // Meta's recommendation
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed; // plain ws:// on the local network
        }

        private static void ConfigureXr()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.settingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                Directory.CreateDirectory("Assets/XR");
                perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.settingsKey, perTarget, true);
            }
            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            XRGeneralSettings general = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            general.InitManagerOnStart = true;
            EditorUtility.SetDirty(general);

            if (XRPackageMetadataStore.IsLoaderAssigned(ARCoreLoaderType, BuildTargetGroup.Android))
                XRPackageMetadataStore.RemoveLoader(general.Manager, ARCoreLoaderType, BuildTargetGroup.Android);
            if (!XRPackageMetadataStore.IsLoaderAssigned(OpenXRLoaderType, BuildTargetGroup.Android) &&
                !XRPackageMetadataStore.AssignLoader(general.Manager, OpenXRLoaderType, BuildTargetGroup.Android))
                throw new System.InvalidOperationException("Could not enable the OpenXR loader for Android");

            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Android);
            OpenXRSettings settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            var featureSet = OpenXRFeatureSetManager.GetFeatureSetWithId(BuildTargetGroup.Android, "com.unity.openxr.featureset.meta");
            if (featureSet != null) featureSet.isEnabled = true;

            Enable<MetaQuestFeature>(settings).enableSystemKeyboard = true; // for typing the server address
            Enable<OculusTouchControllerProfile>(settings);
            Enable<HandInteractionProfile>(settings); // hands: aim pose + pinch, as an XRController
            // Meta passthrough is submitted as a composition layer; without this feature the layer is
            // created in Unity but never reaches the headset, and the background stays black.
            Enable<UnityEngine.XR.OpenXR.Features.CompositionLayers.OpenXRCompositionLayersFeature>(settings);
            Enable<ARSessionFeature>(settings);
            Enable<ARCameraFeature>(settings);   // passthrough
            Enable<ARPlaneFeature>(settings);    // tables from Space Setup
            Enable<ARAnchorFeature>(settings);
            EditorUtility.SetDirty(settings);
        }

        private static T Enable<T>(OpenXRSettings settings) where T : OpenXRFeature
        {
            T feature = settings.GetFeature<T>();
            if (feature == null) throw new System.InvalidOperationException("OpenXR feature not found: " + typeof(T).Name);
            feature.enabled = true;
            EditorUtility.SetDirty(feature);
            return feature;
        }

        private static void CreateScene()
        {
            Material blocks = SceneSetup.GetOrCreateBlockMaterial();
            Material laserMaterial = GetOrCreateMaterial(Folder + "/Laser.mat", "ArTable/PlaneOverlay", new Color(0.35f, 0.8f, 1f, 0.8f));
            Material hudPanel = GetOrCreateMaterial(Folder + "/HudPanel.mat", "ArTable/PlaneOverlay", new Color(0.08f, 0.09f, 0.12f, 0.85f));
            Material hudText = GetOrCreateMaterial(Folder + "/HudText.mat", "ArTable/WorldText", Color.white);
            GameObject planePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlanePrefabPath);
            if (planePrefab == null) planePrefab = CreatePlanePrefab();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            new GameObject("AR Session", typeof(ARSession), typeof(ARInputManager));

            var originObject = new GameObject("XR Origin", typeof(XROrigin));
            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(originObject.transform, false);

            var cameraObject = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener),
                typeof(ARCameraManager), typeof(TrackedPoseDriver)) { tag = "MainCamera" };
            cameraObject.transform.SetParent(offset.transform, false);
            var camera = cameraObject.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0f, 0f, 0f, 0f); // alpha 0 lets passthrough show behind the scene
            camera.nearClipPlane = 0.02f;
            // Built-in pipeline: HDR renders to an intermediate buffer whose resolve can drop the alpha
            // passthrough needs, leaving a black background. MSAA is not needed either.
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.farClipPlane = 30f;
            SetPoseInputs(cameraObject.GetComponent<TrackedPoseDriver>(),
                "<XRHMD>/centerEyePosition", "<XRHMD>/centerEyeRotation");

            var origin = originObject.GetComponent<XROrigin>();
            origin.CameraFloorOffsetObject = offset;
            origin.Camera = camera;
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;

            Transform right = CreateController("Right Controller", offset.transform, "RightHand");
            Transform left = CreateController("Left Controller", offset.transform, "LeftHand");
            // grip pose: its +X axis is the left palm's normal, which the wrist menu uses
            var leftGrip = new GameObject("Left Grip", typeof(TrackedPoseDriver));
            leftGrip.transform.SetParent(offset.transform, false);
            SetPoseInputs(leftGrip.GetComponent<TrackedPoseDriver>(),
                "<XRController>{LeftHand}/devicePosition", "<XRController>{LeftHand}/deviceRotation");

            var laser = right.gameObject.AddComponent<LineRenderer>();
            laser.useWorldSpace = true;
            laser.positionCount = 2;
            laser.startWidth = 0.003f;
            laser.endWidth = 0.001f;
            laser.sharedMaterial = laserMaterial;
            laser.shadowCastingMode = ShadowCastingMode.Off;
            laser.receiveShadows = false;

            var reticle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            reticle.name = "Reticle";
            Object.DestroyImmediate(reticle.GetComponent<Collider>());
            reticle.transform.localScale = new Vector3(0.03f, 0.0005f, 0.03f);
            var reticleRenderer = reticle.GetComponent<Renderer>();
            reticleRenderer.sharedMaterial = laserMaterial;
            reticleRenderer.shadowCastingMode = ShadowCastingMode.Off;
            reticle.SetActive(false);

            var planeManager = originObject.AddComponent<ARPlaneManager>();
            planeManager.planePrefab = planePrefab;
            planeManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            var anchorManager = originObject.AddComponent<ARAnchorManager>();

            var viewerObject = new GameObject("AR Table");
            var platform = viewerObject.AddComponent<MetaQuestPlatformLayer>();
            var viewer = viewerObject.AddComponent<RegionViewer>();
            var hud = new GameObject("World HUD").AddComponent<WorldSpaceHud>();

            var platformSo = new SerializedObject(platform);
            platformSo.FindProperty("planeManager").objectReferenceValue = planeManager;
            platformSo.FindProperty("anchorManager").objectReferenceValue = anchorManager;
            platformSo.FindProperty("headCamera").objectReferenceValue = camera;
            platformSo.FindProperty("rightController").objectReferenceValue = right;
            platformSo.FindProperty("leftController").objectReferenceValue = left;
            platformSo.FindProperty("laser").objectReferenceValue = laser;
            platformSo.FindProperty("reticle").objectReferenceValue = reticle.transform;
            platformSo.FindProperty("hud").objectReferenceValue = hud;
            platformSo.ApplyModifiedPropertiesWithoutUndo();

            var viewerSo = new SerializedObject(viewer);
            viewerSo.FindProperty("blockMaterial").objectReferenceValue = blocks;
            viewerSo.FindProperty("platformLayer").objectReferenceValue = platform;
            viewerSo.ApplyModifiedPropertiesWithoutUndo();

            var hudSo = new SerializedObject(hud);
            hudSo.FindProperty("viewer").objectReferenceValue = viewer;
            hudSo.FindProperty("follow").objectReferenceValue = left;
            hudSo.FindProperty("palm").objectReferenceValue = leftGrip.transform;
            hudSo.FindProperty("textMaterial").objectReferenceValue = hudText;
            hudSo.FindProperty("panelMaterial").objectReferenceValue = hudPanel;
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            SceneSetup.AddSceneToBuild(ScenePath);
        }

        /// <summary>A controller object that follows the aim pose (the direction a laser should point).</summary>
        private static Transform CreateController(string name, Transform parent, string hand)
        {
            var go = new GameObject(name, typeof(TrackedPoseDriver));
            go.transform.SetParent(parent, false);
            SetPoseInputs(go.GetComponent<TrackedPoseDriver>(),
                $"<XRController>{{{hand}}}/pointerPosition", $"<XRController>{{{hand}}}/pointerRotation");
            return go.transform;
        }

        private static void SetPoseInputs(TrackedPoseDriver driver, string position, string rotation)
        {
            driver.positionInput = new InputActionProperty(new InputAction("Position", binding: position, expectedControlType: "Vector3"));
            driver.rotationInput = new InputActionProperty(new InputAction("Rotation", binding: rotation, expectedControlType: "Quaternion"));
        }

        private static Material GetOrCreateMaterial(string path, string shaderName, Color color)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            Shader shader = Shader.Find(shaderName);
            if (shader == null) throw new System.InvalidOperationException($"Shader {shaderName} not found; did the project import fully?");
            material = new Material(shader) { color = color };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        private static GameObject CreatePlanePrefab()
        {
            Material material = GetOrCreateMaterial(PlaneMaterialPath, "ArTable/PlaneOverlay", new Color(0.2f, 0.75f, 1f, 0.25f));
            var go = new GameObject("AR Plane", typeof(ARPlane), typeof(ARPlaneMeshVisualizer), typeof(MeshFilter), typeof(MeshRenderer));
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, PlanePrefabPath);
            Object.DestroyImmediate(go);
            return prefab;
        }
    }
}
