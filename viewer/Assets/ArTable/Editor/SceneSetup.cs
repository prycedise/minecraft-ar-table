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
            Material material = GetOrCreateMaterial();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var viewerObject = new GameObject("AR Table");
            viewerObject.AddComponent<DesktopPlatformLayer>();
            var viewer = viewerObject.AddComponent<RegionViewer>();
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

            var scenes = EditorBuildSettings.scenes.Where(s => s.path != ScenePath).ToList();
            scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("[AR Table] Created " + ScenePath);
        }

        private static Material GetOrCreateMaterial()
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
