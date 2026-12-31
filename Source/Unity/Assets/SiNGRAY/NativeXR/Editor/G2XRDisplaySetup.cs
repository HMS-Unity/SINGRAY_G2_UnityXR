using System;
using System.Linq;
using MixedReality.Toolkit;
using MixedReality.Toolkit.Editor;
using MixedReality.Toolkit.Input;
using MixedReality.Toolkit.Subsystems;
using Singray.Engine;
using Singray.Mrtk3;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;

namespace Singray.NativeXR.Editor
{
    public static partial class G2XRDisplaySetup
    {
        private const string ActionName = "Enable G2 XR Display";
        private const string ResourcesPath = "Assets/XRFoundation/Core/Sdk/XR/Resources/";

        [MenuItem("SiNGRAY/Native XR/Enable XR Display", false, 103)]
        public static void Configure()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode || !scene.isLoaded ||
                PrefabStageUtility.GetCurrentPrefabStage() != null)
                throw new InvalidOperationException("Open the target scene in Edit Mode outside Prefab Mode.");

            CheckCamera(scene);
            var origin = Single<XROrigin>(scene);
            var source = origin != null ? origin.Camera : null;
            var space = origin != null ? origin.CameraFloorOffsetObject : null;
            var native = Single<XvXRManager>(scene);
            if (UsesMrtkControllers(scene))
            {
                ConnectMrtk(scene, origin, native);
                return;
            }
            var device = Single<G2XRDeviceHost>(scene);
            var display = Single<G2XRDisplayHost>(scene);
            if (native != null && (device == null || !device.isActiveAndEnabled ||
                Single<G2MrtkInputBridge>(scene) != device.GetComponent<G2MrtkInputBridge>() ||
                !device.TryGetComponent<G2MrtkInputBridge>(out var bridge) || !bridge.isActiveAndEnabled || !bridge.IsConfigured))
                throw new InvalidOperationException("Complete the G2 Input System Bridge and Enable Unity XR Devices setup first.");
            if (display != null && (device == null || display.gameObject != device.gameObject || !display.isActiveAndEnabled))
                throw new InvalidOperationException("Use one enabled G2 XR Display Host on the G2 XR Device Host object.");

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(ActionName);
            try
            {
                if (native == null)
                {
                    native = AddTrackingRig(scene, origin);
                    G2XRDevicesSetup.Configure();
                    device = Single<G2XRDeviceHost>(scene);
                }

                var camera = NativeCamera(native);
                if (camera != source && (native.transform.parent != space.transform || camera.CompareTag("MainCamera")))
                    throw new InvalidOperationException("The separate G2 tracking rig must be below the camera offset and use an untagged native camera.");
                if (display == null) display = Undo.AddComponent<G2XRDisplayHost>(device.gameObject);
                Undo.RecordObject(display, ActionName);
                display.Configure(origin, camera);
                PrefabUtility.RecordPrefabInstancePropertyModifications(display);
                EditorUtility.SetDirty(display);
                EditorSceneManager.MarkSceneDirty(scene);
                Undo.CollapseUndoOperations(group);
                Debug.Log("[G2-XR-DISPLAY] Configured the existing XR Origin and MainCamera. Save the scene to keep the display host.", display);
            }
            catch
            {
                Undo.RevertAllDownToGroup(group);
                throw;
            }
        }

        private static void CheckCamera(Scene scene)
        {
            var origin = Single<XROrigin>(scene);
            var source = origin != null ? origin.Camera : null;
            var space = origin != null ? origin.CameraFloorOffsetObject : null;
            if (origin == null || !origin.isActiveAndEnabled || source == null || space == null ||
                !space.transform.IsChildOf(origin.transform) || !source.transform.IsChildOf(space.transform) ||
                source.transform == space.transform || (space.transform.lossyScale - Vector3.one).sqrMagnitude > 1e-6f)
                throw new InvalidOperationException("Use one active XR Origin with a unit-scale Camera Floor Offset Object and a camera below it.");
            if (!source.isActiveAndEnabled || !source.CompareTag("MainCamera") ||
                All<Camera>(scene).Any(c => c != source && c.isActiveAndEnabled && c.CompareTag("MainCamera")))
                throw new InvalidOperationException("The XR Origin camera must be the only active MainCamera.");
            if (source.targetTexture != null || source.orthographic ||
                (source.TryGetComponent<UniversalAdditionalCameraData>(out var data) &&
                 (!data.allowXRRendering || data.renderType != CameraRenderType.Base)))
                throw new InvalidOperationException("Use a perspective Base camera with XR rendering enabled and no target texture.");

            var native = Single<XvXRManager>(scene);
            foreach (var other in All<Camera>(scene))
            {
                if (other == source || !other.isActiveAndEnabled || other.targetTexture != null ||
                    other.stereoTargetEye == StereoTargetEyeMask.None ||
                    (native != null && other.transform.IsChildOf(native.transform))) continue;
                if (!other.TryGetComponent<UniversalAdditionalCameraData>(out var extra) ||
                    (extra.allowXRRendering && extra.renderType == CameraRenderType.Base))
                    throw new InvalidOperationException("Another Base camera can overwrite the XR views. Disable XR rendering on " + other.name + ".");
            }
        }

        private static XvXRManager AddTrackingRig(Scene scene, XROrigin origin)
        {
            if (Single<G2XRDeviceHost>(scene) != null || Single<G2MrtkInputBridge>(scene) != null ||
                Single<G2Mrtk3HandRig>(scene) != null || Single<XvXRInput>(scene) != null ||
                Single<G2XRHands>(scene) != null || Single<XvXRStereoController>(scene) != null ||
                All<Transform>(scene).Any(t => t.name == "XvXRCamera"))
                throw new InvalidOperationException("Found an incomplete G2 rig or a conflicting XvXRCamera. Use a plain XR Origin or a complete G2 XR Devices scene.");
            var manager = Single<XRInteractionManager>(scene);
            var lifecycle = Single<MRTKLifecycleManager>(scene);
            if ((manager != null && !manager.isActiveAndEnabled) || (lifecycle != null && !lifecycle.isActiveAndEnabled))
                throw new InvalidOperationException("Enable the existing XR Interaction Manager and MRTK Lifecycle Manager before setup.");
            CheckProfiles();

            // The native head and the customer camera share the same tracking space.
            // Only the newly instantiated tracking prefab receives camera overrides.
            var tracking = InstantiateRig("XvXRManager", scene);
            var native = tracking.GetComponent<XvXRManager>();
            var camera = NativeCamera(native);
            Undo.SetTransformParent(tracking.transform, origin.CameraFloorOffsetObject.transform, ActionName);
            tracking.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            tracking.transform.localScale = Vector3.one;
            camera.gameObject.tag = "Untagged";
            camera.enabled = false;
            camera.nearClipPlane = origin.Camera.nearClipPlane;
            camera.farClipPlane = origin.Camera.farClipPlane;
            PrefabUtility.RecordPrefabInstancePropertyModifications(tracking.transform);
            PrefabUtility.RecordPrefabInstancePropertyModifications(camera.gameObject);
            PrefabUtility.RecordPrefabInstancePropertyModifications(camera);
            foreach (var listener in tracking.GetComponentsInChildren<AudioListener>(true))
            {
                listener.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(listener);
            }
            if (camera.TryGetComponent<EventSystem>(out var events) &&
                All<EventSystem>(scene).Any(e => e != events && e.isActiveAndEnabled))
            {
                events.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(events);
            }

            var input = InstantiateRig("XvXRInput", scene);
            if (!input.TryGetComponent<XvXRInput>(out _))
                throw new InvalidOperationException("The G2 native input prefab is incomplete.");
            Undo.AddComponent<G2XRHands>(input);
            var interaction = new GameObject("G2 MRTK3 Interaction");
            Undo.RegisterCreatedObjectUndo(interaction, ActionName);
            if (manager == null) manager = Undo.AddComponent<XRInteractionManager>(interaction);
            if (lifecycle == null) Undo.AddComponent<MRTKLifecycleManager>(interaction);
            var rig = Undo.AddComponent<G2Mrtk3HandRig>(interaction);
            var serialized = new SerializedObject(rig);
            serialized.FindProperty("interactionManager").objectReferenceValue = manager;
            serialized.ApplyModifiedProperties();
            var eyes = native.GetComponentsInChildren<XvXREye>(true);
            var left = eyes.Single(e => e.eye == XvXRManager.Eye.Left).GetComponent<Camera>();
            var right = eyes.Single(e => e.eye == XvXRManager.Eye.Right).GetComponent<Camera>();
            var bridge = Undo.AddComponent<G2MrtkInputBridge>(interaction);
            Undo.RecordObject(bridge, ActionName);
            bridge.Configure(rig, origin, native, left, right);
            EditorUtility.SetDirty(bridge);
            return native;
        }

        private static Camera NativeCamera(XvXRManager manager, bool dormant = false)
        {
            var camera = manager != null ? manager.transform.Find("Head/XvXRCamera")?.GetComponent<Camera>() : null;
            if (camera == null || !manager.enabled || (!dormant && !manager.isActiveAndEnabled) || camera.GetComponent<XvXRStereoController>() == null ||
                camera.GetComponentsInChildren<XvXREye>(true).Length != 2)
                throw new InvalidOperationException("The G2 tracking prefab requires Head/XvXRCamera, its stereo controller and both eyes.");
            return camera;
        }

        private static void CheckProfiles(bool androidOnly = false)
        {
            var settings = AssetDatabase.LoadAssetAtPath<MRTKSettings>("Assets/MRTK.Generated/MRTKSettings.asset");
            var profile = settings ? settings.GetProfileForBuildTarget(BuildTargetGroup.Android) : null;
            var aggregator = new SystemType(typeof(MRTKHandsAggregatorSubsystem));
            if (profile == null || !profile.LoadedSubsystems.Contains(new SystemType(typeof(G2HandsSubsystem))) ||
                !profile.LoadedSubsystems.Contains(aggregator) ||
                !profile.TryGetConfigForSubsystem(aggregator, out var config) || config == null)
                throw new InvalidOperationException("Assign the G2 MRTK3 hand profile for Android before enabling XR Display.");
            if (!androidOnly && !SupportsEditorHands(settings.GetProfileForBuildTarget(BuildTargetGroup.Standalone)))
                Debug.LogWarning("Check the Editor hand simulation profile in SiNGRAY > Project Setup. Keep Android as the build target.");
        }

        private static GameObject InstantiateRig(string name, Scene scene)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResourcesPath + name + ".prefab");
            if (prefab == null) throw new InvalidOperationException("Missing G2 prefab: " + name);
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            Undo.RegisterCreatedObjectUndo(instance, ActionName);
            return instance;
        }

        private static T[] All<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true)).ToArray();

        private static T Single<T>(Scene scene) where T : Component
        {
            var found = All<T>(scene);
            if (found.Length > 1) throw new InvalidOperationException("Multiple instances of " + typeof(T).Name + " in the active scene.");
            return found.SingleOrDefault();
        }
    }
}
