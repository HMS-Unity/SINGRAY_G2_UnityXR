using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Editor;
using MixedReality.Toolkit.Input;
using MixedReality.Toolkit.Subsystems;
using Singray.Engine;
using Unity.XR.CoreUtils;
using UnityEditor;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;

namespace Singray.Mrtk3
{
    public static class G2Mrtk3Setup
    {
        private const string NativeResources = "Assets/XRFoundation/Core/Sdk/XR/Resources/";
        private const string ProfileFolder = "Assets/SiNGRAY/MRTK3/Settings/";
        private const string SettingsPath = "Assets/MRTK.Generated/MRTKSettings.asset";
        private const string DefaultProfilePath =
            "Packages/org.mixedrealitytoolkit.core/Configuration/Default Profiles/MRTKProfile.asset";

        private static readonly Dictionary<string, string> RequiredPackages = new Dictionary<string, string>
        {
            { "org.mixedrealitytoolkit.core", "3.0.0" },
            { "org.mixedrealitytoolkit.input", "3.0.0" },
            { "org.mixedrealitytoolkit.uxcore", "3.0.0" },
            { "org.mixedrealitytoolkit.spatialmanipulation", "3.0.0" },
            { "com.unity.xr.interaction.toolkit", "2.3.0" },
            { "com.unity.inputsystem", "1.6.1" }
        };

        [MenuItem("SiNGRAY/G2 MRTK3/Add Native Interaction Rig")]
        private static void AddIntegration()
        {
            Selection.activeGameObject = ConfigureActiveScene().gameObject;
        }

        [MenuItem("SiNGRAY/G2 MRTK3/Validate Active Scene")]
        public static void ValidateActiveScene()
        {
            VerifyPackages();
            Scene scene = SceneManager.GetActiveScene();
            if (Singray.NativeXR.Editor.G2XRDisplaySetup.UsesMrtkControllers(scene))
            {
                Singray.NativeXR.Editor.G2XRDisplaySetup.ValidateMrtkRig(scene);
                return;
            }
            var native = FindSingle<XvXRManager>(scene, true);
            var camera = VerifyNativeRig(native, scene);
            var origin = native.GetComponent<XROrigin>();
            var handRig = FindSingle<G2Mrtk3HandRig>(scene, true);
            var interactionManager = FindSingle<XRInteractionManager>(scene, true);
            FindSingle<XvXRInput>(scene, true);
            FindSingle<MRTKLifecycleManager>(scene, true);
            if (origin == null || origin.Camera != camera || handRig.InteractionManager != interactionManager)
                throw new InvalidOperationException("The native camera or XR Interaction Manager is unassigned.");

            if (handRig.PokeLayers.value == 0 || handRig.GrabLayers.value == 0 || handRig.FarLayers.value == 0)
                throw new InvalidOperationException("Assign nonempty interaction layers to Poke, Ray and Grab.");
            var settings = AssetDatabase.LoadAssetAtPath<MRTKSettings>(SettingsPath);
            foreach (var platform in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                var profile = settings != null ? settings.GetProfileForBuildTarget(platform) : null;
                if (profile == null || !profile.LoadedSubsystems.Contains(new SystemType(typeof(G2HandsSubsystem))) ||
                    !profile.LoadedSubsystems.Contains(new SystemType(typeof(MRTKHandsAggregatorSubsystem))) ||
                    !profile.TryGetConfigForSubsystem(new SystemType(typeof(MRTKHandsAggregatorSubsystem)), out var config) ||
                    config == null)
                    throw new InvalidOperationException($"The G2 hand profile is incomplete for {platform}.");
            }

            Debug.Log("[G2-MRTK3] Active scene validated. Native stereo rig, input, interaction manager and hand profiles are configured.");
        }

        public static G2Mrtk3HandRig ConfigureActiveScene()
        {
            VerifyPackages();
            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded)
                throw new InvalidOperationException("Open the intended G2 scene before adding the interaction rig.");

            if (Singray.NativeXR.Editor.G2XRDisplaySetup.UsesMrtkControllers(scene))
                throw new InvalidOperationException("Use SiNGRAY > Native XR > Enable XR Display with the existing MRTK XR Rig.");
            var native = FindSingle<XvXRManager>(scene);
            var input = FindSingle<XvXRInput>(scene);
            var manager = FindSingle<XRInteractionManager>(scene);
            var lifecycle = FindSingle<MRTKLifecycleManager>(scene);
            var handRig = FindSingle<G2Mrtk3HandRig>(scene);

            GameObject nativePrefab = native == null ? LoadNativePrefab("XvXRManager") : null;
            GameObject inputPrefab = input == null ? LoadNativePrefab("XvXRInput") : null;
            if (native != null)
                VerifyNativeRig(native, scene);
            else if (Components<Camera>(scene).Any(camera => camera.isActiveAndEnabled && camera.CompareTag("MainCamera")))
                throw new InvalidOperationException("An active MainCamera already exists. Choose the intended native G2 scene or start with an empty scene.");

            ConfigureProfiles();
            if (native == null)
                native = InstantiateNative(nativePrefab, scene).GetComponent<XvXRManager>();
            if (input == null)
                InstantiateNative(inputPrefab, scene);

