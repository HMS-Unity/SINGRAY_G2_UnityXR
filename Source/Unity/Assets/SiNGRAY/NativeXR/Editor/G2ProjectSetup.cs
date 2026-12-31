using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Editor;
using MixedReality.Toolkit.Input;
using MixedReality.Toolkit.Input.Simulation;
using MixedReality.Toolkit.Subsystems;
using Singray.Engine;
using Singray.Mrtk3;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.Management;
using Package = UnityEditor.PackageManager.PackageInfo;
using Object = UnityEngine.Object;

namespace Singray.NativeXR.Editor
{
    internal sealed class G2Review
    {
        internal readonly List<string> Errors = new List<string>();
        internal readonly List<string> Changes = new List<string>();
        internal readonly List<string> Notes = new List<string>();
        internal bool Ready => Errors.Count == 0 && Changes.Count == 0;
        internal string Report => string.Join("\n", new[] {
            "G2 Native XR   /   " + SceneManager.GetActiveScene().name,
            $"{Errors.Count} blockers   |   {Changes.Count} changes   |   {Notes.Count} notes"
        }.Concat(Errors.Select(x => "STOP   " + x)).Concat(Changes.Select(x => "APPLY   " + x))
            .Concat(Notes.Select(x => "NOTE   " + x)));
    }

    public static partial class G2XRDisplaySetup
    {
        internal const string RigPath = "Packages/org.mixedrealitytoolkit.input/Assets/Prefabs/MRTK XR Rig.prefab";
        internal const string SettingsPath = "Assets/MRTK.Generated/MRTKSettings.asset";
        internal const string ProfilePath = "Assets/SiNGRAY/MRTK3/Settings/G2MrtkProfile.asset";
        internal const string DefaultProfile = "Packages/org.mixedrealitytoolkit.core/Configuration/Default Profiles/MRTKProfile.asset";
        internal const string XRPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        internal const string LoaderPath = "Assets/SiNGRAY/NativeXR/Integration/G2NativeXRLoader.asset";
        const BuildTargetGroup Android = BuildTargetGroup.Android;
        const BuildTarget Target = BuildTarget.Android;

        static bool SupportsG2(MRTKProfile profile)
        {
            var aggregator = new SystemType(typeof(MRTKHandsAggregatorSubsystem));
            return profile && profile.LoadedSubsystems.Contains(new SystemType(typeof(G2HandsSubsystem))) &&
                profile.LoadedSubsystems.Contains(aggregator) &&
                profile.TryGetConfigForSubsystem(aggregator, out var config) && config != null &&
                !profile.LoadedSubsystems.Any(s => s.Type != null && typeof(HandsSubsystem).IsAssignableFrom(s.Type) &&
                    s.Type != typeof(G2HandsSubsystem));
        }

        static bool SupportsEditorHands(MRTKProfile profile)
        {
            var synthetic = new SystemType(typeof(SyntheticHandsSubsystem));
            var aggregator = new SystemType(typeof(MRTKHandsAggregatorSubsystem));
            return profile && profile.LoadedSubsystems.Contains(synthetic) && profile.LoadedSubsystems.Contains(aggregator) &&
                profile.TryGetConfigForSubsystem(synthetic, out var handsConfig) && handsConfig is SyntheticHandsConfig &&
                profile.TryGetConfigForSubsystem(aggregator, out var aggregatorConfig) && aggregatorConfig is MRTKHandsAggregatorConfig;
        }

