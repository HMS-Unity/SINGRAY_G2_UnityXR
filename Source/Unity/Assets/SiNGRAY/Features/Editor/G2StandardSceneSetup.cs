using System;
using System.IO;
using System.Linq;
using Singray.G2;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Singray.NativeXR.Editor
{
    internal static class G2StandardSceneSetup
    {
        const string SimulatorPath = "Packages/org.mixedrealitytoolkit.input/Simulation/Prefabs/MRTKInputSimulator.prefab";
        const string PipelinePath = "Assets/Settings/XvXRUniversalRenderPipeline.asset";

        internal static Scene Create(string path)
        {
            CheckDestination(path);
            var previous = SceneManager.GetActiveScene();
            if (!previous.isLoaded || SceneManager.sceneCount != 1 || EditorApplication.isCompiling ||
                EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Open one scene in Edit Mode outside Prefab Mode and wait for compilation.");

            var simulator = AssetDatabase.LoadAssetAtPath<GameObject>(SimulatorPath);
            if (!simulator) throw new InvalidOperationException("Restore the MRTK Input Simulator prefab.");
            var pipeline = GraphicsSettings.currentRenderPipeline;
            bool assignPipeline = !pipeline;
            if (assignPipeline) pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            if (!(pipeline is UniversalRenderPipelineAsset))
                throw new InvalidOperationException("Assign URP 14 in Graphics and the active quality level, or restore " + PipelinePath + ".");

            if (Application.isBatchMode && previous.isDirty)
                throw new InvalidOperationException("Save the active scene before creating a standard scene in batch mode.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return default;
            // The user may have saved an untitled scene at the requested destination.
            CheckDestination(path);

            using (G2SetupWindow.TrackInstallerSetup())
            {
                var originalPipeline = GraphicsSettings.defaultRenderPipeline;
                // Unity cannot open an additive scene while an untitled scene is active.
                // Keep a saved scene loaded for rollback. Never discard an unsaved edit here.
                bool keepPrevious = !string.IsNullOrEmpty(previous.path);
                if (!keepPrevious && previous.isDirty)
                    throw new InvalidOperationException("Save the untitled scene before creating a G2 standard scene.");
                var mode = keepPrevious ? NewSceneMode.Additive : NewSceneMode.Single;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, mode);
                try
                {
                    if (SceneManager.GetActiveScene() != scene) SceneManager.SetActiveScene(scene);
                    if (SceneManager.GetActiveScene() != scene)
                        throw new InvalidOperationException("Could not activate the new scene.");
                    if (assignPipeline) GraphicsSettings.defaultRenderPipeline = pipeline;
                    PrefabUtility.InstantiatePrefab(simulator, scene);
                    var review = keepPrevious ? G2XRDisplaySetup.ApplyToActiveScene(true, scene) : G2XRDisplaySetup.ApplyAndroid(true);
                    var manager = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<G2SdkManager>(true)).Single();
                    var settings = new SerializedObject(manager);
                    settings.FindProperty("startup").intValue = 0;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                    PrefabUtility.RecordPrefabInstancePropertyModifications(manager);

                    var light = new GameObject("Directional Light", typeof(Light)).GetComponent<Light>();
                    light.type = LightType.Directional;
                    light.transform.rotation = Quaternion.Euler(50, -30, 0);
                    new GameObject("G2 Features", typeof(G2StandardScene));

                    if (!EditorSceneManager.SaveScene(scene, path))
                        throw new IOException("Could not save the standard scene at " + path + ".");
                    Debug.Log(review.Report);
                }
                catch
                {
                    if (assignPipeline) GraphicsSettings.defaultRenderPipeline = originalPipeline;
                    if (keepPrevious)
                    {
                        SceneManager.SetActiveScene(previous);
                        EditorSceneManager.CloseScene(scene, true);
                    }
                    else EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                    throw;
                }
                if (keepPrevious && !EditorSceneManager.CloseScene(previous, true))
                    Debug.LogWarning("The standard scene is ready. Close the previous scene to continue in single-scene mode.");
                return scene;
            }
        }

        static void CheckDestination(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) || path.Contains("\\") ||
                path.Split('/').Any(part => part.Length == 0 || part == "." || part == "..") ||
                !AssetDatabase.IsValidFolder(Path.GetDirectoryName(path).Replace('\\', '/')))
                throw new ArgumentException("Choose a .unity file in an existing folder under Assets.", nameof(path));
            if (path.StartsWith("Assets/MRTKOfficial/", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose a folder outside the official sample assets.", nameof(path));
            if (File.Exists(path) || File.Exists(path + ".meta") || Directory.Exists(path))
                throw new IOException("A project asset already uses this path. Choose a new scene name.");
        }
    }
}