            Camera nativeCamera = VerifyNativeRig(native, scene);
            var origin = native.GetComponent<XROrigin>();
            if (origin == null)
            {
                origin = Undo.AddComponent<XROrigin>(native.gameObject);
                origin.CameraFloorOffsetObject = native.gameObject;
                origin.CameraYOffset = 0f;
                origin.Camera = nativeCamera;
                EditorUtility.SetDirty(origin);
            }
            else if (origin.Camera != nativeCamera)
            {
                throw new InvalidOperationException("Set the existing XR Origin camera to the native XvXRCamera.");
            }

            if (handRig == null)
            {
                var root = new GameObject("G2 MRTK3 Interaction");
                SceneManager.MoveGameObjectToScene(root, scene);
                Undo.RegisterCreatedObjectUndo(root, "Add G2 MRTK3 Interaction");
                handRig = Undo.AddComponent<G2Mrtk3HandRig>(root);
            }

            if (manager == null)
                manager = Undo.AddComponent<XRInteractionManager>(handRig.gameObject);
            if (lifecycle == null)
                Undo.AddComponent<MRTKLifecycleManager>(handRig.gameObject);

            var serialized = new SerializedObject(handRig);
            var managerProperty = serialized.FindProperty("interactionManager");
            managerProperty.objectReferenceValue = manager;
            serialized.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            ValidateActiveScene();
            return handRig;
        }

        private static void VerifyPackages()
        {
            var packages = PackageInfo.GetAllRegisteredPackages();
            if (packages.Any(package => package.name.StartsWith("com.microsoft.mixedreality.toolkit.", StringComparison.Ordinal)))
                throw new InvalidOperationException("Use the separate MRTK3 integration project for this setup.");

            foreach (var required in RequiredPackages)
                if (!packages.Any(package => package.name == required.Key && package.version == required.Value))
                    throw new InvalidOperationException($"Required package {required.Key} {required.Value} is unresolved.");
        }

        private static Camera VerifyNativeRig(XvXRManager native, Scene scene)
        {
            var cameraTransform = native.transform.Find("Head/XvXRCamera");
            var camera = cameraTransform != null ? cameraTransform.GetComponent<Camera>() : null;
            if (camera == null || !camera.CompareTag("MainCamera") ||
                native.GetComponentInChildren<XvXRHeadTracking>(true) == null ||
                native.GetComponentsInChildren<XvXREye>(true).Length < 2)
                throw new InvalidOperationException("The native G2 head and left/right stereo hierarchy is incomplete.");

            if (Components<Camera>(scene).Any(other => other != camera && other.isActiveAndEnabled && other.CompareTag("MainCamera") && !other.transform.root.CompareTag("EditorOnly")))
                throw new InvalidOperationException("The native XvXRCamera must be the active scene's only MainCamera.");

            foreach (Transform entry in native.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(entry.gameObject) > 0)
                    throw new InvalidOperationException("A native rig component is missing on " + entry.name);

            return camera;
        }

        private static GameObject LoadNativePrefab(string name)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(NativeResources + name + ".prefab");
            if (prefab == null)
                throw new InvalidOperationException("The required native G2 prefab is missing: " + name);

            return prefab;
        }

        private static GameObject InstantiateNative(GameObject prefab, Scene scene)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(instance, "Add native G2 component");
            return instance;
        }

        private static IEnumerable<T> Components<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));

        private static T FindSingle<T>(Scene scene, bool required = false) where T : Component
        {
            // A sample can include a separate EditorOnly input simulator. Validate the player rig.
            var found = Components<T>(scene).Where(item => !required || !item.transform.root.CompareTag("EditorOnly")).Take(2).ToArray();
            if (found.Length > 1 || (required && found.Length == 0))
                throw new InvalidOperationException($"The active scene requires one {typeof(T).Name}.");

            return found.FirstOrDefault();
        }

        private static void ConfigureProfiles()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            Directory.CreateDirectory(ProfileFolder);
            var settings = AssetDatabase.LoadAssetAtPath<MRTKSettings>(SettingsPath);
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<MRTKSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }

            foreach (var platform in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
            {
                var profile = settings.GetProfileForBuildTarget(platform);
                var path = profile == null ? string.Empty : AssetDatabase.GetAssetPath(profile);
                if (!path.StartsWith(ProfileFolder, StringComparison.Ordinal))
                {
                    var source = profile != null ? profile : AssetDatabase.LoadAssetAtPath<MRTKProfile>(DefaultProfilePath);
                    if (source == null)
                        throw new InvalidOperationException("The default MRTK 3 profile is missing.");

                    profile = UnityEngine.Object.Instantiate(source);
                    var copyPath = AssetDatabase.GenerateUniqueAssetPath(ProfileFolder + $"G2 {platform} Profile.asset");
                    AssetDatabase.CreateAsset(profile, copyPath);
                }

                if (!profile.TryGetConfigForSubsystem(new SystemType(typeof(MRTKHandsAggregatorSubsystem)), out var config) ||
                    config == null)
                    throw new InvalidOperationException("Use a profile with the MRTK3 hands aggregator configuration assigned.");

                profile.LoadedSubsystems.RemoveAll(type =>
                    type.Type != null && (typeof(HandsSubsystem).IsAssignableFrom(type.Type) ||
                    typeof(HandsAggregatorSubsystem).IsAssignableFrom(type.Type)));
                profile.LoadedSubsystems.Add(new SystemType(typeof(G2HandsSubsystem)));
                profile.LoadedSubsystems.Add(new SystemType(typeof(MRTKHandsAggregatorSubsystem)));
                settings.SetProfileForBuildTarget(platform, profile);
                EditorUtility.SetDirty(profile);
            }

            EditorUtility.SetDirty(settings);
        }
    }
}

