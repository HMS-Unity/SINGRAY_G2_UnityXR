using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Singray.NativeXR.Editor
{
    public static class G2XRHandsSetup
    {
        [MenuItem("SiNGRAY/Native XR/Add XR Hands Provider", false, 101)]
        public static void AddProvider()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before configuring G2 XR Hands.");
            var scene = SceneManager.GetActiveScene();
            var roots = scene.GetRootGameObjects();
            var sources = roots.SelectMany(r => r.GetComponentsInChildren<XvXRInput>(true)).ToArray();
            var providers = roots.SelectMany(r => r.GetComponentsInChildren<G2XRHands>(true)).ToArray();
            if (sources.Length != 1 || providers.Length > 1)
                throw new InvalidOperationException("Use one native XvXRInput and at most one G2 XR Hands provider.");
            if (providers.Length == 0)
            {
                Undo.AddComponent<G2XRHands>(sources[0].gameObject);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            Debug.Log("[G2-XR-HANDS] G2 provider configured. Save the active scene to keep this change.");
        }
    }

    // The XR Hands tarball also contains an optional OpenXR native backend. No changes to package files.
    internal sealed class G2HandsNativeBuild : IPreprocessBuildWithReport
    {
        public int callbackOrder => 10;
        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform != BuildTarget.Android ||
                UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages().Any(p => p.name == "com.unity.xr.openxr"))
                return;

            foreach (var importer in PluginImporter.GetAllImporters())
            {
                var path = importer.assetPath;
                if (path.StartsWith("Packages/com.unity.xr.hands/Runtime/android/", StringComparison.OrdinalIgnoreCase)
                    && path.EndsWith("/libUnityOpenXRHands.so", StringComparison.OrdinalIgnoreCase))
                    importer.SetIncludeInBuildDelegate(_ => false);
            }
        }
    }
}
