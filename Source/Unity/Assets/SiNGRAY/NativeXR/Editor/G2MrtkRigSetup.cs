using System;
using System.Linq;
using MixedReality.Toolkit.Input;
using MixedReality.Toolkit.Input.Simulation;
using MixedReality.Toolkit.Subsystems;
using Singray.Engine;
using Singray.Mrtk3;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;

namespace Singray.NativeXR.Editor
{
    public static partial class G2XRDisplaySetup
    {
        internal static bool UsesMrtkControllers(Scene scene) =>
            All<ArticulatedHandController>(scene).Length != 0 || All<G2MrtkRig>(scene).Length != 0;

        private static bool EditorOnly(Transform node)
        {
            for (; node; node = node.parent)
                if (node.CompareTag("EditorOnly")) return true;
            return false;
        }

        private static void CheckControllers(Scene scene, XROrigin origin, bool checkSimulator = true)
        {
            var hands = All<ArticulatedHandController>(scene);
            if (!origin || !origin.isActiveAndEnabled || !origin.Camera || !origin.CameraFloorOffsetObject ||
                !origin.Camera.isActiveAndEnabled || !origin.Camera.CompareTag("MainCamera") ||
                !origin.Camera.transform.IsChildOf(origin.CameraFloorOffsetObject.transform) ||
                (origin.CameraFloorOffsetObject.transform.lossyScale - Vector3.one).sqrMagnitude > 1e-6f ||
                EditorOnly(origin.transform) || EditorOnly(origin.Camera.transform) ||
                hands.Length != 2 || hands.Count(h => h.HandNode == XRNode.LeftHand) != 1 ||
                hands.Count(h => h.HandNode == XRNode.RightHand) != 1 ||
                hands.Any(h => !h.enabled || !h.transform.IsChildOf(origin.transform) || EditorOnly(h.transform)) ||
                All<G2Mrtk3HandRig>(scene).Any() || All<G2HandController>(scene).Any())
                throw new InvalidOperationException("Expected one MRTK XR Rig with left and right articulated hands and no second G2 hand rig.");
            if (checkSimulator && All<InputSimulator>(scene).Any(s => s.enabled && !EditorOnly(s.transform)))
                throw new InvalidOperationException("Keep the MRTK Input Simulator on a separate EditorOnly object.");
            var manager = Single<XRInteractionManager>(scene);
            var lifecycle = Single<MRTKLifecycleManager>(scene);
            if ((manager && (!manager.isActiveAndEnabled || EditorOnly(manager.transform))) ||
                (lifecycle && (!lifecycle.isActiveAndEnabled || EditorOnly(lifecycle.transform))))
                throw new InvalidOperationException("The interaction and lifecycle managers must be enabled in the player.");
        }

