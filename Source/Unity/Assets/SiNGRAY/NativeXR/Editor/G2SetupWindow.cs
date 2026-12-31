using System;
using System.Linq;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Editor;
using MixedReality.Toolkit.Input;
using MixedReality.Toolkit.Input.Simulation;
using Singray.Engine;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.Management;
using Object = UnityEngine.Object;

namespace Singray.NativeXR.Editor
{
    public static partial class G2XRDisplaySetup
    {
        const string SetupName = "Configure G2 Native XR for Android";

        internal static G2Review ApplyAndroid(bool optical) => ApplyToActiveScene(optical, default);

        internal static G2Review ApplyToActiveScene(bool optical, Scene newScene)
        {
            var pending = ReviewActiveScene(optical, newScene);
            if (pending.Errors.Count != 0) throw new InvalidOperationException(pending.Report);
            if (pending.Ready) return pending;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(SetupName);
            try
            {
                var scene = SceneManager.GetActiveScene();
                var origin = Single<XROrigin>(scene);
                if (!origin)
                {
                    var rig = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(RigPath), scene);
                    Undo.RegisterCreatedObjectUndo(rig, SetupName);
                    origin = rig.GetComponentInChildren<XROrigin>(true);
                    foreach (var b in rig.GetComponentsInChildren<Behaviour>(true))
                    {
                        if (!(b is SpeechInteractor) && !(b is UnboundedTrackingMode)) continue;
                        b.enabled = false;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(b);
                    }
                }
                foreach (var sim in All<InputSimulator>(scene).Where(s => s.enabled && !EditorOnly(s.transform)))
                {
                    Undo.RecordObject(sim.gameObject, SetupName);
                    sim.gameObject.tag = "EditorOnly";
                    PrefabUtility.RecordPrefabInstancePropertyModifications(sim.gameObject);
                }
                if (!All<EventSystem>(scene).Any(e => e.isActiveAndEnabled && !EditorOnly(e.transform)))
                {
                    var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(XRUIInputModule));
                    Undo.RegisterCreatedObjectUndo(eventSystem, SetupName);
                }
                CheckCamera(scene);
                if (!Single<G2MrtkRig>(scene))
                    ConnectMrtk(scene, origin, null, true);
                if (optical)
                {
                    var camera = origin.Camera;
                    if (camera.clearFlags != CameraClearFlags.SolidColor || camera.backgroundColor != Color.black)
                    {
                        Undo.RecordObject(camera, SetupName);
                        camera.clearFlags = CameraClearFlags.SolidColor;
                        camera.backgroundColor = Color.black;
                        if (PrefabUtility.IsPartOfPrefabInstance(camera)) PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
                    }
                    var binding = new SerializedObject(Single<G2MrtkRig>(scene));
                    binding.FindProperty("showHandsOnTransparentDisplay").boolValue = true;
                    binding.ApplyModifiedProperties();
                }
                ValidateMrtkRig(scene, false);
                ApplyProjectSettings();
                var after = ReviewActiveScene(optical, newScene);
                if (!after.Ready) throw new InvalidOperationException(after.Report);
                Undo.CollapseUndoOperations(group);
                return after;
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        static T CreateSettings<T>(string directory, string path) where T : ScriptableObject
        {
            if (!AssetDatabase.IsValidFolder("Assets/" + directory)) AssetDatabase.CreateFolder("Assets", directory);
            var instance = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(instance, path);
            return instance;
        }

        static void ApplyProjectSettings()
        {
            var xr = XRSettings(out var registered);
            if (!xr) xr = CreateSettings<XRGeneralSettingsPerBuildTarget>("XR", XRPath);
            if (!registered) EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, xr, true);
            if (!xr.HasManagerSettingsForBuildTarget(Android))
            {
                xr.CreateDefaultManagerSettingsForBuildTarget(Android);
                EditorUtility.SetDirty(xr);
            }
            var general = xr.SettingsForBuildTarget(Android);
            var manager = general.Manager;
            if (general.InitManagerOnStart || manager.automaticLoading || manager.automaticRunning || manager.activeLoaders.Count == 0)
            {
                Undo.RecordObjects(new Object[]{general, manager}, SetupName);
                if (manager.activeLoaders.Count == 0 && !manager.TryAddLoader(AssetDatabase.LoadAssetAtPath<G2NativeXRLoader>(LoaderPath)))
                    throw new InvalidOperationException("Could not register the G2 Android loader.");
                general.InitManagerOnStart = false;
                manager.automaticLoading = manager.automaticRunning = false;
                EditorUtility.SetDirty(general);
                EditorUtility.SetDirty(manager);
                AssetDatabase.SaveAssetIfDirty(general);
                AssetDatabase.SaveAssetIfDirty(manager);
            }
            AssetDatabase.SaveAssetIfDirty(xr);

