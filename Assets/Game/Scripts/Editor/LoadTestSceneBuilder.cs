using System.IO;
using Game.App;
using Game.Net;
using Mirror;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Editor
{
    public static class LoadTestSceneBuilder
    {
        public const string ScenePath = "Assets/Game/Scenes/LaboratoryLoad.unity";
        private const string AssetDirectory = "Assets/Game/Resources/LaboratoryLoad";

        [MenuItem("Game/Laboratories/Create Load Scene")]
        public static void Create()
        {
            Directory.CreateDirectory(AssetDirectory);
            AssetDatabase.Refresh();
            GameObject target = Prefab("LoadTarget", false, new Color(0.1f, 0.6f, 1));
            GameObject observer = Prefab("LoadObserver", true, new Color(1, 0.5f, 0.1f));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var arena = new GameObject("ArenaRoot");
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Arena 200 x 200";
            floor.transform.SetParent(arena.transform, false);
            floor.transform.localPosition = new Vector3(0, -0.1f, 0);
            floor.transform.localScale = new Vector3(200, 0.1f, 200);
            string floorPath = AssetDirectory + "/Floor.mat";
            Material floorMaterial = AssetDatabase.LoadAssetAtPath<Material>(floorPath);
            if (floorMaterial == null)
            {
                floorMaterial = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                floorMaterial.SetColor("_BaseColor", new Color(0.08f, 0.1f, 0.14f));
                AssetDatabase.CreateAsset(floorMaterial, floorPath);
            }

            floor.GetComponent<Renderer>().sharedMaterial = floorMaterial;
            Object.DestroyImmediate(floor.GetComponent<Collider>());
            var cameraObject = new GameObject("Load Camera");
            cameraObject.transform.SetParent(arena.transform, false);
            cameraObject.transform.localPosition = new Vector3(0, 180, 0);
            cameraObject.transform.localRotation = Quaternion.Euler(90, 0, 0);
            var camera = cameraObject.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 110;
            camera.farClipPlane = 500;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.04f, 0.06f, 0.09f);
            var bootstrap = new GameObject("Load Experiment").AddComponent<LoadTestBootstrap>();
            var serialized = new SerializedObject(bootstrap);
            serialized.FindProperty("_targetPrefab").objectReferenceValue = target;
            serialized.FindProperty("_observerPrefab").objectReferenceValue = observer;
            serialized.FindProperty("_arenaRoot").objectReferenceValue = arena.transform;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
        }

        private static GameObject Prefab(string name, bool observer, Color color)
        {
            string path = AssetDirectory + "/" + name + ".prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                return existing;
            }

            var material = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            material.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(material, AssetDirectory + "/" + name + ".mat");
            GameObject instance = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            instance.name = name;
            instance.GetComponent<Renderer>().sharedMaterial = material;
            Object.DestroyImmediate(instance.GetComponent<Collider>());
            instance.AddComponent<NetworkIdentity>();
            if (observer)
            {
                instance.AddComponent<LoadObserverNet>();
            }
            else
            {
                instance.AddComponent<LoadTargetNet>();
            }

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(instance, path);
            Object.DestroyImmediate(instance);
            return prefab;
        }

        public static void BuildWindows()
        {
            if (!File.Exists(ScenePath))
            {
                Create();
            }

            Directory.CreateDirectory("Builds/Laboratory");
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                target = BuildTarget.StandaloneWindows64,
                locationPathName = "Builds/Laboratory/PudgeLoad.exe",
                options = BuildOptions.Development
            };
            AddressableAssetSettings settings = AddressableAssetSettingsDefaultObject.Settings;
            AddressableAssetSettings.PlayerBuildOption previous = settings.BuildAddressablesWithPlayerBuild;
            Object[] preloaded = PlayerSettings.GetPreloadedAssets();
            try
            {
                // This scene has no Addressables dependencies; it uses serialized prefabs only.
                settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.DoNotBuildWithPlayer;
                BuildReport report = BuildPipeline.BuildPlayer(options);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    throw new BuildFailedException("Load experiment build failed: " + report.summary.result);
                }
            }
            finally
            {
                settings.BuildAddressablesWithPlayerBuild = previous;
                PlayerSettings.SetPreloadedAssets(preloaded);
                AssetDatabase.SaveAssets();
            }
        }
    }
}
