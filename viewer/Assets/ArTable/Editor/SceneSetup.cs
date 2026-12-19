using System.IO;
using System.Linq;
using ArTable.Viewer;
using ArTable.Viewer.Platform;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ArTable.EditorTools
{
    /// <summary>
    /// Creates the block material and the desktop viewer scene. Menu: AR Table > Create Desktop Viewer Scene.
    /// Headless: Unity.exe -batchmode -quit -projectPath viewer -executeMethod ArTable.EditorTools.SceneSetup.CreateDesktopScene
    /// </summary>
    public static class SceneSetup
    {
        private const string MaterialPath = "Assets/ArTable/Materials/Blocks.mat";
        private const string ScenePath = "Assets/Scenes/DesktopViewer.unity";

        [MenuItem("AR Table/Create Desktop Viewer Scene")]
        public static void CreateDesktopScene()
        {
            Material material = GetOrCreateBlockMaterial();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var viewerObject = new GameObject("AR Table");
            viewerObject.AddComponent<DesktopPlatformLayer>();
            var viewer = viewerObject.AddComponent<RegionViewer>();
            viewerObject.AddComponent<ViewerHud>();
            var so = new SerializedObject(viewer);
            so.FindProperty("blockMaterial").objectReferenceValue = material;
            so.FindProperty("platformLayer").objectReferenceValue = viewerObject.GetComponent<DesktopPlatformLayer>();
            so.ApplyModifiedPropertiesWithoutUndo();

            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.16f, 0.18f, 0.22f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 5000f;
            var orbit = cameraObject.AddComponent<OrbitCamera>();
            var orbitSo = new SerializedObject(orbit);
            orbitSo.FindProperty("viewer").objectReferenceValue = viewer;
            orbitSo.ApplyModifiedPropertiesWithoutUndo();
            cameraObject.transform.position = new Vector3(-40, 40, -40);
            cameraObject.transform.LookAt(Vector3.zero);

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);

            AddSceneToBuild(ScenePath);
            Debug.Log("[AR Table] Created " + ScenePath);
        }

        /// <summary>
        /// Headless APK build of the first scene in the build list (the one the last set-up menu put there)
        /// to Builds/ArTable.apk. Start Unity with -buildTarget Android so it is already on Android:
        /// Unity.exe -batchmode -quit -projectPath viewer -buildTarget Android -executeMethod ArTable.EditorTools.SceneSetup.BuildAndroidApk
        /// </summary>
        public static void BuildAndroidApk()
        {
            var first = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled);
            if (first == null) throw new System.InvalidOperationException("No scene in the build list");
            var options = new BuildPlayerOptions
            {
                scenes = new[] { first.path },
                locationPathName = "Builds/ArTable.apk",
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None,
            };
            var report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[AR Table] Build of {first.path} {report.summary.result}: {report.summary.totalErrors} errors, " +
                      $"{report.summary.totalTime}");
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }

        /// <summary>Puts a scene first in the build list, so it is the one a player build starts with.</summary>
        public static void AddSceneToBuild(string scenePath)
        {
            var scenes = EditorBuildSettings.scenes.Where(s => s.path != scenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(scenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
        }

        public static Material GetOrCreateBlockMaterial()
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null) return material;
            Shader shader = Shader.Find("ArTable/VertexColor");
            if (shader == null)
                throw new System.InvalidOperationException("Shader ArTable/VertexColor not found; did the project import fully?");
            Directory.CreateDirectory(Path.GetDirectoryName(MaterialPath));
            material = new Material(shader) { enableInstancing = true };
            AssetDatabase.CreateAsset(material, MaterialPath);
            return material;
        }
    }
}
