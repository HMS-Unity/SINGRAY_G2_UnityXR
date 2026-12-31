using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace Singray.NativeXR
{
    /// <summary>Opt in on a G2 input bridge. Only this scene starts the configured input loader.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(G2MrtkInputBridge))]
    [DefaultExecutionOrder(-3100)]
    public sealed class G2XRDeviceHost : MonoBehaviour
    {
        [DllImport("G2NativeXRInput", CallingConvention = CallingConvention.Cdecl)]
        private static extern int G2XRPublish(ref G2HeadState head, ref G2HandState left, ref G2HandState right, int bytes);

        private XRManagerSettings owner;
        private XRInputSubsystem input;
        private bool paused;
        private int bytes;

        public bool Running => input != null && input.running;

        private void OnEnable()
        {
            paused = false;
            StartCoroutine(StartAfterSceneInit());
        }

        private IEnumerator StartAfterSceneInit()
        {
            // XR Management requires manual initialization after scene startup.
            yield return null;
            var manager = XRGeneralSettings.Instance?.Manager;
            if (manager == null || manager.activeLoaders.Count != 1 ||
                !(manager.activeLoaders[0] is G2NativeXRLoader) || manager.activeLoader != null)
            {
                Fail("Expected one manually started G2 loader. Use the Native XR setup menu and disable other loaders.");
                yield break;
            }
            var all = new List<XRInputSubsystem>();
            SubsystemManager.GetSubsystems(all);
            if (all.Exists(s => s.running))
            {
                Fail("Another XR input subsystem is already running.");
                yield break;
            }
            foreach (var device in UnityEngine.InputSystem.InputSystem.devices)
            {
                if (device is UnityEngine.InputSystem.XR.XRHMD || device is UnityEngine.InputSystem.XR.XRController)
                {
                    Fail("Another headset or controller already owns Input System bindings.");
                    yield break;
                }
            }
            bytes = Marshal.SizeOf<G2HeadState>() + 2 * Marshal.SizeOf<G2HandState>();
            manager.InitializeLoaderSync();
            if (!(manager.activeLoader is G2NativeXRLoader loader))
            {
                Fail("G2 input loader initialization failed.");
                yield break;
            }
            owner = manager;
            owner.StartSubsystems();
            input = loader.GetLoadedSubsystem<XRInputSubsystem>();
            if (!Running) Fail("The G2 XR input subsystem failed to start.");
            else Debug.Log("[G2-XR-DEVICES] Started " + input.SubsystemDescriptor.id);
        }

        private void Fail(string message)
        {
            Debug.LogError("[G2-XR-DEVICES] " + message, this);
            enabled = false;
        }

        internal void Publish(G2HeadState head, G2HandState left, G2HandState right)
        {
            if (!Running) return;
            if (paused || !G2InputSession.IsValid(head)) head = default;
            if (paused || !G2InputSession.IsValid(left)) left = default;
            if (paused || !G2InputSession.IsValid(right)) right = default;
            if (G2XRPublish(ref head, ref left, ref right, bytes) != 1)
                Fail("The native XR provider rejected the frame. Check the plugin version and lifecycle.");
        }

        private void OnApplicationPause(bool value)
        {
            paused = value;
            if (paused) Publish(default, default, default);
        }

        private void OnDisable()
        {
            StopAllCoroutines();
            if (owner == null) return;
            if (owner.activeLoader is G2NativeXRLoader)
            {
                owner.DeinitializeLoader();
            }
            input = null;
            owner = null;
        }
    }
}
