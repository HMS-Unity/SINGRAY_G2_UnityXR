using System;
using System.Linq;
using Singray.Engine;
using Singray.Mrtk3;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Singray.NativeXR.Editor
{
    public static class G2InputSetup
    {
        [MenuItem("SiNGRAY/Native XR/Add Input System Bridge", false, 100)]
        public static void AddBridge()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before configuring G2 input.");
            G2Mrtk3Setup.ValidateActiveScene();
            Scene scene = SceneManager.GetActiveScene();
            if (G2XRDisplaySetup.UsesMrtkControllers(scene))
            {
                Debug.Log("[G2-NATIVE-XR] The official MRTK rig already has its G2 input bridge.");
                return;
            }
            var roots = scene.GetRootGameObjects();
            var rig = roots.SelectMany(r => r.GetComponentsInChildren<G2Mrtk3HandRig>(true)).Single();
            var manager = roots.SelectMany(r => r.GetComponentsInChildren<XvXRManager>(true)).Single();
            var origin = manager.GetComponent<XROrigin>();
            var eyes = manager.GetComponentsInChildren<XvXREye>(true);
            var left = eyes.Single(e => e.eye == XvXRManager.Eye.Left).GetComponent<Camera>();
            var right = eyes.Single(e => e.eye == XvXRManager.Eye.Right).GetComponent<Camera>();
            if (origin.CameraFloorOffsetObject == null || left == null || right == null || left == right)
                throw new InvalidOperationException("An XR Origin tracking space and two G2 eye cameras are required.");
            var existing = roots.SelectMany(r => r.GetComponentsInChildren<G2MrtkInputBridge>(true)).SingleOrDefault();
            var bridge = existing != null ? existing : Undo.AddComponent<G2MrtkInputBridge>(rig.gameObject);
            Undo.RecordObject(bridge, "Configure G2 Input System bridge");
            bridge.Configure(rig, origin, manager, left, right);
            PrefabUtility.RecordPrefabInstancePropertyModifications(bridge);
            EditorUtility.SetDirty(bridge);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[G2-NATIVE-XR] Configured one input bridge on the existing G2 rig.", bridge);
        }
    }
}