            var settings = AssetDatabase.LoadAssetAtPath<MRTKSettings>(SettingsPath);
            if (!settings) settings = CreateSettings<MRTKSettings>("MRTK.Generated", SettingsPath);
            bool assignAndroid = !SupportsG2(settings.GetProfileForBuildTarget(Android));
            bool assignEditor = !settings.GetProfileForBuildTarget(BuildTargetGroup.Standalone);
            if (assignAndroid || assignEditor)
            {
                Undo.RecordObject(settings, SetupName);
                if (assignAndroid)
                    settings.SetProfileForBuildTarget(Android, AssetDatabase.LoadAssetAtPath<MRTKProfile>(ProfilePath));
                if (assignEditor)
                    settings.SetProfileForBuildTarget(BuildTargetGroup.Standalone, AssetDatabase.LoadAssetAtPath<MRTKProfile>(DefaultProfile));
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssetIfDirty(settings);
            }
            if (PlayerSettings.GetScriptingBackend(Android) != ScriptingImplementation.IL2CPP)
                PlayerSettings.SetScriptingBackend(Android, ScriptingImplementation.IL2CPP);
            if (PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64)
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            if ((int)PlayerSettings.Android.minSdkVersion < 28) PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel28;
            if (PlayerSettings.GetUseDefaultGraphicsAPIs(Target)) PlayerSettings.SetUseDefaultGraphicsAPIs(Target, false);
            if (!PlayerSettings.GetGraphicsAPIs(Target).SequenceEqual(new[]{GraphicsDeviceType.OpenGLES3}))
                PlayerSettings.SetGraphicsAPIs(Target, new[]{GraphicsDeviceType.OpenGLES3});
            if (!PlayerSettings.GetMobileMTRendering(UnityEditor.Build.NamedBuildTarget.Android))
                PlayerSettings.SetMobileMTRendering(UnityEditor.Build.NamedBuildTarget.Android, true);
        }
    }

    internal sealed class G2SetupWindow : EditorWindow
    {
        G2Review review;
        Vector2 scroll;
        bool optical = true;
        string failure;

        [MenuItem("SiNGRAY/Project Setup", false, 1)]
        static void Open()
        {
            var window = GetWindow<G2SetupWindow>("G2 Project Setup");
            window.minSize = new Vector2(440, 390);
            window.Refresh();
        }

        [MenuItem("SiNGRAY/Project Validation", false, 2)]
        static void Validate()
        {
            var result = InspectConfiguration(true);
            Debug.Log(result.Report);
            Open();
        }

        [MenuItem("SiNGRAY/Diagnostics/Log G2 Configuration", false, 21)]
        static void Diagnostics()
        {
            var result = G2XRDisplaySetup.Review(false);
            var xr = EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settings)
                ? settings.ManagerSettingsForBuildTarget(BuildTargetGroup.Android) : null;
            string loaders = xr ? string.Join(", ", xr.activeLoaders.Select(l => l ? l.GetType().Name : "Missing")) : "None";
            var apis = string.Join(", ", PlayerSettings.GetGraphicsAPIs(BuildTarget.Android));
            var scene = SceneManager.GetActiveScene();
            Debug.Log($"{result.Report}\nUnity {Application.unityVersion} | {scene.path}\nAndroid {PlayerSettings.Android.targetArchitectures} | {apis} | {loaders}\n" +
                "For a diagnostic player build, add G2_DISPLAY_TRACE to BuildPlayerOptions.extraScriptingDefines. Filter logcat by [G2-STEREO].");
        }

        [MenuItem("SiNGRAY/Samples/Open G2 Hand", false, 20)]
        static void OpenHand()
        {
            const string path = "Assets/Scenes/G2HandInteractionExamples.unity";
            if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(path))
            {
                Debug.LogWarning("Import the optional G2 Hand sample to open it.");
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(path);
            var settings = AssetDatabase.LoadAssetAtPath<MRTKSettings>(G2XRDisplaySetup.SettingsPath);
            if (!settings || !settings.GetProfileForBuildTarget(BuildTargetGroup.Standalone))
            {
                Debug.LogWarning("Complete step 3 in SiNGRAY > SDK Installer to enable the Hand demo. Keep Android as the build target.");
                Open();
            }
        }

        void OnEnable()
        {
            EditorSceneManager.activeSceneChangedInEditMode += SceneChanged;
            Undo.undoRedoPerformed += Invalidate;
        }
        void OnDisable()
        {
            EditorSceneManager.activeSceneChangedInEditMode -= SceneChanged;
            Undo.undoRedoPerformed -= Invalidate;
        }
        void Invalidate() { review = null; Repaint(); }
        void SceneChanged(Scene before, Scene after) => review = null;
        void OnFocus() => review = null;
        static G2Review InspectConfiguration(bool useOptical)
        {
            var result = G2XRDisplaySetup.Review(useOptical);
            if (EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.sceneCount != 1) return result;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return result;
            if (scene.isDirty) result.Notes.Add("Save the active scene before building.");
            var first = EditorBuildSettings.scenes.FirstOrDefault(s => s.enabled);
            if (first != null && first.path != scene.path)
                result.Notes.Add("The first enabled scene for a normal Android build is " + first.path + ".");
            try
            {
                var state = G2SettingsProvider.Read(scene);
                if (state.manager)
                {
                    string problem = state.Validate(state.current);
                    if (problem != null) result.Errors.Add("Review G2 Settings. " + problem);
                    if (state.Stream && state.current.rtsp && !state.Panel && state.current.automatic)
                        result.Notes.Add("RTSP will start automatically. Use a trusted network.");
                }
            }
            catch (InvalidOperationException e)
            {
                if (!result.Errors.Contains(e.Message)) result.Errors.Add(e.Message);
            }
            return result;
        }

        void Refresh() { failure = null; review = InspectConfiguration(optical); Repaint(); }

        internal static IDisposable TrackInstallerSetup()
        {
            // Project setup also works after removing the optional installer package.
            var installer = Type.GetType("Singray.Install.G2Installer, SiNGRAY.G2.Installer.Editor");
            var capture = installer?.GetMethod("TrackSetup", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            return capture?.Invoke(null, null) as IDisposable;
        }

        void OnGUI()
        {
            if (review == null) Refresh();
            GUILayout.Space(10);
            GUILayout.Label("G2 Native XR    /    MRTK 3", EditorStyles.boldLabel);
            GUILayout.Label(SceneManager.GetActiveScene().path, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField($"{review.Errors.Count} blockers    /    {review.Changes.Count} proposed changes    /    {review.Notes.Count} notes",
                EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Keep Android selected for Play Mode. Review changes before configuring.", EditorStyles.wordWrappedLabel);
            EditorGUI.BeginChangeCheck();
            optical = EditorGUILayout.ToggleLeft("Solid black XR camera and visible MRTK hand meshes", optical);
            if (EditorGUI.EndChangeCheck()) Refresh();
            if (!string.IsNullOrEmpty(failure)) EditorGUILayout.HelpBox(failure, MessageType.Error);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (review.Ready) EditorGUILayout.HelpBox("Configuration checks passed. Device validation is separate.", MessageType.Info);
            foreach (var s in review.Errors) EditorGUILayout.HelpBox(s, MessageType.Error);
            foreach (var s in review.Changes) EditorGUILayout.HelpBox(s, MessageType.Info);
            foreach (var s in review.Notes) EditorGUILayout.HelpBox(s, MessageType.Warning);
            try
            {
                if (G2ManagerSetup.DrawExistingInput(SceneManager.GetActiveScene(), true)) Refresh();
            }
            catch (ExitGUIException) { throw; }
            catch (Exception e) { Refresh(); failure = e.Message; }
            EditorGUILayout.EndScrollView();
            if (review == null) Refresh();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Check again")) Refresh();
                if (GUILayout.Button("Copy report")) EditorGUIUtility.systemCopyBuffer = review.Report;
                if (GUILayout.Button("G2 Settings")) G2StandardSceneWindow.ShowWindow();
                if (GUILayout.Button("Build Settings")) EditorWindow.GetWindow<BuildPlayerWindow>();
            }
            using (new EditorGUI.DisabledScope(review.Errors.Count > 0 || review.Ready))
            {
                if (GUILayout.Button("Configure G2 Native XR + MRTK 3", GUILayout.Height(32)))
                {
                    var previous = review.Report;
                    Refresh();
                    if (previous != review.Report) { failure = "Settings changed. Review the updated list first."; return; }
                    try
                    {
                        using (TrackInstallerSetup())
                            G2XRDisplaySetup.ApplyAndroid(optical);
                        Refresh();
                        Debug.Log(review.Report);
                    }
                    catch (Exception e) { Refresh(); failure = e.Message; Debug.LogException(e); }
                }
            }
        }
    }
}
