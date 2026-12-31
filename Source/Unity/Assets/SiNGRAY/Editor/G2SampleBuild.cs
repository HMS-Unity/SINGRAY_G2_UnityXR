using System;
using System.IO;
using Singray.NativeXR.Editor;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Singray.Installed
{
    public sealed class G2SampleBuild : EditorWindow
    {
        static readonly string[] Labels = { "Hand", "Camera Viewer", "Space", "Key Input", "All-in-One" };
        static readonly string[] Scenes = {
            "G2HandInteractionExamples", "G2CameraViewer", "G2Space", "G2KeyInput", "G2AllInOne"
        };
        const int Combined = 4;
        const string Pipeline = "Assets/Settings/XvXRUniversalRenderPipeline.asset";
        static bool pending;
        static bool CanRun => EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android &&
            !EditorApplication.isCompiling && !EditorApplication.isPlayingOrWillChangePlaymode &&
            !BuildPipeline.isBuildingPlayer && PrefabStageUtility.GetCurrentPrefabStage() == null;

        [MenuItem("SiNGRAY/Build Samples", false, 5)]
        public static void ShowWindow()
        {
            var window = GetWindow<G2SampleBuild>("Build Samples");
            window.minSize = new Vector2(355, 283);
            window.Show();
        }

        [MenuItem("SiNGRAY/Samples/Open All-in-One", false, 10)]
        public static void OpenAll() => Run(Combined, false);

        void OnGUI()
        {
            GUILayout.Space(10);
            EditorGUILayout.LabelField("G2   /   Android samples", EditorStyles.boldLabel);
            bool android = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
            bool available = !pending && CanRun;
            if (!android) EditorGUILayout.HelpBox("Select Android in File > Build Settings.", MessageType.Info);
            else if (PrefabStageUtility.GetCurrentPrefabStage() != null)
                EditorGUILayout.HelpBox("Exit Prefab Mode to open or build a sample.", MessageType.Info);
            else EditorGUILayout.LabelField("One scene per APK. Uses the project app ID and signing.", EditorStyles.miniLabel);
            GUILayout.Space(8);
            for (int i = 0; i < Scenes.Length; i++)
            {
                if (i == Combined) GUILayout.Space(6);
                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                using (new EditorGUI.DisabledScope(!available || !File.Exists(ScenePath(i))))
                {
                    EditorGUILayout.LabelField(Labels[i], i == Combined ? EditorStyles.boldLabel : EditorStyles.label,
                        GUILayout.MinWidth(105), GUILayout.Height(28));
                    if (GUILayout.Button("Open", GUILayout.Width(70), GUILayout.Height(28))) Schedule(i, index => Run(index, false));
                    if (GUILayout.Button("Build APK", GUILayout.Width(102), GUILayout.Height(28))) Schedule(i, index => Run(index, true));
                }
            }
        }

        static string ScenePath(int index) => "Assets/Scenes/" + Scenes[index] + ".unity";

        // A build can reset Unity's IMGUI layout stack. Finish the button event first.
        void Schedule(int index, Action<int> action)
        {
            if (pending || !CanRun) return;
            pending = true;
            EditorApplication.delayCall += () =>
            {
                try
                {
                    if (this && CanRun) action(index);
                }
                finally
                {
                    pending = false;
                    if (this) Repaint();
                }
            };
        }

        static void Run(int index, bool build)
        {
            try
            {
                if (build)
                {
                    string path = EditorUtility.SaveFilePanel("Build " + Labels[index], "", Scenes[index], "apk");
                    if (string.IsNullOrEmpty(path)) return;
                    if (BuildSample(index, path)) EditorUtility.RevealInFinder(path);
                }
                else OpenSample(index);
            }
            catch (ExitGUIException) { throw; }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorUtility.DisplayDialog("G2 Samples", error.Message, "Close");
            }
        }

        internal static bool OpenSample(int index)
        {
            string path = ScenePath(index);
            if (!File.Exists(path)) throw new FileNotFoundException("Import the MRTK 3 samples in SDK Installer.", path);
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                BuildPipeline.isBuildingPlayer || PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Return to Edit Mode, exit Prefab Mode and wait for compilation.");
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new InvalidOperationException("Select Android in File > Build Settings.");
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            if (Application.isBatchMode && SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Save the active scene first.");

            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            using (G2SetupWindow.TrackInstallerSetup())
            {
                var original = GraphicsSettings.defaultRenderPipeline;
                try
                {
                    if (!GraphicsSettings.currentRenderPipeline)
                        GraphicsSettings.defaultRenderPipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(Pipeline);
                    var review = G2XRDisplaySetup.ApplyAndroid(true);
                    Debug.Log(review.Report);
                }
                catch
                {
                    GraphicsSettings.defaultRenderPipeline = original;
                    throw;
                }
            }
            if (scene.isDirty && !Application.isBatchMode &&
                !EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[] { scene })) return false;
            return true;
        }

        internal static bool BuildSample(int index, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose an APK output file.", nameof(path));
            if (!OpenSample(index)) return false;
            if (SceneManager.GetActiveScene().isDirty)
                throw new InvalidOperationException("Save G2 scene setup before building.");
            bool bundle = EditorUserBuildSettings.buildAppBundle;
            bool export = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            bool expansion = PlayerSettings.Android.useAPKExpansionFiles;
            try
            {
                EditorUserBuildSettings.buildAppBundle = false;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                PlayerSettings.Android.useAPKExpansionFiles = false;
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                    scenes = new[] { ScenePath(index) },
                    target = BuildTarget.Android,
                    options = BuildOptions.CompressWithLz4,
                    locationPathName = path
                });
                if (report.summary.result == BuildResult.Cancelled) return false;
                if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors != 0 || !File.Exists(path))
                    throw new InvalidOperationException("APK build failed. Check the first Console error.");
                Debug.Log("[G2-Test] Built " + path);
                return true;
            }
            finally
            {
                PlayerSettings.Android.useAPKExpansionFiles = expansion;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = export;
                EditorUserBuildSettings.buildAppBundle = bundle;
            }
        }
    }
}