        // An existing official rig is its own interaction stack. Only attach a data provider.
        private static void ConnectMrtk(Scene scene, XROrigin origin, XvXRManager native, bool sceneOnly = false)
        {
            CheckControllers(scene, origin);
            if (!sceneOnly) CheckProfiles();
            if (native || Single<G2MrtkRig>(scene))
            {
                ValidateMrtkRig(scene, !sceneOnly);
                if (!sceneOnly) G2XRDevicesSetup.Configure();
                return;
            }
            if (Single<XvXRInput>(scene) || Single<G2XRHands>(scene) || Single<G2XRDisplayHost>(scene) ||
                Single<G2XRDeviceHost>(scene) || Single<G2MrtkInputBridge>(scene) || Single<XvXRStereoController>(scene))
                throw new InvalidOperationException("Remove the incomplete G2 provider before connecting MRTK.");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(ActionName);
            try
            {
                var provider = new GameObject("G2 Native Provider");
                Undo.RegisterCreatedObjectUndo(provider, ActionName);
                provider.SetActive(false);
                Undo.SetTransformParent(provider.transform, origin.CameraFloorOffsetObject.transform, ActionName);
                provider.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                provider.transform.localScale = Vector3.one;
                var binding = Undo.AddComponent<G2MrtkRig>(origin.gameObject);
                if (!Single<XRInteractionManager>(scene)) Undo.AddComponent<XRInteractionManager>(origin.gameObject);
                if (!Single<MRTKLifecycleManager>(scene)) Undo.AddComponent<MRTKLifecycleManager>(origin.gameObject);

                GameObject Child(string name)
                {
                    var obj = InstantiateRig(name, scene);
                    Undo.SetTransformParent(obj.transform, provider.transform, ActionName);
                    obj.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    obj.transform.localScale = Vector3.one;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(obj.transform);
                    return obj;
                }
                var tracking = Child("XvXRManager");
                native = tracking.GetComponent<XvXRManager>();
                var camera = NativeCamera(native, true);
                camera.gameObject.tag = "Untagged";
                camera.enabled = false;
                camera.nearClipPlane = origin.Camera.nearClipPlane;
                camera.farClipPlane = origin.Camera.farClipPlane;
                PrefabUtility.RecordPrefabInstancePropertyModifications(camera.gameObject);
                PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
                foreach (var item in tracking.GetComponentsInChildren<Behaviour>(true))
                {
                    if (!(item is AudioListener) && !(item is EventSystem)) continue;
                    item.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(item);
                }
                var input = Child("XvXRInput");
                Undo.AddComponent<G2XRHands>(input);
                G2ManagerSetup.ConnectNew(scene, input);
                var eyes = camera.GetComponentsInChildren<XvXREye>(true);
                Camera Eye(XvXRManager.Eye side) => eyes.Single(e => e.eye == side).GetComponent<Camera>();
                var bridge = Undo.AddComponent<G2MrtkInputBridge>(provider);
                bridge.ConfigureOfficial(origin, native, Eye(XvXRManager.Eye.Left), Eye(XvXRManager.Eye.Right));
                Undo.AddComponent<G2XRDeviceHost>(provider);
                var display = Undo.AddComponent<G2XRDisplayHost>(provider);
                display.Configure(origin, camera);
                binding.Bind(origin, display);
                EditorUtility.SetDirty(bridge);
                EditorUtility.SetDirty(display);
                EditorUtility.SetDirty(binding);
                ValidateMrtkRig(scene, !sceneOnly);
                if (!sceneOnly) G2XRDevicesSetup.Configure();
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Debug.Log("[G2-MRTK] Connected the existing MRTK XR Rig. Save the scene to keep the Android provider.", binding);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        internal static void ValidateMrtkRig(Scene scene, bool checkProfile = true)
        {
            var origin = Single<XROrigin>(scene);
            CheckControllers(scene, origin);
            if (checkProfile) CheckProfiles(true);
            var binding = Single<G2MrtkRig>(scene);
            var display = Single<G2XRDisplayHost>(scene);
            var bridge = Single<G2MrtkInputBridge>(scene);
            var native = Single<XvXRManager>(scene);
            var input = Single<XvXRInput>(scene);
            var devices = Single<G2XRDeviceHost>(scene);
            var hands = Single<G2XRHands>(scene);
            if (!binding || !binding.isActiveAndEnabled || EditorOnly(binding.transform) ||
                binding.Origin != origin || !display || binding.Display != display || !display.enabled ||
                display.Origin != origin || !display.IsConfigured || display.gameObject.activeSelf ||
                display.transform.parent != origin.CameraFloorOffsetObject.transform || EditorOnly(display.transform) ||
                !native || !native.gameObject.activeSelf || native.transform.parent != display.transform ||
                EditorOnly(native.transform) || !Single<XvXRHeadTracking>(scene) ||
                display.NativeCamera != NativeCamera(native, true) || display.NativeCamera.CompareTag("MainCamera") ||
                !devices || !devices.enabled || devices.gameObject != display.gameObject ||
                !bridge || !bridge.enabled || !bridge.UsesOfficialHands || !bridge.IsConfigured ||
                bridge.gameObject != display.gameObject || !bridge.Matches(origin, native) ||
                !hands || !hands.enabled || !input || !input.enabled || !input.gameObject.activeSelf || EditorOnly(input.transform) ||
                input.transform.parent != display.transform || hands.gameObject != input.gameObject ||
                !Single<XRInteractionManager>(scene) || !Single<MRTKLifecycleManager>(scene))
                throw new InvalidOperationException("Expected one Android-only G2 provider under the existing MRTK camera offset. Check the input, hands and display references.");
            Debug.Log("[G2-MRTK] One official rig, native tracking, XR Hands and stereo display validated.");
        }
    }
}
