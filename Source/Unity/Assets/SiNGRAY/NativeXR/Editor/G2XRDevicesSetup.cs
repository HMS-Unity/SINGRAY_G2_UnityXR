using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace Singray.NativeXR.Editor
{
    public static class G2XRDevicesSetup
    {
        private const string LoaderPath = "Assets/SiNGRAY/NativeXR/Integration/G2NativeXRLoader.asset";
        private static readonly BuildTargetGroup[] Targets = { BuildTargetGroup.Standalone, BuildTargetGroup.Android };

        [MenuItem("SiNGRAY/Native XR/Enable Unity XR Devices", false, 102)]
        public static void Configure()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before configuring devices.");
            var scene = SceneManager.GetActiveScene();
            var bridges = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<G2MrtkInputBridge>(true)).ToArray();
            if (bridges.Length != 1 || !bridges[0].IsConfigured)
                throw new InvalidOperationException("Add one G2 Input System bridge to the native rig first.");
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget settings))
                throw new InvalidOperationException("Create XR Plug-in Management settings in Project Settings first.");
            var loader = AssetDatabase.LoadAssetAtPath<G2NativeXRLoader>(LoaderPath);
            foreach (var target in Targets)
            {
                var general = settings.SettingsForBuildTarget(target);
                var current = general?.Manager;
                if (general != null && (general.InitManagerOnStart || (current != null &&
                    (current.automaticLoading || current.automaticRunning || current.activeLoaders.Any(l => l != loader)))))
                    throw new InvalidOperationException("Existing XR configuration on " + target +
                        ". Disable automatic initialization and remove other loaders explicitly before setup.");
            }
            if (loader == null)
            {
                loader = ScriptableObject.CreateInstance<G2NativeXRLoader>();
                AssetDatabase.CreateAsset(loader, LoaderPath);
            }
            foreach (var target in Targets)
            {
                if (!settings.HasManagerSettingsForBuildTarget(target))
                    settings.CreateDefaultManagerSettingsForBuildTarget(target);
                var general = settings.SettingsForBuildTarget(target);
                var manager = general.Manager;
                general.InitManagerOnStart = false;
                manager.automaticLoading = manager.automaticRunning = false;
                if (manager.activeLoaders.Count == 0 && !manager.TryAddLoader(loader))
                    throw new InvalidOperationException("Could not register G2 loader for " + target);
                EditorUtility.SetDirty(general);
                EditorUtility.SetDirty(manager);
            }
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            if (!bridges[0].TryGetComponent<G2XRDeviceHost>(out _))
            {
                Undo.AddComponent<G2XRDeviceHost>(bridges[0].gameObject);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            Debug.Log("[G2-XR-DEVICES] Configured manual G2 XR input for Editor and Android. Save the scene to keep the host.");
        }
    }
}