        static XRGeneralSettingsPerBuildTarget XRSettings(out bool registered)
        {
            registered = EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget xr) && xr;
            return registered ? xr : AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XRPath);
        }

        internal static G2Review Review(bool optical = true) => ReviewActiveScene(optical, default);

        private static G2Review ReviewActiveScene(bool optical, Scene newScene)
        {
            var r = new G2Review();
            var active = SceneManager.GetActiveScene();
            // The standard-scene creator keeps the previous scene open until the new one is saved.
            bool validScene = newScene.IsValid()
                ? SceneManager.sceneCount == 2 && newScene == active && string.IsNullOrEmpty(active.path)
                : SceneManager.sceneCount == 1;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
                PrefabStageUtility.GetCurrentPrefabStage() != null || !validScene || !active.isLoaded)
            {
                r.Errors.Add("Open one scene in Edit Mode outside Prefab Mode and wait for compilation.");
                return r;
            }
            try { ReviewProject(r); }
            catch (Exception e) { r.Errors.Add("Project settings: " + e.Message); }
            try { ReviewScene(r, active, optical); }
            catch (Exception e) { r.Errors.Add(e.Message); }
            return r;
        }

        static void ReviewProject(G2Review r)
        {
            if (EditorUserBuildSettings.activeBuildTarget != Target || !BuildPipeline.IsBuildTargetSupported(Android, Target))
                r.Errors.Add("Install Android Build Support and switch the active build target to Android.");
            G2AndroidReview.Inspect(r);
            var packages = Package.GetAllRegisteredPackages().ToDictionary(p => p.name, p => p.version);
            foreach (var item in new[] { "org.mixedrealitytoolkit.core@3.0.0", "org.mixedrealitytoolkit.input@3.0.0",
                "org.mixedrealitytoolkit.uxcore@3.0.0", "org.mixedrealitytoolkit.spatialmanipulation@3.0.0",
                "com.unity.xr.interaction.toolkit@2.3.0", "com.unity.inputsystem@1.6.1",
                "com.unity.xr.hands@1.4.0", "com.unity.render-pipelines.universal@14.0.12" })
            {
                var parts = item.Split('@');
                if (!packages.TryGetValue(parts[0], out var version)) r.Errors.Add("Missing package " + item);
                else if (version != parts[1]) r.Notes.Add("Tested with " + item + ". Installed " + version + ".");
            }
            if (packages.Keys.Any(n => n.StartsWith("com.microsoft.mixedreality.toolkit.")))
                r.Errors.Add("Use a separate MRTK 3 project. MRTK 2 packages are present.");
            if (packages.ContainsKey("com.unity.xr.openxr"))
                r.Notes.Add("OpenXR is installed. Check the final APK for loader libraries. No package will be removed.");
#if !ENABLE_INPUT_SYSTEM
            r.Errors.Add("Enable the Input System in Player Settings and restart Unity.");
#endif
            foreach (string path in new[] { ResourcesPath + "XvXRManager.prefab", ResourcesPath + "XvXRInput.prefab",
                "Assets/Plugins/Android/AndroidManifest.xml", "Assets/Plugins/Android/XvApp.java",
                "Assets/Plugins/Android/mainTemplate.gradle" })
                if (!File.Exists(path)) r.Errors.Add("Restore the integration asset " + path);
            foreach (string path in new[] { "Assets/XRFoundation/Core/Sdk/XR/Plugins/Android/xvxrlib-release.aar",
                "Assets/XRFoundation/Core/Sdk/Xslam/Plugins/Android/xvsdk-release.aar" })
                CheckPlugin(r, path, false);
            foreach (string kind in new[] { "Input", "Display" })
            {
                var folder = "Assets/G2NativeXR" + kind + "/";
                CheckPlugin(r, folder + "Android/libG2NativeXR" + kind + ".so", true);
                var path = folder + "UnitySubsystemsManifest.json";
                if (!File.Exists(path) || !File.ReadAllText(path).Contains("\"Singray-G2-" + kind + "\""))
                    r.Errors.Add("Check the XR subsystem descriptor in " + path);
            }
            if (!AssetDatabase.LoadAssetAtPath<G2NativeXRLoader>(LoaderPath)) r.Errors.Add("Restore " + LoaderPath);
            var xr = XRSettings(out var registered);
            var general = xr ? xr.SettingsForBuildTarget(Android) : null;
            var manager = general ? general.Manager : null;
            if (!registered && !xr && File.Exists(XRPath)) r.Errors.Add("Invalid asset at " + XRPath);
            if (manager && (manager.activeLoaders.Count > 1 || manager.activeLoaders.Any(x => !(x is G2NativeXRLoader))))
                r.Errors.Add("Disable competing Android loaders in XR Plug-in Management first. Desktop loaders will be preserved.");
            else if (!registered || !general || !manager || general.InitManagerOnStart || manager.automaticLoading ||
                     manager.automaticRunning || manager.activeLoaders.Count != 1)
                r.Changes.Add("Register the manually started G2 loader for Android only.");
            var settings = AssetDatabase.LoadAssetAtPath<MRTKSettings>(SettingsPath);
            var profile = settings ? settings.GetProfileForBuildTarget(Android) : null;
            if (!settings && File.Exists(SettingsPath)) r.Errors.Add("Invalid asset at " + SettingsPath);
            if (!SupportsG2(AssetDatabase.LoadAssetAtPath<MRTKProfile>(ProfilePath))) r.Errors.Add("Restore the G2 hand profile and aggregator configuration.");
            if (!SupportsG2(profile))
            {
                if (profile && AssetDatabase.GetAssetPath(profile) != DefaultProfile)
                    r.Errors.Add("Custom Android MRTK profile. Assign G2MrtkProfile or enable only G2 hands plus the hands aggregator in your profile.");
                else r.Changes.Add("Assign the G2 hand profile to Android.");
            }
            // MRTK 3 reads the Standalone profile before scene Awake in Play Mode, even when targeting Android.
            var editorProfile = settings ? settings.GetProfileForBuildTarget(BuildTargetGroup.Standalone) : null;
            if (!editorProfile)
            {
                if (SupportsEditorHands(AssetDatabase.LoadAssetAtPath<MRTKProfile>(DefaultProfile)))
                    r.Changes.Add("Use the default MRTK profile for Editor hand simulation. Keep Android as the build target.");
                else
                    r.Errors.Add("Restore the default MRTK 3 profile and input package for Editor hand simulation.");
            }
            else if (!SupportsEditorHands(editorProfile))
                r.Notes.Add("The existing Standalone profile will be preserved. Check Synthetic Hands and Hands Aggregator in that profile for Editor simulation.");
            if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp))
                r.Errors.Add("Use URP 14 in Graphics and the Android quality level.");
            else if (urp.supportsHDR || urp.msaaSampleCount != 1 || !Mathf.Approximately(urp.renderScale, 1))
                r.Notes.Add("Check all Android URP quality levels. Validated baseline is HDR off, MSAA off and render scale 1.");
            if (PlayerSettings.colorSpace != ColorSpace.Linear) r.Notes.Add("The G2 sample uses Linear color space.");
            if (PlayerSettings.Android.targetArchitectures != AndroidArchitecture.ARM64) r.Changes.Add("Target Android ARM64 only.");
            if (PlayerSettings.GetScriptingBackend(Android) != ScriptingImplementation.IL2CPP) r.Changes.Add("Use Android IL2CPP.");
            if ((int)PlayerSettings.Android.minSdkVersion < 28) r.Changes.Add("Raise the Android minimum API to 28.");
            if (PlayerSettings.GetUseDefaultGraphicsAPIs(Target) ||
                !PlayerSettings.GetGraphicsAPIs(Target).SequenceEqual(new[]{GraphicsDeviceType.OpenGLES3}))
                r.Changes.Add("Use OpenGLES3 only on Android.");
            if (!PlayerSettings.GetMobileMTRendering(UnityEditor.Build.NamedBuildTarget.Android))
                r.Changes.Add("Enable Android multithreaded rendering.");
        }

        static void CheckPlugin(G2Review r, string path, bool arm)
        {
            var plugin = AssetImporter.GetAtPath(path) as PluginImporter;
            if (!plugin || !plugin.GetCompatibleWithPlatform(Target) ||
                (arm && plugin.GetPlatformData(Target, "CPU") != "ARM64"))
                r.Errors.Add("Restore the Android plugin and check platform import settings: " + path);
        }

        static void ReviewScene(G2Review r, Scene scene, bool optical)
        {
            if (scene.path.StartsWith("Assets/MRTKOfficial/") || scene.path.StartsWith("Packages/"))
                r.Errors.Add("Save a copy of this upstream sample under Assets before setup.");
            if (!EditorBuildSettings.scenes.Any(s => s.enabled && s.path == scene.path))
                r.Notes.Add("This scene is not enabled in Build Settings. Save it and add it when ready.");
            if (All<Transform>(scene).Any(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0))
                r.Errors.Add("Resolve missing scripts before setup.");
            var origin = Single<XROrigin>(scene);
            var binding = Single<G2MrtkRig>(scene);
            G2ManagerSetup.Review(r, scene, binding != null);
            if (!binding && (All<XvXRManager>(scene).Any() || All<G2XRDisplayHost>(scene).Any() ||
                All<G2MrtkInputBridge>(scene).Any() || All<G2XRDeviceHost>(scene).Any() || All<G2XRHands>(scene).Any() ||
                All<XvXRInput>(scene).Any() || All<XvXRStereoController>(scene).Any() || All<G2Mrtk3HandRig>(scene).Any()))
                r.Errors.Add("An incomplete or legacy provider already exists. Resolve it before connecting the official MRTK XR Rig.");
            if (!origin)
            {
                if (binding || All<Camera>(scene).Any(c => c.isActiveAndEnabled && !c.targetTexture) ||
                    All<ArticulatedHandController>(scene).Any())
                    r.Errors.Add("Resolve the existing camera or incomplete rig first. Setup never deletes a camera.");
                else if (!AssetDatabase.LoadAssetAtPath<GameObject>(RigPath)) r.Errors.Add("Missing official MRTK XR Rig prefab.");
                else r.Changes.Add("Add one official MRTK XR Rig.");
            }
            else
            {
                CheckCamera(scene);
                if (binding) ValidateMrtkRig(scene, false);
                else CheckControllers(scene, origin, false);
                if (optical && (origin.Camera.clearFlags != CameraClearFlags.SolidColor || origin.Camera.backgroundColor != Color.black))
                    r.Changes.Add("Set the XR camera to solid black. Keep the scene skybox asset.");
                if (optical && binding && !new SerializedObject(binding).FindProperty("showHandsOnTransparentDisplay").boolValue)
                    r.Changes.Add("Show the MRTK hand meshes on transparent displays.");
                if (All<MRTKRayInteractor>(scene).Count(x => x.enabled && x.enableUIInteraction) != 2 ||
                    All<PokeInteractor>(scene).Length != 2 || All<GrabInteractor>(scene).Length != 2)
                    r.Notes.Add("Check ray UI interaction, poke and grab on both controllers.");
            }
            if (!binding) r.Changes.Add("Attach G2 SLAM, XR Input, XR Hands and stereo display to the official rig.");
            var events = All<EventSystem>(scene).Where(e => e.isActiveAndEnabled && !EditorOnly(e.transform)).ToArray();
            if (events.Length == 0) r.Changes.Add("Add an EventSystem with the XR UI Input Module.");
            else if (events.Length != 1 || !events[0].TryGetComponent<XRUIInputModule>(out var module) || !module.enabled ||
                     events[0].GetComponents<BaseInputModule>().Count(m => m.enabled) != 1)
                r.Errors.Add("Keep one active EventSystem with only the XR UI Input Module enabled.");
            foreach (var sim in All<InputSimulator>(scene).Where(s => s.enabled && !EditorOnly(s.transform)))
            {
                if (sim.transform.parent || !PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(sim).EndsWith("/MRTKInputSimulator.prefab") ||
                    PrefabUtility.GetAddedGameObjects(sim.gameObject).Count != 0)
                    r.Errors.Add("Move the simulator to its own EditorOnly root first.");
                else r.Changes.Add("Exclude the standalone MRTK simulator prefab from the Android player.");
            }
            if (All<MonoBehaviour>(scene).Any(b => b && b.GetType().FullName == "MixedReality.Toolkit.Examples.Demos.SystemKeyboardExample"))
                r.Notes.Add("SystemKeyboardExample can trigger the G2 IME receiver crash. Use the NonNativeKeyboard sample.");
        }
    }
}
