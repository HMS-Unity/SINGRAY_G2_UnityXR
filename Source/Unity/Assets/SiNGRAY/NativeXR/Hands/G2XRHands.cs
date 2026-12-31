using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Hands.ProviderImplementation;

namespace Singray.NativeXR
{
    /// <summary>Owns the G2 XR Hands subsystem for one scene. Place alongside the native XvXRInput.</summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-3000)]
    [AddComponentMenu("SiNGRAY/Native XR/G2 XR Hands")]
    public sealed class G2XRHands : MonoBehaviour
    {
        private G2XRHandSubsystem hands;
        private XRHandProviderUtility.SubsystemUpdater updater;
        private bool paused;

        private void OnEnable()
        {
            var existing = new List<XRHandSubsystem>();
            SubsystemManager.GetSubsystems(existing);
            if (existing.Count != 0)
            {
                Debug.LogError("[G2-XR-HANDS] Another XR Hands subsystem exists. Only one provider can own the update loop.", this);
                enabled = false;
                return;
            }

            var descriptors = new List<XRHandSubsystemDescriptor>();
            SubsystemManager.GetSubsystemDescriptors(descriptors);
            var descriptor = descriptors.Find(item => item.id == G2XRHandsProvider.Id);
            if (descriptor == null)
            {
                Debug.LogError("[G2-XR-HANDS] Missing provider descriptor.", this);
                enabled = false;
                return;
            }

            try
            {
                hands = (G2XRHandSubsystem)descriptor.Create();
                hands.Start();
                updater = new XRHandProviderUtility.SubsystemUpdater(hands);
                updater.Start();
                paused = false;
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                enabled = false;
            }
        }

        private void OnApplicationPause(bool value)
        {
            if (hands == null || value == paused) return;
            paused = value;
            hands.SetSuspended(value);
        }

        private void OnDisable()
        {
            if (hands == null) return;
            var owned = hands;
            hands = null;
            try
            {
                owned.SetSuspended(true);
            }
            finally
            {
                updater?.Destroy();
                updater = null;
                owned.Stop();
                owned.Destroy();
            }
        }
    }
}
